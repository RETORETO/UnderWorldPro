using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ019 梦之回廊 —— 地区卡：**赢取触发** + **行动能力**。
    ///
    /// 卡文：
    ///  · 行动1，横置一个位于本地区的角色：进行一次隐秘对抗。双方玩家都可以发动本能力，且每回合只能**各**发动一次。
    ///  · 赢取触发：移除所有秘社上的【暴露】和【隐秘】标志。
    ///
    /// 行动能力部分（2026-11 补齐）：走 `EffectTiming.AreaActivated`，与 DQ014 古城瓦莱塔同款
    /// （费用 1 + 横置本地区一个**本方**角色；双方各自计数，每回合各一次）。
    /// 赢取触发部分见下方原实现说明。
    /// </summary>
    public static class DQ019_mengzhihuilang_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ019_mengzhihuilang", Build);

        private static void Build(AreaCardData data)
        {
            // ===== 行动能力（双击地区发动）=====
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ019_B_AreaActionSecretDuel",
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

            // ===== 赢取触发（移除双方秘社的【暴露】/【隐秘】）=====
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ019_A_WinTriggerClearCouncilMarks",
                Timing = EffectTiming.AreaWinTrigger,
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
                        Verb = ActionVerb.RemoveCounter,
                        Args = new Array<string> { "隐秘", "全部", "所有秘社" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.RemoveCounter,
                        Args = new Array<string> { "暴露", "全部", "所有秘社" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "赢取梦之回廊：移除所有秘社（双方）上的【暴露】与【隐秘】标志。",
            });
        }
    }
}
