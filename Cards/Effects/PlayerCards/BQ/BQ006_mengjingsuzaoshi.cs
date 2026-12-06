using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ006 梦境塑造师（角色，人类/法师，帷幕守望，费用 3，黄，星领域）。
    /// 卡文：
    ///   【隐秘】灵体
    ///   现身触发：选择目标地区，自你的牌库中寻找一张印刷费用小于或等于X的梦境角色牌，将其放置进场并置于该地区，然后洗牌。
    ///   X等于封印在本方秘社上的卡牌数量。
    /// </summary>
    public static class BQ006_mengjingsuzaoshi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ006_mengjingsuzaoshi", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【隐秘】灵体（本方秘社有【隐秘】标志时具有灵体）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ006_1_SecretSpirit",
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
                FaqNote = "本方秘社上有【隐秘】标志时，本角色获得关键词「灵体」。",
            });

            // ② 现身触发：选择目标地区，检索印刷费用 <= X 的梦境角色牌放置进场并置于该地区，然后洗牌。
            // X = 计数:秘社封印牌:自己；AllowZeroValue = true 允许 X=0 时仍按 费用<=0 检索并洗牌（ValueMin 仅用于玩家选择数值窗）。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ006_2_UncoverSearchDreamToArea",
                CardText = "现身触发：选择目标地区，自你的牌库中寻找一张印刷费用小于或等于X的梦境角色牌，将其放置进场并置于该地区，然后洗牌。X等于封印在本方秘社上的卡牌数量。",
                Timing = EffectTiming.UncoverTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                NeedsAreaTarget = true,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Area,
                    NeedsSelection = true,
                    AllAreas = true,
                },
                ValueExpr = "计数:秘社封印牌:自己",
                AllowZeroValue = true,
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        Args = new Array<string> { "类别:角色;子类别:梦境;费用<=$X", "进场" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "现身触发选择目标地区；X 为本方秘社上封印牌数量（AllowZeroValue=true 允许 X=0 时按费用<=0 检索并洗牌），"
                        + "将找到的梦境角色牌正面放置进场并置于所选目标地区，随后洗牌。",
            });
        }
    }
}
