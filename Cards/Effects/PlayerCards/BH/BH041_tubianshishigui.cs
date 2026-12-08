using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH041_tubianshishigui_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH041_tubianshishigui", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH041_1_PrepareGraveyardUpkeep",
                Timing = EffectTiming.OnTurnStarted,
                Scope = ZoneScope.AreaZone,
                Forced = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.ReturnGraveCardToBottomOrSacrificeSource, RequireSourceVersionUnchanged = true },
                },
                CardText = "准备步骤强制触发：将你墓地中的一张牌置于你的牌库底，否则牺牲突变食尸鬼。",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH041_2_EndDrawWithScarabOrDeparture",
                Timing = EffectTiming.OnTurnEnded,
                Scope = ZoneScope.AreaZone,
                Condition = new EffectCondition
                {
                    Predicate = "FriendlyAttachmentWithSubtitleInThisArea|圣甲虫产业||OwnCharacterLeftGraveyardThisTurn",
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Draw, Args = new Array<string> { "1", "自己" } },
                },
                CardText = "结束步骤触发：若本地区有副名为圣甲虫产业的本方附属，或本回合中有一张或更多角色牌离开你的墓地，抓一张牌。",
            });
        }
    }
}
