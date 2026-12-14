using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.IO;
using Script.Manager;
using Script.Net.Godot;

namespace Script.Tests
{
    /// <summary>离线探索专用。目标只分配一次，配合牌可跨组复用。构筑完成后仍走房间校验。</summary>
    internal static class BotAutoDeckBuilder
    {
        public sealed class Plan
        {
            public List<Deck> Decks { get; } = new();
            public Dictionary<string, string> Missing { get; } = new(StringComparer.Ordinal);
        }

        public sealed record Deck(string Id, string DeckJson, string[] Targets, string Council, string Core,
            string[] Supports, int AssetCopies, string[] PreparationGaps);

        // 每组最多 8 种目标、每种最多 3 张，余位留给忠诚来源、宿主和秘社要求。
        private const int TargetsPerGroup = 8;
        private static string Code(string uid) => uid.Split('_')[0];

        private sealed class Card
        {
            public readonly PlayerCardData Data;
            public readonly string Id, Name;
            public readonly CardColor Color;
            public readonly MagicDomain[] Domains;
            public readonly CardColor[] Colors;
            public readonly bool Asset, Character, Core, WantsCore;
            public readonly int Copies;

            public Card(PlayerCardData data)
            {
                Data = data;
                Id = Code(data.UID);
                Name = string.IsNullOrWhiteSpace(data.CardName) ? data.UID : data.CardName;
                Colors = data.Colors.ToArray();
                Domains = data.MagicDomains.Where(d => (int)d >= 0).ToArray();
                Color = data.ColorLoyaltyRequirements.OrderByDescending(r => r.Amount)
                    .Select(r => r.Color).DefaultIfEmpty(Colors.FirstOrDefault()).First();
                Character = (data.CategoryFlag & CardCategory.Character) != 0;
                Asset = !data.HasInherentKeyword(EstablishAssetEligibility.NonAssetKeyword);
                Core = CoreDeckRule.IsCoreCharacter(data);
                WantsCore = data.RequiresCoreLoyalty || data.SubCategories.Contains("命令") || data.IsTaskArea ||
                    data.EffectDataList.Any(e => e?.CardText?.Contains("核心角色", StringComparison.Ordinal) == true);
                // 每套只选同名的一个版本，跨编号的同名目标由另一套承接。
                Copies = DeckCopyLimit.Inspect(new[] { data }).Single().Limit;
            }
        }

