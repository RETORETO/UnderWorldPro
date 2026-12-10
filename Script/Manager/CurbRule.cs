using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Script.Game.Entities;
using Script.Interfaces;
using Script.Net;

namespace Script.Manager
{
    /// <summary>
    /// 【P4·遏制X】规则实现（用户 2026-09 规则文本）：
    ///  · **遏制X** = 由**被遏制者**（默认＝施术者的对手）选择并移除他**自己所拥有**的 X 个势力标志；
    ///  · **X ≥ 该玩家势力标志总数** → **自动全清**（不弹窗、不询问）；
    ///  · **X &lt; 总数** → 由**被遏制者按地区分配**这 X 次移除，**每地区上限 = 该地区该玩家的标记数**。
    ///
    /// 三条决策路径（语义一致）：
    ///  · **单机**：`（已删除的）IGameUIHooks.PromptCurbMarks` 逐次询问（每次移除 1 个），Controller 在回调内落地；
    ///  · **联机**：`IInputGateway` 下发 `ChoiceRequest.Kind.CurbMarks`（一次性分配：OptionUids=地区、
    ///    OptionMaxAmounts=每地区上限、Amount=X），服务端**权威复检**（逐地区按上限钳制、总量不超过 X）；
    ///  · **无 UI / 无网关**（headless/测试）：确定性兜底——按地区序号**贪心填满**，逐地区取到上限为止。
    ///
    /// 消费点：`EffectEngine.ExecuteVerb` 的 `ActionVerb.Curb`（Args：[X（缺省1）, 被遏制者（缺省"对手"）]）。
    /// </summary>
    public static class CurbRule
    {
        /// <summary>被遏制者方位解析：`对手`（缺省，= source 控制者的对手）/ `自己`（= source 控制者）。</summary>
        public static int ResolveCurbedPlayer(CardInstance source, string who, int effectController = -1)
        {
            int self = effectController > 0 ? effectController : source?.ControllerId ?? -1;
            if (self <= 0) return -1;
            return who == "自己" ? self : (self == 1 ? 2 : 1);
        }

        /// <summary>收集"可移除选项"：场上所有地区中，该玩家标记数 &gt; 0 的（按地区序号升序）。</summary>
        public static List<CurbMarkOption> CollectOptions(AreaManager am, int playerId)
        {
            var list = new List<CurbMarkOption>();
            if (am == null || playerId <= 0) return list;
            var uids = am.GetOrderedAreaUids();
            if (uids == null) return list;
            foreach (var uid in uids)
            {
                int n = am.GetPowerMark(uid, playerId);
                if (n <= 0) continue;
                list.Add(new CurbMarkOption { AreaUid = uid, SlotIndex = am.GetSlotIndex(uid), Removable = n });
            }
            return list;
        }

        /// <summary>该玩家在全部地区的势力标志总数（遏制 X 的比较基准）。</summary>
        public static int TotalMarks(AreaManager am, int playerId)
        {
            int total = 0;
            foreach (var o in CollectOptions(am, playerId)) total += o.Removable;
            return total;
        }

        /// <summary>确定性分配（无 UI/网关；或联机回包缺失时兜底）：按地区序号贪心填满 amount。</summary>
        public static List<(string areaUid, int amount)> DeterministicPlan(List<CurbMarkOption> options, int amount)
        {
            var plan = new List<(string, int)>();
            int left = amount;
            if (options == null) return plan;
            foreach (var o in options)
            {
                if (left <= 0) break;
                int take = System.Math.Min(left, o.Removable);
                if (take <= 0) continue;
                plan.Add((o.AreaUid, take));
                left -= take;
            }
            return plan;
        }

        /// <summary>按分配执行移除（逐地区钳制到该地区可移除数），返回实际移除总数。</summary>
        public static int Apply(AreaManager am, int playerId, IEnumerable<(string areaUid, int amount)> plan, TurnManager history = null)
        {
            int removed = 0;
            if (am == null || plan == null) return 0;
            foreach (var (areaUid, amount) in plan)
            {
                if (amount <= 0) continue;
                int actual = am.RemovePowerMark(areaUid, playerId, amount);
                removed += actual;
                if (actual > 0) history?.RecordHistoryMarkerRemoval(areaUid, playerId, actual);
            }
            return removed;
        }

