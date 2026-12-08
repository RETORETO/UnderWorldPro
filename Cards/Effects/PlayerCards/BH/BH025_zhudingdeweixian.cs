using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH025_zhudingdeweixian_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH025_zhudingdeweixian", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character, TargetRestriction.NotRegisteredCoreCharacter),
            };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH025_2_PrepareTraumaAndDrawAtRuins",
                Timing = EffectTiming.OnTurnStarted,
                Scope = ZoneScope.AttachTarget,
                Forced = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.DealDamage, Args = new Array<string> { "1", "创伤", "结附宿主" } },
                    new()
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "1", "自己" },
                        RequirePredicate = "AreaDestroyed",
                        RequireParam = "目标",
                    },
                },
                CardText = "准备步骤强制触发：对所结附的角色造成1点创伤。若本地区已毁灭，抓一张牌。",
            });
        }
    }
}
