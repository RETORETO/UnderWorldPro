using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ073_daozushen：本批补齐剩余明确效果，复用已验证的原语。
    /// 人工验收状态见逐效果台账。
    /// </summary>
    public static class JZ073_daozushen_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ073_daozushen", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ073_3_DenyBarrier", Timing = EffectTiming.AttachmentActivated,
                Cost = 1, ActivateWindow = "行动", ActivateCondition = "横置本角色", Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.DenyKeywordUntilTurnEnd, Args = new Array<string> { "屏障", "本地区" } } },
            });

            // ---- ③ 结附于目标地区 ----
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Area),
            };

            // ---- ① 公开 ----
            var publicKw = KeywordEffects.Public();
            publicKw.EffectId = "JZ073_A_Public";
            data.EffectDataList.Add(publicKw);

            // ---- ② 不能移动 ----
            // 本卡只结附于**地区**（`AttachedTo` 恒为 null），故 `CannotMoveWhileUnattached` 的
            // "未结附于角色"前提恒成立，语义上等价于卡文无条件的「不能移动」。
            // ⚠ 静止规则（登记表类）必须 `Continuous`：与 JZ062／JZ072／CQ027 同款。
            //   消费点 `CardManager.MoveCardToArea` 读的是模板印刷的 `StaticEffects`（`HasPrintedStaticKind`，
            //   不看 Timing），所以两种写法行为一致；但按项目口径「登记表类规则只有 Continuous 生效」，
            //   写成 `Static` 是反例，已按用户 2026-11-26 裁定改正。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ073_B_CannotMove",
                CardText = "不能移动。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "不能移动",
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.CannotMoveWhileUnattached, Param = "" },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本卡结附于地区（没有宿主卡）⇒ 该限制恒定生效；「移动」涵盖机动/效果移动/置换，收口在 CardManager.MoveCardToArea。",
            });

            // ---- ④ 持续：防御力等于所结附地区的本方势力标志数 ----
            // ⚠ 这条**必须**保持 `Static`：`StaticKind.DefenseSetByDynamic` 的登记点在
            //   `EffectEngine` 的 `Timing == Static` 分支（`_dynamicDefenseCards.Add`），
            //   全项目同族卡（JZ018／ZHJZ065）也都是 Static；改成 Continuous 会漏登记、防御力不再重算。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ073_2_DefenseEqualsAreaMarks",
                CardText = "持续：道祖神的防御力等于其所结附地区上的本方势力标志数量。",
                Timing = EffectTiming.Static,
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect
                    {
                        Kind = StaticKind.DefenseSetByDynamic,
                        Param = "计数:地区标志:自己:本地区",
                    },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "瞬时",
                FaqNote = "只数**本方**势力标志（敌方标志不算）；地区标志增减时实时重算。" +
                          "用户 2026-11-12 裁定：持续变化。",
            });
        }
    }
}
