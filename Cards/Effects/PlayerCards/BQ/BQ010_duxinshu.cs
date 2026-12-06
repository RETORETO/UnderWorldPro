using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ010 读心术（事务，法术/心灵，帷幕守望，费用 1，黄，心领域，隐秘：+2）。
    /// 卡文：
    ///   隐秘：+2（由 .tres SecretValue = 2 表达，非效果条目）
    ///   在本次隐秘对抗后，若你的资产区具有【黄】，将读心术封印在本方秘社上。
    ///   【暴露】非资产
    ///   行动：检视目标玩家的手牌。抓一张牌。
    ///   触发：当读心术被封印在本方秘社上时，检视目标玩家的手牌。
    /// </summary>
    public static class BQ010_duxinshu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ010_duxinshu", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 隐秘后置触发：在本次隐秘对抗后，若资产区具有【黄】，将读心术封印在本方秘社上
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ010_1_SealSelfAfterSecretDuel",
                CardText = "在本次隐秘对抗后，若你的资产区具有【黄】，将读心术封印在本方秘社上。",
                Timing = EffectTiming.OnSecretDuelEnded,
                Forced = false,
                Condition = new EffectCondition
                {
                    Predicate = "AssetLoyaltyAtLeast",
                    Param = "颜色:黄,1",
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Seal,
                        Args = new Array<string> { "自身", "本方秘社" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "仅本卡作为展示牌参与本次隐秘对抗时触发（含平手）；对抗回底后从牌库取出并封印在本方秘社上，绝不牌库/封印区双持。",
            });

            // ② 【暴露】非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ010_2_NonAssetIfExposed";
            nonAsset.CardText = "【暴露】非资产";
            nonAsset.ContinuousPrereq = "本方秘社有【暴露】标志";
            nonAsset.PrereqSpec = new ContinuousPrereqSpec
            {
                Kind = PrereqKind.CouncilMark,
                Param = CouncilMarks.Exposed,
                Amount = 1,
            };
            nonAsset.FaqNote = "本方秘社上有【暴露】标志时本卡才具有「非资产」；无【暴露】时可用于建立资产。";
            data.EffectDataList.Add(nonAsset);

            // ③ 行动：检视目标玩家的手牌。抓一张牌。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ010_3_InspectHandAndDraw",
                CardText = "行动：检视目标玩家的手牌。抓一张牌。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                Forced = true,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Player,
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Inspect,
                        Args = new Array<string> { "目标玩家手牌" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "1" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "可指定任意玩家（含自己）检视其手牌，随后独立抓一张牌（两句并列，非「然后」从属）。",
            });

            // ④ 触发：当读心术被封印在本方秘社上时，检视目标玩家的手牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ010_4_OnSealedFriendlyCouncilInspectHand",
                CardText = "触发：当读心术被封印在本方秘社上时，检视目标玩家的手牌。",
                Timing = EffectTiming.OnSealed,
                Scope = ZoneScope.SealedZone,
                SealedOnFriendlyCouncil = true,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Player,
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Inspect,
                        Args = new Array<string> { "目标玩家手牌" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "仅当读心术自身被封印在本方秘社上时触发；封印在敌方秘社或角色/附属上均不触发。",
            });
        }
    }
}
