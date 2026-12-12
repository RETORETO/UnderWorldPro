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
    ///  · `BranchPredicate="OpponentHandLe3"` 在结算时读取原触发席对手的当前手牌数。
    ///  · 动作 ＝ `SacrificeChoice{"角色","对手","本地区"}`：
    ///    `Args[0]` 不写"另一个"（本卡不是被牺牲的候选，它在另一个玩家的场上）；
    ///    `Args[1]="对手"` 指原触发玩家的对手；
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
                Condition = new EffectCondition { BranchPredicate = "OpponentHandLe3" },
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
                FaqNote = "现身时收集触发；结算时若原触发玩家的对手手牌不超过三张，该对手选择并牺牲其在本地区的一个角色。",
            });
        }
    }
}
