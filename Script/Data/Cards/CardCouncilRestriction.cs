using System;
using System.Collections.Generic;
using System.Linq;

namespace Script.Data.Cards
{
    /// <summary>卡级秘社组织限定。构筑提示与房间权威入口共用，空声明不限。</summary>
    public static class CardCouncilRestriction
    {
        public static List<string> Describe(IEnumerable<PlayerCardData> cards, IEnumerable<CouncilCardData> councils)
        {
            var organizations = new HashSet<string>((councils ?? Enumerable.Empty<CouncilCardData>())
                .Where(c => c != null).Select(c => c.Organization), StringComparer.Ordinal);
            return (cards ?? Enumerable.Empty<PlayerCardData>()).Where(c => c != null
                    && !string.IsNullOrWhiteSpace(c.RequiredCouncilOrganization)
                    && !organizations.Contains(c.RequiredCouncilOrganization))
                .Select(c => $"「{c.CardName}」仅限【{c.RequiredCouncilOrganization}】秘社携带")
                .Distinct().ToList();
        }
    }
}
