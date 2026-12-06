using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    public static class JZ051_wendige_Effects
    {
        public static void Register() => CardEffectFactory.Register("JZ051_wendige", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ051_1_SearchNamelessCorpses",
                CardText = "进场触发：从你牌库顶的八张牌中寻找任意数量名为无名尸体的牌，将这些牌放置于本地区，然后将其余的牌洗回牌库。",
                Timing = EffectTiming.EnterTrigger,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Search, Args = new Array<string>
                        { "名称:无名尸体", "进场", "", "牌库顶:8", "", "", "任意数量" } },
                },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ051_2_SealThreeCorpsesToReturn",
                CardText = "墓地行动：将本方墓地中三张名为无名尸体的牌封印在本方秘社上：将温迪戈从墓地放置进场。",
                Timing = EffectTiming.CharacterActivated, Scope = ZoneScope.Graveyard,
                ActivateWindow = "行动", NeedsAreaTarget = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                CardCost = new CardCostSpec
                {
                    FromZone = "墓地", Count = 3, Mandatory = true, Filter = "名称:无名尸体",
                    CostAction = new EffectAction { Verb = ActionVerb.Seal, Args = new Array<string> { "目标", "本方秘社" } },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.MoveToZone, RequireSourceVersionUnchanged = true,
                        Args = new Array<string> { "自身", "争夺区", "正面" } },
                },
            });
        }
    }
}

