using System.Collections.Generic;
using System.Linq;

namespace Script.Data.Cards
{
    public static class CoreDeckRule
    {
        public const string CoreSubCardName = "修格斯";

        public static bool UsesCoreArea(CouncilCardData council)
            => council?.CoreCharacterSubCardName == CoreSubCardName;

        public static bool IsCoreCharacter(PlayerCardData card)
            => card?.SubCardName == CoreSubCardName && (card.CategoryFlag & Enums.CardCategory.Character) != 0;

        public static List<PlayerCardData> GetCoreCharacterTemplates()
        {
            var paths = Script.IO.CardSearchIndex.EnsureLoaded()
                ? Script.IO.CardSearchIndex.Cards.Where(entry => entry.SubCardName == CoreSubCardName).Select(entry => entry.ResPath)
                : Script.IO.ResourceDirScan.TresRecursive("res://Cards/Data/PlayerCards");
            return paths.OrderBy(path => path, System.StringComparer.Ordinal)
                .Select(Script.IO.CardTemplateLookup.LoadPlayerByPath)
                .Where(IsCoreCharacter).ToList();
        }

        public static string Validate(CouncilCardData council, int coreCount)
        {
            if (!UsesCoreArea(council))
                return coreCount > 0 ? "只有修格斯秘社可携带核心角色，其他秘社的主牌组不能包含副名为「修格斯」的角色牌" : null;
            if (coreCount == 1) return null;
            return $"修格斯秘社须从卡池加入恰好一张副名为「修格斯」的角色牌作为核心角色（当前 {coreCount} 张）";
        }

        /// <summary>将列表里唯一的核心牌移到独立核心区字段，兼容旧卡组和卡池编辑入口。</summary>
        internal static void MoveListedCoreToSlot(Script.IO.DeckList deck, CouncilCardData council)
        {
            if (!UsesCoreArea(council) || !string.IsNullOrWhiteSpace(deck.CoreCharacterPath)) return;
            Script.IO.DeckList.DeckEntry candidate = null;
            foreach (var entry in deck.Cards)
            {
                if (entry == null || Script.IO.DeckListLoader.IsIgnoredPlayerCardPath(entry.TemplatePath)
                    || !IsCoreCharacter(Script.IO.CardTemplateLookup.LoadPlayerByPath(entry.TemplatePath))) continue;
                if (candidate != null || entry.Copies != 1) return;
                candidate = entry;
            }
            if (candidate == null) return;
            deck.CoreCharacterPath = candidate.TemplatePath;
            deck.Cards.Remove(candidate);
        }
    }
}
