using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ028_shuigoushuqunmitan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ028_shuigoushuqunmitan", Build);

        private static void Build(PlayerCardData data)
        {
            var noEquip = KeywordEffects.CannotBeAttached();
            noEquip.EffectId = "BQ028_1_CannotBeEquipped";
            noEquip.CardText = "不能被装备结附";
            data.EffectDataList.Add(noEquip);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ028_2_InspectAndDiscardAttachment",
                CardText = "现身触发：检视目标玩家的手牌。你可以选择其中一张附属牌，该玩家弃掉该牌。",
                Timing = EffectTiming.UncoverTrigger,
                Target = new TargetSpec { Kind = TargetKind.Player, NeedsSelection = true },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Inspect, Args = new Array<string> { "目标玩家手牌" }, PauseForConfirm = true },
                    new()
                    {
                        Verb = ActionVerb.Discard,
                        Args = new Array<string> { "1", "目标玩家", "由施术者指定", "可以不弃", "类别:附属" },
                    },
                },
                Duration = "瞬时",
            });
        }
    }
}
