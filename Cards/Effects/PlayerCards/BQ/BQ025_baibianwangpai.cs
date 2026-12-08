using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ025_baibianwangpai_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ025_baibianwangpai", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Character) };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ025_2_RevealAndReattachAfterHostDeath",
                Timing = EffectTiming.OnCardDied,
                Scope = ZoneScope.AttachTarget,
                EventCardIsAttachHost = true,
                EventCardFilter = "类别:角色",
                RequireSourceUntapped = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new() { Verb = ActionVerb.RevealUntilCharacterAndReattachSource } },
                CardText = "触发：当受此结附的角色死亡时，若百变王牌未横置，则从你的牌库顶开始展示卡牌，直到展示出一张角色牌为止，将该角色放置进场并置于本地区，将百变王牌横置并结附于其上，然后将其余展示的牌洗回牌库。",
            });
        }
    }
}
