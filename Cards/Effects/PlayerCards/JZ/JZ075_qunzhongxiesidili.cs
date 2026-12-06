using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ075 群众歇斯底里 效果（附属，`Cost = 1`，`CategoryFlag` 已带 附属）。
    /// 卡文：**结附于目标城市地区。** 持续：**只要群众歇斯底里未横置**，受此结附的地区略过调查对抗步骤。
    ///
    /// · 结附目标 ＝ `TargetRule.Make(TargetKind.Area)`（"结附于目标地区"，与 LC009 同款写法）；
    /// · 「**城市**地区」＝ `PlayAreaSubCategory = "城市"`——判据唯一收口
    ///   `EffectEngine.IsLegalPlayAreaTarget`（`TurnManager` 打出时用**本次选出为目标地区的那个 UID** 复检）；
    ///   地区子类别来自 `AreaTemplate.SubCategories`（DQ003 京都 / DQ004 伦敦 等 20 个地区带「城市」）。
    ///   ⚠ 没有给附属写"结附目标筛选"的新通道：结附地区的卡，其"打出目标地区"就是"结附目标"，
    ///   同一个 UID 走同一条判据，不必再造一份（JZ043 打出到城市地区用的是同一字段）。
    /// · 前提 ＝ `PrereqKind.SelfUntapped`（"只要…**未横置**"）——横置/重置会走
    ///   `CardStateChanged(TappedChanged) → ReevaluatePrereqs`，故"横置即失效、重置即恢复"不用卡脚本做事；
    /// · 效果 ＝ `StaticKind.SkipAreaCombat` + `Param="调查"`：语义是**该步骤在流程里直接不存在**
    ///   （不进入该阶段、不开该步骤的优先权窗口），消费点 `TurnManager.NextCombatStepOfArea`
    ///   → `EffectEngine.AreaSkipsCombat`，按卡**当前**所在地（附属的 `ZoneDetailId`＝所结附地区）实时匹配；
    ///   ⚠ 必须 `Timing = Continuous`：`StaticEffects` 只在持续效果登记表里才生效（写 `Static` ⇒ 恒空、静默失效）。
    /// </summary>
    public static class JZ075_qunzhongxiesidili_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ075_qunzhongxiesidili", Build);

        private static void Build(PlayerCardData data)
        {
            // 打出/结附目标＝任意地区（"城市"由 PlayAreaSubCategory 另行限定）
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Area),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ075_1_SkipInvestigationWhileUntapped",
                CardText = "结附于目标城市地区 持续：只要群众歇斯底里未横置，受此结附的地区略过调查对抗步骤。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                PlayAreaSubCategory = "城市",          // "目标**城市**地区"
                ContinuousPrereq = "本卡未横置",
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.SelfUntapped },
                ContinuousEffect = "受此结附的地区略过调查对抗步骤",
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.SkipAreaCombat, Param = "调查" },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "只能结附在城市地区；未横置时该地区的调查对抗步骤直接不存在（阶段推进时跳过）；" +
                          "本卡一旦横置即失效，重置后恢复。",
            });
        }
    }
}
