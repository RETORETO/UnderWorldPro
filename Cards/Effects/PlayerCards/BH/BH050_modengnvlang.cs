using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH050 摩登女郎（角色 / 人类·艺术家 / 梦境行者 / 费用 3 / 紫忠诚 1 / 势力 1 / 先手势力 1 / 防御 1）。
    ///
    /// 卡文：**进场触发：展示你的牌库顶牌，你可以将该牌封印在目标角色、附属或本方秘社上。
    ///        持续：每有一张卡牌封印在其上，摩登女郎获得一个额外的［黑眼］。**
    ///
    /// 落地要点：
    ///  · ① 进场触发：`EnterTrigger` ＋ `Scope = ZoneScope.AreaZone`；
    ///      - 目标：`Kind = Character` ＋ `KindAlt = Attachment` ＋ `SpecAlt{ Kind = Council, Restrictions = Friendly }`
    ///        ＋ `CanTargetSelf = true`（覆盖全场角色含自身、全场附属与本方秘社，排除敌方秘社）；
    ///      - 动作 1：`Reveal{ "牌库顶" }`（`PauseForConfirm = true`，公开展示牌库顶牌，牌库空时置前段无效）；
    ///      - 动作 2：`Seal{ "牌库顶", "目标" }`（`Optional = true, ThenDependent = true`，由控制者选择是否将展示的牌库顶牌封印到目标上）；
    ///  · ② 持续：`ScaleExpr = "计数:封印牌:自身"` ＋ 双通道授予 `Icon:黑眼` ＋ `Attribute:调查`。
    /// </summary>
    public static class BH050_modengnvlang_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH050_modengnvlang", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 进场触发：展示你的牌库顶牌，你可以将该牌封印在目标角色、附属或本方秘社上
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH050_1_EnterRevealTopOptionalSeal",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    KindAlt = TargetKind.Attachment,
                    NeedsSelection = true,
                    CanTargetSelf = true,
                    SpecAlt = new TargetSpec
                    {
                        Kind = TargetKind.Council,
                        NeedsSelection = true,
                        Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                    },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Reveal,
                        Args = new Array<string> { "牌库顶" },
                        PauseForConfirm = true,
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Seal,
                        Args = new Array<string> { "牌库顶", "目标" },
                        Optional = true,
                        ThenDependent = true,
                    },
                },
                Duration = "瞬时",
                CardText = "进场触发：展示你的牌库顶牌，你可以将该牌封印在目标角色、附属或本方秘社上。",
                FaqNote = "目标可指定任意角色（含摩登女郎自身）、任意附属或本方秘社（不可指定敌方秘社）；展示后可选择封印或留在牌库顶。",
            });

            // ② 持续：每有一张卡牌封印在其上，摩登女郎获得一个额外的［黑眼］
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH050_2_ScaleBlackEyePerSealed",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "每有一张卡牌封印在其上",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    ScaleExpr = "计数:封印牌:自身",
                },
                ContinuousEffect = "每有一张卡牌封印在其上，摩登女郎获得一个额外的［黑眼］",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑眼", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "调查", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：每有一张卡牌封印在其上，摩登女郎获得一个额外的［黑眼］。",
                FaqNote = "按当前封印在摩登女郎身上的牌数实时缩放，每 1 张授予 1 个［黑眼］（+1 调查）。",
            });
        }
    }
}
