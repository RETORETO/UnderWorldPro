using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG040_haixiao_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG040_haixiao", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Area) };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG040_2_DestroyHost", Timing = EffectTiming.EnterTrigger, Forced = true,
                CardText = "进场强制触发：毁灭受此结附的地区。然后若你的隐秘等级高于敌方玩家，抓一张牌。",
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.DestroyArea, Args = new Array<string> { "本地区" } },
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" },
                        ThenDependent = true, RequirePredicate = "隐秘等级高于对手" },
                },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG040_3_HostWater", Timing = EffectTiming.Continuous, Scope = ZoneScope.AttachTarget,
                GrantToHost = true,
                ContinuousGrants = new Array<EffectGrant> { new EffectGrant { Kind = "SubCategory", Value = "水域", Amount = 1 } },
            });
        }
    }
}
