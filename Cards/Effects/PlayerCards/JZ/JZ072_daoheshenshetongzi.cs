using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ072 稻荷神社童子 效果（角色 / 式神，费用 2，战力 0，防御 1，颜色 0）。
    /// 卡文：**公开 不能移动 护卫1 结附于目标地区**
    ///       持续：若所结附的地区有神社附属，则稻荷神社童子获得［黑刀］。
    ///       持续：双方玩家都不能从自己的牌库寻找牌。
    ///
    /// 本文件实现**前缀三行**（JZ072-1/2/3），零新原语：
    ///  · 「公开」＝`KeywordEffects.Public()`（手牌期生效，不能被秘密派遣）；
    ///  · 「不能移动」＝`StaticKind.CannotMoveWhileUnattached`（**静止规则**，与 JZ062 幻境之茧、JC121 同款）。
    ///    ⚠ 它的消费点是 `CardManager.MoveCardToArea`：`EffectEngine.HasPrintedStaticKind(card, …)` ——
    ///    读的是**模板里印刷的 `StaticEffects`**（外加 `IsExertingEffects && AttachedTo == null` 两道门），
    ///    **既不看 `Timing`、也不看实例 `StaticFlags`**。所以声明进 `StaticEffects` 即生效，
    ///    `Timing` 取 `Continuous` 只是沿用卡库既有写法（**别**用 `HasStaticFlag` 去验这条规则，它恒为假）。
    ///    本卡永远**结附于地区**、不结附角色 ⇒ `AttachedTo == null` 恒成立，规则全程生效，
    ///    正好等于卡文没写条件的"不能移动"。
    ///    ⚠ 它管的是"**在场卡的位置变更**"（机动 / 效果移动 / 置换的唯一收口 `CardManager.MoveCardToArea`），
    ///    不拦"从手牌/牌库放置进场"。
    ///  · 「护卫1」＝`KeywordEffects.Guard(1)`（授予 `Attribute=护卫,Amount=1`，分配战斗伤害时先给本卡分满；
    ///    实现在 `GuardAllocationRule`，**不套** `ParticipatedInCombat`）。工厂出厂 `Scope=AreaZone`，
    ///    本卡须改 `AttachTarget`，理由见下方 ③ 的注释；
    ///  · 「结附于目标地区」＝`data.TargetRules` 里 `TargetRule.Make(TargetKind.Area)`（卡级结附合法性，非效果行）。
    ///
    /// </summary>
    public static class JZ072_daoheshenshetongzi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ072_daoheshenshetongzi", Build);

        private static void Build(PlayerCardData data)
        {
            // 结附目标＝目标地区（卡级结附合法性，不是效果行）
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Area),
            };

            // ① 公开
            var pub = KeywordEffects.Public();
            pub.EffectId = "JZ072_1_Public";
            pub.CardText = "公开";
            data.EffectDataList.Add(pub);

            // ② 不能移动（静止规则，必须 Continuous）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ072_2_CannotMove",
                CardText = "不能移动",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "不能移动",
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.CannotMoveWhileUnattached },
                },
                Duration = "常驻",
            });

            // ③ 护卫1
            // ⚠ 作用域必须改成 `AttachTarget`：`KeywordEffects.Guard()` 出厂是 `Scope = AreaZone`，
            //   而本卡（`CategoryFlag = Character|Attachment`）永远**结附于地区**、住在附属区，
            //   `IsEffectActiveInZone` 对 `AreaZone` 只认 `CurrentZone == AreaZone` ⇒ 出厂写法在实机上
            //   一条都注册不上（护卫静默为 0）。此处只改作用域、不动工厂（卡侧可解，无需动原语）。
            var guard = KeywordEffects.Guard(1);
            guard.EffectId = "JZ072_3_Guard1";
            guard.CardText = "护卫1";
            guard.Scope = ZoneScope.AttachTarget;
            data.EffectDataList.Add(guard);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ072_4_ShrineCombat",
                CardText = "持续：若所结附的地区有神社附属，则稻荷神社童子获得［黑刀］。",
                Timing = EffectTiming.Continuous, Scope = ZoneScope.AttachTarget,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.LocalAreaHasAttachmentSubCategory, Param = "神社" },
                ContinuousGrants = new Array<EffectGrant> { new EffectGrant { Kind = "Attribute", Value = "战斗", Amount = 1 } },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ072_5_BlockOwnDeckSearch",
                CardText = "持续：双方玩家都不能从自己的牌库寻找牌。",
                Timing = EffectTiming.Continuous, Scope = ZoneScope.AttachTarget,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                StaticEffects = new Array<StaticEffect> { new StaticEffect { Kind = StaticKind.BlockOwnDeckSearch } },
            });
        }
    }
}
