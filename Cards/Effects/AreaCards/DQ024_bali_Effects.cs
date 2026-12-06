using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.AreaCards
{
    /// <summary>
    /// DQ024 巴黎 —— 地区卡"赢取触发"效果（赢取流程第5步，赢取者可选是否发动）。
    ///
    /// 卡文（赢取触发）：每位玩家抓一张牌，**你可以**进行一次隐秘对抗。
    ///
    /// 实现：一条效果、两个动作：
    ///  · `Draw{"1","双方"}` ⇒ **每位玩家**各抓 1 张（`Args[1]` 走 `ResolvePlayerSide("双方")`
    ///    ＝先手优先顺序，与 `Discard` 的多玩家写法同源）；
    ///  · `SecretDuel` + `Optional=true` ⇒ 卡文的"**你可以**"是**动作级**可选（抓牌是强制的，
    ///    只有隐秘对抗可放弃），故不能用 `EffectData.Forced=false` 整条放弃。
    ///    口径：有网关 → `Kind.ForceChoice` 问"执行/不执行"；无网关（headless）→ fail-closed 不执行。
    /// </summary>
    public static class DQ024_bali_Effects
    {
        public static void RegisterAll()
            => AreaEffectFactory.Register("DQ024_bali", Build);

        private static void Build(AreaCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "DQ024_A_WinTriggerDrawAndDuel",
                Timing = EffectTiming.AreaWinTrigger,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.None,          // 不需要选择任何目标
                    MassMode = MassMode.Single,
                    NeedsSelection = false,
                },
                Actions = new Array<EffectAction>
                {
                    // 每位玩家各抓 1 张（强制）。
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "1", "双方" },
                    },
                    // 你可以进行一次隐秘对抗（可选；动作序列的其余部分不受放弃影响）。
                    new EffectAction
                    {
                        Verb = ActionVerb.SecretDuel,
                        Optional = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "赢取巴黎：每位玩家各抓一张牌，然后赢取者**可以**进行一次隐秘对抗（抓牌是强制的，隐秘对抗可选）。",
            });
        }
    }
}
