using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Script.CouncilCards.LC
{
    /// <summary>
    /// MSLC05_liedizhanglao（劣地长老）—— 洛城（LC）秘社批次 2。
    ///
    /// 卡文（来源 Card.xml，`<set num="205">洛城`，`白·圣贤`）：
    ///   持续：构筑时你的牌组中只能包含【白】和【中立】派系的牌，以及其他派系【星】领域的牌。
    ///   行动，3，横置：若你具有【先手标志】，则在目标地区上生成一个黄昏界域独有附属指示物。
    ///   持续：若你手牌数量比对手的更多，则所有黄昏地区略过战斗对抗步骤。
    ///   初始手牌：6。
    ///
    /// 三条全部对战可用（无战役专用内容、无 FAQ 排除项）：
    ///  · ① 构筑限制：白名单【白】【中立】＋ 例外规则**其他派系的【星】领域牌**——
    ///    与 MSJC010 貘组"黄＋中立＋其他派系星领域"完全同构，照抄其 `.tres` 写法（`CouncilExceptionRule`）；
    ///  · ②「行动3，横置 → 若具有【先手标志】则生成黄昏界域独有附属指示物」：
    ///    条件挂 `EffectData.Condition`（整条能力都受"先手标志"约束，不是动作级）；
    ///    指示物＝`TK002_huanghunjieyu` 的**附属版**，由 `GenerateToken` 的 `Args[3] = "结附"` 显式指定
    ///    （该模板的 `CategoryFlag` 尚未写附属位，靠参数而不是靠猜）；
    ///  · ③「持续：手牌多于对手 ⇒ **所有黄昏地区**略过战斗对抗步骤」：
    ///    `StaticEffectList`（`Timing = Continuous`）＋ `StaticKind.GlobalAreaCombatSkip`，
    ///    `Param = "战斗;黄昏"`（对抗名;地区子类别），前提 `Condition = 手牌多于对手`。
    ///
    /// ⚠ 三条纪律：
    ///  · ③ 必须写 `Continuous` 而不是 `Static`——登记表类规则只在 `RegisterPersistent` 的 Continuous
    ///    分支被消费，写 `Static` 会静默失效（与 `AbilityLockInArea` 同一个坑）；
    ///  · ③ 的条目 **`Actions` 必须为空**：`TriggerRegistry.CollectCouncilEventTriggers` 只收
    ///    "`Actions` 非空"的条目，带动作的持续声明会被当成"每回合都会发生的触发"重复入堆栈；
    ///  · ② 的落点用 `NeedsAreaTarget` 的 `targetAreaId`（卡文"**目标**地区"，不限城市）；
    ///    秘社实例没有 `ZoneDetailId`，不声明它就会落到空地区、指示物静默不生成。
    /// </summary>
    [GlobalClass]
    public partial class MSLC05_liedizhanglao : CouncilCardData
    {
        /// <summary>黄昏界域（结附于目标地区、使该地区额外具有「黄昏」「异界」类别）＝`TK002`。</summary>
        public const string DuskRealmTokenUid = "TK002_huanghunjieyu";

        public MSLC05_liedizhanglao()
        {
            // —— 选项1：行动3，横置；若有【先手标志】则在目标地区生成一个黄昏界域独有附属指示物 ——
            var opt1 = new CouncilActivationOption { OptionName = "横置·3费·有先手标志则生成黄昏界域附属指示物" };
            opt1.EffectDataList.Add(new EffectData
            {
                EffectId = "MSLC05_1_GenerateDuskRealmToken",
                Timing = EffectTiming.CouncilActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 3,
                Forced = false,
                Condition = new EffectCondition { Predicate = "具有先手标志" },
                NeedsAreaTarget = true,                     // 「**目标**地区」（不限城市）
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.GenerateToken,
                        // [模板UID, 数量, 落点, 落点方式]
                        Args = new Array<string> { DuskRealmTokenUid, "1", "目标地区", "结附" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "只有具备【先手标志】时才能发动（没有就先手标志就不可发动，不是发动后无效）。"
                          + "生成的是**结附于目标地区**的黄昏界域附属指示物，使该地区额外具有「黄昏」和「异界」类别。",
            });

            ActivationOptions.Add(opt1);

            // —— 持续：手牌数量比对手多 ⇒ 所有黄昏地区略过战斗对抗步骤 ——
            // ⚠ `Actions` 保持为空：否则会被 `CollectCouncilEventTriggers` 当成"每回合都发生的触发"收集起来。
            StaticEffectList.Add(new EffectData
            {
                EffectId = "MSLC05_S_GlobalDuskCombatSkip",
                Timing = EffectTiming.Continuous,           // 登记表类规则必须 Continuous（写 Static 会静默失效）
                Condition = new EffectCondition { Predicate = "手牌多于对手" },
                Target = null,
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect
                    {
                        Kind = StaticKind.GlobalAreaCombatSkip,
                        Param = "战斗;黄昏",                 // 对抗名;地区子类别
                    },
                },
                ContinuousEffect = "若手牌比对手多，则所有黄昏地区略过战斗对抗步骤",
                Duration = "常驻",
            });
        }
    }
}
