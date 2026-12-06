using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG042_lianhuanbaozha_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG042_lianhuanbaozha", Build);

        private static void Build(PlayerCardData data)
        {
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "XG042_1_NonAsset";
            nonAsset.PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.CouncilMark, Param = CouncilMarks.Exposed, Amount = 1 };
            data.EffectDataList.Add(nonAsset);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG042_2_ChooseAttachmentHosts", Timing = EffectTiming.OnSorceryCast,
                CardText = "行动：选择一项：消灭所有结附在秘社上的附属；或消灭所有结附在已毁灭的地区上的附属。",
                Modes = new Array<EffectMode>
                {
                    DestroyAttachments("消灭所有结附在秘社上的附属", "秘社宿主"),
                    DestroyAttachments("消灭所有结附在已毁灭地区上的附属", "已毁灭地区宿主"),
                },
            });
        }

        private static EffectMode DestroyAttachments(string label, string host)
            => new EffectMode
            {
                Label = label,
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.DestroyAll, Args = new Array<string> { "附属", "任意", host } },
                },
            };
    }
}
