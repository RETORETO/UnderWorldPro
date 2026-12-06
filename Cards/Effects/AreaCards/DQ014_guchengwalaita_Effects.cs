using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ014 古城瓦莱塔 —— 地区卡**行动能力**（玩家双击地区发动）。
    ///
    /// 卡文（简体）：「行动，1，横置一个位于本地区的角色：进行一次隐秘对抗。
    /// **双方玩家都可以发动本能力，且每回合只能发动一次**。」
    /// 卡文（繁体）：「行動，1，橫置一個位於本地區的角色：進行一次隱秘對抗。
    /// 雙方玩家都可以發動本能力，且每回合只能發動一次。」
    ///
    /// 实现（`EffectTiming.AreaActivated` + `EffectEngine.ActivateAreaAbility`）：
    ///  · `Cost = 1` —— 印刷费用 1，由**发动者**支付（不是地区控制者）；
    ///  · `TapAreaCharacterCost = true` —— 代价「横置一个位于本地区的角色」。候选＝该地区内正面朝上、
    ///    类别含角色、未横置、且 **`ControllerId == 发动者** 的卡（用户 2026-11 口径：
    ///    "作为费用支付的角色只能横置发动效果的玩家自己的"）。多个候选时由服务端逐项问玩家；
    ///  · `MaxUsesPerTurn = 1` —— **双方各自计数**（键＝`地区UID#EffectId#玩家号`），
    ///    A 玩家用过之后 B 玩家依然可以再发动一次；
    ///  · `ActivateWindow = "行动"` —— 自己的行动步骤 + 堆叠为空 + 有行动权；
    ///  · 动作只有一条 `SecretDuel`（隐秘对抗规则纯逻辑在 `SecretDuelRule`，四步流程在 `EffectEngine`）。
    ///
    /// 与 DQ019 梦之回廊的差异：只有赢取触发不同，行动能力**完全同款**（卡文一字不差）。
    /// 两条效果各自独立声明（不复用同一个 EffectData 实例），因为 `EffectId` 是"每次发动"的计数键，
    /// 两张不同地区的计数本来就该分开。
    /// </summary>
    public static class DQ014_guchengwalaita_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ014_guchengwalaita", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ014_A_AreaActionSecretDuel",
                Timing = EffectTiming.AreaActivated,
                Cost = 1,
                TapAreaCharacterCost = true,
                MaxUsesPerTurn = 1,
                ActivateWindow = "行动",
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.None,
                    MassMode = MassMode.Single,
                    NeedsSelection = false,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.SecretDuel },
                },
                Duration = "瞬时",
                FaqNote = "行动1，横置一个位于本地区的角色（须为你自己操控）：进行一次隐秘对抗。" +
                          "双方玩家都可发动，且每回合各自只能发动一次。",
            });
        }
    }
}
