using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM057 信息掮客（角色）。
    ///
    /// 卡文：
    ///   行动2，横置：进行一次隐秘对抗。若敌方秘社上有【隐秘】，则敌方玩家也可以发动本能力。
    ///   触发：当你赢得隐秘对抗时，遏制1，然后你可以检视目标暗藏者**或秘密计划**。
    ///
    /// 落地十问要点：
    ///  · 「若敌方秘社有【隐秘】，则敌方玩家也可以发动」＝ `BothSidesPrereq="秘社标志:隐秘:1"`
    ///    （判**发动者**自己的秘社；控制者发动不看此前提）。
    ///  · 「遏制1」＝ `Curb{"1","对手"}`（由被遏制者分配移除）。
    ///  · 「然后你**可以**检视」＝ 动作级 `Optional`（只放弃这一步，不放弃整条触发）。
    /// </summary>
    public static class WM057_xinxiqianke_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM057_xinxiqianke", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 行动2，横置：进行一次隐秘对抗（敌方秘社有【隐秘】时敌方也能发动）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM057_1_SecretDuelBothSides",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "行动",
                Cost = 2,
                ActivateCondition = "横置本角色",
                BothSidesPrereq = "秘社标志:隐秘:1",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.SecretDuel },
                },
                Duration = "瞬时",
                FaqNote = "行动2＋横置：进行一次隐秘对抗。敌方秘社上有【隐秘】标志时，对手也能发动本能力"
                        + "（费用与横置由发动者付）。",
            });

            // ② 触发：赢得隐秘对抗 → 遏制1，然后可检视目标暗藏者或秘密计划
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM057_2_WinCurbInspectCovert",
                ContinueWithoutLostTarget = true,
                Timing = EffectTiming.OnSecretDuelWon,
                Condition = new EffectCondition { Predicate = "WinnerIsSelf" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Covert,
                    KindAlt = TargetKind.Attachment,
                    NeedsSelection = true,
                    // 【D10·2026-11-28】「然后你**可以**检视…」＝目标**可选**：空候选时照常入栈（遏制照做），
                    // 有候选时问一次、可取消。旧写法没有 `Optional` ⇒ 场上没有暗藏者/秘密计划时
                    // 整条触发连「遏制1」一起被丢掉（复核 D10 实测口径）。
                    Optional = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.CovertOrFaceDownSecretPlan },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Curb, Args = new Array<string> { "1", "对手" } },
                    new EffectAction
                    {
                        Verb = ActionVerb.Inspect,
                        Args = new Array<string> { "目标" },
                        Optional = true,      // 「你可以」
                        RequirePredicate = "HasResolvedCardTarget",
                    },
                },
                Duration = "瞬时",
                FaqNote = "赢得隐秘对抗后遏制1，然后可私下检视选定的暗藏者或背面秘密计划。",
            });
        }
    }
}
