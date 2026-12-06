using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ021 臣服于命运 效果（事务卡 / 法术·命运）。
    /// 卡文：额外费用：牺牲一个角色。 快速行动：选择目标具有指示物标志的角色、附属或暗藏者，
    ///       在其上放置一个相同类别的指示物标志。
    ///
    /// ① **额外费用：牺牲一个角色**（复用 `ExtraCostKind.SacrificeCharacter`，与 JC049 同一实现）：
    ///    **必须支付**，无合法牺牲对象则整张不能打出；在"打出付费阶段"付清，**不入堆叠、不可被响应**。
    ///
    /// ② **"相同类别"由玩家选**（`ActionVerb.CopyCounter` ＋ `ChoiceRequest.Kind.SelectCounter`）：
    ///    卡文没写死是哪一种指示物，"相同类别"只能相对**目标身上已有的**而言——目标有几种就得让玩家挑一种。
    ///    用户 2026-11-04 口径：「指示物需要的新玩家选择窗 ui 上列举所有可选指示物即可」。
    ///    实现分工（**不要在动作里再判断**）：
    ///     · `EffectEngine.ResolveEffect` 前置阶段：目标身上 ≥2 种指示物 ⇒ 弹选择窗、挂起、回包后重入；
    ///     · `CopyCounter` 的 `Args[1]` **留空**：运行时读玩家选的那个（读不到才回落到"唯一类别"的旧逻辑，
    ///       即目标只有一种时**不弹窗**——无歧义就不打扰玩家）。
    ///
    /// ③ 目标筛选「具有指示物标志的角色、附属或暗藏者」：
    ///    `Kind=Character` + `KindAlt=Attachment`（OR）＋ `IncludeCovert`（暗藏者也是角色）＋
    ///    `HasCounter` 的 **`Param="*"`**（＝任意指示物，本批新增的取值；空 Param 仍 fail-closed）。
    ///    卡文没写"本方/敌方" ⇒ **不筛归属**（用户口径：卡文没写就不筛）。
    /// </summary>
    public static class XQ021_chenfuyumingyun_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ021_chenfuyumingyun", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 额外费用：牺牲一个角色（必须支付）
            data.ExtraCost = new ExtraCostSpec
            {
                Kind = ExtraCostKind.SacrificeCharacter,
                Mandatory = true,
                Sacrifice = new SacrificeCostSpec(),   // 缺省：本方场上正面角色
            };
            data.ExtraCostDescription = "牺牲一个角色";
            data.IsExtraCostMandatory = true;

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ021_A_CopySameKindCounter",
                Timing = EffectTiming.OnSorceryCast,   // 事务卡"打出即结算"
                PlayTiming = PlayTiming.Response,      // 卡文「快速行动」⇒ 响应档（可插队）
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    KindAlt = TargetKind.Attachment,   // "角色、附属…"（OR）
                    IncludeCovert = true,              // "…或暗藏者"
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.HasCounter },
                    // `HasCounter` 的标志名走 `Target.Param`（见 `TargetSpec.Param`）
                    Param = "*",
                    // 判据㉕：卡文没写"其他/另一个" ⇒ 允许取自身（本卡是事务卡，不在场上，实际无影响）
                    CanTargetSelf = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.CopyCounter,
                        // Args[0]=对象（本次目标）；Args[1]=**留空** ⇒ 由指示物选择窗决定（见类注释②）
                        Args = new Array<string> { "目标", "" },
                    },
                },
                Duration = "瞬时",
                CardText = "选择目标具有指示物标志的角色、附属或暗藏者，在其上放置一个相同类别的指示物标志。",
                FaqNote = "「相同类别」＝按**目标身上已有的**指示物类别复制一个；目标有多种指示物时由你从中选一种，"
                        + "只有一种则不弹窗直接复制。目标身上没有指示物 ⇒ 不是合法目标（选不到）。"
                        + "额外费用「牺牲一个角色」必须在打出前支付，没有可牺牲的角色就不能打出。",
            });
        }
    }
}
