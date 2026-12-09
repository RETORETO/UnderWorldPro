using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    public static class WM098_kujing_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM098_kujing", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Area) };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM098_2_BlockEnemyFamousAbilities",
                CardText = "持续：所有敌方的传闻能力不能发动。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                StaticEffects = new Array<StaticEffect>
                {
                    new() { Kind = StaticKind.BlockEnemyFamousAbilities },
                },
            });

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM098_3_SealEnemyFamousFromGraveyard",
                CardText = "强制触发：每当敌方玩家从手中弃掉传闻卡牌或有传闻卡牌从敌方卡组进入墓地，封印在枯井上。",
                Timing = EffectTiming.OnEnterGraveyard,
                Scope = ZoneScope.AttachTarget,
                GraveyardMatch = GraveyardTriggerMatch.EnemyFamousDiscardOrDeckEntry,
                Forced = true,
                RequireSourceVersionUnchanged = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Seal, Args = new Array<string> { "触发卡", "自身", "须在墓地" } },
                },
                Duration = "瞬时",
            });
        }
    }
}
