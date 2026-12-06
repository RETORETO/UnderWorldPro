using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ005 多重梦境迷宫（角色，梦境/造物，帷幕守望，费用 3，黄黄，星领域）。
    /// 卡文：
    ///   非资产
    ///   触发：当一张牌被封印在本方秘社上时，重置多重梦境迷宫。
    ///   快速行动，横置：横置目标角色、附属或资产。
    /// </summary>
    public static class BQ005_duozhongmengjingmigong_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ005_duozhongmengjingmigong", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ005_1_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ② 触发：当一张牌被封印在本方秘社上时，重置多重梦境迷宫
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ005_2_UntapOnFriendlyCouncilSealed",
                CardText = "触发：当一张牌被封印在本方秘社上时，重置多重梦境迷宫。",
                Timing = EffectTiming.OnSealedOther,
                Scope = ZoneScope.AreaZone,
                SealedOnFriendlyCouncil = true,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Untap,
                        Args = new Array<string> { "自身" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "仅当任意牌被封印至本方秘社（CouncilZone 且同控制者）时触发；封印在敌方秘社或角色/附属上均不触发。",
            });

            // ③ 快速行动，横置：横置目标角色、附属或资产
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ005_3_QuickTapAnyPermanent",
                CardText = "快速行动，横置：横置目标角色、附属或资产。",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "快速",
                ActivateCondition = "横置本角色",
                Cost = 0,
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    KindAlt = TargetKind.Attachment,
                    SpecAlt = new TargetSpec
                    {
                        Kind = TargetKind.Asset,
                        NeedsSelection = true,
                    },
                    NeedsSelection = true,
                    CanTargetSelf = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Tap,
                        Args = new Array<string> { "目标" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "三路目标：正面角色、附属（含地区/角色/秘社附属）或资产（双方均可选；未写「其他」，允许选自身）。",
            });
        }
    }
}
