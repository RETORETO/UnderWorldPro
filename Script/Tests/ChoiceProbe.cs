using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Script.Data.Effects;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【A1·2026-10-29】决策请求探针：记录"谁、在哪个效果的哪一步、问了玩家什么"。
    ///
    /// 为什么必须在**发起请求的那一刻**记录，而不是事后从状态推：
    ///   卡的三个期望值里 `OpenAfter` 是**时机**。状态快照里没有"这个请求来自哪个效果的哪一步"，
    ///   事后推只能靠猜。`EffectEngine.DebugCurrentEffectId/Timing/SourceUid` 是唯一能给出归因的地方
    ///   （`_resolveDepth &gt; 0` 期间有效，请求是在结算内部 await 出来的，所以深度仍在）。
    ///
    /// 两种用法：
    ///   · **观察**（构造时给 `inner`）：包在真实网关外面，原样转发，只记录——用于真实链路的对账。
    ///   · **自答**（`inner == null`）：给卡的行为用例用。按 `Answer` 应答；未设置时一律回"取消"，
    ///     让结算走完既有的 fail-closed 分支（取消/超时 → 不发动），而不是把用例挂死。
    /// </summary>
    public class ChoiceProbe : IInputGateway
    {
        /// <summary>一次决策请求的归因快照。</summary>
        public sealed class Record
        {
            public string RequestId;
            public ChoiceRequest.Kind Kind;
            public int PlayerId;
            public string Prompt;
            public bool ForceChoice;

            /// <summary>
            /// 请求是否由**引擎**发起（效果结算内，或结算挂起期间等待输入）。
            /// false ＝ 由 `TurnManager` 的**阶段编排**发起（触发排序 / 入堆栈前选目标 / 模式选择）。
            /// 这是实现位置，不是卡文时机——别拿它当"时机对不对"的判据（见 `ChoicePhase`）。
            /// </summary>
            public bool InitiatedByEngine;

            /// <summary>请求发起方（由 <see cref="InitiatedByEngine"/> 推导）。</summary>
            public ChoicePhase Phase => InitiatedByEngine ? ChoicePhase.EffectEngine : ChoicePhase.TurnManager;

            /// <summary>
            /// 是否处于 `ResolveEffect` 的调用栈内。
            /// 注意：挂起续算型输入窗（JC083 数值 / 0-1 确认）**不是**——它等 `ResolveEffect` 返回后才发。
            /// </summary>
            public bool Resolving;
            /// <summary>来源卡模板 UID（引擎归因优先；引擎不在结算内时取请求自带的 `SourceUid` 反查得到）。</summary>
            public string SourceUid;
            /// <summary>来源卡的**实例** UID（`inst_N`）。排查时用，归因口径一律用 <see cref="SourceUid"/>。</summary>
            public string SourceInstanceUid;
            /// <summary>来源效果的 `EffectId`（卡内唯一，见判据⑳）。无法唯一确定时为 null——**不猜**。</summary>
            public string EffectId;
            /// <summary>来源效果的时机声明。</summary>
            public EffectTiming? Timing;
            /// <summary>请求自带的来源卡 UID（原样，未做归因）。用于区分"实现给不出"与"根本没有"。</summary>
            public string RequestSourceUid;
            /// <summary>请求自报的效果 UID（原样）。非空＝发起方明确告知，归因不靠猜；空＝旧请求，走反查兜底。</summary>
            public string RequestSourceEffectId;

            /// <summary>
            /// 候选数量（`req.OptionUids.Count`）。用于**【批4④】空候选窗判据**：
            /// "需要选一个"的窗如果候选为 0，等于丢给玩家一个点不动的弹窗——
            /// 腾讯文档 B-JC043-2「场上没合法目标也进堆叠了」就是这一类。
            /// 现有用例几乎都只断言"窗弹了没有"，从不看里面有没有东西。
            /// </summary>
            public int OptionCount = -1;   // -1＝未知（手工构造的 Record）；0 才是"空候选窗"

            /// <summary>
            /// 【2026-11-24·JZ-F01】请求自带的排序上下文（`ChoiceRequest.OrderContextId`）原样记录。
            /// 排序窗"逐次推进同一窗口"的判据就是它不变；不记下来就只能靠数量断言猜。
            /// </summary>
            public string OrderContextId;

            /// <summary>本次下发的候选 UID（原样副本；用于"同一窗一次列全"与"逐槽推进"的区分）。</summary>
            public List<string> OptionUids = new List<string>();

            /// <summary>探针给出的应答（自答模式）。</summary>
            public ChoiceResult Answer;

            public override string ToString()
                => $"{Kind}(seat={PlayerId}, {(InitiatedByEngine ? "引擎" : "编排")}"
                   + (Resolving ? "/结算内" : "") + $", source={SourceUid ?? "-"}, "
                   + $"effect={EffectId ?? "-"}, timing={Timing?.ToString() ?? "-"})";
        }

        private readonly IInputGateway _inner;
        private int _seq;

        public ChoiceProbe(IInputGateway inner = null, EffectEngine engine = null)
        {
            _inner = inner;
            Engine = engine;
        }

        /// <summary>归因用的结算引擎。自答模式下必须给，否则记录不到效果/时机（只会是 `Resolving=false`）。</summary>
        public EffectEngine Engine { get; set; }

        /// <summary>自答模式的应答器；未设置时回"取消"（fail-closed，与超时口径一致）。</summary>
        public Func<ChoiceRequest, ChoiceResult> Answer { get; set; }

        /// <summary>按发生顺序记录的全部请求。</summary>
        public List<Record> Records { get; } = new List<Record>();

        public Task<ChoiceResult> RequestChoice(int playerId, ChoiceRequest req)
        {
            var rec = new Record
            {
                RequestId = req.RequestId,
                Kind = req.RequestKind,
                PlayerId = playerId,
                Prompt = req.Prompt,
                ForceChoice = req.ForceChoice,
                OptionCount = req.OptionUids?.Count ?? 0,
                OrderContextId = req.OrderContextId,
                OptionUids = req.OptionUids != null ? new List<string>(req.OptionUids) : new List<string>(),
            };

            // 【真实卡用例暴露的缺口】不在结算深度内的请求有**两种**，归因方式不同：
            //
            //  A. 挂起续算类输入窗（数值 / 0-1 确认）：`ResolveEffect` 已返回、深度为 0，
            //     但 `_currentEffectData` 仍是那条效果（挂起就是为了等这个输入）。
            //     请求自带的 `SourceUid` 是**模板 UID**，与 `DebugCurrentSourceUid` 直接可比。
            //  B. 阶段编排类（触发排序 / 入栈前选目标 / 模式选择）：由 `TurnManager` 发起，
            //     此刻引擎记录的是**别的**效果（或为空），`SourceUid` 是**实例 UID**，必须反查卡数据。
            bool engineOwnsRequest = Engine != null
                && !string.IsNullOrEmpty(req.SourceUid)
                && !string.IsNullOrEmpty(Engine.DebugCurrentSourceUid)
                && Engine.DebugCurrentSourceUid == req.SourceUid
                && !string.IsNullOrEmpty(Engine.DebugCurrentEffectId);

            if (Engine != null && Engine.DebugIsResolving)
            {
                rec.Resolving = true;
                rec.InitiatedByEngine = true;
                rec.SourceUid = Engine.DebugCurrentSourceUid;
                rec.EffectId = Engine.DebugCurrentEffectId;
                rec.Timing = Engine.DebugCurrentEffectTiming;
            }
            else if (!string.IsNullOrEmpty(req.SourceUid))
            {
                rec.SourceUid = req.SourceUid;
                rec.SourceInstanceUid = req.SourceUid;
                if (engineOwnsRequest)
                {
                    rec.InitiatedByEngine = true;   // 挂起续算：引擎发起，但不在结算栈内
                    rec.EffectId = Engine.DebugCurrentEffectId;
                    rec.Timing = Engine.DebugCurrentEffectTiming;
                }
                else if (!string.IsNullOrEmpty(req.SourceEffectId))
                {
                    // 【A2 延伸·2026-10-29】**发起方自报优先**。
                    // 这是权威归因：请求构造时就带上了 `t.EffectDataRef.EffectId` / `ability.EffectId`，
                    // 不需要靠"卡内只有一条效果"去猜。归因到具体效果后，`Phase` 也能判得更准：
                    // 引擎此刻正在结算的就是这条效果 ⇒ 它是引擎发起（结算内或挂起续算），
                    // 否则就是 `TurnManager` 的阶段编排在问。
                    rec.EffectId = req.SourceEffectId;
                    rec.InitiatedByEngine = Engine != null
                        && !string.IsNullOrEmpty(Engine.DebugCurrentEffectId)
                        && Engine.DebugCurrentEffectId == req.SourceEffectId;
                    rec.Timing = LookupTiming(rec, req.SourceEffectId);
                }
                else
                {
                    ResolveFromTemplate(rec);
                }
            }
            rec.RequestSourceUid = req.SourceUid;
            rec.RequestSourceEffectId = req.SourceEffectId;

            Records.Add(rec);

            if (_inner != null) return _inner.RequestChoice(playerId, req);

            if (string.IsNullOrEmpty(req.RequestId)) req.RequestId = $"probe_{++_seq}";
            rec.RequestId = req.RequestId;
            var result = Answer?.Invoke(req)
                ?? new ChoiceResult { RequestId = req.RequestId, Cancelled = true };
            result.RequestId = req.RequestId;
            rec.Answer = result;
            return System.Threading.Tasks.Task.FromResult(result);
        }

        /// <summary>清空记录（同一探针跨场景复用用）。</summary>
        public void Reset() => Records.Clear();

        /// <summary>
        /// 【A2 延伸】按**自报的** `EffectId` 查该效果的时机（`Timing` 是卡数据的静态属性，不随调用方变）。
        ///
        /// 查法：请求里的 `SourceUid` 可能是实例 UID（`TurnManager` 传 `t.Source.UID`）也可能是模板 UID
        /// （`EffectEngine` 传 `_currentSourceUid`）——两种都试：
        ///   · 实例 UID → 先转模板，再在 `EffectDataList` 里按 `EffectId` 命中；
        ///   · 模板 UID → `GetInstance` 取不到，退回"引擎当前正在结算的就是这条"（此时引擎侧记录的时机同源）；
        ///   · 都查不到 ⇒ **留空**（不自作主张：查不到就是查不到，比填一个像真的更有价值）。
        /// </summary>
        private EffectTiming? LookupTiming(Record rec, string effectId)
        {
            if (string.IsNullOrEmpty(effectId)) return null;

            var inst = Engine?.CardManagerRef?.GetInstance(rec.SourceUid)
                       ?? CardManager.Instance?.GetInstance(rec.SourceUid);
            var tmpl = inst?.PlayerTemplate;
            if (!string.IsNullOrEmpty(tmpl?.UID)) rec.SourceUid = tmpl.UID;   // 归因口径统一为模板 UID

            var list = tmpl?.EffectDataList;
            if (list != null)
            {
                foreach (var e in list)
                    if (e != null && e.EffectId == effectId) return e.Timing;
            }

            // 兜底：引擎此刻正在结算的就是这条效果（模板 UID 查不到实例时的唯一可靠来源）
            if (Engine != null && Engine.DebugCurrentEffectId == effectId)
                return Engine.DebugCurrentEffectTiming;
            return null;
        }

        /// <summary>
        /// 用请求自带的来源卡 UID 反查卡数据里的效果。
        ///
        /// 注意：`ChoiceRequest.SourceUid` 是**实例** UID（`inst_N`），不是模板 UID（`JC004_lichangfashi`）。
        /// 所以这里要两步：实例 → 模板，然后
        ///  · `SourceUid` 记为**模板** UID（归因口径，见 `ForSource`）；
        ///  · `SourceInstanceUid` 保留实例 UID（排查用）。
        ///
        /// **只在唯一命中时认 `EffectId`**：卡内有多条效果时，请求没带 `EffectId` 就无法确定是哪一条，
        /// 此时留空让人看见"这里归因不了"，比猜一个看起来合理的更有价值。
        /// 这一限制真实存在：`JC119`/`JC065`/`JC114` 都是同卡多效果，在入栈前阶段归因不到具体哪条。
        /// 【A2 延伸·2026-10-29】发起点现在会自报 `SourceEffectId`（见 `ChoiceRequest.SourceEffectId`），
        /// 本方法退化为**兼容旧请求**的兜底；新代码不再依赖它。
        /// </summary>
        private void ResolveFromTemplate(Record rec)
        {
            rec.SourceInstanceUid = rec.SourceUid;
            var inst = Engine?.CardManagerRef?.GetInstance(rec.SourceUid)
                       ?? CardManager.Instance?.GetInstance(rec.SourceUid);
            if (inst == null) return;
            var tmpl = inst.PlayerTemplate;
            if (!string.IsNullOrEmpty(tmpl?.UID)) rec.SourceUid = tmpl.UID;
            var list = tmpl?.EffectDataList;
            if (list == null || list.Count != 1 || list[0] == null) return;
            rec.EffectId = list[0].EffectId;
            rec.Timing = list[0].Timing;
        }

        /// <summary>按来源卡模板 UID 过滤（宽松比对：`JC004` 与 `JC004_lichangfashi` 视为同一张）。</summary>
        public List<Record> ForSource(string cardId)
        {
            var list = new List<Record>();
            if (string.IsNullOrEmpty(cardId)) return list;
            foreach (var r in Records)
            {
                if (string.IsNullOrEmpty(r.SourceUid)) continue;
                if (r.SourceUid == cardId || r.SourceUid.StartsWith(cardId + "_", StringComparison.Ordinal))
                    list.Add(r);
            }
            return list;
        }

        public override string ToString()
            => $"ChoiceProbe[{Records.Count}]{string.Join(" | ", Records)}";
    }
}
