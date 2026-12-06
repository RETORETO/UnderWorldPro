using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ025 日月潭 —— 地区卡"赢取触发"效果。
    ///
    /// 卡文：赢取触发：每位玩家各选择一个其所操控的、**位于其他地区**的角色，将该角色移回其拥有者手中。
    ///
    /// 实现：`EachPlayerPick{"争夺区","!朝向:暗藏","必须","回手","其他地区"}`
    ///  · 每位玩家（先手优先）从**自己操控的争夺区角色**里挑一张（`Kind.SelectTarget` 场上点选）；
    ///  · `Args[1]="!朝向:暗藏"` ⇒ 排除**暗藏者**（DeckSearchFilter 取反段：暗藏者不在候选内）；
    ///  · `Args[4]="其他地区"` ⇒ 排除本次结算的目标地区（＝被赢取地区）。⚠ 赢取触发是流程第5步，
    ///    该地区的卡已归位离场 ⇒ 实际上候选就是"全场剩下的自己角色"；
    ///  · `Args[3]="回手"` ⇒ `CardManager.ReturnCardToHand`（回**拥有者**手中）；
    ///  · 强制项（卡文"各选择"，没有"可以"）⇒ 有候选就必须选；无候选的玩家跳过；
    ///  · 每位选定即落地并推快照，后一位能看到前一位的选择。
    /// </summary>
    public static class DQ025_riyuetan_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ025_riyuetan", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ025_A_WinTriggerEachPlayerBounceOne",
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
                        Verb = ActionVerb.EachPlayerPick,
                        Args = new Array<string> { "争夺区", "!朝向:暗藏", "必须", "回手", "其他地区" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "赢取日月潭：每位玩家各选择一个自己所操控的、位于其他地区且**非暗藏者**的角色，移回其拥有者手中（暗藏者不在候选内）。",
            });
        }
    }
}
