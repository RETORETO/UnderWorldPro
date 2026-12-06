using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM042 新闻管控（事务卡 / 策略·媒体）。
    ///
    /// 卡文：
    ///   传闻
    ///   快速行动：选择一项：· 在所有秘社上各放置一个【暴露】标志。· 从所有秘社上各移除一个【暴露】标志。
    ///
    /// 落地十问要点：
    ///  · 「传闻」＝ **持续授予**关键词（`ContinuousGrants{Keyword "传闻"}`）。卡面固有即生效，
    ///    触发模板由 `KeywordEffects.RuntimeTriggerTemplates()` 合成，本侧不写 `Famous()`。
    ///  · 「快速行动」的事务卡一定是 `PlayTiming.Response`，且**不要**设 `LimitToActionPhaseOnly`
    ///    （写成 MainPhase + 限行动阶段会让"快速"失效，JC063/065/074 都修过）。
    ///  · 「选择一项」＝ `Modes`（EffectData 级）——本条效果**没有** `Actions`，两者不能并存。
    ///  · 「所有秘社上各…」＝ 秘社集合写法 `所有秘社`（`IsCouncilSetSubject`，DQ013/DQ019 同款）；
    ///    放置走 `CouncilMarks.Add`（含【隐秘】↔【暴露】等量抵消，净放置可能小于 1）。
    /// </summary>
    public static class WM042_xinwenguankong_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM042_xinwenguankong", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 传闻（卡面固有 → 声明持续授予即可）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM042_1_Famous",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "传闻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = FamousKeywordRule.Keyword, Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本卡具有传闻：被效果从手牌/牌库置入墓地时封印到目标角色上。",
            });

            // ② 快速行动：选择一项 → 所有秘社 ±1【暴露】
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM042_2_AllCouncilsExposed",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Modes = new Array<EffectMode>
                {
                    new EffectMode
                    {
                        Label = "在所有秘社上各放置一个【暴露】标志",
                        CardText = "在所有秘社上各放置一个【暴露】标志。",
                        Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction
                            {
                                Verb = ActionVerb.PlaceCounter,
                                Args = new Array<string> { CouncilMarks.Exposed, "1", "所有秘社" },
                            },
                        },
                    },
                    new EffectMode
                    {
                        Label = "从所有秘社上各移除一个【暴露】标志",
                        CardText = "从所有秘社上各移除一个【暴露】标志。",
                        Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction
                            {
                                Verb = ActionVerb.RemoveCounter,
                                Args = new Array<string> { CouncilMarks.Exposed, "1", "所有秘社" },
                            },
                        },
                    },
                },
                Duration = "瞬时",
                FaqNote = "快速行动，二选一：双方秘社各 +1【暴露】，或各 −1【暴露】。"
                        + "放置时会先抵消对方已有的【隐秘】（等量抵消），故净放置可能为 0。",
            });
        }
    }
}
