using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ088_shenghuaxielou_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ088_shenghuaxielou", Build);

        private static void Build(PlayerCardData card)
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ088_1_MillRaiseZombieAndSealRepeat",
                CardText = "行动：将你的牌库顶牌置于墓地，在目标地区生成一个行尸指示物角色，然后你可以将本方墓地中一张名为无名尸体的牌封印在目标副名为圣甲虫产业的本方附属上。你的秘社上每有一个【隐秘】，就可以重复一次该过程。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                SequentialSlots = true,
                MinChosenSlots = 0,
                TargetSlots = new Array<TargetSlot>
                {
                    new() { Label = "生成行尸的目标地区", Optional = false,
                        Spec = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true } },
                    new() { Label = "本方圣甲虫产业附属", Optional = true,
                        Spec = new TargetSpec { Kind = TargetKind.Attachment, NeedsSelection = true,
                            Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly, TargetRestriction.SubCardName },
                            Param = "圣甲虫产业" } },
                },
                RepeatExpr = "计数:秘社标志:隐秘:自己",
                RepeatOptional = true,
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.MillTopToGraveyard, Args = new Array<string> { "1", "自己" } },
                    new() { Verb = ActionVerb.GenerateToken, Args = new Array<string> { "TK001_xingshi", "1", "目标地区" } },
                    new() { Verb = ActionVerb.Seal, TargetSlot = 2,
                        Args = new Array<string> { "墓地", "目标", "可选", "名称:无名尸体" } },
                },
            });
        }
    }
}
