using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH023_yuguolaolunsi_Effects
    {
        public static void Register() => CardEffectFactory.Register("BH023_yuguolaolunsi", card =>
        {
            card.EffectDataList.Add(KeywordEffects.Marker(GameMarkers.Time, 2, "BH023_1_Time2"));
            var secretTime = KeywordEffects.Marker(GameMarkers.Time, 2, "BH023_2_SecretTime2");
            secretTime.Condition = new EffectCondition { Predicate = "CouncilMarkAtLeast", Param = "隐秘,1" };
            secretTime.CardText = "【隐秘】时间标志2";
            card.EffectDataList.Add(secretTime);
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BH023_3_PayFourTimeChooseUpToTwo",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "快速",
                CounterCost = new CounterCostSpec
                {
                    Amount = 4,
                    Markers = new Array<string> { GameMarkers.Time, "时间标记" },
                    SplitAmountAcrossCards = true,
                },
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = false },
                ActivationModePickLimit = 2,
                Modes = new Array<EffectMode>
                {
                    Mode("将雨果·劳伦斯置于你的牌库顶。", new EffectAction
                    {
                        Verb = ActionVerb.PutCardOnDeckTop,
                        Args = new Array<string> { "自身" },
                        RequireSourceVersionUnchanged = true,
                    }),
                    Mode("对本地区的所有角色造成1点伤害。", new EffectAction
                    {
                        Verb = ActionVerb.DealDamage, Args = new Array<string> { "1", "本地区所有角色" },
                    }),
                    Mode("每位玩家各牺牲一个资产。", new EffectAction
                    {
                        Verb = ActionVerb.SacrificeChoice, Args = new Array<string> { "资产", "每位玩家" },
                    }),
                    Mode("毁灭本地区。", new EffectAction
                    {
                        Verb = ActionVerb.DestroyArea, Args = new Array<string> { "本地区" },
                    }),
                },
                CardText = "快速行动，自本方卡牌上移除四个时间标志，选择至多两项。",
            });
        });

        private static EffectMode Mode(string text, EffectAction action) => new()
        {
            Label = text,
            CardText = text,
            Target = new TargetSpec { NeedsSelection = false },
            Actions = new Array<EffectAction> { action },
        };
    }
}
