using Godot.Collections;
using Script.Data.Effects;

namespace Cards.Effects.PlayerCards.TK
{
    public static class TK010_chushou_Effects
    {
        public static void Register() => CardEffectFactory.Register("TK010_chushou", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "TK010_1_CoreDefense",
                Timing = EffectTiming.Continuous,
                IsAura = true,
                AuraTargetsOwnCore = true,
                AuraRelation = "双方",
                ContinuousPrereq = "常驻",
                ContinuousGrants = new Array<EffectGrant> { new() { Kind = "Attribute", Value = "防御", Amount = 1 } },
                CardText = "持续：本方核心角色获得+1防御力。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "TK010_2_TwoWhiteStrikesWithCore",
                Timing = EffectTiming.Continuous,
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.OwnCoreInSourceArea },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new() { Kind = "Icon", Value = "白刀", Amount = 2 },
                    new() { Kind = "Attribute", Value = "先手战斗", Amount = 2 },
                },
                CardText = "持续：若本方核心角色位于本地区，触手获得［白刀］［白刀］。",
            });
        });
    }
}
