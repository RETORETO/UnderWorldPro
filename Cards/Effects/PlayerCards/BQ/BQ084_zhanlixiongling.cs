using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ084 战栗凶灵（角色，梦境/幽灵，方碑序列，费用 5，棕/无色，星领域）。
    /// 卡文：
    ///   非资产 灵体
    ///   进场触发：你可以将一张封印在本方秘社上且名为精神锚点的牌洗入其拥有者的牌库，
    ///             若你如此做，将你墓地中的目标角色放置进场并置于本地区。
    /// </summary>
    public static class BQ084_zhanlixiongling_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ084_zhanlixiongling", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ084_1_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ② 灵体
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ084_2_Spirit",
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
                FaqNote = "战栗凶灵具有常驻关键词「灵体」。",
            });

            // ③ 进场触发：可将一张封印在本方秘社上且名为「精神锚点」的牌洗入其拥有者牌库；若如此做，将你墓地中的目标角色放置进场并置于本地区
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ084_3_EnterShuffleAnchorReanimateLocal",
                CardText = "进场触发：你可以将一张封印在本方秘社上且名为精神锚点的牌洗入其拥有者的牌库，若你如此做，将你墓地中的目标角色放置进场并置于本地区。",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Graveyard,
                    NeedsSelection = true,
                    Filter = "类别:角色",
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.ShuffleIntoDeck,
                        Args = new Array<string> { "本方秘社封印区", "名称:精神锚点", "可选" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.PutToArea,
                        Args = new Array<string> { "正面" },
                        ThenDependent = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "仅允许从本方秘社封印区选择精确卡名为「精神锚点」的牌洗入其拥有者牌库；若无合格牌或玩家取消则 `MarkActionIneffective` 阻断 `ThenDependent=true` 的墓地角色放置进场。",
            });
        }
    }
}
