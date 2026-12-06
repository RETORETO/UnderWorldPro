using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 【秘密计划·2026-11-09 用户口径】「秘密计划」＝**可以背面朝上结附在秘社上**的计划卡。
    ///
    /// 用户口径（逐条，别推翻）：
    ///  ① 可背面朝上结附秘社，**打出流程同其他计划**（付费/入堆叠/让过都不特殊）；
    ///  ② 背面朝上的秘密计划，其**所有效果都正常生效**——与「暗藏者」相反
    ///     （暗藏者的持续/静止/触发/激活全都休眠，见 `CardInstance.IsExertingEffects` 的通用红线）；
    ///  ③ **发动「推进」以外的效果**时要**展示**计划卡（展示后即以可见形式参与后续，如牺牲后进墓地）；
    ///     推进不展示（推进不是"发动效果"，是标准行动能力，见 `TurnManager.AdvancePlan`）；
    ///  ④ 部分卡是「【隐秘】秘密计划」：**只有本方秘社有【隐秘】标志时**它才是秘密计划
    ///     （没有标志 ⇒ 不能秘密打出，选项置灰）；
    ///  ⑤ 「秘密打出 / 正面打出」在**打出时多选一**（与 JC082 `PlayChoice` 同一套 `SelectEffectMode` 窗口），
    ///     **打出后不再重判**（秘社后来多出/少了【隐秘】标志不影响它此刻的朝向）；
    ///  ⑥ 对手看不见卡面（快照只下发卡背），自己看得见。
    ///
    /// 🔴 **为什么另立 `IsPlanFaceDown`，不复用 `IsCovert`**：
    /// `IsCovert` 是"暗藏者"的规则状态——影响对抗能力值、承伤资格、死亡判定、效果休眠。
    /// 秘密计划**不参与**任何一条（它是秘社上的附属，不在争夺区），而且口径②明确要求
    /// "效果照常生效"，与暗藏者正好相反。复用 `IsCovert` 会让 6 张计划卡的效果全部静默休眠。
    ///
    /// 本类只放**判定与状态切换**（唯一收口）；打出选择走 `TurnManager` 的模式窗，
    /// 快照隐藏走 `SnapshotFilter` / `CardFaceRule`（同一份判据）。
    /// </summary>
    public static class SecretPlanRule
    {
        /// <summary>模式窗里"秘密打出"的序号（0＝正面打出）。打出后不再重判，故它是常量而非每次现算。</summary>
        public const int FaceDownModeIndex = 1;

        /// <summary>该模板是否是"可以背面朝上结附"的计划（卡面写了「秘密计划」）。</summary>
        public static bool IsSecretPlan(PlayerCardData tmpl) => tmpl != null && tmpl.SecretPlan;

        /// <summary>该实例是否是秘密计划卡。</summary>
        public static bool IsSecretPlan(CardInstance card) => card != null && IsSecretPlan(card.PlayerTemplate);

        /// <summary>这张卡此刻是否**背面朝上**（信息隔离 + 展示判定的唯一读取点）。</summary>
        public static bool IsFaceDown(CardInstance card) => card != null && card.IsPlanFaceDown;

        /// <summary>
        /// 「【隐秘】秘密计划」的额外门禁：本方秘社上必须有**隐秘标志**。
        /// 不是【隐秘】秘密计划（`SecretPlanNeedsCovertMark == false`）⇒ 恒可秘密打出。
        /// 秘社未就位 ⇒ 视为没有标志（fail-closed，不静默放行）。
        /// </summary>
        public static bool MeetsCovertMarkPrereq(ZoneManager zm, CardInstance card)
        {
            var tmpl = card?.PlayerTemplate;
            if (tmpl == null || !tmpl.SecretPlan) return false;
            if (!tmpl.SecretPlanNeedsCovertMark) return true;
            int owner = card.EffectiveControllerId;
            return CouncilMarks.CountFor(zm, owner, CouncilMarks.Secret) > 0;
        }

        /// <summary>这张卡此刻能否**秘密打出**（打出时的资格判定；打出之后不再重判）。</summary>
        public static bool CanPlayFaceDown(ZoneManager zm, CardInstance card)
            => IsSecretPlan(card) && MeetsCovertMarkPrereq(zm, card);

        /// <summary>
        /// 切换"背面朝上"状态（**唯一写入点**）。
        /// 只改信息隔离与展示，**不动**任何规则状态（效果照常生效，见类注释②）。
        /// </summary>
        public static void SetFaceDown(CardInstance card, bool on, string reason = null)
        {
            if (card == null) return;
            if (card.IsPlanFaceDown == on) return;
            card.IsPlanFaceDown = on;
            GD.Print($"[SecretPlan] {(on ? "翻为背面（秘密打出）" : "展示（转为正面）")}："
                   + $"{card.PlayerTemplate?.CardName}（{card.UID}）"
                   + (string.IsNullOrEmpty(reason) ? "" : $" · {reason}"));
            // 朝向是纯视觉状态（不刷版本号、不触发丢失规则），但必须让 UI 立刻重画卡背/卡面。
            Script.Manager.UiNotificationBus.Instance?.NotifyVisualDirty();
        }

        /// <summary>
        /// 【口径③】发动「推进」以外的效果时展示计划卡。
        /// 由**激活入口**调用（`TurnManager` 在把激活效果入堆叠之前）——不在结算里调用：
        /// "发动"发生在入堆叠那一刻，玩家在响应窗口就该看见它翻开了。
        /// </summary>
        public static void RevealIfFaceDown(CardInstance card, string reason)
        {
            if (!IsFaceDown(card)) return;
            SetFaceDown(card, false, reason);
        }

        /// <summary>
        /// 【口径⑤】合成"正面打出 / 秘密打出"的模式声明（与 JC082 `PlayChoice` 同一套窗口）。
        /// 两个模式的目标都是**本方秘社**（计划结附秘社），差别只在结算时的朝向。
        /// </summary>
        public static EffectData BuildPlayChoiceEffect(PlayerCardData tmpl)
        {
            if (!IsSecretPlan(tmpl)) return null;
            var effect = new EffectData
            {
                EffectId = (tmpl.UID ?? "") + "_secretplan_playchoice",
                Timing = EffectTiming.OnSorceryCast,   // 仅作"打出时模式"的占位时机（不入效果结算）
                Duration = "瞬时",
            };
            var councilSpec = CouncilTargetSpec(tmpl);
            effect.Modes.Add(new EffectMode
            {
                Label = "正面打出",
                Target = CloneSpec(councilSpec),
            });
            effect.Modes.Add(new EffectMode
            {
                Label = "秘密打出（背面朝上）",
                Target = CloneSpec(councilSpec),
            });
            return effect;
        }

        /// <summary>
        /// 两个模式的可用性（供 `ChoiceRequest.OptionDisabled` 置灰）。
        /// 语义与既有消费者一致：**true＝该选项可选**（`ChoicePromptPanel` 按 `!OptionDisabled[i]` 置灰）。
        /// 「正面打出」恒可（除非秘社本身不可选，取目标时自会拦）；「秘密打出」还要过【隐秘】门禁。
        /// </summary>
        public static System.Collections.Generic.List<bool> BuildPlayChoiceAvailability(
            ZoneManager zm, CardInstance card, System.Collections.Generic.List<bool> councilAvailable)
        {
            var list = new System.Collections.Generic.List<bool>();
            bool council = councilAvailable != null && councilAvailable.Count > 0 && councilAvailable[0];
            list.Add(true);                                   // 正面打出：不需要额外门禁
            list.Add(council && CanPlayFaceDown(zm, card));    // 秘密打出：不够格就置灰（不是报错）
            return list;
        }

        /// <summary>计划"结附于本方秘社"的目标声明：优先取卡自己的 `TargetRules`，缺省回落到 Council+Friendly。</summary>
        private static TargetSpec CouncilTargetSpec(PlayerCardData tmpl)
        {
            if (tmpl.TargetRules != null)
            {
                foreach (var r in tmpl.TargetRules)
                {
                    if (r == null || r.Kind != TargetKind.Council) continue;
                    return new TargetSpec
                    {
                        Kind = TargetKind.Council,
                        Restrictions = r.Restrictions,
                        Param = r.Param,
                        NeedsSelection = true,
                    };
                }
            }
            return new TargetSpec
            {
                Kind = TargetKind.Council,
                Restrictions = new Godot.Collections.Array<TargetRestriction> { TargetRestriction.Friendly },
                NeedsSelection = true,
            };
        }

        private static TargetSpec CloneSpec(TargetSpec src) => new TargetSpec
        {
            Kind = src.Kind,
            Restrictions = src.Restrictions,
            Param = src.Param,
            NeedsSelection = src.NeedsSelection,
            AllAreas = src.AllAreas,
        };
    }
}
