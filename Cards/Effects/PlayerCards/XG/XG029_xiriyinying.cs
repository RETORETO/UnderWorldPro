using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG029_xiriyinying_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG029_xiriyinying", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG029_1_Spirit", Timing = EffectTiming.Continuous, Scope = ZoneScope.AreaZone,
                CardText = "灵体",
                ContinuousGrants = new Array<EffectGrant> { new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 } },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG029_2_TransferSealedCard", Timing = EffectTiming.CharacterActivated, Scope = ZoneScope.AreaZone,
                CardText = "行动2，横置：将封印在昔日阴影上的目标牌移动并封印在另一个目标角色上。若移动的是梦魇牌，则对该目标角色造成1点创伤。",
                ActivateWindow = "行动", ActivateCondition = "横置本角色", Cost = 2,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                TargetSlots = new Array<TargetSlot>
                {
                    new TargetSlot { Label = "封印在昔日阴影上的牌", Optional = false, ReferenceOnly = true,
                        SealedOnSource = true, Spec = new TargetSpec { Kind = TargetKind.Seal, NeedsSelection = true } },
                    new TargetSlot { Label = "另一个目标角色", Optional = false,
                        Spec = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true, CanTargetSelf = false } },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.TransferSealedCard, RequireSourceVersionUnchanged = true,
                        Args = new Array<string> { "梦魇", "1" } },
                },
            });
        }
    }
}
