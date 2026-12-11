using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>复用已有原语接线；人工验收状态见逐效果台账。</summary>
    public static class JZ025_kadinalieshazhe_Effects
    {
        public static void Register() => CardEffectFactory.Register("JZ025_kadinalieshazhe", Build);
        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ025_1_RandomSeal", Timing = EffectTiming.EnterTrigger,
                RequireSourceVersionUnchanged = true,
                Target = new TargetSpec { Kind = TargetKind.Player, NeedsSelection = true },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.RandomHandDisposition, Args = new Array<string> { "目标玩家", "封印自身" } } },
            });
        }
    }
}
