using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM022 阴影之子（角色 / 吸血鬼 / 费用 3 / 战力0 / 先攻1 / 防御1）。
    ///
    /// 卡文：现身强制触发：进行一次隐秘对抗。 触发：当你每回合首次赢得隐秘对抗时，目标玩家弃一张手牌。
    ///
    /// 落地十问要点：
    ///  · 第 3 问（时机）：「现身」＝`UncoverTrigger`（暗藏者翻面时由 `CardManager.RevealCard` 广播）；
    ///    卡文写「强制」⇒ `Forced = true`（不可在触发排序窗放弃）。
    ///  · 第 2 问（关键词）：「进行一次隐秘对抗」不是关键词，是动作 `SecretDuel`（奖励由该动词自己发）。
    ///  · 第 4 问（目标）：可以选择自己或对手，选中的玩家从自己的手牌中弃一张。
    ///  · 第 6 问（次数）：读取胜者本回合第一次获胜的事件事实，即使当次未发动也不会在后续获胜时触发。
    ///  · 第 8 问（归属）：胜利判定用 `WinnerIsSelf`——它属于「当事人谓词」白名单
    ///    （`TriggerRegistry.UsesEventPlayerSemantics`），在隐秘段按**事件当事人**求值，不会退化成恒真。
    /// </summary>
    public static class WM022_yinyingzhizi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM022_yinyingzhizi", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 现身强制触发：进行一次隐秘对抗
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM022_1_UncoverSecretDuel",
                CardText = "现身强制触发：进行一次隐秘对抗。",
                Timing = EffectTiming.UncoverTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = true,                                   // 卡文「强制」
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.SecretDuel },
                },
                Duration = "瞬时",
                FaqNote = "翻面成为正面角色时强制执行一次隐秘对抗（双方各展示一张手牌比印刷费用＋隐秘值）。",
            });

            // ② 每回合首次赢得隐秘对抗 ⇒ 目标玩家弃一张手牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM022_2_FirstDuelWinDiscard",
                CardText = "触发：当你每回合首次赢得隐秘对抗时，目标玩家弃一张手牌。",
                Timing = EffectTiming.OnSecretDuelWon,
                Scope = ZoneScope.AreaZone,
                Forced = false,                                  // 卡文无「强制」
                FirstSecretDuelWinThisTurnOnly = true,
                Condition = new EffectCondition { Predicate = "WinnerIsSelf" },
                Target = new TargetSpec { Kind = TargetKind.Player, NeedsSelection = true },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Discard,
                        Args = new Array<string> { "1", "目标玩家" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "每回合首次赢得隐秘对抗时，可以指定自己或对手。目标玩家自选一张自己的手牌弃置。",
            });
        }
    }
}
