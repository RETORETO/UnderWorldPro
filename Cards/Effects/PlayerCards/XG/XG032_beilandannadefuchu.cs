using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG032_beilandannadefuchu_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG032_beilandannadefuchu", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG032_2_TapAndRecover", Timing = EffectTiming.OnSorceryCast,
                CardText = "行动：横置目标角色。若横置的是本方梦魇角色，你可以在本方秘社上放置一个复苏标志。",
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Tap, Args = new Array<string> { "目标", "须改变朝向" } },
                    new EffectAction { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "复苏标志", "1", "己方秘社" },
                        ThenDependent = true, Optional = true, RequirePredicate = "目标为本方子类别", RequireParam = "梦魇" },
                },
            });
        }
    }
}
