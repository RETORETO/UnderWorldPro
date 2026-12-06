using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM081 井中厉鬼（角色 / 鬼·怪谈 / 费用 4 / 防御 1）。
    ///
    /// 卡文：**灵体　不能移动
    ///        墓地行动2，横置一个名为枯井的本方附属：将井中厉鬼从墓地放置进场并位于枯井所在的地区上。
    ///        行动，横置：对本地区上的目标角色造成X点创伤，X等于本地区上名为枯井的本方附属上所封印着的卡牌数量。**
    ///
    /// 三条全部落地（2026-11-30）：
    ///  · ① 灵体 ＋ 不能移动：
    ///    - 灵体＝持续关键字授予（`EffectGrant{Keyword, 灵体}`，消费点 `CardManager.DamagePreventer`），
    ///      不是"属性"/"标记"；写成 `KeywordEffects` 里没有现成工厂，就按 JC013 同款直写。
    ///    - 不能移动＝`StaticKind.CannotMoveWhileUnattached` ＋ `Scope = AreaZone`
    ///      （CQ027 骨根灵主同款：角色没有 `AttachedTo`，"未结附"恒成立；卡不在争夺区时不拦）。
    ///  · ② 墓地行动2（`Scope = Graveyard`，先例 CQ027／LC026）：
    ///    - 费用 2 ＝ `Cost`；代价「横置一个名为枯井的本方附属」＝`CardCostSpec{FromZone="场上附属",
    ///      Filter="类别:附属;名称:枯井", UntappedOnly=true, CostAction=Tap{目标}}`
    ///      ——为它给 `CardCostSpec` 新增了 `场上附属` 这一取牌区域（候选＝结附于**地区**的附属）。
    ///    - 落点「枯井**所在的地区**」＝`UnsealToArea` 的新落点写法 `"代价牌所在地区"`
    ///      （`EffectEngine._paidCardCostAreaUid` 在支付代价时记录；没有代价牌 ⇒ 空串 ⇒ 动作上报无效，
    ///      绝不猜一个地区）。被放进场的对象＝本卡自己（来源区＝墓地，筛选 `名称:井中厉鬼`）。
    ///  · ③ 行动，横置：对本地区目标角色造成 X 点**创伤**（不是伤害）。
    ///    - X ＝ `ValueExpr = "计数:封印牌:本地区附属:枯井"`（新增取值原子：按**地区**聚合多张同名本方附属的
    ///      封印牌数；来源不在地区上 ⇒ Fail，不回落 0）。
    ///    - `ValueAtResolve = true`：封印牌数在**结算时**才作数（入堆叠后对手可能再封印一张，
    ///      卡文没有"发动时锁定 X"的写法），故不能在发动时定格。
    ///    - `DealDamage{"$X","创伤"}`：`Args` 含「创伤」⇒ `isTrauma = true`（与 JZ041/JZ059 同口径）。
    /// </summary>
    public static class WM081_jingzhongligui_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM081_jingzhongligui", Build);

        private static void Build(PlayerCardData data)
        {
            // ①-1 灵体（持续关键字授予）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM081_1_Spirit",
                CardText = "灵体",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "灵体",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "灵体＝伤害结算时读取的关键词（`DamageRules.IsSpirit`），不是属性/标记。",
            });

            // ①-2 不能移动
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM081_1_CannotMove",
                CardText = "不能移动",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "不能移动",
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.CannotMoveWhileUnattached },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "在争夺区时不能被移动（机动/效果移动/置换一律不生效）；"
                        + "「从墓地放置进场」不是移动，照常放行（否则本卡第二条能力自己就矛盾）。",
            });

            // ② 墓地行动2，横置一个名为枯井的本方附属：从墓地放置进场到该枯井所在地区
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM081_2_GraveyardActionUnsealByWell",
                CardText = "墓地行动2，横置一个名为枯井的本方附属：将井中厉鬼从墓地放置进场并位于枯井所在的地区上。",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.Graveyard,
                RequireSourceVersionUnchanged = true,
                ActivateWindow = "行动",
                Cost = 2,
                CardCost = new CardCostSpec
                {
                    FromZone = "场上附属",              // 【WM081-2 新增】结附于地区的附属
                    Filter = "类别:附属;名称:枯井",       // `名称:` 是**完全相等**（卡名即「枯井」）
                    Count = 1,
                    UntappedOnly = true,                // 「横置」⇒ 已横置的不能被二次横置
                    Mandatory = true,
                    // 约定：代价动作里的对象一律写 `"目标"`（=`PayCardCost` 传进来的那张牌）
                    CostAction = new EffectAction
                    {
                        Verb = ActionVerb.Tap,
                        Args = new Array<string> { "目标" },
                    },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "自身", "争夺区", "正面", "", "代价牌所在地区" },
                    },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "瞬时",
                FaqNote = "代价（2 费 ＋ 横置那张枯井）在**入堆叠之前**付清，付不出 ⇒ 整次发动被拒且无副作用。"
                        + "只放置发动时墓地中的这张厉鬼，落点为发动支付时被横置的枯井所在地区。",
            });

            // ③ 行动，横置：对本地区目标角色造成 X 点创伤（X＝本地区本方枯井上的封印牌数）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM081_3_ActionTraumaByWellSeals",
                CardText = "行动，横置：对本地区上的目标角色造成X点创伤，"
                         + "X等于本地区上名为枯井的本方附属上所封印着的卡牌数量。",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",
                Cost = 0,
                ValueExpr = "计数:封印牌:本地区附属:枯井",
                ValueAtResolve = true,                  // X 在结算时作数（入堆叠后封印牌数可能变）
                Target = new TargetSpec { Kind = TargetKind.Character, IsLocalZone = true, CanTargetSelf = true },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.DealDamage,
                        Args = new Array<string> { "$X", "创伤" },   // 含「创伤」⇒ isTrauma
                    },
                },
                Duration = "瞬时",
                FaqNote = "可选择本地区的自身。以发动时的地区和操控者为基准，结算时统计枯井现有的封印牌；"
                        + "没有本方枯井时为 0 点创伤。",
            });
        }
    }
}
