using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ004 计划：诸界博物学 效果（事务 / 研究·计划，费用 1＋红忠诚 1）。
    /// 卡文：**非资产　【隐秘】秘密计划　可推进　结附于本方秘社
    ///        行动：牺牲计划：诸界博物学：若达成推进1，抓一张牌。若达成推进3，将目标角色移回其拥有者手上。
    ///        若达成推进5，消灭目标附属。**
    ///
    /// ① 非资产 —— `KeywordEffects.NonAsset()`（同时挡住"建立资产"基础行动）。
    /// ② 【隐秘】秘密计划 —— **卡数据字段**：`SecretPlan` ＋ `SecretPlanNeedsCovertMark`
    ///    （只有本方秘社有【隐秘】标志时才能选"秘密打出"；没有标志仍可正面打出）。
    /// ③ 可推进 ＋ 结附于本方秘社 —— `CanAdvance` ＋ `TargetRules{Council,Friendly}`。
    ///    前置段是卡数据不是效果（写进 EffectDataList 会完全失效，WM010 的注释已踩过）。
    ///
    /// ④ 三档**互斥**（用户 2026-11-20 口径：「达成推进几就只执行那一档位的效果」，不是逐级叠加）：
    ///    三条同 `AttachmentActivated` 的效果，各自用 `AdvanceInRange` 精确圈档
    ///    （档1＝`1,3`、档3＝`3,5`、档5＝`5`）。推进数只落进一条 ⇒ `ConditionAllowsActivation`
    ///    （定义 `ActivateEligibility.cs:855`，激活门禁调用点 `:195`）只放行一条，UI 也只亮一条 —— 玩家没有选错档的机会。
    ///
    ///    为什么不是"一条效果 + 三条带条件的动作"：
    ///      · 一条效果只能声明**一个** `TargetKind`，而档5 要同时操作「角色」和「附属」两个大类；
    ///      · 多槽 + 逐槽执行（`ExecuteMultiTargetActions`）会把"抓一张牌"跑两遍、Bounce/Destroy 各误伤另一张。
    ///    故档5 声明 `TargetSlots` 两槽 ＋ `SequentialSlots=true`（动作序列只跑一遍，每个动作读自己的槽）。
    ///
    ///    「牺牲计划」＝**发动代价**（`ActivateCondition="牺牲本卡"`，入堆叠**之前**支付），
    ///    不是动作链的第一步、也不是 `SacrificeCost`：
    ///      · 用户 2026-11-20 裁定「**附属允许在代价层 Sacrifice**」⇒ 与卡文「代价在入堆叠前支付、
    ///        不可被响应」对齐；JZ011 幸运兔脚／JZ040 蚀刻头骨／LC026 莫洛托夫鸡尾酒同通道（先例）；
    ///      · 不用 `SacrificeCost`：那套候选硬编码「争夺区的**角色**」（`IsLegalSacrifice` 判
    ///        `CurrentZone==AreaZone` ＋ 含角色大类），计划是结附秘社的**附属**，进不了候选；
    ///      · 代价付不出（几乎不可能：自牺牲）时 `ActivateAbility` 直接拒绝，**不产生任何副作用** ——
    ///        比动作层「先入堆叠再失败」更贴近卡文。
    ///
    ///    结算时本卡已在墓地：`Counters` 已被 `ResetToBaseState` 清空。档位条件在**激活门禁**求值
    ///    （那一刻卡还在场），而 `ReadAdvanceMarkerCount` 的两级取值（实时 → 死亡快照）保证
    ///    两处拿到同一个数。
    ///
    ///    目标丢失口径（用户 2026-11-20）：档5 的两个取对象动作**各自独立** ——
    ///    角色已离场则 Bounce 跳过，附属照样消灭；附属已离场则反之；`Draw` 永远照做。
    ///    实现＝动作层 `IsOnField` 护栏 ＋ **不** `MarkActionIneffective`（标记「动作失败」会连带跳过后续动作，
    ///    与此口径相反），且不再用 `ThenDependent` 串前后（那会变成「抓牌失败就不搬」）。
    /// </summary>
    public static class CQ004_jihuazhujiebowuxue_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ004_jihuazhujiebowuxue", Build);

        /// <summary>「抓一张牌」（三档都有，每档各写一次；档5 的顺序槽模式下只跑一遍）。</summary>
        private static EffectAction DrawOne() => new EffectAction
        {
            Verb = ActionVerb.Draw,
            Args = new Array<string> { "1" },
        };

        /// <summary>代价：入堆叠前牺牲本卡（`ActivateCondition`）—— 三档共用同一个字面量，写错一处就会有一档"发动了却没牺牲"。</summary>
        private const string SacrificeThisPlanCost = "牺牲本卡";

        /// <summary>档位条件：`min ≤ 推进 &lt; max`（左闭右开；`max` 省略＝无上限）。</summary>
        private static EffectCondition Tier(string range) => new EffectCondition
        {
            Predicate = "AdvanceInRange",
            Param = range,
        };

        private static void Build(PlayerCardData data)
        {
            // ① 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "CQ004_1_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ③ 结附于**本方**秘社（打出目标）
            data.TargetRules = new Array<TargetRule>
            {
                new TargetRule
                {
                    Kind = TargetKind.Council,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
            };

            // ② 【隐秘】秘密计划（卡数据字段）
            data.SecretPlan = true;
            data.SecretPlanNeedsCovertMark = true;

            // ③ 可推进（`TurnManager.AdvancePlan` 的唯一判据）
            data.CanAdvance = true;

            // ④ 档1：推进 1～2 ⇒ 牺牲计划，抓一张牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ004_4_Tier1Draw",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "行动",
                Forced = false,
                ActivateCondition = SacrificeThisPlanCost,   // 代价：入堆叠前牺牲本卡（不是动作）
                Condition = Tier("1,3"),
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    DrawOne(),
                },
                Duration = "瞬时",
                CardText = "行动：牺牲计划：诸界博物学：若达成推进1，抓一张牌。",
                FaqNote = "三档**互斥**：推进数只落进一档（1～2／3～4／≥5），另两档不亮。"
                        + "「牺牲计划」是发动这个行动时牺牲本卡；牺牲后推进数读**死亡快照**。",
            });

            // ④ 档3：推进 3～4 ⇒ 牺牲计划，抓一张牌，再把目标角色移回其拥有者手上
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ004_4_Tier3BounceCharacter",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "行动",
                Forced = false,
                ActivateCondition = SacrificeThisPlanCost,
                Condition = Tier("3,5"),
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true },
                Actions = new Array<EffectAction>
                {
                    DrawOne(),
                    new EffectAction
                    {
                        Verb = ActionVerb.Bounce,   // 不串 `ThenDependent`：抓牌成败与"搬不搬"无关
                    },
                },
                Duration = "瞬时",
                CardText = "行动：牺牲计划：诸界博物学：若达成推进3，抓一张牌，将目标角色移回其拥有者手上。",
                FaqNote = "目标角色＝场上任意角色（卡文无「本方」/「敌方」限定）。"
                        + "结算时该角色若已离场 ⇒ 只跳过这次移回，抓牌照常。",
            });

            // ④ 档5：推进 ≥5 ⇒ 牺牲计划，抓一张牌，再把目标角色移回手、消灭目标附属
            //    角色槽必选。附属槽有合法候选时必选，候选为空时可空置。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ004_4_Tier5BounceAndDestroy",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "行动",
                Forced = false,
                ActivateCondition = SacrificeThisPlanCost,
                Condition = Tier("5"),
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                SequentialSlots = true,          // 动作序列只跑一遍：抓牌不随槽数重复
                // 【用户 2026-11-20】两个取对象动作丢失对象**不影响剩余效果结算** ⇒ 目标丢失时
                // 不整条作废（D16 默认会 `return`），而是把丢失的对象按 null 交给动作、独立动作继续。
                // 顺序槽路径仍从 `_currentMultiChoices` 取槽卡，动作层再判一次"是否还在场"。
                ContinueWithoutLostTarget = true,
                TargetSlots = new Array<TargetSlot>
                {
                    new TargetSlot
                    {
                        Spec = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true },
                        Optional = false,
                        Label = "目标角色",
                        Hint = "将该角色移回其拥有者手上",
                    },
                    new TargetSlot
                    {
                        Spec = new TargetSpec
                        {
                            Kind = TargetKind.Attachment,
                            NeedsSelection = true,
                            MayOmitTargetWhenEmpty = true,
                        },
                        Optional = false,
                        Label = "目标附属",
                        Hint = "消灭该附属",
                    },
                },
                MinChosenSlots = 0,
                Actions = new Array<EffectAction>
                {
                    DrawOne(),
                    new EffectAction
                    {
                        Verb = ActionVerb.Bounce,
                        TargetSlot = 1,           // 槽0 的角色
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Destroy,
                        TargetSlot = 2,           // 槽1 的附属
                    },
                },
                Duration = "瞬时",
                CardText = "行动：牺牲计划：诸界博物学：若达成推进5，抓一张牌，将目标角色移回其拥有者手上，消灭目标附属。",
                FaqNote = "两个取对象动作**各自独立**（用户 2026-11-20）：角色丢失不影响消灭附属，反之亦然；抓牌永远照做。"
                        + "有合法附属时必须指定。没有合法附属时仍可发动，只做抓牌和回手。",
            });
        }
    }
}
