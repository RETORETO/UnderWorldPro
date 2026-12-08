using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH036_saiyilazhebizhe_Effects
    {
        public static void Register() => CardEffectFactory.Register("BH036_saiyilazhebizhe", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BH036_1_AttachmentAssetBarrier",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                IsAura = true,
                AuraTargetsAttachments = true,
                AuraTargetsAssets = true,
                ContinuousGrants = new Array<EffectGrant>
                {
                    new() { Kind = "Keyword", Value = "屏障", Amount = 1 },
                },
                CardText = "持续：所有本方附属和资产获得屏障。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BH036_2_FriendlyStackTerminationProtection",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                PreventFriendlyStackTermination = true,
                CardText = "持续：堆叠中的本方卡牌或能力不能被终止。",
            });
            var gambit = KeywordEffects.MysticGambit(0, "BH036_3_MysticGambitTapAttachment",
                cardText: "神秘学博弈·横置一个本方附属（手牌行动，横置一个本方附属，从你手中弃掉此牌：进行一次隐秘对抗。）",
                faqNote: "横置一个本方附属并弃置本卡作为代价，然后进行一次隐秘对抗。");
            gambit.CardCost = new CardCostSpec
            {
                FromZone = "本方正面附属",
                Count = 1,
                Mandatory = true,
                UntappedOnly = true,
                CostAction = new EffectAction { Verb = ActionVerb.Tap, Args = new Array<string> { "目标" } },
            };
            card.EffectDataList.Add(gambit);
        });
    }
}
