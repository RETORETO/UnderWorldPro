using System;
using System.Collections.Generic;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 【P2】牌库检索筛选器（Search 动词用）：把一段紧凑文本解析成"可匹配一张牌"的条件集合。
    ///
    /// 语法：`;` 分段之间是 **AND**，段内 `,` 是 **OR**（同一字段的多取值）。
    /// 支持字段（大小写/空格容忍）：
    /// | 写法 | 含义 |
    /// |---|---|
    /// | `费用&lt;=2` / `费用&gt;=3` | 印刷费用区间（`PlayerTemplate.Cost`） |
    /// | `子类别:法术,书籍` | 当前子类别（含运行时授予）任一中选 |
    /// | `类别:角色` / `类别:附属` / `类别:事务` | 卡类别（`CardCategory`） |
    /// | `关键字:灵体` | 运行时授予 ∪ 模板固有声明 |
    /// | `组织:王座会` | `Organization` 相等 |
    /// | `派系:红` / `颜色:黑` | 卡牌颜色（`PlayerCardData.Colors`，多色任一命中；`中立`＝棕） |
    /// | `独有`（无值标志段） | `PlayerTemplate.UniqueField` **非空**＝独有牌（用户口径；秘社检索"【X】独有牌"＝`独有;组织:X`） |
    /// | `卡名:某卡` | 卡名**包含** |
    /// | `名称:某卡` | 卡名**完全相等**（卡文「名为 X 的牌」；`卡名:` 会把「X（女）」一并命中） |
    /// | `朝向:暗藏` / `朝向:正面` | 当前**朝向**（暗藏者 / 正面角色）；DQ002 佛罗伦萨"由其操控的暗藏者" |
    /// | `!<段>` | 对**该段取反**：`!子类别:人类` ＝「非人类」（DQ003 京都「所有非人类角色」）。 |
    /// 空串 = 全匹配（对应 JC131「寻找一张牌」）。
    ///
    /// 未知字段会让整条筛选**不通过并打日志**（fail-closed，避免"写错字段名 → 静默匹配全库"）。
    /// </summary>
    public static class DeckSearchFilter
    {
        /// <summary>该类筛选是否命中该卡。</summary>
        /// <param name="sameNameRef">
        /// 【NP77·2026-11-21·CQ015②】`同名` 段的**参照卡**（"与某个对象同名"）。
        /// 卡文「从其操控者的…寻找至多三张**同名**的角色牌」——参照对象由**运行期**决定
        /// （＝上一条动作的产物，用户 2026-11-21 裁定 Q3：与被消灭的目标角色同名），
        /// 作者写卡时不可能知道玩家会选哪个角色，故无法用字面 `名称:` 顶替。
        /// 传 null 时 `同名` 段**一律不命中**（fail-closed：宁可零候选，也不许退化成全匹配）。
        /// </param>
        /// <param name="frozenSubCategories">
        /// 【2026-12-01·WM035】**冻住的子类别集合**：给了它就只认这一份，不再读卡的实时集合。
        ///
        /// 用途只有一个——死亡触发的**事件卡门禁**（`EffectData.EventCardFilter`）：同批同时死亡里
        /// 「宿主」这类类别可能来自光环（WM035 给本方人类加「宿主」），光源先离场时光环已撤、
        /// 死者的实时类别被清 ⇒ 门禁读实时就把这条触发静默吞掉（收集结果取决于冲刷顺序，违反 §10.2）。
        /// 调用方（`TriggerRegistry.MatchesEventCardGate`）从 `DeathBatchSnapshot` 取批次开始时的事实。
        /// 缺省 null ⇒ 逐字沿用旧的实时读取，其它所有筛选/目标判定零变化。
        /// </param>
        /// <param name="useAreaCharacterIdentity">争夺区挑选中，「类别:角色」按当前正面角色身份判定。</param>
        public static bool Matches(string filter, CardInstance card, CardInstance sameNameRef = null,
            Func<string, bool> keywordMatches = null,
            System.Collections.Generic.IReadOnlyCollection<string> frozenSubCategories = null,
            bool useAreaCharacterIdentity = false)
        {
            if (card == null) return false;
            if (string.IsNullOrWhiteSpace(filter)) return true;   // 空串=全匹配

            // 【BH 批2·BH009】支持顶层 `|` 跨字段 OR（如 `类别:角色|子类别:装备`），
            // 每个分支内仍按 `;` 做 AND（优先级 `;` 高于 `|`）；无 `|` 时与既有逻辑完全一致。
            if (filter.Contains('|'))
            {
                bool anyClause = false;
                foreach (var rawBranch in filter.Split('|'))
                {
                    var branch = rawBranch.Trim();
                    if (branch.Length == 0) continue;
                    anyClause = true;
                    if (MatchAndClause(branch, card, sameNameRef, keywordMatches, frozenSubCategories, useAreaCharacterIdentity, logMiss: false))
                        return true;
                }
                if (anyClause)
                    Godot.GD.Print($"[DeckSearchFilter] 未命中任一 OR 分支：卡={card.PlayerTemplate?.CardName} 筛选='{filter}'");
                return false;
            }

            return MatchAndClause(filter, card, sameNameRef, keywordMatches, frozenSubCategories, useAreaCharacterIdentity, logMiss: true);
        }

        internal static bool IsUnique(CardInstance card) =>
            !string.IsNullOrWhiteSpace(card?.PlayerTemplate?.UniqueField);

        private static bool MatchAndClause(string clause, CardInstance card, CardInstance sameNameRef,
            Func<string, bool> keywordMatches,
            System.Collections.Generic.IReadOnlyCollection<string> frozenSubCategories,
            bool useAreaCharacterIdentity, bool logMiss)
        {
            foreach (var rawSeg in clause.Split(';'))
            {
                var seg = rawSeg.Trim();
                if (seg.Length == 0) continue;
                if (!MatchSegment(seg, card, sameNameRef, keywordMatches, frozenSubCategories, useAreaCharacterIdentity))
                {
                    if (logMiss)
                        Godot.GD.Print($"[DeckSearchFilter] 未命中：卡={card.PlayerTemplate?.CardName} 段='{seg}'");
                    return false;
                }
            }
            return true;
        }

        private static bool MatchSegment(string seg, CardInstance card, CardInstance sameNameRef,
            Func<string, bool> keywordMatches,
            System.Collections.Generic.IReadOnlyCollection<string> frozenSubCategories, bool useAreaCharacterIdentity)
        {
            // 【DQ003 京都·2026-11】段前缀 `!` ＝ 对**该段**取反（卡文「所有**非**人类角色」）。
            // 只对**能解析**的段取反：字段名拼错时仍按 fail-closed 返回 false——
            // 绝不能因为"取反"把一条拼错的筛选变成"全匹配"（那会让"非人类"误伤全场）。
            if (seg.Length > 1 && seg[0] == '!')
            {
                string inner = seg.Substring(1).Trim();
                if (!IsParseableSegment(inner))
                {
                    Godot.GD.Print($"[DeckSearchFilter] ⚠ 取反段 '{seg}' 的内层无法解析 → 视为不通过（fail-closed）");
                    return false;
                }
                // 【NP77】取反段内的 `同名` 同样要拿参照卡，否则 `!同名` 恒等于"全匹配"。
                return !MatchSegmentCore(inner, card, sameNameRef, keywordMatches, frozenSubCategories, useAreaCharacterIdentity);
            }
            return MatchSegmentCore(seg, card, sameNameRef, keywordMatches, frozenSubCategories, useAreaCharacterIdentity);
        }

        /// <summary>
        /// 【DQ003】判断一个筛选段**是否可解析**（只判字段名/写法合法性，不判是否命中该卡）。
        /// 供 `!` 取反用：无法解析必须保持 fail-closed，而不是"取反成 true"。
        /// </summary>
        private static bool IsParseableSegment(string seg)
        {
            if (string.IsNullOrWhiteSpace(seg)) return false;
            if (seg == "独有" || seg == "独有牌") return true;
            if (seg == "无领域" || seg == "无魔法领域") return true;
            // 【NP77·2026-11-21】`同名` 段：无值（`同名`）或带一句说明（`同名:上一条动作卡`）都合法。
            if (seg == "同名" || seg.StartsWith("同名:", StringComparison.Ordinal)) return true;
            if (TryParseCost(seg, "<=", out _)) return true;
            if (TryParseCost(seg, ">=", out _)) return true;
            if (TryParseCost(seg, "=", out _)) return true;
            // 【NP25·2026-11-20】严格比较（`费用<X` / `费用>X`）—— 与 `MatchSegmentCore` 同名分支成对存在。
            if (TryParseCost(seg, "<", out _)) return true;
            if (TryParseCost(seg, ">", out _)) return true;
            int colon = seg.IndexOf(':');
            if (colon <= 0) return false;
            string field = seg.Substring(0, colon).Trim();
            if (field is "图标" or "实际图标")
                return IconCountRule.TryParseIconList(seg.Substring(colon + 1).Trim(), out _, out _);
            foreach (var known in KnownFields)
                if (string.Equals(known, field, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>`IsParseableSegment` 认得的字段名（新增字段时**两处**都要改）。</summary>
        private static readonly string[] KnownFields =
        {
            "子类别", "类别", "关键字", "组织", "卡名", "名称", "独有卡名", "副名", "派系", "颜色", "图标", "实际图标", "领域", "朝向",
        };

        private static bool MatchSegmentCore(string seg, CardInstance card, CardInstance sameNameRef,
            Func<string, bool> keywordMatches,
            System.Collections.Generic.IReadOnlyCollection<string> frozenSubCategories, bool useAreaCharacterIdentity)
        {
            var tmpl = card.PlayerTemplate;

            // 费用区间：费用<=N / 费用>=N（也接受 <= / >= 与全角写法）
            if (TryParseCost(seg, "<=", out int maxCost)) return tmpl != null && tmpl.Cost <= maxCost;
            if (TryParseCost(seg, ">=", out int minCost)) return tmpl != null && tmpl.Cost >= minCost;
            if (TryParseCost(seg, "=", out int eqCost)) return tmpl != null && tmpl.Cost == eqCost;
            // 【NP25·2026-11-20·XG021】严格比较（`费用<X`＝「印刷费用**小于**X」）。顺序必须在 `<=`/`>=`
            // 之后：`TryParseCost` 取 `IndexOf(op)` 首个命中，`费用<=3` 用 `"<"` 去解析会得到 `=3`（parse 失败）
            // ⇒ 不会误吃；反过来先判 `"<"` 也不会错，但排在后面更直观。
            if (TryParseCost(seg, "<", out int ltCost)) return tmpl != null && tmpl.Cost < ltCost;
            if (TryParseCost(seg, ">", out int gtCost)) return tmpl != null && tmpl.Cost > gtCost;

            // 【A57·独有牌】`独有`（无值标志段）→ `PlayerTemplate.UniqueField` 非空即为"独有牌"。
            // 用户口径（2026-09）：**UniqueField 不为空就是独有卡**（该字段由卡表数据回填）。
            // 用于秘社检索，如 MSJC001『帷幕守望』行动4「寻找一张【帷幕守望】独有牌」＝ `独有;组织:帷幕守望`。
            if (seg == "独有" || seg == "独有牌") return IsUnique(card);

            // 【LC 秘社批2·2026-11-08·MSLC06②】`无领域`（无值标志段）——「**不具有魔法领域图标**的角色」。
            // 卡文：「选择不具有魔法领域图标的目标本方人类角色」。
            // 口径与 `领域:X` 互为反面：'领域' 是"含有该领域"，本段是"一个领域都没有"。
            // 哨兵值 `[-1]`（卡池里"无领域"卡用它）与空数组都算没有魔法领域。
            if (seg == "无领域" || seg == "无魔法领域") return !HasAnyMagicDomain(card);

            // 【NP77·2026-11-21·CQ015②】`同名`／`同名:上一条动作卡` —— 与**参照卡卡名完全相等**。
            // 与 `名称:X` 的分工：`名称:` 的值是**字面**卡名（作者写死），本段的值是**说明文字**，
            // 真正的比较对象由运行期传入的 `sameNameRef` 决定（CQ015 的参照＝被消灭的目标角色）。
            // 参照缺失 ⇒ **不命中**（fail-closed）：宁可零候选，也不能退化成"库里的牌全同名"。
            if (seg == "同名" || seg.StartsWith("同名:", StringComparison.Ordinal))
            {
                if (sameNameRef == null)
                {
                    Godot.GD.Print("[DeckSearchFilter] ⚠ `同名` 段缺少参照卡（调用方未传 sameNameRef）→ 不命中（fail-closed）");
                    return false;
                }
                string wantName = sameNameRef.PlayerTemplate?.CardName ?? "";
                if (string.IsNullOrEmpty(wantName)) return false;
                return string.Equals(tmpl?.CardName ?? "", wantName, StringComparison.Ordinal);
            }

            int colon = seg.IndexOf(':');
            if (colon <= 0) { Godot.GD.Print($"[DeckSearchFilter] ⚠ 无法解析筛选段 '{seg}'（缺字段名或分隔符）→ 视为不通过"); return false; }
            string field = seg.Substring(0, colon).Trim();
            var values = seg.Substring(colon + 1).Split(',');

            switch (field)
            {
                case "子类别":
                    foreach (var v in values)
                    {
                        string sub = v.Trim();
                        // 牌库中的实例可能尚未 Initialize（CurrentSubCategories 为空），故回落到模板静态子类别。
                        // 【P3·K4】**实例已初始化**（当前集合非空）时**不再回落**：JC036 初拥会把"人类"从实例
                        // 当前类别里改写掉，若仍按模板匹配，`子类别:人类` 类筛选/目标筛选会与 `HasSubCategory` 分叉。
                        // 【XQ 批M】"是否已初始化"也要把**外部改写**算进去（XQ015 让牌库里的牌具有吸血鬼/奴仆类别）。
                        bool initialized = card.CurrentSubCategories != null && card.CurrentSubCategories.Count > 0
                                           || (card.ExternalSubCategoryAdds?.Invoke(card)?.Count ?? 0) > 0;
                        // 【2026-12-01·WM035】给了"冻住的集合"就只认它（死亡批次的事件卡门禁），
                        // 否则沿用实时判定（含模板回落）。
                        bool has;
                        if (frozenSubCategories != null)
                        {
                            has = false;
                            foreach (var fs in frozenSubCategories)
                                if (string.Equals(fs, sub, System.StringComparison.Ordinal)) { has = true; break; }
                        }
                        else has = card.HasSubCategory(sub);
                        if (has || (!initialized && card.HasStaticSubCategory(sub))) return true;
                    }
                    return false;
                case "类别":
                    foreach (var v in values)
                    {
                        var flag = ParseCategory(v.Trim());
                        if (flag == CardCategory.None) { Godot.GD.Print($"[DeckSearchFilter] ⚠ 未知类别 '{v}'"); continue; }
                        if (useAreaCharacterIdentity && flag == CardCategory.Character)
                        {
                            if (CardManager.IsFaceUpAreaCharacter(card)) return true;
                            continue;
                        }
                        // 【2026-09 修复·秘社批次实测暴露】与"子类别"同款的**模板回落**：
                        // 尚未进过争夺区的实例（牌库/手牌/墓地中的牌）没有实例级类别覆盖 ⇒ 只读模板 `CategoryFlag`，
                        // 否则 `类别:角色` 类筛选会**永远匹配不上**，表现为 MSJC015①"从手中暗藏派遣一张**角色牌**"
                        // 与 MSJC016②"墓地中的角色牌"全部零候选。
                        if (tmpl != null && (tmpl.CategoryFlag & flag) != 0) return true;
                    }
                    return false;
                case "关键字":
                    foreach (var v in values)
                    {
                        string kw = v.Trim();
                        if (keywordMatches != null)
                        {
                            if (keywordMatches(kw)) return true;
                            continue;
                        }
                        // 【NP42 收口·2026-11-23】场下卡（牌库/手牌/墓地）没有运行期账本 ⇒ `HasKeyword` 恒 false
                        // ⇒ 只能回落到模板判据。此处**必须**用 `HasUnconditionalInherentKeyword`：
                        // `HasInherentKeyword` 完全不看 `PrereqSpec`，会把「前提成立才具有」的词条
                        // 当成卡面印刷词条（与 NP42 修 `HasActiveKeyword` 时是同一个坑，只是换了个消费侧）。
                        // 后果实例（改前）：全库 59 条带前提授予在**检索/筛选**侧被当成恒有 ⇒
                        //  · XG021①「关键字:声望」能把 JZ032 直接从牌库取进场（它所在地区根本没毁灭）；
                        //  · XG018 的 `EventCardFilter` 同款 ⇒ 无声望的角色死亡也误触发；
                        //  · JC109「关键字:灵体」/ JZ064 同款 ⇒ 前提不成立的灵体卡被封印/误触发。
                        // 在场卡不受影响：账本已由 `ReevaluatePrereqs` 按当前局面授予/撤销（`HasKeyword` 先判）。
                        if (card.HasKeyword(kw) || (tmpl?.HasUnconditionalInherentKeyword(kw) ?? false)) return true;
                    }
                    return false;
                case "组织":
                    foreach (var v in values)
                        if (string.Equals(tmpl?.Organization ?? "", v.Trim(), StringComparison.Ordinal)) return true;
                    return false;
                case "独有卡名":
                    if (string.IsNullOrWhiteSpace(tmpl?.UniqueField)) return false;
                    foreach (var value in values)
                        if (string.Equals(tmpl.UniqueField, value.Trim(), StringComparison.Ordinal)) return true;
                    return false;
                case "副名":
                    foreach (var v in values)
                        if (string.Equals(tmpl?.SubCardName, v.Trim(), StringComparison.Ordinal)) return true;
                    return false;
                case "卡名":
                    foreach (var v in values)
                        if (!string.IsNullOrEmpty(tmpl?.CardName) && tmpl.CardName.Contains(v.Trim())) return true;
                    return false;
                // 【XQ 批G·2026-11-03】`名称:无知路人` —— **完整卡名相等**。
                // 卡文「名为无知路人的牌」是**同一名称**，不是"名字里含这三个字"：
                // `卡名:` 的 `Contains` 会把任何**含有**该串的卡一起命中（如「无知路人（男）」这类后缀名）。
                // 与 `卡名:` 并存（后者仍用于"卡名包含"的模糊检索），互不替代。
                // 【2026-11-16】XQ052 的卡图印名就是「无知路人」（数据卡名原先误带「（女）」后缀，已改正）
                // ⇒ 它与 JC125 同为合法候选；本字段的判据没变，变的只是那批卡的名字。
                case "名称":
                    {
                        string actualName = card.EffectiveCardName;
                        if (string.IsNullOrEmpty(actualName)) return false;
                        foreach (var v in values)
                            if (string.Equals(actualName, v.Trim(), StringComparison.Ordinal)) return true;
                        return false;
                    }                // 【隐秘对抗·2026-10-31】`派系:红` —— 筛选**卡牌颜色**（卡文 `【红】`/`【白】`/`【黑】` 等）。
                // 颜色是"卡牌颜色列表"（`PlayerCardData.Colors`，多色可含多个），不是领域、不是组织。
                // 由隐秘对抗"本次隐秘对抗中你所展示的【红】牌获得+3"（BH024）这类筛选首次需要。
                case "派系":
                case "颜色":
                    foreach (var v in values)
                    {
                        if (!TryParseColor(v.Trim(), out var want)) continue;
                        var colors = tmpl?.Colors;
                        if (colors == null) continue;
                        foreach (var c in colors) if (c == want) return true;
                    }
                    return false;
                // 【秘社批次·MSJC016②】`领域:死亡` —— 筛选**魔法领域**（如"你墓地中的目标【死】领域的角色牌"）。
                // 口径与 `CouncilRestriction.HasMagicDomain` 一致：无领域卡的哨兵值 `[-1]` 不算任何领域。
                // 两种声明都读六类当前能力图标。只看印刷必须明确使用印刷查询。
                case "图标":
                case "实际图标":
                    if (!IconCountRule.TryParseIconList(seg.Substring(colon + 1).Trim(), out var icons, out _)) return false;
                    return IconCountRule.CountOnCard(card, icons) > 0;
                case "领域":
                    foreach (var v in values)
                    {
                        if (!TryParseDomain(v.Trim(), out var want)) continue;
                        if (card.MagicDomains != null && card.MagicDomains.Contains(want)) return true;
                    }
                    return false;
                // 【地区卡批次2·2026-11·DQ002 佛罗伦萨】`朝向:暗藏` / `朝向:正面` —— 筛选**当前朝向**。
                // 卡文「每位玩家**可以**各将一个由其操控的**暗藏者**翻面」：候选必须限定为暗藏者，
                // 而"暗藏/正面"既不是类别（都是角色）也不是关键字（是状态），故单开一个字段。
                // 未登记写法 **fail-closed**（不命中 + 日志），不退化成全匹配。
                case "朝向":
                case "状态":
                    foreach (var v in values)
                    {
                        string want = v.Trim();
                        if (want == "暗藏" || want == "暗藏者") { if (card.IsCovert) return true; continue; }
                        if (want == "正面" || want == "角色") { if (!card.IsCovert) return true; continue; }
                        Godot.GD.Print($"[DeckSearchFilter] ⚠ 未登记的朝向「{want}」（支持 暗藏/正面）→ 不命中");
                    }
                    return false;
                default:
                    Godot.GD.Print($"[DeckSearchFilter] ⚠ 未知筛选字段 '{field}' → 视为不通过（避免静默全匹配）");
                    return false;
            }
        }

        /// <summary>
        /// 中文派系（颜色）名 → `CardColor`（未登记 ⇒ false；调用方 fail-closed 跳过）。
        /// 【NP02-D·2026-11-15】**唯一映射已抽到 `CardColorNames`**（光环颜色筛选共用同一份），
        /// 此处只做转发，禁止再写第二份 switch——写两份必然漂移（如"紫"vs"紫色"静默不命中）。
        /// </summary>
        private static bool TryParseColor(string name, out CardColor color)
            => CardColorNames.TryParse(name, out color);

        /// <summary>兼容卡文的中文领域名和 XG006 费用快照里的枚举名。未知值仍不命中。</summary>
        private static bool TryParseDomain(string name, out MagicDomain domain)
        {
            switch (name)
            {
                case "心灵" or nameof(MagicDomain.Mind): domain = MagicDomain.Mind; return true;
                case "神圣" or nameof(MagicDomain.Divine): domain = MagicDomain.Divine; return true;
                case "星空" or nameof(MagicDomain.Star): domain = MagicDomain.Star; return true;
                case "死亡" or nameof(MagicDomain.Death): domain = MagicDomain.Death; return true;
                case "鲜血" or nameof(MagicDomain.Blood): domain = MagicDomain.Blood; return true;
                default:
                    Godot.GD.Print($"[DeckSearchFilter] ⚠ 未登记的领域名「{name}」");
                    domain = MagicDomain.Mind;
                    return false;
            }
        }

        /// <summary>解析形如 `费用&lt;=2`（容忍空格与 `费`/`印刷费用` 写法）。</summary>
        private static bool TryParseCost(string seg, string op, out int value)
        {
            value = 0;
            int opIdx = seg.IndexOf(op, StringComparison.Ordinal);
            if (opIdx <= 0) return false;
            string head = seg.Substring(0, opIdx).Trim();
            if (head != "费用" && head != "印刷费用") return false;
            return Script.IO.WebSafeText.TryParseInt(seg.Substring(opIdx + op.Length).Trim(), out value);
        }

        private static CardCategory ParseCategory(string name)
        {
            switch (name)
            {
                case "角色": return CardCategory.Character;
                case "事务": return CardCategory.Sorcery;
                case "附属": return CardCategory.Attachment;
                case "任务": return CardCategory.Quest;
                case "地区": return CardCategory.Land;
                case "指示物": return CardCategory.Token;
                default: return CardCategory.None;
            }
        }

        /// <summary>
        /// 【LC 秘社批2·2026-11-08】该卡是否**具有任一魔法领域**（心灵/神圣/星空/死亡/鲜血）。
        /// 口径与 `领域:X` 同源：哨兵值 `[-1]`（卡池里"无领域"卡用它）与空数组都算**没有**领域。
        /// </summary>
        private static bool HasAnyMagicDomain(CardInstance card)
        {
            var domains = card?.MagicDomains;
            if (domains == null) return false;
            foreach (var d in domains)
                if (d >= 0) return true;
            return false;
        }
    }
}
