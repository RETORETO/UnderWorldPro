using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JC
{
    /// <summary>
    /// JC024 S．P．T董事局 效果（角色，领袖）。
    /// 卡文：领袖 进场触发：所有其他本方角色获得机动直到回合结束。
    ///      快速行动2：将S．P．T董事局潜伏。在下一个准备步骤开始时，令其现身，且不需要支付其费用。
    ///
    /// 已接入：**领袖**（P4·`LeaderRule` 唯一性）+ **进场触发（所有其他本方角色获得机动直到回合结束）**
    /// + **快速行动2（潜伏 + 下个准备步骤免费现身）**：
    ///  · 进场触发：`Gain{"机动","1","所有其他本方角色"}`（**群体主体**写法：全场本方角色逐个授予）
    ///    + `Duration="直到回合结束"`（逐卡登记时效项）；被授予的【机动】**运行期授予也能参与触发收集**
    ///    （K13：`TriggerRegistry` 会合成该关键词的触发形态，卡面固有者不重复）；
    ///  · 动作 1 `Latent{自身}`：把本卡翻面为暗藏者；
    ///  · 动作 2 以 `EffectData.RevealSelfAtNextPrepare = true` 登记**"下个准备步骤直接现身"**
    ///    （**2026-11 用户口径修正**：原实现用 `EffectData.Pending` ⇒ 兑现时被当成一条**触发**
    ///    （触发排序窗 → 入堆叠 → 双方让过 → 才结算），用户实测口径要求"**类似回合结束效果失效的时点**，
    ///    在下回合**准备阶段开始时直接将 JC024 现身，不进入堆叠**"）。
    ///    现语义：`EffectEngine.RegisterNextTurnReveal` 登记 → `TurnManager.DoPrepare` 在 `OnTurnStarted`
    ///    广播**之前**调 `ProcessNextTurnReveals` → 直接 `CardManager.RevealCard`
    ///    （**不产生触发、不入堆叠、不询问优先权、不支付任何费用**）；
    ///    "下一个"由 `RegisterTurn < 当前回合` 保证；**登记时锁定「潜伏之后」的版本号**，兑现时版本号
    ///    必须仍一致——潜伏之后又发生任何 BumpVersion（翻面现身再翻回去/离场回场/夺控/子类别变更…）
    ///    即视为"已不是当初那个暗藏者"，承诺作废、不再现身（2026-11-05 用户口径）；
    ///    兑现时卡已离场/已正面则静默丢弃。
    /// **仍未实现**：无（两条效果均已接入）。
    /// </summary>
    public static class JC024_SPTdongshiju_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JC024_SPTdongshiju", Build);

        private static void Build(PlayerCardData data)
        {
            var leader = KeywordEffects.Leader();
            leader.EffectId = "JC024_A_Leader";
            data.EffectDataList.Add(leader);

            // 进场触发：所有其他本方角色获得【机动】直到回合结束
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JC024_1_ManeuverToOtherAllies",
                Timing = EffectTiming.EnterTrigger,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // Args[2]＝群体主体："其他"＝排除本卡自身；Duration 含"回合结束" → 逐卡登记时效项
                    new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "机动", "1", "所有其他本方角色" } },
                },
                Duration = "直到回合结束",
                CardText = "进场触发：所有其他本方角色获得机动直到回合结束。",
                FaqNote = "进场时所有其他本方角色获得【机动】直到回合结束（可放弃）。",
            });

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JC024_2_LatentThenFreeUncoverNextPrepare",
                Timing = EffectTiming.CharacterActivated,
                RequireSourceVersionUnchanged = true, // 自指对象：发动后到潜伏结算前不得换身份。
                ActivateWindow = "快速",
                Cost = 2,                       // 卡文"快速行动**2**"
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // ① 将自身潜伏（翻面为暗藏者）
                    new EffectAction { Verb = ActionVerb.Latent, Args = new Array<string> { "自身" } },
                },
                // ② 登记"下一个准备步骤开始时**直接现身**"（不入堆叠；不支付任何费用）
                RevealSelfAtNextPrepare = true,
                Duration = "瞬时",
                CardText = "快速行动2：将S．P．T董事局潜伏。在下一个准备步骤开始时，令其现身，且不需要支付其费用。",
                FaqNote = "快速行动2：发动时锁本卡版本，结算前变版则不潜伏、不登记现身；潜伏成功后另锁新版本，"
                        + "在下一个准备步骤开始时免费现身（不支付其费用，直接翻面、不入堆叠）。",
            });
        }
    }
}