        internal static Plan Build(IReadOnlyList<PlayerCardData> cards)
        {
            var plan = new Plan();
            var pool = new List<Card>();
            foreach (var data in cards.OrderBy(c => c.UID, StringComparer.Ordinal).DistinctBy(c => Code(c.UID)))
            {
                string id = Code(data.UID);
                if (TokenLifecycleRule.IsTokenTemplate(data))
                    plan.Missing[id] = "指示物或标志，需通过产生它的规则入场";
                else if (DeckListLoader.IsIgnoredPlayerCardPath(data.ResourcePath) || id.StartsWith("ZH", StringComparison.Ordinal))
                    plan.Missing[id] = "转变面，需通过原牌转变";
                else if (string.IsNullOrWhiteSpace(data.ResourcePath))
                    plan.Missing[id] = "模板没有可供房间加载的资源路径";
                else pool.Add(new Card(data));
            }
            if (pool.Count == 0) return plan;

            var councils = ResourceDirScan.TresRecursive("res://Cards/Data/CouncilCards")
                .OrderBy(path => path, StringComparer.Ordinal).Select(CardTemplateLookup.LoadCouncilByPath)
                .Where(c => c?.CanBeInitialCouncil == true).ToArray();
            var cores = pool.Where(c => c.Core).ToArray();
            var main = pool.Where(c => !c.Core).ToArray();
            var validator = new GameDeckValidator();
            var allowed = new Dictionary<CouncilCardData, Card[]>();
            Card[] Eligible(CouncilCardData council)
            {
                if (!allowed.TryGetValue(council, out var entries))
                {
                    var selected = new[] { council };
                    entries = main.Where(c => !CardCouncilRestriction.Violations(c.Data, selected).Any() &&
                        council.Restrictions.All(rule => !rule.UseWhitelist || rule.IsAllowedInWhitelist(c.Data)) &&
                        (!c.Data.RequiresCoreLoyalty || CoreDeckRule.UsesCoreArea(council))).ToArray();
                    allowed.Add(council, entries);
                }
                return entries;
            }

            void Assign(List<Card> targets, Card core)
            {
                if (targets.Count == 0 && core == null) return;
                CardColor color = core == null ? targets[0].Color : CardColor.Gray;
                bool newCore = core != null && !plan.Decks.Any(d => d.Core == core.Id);
                var choices = councils.Where(c => CoreDeckRule.UsesCoreArea(c) == (core != null))
                    .OrderBy(c => c.Restrictions.Count == 1 && c.Restrictions[0].FilterByColor &&
                        c.Restrictions[0].TargetColor == color ? 0 : !c.HasRestrictions ? 1 : 2);
                string reason = "没有可同时满足限定的初始秘社";
                foreach (var council in choices)
                {
                    var eligible = Eligible(council);
                    if (targets.Any(card => !eligible.Contains(card))) continue;
                    string id = "auto-" + (newCore ? core.Id : targets[0].Id);
                    var candidate = Assemble(eligible, targets, core, council, id, color, out reason);
                    if (candidate == null) continue;
                    if (!validator.Validate(candidate.DeckJson, null, out _, out _, out _, out reason)) continue;
                    if (core != null)
                    {
                        plan.Missing.Remove(core.Id);
                        if (!newCore) candidate = candidate with { Targets = targets.Select(c => c.Id).ToArray() };
                    }
                    plan.Decks.Add(candidate);
                    return;
                }
                // 不让一张有特殊限定的牌连带挡住其他同色目标。
                if (targets.Count > 1)
                {
                    foreach (var target in targets) Assign(new List<Card> { target }, core);
                    return;
                }
                foreach (var card in targets) plan.Missing[card.Id] = reason;
                if (newCore) plan.Missing[core.Id] = reason;
            }

            var coreCouncil = councils.FirstOrDefault(CoreDeckRule.UsesCoreArea);
            var corePool = coreCouncil == null ? Array.Empty<Card>() : Eligible(coreCouncil);
            var coreSources = corePool.SelectMany(c => Enumerable.Repeat(c, c.Copies)).ToArray();
            var coreGroups = cores.Select(_ => new List<Card>()).ToArray();
            var ordinary = new List<Card>();
            foreach (var card in main)
            {
                // 任务等只偏好核心组。例：BQ117 是中立牌，但修格斯禁止其所需的黑色资产。
                if (coreCouncil != null && cores.Length > 0 && corePool.Contains(card) &&
                    (card.WantsCore || card.Data.RequiredCouncilUid == coreCouncil.UID) &&
                    HasLoyaltyAfterReserving(card, coreSources))
                    coreGroups.OrderBy(group => group.Count).First().Add(card);
                else ordinary.Add(card);
            }
            for (int i = 0; i < cores.Length; i++) Assign(coreGroups[i], cores[i]);
            foreach (var group in ordinary.GroupBy(c => (c.Color, c.Data.RequiredCouncilUid, c.Data.RequiredCouncilOrganization)))
            {
                var pending = group.OrderBy(c => c.Data.DomainLoyaltyRequirements.FirstOrDefault()?.Domain
                    ?? c.Domains.Select(d => (MagicDomain?)d).FirstOrDefault()).ThenBy(c => c.Id, StringComparer.Ordinal).ToList();
                while (pending.Count > 0)
                {
                    var targets = pending.DistinctBy(c => c.Name, StringComparer.Ordinal).Take(TargetsPerGroup).ToList();
                    pending.RemoveAll(targets.Contains);
                    Assign(targets, null);
                }
            }
            return plan;
        }

