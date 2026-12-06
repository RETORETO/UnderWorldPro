using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ026 杭州 —— 地区卡"赢取触发"效果（赢取流程第5步，赢取者可选是否发动）。
    ///
    /// 卡文（赢取触发）：在**每位玩家的秘社**上各放置一个【隐秘】。
    ///
    /// 实现：`PlaceCounter{"隐秘","1","每位玩家的秘社"}`。
    /// 与 DQ013（埃里伯斯山「所有秘社」）**同一机制、同一落点**（`PlaceCounterOnCouncilSet`），
    /// 只是卡文写法不同；两种写法在本工程里是等价的对象名（见 `EffectEngine.IsCouncilSetSubject`）。
    /// 净放置数受"隐秘↔暴露等量抵消"影响。
    /// </summary>
    public static class DQ026_hangzhou_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ026_hangzhou", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ026_A_WinTriggerSecretOnEachCouncil",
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
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "隐秘", "1", "每位玩家的秘社" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "赢取杭州：在每位玩家的秘社上各放置一个【隐秘】（与埃里伯斯山同机制；净放置受隐秘↔暴露抵消影响）。",
            });
        }
    }
}
