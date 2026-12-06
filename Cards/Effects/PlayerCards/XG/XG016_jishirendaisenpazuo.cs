using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    /// <summary>
    /// XG016 技师人代森帕佐 效果（角色）。
    /// 卡文：**【暴露】领袖　时间标志1　准备步骤触发：在目标角色或附属上放置X个时间标志，
    ///        X为已毁灭的地区数量。　持续：在本方角色上每有一个时间标志，该本方角色就获得+1防御力。
    ///        在敌方角色上每有一个时间标志，该敌方角色就获得-1防御力。**
    ///
    /// 本轮落地 ①②③：
    ///  ① 【暴露】领袖（持续授予 `Keyword=领袖` ＋ `CouncilMark(暴露,1)`，与 XG002 同款）；
    ///  ② 时间标志1（`KeywordEffects.Marker("时间标志",1)`：进场强制触发，给本卡放 1 个时间标志）；
    ///  ③ 准备步骤：在目标角色或附属上放 X 个时间标志，X＝已毁灭的地区数量 ——
    ///     `OnTurnStarted` ＋ `ValueExpr="计数:已毁灭地区"` ＋ `PlaceCounter{"时间标志","$X","目标"}`
    ///     （`$X` 由 `SubstituteValueArgs` 统一替换；计数表达式与 `AreaManager.GetDestroyedAreaUids`
    ///      同一判据，**不含**已进计分区的地区）。X＝0 时收集阶段即判"不算发动"（不白结算一次）。
    ///     目标"角色**或**附属"走 `KindAlt`（与 JC013 貘同款）。
    ///
    /// ⛔→✅ ④「在本方角色上每有一个时间标志 +1 防御／在敌方角色上每有一个时间标志 -1 防御」：
    ///    本轮由 `NP57` 打通——`StaticKind.DefensePerMarkerBySide`，`Param="时间标志:本方:+1"` 与
    ///    `"时间标志:敌方:-1"` **两条** `StaticEffect`（方向相反，不是一条效果的缩放）。
    ///    **为什么不能用 `ScaleExpr`**：那条求值上下文是**来源卡**（读来源自己的标志），
    ///    而卡文要的是**每张角色按它自己的标志数**各自缩放；也不能用 `DefenseSetByDynamic`（那是"成为 N"）。
    ///    有效期＝读时重算：`EffectEngine.RefreshMarkerScaledDefense` 在 `ReevaluatePrereqs` 的早退之前
    ///    全场重算并写 `CardInstance.MarkerDefenseDelta`，故标志增减自动跟随。
    /// </summary>
    public static class XG016_jishirendaisenpazuo_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XG016_jishirendaisenpazuo", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【暴露】领袖
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG016_1_LeaderIfExposed",
                CardText = "【暴露】领袖",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【暴露】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Exposed,
                    Amount = 1,
                },
                ContinuousEffect = "领袖",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = LeaderRule.Keyword, Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "秘社上有【暴露】标志时才有领袖。",
            });

            // ② 时间标志1（强制进场触发：给自己放 1 个）
            var marker = KeywordEffects.Marker("时间标志", 1);
            marker.EffectId = "XG016_2_TimeMarkerOnEnter";
            marker.CardText = "时间标志1";
            data.EffectDataList.Add(marker);

            // ③ 准备步骤：X＝已毁灭地区数，在目标角色或附属上放 X 个时间标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG016_3_TimeMarkersByDestroyedAreas",
                CardText = "准备步骤触发：在目标角色或附属上放置X个时间标志，X为已毁灭的地区数量。",
                Timing = EffectTiming.OnTurnStarted,
                Forced = false,
                ValueExpr = "计数:已毁灭地区",
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    KindAlt = TargetKind.Attachment,   // "目标角色**或**附属"
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "时间标志", "$X", "目标" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "X＝场上**已毁灭**的地区数（计分区里的地区不算）；X＝0 时整条不算发动。",
            });

            // ④ 持续：本方角色每个时间标志 +1 防御、敌方角色每个时间标志 -1 防御（NP57）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG016_4_DefensePerTimeMarker",
                CardText = "持续：在本方角色上每有一个时间标志，该本方角色就获得+1防御力。" +
                           "在敌方角色上每有一个时间标志，该敌方角色就获得-1防御力。",
                Timing = EffectTiming.Static,
                Scope = ZoneScope.AreaZone,
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.DefensePerMarkerBySide, Param = "时间标志:本方:+1" },
                    new StaticEffect { Kind = StaticKind.DefensePerMarkerBySide, Param = "时间标志:敌方:-1" },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "增减量取**每张角色自己的**时间标志数：本方角色每个标志 +1 防御，敌方角色每个标志 -1 防御；" +
                          "标志增减当场生效。攻方/守方按来源卡与本卡的控制者是否相同区分。",
            });
        }
    }
}
