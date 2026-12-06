using System.Collections.Generic;
using Godot;
using Script.Net;

namespace Script.Manager
{
    /// <summary>【NP79】"按地区分配一个总量"的一个候选（＝一个地区）。</summary>
    public sealed class AreaAllocationOption
    {
        /// <summary>地区 UID（= `AreaManager` 的 AREASLOT 键）。</summary>
        public string AreaUid = "";
        /// <summary>地区序号（1-based，用于文案"地区2"）；0＝未注册地区。</summary>
        public int SlotIndex;
        /// <summary>该地区本次允许的最大数量（逐地区上限）。</summary>
        public int Cap = 1;
        /// <summary>给玩家看的地区名（"地区2"）。</summary>
        public string Label = "";
    }

    /// <summary>
    /// 【NP79·2026-11-21】按地区分配一个总量（CQ014②「在至多三个目标地区上生成至多三个邪教徒角色指示物」）。
    ///
    /// 与 `CurbRule` 的分工（**别合并**）：
    ///  · `CurbRule` 是"遏制 X"的**规则**（移除谁的本方势力标志、X ≥ 总数自动全清），它的分配窗只是执行手段；
    ///  · 本类**只做分配这件事**（候选 / 确定性分配 / 回包复检），不碰任何具体规则语义 ⇒ 生成指示物、
    ///    以后"在每个目标地区放置 N 个标志"之类都可以复用，而 `CurbRule` 的自动全清/被遏制者解析不适用。
    ///
    /// 语义（用户 2026-11-21 裁定：CQ014② 的「至多三个」）：
    ///  · `total` ＝ **合计上限**（至多），不是"恰好"；`min` ＝ 合计下限（0＝可以一个都不分配）；
    ///  · 每个地区 0..`Cap`，`Cap` 由调用方给（生成指示物时＝合计上限，因为"同一地区放满 N 个"是合法的）；
    ///  · 地区数不需要单独约束：每地区至少 1 个、合计 ≤ total ⇒ **地区数 ≤ total 自动成立**
    ///    （CQ014②「至多三个目标地区」+「至多三个指示物」因此只用一个数就够，不必再造"地区数上限"位）。
    /// </summary>
    public static class AreaAllocationRule
    {
        /// <summary>候选地区：场上**全部已注册地区**（按地区序号升序）。每地区上限＝`perAreaCap`（钳到 ≥1）。</summary>
        public static List<AreaAllocationOption> CollectOptions(AreaManager am, int perAreaCap)
        {
            var list = new List<AreaAllocationOption>();
            if (am?.GetOrderedAreaUids() == null) return list;
            int cap = perAreaCap > 0 ? perAreaCap : 1;
            foreach (var uid in am.GetOrderedAreaUids())
            {
                if (string.IsNullOrEmpty(uid)) continue;
                int slot = am.GetSlotIndex(uid);
                if (slot <= 0) continue;      // 未注册地区不进候选（与 `MultiTargetSlots.IsLegal` 的"地区不存在"同口径）
                list.Add(new AreaAllocationOption
                {
                    AreaUid = uid,
                    SlotIndex = slot,
                    Cap = cap,
                    Label = $"地区{slot}",
                });
            }
            return list;
        }

        /// <summary>
        /// 确定性分配（无 UI / 无网关，或回包不可用时的兜底）：**按地区序号每个地区各 1 个**，取到目标量为止。
        ///
        /// 目标量取 **`min` 优先**（`min &gt; 0` 时＝最少合法量），否则取 `total`：
        /// "至多"类效果（CQ014②）玩家既没作答、也没法再问的情况下，替玩家做**最小合法**的那一件事
        /// 比替他铺满 3 个更可解释——铺满等于替他做了他没做的选择，而"少生成"不会给他额外收益。
        /// "恰好"类调用方（`min == total`）不受影响，仍按 `total` 分配。
        ///
        /// 为什么不是 `CurbRule` 那种"贪心填满第一个地区"：遏制是把一堆标志**减掉**，集中在哪个地区无所谓；
        /// 而"在至多 N 个地区上生成"里铺开（1/1/1）更符合"至多 N 个地区"的语感，也更容易在日志里核对。
        /// </summary>
        public static List<(string areaUid, int amount)> DeterministicPlan(
            List<AreaAllocationOption> options, int total, int min)
        {
            var plan = new List<(string, int)>();
            int want = min > 0 ? (total > 0 ? System.Math.Min(min, total) : min) : total;
            if (options == null || want <= 0) return plan;
            foreach (var o in options)
            {
                if (plan.Count >= want) break;
                if (o == null || string.IsNullOrEmpty(o.AreaUid) || o.Cap <= 0) continue;
                plan.Add((o.AreaUid, 1));
            }
            return plan;
        }

        /// <summary>
        /// 权威复检回包：只接受候选内、不重复、逐地区不超过 `Cap` 的项，合计**钳制**到 `total`。
        /// 返回 `null` ＝ 回包不可用（取消/超时/一项都不合法/合计低于 `min`）⇒ 调用方走 <see cref="DeterministicPlan"/>。
        ///
        /// 为什么"超量"是钳制而"低于下限"是作废：超量是玩家多点了几下（服务端必须按上限执行，
        /// 但不能因此让整条动作白做）；低于下限则是"这个选择没有满足卡文要求的至少一次"，
        /// 与"没有回包"同性质，交给确定性兜底比替玩家硬凑更可解释。
        /// </summary>
        public static List<(string areaUid, int amount)> ValidateReply(
            List<AreaAllocationOption> options, ChoiceResult result, int total, int min)
        {
            if (options == null || options.Count == 0) return null;
            if (result == null || result.Cancelled || result.SelectedUids == null) return null;

            var plan = new List<(string, int)>();
            var seen = new HashSet<string>();
            int assigned = 0;
            for (int i = 0; i < result.SelectedUids.Count; i++)
            {
                string uid = result.SelectedUids[i];
                int amount = (i < result.SelectedAmounts.Count) ? result.SelectedAmounts[i] : 0;
                if (string.IsNullOrEmpty(uid) || amount <= 0) continue;
                var opt = options.Find(o => o.AreaUid == uid);
                if (opt == null)
                {
                    GD.PrintErr($"[地区分配] ⛔ 忽略非法地区 {uid}（不在下发的候选内）");
                    continue;
                }
                if (!seen.Add(uid))
                {
                    GD.PrintErr($"[地区分配] ⛔ 忽略重复地区 {uid}");
                    continue;
                }
                int take = System.Math.Min(amount, opt.Cap);
                if (total > 0) take = System.Math.Min(take, total - assigned);
                if (take <= 0) continue;
                plan.Add((uid, take));
                assigned += take;
                if (total > 0 && assigned >= total) break;
            }

            if (assigned < min)
            {
                GD.Print($"[地区分配] 回包合计 {assigned} < 下限 {min}（取消={result.Cancelled}）→ 视为无效，走确定性兜底");
                return null;
            }
            return plan;
        }
    }
}
