using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ029 妖僧拉斯普京 效果（角色，人类/法师；仙灵；费用 4，忠诚＝绿1＋红1＋紫1；防御 2）。
    /// 卡文：**【隐秘】声望　【隐秘】传闻　持续：你所打出或付费现身的独有角色牌，可以用【绿】、【红】
    ///        或【紫】来替代任意种类忠诚需求。　触发：当另一个本方独有角色进场时，妖僧拉斯普京和该角色
    ///        获得屏障直到回合结束。**
    ///
    /// 四条能力单元（台账 5 行，④⑤ 是同一条触发的两半，**只写一条效果**——拆成两条会双触发）：
    ///  ①【隐秘】声望／②【隐秘】传闻＝持续授予词条 ＋ 前提"本方秘社有【隐秘】标志"，
    ///    写法照 CQ037（NP42 之后 `HasActiveKeyword` 的模板回退只认无条件印刷词条，故前提挂 `PrereqSpec` 才准）。
    ///  ③ 忠诚替代＝`EffectData.LoyaltySubstitution`（2026-11-21 用户裁定 **1:1 点数替代**，
    ///    见 `LoyaltySubstitutionSpec`）。它作用于**费用/忠诚校验期**，不是某个时点触发。
    ///  ④ 旁观独有角色进场→双方屏障＝`EnterTriggerOther`（**不是** `EnterTrigger`：后者只收"自己进场"）。
    ///    门禁三件套：`EventCardFilter="独有;类别:角色"` ＋ `EventCardRelation="本方"` ＋ `EventCardExcludeSelf`
    ///    （卡文"**另一个**"）。落点两条：`Gain{"屏障","1","自身"}` ＋ `Gain{"屏障","1","触发卡"}`
    ///    ——"该角色"＝刚进场的那个，走 `TriggerContextCard`，与 XG013 的 `PlaceCounter{…,"触发卡"}` 同口径。
    ///
    /// ⚠ **数据前置**：卡文两处"独有"都按 `PlayerCardData.UniqueField` 非空判定（用户 2026-09 口径、
    /// `DeckSearchFilter` 的 `独有` 段同源）。CQ 包目前 **39 张全部未回填**该字段 ⇒ 在数据补齐前，
    /// ③ 不会惠及任何 CQ 卡、④ 也不会被 CQ 角色触发（详见判读文档与本次交付说明）。
    /// </summary>
    public static class CQ029_yaosenglasipujing_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ029_yaosenglasipujing", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【隐秘】声望 —— 前提：本方秘社上有【隐秘】标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ029_1_RenownIfSecret",
                CardText = "【隐秘】声望",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "【隐秘】声望",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "声望", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本方秘社有【隐秘】标志时才具有声望；标志消失即失去（`CardManager.AddCounter/RemoveCounter` 已挂重判钩子）。",
            });

            // ② 【隐秘】传闻 —— 同上前提；触发形态由关键词合成通道提供（卡侧不另写触发）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ029_2_FamousIfSecret",
                CardText = "【隐秘】传闻",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "【隐秘】传闻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = FamousKeywordRule.Keyword, Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本方秘社有【隐秘】标志时才具有传闻；没有标志时被丢进墓地不触发封印。",
            });

            // ③ 忠诚替代（1:1 点数替代）—— 绿/红/紫 抵任意种类（含领域）忠诚需求，限"独有角色牌"
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ029_3_LoyaltySubstitution",
                CardText = "持续：你所打出或付费现身的独有角色牌，可以用【绿】、【红】或【紫】来替代任意种类忠诚需求。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousEffect = "忠诚替代（绿/红/紫 → 任意种类）",
                LoyaltySubstitution = new LoyaltySubstitutionSpec
                {
                    SourceColors = "绿;红;紫",
                    AppliesTo = "全部",              // FAQ：也可代替**魔法领域图标**的忠诚需求
                    RequireUnique = true,            // "独有角色牌"
                    RequireCategory = CardCategory.Character,
                    Channels = "打出,现身",          // "所**打出或付费现身**的"
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "1:1 点数替代：需求【黄】3、资产区绿1+红1+紫1 ⇒ 缺口 3、替代池 3 ⇒ 满足；"
                    + "一个替代点只能用一次，且每种需求先用自己的本色顶（多色需求不会重复计数）。"
                    + "不分颜色忠诚与领域忠诚（FAQ 明示可代替领域图标需求）。",
            });

            // ④ 另一个本方独有角色进场 → 妖僧拉斯普京与该角色获得屏障直到回合结束
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ029_4_BarrierOnOtherUniqueAllyEnter",
                CardText = "触发：当另一个本方独有角色进场时，妖僧拉斯普京和该角色获得屏障直到回合结束。",
                Timing = EffectTiming.EnterTriggerOther,   // 旁观进场：与自身进场的 EnterTrigger 是两回事
                EventCardFilter = "独有;类别:角色",
                EventCardRelation = "本方",
                EventCardExcludeSelf = true,               // 卡文"另一个"⇒ 自己进场不触发自己
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "屏障", "1", "自身" } },
                    new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "屏障", "1", "触发卡" } },
                },
                Duration = "直到回合结束",
                FaqNote = "两个对象同时获得屏障：本卡走「自身」，进场的那个走「触发卡」；"
                    + "触发是**旁观**语义（`EnterTriggerOther`），排除自身进场，且只认**本方**。",
            });
        }
    }
}
