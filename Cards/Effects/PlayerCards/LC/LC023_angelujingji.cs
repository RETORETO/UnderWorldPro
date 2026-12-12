using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC023 安格鲁，“荆棘” 效果（角色，人类/德鲁伊，费用 3）。
    /// 卡文：**现身触发：横置安格鲁，“荆棘”和本地区的目标角色。**
    ///
    /// 实现（**零新原语**）：
    ///  · 「现身触发」＝ `UncoverTrigger`（暗藏→正面；与 `EnterTrigger` 互不重叠）。
    ///  · 「横置自身 + 目标」＝ 两条动作 `Tap{"自身"}` ＋ `Tap{"目标"}`。
    ///  · 「本地区的目标角色」＝ `IsLocalZone=true`；卡文没写"本方"⇒ 双方角色都可选；
    ///    卡文**也没写「另一个」**⇒ 按判据㉕ `CanTargetSelf=true`（默认允许取自身）。
    ///    【2026-11-07 LC 结构审计裁定】原先写 `false`（理由"自身已单列"）被判据㉕判违规：
    ///    判据㉕看的是**卡文有没有排除措辞**，不是"动作里是否已提到自身"。改成 `true` 后的实际后果
    ///    只是"可以把已横置的自己再选一次"（横置是幂等的，无副作用），不会产生错误结算。
    /// </summary>
    public static class LC023_angelujingji_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC023_angelujingji", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC023_1_TapSelfAndLocalTargetOnReveal",
                Timing = EffectTiming.UncoverTrigger,
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    IsLocalZone = true,          // "本地区"
                    NeedsSelection = true,
                    CanTargetSelf = true,        // 判据㉕：卡文没写「另一个」⇒ 允许取自身
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Tap, Args = new Array<string> { "自身" },
                        RequireSourceVersionUnchanged = true,
                    },
                    new EffectAction { Verb = ActionVerb.Tap, Args = new Array<string> { "目标" } },
                },
                Duration = "瞬时",
                FaqNote = "现身时横置本卡与**本地区**的一个目标角色（双方角色都可选）。",
            });
        }
    }
}
