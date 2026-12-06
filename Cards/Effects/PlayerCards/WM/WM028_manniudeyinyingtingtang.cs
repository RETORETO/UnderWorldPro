using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM028 曼纽的阴影厅堂（附属 / 领地·隐秘对抗）。
    ///
    /// 卡文：
    ///   结附于本方秘社
    ///   准备步骤**强制**触发：若你具有【先手标志】，则进行一次隐秘对抗。
    ///
    /// 落地十问要点：
    ///  · 「准备步骤**强制**」⇒ `Timing=OnTurnStarted` ＋ `Forced=true`（强制＝不给放弃，直接入堆叠；
    ///    与"触发："（可放弃）不同）。
    ///  · 「若你具有【先手标志】」⇒ 谓词 `具有先手标志`（结算门禁，收集阶段求值即可——
    ///    它判的是**来源卡控制者**的状态，不依赖目标，故不会出现"目标还不存在"的坑）。
    ///  · 「结附于本方秘社」写 `data.TargetRules`（`TargetKind.Council` ＋ `Friendly`），不是 `Attach` 的参数。
    /// </summary>
    public static class WM028_manniudeyinyingtingtang_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM028_manniudeyinyingtingtang", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                new TargetRule
                {
                    Kind = TargetKind.Council,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM028_1_PrepareSecretDuelIfFirstPlayer",
                Timing = EffectTiming.OnTurnStarted,
                Forced = true,
                Condition = new EffectCondition { Predicate = "具有先手标志" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.SecretDuel },
                },
                Duration = "瞬时",
                FaqNote = "你的准备步骤开始时，若你具有【先手标志】，强制进行一次隐秘对抗（不能放弃）。"
                        + "没有【先手标志】时整条不成立、不弹排序窗。",
            });
        }
    }
}
