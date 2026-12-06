using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Script.CouncilCards.BQ
{
    /// <summary>
    /// MSBQ04_tianwenshanzhuang（天闻山庄，“无所不晓”）—— BQ 秘社（`秘社-宗门`；中立；初始手牌 6）。
    ///
    /// 卡文（来源 `MSBQ04_tianwenshanzhuang.tres`）：
    ///  · 持续：构筑时你的牌组中只能包含任意一个颜色派系和中立派系的牌。（`MS-R02` 构筑限制模型待裁定）
    ///  · 持续：若你具有【先手标志】，则在进行隐秘对抗时你所展示的牌获得+1。
    ///  · 行动，2，横置：检视目标玩家的手牌，或检视目标暗藏者，或检视目标秘密计划。
    ///  · 初始手牌：6
    ///
    /// 落地要点：
    ///  · ① 持续（`StaticEffectList`）：`SecretDuelShownBonus = 1` ＋ `PrereqSpec{ Kind = PrereqKind.FirstPlayerMark }`
    ///    ＋ 空筛选（不限展示牌类别/派系）；由 `EffectEngine.PersistentDuelBonus` 秘社循环校验 `EvaluatePrereq` 后生效；
    ///  · ② 行动，2，横置（1 条 `CouncilActivationOption` ＋ 3 条 `EffectData` ＋ 等长 `ChildLabels`，对照 `MSJC010`）：
    ///      - `MSBQ04_2a_InspectPlayerHand`：`TargetKind.Player` ＋ `Inspect{"目标玩家手牌"}`；
    ///      - `MSBQ04_2b_InspectCovert`：`TargetKind.Covert` ＋ `Inspect{"目标"}`；
    ///      - `MSBQ04_2c_InspectSecretPlan`：`TargetKind.Attachment` ＋ `TargetRestriction.CovertOrFaceDownSecretPlan`
    ///        （仅匹配背面结附于秘社的秘密计划）＋ `Inspect{"目标"}`。
    /// </summary>
    [GlobalClass]
    public partial class MSBQ04_tianwenshanzhuang : CouncilCardData
    {
        public MSBQ04_tianwenshanzhuang()
        {
            // ① 持续：若你具有【先手标志】，则在进行隐秘对抗时你所展示的牌获得+1
            StaticEffectList.Add(new EffectData
            {
                EffectId = "MSBQ04_1_FirstPlayerSecretDuelPlus1",
                CardText = "持续：若你具有【先手标志】，则在进行隐秘对抗时你所展示的牌获得+1。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.CouncilZone,
                ContinuousPrereq = "若你具有【先手标志】",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.FirstPlayerMark,
                },
                ContinuousEffect = "若你具有【先手标志】，则在进行隐秘对抗时你所展示的牌获得+1",
                SecretDuelShownBonus = 1,
                SecretDuelShownBonusFilter = "",
                Target = null,
                Duration = "常驻",
                FaqNote = "仅当控制者具有【先手标志】时生效；对隐秘对抗中展示的任意牌均 +1，不限颜色或类别。",
            });

            // ② 行动，2，横置：检视目标玩家的手牌，或检视目标暗藏者，或检视目标秘密计划
            var opt = new CouncilActivationOption
            {
                OptionName = "行动2·横置·检视目标玩家手牌／暗藏者／秘密计划",
                ChildLabels = new Array<string>
                {
                    "检视目标玩家的手牌",
                    "检视目标暗藏者",
                    "检视目标秘密计划",
                },
            };

            opt.EffectDataList.Add(new EffectData
            {
                EffectId = "MSBQ04_2a_InspectPlayerHand",
                CardText = "行动，2，横置：检视目标玩家的手牌。",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 2,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Player,
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Inspect,
                        Args = new Array<string> { "目标玩家手牌" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "支付 2 点费用并横置天闻山庄，私下检视目标玩家的手牌。",
            });

            opt.EffectDataList.Add(new EffectData
            {
                EffectId = "MSBQ04_2b_InspectCovert",
                CardText = "行动，2，横置：检视目标暗藏者。",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 2,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Covert,
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Inspect,
                        Args = new Array<string> { "目标" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "支付 2 点费用并横置天闻山庄，私下检视场上目标暗藏者。",
            });

            opt.EffectDataList.Add(new EffectData
            {
                EffectId = "MSBQ04_2c_InspectSecretPlan",
                CardText = "行动，2，横置：检视目标秘密计划。",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 2,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Attachment,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.CovertOrFaceDownSecretPlan },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Inspect,
                        Args = new Array<string> { "目标" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "支付 2 点费用并横置天闻山庄，私下检视目标背面秘密计划（不命中普通正面附属或暗藏者）。",
            });

            ActivationOptions.Add(opt);
        }
    }
}
