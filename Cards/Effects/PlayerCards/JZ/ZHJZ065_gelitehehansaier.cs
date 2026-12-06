using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// ZHJZ065 葛丽特和汉塞尔（**转变面**，`Category` 角色，子类别【梦魇】；印刷 `Defense = 0`）。
    /// 卡文两行：
    ///  ① **持续：其防御力等于葛丽特和汉塞尔上封印着的牌的数量。**
    ///  ② **准备步骤强制触发：对本地区的所有非灵体角色造成1点创伤。**
    ///
    /// **为什么这个文件必须存在**：`CardIndexBuilder.Build()` 把 `ZH…` 前缀当作"同一张卡的转变面投影"
    /// 跳过（否则卡索引会把一张卡数成两张），因此 `ZHJZ065` 从来不进卡索引、也从不走
    /// `CardEffectFactory.EnsureEffects` ⇒ 它的 `EffectDataList` 是**空的**。
    /// 于是"转过去"之后新面的持续/触发效果一条都不存在（实测：防御力仍是 0，当场满足 0 ≥ 0 的死亡判据而暴毙）。
    /// 补法是双管：本文件注册构建器 ＋ `CardTemplateLookup.LoadByPath` 加载模板时补做 `EnsureEffects`
    /// （见该方法的注释；`EnsureEffects` 自带幂等守卫）。
    ///
    /// ①的落地方式＝`StaticKind.DefenseSetByDynamic`（`Param` ＝取值表达式 `计数:封印牌:自身`）。
    ///   不能写成 `EffectGrant{Kind="Attribute",Value="防御",Amount=N}`：那个通道是**±N 修正**且 `Amount`
    ///   只有常量——既表达不了"**等于**"（替换基准），也表达不了"封印牌数每时每刻在变"。
    ///   求值结果写 `CardInstance.DynamicDefenseOverride`，由 `RebuildAttributeFields` 优先采用
    ///   ⇒ 已授予的「防御」属性与「防御力标志」仍照常在其上叠加（与 XQ007 圣水"成为1"同一口径）。
    ///
    /// ②的落地方式＝`Timing = OnTurnStarted`（卡文的"准备步骤"就是回合开始时广播，全卡库同一约定）
    ///   ＋ `MassMode.AllInArea`（本地区所有符合条件的卡，不选单目标）
    ///   ＋ `NotHasKeyword{Param="灵体"}`（"非灵体"按当前有效关键词判，被别的效果授予【灵体】
    ///     的角色会因此躲开）。
    /// </summary>
    public static class ZHJZ065_gelitehehansaier_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("ZHJZ065_gelitehehansaier", Build);

        private static void Build(PlayerCardData data)
        {
            // ---- ① 持续：防御力等于其上封印牌数 ----
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "ZHJZ065_1_DefenseEqualsSealedCount",
                CardText = "持续：其防御力等于葛丽特和汉塞尔上封印着的牌的数量。",
                Timing = EffectTiming.Static,
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect
                    {
                        Kind = StaticKind.DefenseSetByDynamic,
                        Param = "计数:封印牌:自身",
                    },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "瞬时",
                FaqNote = "封印牌数为 0 时防御力就是 0（不是\"无防御\"）——这张卡正是靠\"被封印的牌\"活着，" +
                          "任一次封印被解掉都可能当场判死。",
            });

            // ---- ② 准备步骤强制触发：本地区所有非灵体角色各受 1 点创伤 ----
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "ZHJZ065_2_PrepareTraumaNonSpirit",
                CardText = "准备步骤强制触发：对本地区的所有非灵体角色造成1点创伤。",
                Timing = EffectTiming.OnTurnStarted,
                Forced = true,                                  // 卡文"**强制**触发"
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    CanTargetSelf = true,
                    MassMode = MassMode.AllInArea,              // "所有…角色"＝群体，不选单目标
                    NeedsSelection = false,
                    Restrictions = new Array<TargetRestriction>
                    {
                        TargetRestriction.NotHasKeyword,   // "非灵体"（当前有效关键词）
                    },
                    Param = "灵体",
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.DealDamage,
                        Args = new Array<string> { "1", "创伤" },   // 第二参数"创伤"⇒ isTrauma
                    },
                },
                Duration = "瞬时",
                FaqNote = "造成的是**创伤**不是伤害（「防止伤害」拦不住）；卡文没写\"其他\"⇒ 自身（非灵体）也在范围内。",
            });
        }
    }
}
