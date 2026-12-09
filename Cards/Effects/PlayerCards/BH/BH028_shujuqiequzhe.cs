using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH028_shujuqiequzhe_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH028_shujuqiequzhe", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH028_1_EnterTakeSecretUnlessTargetPays",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AreaZone,
                Target = new TargetSpec { Kind = TargetKind.Player, NeedsSelection = true },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.PayToPreventFollowup, Args = new Array<string> { "2", "目标玩家" } },
                    new()
                    {
                        Verb = ActionVerb.TakeTargetPlayerCouncilMarker,
                        Args = new Array<string> { CouncilMarks.Secret },
                        ThenDependent = true,
                    },
                },
                CardText = "进场触发：除非目标玩家支付2，否则从其秘社上移除一个【隐秘】标志，然后在本方秘社上放置一个【隐秘】标志。",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH028_2_QuickRenownLatent",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "快速",
                RenownCost = 2,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Latent, RequireSourceVersionUnchanged = true },
                },
                CardText = "快速行动，支付2【名誉点】：潜伏。",
            });
        }
    }
}
