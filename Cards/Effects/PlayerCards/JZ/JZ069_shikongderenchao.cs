using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ069 失控的人潮 效果（角色 / 人类，费用 3，战力 2，防御 1）。
    /// 卡文：**公开 非资产** 进场触发：遏制X，X等于本地区人类角色数量之和。
    ///
    /// 2026-11-12 原语批1：七段区域计数限定本地区，进场遏制已接线。
    /// </summary>
    public static class JZ069_shikongderenchao_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ069_shikongderenchao", Build);

        private static void Build(PlayerCardData data)
        {
            var pub = KeywordEffects.Public();
            pub.EffectId = "JZ069_1_Public";
            pub.CardText = "公开";
            data.EffectDataList.Add(pub);

            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "JZ069_2_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ069_3_CurbLocalHumans",
                CardText = "进场触发：遏制X，X等于本地区人类角色数量之和。",
                Timing = EffectTiming.EnterTrigger,
                ValueExpr = "计数:区域:争夺区:角色:双方:人类:本地区",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Curb, Args = new Array<string> { "$X", "对手" } },
                },
                Duration = "瞬时",
                FaqNote = "数本地区双方正面人类角色，包含本卡；其他地区与暗藏者不计。X=0 沿用既有数量型门禁。",
            });
        }
    }
}
