using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// 抓牌是三个模式共同的必做部分。选择只抓牌时无需指定秘社；
    /// 若指定的秘社在响应期间失效，仍抓两张牌。
    /// </summary>
    public static class WM088_xianchangdiaocha_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM088_xianchangdiaocha", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Council) };

            // ① 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "WM088_1_NonAsset";
            data.EffectDataList.Add(nonAsset);

            // ② 行动：抓两张牌 ＋ 可选（放置 / 移除）一个【暴露】标志 —— 二选一 → Modes
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM088_2_DrawTwoAndOptionalExposed",
                CardText = "行动：抓两张牌。你可以在目标秘社上放置或移除一个【暴露】标志。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                ContinueWithoutLostTarget = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Modes = new Array<EffectMode>
                {
                    new EffectMode
                    {
                        Label = "在目标秘社上放置一个【暴露】标志",
                        CardText = "抓两张牌。你可以在目标秘社上放置一个【暴露】标志。",
                        Target = new TargetSpec { Kind = TargetKind.Council, NeedsSelection = true, Optional = true },
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "2" } },
                            new EffectAction
                            {
                                Verb = ActionVerb.PlaceCounter,
                                // [标志名, 数量, 对象]；对象"目标"＝本次选定的秘社
                                Args = new Array<string> { CouncilMarks.Exposed, "1", "目标" },
                            },
                        },
                    },
                    new EffectMode
                    {
                        Label = "从目标秘社上移除一个【暴露】标志",
                        CardText = "抓两张牌。你可以在目标秘社上移除一个【暴露】标志。",
                        Target = new TargetSpec { Kind = TargetKind.Council, NeedsSelection = true, Optional = true },
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "2" } },
                            new EffectAction
                            {
                                Verb = ActionVerb.RemoveCounter,
                                Args = new Array<string> { CouncilMarks.Exposed, "1", "目标" },
                            },
                        },
                    },
                    new EffectMode
                    {
                        Label = "只抓两张牌",
                        Target = new TargetSpec { Kind = TargetKind.None },
                        Actions = new Array<EffectAction>
                        {
                            new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "2" } },
                        },
                    },
                },
                Duration = "瞬时",
                FaqNote = "抓两张牌；然后可以（也可以不做）在选定的那个秘社上放一个或移走一个【暴露】标志。"
                        + "放置时若该秘社已有【隐秘】标志，会先等量抵消（净放置可能为 0）。",
            });
        }
    }
}
