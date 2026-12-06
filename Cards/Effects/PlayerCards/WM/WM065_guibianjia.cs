using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    public static class WM065_guibianjia_Effects
    {
        public static void Register() => CardEffectFactory.Register("WM065_guibianjia", Build);
        private static void Build(PlayerCardData data) => data.EffectDataList.Add(new EffectData
        {
            EffectId = "WM065_1_InvertInvestigation", Timing = EffectTiming.UncoverTrigger,
            CardText = "现身触发：本回合中，本地区上所进行的调查对抗，改为由能力图标较少的一方赢得。（对抗奖励也改为按少的数量计算。）",
            Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
            Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.InvertInvestigationUntilTurnEnd } },
        });
    }
}
