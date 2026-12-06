using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ108 山火（事务 / 灾难 / 费用 1 / 中立）。
    /// 卡文：**快速行动：每位玩家各牺牲一个附属。遏制1。**
    ///
    /// 实现要点：
    ///  · 快速事务：`Timing = OnSorceryCast` ＋ `PlayTiming = PlayTiming.Response`（有优先权即可打出）。
    ///  · 动作①：`SacrificeChoice{"附属","每位玩家"}`（同 LC004：每位玩家各自选择牺牲一个本方附属，无附属者跳过）。
    ///  · 动作②：`Curb{"1"}`（`ThenDependent = false`：两句独立，即使场上没有任何附属可牺牲，遏制 1 仍照常结算）。
    /// </summary>
    public static class BQ108_shanhuo_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ108_shanhuo", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ108_1_EachSacrificeAttachmentAndCurb1",
                CardText = "快速行动：每位玩家各牺牲一个附属。遏制1。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.SacrificeChoice,
                        Args = new Array<string> { "附属", "每位玩家" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Curb,
                        Args = new Array<string> { "1" },
                        ThenDependent = false,
                    },
                },
                Duration = "瞬时",
                FaqNote = "快速行动可响应打出；每位玩家各自牺牲一个附属（无附属者跳过），随后独立结算遏制 1（对手移除 1 枚本方势力标志）。",
            });
        }
    }
}
