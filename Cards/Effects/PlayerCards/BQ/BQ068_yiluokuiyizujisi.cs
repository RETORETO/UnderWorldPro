using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ068 易洛魁遗族祭司（角色，人类/法师，圣贤，费用 1，白，死领域）。
    /// 卡文：
    ///   触发：当一个本方角色死亡时，预测1。
    ///   快速行动，横置，将本方墓地中的一张角色牌置于你的牌库底：本回合中，下一次隐秘对抗时你所展示的牌获得+1。
    /// </summary>
    public static class BQ068_yiluokuiyizujisi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ068_yiluokuiyizujisi", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 触发：当一个本方角色死亡时，预测1（未写「其他」，包含自身死亡）。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ068_1_PredictOnFriendlyCharacterDied",
                CardText = "触发：当一个本方角色死亡时，预测1。",
                Timing = EffectTiming.OnCardDied,
                Forced = false,
                EventCardRelation = "本方",
                EventCardFilter = "类别:角色",
                EventCardRequiresFieldCharacter = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Predict,
                        Args = new Array<string> { "1" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "未写「其他」，故本方其他角色或易洛魁遗族祭司自身死亡时均可触发预测1；敌方角色或非角色牌死亡不触发。",
            });

            // ② 快速行动，横置，将本方墓地中的一张角色牌置于你的牌库底：本回合中，下一次隐秘对抗时你所展示的牌获得+1。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ068_2_QuickTapGraveToBottomDuelBonus",
                CardText = "快速行动，横置，将本方墓地中的一张角色牌置于你的牌库底：本回合中，下一次隐秘对抗时你所展示的牌获得+1。",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速",
                ActivateCondition = "横置本角色",
                Cost = 0,
                Forced = false,
                CardCost = new CardCostSpec
                {
                    FromZone = "墓地",
                    HostSelf = false,
                    Count = 1,
                    Mandatory = true,
                    Filter = "类别:角色",
                    CostAction = new EffectAction
                    {
                        // 代价动作对象必须写「目标」（选中的墓地角色牌），不可写「自身」
                        Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "目标", "牌库底", "正面", "自己" },
                    },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.NextSecretDuelBonus,
                        Args = new Array<string> { "1" },
                    },
                },
                Duration = "直到回合结束",
                FaqNote = "横置自身并将本方墓地一张角色牌置于本方牌库底作为入栈前代价（墓地无角色牌时不可发动）；"
                        + "本回合下一次隐秘对抗时本方展示牌 +1。",
            });
        }
    }
}
