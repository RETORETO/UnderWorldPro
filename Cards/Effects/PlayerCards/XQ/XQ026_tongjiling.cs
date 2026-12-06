using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ026 通缉令 效果（附属卡 / 局势，费用 1）。
    /// 卡文：**结附于本方秘社**
    ///       进场触发：说出一个角色牌名称。
    ///       强制触发：每当**该名称**的角色进场时，牺牲通缉令，然后消灭该角色。
    ///
    /// ① 打出目标＝本方秘社（`TargetRules = Council + Friendly`）。
    ///
    /// ② **说出一个角色牌名称**（`EffectData.ChooseCardName` ＋ `ActionVerb.RememberCardName`）：
    ///    · 结算前弹 `ChoiceRequest.Kind.TextInput`——输入框 + 模糊匹配下拉 + 确认（用户 2026-11-04 口径：
    ///      "输入卡名在下拉窗模糊匹配卡名，点击自动填入卡名，点击输入框内确认按钮完成卡名选择"）；
    ///    · 候选＝本局**全部角色牌**的卡名（用户 2026-11-04 口径："整个卡池的角色牌名"）；
    ///    · 回包写进 `CardInstance.NamedCardName`；取消/超时/说了不在候选里的名字 ⇒ 整条效果**不发动**
    ///      （fail-closed，绝不替玩家编一个卡名）。
    ///
    /// ③ **强制触发：每当该名称的角色进场时**（`EnterTriggerOther` ＝ 旁观进场，不是 `EnterTrigger`）：
    ///    · `EventCardNameMatchesRemembered = true` —— 在**收集阶段**比对事件卡名与记住的名字
    ///      （写成 `Condition` 谓词会在结算时按目标卡重判，本项目已踩过多次）；
    ///    · `Forced = true`（卡文"**强制**触发"，玩家不能放弃）；
    ///    · 目标＝进场的那张卡（触发条目的 target 就是事件卡）；动作＝`Sacrifice{"自身"}` → `Destroy{"目标"}`，
    ///      顺序与卡文"牺牲通缉令，**然后**消灭该角色"一致。
    /// </summary>
    public static class XQ026_tongjiling_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ026_tongjiling", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 结附于本方秘社
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            // ② 进场触发：说出一个角色牌名称
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ026_A_NameACharacter",
                Timing = EffectTiming.EnterTrigger,
                ChooseCardName = true,        // 结算前先弹卡名输入窗（挂起-续算）
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.RememberCardName,
                        Args = new Array<string> { "自身" },   // 名字记在通缉令自己身上
                        // 【S06·2026-11-14·Q08】卡名回包（挂起-续算）后不得把名字写进**变版后的新身份**。
                        RequireSourceVersionUnchanged = true,
                    },
                },
                Duration = "瞬时",
                CardText = "进场触发：说出一个角色牌名称。",
                FaqNote = "说出的是**角色牌**的名称（事务/附属/地区名不在候选里）；"
                        + "取消不说 ⇒ 本效果不发动，通缉令仍留在场上但不会通缉任何牌。",
            });

            // ③ 强制触发：该名称的角色进场 → 牺牲通缉令，然后消灭该角色
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ026_B_AmbushNamedCharacter",
                Timing = EffectTiming.EnterTriggerOther,   // 旁观进场（别的卡进场时）
                Forced = true,                             // 卡文写"**强制**触发"
                EventCardFilter = "类别:角色",             // "…的**角色**进场时"
                EventCardNameMatchesRemembered = true,     // "…**该名称**的…"
                TargetIsEventCard = true,                  // 作用对象＝**进场的那张卡**（卡文"消灭该角色"，玩家不另选）
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = false,                // 目标＝进场的那张卡，不另选
                    CanTargetSelf = true,
                },
                Actions = new Array<EffectAction>
                {
                    // 卡文顺序：先"牺牲通缉令"（自身），再"消灭该角色"（本次目标）
                    new EffectAction { Verb = ActionVerb.Sacrifice, Args = new Array<string> { "自身" } },
                    // 卡文写"…，**然后**消灭该角色" ⇒ 从属段（前段失败则后段跳过）
                    new EffectAction { Verb = ActionVerb.Destroy, Args = new Array<string> { "目标" }, ThenDependent = true },
                },
                Duration = "瞬时",
                CardText = "强制触发：每当该名称的角色进场时，牺牲通缉令，然后消灭该角色。",
                FaqNote = "只认**进场**（打出/放置进场），已经被改造或本来就在场上的同名角色不触发；"
                        + "通缉令被牺牲后效果自然消失（同一张通缉令只埋伏一次）。",
            });
        }
    }
}
