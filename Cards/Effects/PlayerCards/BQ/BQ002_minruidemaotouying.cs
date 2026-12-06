using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ002 敏锐的猫头鹰（角色，鸟，帷幕守望，费用 1，白忠诚 1，先手势力 1，防御 1）。
    /// 卡文：
    ///   持续：若本方秘社上有【隐秘】，则敏锐的猫头鹰获得［白眼］。
    ///   神秘学博弈2。（手牌行动2，从你手中弃掉此牌：进行一次隐秘对抗。）
    /// </summary>
    public static class BQ002_minruidemaotouying_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ002_minruidemaotouying", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 持续：若本方秘社上有【隐秘】，则敏锐的猫头鹰获得［白眼］
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ002_1_SecretWhiteEye",
                CardText = "持续：若本方秘社上有【隐秘】，则敏锐的猫头鹰获得［白眼］。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "敏锐的猫头鹰获得［白眼］",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "白眼", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "先手调查", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本方秘社上有【隐秘】标志时双通道获得 1 个［白眼］（先手调查 +1）；【隐秘】标志归零或抵消后立即撤销。",
            });

            // ② 神秘学博弈2
            data.EffectDataList.Add(KeywordEffects.MysticGambit(
                cost: 2,
                effectId: "BQ002_2_MysticGambit2"));
        }
    }
}
