using System;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 【P1】玩家级费用修正的"过滤串"匹配器（**服务端与客户端共用的唯一实现**）。
    ///
    /// 背景：`Effects` 里"下一张某类牌费用-N"的限定条件远超"卡名/组织"两种（如"具【血】图标的牌"
    /// "装备牌""灾难牌"）。若让服务端 `EffectEngine.GetCostModification` 与客户端减费显示各写一份匹配，
    /// 就会出现"客户端显示 -1、服务端按 -0 结算"的两套逻辑（本项目 P0~P2 治理的同一类问题）。
    /// 故匹配规则集中在本类，两端都调它：服务端传入本局权威实例，客户端传入快照投影实例。
    ///
    /// 过滤串语法（**向后兼容**：无前缀的普通串保持旧语义）：
    /// | 写法 | 语义 |
    /// |---|---|
    /// | 空串 | 全匹配（任意牌） |
    /// | `帷幕守望` | 旧语义：**卡名包含**该串 **或** Organization 等于该串 |
    /// | `组织:王座会` | 仅 Organization 相等 |
    /// | `子类别:装备` | 当前子类别含该值（含运行时授予） |
    /// | `域:Blood` / `域:血` | 具有指定魔法领域图标（枚举名或中文均可） |
    /// | `有域图标` | 具有任意魔法领域图标（对应 JC112「具有魔法领域图标的牌」） |
    /// | `费用:>=6` | **印刷费用**满足该比较（`>=`/`<=`/`>`/`<`/`=`，读 `PlayerTemplate.Cost`） |
    /// | `副名:“猛禽”战术小组` | **副名（子卡名）整串相等**（读 `BaseCardData.SubCardName`；WM013 用） |
    /// </summary>
    public static class CostModFilter
    {
        /// <summary>过滤串前缀（带前缀的走新语义，其余走旧语义）。</summary>
        public const string OrgPrefix = "组织:";
        public const string SubCategoryPrefix = "子类别:";
        public const string DomainPrefix = "域:";
        public const string HasAnyDomainToken = "有域图标";
        /// <summary>
        /// 【NP61·2026-11-17】**印刷费用区间**：`费用:>=6` / `费用:<=3` / `费用:>2` / `费用:<5` / `费用:=4`。
        /// 卡文出处：XG039「每回合中你所打出或付费翻面的第一张**印刷费用大于或等于6**的牌，其所需费用减少2」。
        /// 读 `PlayerTemplate.Cost`（**印刷**费用，与卡文"印刷费用"逐字一致；减费后的实际支付额不参与筛选）。
        /// 实例为空或表达式拼错 ⇒ **不命中**（fail-closed，防"写错就全匹配"静默放大减费）。
        /// </summary>
        public const string CostPrefix = "费用:";
        /// <summary>
        /// 【WM 十问·D02·2026-11-28】**副名（子卡名）相等**：`副名:“猛禽”战术小组`。
        ///
        /// 卡文出处：WM013 指挥车“鹫堡”「每个回合中你所打出或付费现身的第一张**副名为“猛禽”战术小组**的牌，
        /// 其所需费用减少2」。此前 `CostModFilter` 只支持 组织／子类别／域／印刷费用，副名选不出来
        /// ⇒ 该段整条落不了地（`原语需求-WM.md` §二十一）。
        /// 判据＝`BaseCardData.SubCardName` **整串相等**（含中文引号，与 `.tres` 里存的值逐字一致）；
        /// 与 `DeckSearchFilter` 的 `副名:` 同一事实源，只是这里不走"含 `;` 才转投检索筛选"的旧通道。
        /// </summary>
        public const string SubNamePrefix = "副名:";
        /// <summary>
        /// 判断某条费用修正的过滤串是否命中一张牌。
        /// </summary>
        /// <param name="filterText">过滤串（见类注释语法表）。</param>
        /// <param name="inst">待判定的卡实例（可为 null：此时仅能按卡名/组织判定，新语义一律不命中）。</param>
        /// <param name="cardName">卡名（可空）。</param>
        /// <param name="organization">组织/阵营（可空）。</param>
        public static bool Matches(string filterText, CardInstance inst, string cardName, string organization)
        {
            if (string.IsNullOrEmpty(filterText)) return true;   // 空串=全匹配

            // 【P1】`|` 分段 = **或**语义（如卡文"【鸣钟教派】牌**或**具有【血】图标的牌"）。
            // 若不拆段而整体比对，同一张牌会被两条不同条件重复命中 → 减费叠加（规则上不应叠加）。
            if (filterText.IndexOf('|') >= 0)
            {
                foreach (var seg in filterText.Split('|'))
                    if (MatchesSingle(seg, inst, cardName, organization)) return true;
                return false;
            }
            return MatchesSingle(filterText, inst, cardName, organization);
        }

        /// <summary>单段过滤串匹配（不含 `|` 或语义）。</summary>
        private static bool MatchesSingle(string filterText, CardInstance inst, string cardName, string organization)
        {
            if (string.IsNullOrEmpty(filterText)) return true;
            string org = organization ?? inst?.PlayerTemplate?.Organization ?? "";

            if (filterText.StartsWith(OrgPrefix, StringComparison.Ordinal))
                return string.Equals(org, filterText.Substring(OrgPrefix.Length), StringComparison.Ordinal);

            if (filterText.StartsWith(SubNamePrefix, StringComparison.Ordinal))
            {
                if (inst == null) return false;
                string subName = filterText.Substring(SubNamePrefix.Length).Trim();
                return !string.IsNullOrEmpty(subName)
                    && string.Equals(inst.PlayerTemplate?.SubCardName ?? "", subName, StringComparison.Ordinal);
            }

            if (filterText.Contains(';'))
                return inst != null && DeckSearchFilter.Matches(filterText, inst);

            if (filterText.StartsWith(SubCategoryPrefix, StringComparison.Ordinal))
            {
                if (inst == null) return false;
                string sub = filterText.Substring(SubCategoryPrefix.Length);
                return !string.IsNullOrEmpty(sub) && inst.HasSubCategory(sub);
            }

            if (filterText.StartsWith(DomainPrefix, StringComparison.Ordinal))
            {
                if (inst == null) return false;
                if (!TryParseDomain(filterText.Substring(DomainPrefix.Length), out var want)) return false;
                // 实例领域优先（含运行时授予），回退模板印刷领域
                if (inst.HasMagicDomain(want)) return true;
                var tmplDomains = inst.PlayerTemplate?.MagicDomains;
                if (tmplDomains == null) return false;
                foreach (var d in tmplDomains)
                    if (d == want) return true;
                return false;
            }

            if (string.Equals(filterText, HasAnyDomainToken, StringComparison.Ordinal))
                return inst != null && inst.HasAnyMagicDomainIcon;

            // 【NP61】印刷费用区间（`费用:>=6` 等）——读模板印刷费用，不看减费后的实际支付额
            if (filterText.StartsWith(CostPrefix, StringComparison.Ordinal))
            {
                if (inst?.PlayerTemplate == null) return false;
                string expr = filterText.Substring(CostPrefix.Length).Trim();
                int cost = inst.PlayerTemplate.Cost;
                if (expr.StartsWith(">=", StringComparison.Ordinal))
                    return Script.IO.WebSafeText.TryParseInt(expr.Substring(2).Trim(), out int ge) && cost >= ge;
                if (expr.StartsWith("<=", StringComparison.Ordinal))
                    return Script.IO.WebSafeText.TryParseInt(expr.Substring(2).Trim(), out int le) && cost <= le;
                if (expr.StartsWith(">", StringComparison.Ordinal))
                    return Script.IO.WebSafeText.TryParseInt(expr.Substring(1).Trim(), out int gt) && cost > gt;
                if (expr.StartsWith("<", StringComparison.Ordinal))
                    return Script.IO.WebSafeText.TryParseInt(expr.Substring(1).Trim(), out int lt) && cost < lt;
                if (expr.StartsWith("=", StringComparison.Ordinal))
                    return Script.IO.WebSafeText.TryParseInt(expr.Substring(1).Trim(), out int eq) && cost == eq;
                return false;   // 没写比较符 ⇒ fail-closed（不按"等于"猜）
            }

            // 旧语义：卡名包含 **或** Organization 相等
            if (!string.IsNullOrEmpty(cardName) && cardName.Contains(filterText)) return true;
            return !string.IsNullOrEmpty(org) && string.Equals(org, filterText, StringComparison.Ordinal);
        }

        /// <summary>领域名解析：接受枚举名（Mind/Divine/Star/Death/Blood）与中文（心/圣/星/死/血）。</summary>
        public static bool TryParseDomain(string text, out MagicDomain domain)
        {
            domain = MagicDomain.Mind;
            if (string.IsNullOrEmpty(text)) return false;
            if (Enum.TryParse(text, ignoreCase: true, out MagicDomain parsed) && Enum.IsDefined(typeof(MagicDomain), parsed))
            {
                domain = parsed;
                return true;
            }
            switch (text)
            {
                case "心": case "心灵": domain = MagicDomain.Mind; return true;
                case "圣": case "神圣": domain = MagicDomain.Divine; return true;
                case "星": case "星空": domain = MagicDomain.Star; return true;
                case "死": case "死亡": domain = MagicDomain.Death; return true;
                case "血": case "鲜血": domain = MagicDomain.Blood; return true;
                default: return false;
            }
        }
    }
}
