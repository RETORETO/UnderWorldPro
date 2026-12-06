using System;
using System.Collections.Generic;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 【WM 批B·2026-11-09】**能力图标计数**的唯一判据。
    ///
    /// 卡文出处：
    ///  · WM017 砰！「X 等于该本方角色的［黑刀］和［白刀］能力图标**数量之和**」；
    ///  · WM019 火力压制「若本方角色的［黑刀］与［白刀］图标数量之和**大于**敌方…」；
    ///  · WM073 深渊的呼唤「X 为该角色上［黑眼］和［白眼］能力图标的数量之和**加1**」
    ///    （⚠ 本类只出"和"，**不含** +1 与逐目标取值；那张卡还要 传闻 ＋ 逐目标 X，属机制卡，别在这里加算术）。
    ///
    /// ⚠ **口径不许在这里自创**：本类逐字沿用 DQ020 洛杉矶的既有口径（用户 2026-11-02）——
    ///  · 单张卡的图标数 = **印刷值**（`Investigation`/`Strength`/`Power`…）＋ **授予账本**（`GetAttribute`）；
    ///    例：印刷「黑眼黑眼」= 2，光环再授予一个【黑眼】= 3；
    ///  · 玩家级统计只看**争夺区 / 由其操控 / 正面（非暗藏）/ 角色**——暗藏者不提供图标；
    ///  · 图标名 → 属性走 `EffectEngine.IconToAttribute`；未登记名 **fail-closed**（整条表达式失败），
    ///    绝不能"跳过它按 0 算"——那会让"X=0"与"拼错图标名"变成同一个值。
    ///
    /// 消费者（必须同源，不要各写一份）：
    ///  ① `EffectEngine.CountPlayerIconIcons`（DQ020 伤害的 `图标:` 参数）→ 委托本类；
    ///  ② `EffectValueResolver` 的 `计数:图标:…`；
    ///  ③ `EffectEngine.EvaluateCondition` 的谓词 `本方图标多于敌方`；
    ///  ④ `EffectValueResolver` 的 `计数:图标:…:印刷`（`CountPrintedOnCard`，只印刷不含授予）。
    /// </summary>
    public static class IconCountRule
    {
        /// <summary>
        /// 解析图标清单（`黑刀,白刀` / `黑眼+白眼` / 空格分隔都认）。
        /// 任一图标名未登记 ⇒ 返回 `false`（调用方 fail-closed），并在 `bad` 里带回那个名字。
        /// </summary>
        public static bool TryParseIconList(string iconList, out List<string> icons, out string bad)
        {
            icons = new List<string>();
            bad = null;
            if (string.IsNullOrWhiteSpace(iconList)) { bad = "（空）"; return false; }
            foreach (var raw in iconList.Split(new[] { ',', '，', '+', '＋', ' ', '、' },
                         StringSplitOptions.RemoveEmptyEntries))
            {
                string icon = raw.Trim();
                if (icon.Length == 0) continue;
                if (EffectEngine.IconToAttribute(icon) == null)
                {
                    bad = icon;
                    return false;
                }
                icons.Add(icon);
            }
            if (icons.Count == 0) { bad = "（空）"; return false; }
            return true;
        }

        /// <summary>
        /// 【A2·2026-11-19】**死亡瞬间**的单卡图标数（印刷值 ＋ 死亡时的图标标志数）。
        ///
        /// 为什么需要单开一个方法：死亡触发在**卡已进墓地之后**结算，`MoveToGraveyard` 的
        /// `ResetToBaseState()` 会把 `Counters` 与「授予账本」都清空 ⇒ 普通 `CountOnCard` 读到的是
        /// "印刷 ＋ 0"，CQ021「X＝［白刀］＋［黑刀］图标数量之和」会把本卡自己放的黑刀全丢掉。
        /// 死亡瞬间的标志快照由 `CardManager.ResolveDeath → SnapshotCountersAtDeath()` 抓取（JC124 同一时点）。
        ///
        /// ⚠ **不含运行期授予的图标**：授予账本没有死亡快照（目前没有卡在死亡触发里读"被授予的图标"）。
        ///    将来若出现这种卡文，必须**同时**补 `_attributesAtDeath`，否则会安静少算——
        ///    届时本方法要显式报错而不是继续按"印刷＋标志"给数。
        /// </summary>
        public static int CountOnCardAtDeath(CardInstance card, List<string> icons)
        {
            if (card == null || icons == null || icons.Count == 0) return 0;
            var tmpl = card.PlayerTemplate;
            if (tmpl == null) return 0;
            int total = 0;
            foreach (var icon in icons)
            {
                string attr = EffectEngine.IconToAttribute(icon);
                if (attr == null) continue;
                int markAtDeath = card.CountersAtDeath != null && card.CountersAtDeath.TryGetValue(icon, out int n) ? n : 0;
                total += PrintedIconValue(tmpl, attr) + markAtDeath;
            }
            return total;
        }

        /// <summary>
        /// **单张卡**上指定图标的数量之和（印刷值 ＋ 授予值 ＋ 图标标志数）。
        /// `icons` 必须已由 `TryParseIconList` 校验过。卡为空 ⇒ 0（不是失败）。
        ///
        /// 【A14·2026-11-19 用户裁定】「放置一个［黑刀］**能力图标标志**」＝ "+1 战斗能力图标"，
        /// 标志可以被"复制标志"的效果复制 ⇒ 标志与图标在**数量**上是同一种东西。
        /// 本方法原来只读"印刷 ＋ `GetAttribute` 账本"，而图标标志写在 `Counters`（两条账互不相通），
        /// 于是 CQ021「X＝［白刀］＋［黑刀］图标数量之和」看不见自己放的标志 ⇒ ③④ 彻底脱节。
        /// 现在并读 `IconMarkCount`：不改账本、不动 `Counters`，只在这一个读数口把标志算进来
        /// （搬运/复制标志仍然只动 `Counters`，不会产生第二本账）。
        ///
        /// 【R13·2026-11-19】不再在这里各自拼"印刷 ＋ 授予 ＋ 标志"：单一真相源＝
        /// `CardInstance.CurrentIconCount`（它同时是卡面、对抗属性、7e 转换的输入，并且**含失去层**）。
        /// 拼在这里会让"失去"漏出读数口——XQ030 抹掉的黑白刀仍会被 XQ033 的筛选洗回。
        /// </summary>
        public static int CountOnCard(CardInstance card, List<string> icons)
        {
            if (card == null || icons == null || icons.Count == 0) return 0;
            var tmpl = card.PlayerTemplate;
            if (tmpl == null) return 0;
            int total = 0;
            foreach (var icon in icons)
            {
                string attr = EffectEngine.IconToAttribute(icon);
                if (attr == null) continue;   // 已在校验阶段拦下；双保险不计数
                total += card.CurrentIconCount(attr);   // R14：逐类下限 0 后求和
            }
            return total;
        }

        /// <summary>单张卡上指定图标的数量之和（内部自己解析；解析失败 ⇒ 0，仅供不关心失败原因的展示/日志）。</summary>
        public static int CountOnCard(CardInstance card, string iconList)
            => TryParseIconList(iconList, out var icons, out _) ? CountOnCard(card, icons) : 0;

        /// <summary>
        /// 【NP62·2026-11-17】**只看印刷值**的单卡图标数（不加 `GetAttribute` 授予账本）。
        ///
        /// 卡文出处：XG048「X 为该牌**能力栏内印刷的**［黑刀］和［白刀］能力图标数量之和」——
        /// "能力栏内印刷的"是**卡的物理面**，运行期被光环授予的图标不在其内。
        /// 与 `CountOnCard`（印刷＋授予）分开成两个方法，而不是加个 bool 参数：
        /// 调用点必须一眼看出自己用的是哪一种口径。
        /// </summary>
        /// <summary>只看印刷值的单卡图标数（内部自己解析图标清单；解析失败 ⇒ 0）。</summary>
        public static int CountPrintedOnCard(CardInstance card, string iconList)
            => TryParseIconList(iconList, out var icons, out _) ? CountPrintedOnCard(card, icons) : 0;

        public static int CountPrintedOnCard(CardInstance card, List<string> icons)
        {
            if (card == null || icons == null || icons.Count == 0) return 0;
            var tmpl = card.PlayerTemplate;
            if (tmpl == null) return 0;
            int total = 0;
            foreach (var icon in icons)
            {
                string attr = EffectEngine.IconToAttribute(icon);
                if (attr == null) continue;   // 已在校验阶段拦下；双保险不计数
                total += PrintedIconValue(tmpl, attr);
            }
            return total;
        }

        /// <summary>
        /// **某玩家**所有正面角色身上指定图标的数量之和（含授予）。
        /// 统计范围（逐字沿用 DQ020 口径）：争夺区 ＋ 受该玩家操控 ＋ 正面 ＋ 角色。
        /// </summary>
        public static int CountForPlayer(int playerId, List<string> icons, CardManager cm)
        {
            if (playerId <= 0 || icons == null || icons.Count == 0 || cm == null) return 0;
            int total = 0;
            foreach (var c in cm.GetAllInstances())
            {
                if (c == null || c.IsDying) continue;
                if (c.CurrentZone != CardZone.AreaZone) continue;
                if (c.ControllerId != playerId) continue;
                if (c.IsCovert) continue;                       // 暗藏者的效果休眠，不提供图标
                var tmpl = c.PlayerTemplate;
                if (tmpl == null || (tmpl.CategoryFlag & CardCategory.Character) == 0) continue;
                total += CountOnCard(c, icons);
            }
            return total;
        }

        /// <summary>玩家级统计的字符串入口（解析失败 ⇒ 0；调用方须自己先判失败，见 `TryParseIconList`）。</summary>
        public static int CountForPlayer(int playerId, string iconList, CardManager cm)
            => TryParseIconList(iconList, out var icons, out _) ? CountForPlayer(playerId, icons, cm) : 0;

        /// <summary>属性名 → 模板印刷值（含防御图标，无防御哨兵按零个印刷图标计）。</summary>
        private static int PrintedIconValue(Script.Data.Cards.PlayerCardData tmpl, string attr)
        {
            switch (attr)
            {
                case "调查": return tmpl.Investigation;
                case "先手调查": return tmpl.FirstStrikeInvestigation;
                case "战斗": return tmpl.Strength;
                case "先手战斗": return tmpl.FirstStrikeStrength;
                case "势力": return tmpl.Power;
                case "先手势力": return tmpl.FirstStrikePower;
                case "防御": return Math.Max(0, tmpl.Defense);
                default: return 0;
            }
        }
    }
}
