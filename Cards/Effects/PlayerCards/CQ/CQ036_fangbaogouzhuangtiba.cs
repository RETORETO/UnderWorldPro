using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ036 防暴构装体，八（机械/人工智能；帷幕守望；费用 4）。
    /// 卡文：**【帷幕守望】秘社限定　唯一
    ///        触发：当你打出一张法术牌时，或赢得一次隐秘对抗时，在其上放置一个［黑刀］能力图标标志。
    ///        然后你可以横置本地区所有［黑刀］能力图标少于防暴构装体，八的敌方角色。**
    ///
    /// 两条触发均已完整落地（CQ-F04 / NP50）：
    ///  ①a `OnCardPlayed` ＋ `EventCardFilter="类别:事务;子类别:法术"` ＋ `EventCardRelation="本方"`；
    ///  ①b `OnSecretDuelWon` ＋ `Condition=WinnerIsSelf`。
    ///  两条动作体共用：`PlaceCounter{"黑刀","1","自身"}` → `Tap{"本地区少于自身图标敌方角色","黑刀"}`（`ThenDependent=true`、`Optional=true`）。
    ///  前段放标志失败时跳过询问与横置；放标志成功后询问控制者，拒绝仍保留黑刀标志，接受则按当前有效［黑刀］数
    ///  严格小于本卡的判据一次性横置来源快照地区内所有合格敌方正面角色（不逐张开目标窗）。
    ///  「唯一」已由数据 `IsUnique=true` 承载；「【帷幕守望】秘社限定」按 A12 暂属构筑层待确认项。
    /// </summary>
    public static class CQ036_fangbaogouzhuangtiba_Effects
    {
        private const string BlackBlade = "黑刀";

        public static void Register()
            => CardEffectFactory.Register("CQ036_fangbaogouzhuangtiba", Build);

        private static Array<EffectAction> PlaceBlackBladeThenOptionalTap() => new Array<EffectAction>
        {
            new EffectAction
            {
                Verb = ActionVerb.PlaceCounter,
                Args = new Array<string> { BlackBlade, "1", "自身" },
            },
            new EffectAction
            {
                Verb = ActionVerb.Tap,
                Args = new Array<string> { "本地区少于自身图标敌方角色", BlackBlade },
                ThenDependent = true,
                Optional = true,
            },
        };

        private static void Build(PlayerCardData data)
        {
            // ①a 打出法术牌 → 自身放［黑刀］标志，然后可横置本地区［黑刀］少于本卡的敌方角色
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ036_1_BlackBladeOnSorceryPlayed",
                CardText = "触发：当你打出一张法术牌时，在其上放置一个［黑刀］能力图标标志。然后你可以横置本地区所有［黑刀］能力图标少于防暴构装体，八的敌方角色。",
                Timing = EffectTiming.OnCardPlayed,
                EventCardFilter = "类别:事务;子类别:法术",
                EventCardRelation = "本方",
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = PlaceBlackBladeThenOptionalTap(),
                Duration = "瞬时",
                FaqNote = "只认本方打出的「事务＋法术」牌；放标志成功后再询问是否横置，比较放完标志后的当前有效［黑刀］数（严格小于）。",
            });

            // ①b 赢得隐秘对抗 → 自身放［黑刀］标志，然后可横置本地区［黑刀］少于本卡的敌方角色
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ036_2_BlackBladeOnDuelWon",
                CardText = "触发：当你赢得一次隐秘对抗时，在其上放置一个［黑刀］能力图标标志。然后你可以横置本地区所有［黑刀］能力图标少于防暴构装体，八的敌方角色。",
                Timing = EffectTiming.OnSecretDuelWon,
                Forced = false,
                Condition = new EffectCondition { Predicate = "WinnerIsSelf" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = PlaceBlackBladeThenOptionalTap(),
                Duration = "瞬时",
                FaqNote = "只在本方赢下隐秘对抗时触发；放标志成功后再询问是否横置，比较放完标志后的当前有效［黑刀］数（严格小于）。",
            });
        }
    }
}
