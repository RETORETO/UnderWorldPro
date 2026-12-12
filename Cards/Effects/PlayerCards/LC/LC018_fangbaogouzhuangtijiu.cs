using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC018 防暴构装体，九 效果（角色，费用 5，战力 3，防 2，`IsUnique = true`）。
    /// 卡文：**【帷幕守望】秘社限定 唯一 持续：若其上结附有武器，则防暴构装体，九获得创伤3。
    ///       死亡触发：若你的资产区具有【心心】，则对本地区的所有角色造成1点伤害。**
    ///
    /// 逐条：
    ///  · 「【帷幕守望】秘社限定」「唯一」＝ **构筑限制，不是效果**（`IsUnique` 已在 .tres 上；
    ///    秘社限定由.tres的RequiredCouncilOrganization声明，构筑提示和权威校验共用CardCouncilRestriction）。
    ///  · 「若其上结附有武器，则获得创伤3」＝ 持续效果 **布尔开关**：
    ///    `PrereqSpec{ Kind = HasAttachedSub, Param = "武器", Amount = 1 }`（**本次新增的 PrereqKind**）
    ///    ＋ `ContinuousGrants{ Attribute:创伤, 3 }`。
    ///    ⚠ 与 LC030 的 `ScaleExpr` 分工：LC030 是"每个武器 ×1"（**线性**），本条是"有武器就 +3"（**布尔**，
    ///    多个武器**不叠加**）—— 卡文写的是"若…则…获得创伤3"，不是"每有一个"。
    ///  · 「死亡触发：若你的资产区具有【心心】…」＝ `OnCardDied` ＋ `EventCardMustBeSelf = true`
    ///    （"死亡触发"＝**本卡自己死**，项目硬规则）＋ `Condition{Predicate="DomainLoyaltyAtLeast", Param="心,2"}`
    ///    （【心心】＝心灵领域忠诚 ≥ 2）；动作＝本地区**所有**角色 1 点伤害（`MassMode.AllInArea`）。
    ///    ⚠ 条件必须写在 `Condition`（收集阶段判）：写成 `TargetSpec` 的筛选会在结算时重判，
    ///    被 `ElseBranch` 吞掉（项目已踩过的坑）。
    /// </summary>
    public static class LC018_fangbaogouzhuangtijiu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC018_fangbaogouzhuangtijiu", Build);

        private static void Build(PlayerCardData data)
        {
            // 持续：若其上结附有武器 ⇒ 获得创伤3（布尔开关，不随武器数量叠加）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC018_2_Trauma3WhileWeaponAttached",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "其上结附有武器",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.HasAttachedSub,
                    Param = "武器",
                    Amount = 1,
                },
                ContinuousEffect = "若其上结附有武器，则防暴构装体，九获得创伤3",
                Duration = "常驻",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Attribute", Value = "创伤", Amount = 3 },
                },
                CardText = "持续：若其上结附有武器，则防暴构装体，九获得创伤3。",
                FaqNote = "武器附属数量为 0 时无创伤；只要有 1 个及以上武器附属即 +3（不叠加）。",
            });

            // 死亡触发：若资产区具有【心心】（心灵忠诚≥2）⇒ 本地区所有角色 1 点伤害
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC018_3_DiedDealDamageAllLocal",
                Timing = EffectTiming.OnCardDied,
                EventCardMustBeSelf = true,          // "死亡触发"＝本卡自己死
                Forced = false,
                Condition = new EffectCondition
                {
                    Predicate = "DomainLoyaltyAtLeast",
                    PredicateAtTriggerOnly = true,
                    Param = "心,2",                  // 【心心】＝心灵领域 ≥ 2
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = false,
                    IsLocalZone = true,
                    CanTargetSelf = true,
                    MassMode = MassMode.AllInArea,   // 群体：本地区内所有角色（含本方与敌方）
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.DealDamage, Args = new Array<string> { "1" } },
                },
                Duration = "瞬时",
                CardText = "死亡触发：若你的资产区具有【心心】，则对本地区的所有角色造成1点伤害。",
                FaqNote = "含本方与敌方角色（卡文未限定归属）；本卡此时已进墓地，伤害范围按死亡时所在地区。",
            });
        }
    }
}
