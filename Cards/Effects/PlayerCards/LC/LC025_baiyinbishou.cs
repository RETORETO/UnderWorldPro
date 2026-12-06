using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC025 白银匕首 效果（附属 / 装备·武器，费用 2，`Defense = -1`）。
    /// 卡文：**结附于目标人类角色 持续：受此结附的角色获得［黑刀］和创伤1。**
    ///
    /// 实现（**零新原语**，照 JC019 镇魔枪的"授予宿主"通道）：
    ///  · 打出目标＝**人类角色**（`TargetRule.Make(TargetKind.Character)` ＋ `CurrentSubCategory="人类"`）；
    ///  · 持续授予落点＝**宿主**（`GrantToHost = true`；`Scope = AttachTarget` 表示"结附于角色时生效"）；
    ///  · ［黑刀］**两条通道都写**：`Icon:黑刀`（存在性/展示，`HasIcon`）＋ `Attribute:战斗`（数值，黑刀＝+1 战力）
    ///    —— 只写 `Icon` 不改战力（JC019 原注释）。
    ///  · 创伤1 走**属性通道** `Attribute:创伤`（与 `KeywordEffects.Trauma()` 同一口径），
    ///    因此宿主在战斗对抗获胜时能正常使用"+N 创伤转换"（`CombatManager.TraumaCapacity`）。
    /// </summary>
    public static class LC025_baiyinbishou_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC025_baiyinbishou", Build);

        private static void Build(PlayerCardData data)
        {
            // 打出目标＝人类角色（"结附于目标人类角色"）
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character, TargetRestriction.CurrentSubCategory, "人类"),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC025_2_GrantBlackBladeAndTrauma",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,          // 附属：结附于角色时生效
                ContinuousPrereq = "常驻",
                ContinuousEffect = "受此结附的角色获得［黑刀］和创伤1",
                Duration = "常驻",
                GrantToHost = true,                      // 授予落点＝宿主（结附的角色）
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑刀", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "战斗", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "创伤", Amount = 1 },
                },
                CardText = "持续：受此结附的角色获得［黑刀］和创伤1。",
                FaqNote = "黑刀＝+1 战力；创伤1 是「参与战斗获胜时可把 1 点伤害转为创伤」的能力，与 LC 伤害/创伤分配窗口联动。",
            });
        }
    }
}
