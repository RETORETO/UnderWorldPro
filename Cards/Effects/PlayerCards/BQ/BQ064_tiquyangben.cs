using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ064 提取样本（事务，命令/研究，国家机构，费用 3，红红，无领域，隐秘：+4）。
    /// 卡文：
    ///   隐秘：+4（由 .tres SecretValue = 4 表达，非效果条目）
    ///   行动：从本方秘社上移除所有失控标志。每有一个标志因此被移除，就抓一张牌。
    /// </summary>
    public static class BQ064_tiquyangben_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ064_tiquyangben", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ064_1_RemoveAllOutOfControlAndDraw",
                CardText = "行动：从本方秘社上移除所有失控标志。每有一个标志因此被移除，就抓一张牌。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                Forced = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ValueExpr = "上一条动作数量",
                ValueAtResolve = true,
                AllowZeroValue = true,
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.RemoveCounter,
                        Args = new Array<string> { "失控标志", "全部", "己方秘社" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "$X" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "移除本方秘社上全部「失控标志」，按实际移除数量（`上一条动作数量`）抓等量牌；若本方秘社无失控标志则移除 0、抓 0 张牌。",
            });
        }
    }
}
