using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ017 星野葵（角色 / 人类·猎手 / 猎魔人 / 费用 2 / 绿忠诚 1 / 先手战 1 / 势 1 / 防 1 / 唯一）。
    ///
    /// 卡文：**进场触发：若本方秘社上没有【暴露】，将你墓地中的目标装备或武器附属牌放置进场并结附于星野葵上。
    ///        快速行动1：横置星野葵，其获得屏障直到回合结束。**
    ///
    /// 落地十问要点：
    ///  · ① 进场触发：`EnterTrigger` ＋ `Scope = AreaZone` ＋ `Forced = false`（非强制触发）；
    ///      - 条件＝`CouncilMarkEquals(暴露,0)`（收集与结算均校验本方秘社无【暴露】标志）；
    ///      - 目标＝本方墓地中的装备或武器附属牌（`TargetKind.Graveyard` ＋ `StructuredFilter = true`
    ///        ＋ `Filter = "类别:附属;子类别:装备,武器"` ＋ `Restrictions = [Friendly]`）；
    ///      - 动作＝`ActionVerb.Attach{"自身"}` ＋ `RequireSourceVersionUnchanged = true`：
    ///        不弹窗另选宿主，直接将墓地目标附属结附于星野葵自身；若结算前星野葵离场/翻面（版本变动）
    ///        或墓地被封锁或目标附属不满足宿主结附限制，则不结附。
    ///  · ② 快速行动1：`CharacterActivated` ＋ `ActivateWindow = "快速"` ＋ `Cost = 1` ＋ `Forced = false`；
    ///      - 「横置星野葵」位于冒号后属于效果而非发动代价（对照 `XG002`），动作链为
    ///        `Tap{"自身"}` ＋ `Gain{"屏障","1","自身"}`（两条均带 `RequireSourceVersionUnchanged = true`，
    ///        无「若如此做」从属，独立结算，持续至回合结束）。
    /// </summary>
    public static class BQ017_xingyekui_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ017_xingyekui", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 进场触发：若本方秘社无【暴露】，将本方墓地目标装备或武器附属牌放置进场并结附于星野葵上
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ017_1_EnterAttachEquipFromGraveyard",
                CardText = "进场触发：若本方秘社上没有【暴露】，将你墓地中的目标装备或武器附属牌放置进场并结附于星野葵上。",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                RequireSourceVersionUnchanged = true,
                Condition = new EffectCondition
                {
                    Predicate = "CouncilMarkEquals",
                    Param = CouncilMarks.Exposed + ",0",
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Graveyard,
                    NeedsSelection = true,
                    StructuredFilter = true,
                    Filter = "类别:附属;子类别:装备,武器",
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Attach,
                        Args = new Array<string> { "自身" },
                        RequireSourceVersionUnchanged = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "仅当本方秘社无【暴露】标志时触发；直接将选定的本方墓地装备或武器附属结附于星野葵（不另选宿主）；"
                        + "入堆叠后若星野葵离场/翻面（版本变动）则不结附。",
            });

            // ② 快速行动1：横置星野葵，其获得屏障直到回合结束
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ017_2_QuickTapGainBarrier",
                CardText = "快速行动1：横置星野葵，其获得屏障直到回合结束。",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "快速",
                Cost = 1,
                Forced = false,
                RequireSourceVersionUnchanged = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Tap,
                        Args = new Array<string> { "自身" },
                        RequireSourceVersionUnchanged = true,
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Gain,
                        Args = new Array<string> { "屏障", "1", "自身" },
                        RequireSourceVersionUnchanged = true,
                    },
                },
                Duration = "直到回合结束",
                FaqNote = "支付 1 点费用发动（横置星野葵写在冒号后属于效果而非发动代价）；结算时横置自身并获得屏障直到回合结束，"
                        + "入堆叠后若版本变动则两项均不生效。",
            });
        }
    }
}
