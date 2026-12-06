using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM095 午夜电台（附属 / 设施·媒体 / 费用 1）。
    ///
    /// 卡文：**传闻　结附于本方秘社
    ///        持续：所有你拥有的梦境、梦魇和幽灵牌获得传闻。**
    ///
    /// 落地要点：
    ///  · 「结附于本方秘社」＝**打出目标规则**（`data.TargetRules`）。`CardManager.IsLegalPlayTarget`
    ///    逐条裁决 `TargetRules`，**空表＝任何目标都不合法**（JC034 实测踩坑：缺这行整张卡打不出）；
    ///  · 「传闻」＝持续授予关键词（先例 CQ032），**不要**再塞一份 `KeywordEffects.Famous()`：
    ///    触发模板由 `TriggerRegistry.CollectInherentKeywordTriggers` 按关键词合成，卡侧重复会触发两次；
    ///  · 生效区：本卡是附属且**常驻结附在秘社上**，故用 `Scope = AttachTarget`（与 JC121 的灵体同款）。
    ///
    /// ② 「所有你拥有的梦境、梦魇和幽灵牌获得传闻」＝**跨卡授予**（2026-11-30 接入）：
    ///    `GrantLegendToOwnedSubCategories = "梦境,梦魇,幽灵"`。
    ///    授予对象是"**你拥有的牌**"（`OwnerId` 判，不是控制者），且**不限区**
    ///    （手牌 / 牌库 / 墓地 / 场上都算 —— 卡文没有分区）。
    ///    判定与消费点都收口在 `FamousKeywordRule.HasEffectiveFamous`：
    ///     · `EffectEngine.HasGrantedLegend`（本声明的唯一查询）；
    ///     · WM098 枯井的「传闻牌」筛选与触发收集通道共用同一个答案。
    ///    ⚠ 不要退化成 `IsAura` 光环：光环只枚举**场上**卡，卡文要的是"牌"（含手牌/牌库/墓地）。
    /// </summary>
    public static class WM095_wuyediantai_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM095_wuyediantai", Build);

        private static void Build(PlayerCardData data)
        {
            // 打出目标：本方秘社（「结附于本方秘社」）
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            // ① 传闻（本卡自身的关键词；无条件）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM095_1_Famous",
                CardText = "传闻",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,     // 常驻结附在秘社上
                ContinuousPrereq = "常驻",
                ContinuousEffect = "传闻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = FamousKeywordRule.Keyword, Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本卡被从手牌或牌库置入墓地时，把它封印在目标角色上（触发模板由关键词合成）。",
            });

            // ② 持续：所有你拥有的梦境、梦魇和幽灵牌获得传闻
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM095_2_GrantFamousToOwnedSubCategories",
                CardText = "持续：所有你拥有的梦境、梦魇和幽灵牌获得传闻。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,     // 结附在秘社上期间常驻生效
                ContinuousPrereq = "常驻",
                ContinuousEffect = "所有你拥有的梦境／梦魇／幽灵牌获得【传闻】",
                // 值＝子类别清单（`,` 分隔）。判定见 `EffectEngine.HasGrantedLegend`：
                // 只认 `card.OwnerId == 本卡控制者`（「你**拥有**的牌」），不限区。
                GrantLegendToOwnedSubCategories = "梦境,梦魇,幽灵",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "「拥有」＝牌的主人（OwnerId），被对手夺控的己方牌仍算；"
                        + "被授予的传闻与卡面印制的传闻走同一个判定（`FamousKeywordRule.HasEffectiveFamous`），"
                        + "因此既能触发传闻能力，也会被枯井那类「传闻牌」筛选命中。",
            });
        }
    }
}
