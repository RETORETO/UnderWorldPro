using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC003 希妲·克伦泽，"渡鸦" 效果（角色，人类/猎手/工程师，费用 2）。
    /// 卡文：**撤回 行动，横置：另一个副名为"猛禽"战术小组的目标角色获得机动直到回合结束。**
    ///
    /// 实现（**零新原语**）：
    ///  · 「撤回」＝ `KeywordEffects.Withdraw()`。
    ///  · 「行动，横置」＝ `CharacterActivated` ＋ `ActivateWindow="行动"` ＋ `ActivateCondition="横置本角色"` ＋ `Cost=0`。
    ///  · 「另一个副名为“猛禽”战术小组的目标角色」＝ `Character` ＋ `CanTargetSelf=false`（"另一个"）＋
    ///    `Restrictions=[SubCardName]` ＋ `Param="“猛禽”战术小组"`（`TargetRestriction.SubCardName` 比 `SubCardName == Param`）。
    ///  · 「获得机动直到回合结束」＝ `Gain{"机动","1","目标"}` ＋ `Duration="直到回合结束"`（时效登记进 `TimedMod`）。
    /// </summary>
    public static class LC003_xidakelunzeduya_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC003_xidakelunzeduya", Build);

        private static void Build(PlayerCardData data)
        {
            var withdraw = KeywordEffects.Withdraw();
            withdraw.EffectId = "LC003_0_Withdraw";
            data.EffectDataList.Add(withdraw);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC003_1_GrantManeuverToRaptorAlly",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 0,
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.SubCardName },
                    Param = "“猛禽”战术小组",
                    NeedsSelection = true,
                    CanTargetSelf = false,       // "另一个"
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "机动", "1", "目标" } },
                },
                Duration = "直到回合结束",
                CardText = "行动，横置：另一个副名为\"猛禽\"战术小组的目标角色获得机动直到回合结束。",
                FaqNote = "横置本卡作代价；给另一个副名为「“猛禽”战术小组」的目标角色授予【机动】直到回合结束（到期自动还原）。",
            });
        }
    }
}
