using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC012 阿瓦隆隐士 效果（角色，人类/法师，费用 2）。
    /// 卡文：**快速行动，横置：本地区的另一个目标本方角色获得+1防御力直到回合结束。**
    ///
    /// 实现（**零新原语**）：
    ///  · 「快速行动，横置」＝ `CharacterActivated` ＋ `ActivateWindow="快速"` ＋ `ActivateCondition="横置本角色"`
    ///    （卡文没有数字 ⇒ 费用 0）。
    ///  · 「本地区的**另一个**目标**本方**角色」＝ `IsLocalZone=true` ＋ `CanTargetSelf=false` ＋ `Restrictions=[Friendly]`。
    ///  · 「+1防御力直到回合结束」＝ `Gain{"防御","1","目标"}` ＋ `Duration="直到回合结束"`（时效登记进 `TimedMod`，回合结束还原）。
    /// </summary>
    public static class LC012_awalongyinshi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC012_awalongyinshi", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC012_1_GrantDefenseToLocalAllyUntilEndOfTurn",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速",
                ActivateCondition = "横置本角色",
                Cost = 0,
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                    IsLocalZone = true,          // "本地区"
                    NeedsSelection = true,
                    CanTargetSelf = false,       // "另一个"
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "防御", "1", "目标" } },
                },
                Duration = "直到回合结束",
                CardText = "快速行动，横置：本地区的另一个目标本方角色获得+1防御力直到回合结束。",
                FaqNote = "横置本卡作为发动代价；选本地区另一个**本方**角色 +1 防御直到回合结束（到期自动还原）。",
            });
        }
    }
}
