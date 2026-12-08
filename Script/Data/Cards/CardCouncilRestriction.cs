using System;
using System.Collections.Generic;
using System.Linq;

namespace Script.Data.Cards
{
    /// <summary>卡级秘社限定。构筑提示与房间权威入口共用，空声明不限。</summary>
    public static class CardCouncilRestriction
    {
        public static List<string> Describe(IEnumerable<PlayerCardData> cards, IEnumerable<CouncilCardData> councils)
        {
            var selected = (councils ?? Enumerable.Empty<CouncilCardData>()).OfType<CouncilCardData>().ToList();
            return (cards ?? Enumerable.Empty<PlayerCardData>()).OfType<PlayerCardData>()
                .SelectMany(card => Violations(card, selected)).Distinct().ToList();
        }

        internal static IEnumerable<string> Violations(PlayerCardData card, IReadOnlyList<CouncilCardData> selected)
        {
            if (!string.IsNullOrWhiteSpace(card.RequiredCouncilOrganization)
                && !selected.Any(council => string.Equals(council.Organization, card.RequiredCouncilOrganization, StringComparison.Ordinal)))
                yield return $"「{card.CardName}」仅限【{card.RequiredCouncilOrganization}】秘社携带";

            if (!string.IsNullOrWhiteSpace(card.RequiredCouncilUid)
                && !selected.Any(council => string.Equals(council.UID, card.RequiredCouncilUid, StringComparison.Ordinal)))
            {
                string name = Script.IO.CardTemplateLookup.ResolveByUid(card.RequiredCouncilUid)?.CardName ?? card.RequiredCouncilUid;
                yield return $"「{card.CardName}」仅限【{name}】秘社携带";
            }
        }
    }
}
