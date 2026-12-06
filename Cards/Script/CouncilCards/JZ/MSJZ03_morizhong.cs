using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Script.CouncilCards.JZ
{
    [GlobalClass]
    public partial class MSJZ03_morizhong : CouncilCardData
    {
        public MSJZ03_morizhong()
        {
            CanBeInitialCouncil = false;
            RequiredPlayAndUncoverSubCategory = "灾难";
            PreventsScoreGain = true;
            DestroyMarksToWin = 3;

            var mark = new CouncilActivationOption { OptionName = "放置时间标志" };
            mark.EffectDataList.Add(new EffectData
            {
                EffectId = "MSJZ03_1_TimeMarker",
                CardText = "行动，横置：在目标角色、附属或地区上放置一个时间标志，然后若该地区上有四个或更多时间标志，则毁灭该地区。",
                Timing = EffectTiming.CouncilActivated, ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character, KindAlt = TargetKind.Attachment, NeedsSelection = true,
                    SpecAlt = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "时间标志", "1", "目标" } },
                    new EffectAction { Verb = ActionVerb.DestroyArea, Args = new Array<string> { "目标所在地区" },
                        ThenDependent = true, RequirePredicate = "目标所在地区标志至少", RequireParam = "时间标志,4" },
                },
            });
            ActivationOptions.Add(mark);

            var summon = new CouncilActivationOption { OptionName = "生成钟摆祭司" };
            summon.EffectDataList.Add(new EffectData
            {
                EffectId = "MSJZ03_2_PendulumPriest",
                CardText = "行动，横置，弃一张【鸣钟教派】牌：在目标地区上生成一个钟摆祭司角色指示物。",
                Timing = EffectTiming.CouncilActivated, ActivateWindow = "行动",
                ActivateCondition = "横置本角色", NeedsAreaTarget = true, Target = null,
                CardCost = new CardCostSpec
                {
                    FromZone = "手牌", Count = 1, Filter = "组织:鸣钟教派",
                    AsDiscard = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.GenerateToken,
                        Args = new Array<string> { "TK009_zhongbaijisi", "1", "目标地区" } },
                },
            });
            ActivationOptions.Add(summon);
        }
    }
}
