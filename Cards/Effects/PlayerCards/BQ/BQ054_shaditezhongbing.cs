using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ054 沙地特种兵（角色，人类/士兵，国家机构，费用 1，灰）。
    /// 卡文：
    ///   进场触发：横置本地区的目标暗藏者。
    ///   手牌触发：当你从手中弃掉沙地特种兵时，你可以在目标角色或暗藏者上放置一个锁定标志。
    /// </summary>
    public static class BQ054_shaditezhongbing_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ054_shaditezhongbing", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 进场触发：横置本地区的目标暗藏者。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ054_1_EnterTapLocalCovert",
                CardText = "进场触发：横置本地区的目标暗藏者。",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Covert,
                    NeedsSelection = true,
                    IsLocalZone = true,
                    CanTargetSelf = false, // 进场正面角色不是暗藏者，无法成为自身候选
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Tap },
                },
                Duration = "瞬时",
                FaqNote = "仅限本地区的暗藏者（不限阵营）；正面角色与其他地区暗藏者不可选。",
            });

            // ② 手牌触发：当你从手中弃掉沙地特种兵时，你可以在目标角色或暗藏者上放置一个锁定标志。
            // 口径同 XQ010：弃牌后卡已在墓地，故 Scope = Graveyard + EventCardMustBeSelf；
            // 卡文为「当你从手中弃掉」，不限定对手致因，用 TriggerBySelf 限定弃牌者为控制者本人。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ054_2_HandDiscardPlaceLockMarker",
                CardText = "手牌触发：当你从手中弃掉沙地特种兵时，你可以在目标角色或暗藏者上放置一个锁定标志。",
                Timing = EffectTiming.OnDiscard,
                Scope = ZoneScope.Graveyard,
                EventCardMustBeSelf = true,
                Forced = false,
                Condition = new EffectCondition { Predicate = "TriggerBySelf" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    IncludeCovert = true,
                    CanTargetSelf = true, // 卡文未写「其他」，按十问 §4.4 显式声明（墓地中不会命中场上候选）
                    AllAreas = true,      // 卡文未写「本地区」，全场任意地区角色或暗藏者均可
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "锁定标志", "1", "目标" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "从你手中弃掉（无论自己主动弃牌、对手效果令你弃牌或手牌上限弃牌）均在墓地触发；"
                        + "目标可为全场任意地区的正面角色或暗藏者。",
            });
        }
    }
}
