using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ025 监控探头 效果（附属卡，设施，国家机构，费用 2）。
    /// 卡文：**结附于目标地区　持续：只要监控探头未横置，
    ///       玩家向其所结附的地区进行秘密派遣所需的费用额外增加1。**
    ///
    /// 实现（一条持续规则，零新动词）：
    ///  · 「结附于目标地区」＝ `TargetRules = [TargetRule.Make(TargetKind.Area)]`（与 XQ042 幻华同款）。
    ///    🔴【2026-11-10·C1】**这条必须显式声明，否则是死牌**：`PlayerCardData.GetRequiresTarget()` 对附属
    ///    恒返回 true，而 `CardManager.IsLegalPlayTarget` 在 `TargetRules` 为空时"逐条匹配"必然为 false
    ///    ⇒ 手里永远拖不出去（`GetAllowedTargets()` 也拿不到 `Area`，连选地区窗都不会弹）。
    ///  · 「持续：只要未横置 ⇒ 向**其所结附的地区**秘密派遣 +1」＝ `Timing = Continuous`
    ///    ＋ `PrereqSpec{SelfUntapped}`（"只要未横置"实时重判：横置即失效、重置即恢复）
    ///    ＋ `StaticEffects{DeployCovertCostPlus, Param="1"}`（本批新增的登记表类规则）。
    ///    ⚠ **必须 `Continuous` 不能写 `Static`**：`SetStaticRuleRegistrations` 只在 Continuous 分支被调用，
    ///    写 Static 只会 `AddStaticFlag`、登记表恒空 ⇒ 加价静默失效（XQ001/XQ006 踩过同一个坑）。
    ///
    /// 费用口径唯一出口＝`EffectEngine.DeployCovertExtraCost(playerId, areaUid)`：
    /// 权威扣费在 `TurnManager.DeployCovert`，查询按来源卡**当前** `ZoneDetailId`（＝所结附的地区）实时匹配。
    /// 卡文写"**玩家**向…"⇒ 对**所有玩家**生效，不限敌我。
    /// </summary>
    public static class XQ025_jiankongtantou_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ025_jiankongtantou", Build);

        private static void Build(PlayerCardData data)
        {
            // 【C1】打出目标＝地区（结附地区 ⇒ `AttachedTo == null`，`ZoneDetailId`＝该地区，加价按它匹配）。
            data.TargetRules = new Godot.Collections.Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Area),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ025_1_DeployCovertCostPlusWhileUntapped",
                Timing = EffectTiming.Continuous,          // ⚠ 登记表类规则必须 Continuous
                Scope = ZoneScope.AttachTarget,            // 附属：结附生效
                ContinuousPrereq = "只要监控探头未横置",
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.SelfUntapped },
                ContinuousEffect = "玩家向其所结附的地区秘密派遣的费用额外增加 1",
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.DeployCovertCostPlus, Param = "1" },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                CardText = "持续：只要监控探头未横置，玩家向其所结附的地区进行秘密派遣所需的费用额外增加1。",
                FaqNote = "对双方玩家都生效；只加「秘密派遣」这一种行动的费用，「打出/现身」不受影响；" +
                          "横置期间加价自动失效，重置后自动恢复。",
            });
        }
    }
}
