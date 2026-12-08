using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH015_yexinxuetu_Effects
    {
        public static void Register() => CardEffectFactory.Register("BH015_yexinxuetu", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BH015_1_BecomeVampireThenDrink",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "快速",
                Cost = 2,
                FormChange = VampireForm(false),
                Target = new TargetSpec { NeedsSelection = false },
                RequireSourceVersionUnchanged = true,
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.TransformForm },
                    new() { Verb = ActionVerb.DrinkBlood, Args = new Array<string> { "1", "自身" }, ThenDependent = true },
                },
                CardText = "快速行动2：野心学徒成为吸血鬼角色，具有［白刀］［黑星］和1防御力，然后饮血1。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BH015_2_BecomeVampireMageThenDraw",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "快速",
                Cost = 3,
                FormChange = VampireForm(true),
                Target = new TargetSpec { NeedsSelection = false },
                RequireSourceVersionUnchanged = true,
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.TransformForm },
                    new() { Verb = ActionVerb.Draw, Args = new Array<string> { "1" }, ThenDependent = true },
                },
                CardText = "快速行动3：若野心学徒是吸血鬼角色，则成为吸血鬼/法师角色，具有［黑眼］［黑眼］［黑刀］［黑星］和2防御力，然后抓一张牌。",
            });
        });

        private static FormChangeSpec VampireForm(bool mage)
        {
            var grants = new Array<EffectGrant>
            {
                new() { Kind = "SubCategoryRemove", Value = "人类", Amount = 1 },
                new() { Kind = "SubCategoryRemove", Value = "奴仆", Amount = 1 },
                new() { Kind = "SubCategory", Value = "吸血鬼", Amount = 1 },
            };
            // 印刷的一个黑星和一点防御力已包含在两种形态的数值里。
            if (mage)
            {
                grants.Add(new EffectGrant { Kind = "SubCategory", Value = "法师", Amount = 1 });
                grants.Add(new EffectGrant { Kind = "Icon", Value = "黑眼", Amount = 2 });
                grants.Add(new EffectGrant { Kind = "Icon", Value = "黑刀", Amount = 1 });
                grants.Add(new EffectGrant { Kind = "Attribute", Value = "防御", Amount = 1 });
            }
            else grants.Add(new EffectGrant { Kind = "Icon", Value = "白刀", Amount = 1 });
            return new FormChangeSpec
            {
                Category = FormCategory.Character,
                FormSubjectRequiresSubCategory = mage ? "吸血鬼" : "",
                Grants = grants,
            };
        }
    }
}
