using Godot.Collections;
using Script.Data.Effects;

namespace Cards.Effects.PlayerCards.TK
{
    public static class TK011_xiugesidehexinqu_Effects
    {
        public static void Register() => CardEffectFactory.Register("TK011_xiugesidehexinqu", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "TK011_4_WinAreaGainRenown",
                Timing = EffectTiming.OnAreaWon,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "名誉点", "2", "己方秘社" } },
                },
                CardText = "触发：当你赢得一个地区时，你获得2【名誉点】。",
            });
        });
    }
}
