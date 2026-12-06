using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH020 计划：避世密约（附属 / 阴谋·计划 / 王座会 / 费用 1 / 棕忠诚 1）。
    ///
    /// 卡文：**结附于本方秘社　秘密计划　可推进
    ///        持续：在进行隐秘对抗时，你所展示的吸血鬼和阴谋牌获得+2。（在秘密计划状态下此能力不生效。）
    ///        快速行动，牺牲计划：避世密约：若本计划达成推进3，将至多三个本方角色潜伏。**
    ///
    /// 落地要点：
    ///  · ① 结附于本方秘社 ＋ 秘密计划（无【隐秘】门禁，`SecretPlanNeedsCovertMark = false`）＋ 可推进（`CanAdvance = true`）；
    ///  · ② 持续：`SecretDuelShownBonus = 2` ＋ `SecretDuelShownBonusFilter = "子类别:吸血鬼,阴谋"` ＋
    ///    `DisableWhenPlanFaceDown = true`（背面秘密计划状态下 `PersistentDuelBonus` 跳过本条，正面展示后生效）；
    ///  · ③ 快速行动，牺牲计划：避世密约：
    ///      - `ActivateCondition = "牺牲本卡"`（入堆叠前支付牺牲代价，并由激活入口展示翻正）；
    ///      - `Condition = AdvanceAtLeast("3")`（发动门禁读实时推进数，结算期读 `CountersAtDeath` 死亡快照）；
    ///      - `ActionVerb.Latent{ "至多本方角色", "3" }`：不取目标（绕过屏障）、结算时选择 0～3 个本方正面角色潜伏（允许选 0 个，遵循 C-BH020）。
    /// </summary>
    public static class BH020_jihuabishimiyue_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH020_jihuabishimiyue", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            data.SecretPlan = true;
            data.SecretPlanNeedsCovertMark = false;
            data.CanAdvance = true;

            // ② 持续：隐秘对抗中你展示的吸血鬼和阴谋牌 +2（秘密计划背面状态不生效）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH020_2_DuelBonusVampireOrScheme",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                ContinuousPrereq = "常驻（正面状态生效）",
                ContinuousEffect = "在进行隐秘对抗时，你所展示的吸血鬼和阴谋牌获得+2",
                SecretDuelShownBonus = 2,
                SecretDuelShownBonusFilter = "子类别:吸血鬼,阴谋",
                DisableWhenPlanFaceDown = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：在进行隐秘对抗时，你所展示的吸血鬼和阴谋牌获得+2。（在秘密计划状态下此能力不生效。）",
                FaqNote = "处于背面秘密计划状态时不提供隐秘对抗加成；正面打出或翻为正面后，对展示的吸血鬼或阴谋牌提供 +2。",
            });

            // ③ 快速行动，牺牲计划：避世密约：若本计划达成推进3，将至多三个本方角色潜伏
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH020_3_QuickSacrificeLatentUpTo3",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "快速",
                Cost = 0,
                Forced = false,
                ActivateCondition = "牺牲本卡",
                Condition = new EffectCondition
                {
                    Predicate = "AdvanceAtLeast",
                    Param = "3",
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Latent,
                        Args = new Array<string> { "至多本方角色", "3" },
                    },
                },
                Duration = "瞬时",
                CardText = "快速行动，牺牲计划：避世密约：若本计划达成推进3，将至多三个本方角色潜伏。",
                FaqNote = "推进标志至少 3 个时可牺牲本计划发动；结算时不取目标（不受屏障拦截），由控制者选择 0～3 个本方正面角色潜伏。",
            });
        }
    }
}
