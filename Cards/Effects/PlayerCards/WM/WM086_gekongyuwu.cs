using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM086 隔空御物（事务 / 超能力 / 费用 3 / 血领域）。
    ///
    /// 卡文：**持续：若你操控超能力者，你可以从本方资产区中打出隔空御物。
    ///        （你需要支付其费用，并满足其忠诚需求。结算后将其置入墓地。）
    ///        行动：将你墓地中的目标装备附属牌移回场上，并结附于合法目标。**
    ///
    /// 本批落地：①「若你操控超能力者，可以从资产区打出」。
    ///
    /// 落地要点：
    ///  · 打出许可走三件套：`PlayPermissionZone = "资产区"`（允许的来源区，消费点
    ///    `EffectEngine.HasPlaySourcePermission`，覆盖 墓地/封印区/资产区 三种）＋
    ///    `PlayPermissionSelfOnly = true`（只许可**这张卡自己**从资产区打出，不是"所有卡"）。
    ///  · 「**若你操控超能力者**」＝持续前提 `PrereqKind.ControlsSubCategoryCharacter`（参数＝子类别
    ///    "超能力者"，全局含自身）。写进 `PrereqSpec` 而不是 `Condition`：前者在 `ActiveDeclarations`
    ///    里先判，前提不满足时这条声明**根本不生效**（也就没有打出许可）。
    ///  · 生效区必须是 `AssetZone`：卡此刻就在资产区，`IsEffectActiveInZone` 不匹配就读不到这条声明。
    ///  · 「结算后置入墓地」＝事务卡结算的既有去向，不需要额外动作。
    ///
    /// 打出时选墓地装备。结算时按该装备本身的结附规则选宿主。
    /// </summary>
    public static class WM086_gekongyuwu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM086_gekongyuwu", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 操控超能力者 ⇒ 可从本方资产区打出本卡
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM086_1_PlayFromAssetIfPsychic",
                CardText = "持续：若你操控超能力者，你可以从本方资产区中打出隔空御物。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AssetZone,          // 声明生效区＝资产区（卡就在那里）
                ContinuousPrereq = "你操控超能力者",
                ContinuousEffect = "可从本方资产区打出本卡",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.ControlsSubCategoryCharacter,
                    Param = "超能力者",
                    Amount = 1,
                },
                PlayPermissionZone = "资产区",
                PlayPermissionSelfOnly = true,        // 只许可本卡，不是"所有牌都能从资产区打出"
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "费用与忠诚照常支付；结算后按事务卡常规进墓地。"
                        + "没有操控超能力者时这条声明不生效，资产区的这张牌不能打出。",
            });

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM086_2_ReturnEquipmentFromGraveyard",
                CardText = "行动：将你墓地中的目标装备附属牌移回场上，并结附于合法目标。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Graveyard,
                    NeedsSelection = true,
                    StructuredFilter = true,
                    Filter = "类别:附属;子类别:装备",
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.ReturnTargetAttachmentFromGraveyard },
                },
                Duration = "瞬时",
            });
        }
    }
}
