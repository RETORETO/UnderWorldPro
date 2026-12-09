using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH027_juejuedeshiguan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH027_juejuedeshiguan", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH027_1_PrepareTraumaRemoveOutOfControlOptionalDraw",
                Timing = EffectTiming.OnTurnStarted,
                Scope = ZoneScope.AreaZone,
                Forced = true,
                RequireSourceVersionUnchanged = true,
                Condition = new EffectCondition { Predicate = "CouncilMarkAtLeast", Param = "失控标志,1" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.DealDamage, Args = new Array<string> { "1", "创伤", "自身" } },
                    new EffectAction { Verb = ActionVerb.RemoveCounter, Args = new Array<string> { "失控标志", "1", "己方秘社" } },
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" }, Optional = true, ThenDependent = true },
                },
                Duration = "瞬时",
                CardText = "准备步骤强制触发：若本方秘社上有失控标志，则对决绝的士官造成1点创伤并移除一个失控标志，然后你可以抓一张牌。",
            });
        }
    }
}
