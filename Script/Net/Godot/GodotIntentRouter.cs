using Godot;
using Script.Manager;
using Script.Net;

namespace Script.Net.Godot
{
    /// <summary>
    /// 【C/S 化 P3·M1 纯托管 Server 内核】Godot 侧意图路由桥接。
    ///
    /// 实现 <see cref="IIntentRouter"/>，把意图调用桥接到真实的 Godot 业务层
    /// （PlayerActionService / CardManager）。供 Godot 客户端进程 / 单机装配使用；
    /// 服务端同样以 Godot headless 进程承载本桥接（真实规则只在服务端执行）。
    /// 注：原"纯托管 Server 内核"骨架（`ServerCore/`）已于 2026-09-05 按决策整体移除；
    /// 若将来确需去 Godot 化，迁移路径见 `联机C-S架构设计方案.md` §8.3。
    ///
    /// 桥接层处理 IIntentRouter 纯数据签名 → CardInstance 实例/EffectData 的解析。
    /// </summary>
    public class GodotIntentRouter : IIntentRouter, IUIDWatch
    {
        private readonly PlayerActionService _service;
        private readonly CardManager _cardManager;
        private readonly PMCommandManager _pm;

        public GodotIntentRouter(PlayerActionService service, CardManager cardManager, PMCommandManager pm = null)
        {
            _service = service;
            _cardManager = cardManager;
            _pm = pm;
        }

        public void Pass(int playerId) => _service.Pass(playerId);
        public bool InspectByHover(int playerId, string cardUid) => _service.InspectByHover(playerId, cardUid);

        /// <summary>
        /// 打出卡牌意图。**【K15·多目标】**先看该卡是否声明了多目标槽位：
        /// 是且已注入输入网关 → 服务端接管（逐槽下发 `MultiTargetSlot` → `ConfirmTargets` → 入堆叠，异步）；
        /// 否则走原有同步 `PlayCard`（单目标/无目标卡行为不变）。
        /// **【K10·额外费用】**同理：需要玩家本人选择的额外费用（JC049 牺牲对象 / JC081 展示手牌）
        /// 在联机侧由服务端把选择回环给该玩家后再续算（异步，见 `PlayWithExtraCostAsync`）。
        /// </summary>
        public bool PlayCard(int playerId, string cardUid, string targetUid, string targetCardUid, out string error)
        {
            targetCardUid = _cardManager.ResolvePublicTargetUid(targetCardUid);
            error = null;
            // 入口留痕：出牌是"意图进得来、结果看不见"的高发点（2026-11-06 排查"Bot 只会建立资产"时，
            // 就是靠这条日志确认意图到达、以及被哪个接管分支吃掉）。
            var probe = _cardManager?.GetInstance(cardUid);
            GD.Print($"[IntentRouter] 收到出牌：玩家{playerId} 卡={probe?.PlayerTemplate?.CardName ?? cardUid}"
                     + $" 地区={targetUid ?? "-"} 卡目标={targetCardUid ?? "-"}");

            // 【2026-11-22·用户报障】**先过闸，再谈选择**。
            //
            // 下面四条 `TryBegin*Online` 都会立刻给玩家下发选择请求（额外费用 / 选模式 / 逐槽取目标 /
            // 选目标玩家）。旧实现不先判行动权/门禁/忠诚 ⇒ 玩家没有行动权、或阶段不对、或忠诚不足时，
            // 仍然先被要求选分支/付费用/选目标，选完才由 `PlayCard` 拒绝（用户报障原文）。
            //
            // 判据单一真相源＝`TurnManager.CheckPlayCardGate`（与 `PlayCard` 入口同一份，顺序：
            // 行动权 → 门禁 → 忠诚）。拒绝原因直接作为 `IntentResult.Error` 回客户端提示窗。
            if (!_service.CheckPlayGate(playerId, cardUid, out string gateError))
            {
                error = gateError;
                GD.PrintErr($"[IntentRouter] 出牌被拒（前置门禁）：玩家{playerId} 卡={probe?.PlayerTemplate?.CardName ?? cardUid} → {gateError}");
                return false;
            }

            // 【K10·额外费用】"需要玩家选择"的额外费用：服务端接管（选择请求 → 续算 → 入堆叠）
            if (_service.TryBeginExtraCostPlayOnline(playerId, cardUid, targetUid, targetCardUid))
            {
                GD.Print("[IntentRouter] 出牌由「额外费用」流程接管（等服务端下选择请求）");
                return true;
            }
            // 【K16·模式分支】"选择一项"类卡：服务端接管（先下发选模式 → 再取该模式目标 → 入堆叠）
            if (_service.TryBeginModeCardPlayOnline(playerId, cardUid, targetCardUid))
            {
                GD.Print("[IntentRouter] 出牌由「模式分支」流程接管（等服务端下选模式请求）");
                return true;
            }
            if (_service.TryBeginMultiTargetPlayOnline(playerId, cardUid))
            {
                GD.Print("[IntentRouter] 出牌由「多目标」流程接管（等服务端逐槽取目标）");
                return true;
            }
            // 【2026-11-10·E3】"以玩家为目标"的事务卡：服务端接管（先下发 `SelectPlayer` → 再入堆叠）。
            // 必须排在同步 `PlayCard` 之前：否则 `PlayCard` 只能按确定性顺序替玩家选目标（实测 XQ002 无选玩家窗）。
            if (_service.TryBeginPlayerTargetPlayOnline(playerId, cardUid))
            {
                GD.Print("[IntentRouter] 出牌由「目标玩家」流程接管（等服务端下选玩家请求）");
                return true;
            }
            bool ok = _service.PlayCard(playerId, cardUid, targetUid, targetCardUid);
            if (!ok)
            {
                // 【2026-11-22】拒绝原因取 `PlayCard` 落下的**具体**理由（行动权/门禁/目标/费用/忠诚），
                // 不再回一句"费用或目标不合法 / 时机不对"的总话术（用户报障①）。
                error = _service.LastPlayDenyReason
                        ?? "出牌被拒绝（未能确定具体原因，详见服务端日志）";
                GD.PrintErr($"[IntentRouter] 出牌被拒（同步路径）：玩家{playerId} 卡={cardUid} → {error}");
            }
            return ok;
        }
        public void DeployCovert(int playerId, string cardUid, string areaUid)
        {
            if (!_service.DeployCovert(playerId, cardUid, areaUid))
                throw new System.InvalidOperationException("当前无法在该地区派遣这张暗藏卡");
        }
        public void RevealCovert(int playerId, string cardUid)
        {
            // 【K10·联机】现身时若有额外费用（JC081「展示手牌减费」等）→ 服务端接管：经网关收集选择后再现身。
            if (_service.TryBeginRevealCovertExtraCostOnline(playerId, cardUid)) return;
            if (!_service.RevealCovert(playerId, cardUid))
                throw new System.InvalidOperationException(_service.LastRevealDenyReason ?? "当前无法付费现身该暗藏者");
        }
        public bool EstablishAsset(int playerId, string cardUid, out string error)
        {
            bool ok = _service.EstablishAsset(playerId, cardUid);
            error = ok ? null : "建立资产被拒绝（阶段 / 行动权 / 次数 / 该卡非资产 之一）";
            return ok;
        }
        public void ReturnCardToDeck(int playerId, string cardUid, bool toTop)
            => _service.ReturnCardToDeck(playerId, cardUid, toTop);
        public void ReturnCardToHand(int playerId, string cardUid) => _service.ReturnCardToHand(playerId, cardUid);
        public void DrawCards(int playerId, int count) => _service.DrawCards(playerId, count);

