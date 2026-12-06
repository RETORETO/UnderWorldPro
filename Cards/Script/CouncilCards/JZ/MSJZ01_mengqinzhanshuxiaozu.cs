using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Script.CouncilCards.JZ
{
    [GlobalClass]
    public partial class MSJZ01_mengqinzhanshuxiaozu : CouncilCardData
    {
        private const string RaptorSubtitle = "“猛禽”战术小组";

        public MSJZ01_mengqinzhanshuxiaozu()
        {
            Restrictions.Add(new CouncilRestriction { RequiredCount = 15, RequiredSubtitle = RaptorSubtitle });

            var recruit = new CouncilActivationOption { OptionName = "寻找猛禽牌" };
            recruit.EffectDataList.Add(new EffectData
            {
                EffectId = "MSJZ01_1_RecruitRaptor",
                CardText = "行动2，横置，牺牲一个资产：寻找并展示一张猛禽牌，然后置于手中并洗牌。",
                Timing = EffectTiming.CouncilActivated, ActivateWindow = "行动",
                ActivateCondition = "横置本角色", Cost = 2, Target = null,
                SacrificeCost = new SacrificeCostSpec { RequireAsset = true },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Search, PauseForConfirm = true,
                        Args = new Array<string> { $"副名:{RaptorSubtitle}", "手牌", "展示", "牌库" } },
                },
            });
            ActivationOptions.Add(recruit);

            var discount = new CouncilActivationOption { OptionName = "准备装备" };
            discount.EffectDataList.Add(new EffectData
            {
                EffectId = "MSJZ01_2_NextEquipmentDiscount",
                CardText = "行动，横置：本回合中你所打出的下一张装备附属牌，若其目标是猛禽角色，则费用减少1。",
                Timing = EffectTiming.CouncilActivated, ActivateWindow = "行动",
                ActivateCondition = "横置本角色", Target = null, Duration = "直到回合结束",
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Gain,
                        Args = new Array<string> { "费用减少", "1", "类别:附属;子类别:装备", "一次性", "打出",
                            $"类别:角色;副名:{RaptorSubtitle}" } },
                },
            });
            ActivationOptions.Add(discount);
        }
    }
}
