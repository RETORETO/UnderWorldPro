using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ013 埃里伯斯山 —— 地区卡"赢取触发"效果（赢取流程第5步，赢取者可选是否发动）。
    ///
    /// 卡文（赢取触发）：在**所有秘社**上各放置一个【隐秘】标志。
    ///
    /// 实现：`PlaceCounter{"隐秘","1","所有秘社"}`。
    ///  · `Args[2]` 的"对象"写成**秘社集合**（`所有秘社` ＝ 双方秘社），由
    ///    `EffectEngine.PlaceCounterOnCouncilSet` 处理——秘社是"每方各一张"的固定结构，
    ///    既不在 `MassTargetPool`（只枚举争夺区）的候选里，也不该让玩家"选一个秘社"；
    ///  · 落点唯一收口 `CouncilMarks.Add`：**含"隐秘↔暴露等量抵消"**，故"净放置"可能小于名义数量
    ///    （对手秘社若已有【暴露】，本卡的【隐秘】会先抵掉它）。
    /// </summary>
    public static class DQ013_ailibosishan_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ013_ailibosishan", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ013_A_WinTriggerSecretOnAllCouncils",
                Timing = EffectTiming.AreaWinTrigger,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.None,          // 不需要玩家选择目标（对象是固定的"双方秘社"）
                    MassMode = MassMode.Single,
                    NeedsSelection = false,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "隐秘", "1", "所有秘社" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "赢取埃里伯斯山：在双方秘社上各放置一个【隐秘】标志（若该秘社上有【暴露】，等量抵消后净放置可能为 0）。",
            });
        }
    }
}