        public void DealDamage(string targetUid, int amount, bool isTrauma)
        {
            var tgt = _cardManager.GetInstance(targetUid);
            if (tgt == null) throw new System.InvalidOperationException($"伤害目标不存在: {targetUid}");
            _service.DealDamage(tgt, amount, isTrauma);
        }

        public void DealAreaDamage(string areaUid, int amount, bool isTrauma)
            => _service.DealAreaDamage(areaUid, amount, isTrauma);

        public void Concede(int playerId) => _service.Concede(playerId);

        public void ActivateAbility(string sourceUid, string effectId, string targetUid, int requesterId)
        {
            targetUid = _cardManager.ResolvePublicTargetUid(targetUid);
            var src = _cardManager.GetInstance(sourceUid);
            var tgt = string.IsNullOrEmpty(targetUid) ? null : _cardManager.GetInstance(targetUid);
            var data = _cardManager.GetEffectData(sourceUid, effectId);
            if (src == null || data == null) throw new System.InvalidOperationException("发动能力参数无效");

            // 【2026-11-17·R01】**先确认"这条意图是谁发的"，再谈"能不能发动"**。
            // 旧实现直接取 `src.ControllerId`（后来又改成 `PriorityPlayerId`）当发动者：
            // 无行动权的座位发一条声明 PlayerId=自己的激活意图（身份校验只比会话座位，必过）时，
            // 服务端会把模式窗发给真正的优先权玩家，并由其付费/改变状态；
            // 单机热座端还会"把视角切到答者" ⇒ 玩家看到"P2 双击 XQ022，画面跳到 P1"。
            if (!_service.ResolveActivationActivator(requesterId, src, data, out int activator, out string idError))
                throw new System.InvalidOperationException(idError ?? "激活意图的请求者校验未通过");

            if (EffectEngine.Instance?.IsHostLocked(src) == true)
                throw new System.InvalidOperationException("受结附影响：行动能力不能发动");

            // 【P2·联机】带"选择类入参"的激活（目标地区 / 牺牲代价 / 标志代价 / 目标玩家）：
            // 由**服务端接管**逐项下发选择请求（与单机那几套窗 1:1），收集完再激活。
            if (_service.TryBeginActivationChoiceOnline(activator, sourceUid, effectId, targetUid, -1)) return;

            // 服务端权威复查激活目标合法性：客户端的目标过滤只是展示层防呆，禁止非法 targetUid 直接进入结算。
            // 复用核心 ActivateEligibility.IsLegalActivateTarget（本地区/类别/目标规则/暗藏者豁免）。
            if (data.Target != null && data.Target.NeedsSelection && !Script.Manager.PlayerTargetPool.IsPlayerSpec(data.Target))
            {
                if (tgt == null)
                    throw new System.InvalidOperationException($"激活 {effectId} 需要指定目标（targetUid 为空）");
                if (!Script.Manager.ActivateEligibility.IsLegalActivateTarget(src, data, tgt, _cardManager))
                    throw new System.InvalidOperationException(
                        $"激活目标非法：{tgt.PlayerTemplate?.CardName ?? tgt.UID} 不符合 {effectId} 的目标规则");
            }

            // 【2026-11-01 修复·"点了没反馈"】**引擎侧门禁失败必须回报给玩家**。
            // `EffectEngine.ActivateAbility` 有 30 余处早退（费用不足 / 已横置 / 次数用尽 / 生效区不符 /
            // 优先权 / 原子锁 / 目标丢失 / 牌作代价候选不足…），旧实现返回 void、失败只打服务端日志 ⇒
            // 客户端上行后**拿不到任何错误**，表现就是用户报的"可以点击但效果无反馈"
            // （颂亡者①磨牌、秘社多张卡）。现改为返回 false 即抛异常 → `IntentResult.Error` → 客户端提示窗。
            if (!_service.ActivateAbility(src, data, tgt))
                throw new System.InvalidOperationException(
                    $"发动失败：{data.EffectId} 未通过发动条件（费用/横置/次数/时机/目标/代价候选），详见服务端日志");
        }
        public void ResetActionCharges(int playerId) => _service.ResetActionCharges(playerId);

