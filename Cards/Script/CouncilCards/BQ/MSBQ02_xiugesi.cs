using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;
using Script.Enums;

namespace Cards.Script.CouncilCards.BQ
{
    /// <summary>
    /// 修格斯秘社的构筑、失控、命令与任务胜利。
    ///
    /// 卡文（来源 文档/附件/Card.xml，简体段）：
    /// 持续：构筑时选择一张副名称为修格斯的角色牌作为你的核心角色。你的牌组中只能包含【灰】、【红】和【中立】派系的牌，并必须包含12张以上命令牌。
    /// 强制触发：当你打出或付费翻面一张【红】牌时，在此秘社上放置一个失控标志。失控标志上限为三个。
    /// 持续：若此秘社上有三个失控标志，核心角色牌获得混乱，且你只能打出核心角色牌和命令牌。
    /// 快速行动，支付1【名誉点】：本回合中你下一张打出的命令牌的所需费用减少1。
    /// 触发：当你赢得三张或更多任务牌时，你赢得本局游戏的胜利。
    /// 核心 初始手牌：5
    ///
    /// </summary>
    [GlobalClass]
    public partial class MSBQ02_xiugesi : CouncilCardData
    {
        public MSBQ02_xiugesi()
        {
            CounterLimits[CouncilMarks.Runaway] = 3;
            CoreRunawayThreshold = 3;
            RegisterRunawayTrigger();
            RegisterCommandDiscount();
            RegisterTaskVictory();
        }

        private void RegisterRunawayTrigger()
        {
            StaticEffectList.Add(new EffectData
            {
                EffectId = "MSBQ02_2_RunawayOnRedPlayOrPaidReveal",
                Timing = EffectTiming.OnCardPlayed,
                Scope = ZoneScope.CouncilZone,
                EventCardFilter = "派系:红",
                Condition = new EffectCondition { Predicate = "TriggerBySelf" },
                Target = new TargetSpec { NeedsSelection = false },
                Forced = true,
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { CouncilMarks.Runaway, "1", "自身" } },
                },
                CardText = "强制触发：当你打出或付费翻面一张【红】牌时，在此秘社上放置一个失控标志。失控标志上限为三个。",
            });
        }

        private void RegisterCommandDiscount()
        {
            var option = new CouncilActivationOption { OptionName = "支付1名誉点：下一张命令牌费用减少1" };
            option.EffectDataList.Add(new EffectData
            {
                EffectId = "MSBQ02_4_NextCommandDiscount",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "快速行动",
                RenownCost = 1,
                Target = null,
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Gain, Args = new Array<string> { "费用减少", "1", "子类别:命令", "一次性", "打出" } },
                },
                Duration = "直到回合结束",
                CardText = "快速行动，支付1【名誉点】：本回合中你下一张打出的命令牌的所需费用减少1。",
            });
            ActivationOptions.Add(option);
        }

        private void RegisterTaskVictory()
        {
            StaticEffectList.Add(new EffectData
            {
                EffectId = "MSBQ02_5_ThreeTaskAreasWin",
                Timing = EffectTiming.OnTaskAreaWon,
                Scope = ZoneScope.CouncilZone,
                Condition = new EffectCondition { Predicate = "OwnTaskWinsAtLeast", Param = "3" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Godot.Collections.Array<EffectAction> { new() { Verb = ActionVerb.WinMatch } },
                CardText = "触发：当你赢得三张或更多任务牌时，你赢得本局游戏的胜利。",
            });
        }
    }
}
