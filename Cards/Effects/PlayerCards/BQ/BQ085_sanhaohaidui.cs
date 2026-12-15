using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ085_sanhaohaidui_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ085_sanhaohaidui", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ085_1_PrepareGraveyardUpkeep",
                Timing = EffectTiming.OnTurnStarted,
                Scope = ZoneScope.AreaZone,
                Forced = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new()
                    {
                        Verb = ActionVerb.ReturnGraveCardToBottomOrSacrificeSource,
                        Args = new Array<string> { "2" },
                        RequireSourceVersionUnchanged = true,
                    },
                },
                CardText = "准备步骤强制触发：将你墓地中的两张牌置于你的牌库底，否则牺牲三号骸堆。",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ085_2_ReturnGhoulOnFriendlyDeath",
                Timing = EffectTiming.OnCardDied,
                Scope = ZoneScope.AreaZone,
                EventCardFilter = "类别:角色;!子类别:食尸鬼",
                EventCardRelation = "本方",
                Target = new TargetSpec
                {
                    Kind = TargetKind.Graveyard,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                    Filter = "类别:角色;子类别:食尸鬼",
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new()
                    {
                        // 同批牺牲的监听资格与本地区取死亡前快照，结算只锁定选中的墓地版本。
                        // 骸堆本身也可以是该目标，不能用牺牲前的来源版本否决它。
                        Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "目标", "争夺区", "正面", "", "本地区", "锁定墓地对象", "横置进场" },
                    },
                },
                CardText = "触发：当一个本方非食尸鬼角色死亡时，你可以从本方墓地中将目标食尸鬼角色牌横置放置进场并置于本地区。",
            });
        }
    }
}
