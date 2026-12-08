using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ100_wuyingongdian_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ100_wuyingongdian", Build);

        private static void Build(PlayerCardData data)
        {
            data.ExtraCost = new ExtraCostSpec
            {
                Kind = ExtraCostKind.DynamicDiscount,
                DiscountExpr = "计数:秘社封印牌:自己",
            };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ100_1_Spirit",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousGrants = new Array<EffectGrant> { new() { Kind = "Keyword", Value = "灵体", Amount = 1 } },
                CardText = "灵体",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ100_2_PlayOneOwnedSealedCharacterPerTurn",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                PlayPermissionZone = "封印区",
                PlayPermissionFilter = "类别:角色",
                PlayPermissionByOwner = true,
                PlayPermissionRequiresCharacterAttachmentOrOwnCouncil = true,
                PlayPermissionUsesPerTurn = 1,
                CardText = "持续：每回合中你可以正面打出一张由你拥有，且封印在角色、附属或你秘社上的角色牌，如同其在你手中一般。",
            });
        }
    }
}
