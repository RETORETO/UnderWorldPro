using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ009 临时征召 效果（事务卡，策略，猎魔人，费用 4）。
    /// 卡文：**快速行动：将目标本方暗藏者翻面，且不需要支付其费用。
    /// 在回合结束时，若因此效果进场的角色仍然在场，将其潜伏。**
    /// FAQ：① 临时征召的翻面**无需满足忠诚度要求**；② 因临时征召翻面进场的角色被闪烁后，
    ///       回合结束时**不会**因本能力被翻面为暗藏者。
    ///
    /// 实现（两段，零新动词——两条都复用既有原语）：
    ///  · 「翻面，且不需要支付其费用」＝ `ActionVerb.Uncover{"目标"}`：走 `CardManager.RevealCard`，
    ///    这是**免费用现身**（与 `EachPlayerPick` 的「翻面」同一条通道，不经 `TurnManager.RevealCovert`
    ///    的付费/忠诚校验）⇒ 两条 FAQ 天然满足。
    ///  · 「回合结束时，若**因此效果进场**的角色仍然在场，将其潜伏」＝ `ActionVerb.ScheduleTurnEndLatent{"目标"}`
    ///    （本批新增）：登记"这张卡"而不是"扫场找标记"——卡文限定的是**该次翻面的那一张**，
    ///    场上可能有多张同名牌，扫场无法区分。兑现由 `TurnManager.DoPassTurn` → `EffectEngine.ApplyTurnEndLatents()`
    ///    在 `OnTurnEnded` **之前**一次性执行（门禁与 `Latent` 完全一致：在场 + 未被禁止翻面）。
    ///    登记时锁定**现身之后**的 UID/VersionId，兑现时版本变化即跳过并消费登记；
    ///    FAQ② 的闪烁、同 UID 离场回场、翻面再翻回都由版本锁拦截，不能只靠当前仍在场/实例引用判断。
    /// </summary>
    public static class XQ009_linshizhengzhao_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ009_linshizhengzhao", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ009_1_UncoverOwnCovertThenLatentAtTurnEnd",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,      // 卡文「快速行动」
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Covert,          // 卡文「目标本方**暗藏者**」（不是正面角色）
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
                Actions = new Array<EffectAction>
                {
                    // ① 翻面（免费用现身：不经付费/忠诚校验，FAQ①② 由此满足）
                    new EffectAction { Verb = ActionVerb.Uncover, Args = new Array<string> { "目标" } },
                    // ② 登记"回合结束时若仍在场则潜伏"（不是触发、不入堆叠）
                    new EffectAction { Verb = ActionVerb.ScheduleTurnEndLatent, Args = new Array<string> { "目标" } },
                },
                Duration = "瞬时",
                CardText = "快速行动：将目标本方暗藏者翻面，且不需要支付其费用。" +
                           "在回合结束时，若因此效果进场的角色仍然在场，将其潜伏。",
                FaqNote = "翻面走`RevealCard`（免费用、不校验忠诚）；回合结束的潜伏按**登记的那一张**判定，" +
                          "锁定现身后版本；兑现前版本变化（含闪烁/离场回场/再次翻面）则不再潜伏。",
            });
        }
    }
}
