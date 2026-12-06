using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ015 仙王奥伯龙 效果（角色 / 仙灵·异界，`Cost = 8`，仙灵，`Defense = 4`）。
    /// 卡文：领袖 灵体 持续：若你的秘社为盛夏王廷，则你正面打出仙灵牌的费用减少2。
    ///       触发：若你的秘社为凛冬王廷，则每当一个本方仙灵角色死亡时，抓一张牌。
    ///
    /// 判读（《卡文落地十问》）：
    ///  · 第 2 问：**领袖**＝`KeywordEffects.Leader()`；**灵体**没有工厂方法，按 JC105 的
    ///    "持续关键字授予"写法落地（消费点＝`DamageRules.IsSpirit`，读的是关键字本身）；
    ///  · 第 3 问：两条以「持续：」「触发：」开头，各成一条 `EffectData`；**两条各自带一个秘社门禁**——
    ///      · 持续那条走**持续前提** `PrereqKind.CouncilName`（`Param = "盛夏王廷"`）：
    ///        秘社当前面牌名不符时 `ReevaluatePrereqs` 自动撤销/施加减免；
    ///      · 触发那条走**条件谓词** `本方秘社名称`（`Param = "凛冬王廷"`）：触发效果在收集阶段求值；
    ///    两者的判定**同源**（都收口在 `CouncilMarks.HasCouncilNamed`，读秘社当前有效面的 `CardName`），
    ///    但入口不同，别合并（同 JZ021 的先手标志）。
    ///
    ///    ⚠ **2026-11-27 修正（反馈核查）**：这两条原先声明成 `PrereqKind.CouncilOrganization` 与谓词
    ///    「秘社组织」。那个口径比的是秘社卡的 **`Organization`（组织名）**——而盛夏王廷（`MSJZ02`）与
    ///    凛冬王廷（`ZHMSJZ02`）的组织**都是「仙灵」**，卡文写的却是**牌名**。结果两条门禁永不命中：
    ///    减费静默不生效、死亡抓牌静默不触发，而旧结构用例恰好把这两个错误入口断言成了"正确契约"。
    ///    组织名口径保留原义（另有卡真按组织名写），具名秘社单独开 `CouncilName`。
    ///  · 第 5 问：「正面打出仙灵牌的费用减少2」＝`ContinuousCostMod{Amount=2, Filter="子类别:仙灵",
    ///    CostScope="打出", PerTurn=false}`——`PerTurn=false` 是"整回合、不限张数"，
    ///    `CostScope="打出"` 让它**不**串到"付费现身"那条通道（与 JC033 反向同款）；
    ///  · 第 7 问：「每当一个本方仙灵角色死亡时」用事件卡门禁而不是条件谓词：
    ///    `EventCardFilter = "子类别:仙灵;类别:角色"` ＋ `EventCardRelation = "本方"`（`TriggerRegistry`
    ///    在**收集阶段**用 `DeckSearchFilter` 判事件卡，未知字段 fail-closed）；
    ///    卡文没写"另一个"⇒ **不**设 `EventCardExcludeSelf`（自己死也触发，只是那时已经没得抓）。
    /// </summary>
    public static class JZ015_xianwangaobolong_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ015_xianwangaobolong", Build);

        private static void Build(PlayerCardData data)
        {
            var leader = KeywordEffects.Leader();
            leader.EffectId = "JZ015_K_Leader";
            data.EffectDataList.Add(leader);

            // 灵体（关键词本体由 DamageRules 消费，这里只负责"本卡具有这个关键字"）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ015_K_Spirit",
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
            });

            // ① 持续：秘社为盛夏王廷 ⇒ 正面打出仙灵牌费用 -2
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ015_1_SummerCourtFairyDiscount",
                CardText = "持续：若你的秘社为盛夏王廷，则你正面打出仙灵牌的费用减少2。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本卡控制者的秘社为盛夏王廷",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilName,        // 牌名，不是组织名（两张面的 Organization 都是「仙灵」）
                    Param = "盛夏王廷",
                },
                ContinuousEffect = "正面打出仙灵牌的费用 -2",
                ContinuousCostMod = new ContinuousCostModSpec
                {
                    Amount = 2,            // 正值＝减费
                    Filter = "子类别:仙灵",  // 只减仙灵牌
                    CostScope = "打出",      // 只作用于"正面打出"通道，不串到付费现身
                    PerTurn = false,         // 整回合、不限张数
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "秘社是**盛夏王廷**时，你正面打出的仙灵牌各少付 2 费（不限张数）；换秘社即失效。",
            });

            // ② 触发：秘社为凛冬王廷 ⇒ 本方仙灵角色死亡 → 抓一张牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ015_2_WinterCourtFairyDeathDraw",
                CardText = "触发：若你的秘社为凛冬王廷，则每当一个本方仙灵角色死亡时，抓一张牌。",
                Timing = EffectTiming.OnCardDied,
                Condition = new EffectCondition { Predicate = "本方秘社名称", Param = "凛冬王廷" },
                EventCardFilter = "子类别:仙灵;类别:角色",   // 事件卡＝死掉的那张必须是仙灵角色
                EventCardRelation = "本方",                  // 本方（不是对手的仙灵）
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1", "自己" } },
                },
                Duration = "瞬时",
                FaqNote = "秘社是**凛冬王廷**时，本方仙灵角色每死亡一个，你抓一张牌。",
            });
        }
    }
}
