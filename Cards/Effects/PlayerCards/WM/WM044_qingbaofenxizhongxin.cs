using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM044 情报分析中心（附属 / 机构 / 费用 1 / 国家机构 / `Defense = -1`）。
    ///
    /// 卡文：
    ///   结附于本方秘社
    ///   持续：所有暗藏者获得迟缓。
    ///   触发：当你赢得隐秘对抗时，检视目标暗藏者或秘密计划。
    ///   进场触发：若本方秘社为哨兵，在目标暗藏者上放置一个锁定标志。
    ///
    /// 落地：
    ///  · ①「结附于本方秘社」＝**打出目标规则** `TargetRules = Council + Friendly`
    ///    （`.tres` 不含 TargetRules，空表 ⇒ 整张卡打不出，JC034 踩过）；
    ///  · ④「进场触发：若本方秘社为**哨兵**」：
    ///    - 「本方秘社为哨兵」⇒ 结算门禁谓词 **`秘社是`**（`Param`＝秘社**卡名**）。
    ///      ⚠ 不能用 `秘社组织`：哨兵（MSJC014）与公安安全委员会（MSWM02）的组织都是「国家机构」，
    ///      按组织判会把另一张秘社也算成哨兵；
    ///    - 「目标**暗藏者**」⇒ `TargetKind.Covert`（不含正面角色）；「放置一个锁定标志」＝
    ///      `PlaceCounter{"锁定标志","1","目标"}`（走 `CardManager.AddCounter`，会广播 `OnMarkerPlaced`）。
    ///  · ② 迟缓光环只授予暗藏者。潜伏和闪烁的正面转背面路径在光环重算后消费迟缓。
    ///  · ③ 复用 `CovertOrFaceDownSecretPlan` 校验暗藏者和背面的秘社计划。
    /// </summary>
    public static class WM044_qingbaofenxizhongxin_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM044_qingbaofenxizhongxin", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 结附于本方秘社（缺这一行整张卡打不出）
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM044_2_AllCovertSlow",
                CardText = "持续：所有暗藏者获得迟缓。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                IsAura = true,
                AuraRelation = "双方",
                AuraCovertOnly = true,
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = SlowKeywordRule.Keyword, Amount = 1 },
                },
            });

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM044_3_WinInspectCovertOrPlan",
                CardText = "触发：当你赢得隐秘对抗时，检视目标暗藏者或秘密计划。",
                Timing = EffectTiming.OnSecretDuelWon,
                Scope = ZoneScope.AttachTarget,
                Condition = new EffectCondition { Predicate = "WinnerIsSelf" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Covert,
                    KindAlt = TargetKind.Attachment,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.CovertOrFaceDownSecretPlan },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Inspect, Args = new Array<string> { "目标" } },
                },
            });

            // ④ 进场触发：若本方秘社为哨兵，在目标暗藏者上放置一个锁定标志
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM044_4_LockCovertIfSentinel",
                CardText = "进场触发：若本方秘社为哨兵，在目标暗藏者上放置一个锁定标志。",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,                       // 卡文无"强制"；走触发排序窗
                Condition = new EffectCondition
                {
                    Predicate = "秘社是",              // 参数＝秘社**卡名**（不是组织）
                    Param = "哨兵",
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Covert,         // 「目标暗藏者」
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "锁定标志", "1", "目标" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "只有本方秘社**卡名**为「哨兵」时才触发（公安安全委员会组织同为「国家机构」，不算）；"
                        + "目标只能是场上**暗藏者**，正面角色不能选。",
            });
        }
    }
}
