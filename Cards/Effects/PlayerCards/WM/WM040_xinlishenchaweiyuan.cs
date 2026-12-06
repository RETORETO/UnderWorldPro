using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM040 心理审察委员（角色 / 人类·学者·医疗员 / 费用 4 / 防御 2）。
    ///
    /// 卡文：**【暴露】公开　【暴露】机动
    ///        进场触发：移除所有秘社上的所有【暴露】标志，然后遏制X，X等于以此效果移除的【暴露】标志数量。
    ///        快速行动1，横置：在本方秘社上放置一个【暴露】标志，然后移除本地区上的所有本方角色上的创伤标志。**
    ///
    /// 本批落地两条**带前提的关键词**：
    ///  · 「【暴露】公开」＝**条件授予**：`Continuous` ＋ `PrereqSpec{Kind=CouncilMark, Param=暴露, Amount=1}`
    ///    ＋ `ContinuousGrants{Keyword, 公开}`。⚠ 不能写成无条件——没标志时也生效，是最隐蔽的一类错。
    ///  · 「【暴露】机动」＝机动是**触发式**能力（`ManeuverTrigger`），不是持续授予 ⇒ 前提只能写
    ///    **收集期条件** `CouncilMarkAtLeast{暴露,1}`（`PrereqSpec` 对触发不生效，写了也没人读）。
    ///
    /// 进场把双方秘社实际移除的暴露总数用于遏制。
    ///  · 「快速行动1，横置：放【暴露】＋移除**本地区所有本方角色**上的创伤标志」＝
    ///    `CharacterActivated` ＋ `ActivateWindow="快速行动"` ＋ `ActivateCondition="横置本角色"` ＋ `Cost=1`
    ///    （快速档：优先权即可发动，不被锁进行动窗口，见 `ActivateEligibility.NeedsActionWindow`），
    ///    动作 ① `PlaceCounter{"暴露","1","己方秘社"}`（走 `CouncilMarks.Add` 含互斥抵消）、
    ///    动作 ② `RemoveTrauma{"本地区本方角色"}`——**群体选择器**（2026-11-28 随本条补齐：
    ///    原先只能"自身/目标"单卡，卡文这句根本写不出来；敌方／异区角色一律不动）。
    /// </summary>
    public static class WM040_xinlishenchaweiyuan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM040_xinlishenchaweiyuan", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【暴露】公开 —— 条件授予（本方秘社有【暴露】标志时才具有「公开」）
            var pub = KeywordEffects.Public();
            pub.EffectId = "WM040_1_ExposedPublic";
            pub.CardText = "【暴露】公开";
            pub.ContinuousPrereq = "本方秘社有【暴露】标志";
            pub.PrereqSpec = new ContinuousPrereqSpec
            {
                Kind = PrereqKind.CouncilMark,
                Param = CouncilMarks.Exposed,
                Amount = 1,
            };
            pub.FaqNote = "本方秘社上有【暴露】标志时本卡具有「公开」；标志被移除后立即失去（实时求值）。";
            data.EffectDataList.Add(pub);

            // ② 【暴露】机动 —— 触发式能力，前提走收集期条件
            var maneuver = KeywordEffects.Maneuver();
            maneuver.EffectId = "WM040_2_ExposedManeuver";
            maneuver.CardText = "【暴露】机动";
            maneuver.Condition = new EffectCondition
            {
                Predicate = "CouncilMarkAtLeast",
                Param = "暴露,1",
            };
            maneuver.FaqNote = "本方秘社上有【暴露】标志时，对抗阶段开始才收集「机动」（机动是触发，不是持续授予）。";
            data.EffectDataList.Add(maneuver);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM040_3_EnterRemoveExposedThenCurb",
                CardText = "进场触发：移除所有秘社上的所有【暴露】标志，然后遏制X，X等于以此效果移除的【暴露】标志数量。",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,   // 普通触发默认可放弃（规则书 8.3.3／十问 §6.4；卡文无「强制」）
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ValueExpr = "上一条动作数量",
                ValueAtResolve = true,
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.RemoveCounter,
                        Args = new Array<string> { CouncilMarks.Exposed, "全部", "所有秘社" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Curb,
                        Args = new Array<string> { "$X", "对手" },
                        ThenDependent = true,
                    },
                },
                Duration = "瞬时",
            });

            // ④ 快速行动1，横置：在本方秘社上放置一个【暴露】标志，然后移除本地区所有本方角色上的创伤标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM040_4_FastActionExposedThenClearTrauma",
                CardText = "快速行动1，横置：在本方秘社上放置一个【暴露】标志，然后移除本地区上的所有本方角色上的创伤标志。",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "快速行动",
                ActivateCondition = "横置本角色",
                Cost = 1,
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { CouncilMarks.Exposed, "1", "己方秘社" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.RemoveTrauma,
                        // Args[0]＝群体选择器：本地区所有**本方**角色（敌方与异区角色不动）
                        Args = new Array<string> { "本地区本方角色" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "先放【暴露】（秘社上原有【隐秘】时等量抵消，净放置可能为 0），"
                        + "再移除**本地区**所有**本方角色**上的全部创伤标志；敌方角色与其他地区的本方角色不受影响。",
            });
        }
    }
}
