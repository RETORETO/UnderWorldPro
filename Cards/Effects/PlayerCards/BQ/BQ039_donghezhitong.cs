using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ039_donghezhitong_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ039_donghezhitong", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Character) };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ039_2_DiscardOnHostCombatWin",
                CardText = "触发：当你赢得受此结附的角色所参与的战斗对抗时，目标敌方玩家弃一张手牌。",
                Timing = EffectTiming.OnCombatWon,
                Scope = ZoneScope.AttachTarget,
                Condition = new EffectCondition { Predicate = "WinnerIsSelfWithAttachedCharacterParticipating" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Player,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Enemy },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Discard, Args = new Array<string> { "1", "目标玩家", "自选" } },
                },
                FaqNote = "按战斗对抗的参与资格检查结附宿主。触发者指定敌方玩家，弃牌由该玩家自己选择。",
            });
            data.EffectDataList.Add(KeywordEffects.MysticGambit(cost: 2, effectId: "BQ039_3_MysticGambit2"));
        }
    }
}
