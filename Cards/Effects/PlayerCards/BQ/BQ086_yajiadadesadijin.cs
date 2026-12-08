using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ086_yajiadadesadijin_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ086_yajiadadesadijin", Build);

        private static void Build(PlayerCardData card)
        {
            var trauma = KeywordEffects.Trauma();
            trauma.EffectId = "BQ086_1_Trauma1";
            trauma.CardText = "创伤1";
            card.EffectDataList.Add(trauma);

            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ086_2_LocalFriendlyDeathEnemySacrifice",
                CardText = "触发：当一个本地区的本方角色死亡时，目标敌方玩家牺牲一个角色或暗藏者。",
                Timing = EffectTiming.OnCardDied,
                Scope = ZoneScope.AreaZone,
                EventCardRelation = "本方",
                EventCardFilter = "类别:角色",
                EventCardSameAreaAsSelf = true,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Player,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Enemy },
                },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.SacrificeChoice, Args = new Array<string> { "角色或暗藏者", "目标玩家" } },
                },
            });

            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ086_3_EnterSealNamedCorpseOnResearch",
                CardText = "进场触发：将你墓地中名为无名尸体的目标牌封印在目标本方研究附属上。",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AreaZone,
                SequentialSlots = true,
                MinChosenSlots = 2,
                TargetSlots = new Array<TargetSlot>
                {
                    new() { Label = "本方墓地的无名尸体", Optional = false,
                        Spec = new TargetSpec { Kind = TargetKind.Graveyard, NeedsSelection = true, Filter = "名称:无名尸体",
                            Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly } } },
                    new() { Label = "本方研究附属", Optional = false, ReferenceOnly = true,
                        Spec = new TargetSpec { Kind = TargetKind.Attachment, NeedsSelection = true,
                            Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly, TargetRestriction.CurrentSubCategory },
                            Param = "研究" } },
                },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Seal, TargetSlot = 1, Args = new Array<string> { "目标", "目标2" } },
                },
            });
        }
    }
}
