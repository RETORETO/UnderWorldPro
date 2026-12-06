using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG041_yushiqingling_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG041_yushiqingling", Build);

        private static void Build(PlayerCardData data)
        {
            data.ExtraCost = new ExtraCostSpec
            {
                CounterCostIsPaymentOnly = true,
                CounterDiscount = new CounterCostSpec
                {
                    AmountByPlayerChoice = true,
                    SourceCategories = CardCategory.Character | CardCategory.Attachment,
                    Markers = new Array<string> { "时间标志", "时间标记" },
                },
            };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG041_2_DuelWithPaidMarkers", Timing = EffectTiming.OnSorceryCast,
                CardText = "行动：进行一次隐秘对抗。本次隐秘对抗中你所展示的牌获得+X。",
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.SecretDuel, Args = new Array<string> { "加成|自己||已支付标志总量" } },
                },
            });
        }
    }
}
