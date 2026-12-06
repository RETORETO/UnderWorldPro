using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ097 灰败（角色，梦境，梦境行者，费用 2，紫，星领域）。
    /// 卡文：
    ///   非资产 【隐秘】灵体
    ///   持续：若有七张或更多卡牌封印在本方秘社上，灰败获得［黑眼］［黑星］。
    ///   墓地行动，横置一个未横置的本方法师角色：将灰败从墓地封印在本方秘社上，然后抓一张牌。
    /// </summary>
    public static class BQ097_huibai_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ097_huibai", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ097_1_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ② 【隐秘】灵体
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ097_2_SecretSpirit",
                CardText = "【隐秘】灵体",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "【隐秘】灵体",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本方秘社上有【隐秘】标志时获得关键词「灵体」。",
            });

            // ③ 持续：若有七张或更多卡牌封印在本方秘社上，灰败获得［黑眼］［黑星］
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ097_3_CouncilSealed7BlackEyeBlackStar",
                CardText = "持续：若有七张或更多卡牌封印在本方秘社上，灰败获得［黑眼］［黑星］。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "若有七张或更多卡牌封印在本方秘社上",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilSealedAtLeast,
                    Amount = 7,
                },
                ContinuousEffect = "灰败获得［黑眼］［黑星］",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑眼", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "调查", Amount = 1 },
                    new EffectGrant { Kind = "Icon", Value = "黑星", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "势力", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本方秘社封印牌达到 7 张时双通道获得［黑眼］［黑星］（调查 +1、势力 +1），封印牌回落至 7 张以下时立即撤销。",
            });

            // ④ 墓地行动，横置一个未横置的本方法师角色：将灰败从墓地封印在本方秘社上，然后抓一张牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ097_4_GraveyardActionTapMageSealSelfDraw",
                CardText = "墓地行动，横置一个未横置的本方法师角色：将灰败从墓地封印在本方秘社上，然后抓一张牌。",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.Graveyard,
                ActivateWindow = "行动",
                Cost = 0,
                Forced = false,
                CardCost = new CardCostSpec
                {
                    FromZone = "场上争夺区",
                    HostSelf = false,
                    Count = 1,
                    Mandatory = true,
                    UntappedOnly = true,
                    Filter = "类别:角色;子类别:法师;朝向:正面",
                    CostAction = new EffectAction
                    {
                        Verb = ActionVerb.Tap,
                        Args = new Array<string> { "目标" },
                    },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Seal,
                        Args = new Array<string> { "自身", "本方秘社" },
                        RequireSourceVersionUnchanged = true,
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "1" },
                        ThenDependent = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "仅当灰败在墓地时可发动；须横置一个未横置的本方正面法师角色作为代价。若结算前灰败离开墓地（版本变更），封印失败并阻断「然后抓一张牌」。",
            });
        }
    }
}
