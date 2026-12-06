using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ012 武陵源 —— 地区卡"赢取触发"效果（赢取流程第5步）。
    ///
    /// 卡文（两段，注意**触发强度不同**）：
    ///  · 「赢取**强制**触发：进行一次隐秘对抗。」⇒ `Forced = true`：进入触发排序窗后**不可放弃**
    ///    （联机网关路径 `ForceChoice=true`，见 `TurnManager.RunTriggerPhase`）；
    ///  · 「赢取触发：本局游戏中，你获胜所需的分数减少 2。」⇒ 普通赢取触发（`Forced = false`，
    ///    玩家仍可在排序窗里选"不加入堆叠"＝不发动），结算后**本局有效**。
    ///
    /// "你" ＝ 该地区实例的控制者。`AreaManager.ResolveAreaWon` 在步骤2~4 已把地区实例的
    /// `ControllerId` 改成赢取者，故两条效果的主体自然都是赢取者。
    ///
    /// 门槛下落点见 `PlayerManager.AddVictoryThresholdDelta`（逐玩家、下限 1 分）；
    /// 判定仍在 `PlayerManager.CheckGameOver`（分数区任一变动都会触发检查）。
    /// </summary>
    public static class DQ012_wulingyuan_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ012_wulingyuan", Build);

        private static void Build(AreaCardData data)
        {
            // ① 赢取**强制**触发：进行一次隐秘对抗（不可放弃）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ012_A_WinTriggerForcedSecretDuel",
                Timing = EffectTiming.AreaWinTrigger,
                Forced = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.None,          // 隐秘对抗不需要预先选目标
                    MassMode = MassMode.Single,
                    NeedsSelection = false,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.SecretDuel },
                },
                Duration = "瞬时",
                FaqNote = "赢取武陵源（强制）：立即进行一次隐秘对抗（双方各取牌库顶一张置入手牌 → 各秘密展示一张 → 比印刷费用＋隐秘值，胜者二选一）。此项不可放弃。",
            });

            // ② 赢取触发：本局游戏中，你获胜所需的分数减少 2（可选发动，结算后本局有效）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ012_B_WinTriggerLowerThreshold",
                Timing = EffectTiming.AreaWinTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.None,
                    MassMode = MassMode.Single,
                    NeedsSelection = false,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.LowerVictoryThreshold,
                        Args = new Array<string> { "2" },
                    },
                },
                Duration = "本局游戏",
                FaqNote = "赢取武陵源：本局游戏中，你获胜所需的分数减少 2（基准 8 ⇒ 6，逐玩家生效、下限 1 分）。",
            });
        }
    }
}
