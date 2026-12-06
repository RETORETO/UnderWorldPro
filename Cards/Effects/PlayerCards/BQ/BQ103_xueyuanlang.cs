using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ103 雪原狼（角色 / 狼 / 费用 1 / 中立）。
    /// 卡文：**非资产　【隐秘】机动　不能被装备结附
    ///        现身触发：从你的牌库中寻找一张名为雪原狼的牌，展示该牌后置于你的手中，然后洗牌。**
    ///
    /// 实现要点：
    ///  ① 非资产：`KeywordEffects.NonAsset()`。
    ///  ② 【隐秘】机动：持续效果 `PrereqSpec{CouncilMark, 隐秘, 1}` 授予 `Keyword="机动"`
    ///     （由 `TriggerRegistry` 通过 `KeywordEffects.RuntimeTriggerTemplates()` 合成 `Maneuver()`，
    ///     切勿再显式添加 `KeywordEffects.Maneuver()`，否则无前提门控且有【隐秘】时双触发；同 WM071 / XG018）。
    ///  ③ 不能被装备结附：`KeywordEffects.CannotBeAttached()`。
    ///  ④ 现身触发：`UncoverTrigger` ＋ `Search{"名称:雪原狼","手牌","展示"}`（搜索后由引擎统一洗牌）。
    /// </summary>
    public static class BQ103_xueyuanlang_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ103_xueyuanlang", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ103_1_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ② 【隐秘】机动（持续授予关键字，由 RuntimeTriggerTemplates 合成机动触发，避免双触）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ103_2_SecretManeuver",
                CardText = "【隐秘】机动",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "【隐秘】机动",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "机动", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本方秘社有【隐秘】标志时获得「机动」，标志消失即失去；机动触发由运行期关键词模板合成，不重复声明 ManeuverTrigger。",
            });

            // ③ 不能被装备结附
            var cannotAttach = KeywordEffects.CannotBeAttached();
            cannotAttach.EffectId = "BQ103_3_CannotBeAttached";
            cannotAttach.CardText = "不能被装备结附";
            data.EffectDataList.Add(cannotAttach);

            // ④ 现身触发：从牌库寻找一张名为雪原狼的牌，展示后置入手牌并洗牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ103_4_UncoverSearchSnowWolf",
                CardText = "现身触发：从你的牌库中寻找一张名为雪原狼的牌，展示该牌后置于你的手中，然后洗牌。",
                Timing = EffectTiming.UncoverTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        Args = new Array<string> { "名称:雪原狼", "手牌", "展示" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "仅从暗藏状态现身时触发；精确匹配卡名「雪原狼」，展示后置入手牌并洗牌。",
            });
        }
    }
}