        /// <summary>
        /// 主入口（`ActionVerb.Curb` 消费）：
        /// 解析 X 与被遏制者 → X ≥ 总数 时自动全清；否则按决策路径询问被遏制者并落地。
        /// </summary>
        public static void Resolve(EffectEngine ee, CardInstance source, int amount, string who, int effectController = -1)
        {
            if (!PrepareFor(ee, ResolveCurbedPlayer(source, who, effectController), amount,
                    out var am, out int curbed, out var options, out int total))
                return;

            // ① X ≥ 总数 → 自动全清（不弹窗、不询问）
            if (ApplyAutoClearIfFull(am, curbed, amount, options, total, ee?.TurnManagerRef)) return;

            GD.Print($"[遏制] X={amount} < 玩家{curbed} 的势力标志总数 {total} → 由被遏制者按地区分配（每地区上限=该地区标记数）");

            // ② 同步链（单机 / 无网关动词的结算）：挂起动作链后异步等回包，回包续算
            if (ee.HasGateway)
            {
                ee.SuspendChainForInput();
                _ = ResolveViaGatewayAsync(ee, am, curbed, amount, options, resumeChain: true);
                return;
            }

            // ④ 无 UI / 无网关：确定性兜底
            int removedFallback = Apply(am, curbed, DeterministicPlan(options, amount), ee?.TurnManagerRef);
            GD.Print($"[遏制] 无 UI/网关：确定性兜底（按地区序号贪心）移除 {removedFallback} 个（目标 {amount}）");
        }

        /// <summary>
        /// 【2026-10-27·遏制修复·异步链入口】`ExecuteVerbAsync` 用：**await** 玩家回包后再返回。
        /// 之前只有"投递 + 同步链挂起"这一条路，而本地对局的效果走的是**异步动作链**
        /// （`ExecuteActionsAsync` 不检查 `_pendingChain`）⇒ `Resolve` 立刻返回，整条效果/堆叠先结算完
        /// （实测日志：`[遏制] X=1 &lt; …` 紧接 `[Resolve] 效果结算完毕` + 下行快照，回包到达时窗口已被重建清掉）。
        /// </summary>
        public static async Task ResolveAsync(EffectEngine ee, CardInstance source, int amount, string who, int effectController = -1)
        {
            if (!PrepareFor(ee, ResolveCurbedPlayer(source, who, effectController), amount,
                    out var am, out int curbed, out var options, out int total))
                return;

            if (ApplyAutoClearIfFull(am, curbed, amount, options, total, ee?.TurnManagerRef)) return;

            GD.Print($"[遏制] X={amount} < 玩家{curbed} 的势力标志总数 {total} → 由被遏制者按地区分配（每地区上限=该地区标记数，异步链）");

            if (ee.HasGateway)
            {
                await ResolveViaGatewayAsync(ee, am, curbed, amount, options, resumeChain: false);
                return;
            }

            int removedFallback = Apply(am, curbed, DeterministicPlan(options, amount), ee?.TurnManagerRef);
            GD.Print($"[遏制] 无 UI/网关：确定性兜底（按地区序号贪心）移除 {removedFallback} 个（目标 {amount}）");
        }

        /// <summary>
        /// 【PM·遏制】按**玩家号**直接遏制 X 个势力标志（不依赖动作来源卡 / 不挂起动作链）。
        ///
        /// 与 <see cref="ResolveAsync"/> 的差别只在"谁被遏制"的来源：这里由命令参数直接指定，
        /// 因此不需要 `source`（也就不会因为"没有来源卡"而只能遏制施术者的对手）。
        /// 三条落地路径完全复用：X ≥ 总数 ⇒ 自动全清；有网关 ⇒ `Kind.CurbMarks` 下发分配；无网关 ⇒ 确定性兜底。
        ///
        /// **不调 `SuspendChainForInput`**：PM 命令不在动作链里，挂起只会留下一个永远等不到回包的 `_pendingChain`。
        /// </summary>
        public static async Task ResolveForPlayerAsync(EffectEngine ee, int playerId, int amount)
        {
            if (!PrepareFor(ee, playerId, amount, out var am, out int curbed, out var options, out int total))
                return;

            if (ApplyAutoClearIfFull(am, curbed, amount, options, total, ee?.TurnManagerRef)) return;

            GD.Print($"[遏制] PM：X={amount} < 玩家{curbed} 的势力标志总数 {total} → 由被遏制者按地区分配（每地区上限=该地区标记数）");

            if (ee.HasGateway)
            {
                await ResolveViaGatewayAsync(ee, am, curbed, amount, options, resumeChain: false);
                return;
            }

            int removedFallback = Apply(am, curbed, DeterministicPlan(options, amount), ee?.TurnManagerRef);
            GD.Print($"[遏制] 无 UI/网关：确定性兜底（按地区序号贪心）移除 {removedFallback} 个（目标 {amount}）");
        }

