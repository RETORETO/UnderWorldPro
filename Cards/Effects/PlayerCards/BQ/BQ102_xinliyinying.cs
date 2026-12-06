using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ102 心理阴影（角色，梦境/梦魇，无组织，费用 1，无色，心领域，防御 1）。
    /// 卡文：
    ///   灵体
    ///   快速行动，将一张手牌封印在本方秘社上：心理阴影获得［黑刀］［黑星］和+1防御力直到回合结束。该能力每回合只能发动一次。
    ///   神秘学博弈2。（手牌行动2，从你手中弃掉此牌：进行一次隐秘对抗。）
    /// </summary>
    public static class BQ102_xinliyinying_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ102_xinliyinying", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 灵体
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ102_1_Spirit",
                CardText = "灵体",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "灵体",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "心理阴影具有常驻关键词「灵体」。",
            });

            // ② 快速行动，将一张手牌封印在本方秘社上：心理阴影获得［黑刀］［黑星］和+1防御力直到回合结束。该能力每回合只能发动一次。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ102_2_QuickSealHandBuffSelf",
                CardText = "快速行动，将一张手牌封印在本方秘社上：心理阴影获得［黑刀］［黑星］和+1防御力直到回合结束。该能力每回合只能发动一次。",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "快速行动",
                Cost = 0,
                MaxUsesPerTurn = 1,
                Forced = false,
                RequireSourceVersionUnchanged = true,
                CardCost = new CardCostSpec
                {
                    FromZone = "手牌",
                    HostSelf = false,
                    Count = 1,
                    Mandatory = true,
                    CostAction = new EffectAction
                    {
                        Verb = ActionVerb.Seal,
                        Args = new Array<string> { "目标", "本方秘社" },
                    },
                },
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "黑刀", "1", "自身" } },
                    new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "黑星", "1", "自身" } },
                    new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "防御", "1", "自身" } },
                },
                Duration = "直到回合结束",
                FaqNote = "在场正面时可于任意优先权窗口快速发动（每回合限 1 次）；入栈前须将 1 张本方手牌封印在本方秘社上（无手牌不可发动）；增益持续至回合结束自动撤销。",
            });

            // ③ 神秘学博弈2
            data.EffectDataList.Add(KeywordEffects.MysticGambit(
                cost: 2,
                effectId: "BQ102_3_MysticGambit2"));
        }
    }
}
