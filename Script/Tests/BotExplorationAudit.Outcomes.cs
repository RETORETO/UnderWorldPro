using System.Collections.Generic;
using System.Linq;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    internal sealed partial class BotExplorationAudit
    {
        private StackEntry _houseWin;

        // 只在裁判侧记录第一个动作派发前和同一条目收尾时的计数，不把隐藏区牌面交给策略。
        private Dictionary<string, int> Measure(StackEntry entry, ResolutionTrace trace)
        {
            var z = Game.ZoneManager;
            int me = _r.Seat, foe = 3 - me;
            var source = Game.CardManager.GetInstance(trace.Source);
            var area = _r.TargetBefore?.AreaUid ?? trace.Area ?? trace.Enqueued?.AreaUid;
            int Hand(int player) => z.GetZoneCards(CardZone.Hand, player).Count;
            int Assets(int player) => z.GetZoneCards(CardZone.AssetZone, player).Count;
            int Mark(int player) => Game.AreaManager.GetPowerMark(area, player);
            int Local(int player) => z.GetZoneCards(CardZone.AreaZone, player).Count(c =>
                c.ZoneDetailId == area && !c.IsCovert && (c.EffectiveCategoryFlag & CardCategory.Character) != 0);
            int DrawSeat() => entry.WinnerId is 1 or 2 ? 3 - entry.WinnerId : 0;
            switch (trace.Effect)
            {
                case "BH027_1_PrepareTraumaRemoveOutOfControlOptionalDraw":
                    return new() { ["hand"] = Hand(me), ["trauma"] = source?.Trauma ?? 0,
                        ["runaway"] = CouncilMarks.CountFor(z, me, CouncilMarks.Runaway) };
                case "BH057_3_OpponentMayPayToDrawWhenChosenCategoryEnters" when DrawSeat() != 0:
                    int player = DrawSeat();
                    return new() { ["payer"] = player, ["mana"] = Game.PlayerManager.GetAvailableMana(player),
                        ["hand"] = Hand(player) };
                case "BQ038_2_DrinkOnEachFriendlyStrike":
                    var receiver = Game.CardManager.GetInstance(trace.GateEventCard);
                    return new() { ["blood"] = receiver?.AttachedCards.Count(c => c.AttachedTo == receiver &&
                        c.CurrentZone == CardZone.AttachedZone && c.PlayerTemplate?.CardName == "鲜血") ?? 0 };
                case "BQ045_2_TapTentacleDestroyLockedAndRenown":
                    return new() { ["renown"] = Game.EffectEngine.GetRenown(me) };
                case "BQ047_3_DestroyAreaAndSacrificeAssetsForDoomsdayClock":
                    return new() { ["assets"] = Assets(me), ["enemyAssets"] = Assets(foe) };
                case "CQ008_2_PrepareStepSearchUniqueVampire":
                    var cards = z.GetZoneCards(CardZone.AreaZone, me);
                    return new() { ["sisters"] = cards.Count(c => !c.IsCovert && c.PlayerTemplate?.CardName == "诡异三姐妹"),
                        ["vampires"] = cards.Count(c => !c.IsCovert && c.HasSubCategory("吸血鬼") &&
                            !string.IsNullOrWhiteSpace(c.PlayerTemplate?.UniqueField)) };
                case "CQ033_2_WinAreaIfSecretAndSevenSealed":
                    return new() { ["seals"] = source?.SealedCards.Count ?? 0 };
                case "JC082_C_DrawOnInvestigationWon":
                case "WM092_5_Inspect":
                case "WM092_5_Destroy":
                    return new() { ["hand"] = Hand(me) };
                case "JC114_1_RevealHandOptionalSacrificeDiscard":
                case "JZ023_1_VampireUncover":
                    return new() { ["hands"] = Hand(me) + Hand(foe) };
                case "JC127_1_ClearPowerMarksThenDestroyAll":
                    return new() { ["marks"] = Mark(me) + Mark(foe), ["characters"] = Local(me) + Local(foe) };
                case "JZ036_1_BloodRitual":
                case "JZ040_1_PlaceTimeMarkerThenMaybeDestroyArea":
                    return new() { ["destroyed"] = !string.IsNullOrEmpty(area) && Game.AreaManager.IsAreaDestroyed(area) ? 1 : 0 };
                case "CQ013_1_DestroyOrPlaceMark":
                case "WM068_1_SealedOnSelfPlaceMark":
                case "LC002_1_WeiMing":
                    return new() { ["marks"] = Mark(me),
                        ["destroyed"] = !string.IsNullOrEmpty(area) && Game.AreaManager.IsAreaDestroyed(area) ? 1 : 0 };
                case "WM098_3_SealEnemyFamousFromGraveyard":
                    return new() { ["sealed"] = source?.SealedCards.Any(c => c.UID == trace.GateEventCard) == true ? 1 : 0 };
                default:
                    return null;
            }
        }
    }
}