        /// <summary>解析上下文（按已确定的被遏制者）；无法结算时返回 false（已打日志）。</summary>
        private static bool PrepareFor(EffectEngine ee, int playerId, int amount,
            out AreaManager am, out int curbed, out List<CurbMarkOption> options, out int total)
        {
            am = ee?.TurnManagerRef?.AreaManagerRef;
            curbed = playerId;
            options = null;
            total = 0;
            if (am == null || curbed <= 0)
            {
                GD.Print($"[遏制] ⚠ 跳过：AreaManager={(am == null ? "null" : "ok")}, 被遏制者={curbed}");
                return false;
            }
            if (amount <= 0) amount = 1;

            options = CollectOptions(am, curbed);
            foreach (var o in options) total += o.Removable;

            if (total <= 0)
            {
                GD.Print($"[遏制] 玩家{curbed} 没有任何势力标志可移除（X={amount}）→ 无需结算");
                return false;
            }
            return true;
        }

        /// <summary>X ≥ 该玩家势力标志总数 ⇒ 自动全清（不询问）。返回 true＝已结算完毕。</summary>
        private static bool ApplyAutoClearIfFull(AreaManager am, int curbed, int amount,
            List<CurbMarkOption> options, int total, TurnManager history)
        {
            if (amount < total) return false;
            int removedAll = Apply(am, curbed, DeterministicPlan(options, total), history);
            GD.Print($"[遏制] X={amount} ≥ 玩家{curbed} 的势力标志总数 {total} → 自动全清（不询问），共移除 {removedAll} 个");
            return true;
        }


        /// <summary>联机：下发一次性分配请求（OptionUids=地区、OptionMaxAmounts=每地区上限、Amount=X），回包后权威复检并落地。</summary>
        public static async Task<bool> RemoveExactAsync(EffectEngine ee, int playerId, int amount)
        {
            if (!PrepareFor(ee, playerId, amount, out var areas, out int player, out var options, out int total)
                || total < amount) return false;
            if (total == amount) return Apply(areas, player, DeterministicPlan(options, amount)) == amount;
            return ee.HasGateway && await ResolveViaGatewayAsync(ee, areas, player, amount, options,
                resumeChain: false, requireComplete: true) == amount;
        }