        private static bool HasLoyaltyAfterReserving(Card target, IEnumerable<Card> cards)
        {
            if (target.Data.ColorLoyaltyRequirements.Count == 0 && target.Data.DomainLoyaltyRequirements.Count == 0)
                return true;
            var assets = cards.Where(c => c.Asset).ToList();
            assets.Remove(target);
            return target.Data.ValidateLoyalty(
                assets.SelectMany(c => c.Colors).GroupBy(color => color).ToDictionary(g => g.Key, g => g.Count()),
                assets.SelectMany(c => c.Domains).GroupBy(domain => domain).ToDictionary(g => g.Key, g => g.Count()));
        }

        private static Deck Assemble(Card[] pool, List<Card> main, Card core, CouncilCardData council,
            string id, CardColor color, out string reason)
        {
            var targets = core == null ? main.ToArray() : main.Append(core).ToArray();
            var deck = new DeckList { DeckName = id, CoreCharacterPath = core?.Data.ResourcePath ?? "" };
            deck.Councils.Add(new DeckList.DeckEntry { TemplatePath = council.ResourcePath });
            var names = new HashSet<string>(StringComparer.Ordinal);
            var expanded = new List<Card>();
            var gaps = new List<string>();
            const int size = GameDeckValidator.MinDeckCardCount;
            void Add(Card card)
            {
                int copies = Math.Min(card.Copies, size - expanded.Count);
                if (copies <= 0 || !names.Add(card.Name)) return;
                deck.Cards.Add(new DeckList.DeckEntry { TemplatePath = card.Data.ResourcePath, Copies = copies });
                for (int i = 0; i < copies; i++) expanded.Add(card);
            }
            foreach (var card in main) Add(card);
            reason = "主牌目标同名冲突或张数过多";
            if (deck.Cards.Count != main.Count) return null;
            var domains = targets.SelectMany(c => c.Domains.Concat(c.Data.DomainLoyaltyRequirements.Select(r => r.Domain))).ToHashSet();
            var ordered = pool.OrderByDescending(c => c.Asset).ThenByDescending(c => c.Colors.Contains(color))
                .ThenByDescending(c => c.Domains.Any(domains.Contains)).ThenByDescending(c => c.Character)
                .ThenBy(c => c.Data.Cost < 0 ? int.MaxValue : c.Data.Cost)
                .ThenBy(c => c.Id, StringComparer.Ordinal).ToArray();

            void Provide(Func<Card, bool> matches, int count, string need)
            {
                int have = expanded.Count(matches);
                foreach (var card in ordered)
                {
                    if (have >= count || expanded.Count >= size) break;
                    if (names.Contains(card.Name) || !matches(card)) continue;
                    int before = expanded.Count;
                    Add(card);
                    have += expanded.Count - before;
                }
                if (have < count) gaps.Add(need);
            }

            foreach (var rule in council.Restrictions.Where(r => !r.UseWhitelist && !r.LimitToOneNonNeutralColor &&
                         r.Comparison == CouncilRestriction.ComparisonType.GreaterOrEqual))
                Provide(c => rule.MatchesFilter(c.Data), rule.RequiredCount, "秘社最低数量");
            // 不靠牺牲唯一的目标牌来凑它自己的忠诚。条件性非资产也不当成稳定来源。
            foreach (var req in targets.SelectMany(t => t.Data.ColorLoyaltyRequirements).GroupBy(r => r.Color))
                Provide(c => c.Asset && c.Colors.Contains(req.Key), req.Max(r => r.Amount) + 1, $"颜色 {req.Key}");
            foreach (var req in targets.SelectMany(t => t.Data.DomainLoyaltyRequirements).GroupBy(r => r.Domain))
                Provide(c => c.Asset && c.Domains.Contains(req.Key), req.Max(r => r.Amount) + 1, $"领域 {req.Key}");
            if (core != null)
            {
                Provide(c => c.Data.IsTaskArea, 2, "任务牌");
                Provide(c => c.Asset && c.Colors.Contains(CardColor.Red), 4, "核心配合红牌");
            }
            // 墓地路线要有可自选的弃牌效果。粗心学生同时提供传闻宿主，另补黄忠诚和对抗来源。
            if (main.Any(c => c.Id is "XQ019" or "XG041" or "JZ042"))
                Provide(c => c.Id == "BH021", 3, "时间标志");
            if (main.Any(c => c.Id is "WM066" or "XQ045"))
                Provide(c => c.Id == "XQ040", 3, "主动封印");
            if (main.Any(c => c.Id is "CQ031" or "WM089" or "XQ035" or "BH044" or "WM086" or "BQ061" or "JC092" or "XQ002"))
            {
                if (main.Any(c => c.Id == "WM086"))
                    Provide(c => c.Data.SubCategories.Contains("装备") && c.Data.CategoryFlag.HasFlag(CardCategory.Attachment),
                        6, "送墓装备");
                if (main.Any(c => c.Id == "BQ061")) Provide(c => c.Data.SecretPlan, 6, "送墓计划");
                Provide(c => c.Id == "WM001", 3, "进场抓弃");
                Provide(c => c.Asset && c.Colors.Contains(CardColor.Yellow) && c.Id != "WM001", 6, "抓弃黄忠诚");
                Provide(c => c.Id == "BH006", 3, "结附抓弃");
                if (main.Any(c => c.Id == "CQ031"))
                    Provide(c => c.Id == "WM083", 3, "隐秘对抗");
            }
            foreach (var card in targets)
            {
                var rules = card.Data.TargetRules.Cast<ITargetDesc>()
                    .Concat(card.Data.EffectDataList.Select(e => e?.Target).OfType<ITargetDesc>());
                foreach (var rule in rules.Where(r => r.Kind is TargetKind.Character or TargetKind.Attachment &&
                             r.Restrictions?.Contains(TargetRestriction.Enemy) != true))
                    Provide(c => (card != c || rule is TargetSpec { CanTargetSelf: true }) && MatchesHost(c, rule),
                        2, $"{card.Id} {rule.Kind} {rule.Param}".Trim());
            }
            Provide(c => c.Asset && c.Character && c.Data.Cost is >= 0 and <= 3, 9, "低费角色");
            foreach (var card in ordered)
            {
                if (expanded.Count == size) break;
                Add(card);
            }
            if (expanded.Count < size)
            {
                reason = $"合规主牌只有 {expanded.Count} 张";
                return null;
            }
            // 房间只验证构筑限制。若实际入组的资产无法支付某个目标，换秘社或拆组重试。
            var unsupported = targets.FirstOrDefault(c => !HasLoyaltyAfterReserving(c, expanded));
            if (unsupported != null)
            {
                reason = $"留出目标牌 {unsupported.Id} 后缺少忠诚来源";
                return null;
            }
            var errors = council.ValidateDeckDetailed(expanded.Select(c => c.Data).ToList());
            if (errors.Count > 0) { reason = string.Join("，", errors); return null; }
            return new Deck(id, DeckListLoader.ToJsonText(deck), targets.Select(c => c.Id).ToArray(),
                Code(council.UID), core?.Id ?? "", expanded.Except(main).Select(c => c.Id).ToArray(),
                expanded.Count(c => c.Asset), gaps.Distinct().ToArray());
        }

        // 只判断构筑时可知的宿主条件。操控者、横置、标志等交给实战报价。
        private static bool MatchesHost(Card c, ITargetDesc rule)
        {
            if (rule.Kind == TargetKind.Character ? !c.Character : (c.Data.CategoryFlag & CardCategory.Attachment) == 0)
                return false;
            if (c.Data.CannotBePlayedNormally || c.Data.PlayFromGraveyardOnly) return false;
            return rule.Restrictions == null || rule.Restrictions.All(r => r switch
            {
                TargetRestriction.StaticSubCategory or TargetRestriction.CurrentSubCategory =>
                    (rule.Param ?? "").Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                        .Any(c.Data.SubCategories.Contains),
                TargetRestriction.NotStaticSubCategory or TargetRestriction.NotCurrentSubCategory =>
                    !c.Data.SubCategories.Contains((rule.Param ?? "").Split('|')[0]),
                TargetRestriction.CardName => c.Data.CardName == rule.Param,
                TargetRestriction.SubCardName => c.Data.SubCardName == rule.Param,
                TargetRestriction.Organization => c.Data.Organization == rule.Param,
                TargetRestriction.HasMagicDomainIcon => c.Domains.Length > 0,
                _ => true,
            });
        }
    }
}
