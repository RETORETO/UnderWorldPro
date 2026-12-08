using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ003 领航员（角色，人类/法师，帷幕守望，费用 2，黄，心领域）。
    /// 卡文：
    ///   触发：当你打出一张法术牌时，将你的牌库顶牌封印在本方秘社上。
    ///   进场触发：从你的牌库中寻找一张名为精神锚点的牌，展示该牌，然后洗牌并将该牌置于牌库顶。
    /// </summary>
    public static class BQ003_linghangyuan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ003_linghangyuan", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 触发：当你打出一张法术牌时，将你的牌库顶牌封印在本方秘社上。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ003_1_SealTopOnSpellPlayed",
                CardText = "触发：当你打出一张法术牌时，将你的牌库顶牌封印在本方秘社上。",
                Timing = EffectTiming.OnCardPlayed,
                Forced = false,
                EventCardRelation = "本方",
                EventCardFilter = "子类别:法术",
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Seal,
                        Args = new Array<string> { "牌库顶", "本方秘社" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "仅本方打出的具「法术」子类别的牌触发；将本方牌库顶一张牌封印在本方秘社上（牌库为空时无事发生）。",
            });

            // ② 进场触发：从你的牌库中寻找一张名为精神锚点的牌，展示该牌，然后洗牌并将该牌置于牌库顶。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ003_2_SearchSpiritAnchorToTop",
                CardText = "进场触发：从你的牌库中寻找一张名为精神锚点的牌，展示该牌，然后洗牌并将该牌置于牌库顶。",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        Args = new Array<string> { "名称:精神锚点", "牌库顶", "展示后洗牌" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "按完整卡名「精神锚点」检索；展示所选牌后洗牌，再将所选牌置于牌库顶。未找到时仍洗牌。",
            });
        }
    }
}
