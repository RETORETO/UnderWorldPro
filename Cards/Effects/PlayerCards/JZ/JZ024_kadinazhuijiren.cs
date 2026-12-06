using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ024 卡迪纳追迹人 效果（角色，`Cost = 4`）。
    /// 卡文：**现身触发：若有敌方玩家的手牌数量少于或等于三张，则该玩家牺牲一个本地区的角色。**
    ///
    /// 三个判读点：
    ///  · 时机 ＝ `UncoverTrigger`（"**现身**触发"，不是进场触发——从暗藏者翻正才算）；
    ///  · 条件 ＝ 谓词 `OpponentHandLe3`（"敌方玩家的手牌数量少于或等于三张"已被引擎登记为固定阈值 3 的谓词）。
    ///    写进 `Condition.Predicate` 而**不是** `BranchPredicate`：本卡没有"否则"分支，
    ///    条件不成立就该整条不做事（默认 `ElseBranch` 为空 ⇒ 什么都不做）；
    ///  · 动作 ＝ `SacrificeChoice{"角色","对手","本地区"}`：
    ///    `Args[0]` 不写"另一个"（本卡不是被牺牲的候选，它在另一个玩家的场上）；
    ///    `Args[1]="对手"` 本批新增分支（＝来源控制者的对手，**不读** `_currentTargetPlayerId`）；
    ///    `Args[2]="本地区"` ＝ 追迹人所在地区。
    ///  `Forced=false`：卡文只写"触发："，未写"强制/必须" ⇒ 可放弃（落地十问 §三-3 模态）。
    /// </summary>
    public static class JZ024_kadinazhuijiren_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ024_kadinazhuijiren", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ024_1_UncoverForceSacrificeIfFewHands",
                CardText = "现身触发：若有敌方玩家的手牌数量少于或等于三张，则该玩家牺牲一个本地区的角色。",
                Timing = EffectTiming.UncoverTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "OpponentHandLe3" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.SacrificeChoice,
                        Args = new Array<string> { "角色", "对手", "本地区" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "现身时若对手（本卡控制者的对手）手牌 ≤3 张，该对手自己选一个其在本地区的角色牺牲；" +
                          "手牌 ≥4 张则本触发什么都不做。",
            });
        }
    }
}
