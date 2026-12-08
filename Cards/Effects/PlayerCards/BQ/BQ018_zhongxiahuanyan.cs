using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ018 仲夏欢宴（角色，梦境/造物/仙灵，猎魔人，费用 3，绿，星领域，领域忠诚：星×1）。
    /// 卡文：
    ///   灵体 威名
    ///   进场触发：若有名为精神锚点的牌封印在本方秘社上，目标灵体角色获得［白刀］［黑刀］和屏障直到回合结束。
    /// </summary>
    public static class BQ018_zhongxiahuanyan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ018_zhongxiahuanyan", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 灵体
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ018_1_Spirit",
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
                FaqNote = "仲夏欢宴具有常驻关键词「灵体」。",
            });

            // ② 威名
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ018_2a_WeiMingKeyword",
                CardText = "威名",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousEffect = "威名",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new() { Kind = "Keyword", Value = "威名", Amount = 1 },
                },
            });
            var weiMing = KeywordEffects.WeiMing();
            weiMing.EffectId = "BQ018_2_WeiMing";
            weiMing.CardText = "威名";
            data.EffectDataList.Add(weiMing);

            // ③ 进场触发：若有名为精神锚点的牌封印在本方秘社上，目标灵体角色获得［白刀］［黑刀］和屏障直到回合结束
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ018_3_EnterBuffSpiritIfAnchorSealed",
                CardText = "进场触发：若有名为精神锚点的牌封印在本方秘社上，目标灵体角色获得［白刀］［黑刀］和屏障直到回合结束。",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                Condition = new EffectCondition
                {
                    Predicate = "秘社封印有",
                    Param = "精神锚点",
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    CanTargetSelf = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.HasKeyword },
                    Param = "灵体",
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "白刀", "1", "目标" } },
                    new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "黑刀", "1", "目标" } },
                    new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "屏障", "1", "目标" } },
                },
                Duration = "直到回合结束",
                FaqNote = "仅检查本方秘社封印区是否存在名为「精神锚点」的牌；目标为全场任意正面灵体角色（含仲夏欢宴自身，非灵体角色不可选），增益于回合结束自动撤销。",
            });
        }
    }
}