        private static async Task<int> ResolveViaGatewayAsync(EffectEngine ee, AreaManager am, int curbed, int amount,
            List<CurbMarkOption> options, bool resumeChain, bool requireComplete = false)
        {
            var req = new ChoiceRequest
            {
                PlayerId = curbed,
                RequestKind = ChoiceRequest.Kind.CurbMarks,
                Amount = amount,
                OptionUids = options.ConvertAll(o => o.AreaUid),
                OptionMaxAmounts = options.ConvertAll(o => o.Removable),
                OptionLabels = options.ConvertAll(o => $"地区{o.SlotIndex}"),
                Prompt = $"遏制{amount}：请按地区分配要移除的势力标志（每地区上限＝该地区标记数）",
                ForceChoice = true,
            };

            ChoiceResult result = null;
            // 【2026-09·原子操作期间的玩家选择】等待被遏制者回包期间持原子锁（服务端无 View）
            await ee.HoldDecisionAsync(async () =>
            {
                try
                {
                    result = await ee.InputGateway.RequestChoice(curbed, req);
                }
                catch (System.Exception ex)
                {
                    GD.PrintErr($"[遏制] ⚠ 联机分配请求异常：{ex.GetType().Name}: {ex.Message}（按确定性兜底落地）");
                }
            });

            // 服务端逐地区复检并钳制上限。主动确认必须能产生足额的有效分配。
            var plan = new List<(string, int)>();
            int assigned = 0;
            var seen = new HashSet<string>();
            if (result != null && !result.Cancelled && result.SelectedUids != null)
            {
                for (int i = 0; i < result.SelectedUids.Count; i++)
                {
                    string uid = result.SelectedUids[i];
                    int amt = i < result.SelectedAmounts.Count ? result.SelectedAmounts[i] : 0;
                    if (string.IsNullOrEmpty(uid) || amt <= 0) continue;
                    var opt = options.Find(o => o.AreaUid == uid);
                    if (opt == null)
                    {
                        GD.PrintErr($"[遏制] ⛔ 忽略非法地区分配 {uid}（不在下发的候选内）");
                        continue;
                    }
                    if (!seen.Add(uid))
                    {
                        GD.PrintErr($"[遏制] ⛔ 忽略重复地区分配 {uid}");
                        continue;
                    }
                    int take = System.Math.Min(amt, System.Math.Min(opt.Removable, amount - assigned));
                    if (take <= 0) continue;
                    plan.Add((uid, take));
                    assigned += take;
                }
            }

            if (requireComplete && (assigned != amount
                || plan.Any(p => am.GetPowerMark(p.Item1, curbed) < p.Item2))) return 0;

            // 【S06·2026-12-03】**主动确认了但不完整 ⇒ 拒绝落地，不许服务端代玩家补量**。
            //
            // 旧行为：`requireComplete` 缺省 false（普通效果入口），于是玩家"确认 0 个 / 确认少于 X"
            // 会被下面那段兜底逻辑补齐并**真的扣掉标志**——玩家看到的是"我明明没选，标志却少了"。
            // 现在把三种情形分开：
            //  · `result == null`（超时 / 无客户端 / 网关异常）⇒ 保留确定性兜底（不能卡死流程）；
            //  · `result.Cancelled`（玩家关窗）⇒ 同样兜底（"取消"不是一种确认）；
            //  · 主动确认不足量（包括所有提交被拒）⇒ 一个标志都不动。
            bool activeConfirm = result != null && !result.Cancelled;
            if (activeConfirm && assigned != amount)
            {
                GD.PrintErr($"[遏制] ⛔ 主动确认的数量 {assigned} ≠ 目标 {amount} ⇒ 拒绝落地（不代玩家补量、不扣标志）");
                ee?.TurnManagerRef?.NotifyResolutionSettled();
                // 【2026-12-05 修复·S06 漏收尾】**拒绝落地 ≠ 不结束本次等待**：
                // 同步链路径（`Resolve`）已经 `SuspendChainForInput()` 取了决策持锁，
                // 这个分支若直接 return 就没人调 `ContinuePendingChain()` ⇒ 持锁永不释放，
                // 联机表现为整局卡死（`Pass` / `PlayCard` 全被"原子操作中"拒绝）。
                // 拒绝的是"代玩家补量并扣标志"，不是"继续对局"。
                if (resumeChain) ee?.ContinuePendingChain();
                return 0;
            }

            // 取消或未取得回包时按地区序号填充剩余容量。
            if (assigned < amount)
            {
                foreach (var o in options)
                {
                    if (assigned >= amount) break;
                    int already = 0;
                    foreach (var p in plan) if (p.Item1 == o.AreaUid) already += p.Item2;
                    int room = o.Removable - already;
                    if (room <= 0) continue;
                    int take = System.Math.Min(room, amount - assigned);
                    plan.Add((o.AreaUid, take));
                    assigned += take;
                }
            }

            int removed = Apply(am, curbed, plan, ee?.TurnManagerRef);
            GD.Print($"[遏制] 联机分配落地：被遏制者玩家{curbed} 共移除 {removed} 个（目标 {amount}，{(result == null || result.Cancelled ? "回包缺失/取消 → 含兜底" : "按回包")}）");
            // 【A55·联机 UI 刷新】异步落地 ⇒ 主动通知下发快照（否则客户端要等下一条上行才更新）
            ee?.TurnManagerRef?.NotifyResolutionSettled();
            // 同步链路径：分配完成 → 从挂起点续算（释放决策持锁 + 继续后续动作/结算收尾）。
            // 异步链路径（resumeChain=false）：动作链已 `await` 本方法，不需要也不应该再续算。
            if (resumeChain) ee?.ContinuePendingChain();
            return removed;
        }
    }
}
