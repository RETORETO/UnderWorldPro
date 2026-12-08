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

        public static string Validate(IEnumerable<CouncilCardData> councils, IEnumerable<PlayerCardData> mainDeck,
            string corePath, PlayerCardData coreCharacter)
        {
            if (councils.Any(UsesCoreArea))
                return IsCoreCharacter(coreCharacter) ? null : "修格斯秘社须另选一张副名为「修格斯」的角色牌作为核心角色";

            if (!string.IsNullOrWhiteSpace(corePath))
                return "只有修格斯秘社可以选择核心角色";
            if (mainDeck.Any(card => card?.SubCardName == CoreSubCardName))
                return "其他秘社的主牌组不能包含副名为「修格斯」的卡牌";
            return null;
        }
    }
}
