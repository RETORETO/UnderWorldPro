using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 【NP61·2026-11-18】`计数:操控:阵营:子类别列表[:排除自身]`
    /// —— **某玩家所操控的、具有指定子类别（任一）的对象数量**。
    ///
    /// 与 `计数:区域:…`（`ScopedZoneCountRule`）的分工，是本写法存在的**唯一理由**：
    /// 区域计数问的是"**某个区域内**有几张卡"，而卡文问的是"**你操控的**有几个"——
    /// 后者跨区域，且其中一类对象（虚拟附属，`VirtualAttachments`）**根本不是卡实例**。
    /// 用区域计数拼的话，出题人得给"争夺区角色 ＋ 附属区附属 ＋ 计分区虚拟附属"各写一条再相加，
    /// 而取值表达式不支持任意加法组合 ⇒ 卡文写不出来。
    ///
    /// 统计口径（三类，每卡/每虚拟附属**只计 1 次**）：
    ///  ① **争夺区**：正面（非暗藏者）、非隐藏、非濒死的**角色**（`EffectiveCategoryFlag` 含 Character）；
    ///  ② **附属区**：该玩家的**附属**（含结附在角色/秘社/地区上的，均在 `AttachedZone`）；
    ///  ③ **计分区**：`VirtualAttachments.IsActive` 生效的虚拟附属（按声明串匹配子类别）。
    ///
    /// 🔴 不含"秘社"与"手牌/墓地/牌库"——卡文说"你所操控的 X"，操控指的是场上/计分的持久物；
    /// 秘社是每方一张的规则物，不是"你操控的附属/角色"。需要数秘社请用 `计数:区域:秘社:…`。
    ///
    /// 子类别段：逗号＝**OR**（"互联网,媒体,工程师"＝三类任一命中），空段＝不限；
    /// 有逗号但含空项 ⇒ fail-closed（防 `"互联网, ,媒体"` 静默变成"不限"）。
    /// 消费方：WM006「X 等于你所操控的其他互联网、媒体、工程师数量之和」（本批同时接通 CQ039 的虚拟附属）。
    /// </summary>
    public static class ControlledPermanentCountRule
    {
        public static EffectValueResolver.ValueEvalResult Evaluate(string[] p,
            in EffectValueResolver.ValueContext ctx, out int value, out string reason)
        {
            value = 0;
            reason = null;
            if (p == null) return Fail("操控计数段为空", out reason);
            if (p.Length is not (4 or 5)) return Fail("操控计数须为四段或五段", out reason);
            if (ctx.ZoneManager == null) return Fail("缺少区域管理器", out reason);
            if (ctx.Source == null || ctx.Source.ControllerId is not (1 or 2))
                return Fail("来源卡没有有效控制者", out reason);

            string side = (p[2] ?? "").Trim();
            if (side is not ("本方" or "自己" or "敌方" or "对手" or "双方"))
                return Fail($"未登记的阵营「{side}」（支持 本方/敌方/双方）", out reason);

            bool excludeSelf = false;
            if (p.Length == 5)
            {
                if ((p[4] ?? "").Trim() != "排除自身") return Fail("未登记的计数修饰：" + p[4], out reason);
                excludeSelf = true;
            }

            string[] subs = ParseSubs(p[3], out string bad);
            if (bad != null) return Fail(bad, out reason);

            int self = ctx.Source.ControllerId;
            for (int pid = 1; pid <= 2; pid++)
            {
                bool friendly = pid == self;
                if ((side is "本方" or "自己") && !friendly) continue;
                if ((side is "敌方" or "对手") && friendly) continue;

                // ① 争夺区：正面角色
                foreach (var c in ctx.ZoneManager.GetZoneCards(CardZone.AreaZone, pid))
                {
                    if (c == null || c.IsHidden || c.IsDying || c.IsCovert) continue;
                    if (excludeSelf && ReferenceEquals(c, ctx.Source)) continue;
                    if ((c.EffectiveCategoryFlag & CardCategory.Character) == 0) continue;
                    if (!SubsHit(c, subs)) continue;
                    value++;
                }

                // ② 附属区：潜伏的地区附属只具有暗藏者身份。
                foreach (var c in ctx.ZoneManager.GetZoneCards(CardZone.AttachedZone, pid))
                {
                    if (c == null || c.IsHidden || c.IsDying || c.IsCovert) continue;
                    if (excludeSelf && ReferenceEquals(c, ctx.Source)) continue;
                    if ((c.EffectiveCategoryFlag & CardCategory.Attachment) == 0) continue;
                    if (!SubsHit(c, subs)) continue;
                    value++;
                }

                // ③ 计分区：虚拟附属（不是卡实例，故不参与上面两轮的类别判定）
                value += VirtualAttachments.CountFor(ctx.ZoneManager, pid, subs,
                    excludeSelf ? ctx.Source : null);
            }

            return EffectValueResolver.ValueEvalResult.Ok;
        }

        /// <summary>
        /// 解析子类别段：空串 / 缺失 ⇒ 不限（返回空数组）。
        /// 含空项（`"互联网,,媒体"`）⇒ `bad` 非空，调用方 fail-closed。
        /// </summary>
        private static string[] ParseSubs(string raw, out string bad)
        {
            bad = null;
            if (string.IsNullOrWhiteSpace(raw)) return System.Array.Empty<string>();
            var parts = raw.Split(',');
            var res = new System.Collections.Generic.List<string>(parts.Length);
            foreach (var part in parts)
            {
                string s = part.Trim();
                if (s.Length == 0) { bad = $"子类别列表有空项：「{raw}」"; return null; }
                res.Add(s);
            }
            return res.ToArray();
        }

        private static bool SubsHit(CardInstance c, string[] subs)
        {
            if (subs.Length == 0) return true;
            foreach (var s in subs)
                if (c.HasSubCategory(s)) return true;
            return false;
        }

        private static EffectValueResolver.ValueEvalResult Fail(string text, out string reason)
        {
            reason = text;
            return EffectValueResolver.ValueEvalResult.Fail;
        }
    }
}
