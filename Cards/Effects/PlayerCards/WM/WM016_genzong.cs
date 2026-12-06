using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM016 跟踪（事务卡）。
    ///
    /// 卡文：
    ///   隐秘：在本次隐秘对抗后，目标猎手或仙灵角色获得［白眼］直到回合结束。
    ///   【隐秘】传闻
    ///   快速行动：从目标秘社上移除至多两个【隐秘】标志。
    ///
    /// 三条全部落地。
    ///
    /// 落地十问要点：
    ///  · ①「隐秘：在本次隐秘对抗后…」的**门禁由引擎内建**：`OnSecretDuelEnded` 收集侧只扫本次两张展示牌
    ///    （`TriggerContext.SecretDuelShown` / `IsSecretDuelParticipant`），并豁免生效区判定（展示牌已回牌库底）
    ///    ⇒ 卡脚本**不要**再写"是否参与"的条件，也不要用任何"赢了"类谓词（本时机**含平手**）。
    ///  · ①「目标猎手或仙灵」＝`Filter = "子类别:猎手,仙灵"`：同一段内逗号是 **OR**（`DeckSearchFilter` 按 `,` 拆分后
    ///    命中即通过）；段之间用 `;` 才是 AND。
    ///  · ①「［白眼］直到回合结束」＝`Gain` ＋ `Duration = "直到回合结束"`（`ApplyGain` 查 `timed` 后登记
    ///    `TimedMod`，回合末自动撤销）；图标名经 `IconToAttribute` 落到"调查/先手调查"属性通道。
    ///  · ② 「【隐秘】传闻」＝持续授予关键词 ＋ `PrereqSpec = CouncilMark(隐秘)`。2026-11-10 起
    ///    `TriggerRegistry.CollectInherentKeywordTriggers` 对**所有**卡面固有触发类关键词统一走
    ///    `InherentKeywordRule.HasActiveInherentKeyword`（尊重 `PrereqSpec`），不再只对传闻单独特判
    ///    ⇒ 没【隐秘】标志时不会静默多触发。
    ///  · ③「移除**至多**两个」＝`RemoveCounter` 的 `"至多"` 参数位（容量上限语义：能移多少移多少，
    ///    0 个也合法）。写成"至少"会在只有 1 个标志时整条静默不生效。
    /// </summary>
    public static class WM016_genzong_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM016_genzong", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【隐秘】传闻
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM016_2_FamousIfSecret",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "【隐秘】传闻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = FamousKeywordRule.Keyword, Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "【隐秘】传闻",
                FaqNote = "本方秘社有【隐秘】标志时本卡才具有传闻。",
            });

            // ① 隐秘：在本次隐秘对抗后，目标猎手或仙灵角色获得［白眼］直到回合结束
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM016_1_WhiteEyeIfParticipated",
                CardText = "隐秘：在本次隐秘对抗后，目标猎手或仙灵角色获得［白眼］直到回合结束。",
                Timing = EffectTiming.OnSecretDuelEnded,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    // 「猎手或仙灵」＝同一段内逗号（OR）；卡文没写归属 ⇒ 不限本方/敌方
                    Filter = "子类别:猎手,仙灵",
                    StructuredFilter = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Gain,
                        // [图标名, 数量, 谁]；"白眼"经 IconToAttribute 落"先手调查"属性
                        Args = new Array<string> { "白眼", "1", "目标" },
                    },
                },
                Duration = "直到回合结束",
                FaqNote = "只有本卡作为展示牌参与了本次隐秘对抗才触发（胜负平皆可）；"
                        + "目标须是**猎手或仙灵**，获得［白眼］直到回合结束。",
            });

            // ③ 快速行动：从目标秘社上移除至多两个【隐秘】标志
            data.TargetRules = new Array<TargetRule>
            {
                new TargetRule { Kind = TargetKind.Council },   // 卡文只写"目标秘社"，不限归属
            };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM016_3_RemoveAtMostTwoSecret",
                CardText = "快速行动：从目标秘社上移除至多两个【隐秘】标志。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,        // "快速行动"＝可在响应窗口打出
                Target = new TargetSpec { Kind = TargetKind.Council, NeedsSelection = true },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.RemoveCounter,
                        // [标志名, 数量, 对象, **至多**]；"至多"位置无关，扫描整个 Args
                        Args = new Array<string> { "隐秘", "2", "目标", "至多" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "移除**至多**两个：目标秘社上只有 1 个【隐秘】标志时也能打出并移除 1 个（不是整条不生效）。",
            });
        }
    }
}
