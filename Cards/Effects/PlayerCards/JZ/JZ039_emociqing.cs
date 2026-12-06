using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ039 恶魔刺青 效果（附属 / 纹身，费用 2，颜色 8，组织 鸣钟教派，`Defense = -1`）。
    /// 卡文：**结附于目标人类角色 持续：受此结附的角色获得［黑刀］和杀伤1，且额外具有恶魔类别。
    ///       行动1，横置，牺牲一个恶魔角色：目标敌方玩家牺牲一个角色。**
    ///
    /// 实现（**零新原语**，三处都照既有通道）：
    ///  · 「结附于目标**人类**角色」＝`TargetRule.Make(Character)` ＋ `CurrentSubCategory="人类"`（与 LC025 同款）；
    ///  · 「持续：受此结附的角色获得…」＝`Timing=Continuous` ＋ `Scope=AttachTarget` ＋ **`GrantToHost=true`**
    ///    （授予落点＝宿主而不是本附属自己）。四条授予各自的通道：
    ///      - ［黑刀］**两条都要写**：`Icon:黑刀`（存在性/展示，`HasIcon`）＋ `Attribute:战斗 +1`（数值，
    ///        只写 Icon 不改战力——LC025 的原注释记过这条）；
    ///      - 杀伤1 ＝ `Attribute:杀伤 1`（与 `KeywordEffects.Kill()` 同一口径，参与战斗获胜时可分配伤害 +1）；
    ///      - 「额外具有恶魔**类别**」＝ `SubCategory:"恶魔"`（**不是** Keyword、也不是 Icon）。
    ///  · 「行动1，横置，牺牲一个恶魔角色：目标敌方玩家牺牲一个角色」＝`AttachmentActivated`
    ///    ＋ `ActivateWindow="行动"` ＋ `Cost=1`（"行动**1**"）
    ///    ＋ `ActivateCondition="横置本角色"`（"横置"＝横置**本附属自身**，本作惯例写法）
    ///    ＋ `SacrificeCost{SubCategories=["恶魔"], ExcludeSource=false, AllowCovert=false}`：
    ///      卡文未写"另一个"⇒ 可牺牲来源自身（用户 2026-09 口径）；未写"暗藏者"⇒ 不可牺牲暗藏者。
    ///    动作＝`SacrificeChoice{"角色","目标玩家","任意"}`：由**被指定的那位玩家自己**选牺牲哪个角色
    ///    （口径 A11/A12，与 JZ054 同款）；他没有角色时什么都不付出（效果不报错）。
    /// </summary>
    public static class JZ039_emociqing_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ039_emociqing", Build);

        private static void Build(PlayerCardData data)
        {
            // 打出目标＝人类角色（"结附于目标人类角色"）
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character, TargetRestriction.CurrentSubCategory, "人类"),
            };

            // 持续：受此结附的角色获得［黑刀］和杀伤1，且额外具有恶魔类别
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ039_1_GrantToHost",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,          // 附属：结附于角色时生效
                ContinuousPrereq = "常驻",
                ContinuousEffect = "受此结附的角色获得［黑刀］和杀伤1，且额外具有恶魔类别",
                Duration = "常驻",
                GrantToHost = true,                      // 授予落点＝宿主（被结附的那个角色）
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑刀", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "战斗", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "杀伤", Amount = 1 },
                    new EffectGrant { Kind = "SubCategory", Value = "恶魔", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                CardText = "持续：受此结附的角色获得［黑刀］和杀伤1，且额外具有恶魔类别。",
                FaqNote = "［黑刀］＝+1 战力（Icon 与 Attribute 两条都要授予，缺一条会出现"
                        + "“图标在、战力没加”）；杀伤1 是战斗获胜时可分配伤害 +1；「恶魔」是**类别**不是关键词。",
            });

            // 行动1，横置，牺牲一个恶魔角色：目标敌方玩家牺牲一个角色
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ039_2_SacrificeDemonThenEnemySacrifices",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",          // "横置"＝横置本附属自身
                Cost = 1,                                 // "行动**1**"
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                SacrificeCost = new SacrificeCostSpec
                {
                    SubCategories = new Array<string> { "恶魔" },   // "牺牲一个**恶魔**角色"
                    ExcludeSource = false,                          // 卡文未写"另一个"⇒ 可牺牲自身
                    AllowCovert = false,                            // 未写"暗藏者"⇒ 不可牺牲暗藏者
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Player,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Enemy },   // "目标**敌方**玩家"
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.SacrificeChoice,
                        // [种类, 谁, 地区]
                        Args = new Array<string> { "角色", "目标玩家", "任意" },
                    },
                },
                Duration = "瞬时",
                CardText = "行动1，横置，牺牲一个恶魔角色：目标敌方玩家牺牲一个角色。",
                FaqNote = "牺牲恶魔角色是**代价**（入堆叠前付清，牺牲＝死亡、照常触发死亡时机）；"
                        + "对手牺牲哪个角色由**对手自己**选，他没有角色时什么都不付出。",
            });
        }
    }
}