        public void MulliganReport(int playerId, System.Collections.Generic.IList<string> pickedUids)
            => _service.MulliganReport(playerId, pickedUids);

        /// <summary>【2026-10-30·双击横置取费】服务端权威执行：校验行动权/控制者/未横置后横置并入池。
        /// 失败原因经异常上抛 → `IntentResult.Error` → 客户端提示（避免"点了没反应"）。</summary>
        public void TapForMana(int playerId, string cardUid)
        {
            if (!_service.TryTapForTemporaryMana(playerId, cardUid, out string error))
                throw new System.InvalidOperationException(error ?? "横置取费失败");
        }

        public void TapForAssetPlay(int playerId, string cardUid)
        {
            if (!_service.TryTapForTemporaryMana(playerId, cardUid, out string error, preparingAssetPlay: true))
                throw new System.InvalidOperationException(error ?? "无法从资产区打出");
        }

        /// <summary>
        /// 执行服务端权威的 PM 调试命令；失败原因经 <paramref name="error"/> 回传（→ `IntentResult.Error` → 客户端提示）。
        /// </summary>
        public bool DebugCommand(int playerId, string commandLine, out string error)
        {
            error = null;
            if (_pm == null)
            {
                error = "PMCommandManager 未注入，DebugCommand 不可用";
                GD.PrintErr($"[GodotIntentRouter] {error}");
                return false;
            }
            // 【2026-10-21】服务端回执：成功/失败都落一条日志。
            // 历史上 PM 命令"看起来没反应"时无法判断是「客户端没发」「服务端没执行」还是「执行失败」，
            // 只能靠客户端转述的 IntentResult.Error ⇒ 极易误判成部署/版本问题。
            // 现在服务端日志（/var/log/uwpro/server.log）里可直接对账每一次 DebugCommand。
            bool ok = _pm.TryExecuteCommand(commandLine, out error);
            GD.Print(ok
                ? $"[PMCommand] P{playerId} ✅ {commandLine}"
                : $"[PMCommand] P{playerId} ❌ {commandLine} → {error}");
            return ok;
        }

        /// <summary>【地区行动能力·2026-11】双击地区发动该地区的「行动」能力（DQ014/DQ019）。
        /// 失败原因经异常上抛 → `IntentResult.Error` → 客户端提示。</summary>
        public void ActivateAreaAbility(int playerId, string areaUid, string effectId)
        {
            if (!_service.TryActivateAreaAbility(playerId, areaUid, effectId, out string error))
                throw new System.InvalidOperationException(error ?? "地区行动能力发动失败");
        }

        /// <summary>【WM010·2026-11-30】付费推进（标准行动能力）：失败原因经 <paramref name="error"/>
        /// 回传 → `IntentResult.Error` → 客户端提示。</summary>
        public bool AdvancePlan(int playerId, string cardUid, out string error)
            => _service.TryAdvancePlan(playerId, cardUid, out error);

        public void MarkCreateWatch() => _cardManager.MarkCreateWatch();
        public string ConsumeCreatedUid() => _cardManager.ConsumeCreatedUid();
    }
}
