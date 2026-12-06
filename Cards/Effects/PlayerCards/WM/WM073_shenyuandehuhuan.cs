using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM073_shenyuandehuhuan：本批补齐剩余明确效果，复用已验证的原语。
    /// 人工验收状态见逐效果台账。
    /// </summary>
    public static class WM073_shenyuandehuhuan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM073_shenyuandehuhuan", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM073_2_TraumaByOwnEyes", Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.Character, MassMode = MassMode.AllInArea, AllAreas = true, NeedsSelection = false, CanTargetSelf = true, Filter = "实际图标:黑眼,白眼" },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.DealDamage, Args = new Array<string> { "$X", "创伤" }, PerTargetValueExpr = "加算:1:计数:图标:黑眼,白眼:目标" } },
            });

            // ① 【隐秘】传闻
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM073_1_FamousIfSecret",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "【隐秘】传闻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = FamousKeywordRule.Keyword, Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "【隐秘】传闻",
                FaqNote = "本方秘社有【隐秘】标志时本卡才具有传闻。",
            });
        }
    }
}
