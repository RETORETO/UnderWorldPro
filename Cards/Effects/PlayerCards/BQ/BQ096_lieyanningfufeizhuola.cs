using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ096 烈焰宁芙妃卓拉（角色，宁芙/法师，仙灵，费用 2，紫，星领域，独有：妃卓拉）。
    /// 卡文：
    ///   【隐秘】灵体
    ///   行动，横置，将你墓地中的两张牌封印在本方秘社上：对本地区具有魔法领域图标的目标角色造成1点伤害。
    ///   持续：若本方秘社上封印有七张或更多牌，烈焰宁芙妃卓拉获得［白眼］［白眼］［白眼］。
    /// </summary>
    public static class BQ096_lieyanningfufeizhuola_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ096_lieyanningfufeizhuola", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【隐秘】灵体
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ096_1_SecretSpirit",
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

            // ② 行动，横置，将你墓地中的两张牌封印在本方秘社上：对本地区具有魔法领域图标的目标角色造成1点伤害
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ096_2_ActionTapSealTwoGraveDeal1",
                CardText = "行动，横置，将你墓地中的两张牌封印在本方秘社上：对本地区具有魔法领域图标的目标角色造成1点伤害。",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 0,
                Forced = false,
                CardCost = new CardCostSpec
                {
                    FromZone = "墓地",
                    HostSelf = false,
                    Count = 2,
                    Mandatory = true,
                    CostAction = new EffectAction
                    {
                        Verb = ActionVerb.Seal,
                        Args = new Array<string> { "目标", "本方秘社" },
                    },
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    IsLocalZone = true,
                    CanTargetSelf = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.HasMagicDomainIcon },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.DealDamage,
                        Args = new Array<string> { "1" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "代价在入栈前付清（横置自身 + 将本方墓地 2 张牌封印在本方秘社上；墓地不足 2 张不可发动）；目标为本地区具有魔法领域图标的正面角色（未写「其他」，可指定自身）。",
            });

            // ③ 持续：若本方秘社上封印有七张或更多牌，烈焰宁芙妃卓拉获得［白眼］［白眼］［白眼］
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ096_3_CouncilSealed7ThreeWhiteEyes",
                CardText = "持续：若本方秘社上封印有七张或更多牌，烈焰宁芙妃卓拉获得［白眼］［白眼］［白眼］。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "若本方秘社上封印有七张或更多牌",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilSealedAtLeast,
                    Amount = 7,
                },
                ContinuousEffect = "烈焰宁芙妃卓拉获得［白眼］［白眼］［白眼］",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "白眼", Amount = 3 },
                    new EffectGrant { Kind = "Attribute", Value = "先手调查", Amount = 3 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本方秘社封印牌达到 7 张时双通道获得 3 个［白眼］（先手调查 +3），封印牌回落至 7 张以下时立即撤销。",
            });
        }
    }
}
