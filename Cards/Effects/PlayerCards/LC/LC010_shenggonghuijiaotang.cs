using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC010 圣公会教堂 效果（附属 / 结附于地区，费用 3，`Defense = -1`）。
    /// 卡文：**结附于目标地区 持续：所有位于本地区的本方僧侣角色获得+1防御力。
    ///       行动，横置，横置一个本地区的本方僧侣角色：选择本地区的目标角色，移除该角色上的一个创伤标志。预测1。**
    ///
    /// 实现（**两个纯加小原语**）：
    ///  · 打出目标＝**地区**（`TargetRule.Make(TargetKind.Area)`）。
    ///  · 「所有位于本地区的本方僧侣角色 +1 防御」＝ **光环型持续**（`IsAura`）：
    ///    `AuraLocalZoneOnly = true`（"位于本地区"，比较 `ZoneDetailId`）
    ///    ＋ `AuraFilterSubCategory = "僧侣"`（**本批新增字段**；关键字筛选用不了，僧侣是子类别）
    ///    ＋ `ContinuousGrants{ Attribute:防御, 1 }`。
    ///    ⚠ 不开 `AuraIncludesSelf`：本卡是**地区附属**，不是角色，永不满足"僧侣角色"。
    ///  · 「横置一个**本地区的**本方僧侣角色」＝ **牌作代价**（`CardCostSpec`）：
    ///    `FromZone="本方正面角色"`（含地区附属角色）＋ `Filter="子类别:僧侣"` ＋ `UntappedOnly`
    ///    ＋ **`LocalZoneOnly = true`（本批新增字段）** —— 缺省的候选是"该控制者全部地区"，
    ///    卡文写死了"本地区"，必须收窄（否则会拿别的地区的僧侣当代价）。
    ///    `CostAction = Tap{"目标"}`（"横置"）；`Count=1`（"一个"）。
    ///  · 「移除该角色上的**一个**创伤标志」＝ `RemoveTrauma{"目标","1"}`（数量位＝1，不是"全部"）。
    ///  · 「预测1」＝ `Predict{"1"}`，与移除创伤同一段（卡文用句号分隔，非从属段 ⇒ 不标 `ThenDependent`）。
    /// </summary>
    public static class LC010_shenggonghuijiaotang_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC010_shenggonghuijiaotang", Build);

        private static void Build(PlayerCardData data)
        {
            // 打出目标＝地区（"结附于目标地区"）
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Area),
            };

            // 光环：本地区本方僧侣角色 +1 防御
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC010_2_AuraLocalFriendlyMonkDefense",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "所有位于本地区的本方僧侣角色获得 +1 防御力",
                IsAura = true,
                AuraLocalZoneOnly = true,
                AuraFilterSubCategory = "僧侣",
                AuraTargetsFaceUpAreaCharacters = true,
                AuraIncludesSelf = false,          // 附属不是角色，永不满足"僧侣角色"
                Duration = "常驻",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Attribute", Value = "防御", Amount = 1 },
                },
                CardText = "持续：所有位于本地区的本方僧侣角色获得+1防御力。",
                FaqNote = "只加本方、只加本地区、只加僧侣；敌方僧侣与其它子类别不受影响。",
            });

            // 行动，横置（自身），横置一个本地区本方僧侣：移除目标 1 个创伤，然后预测1
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC010_3_TapMonkRemoveTraumaPredict",
                ContinueWithoutLostTarget = true, // R22：独立预测不依赖创伤目标
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",     // 横置**本卡自身**（引擎按来源卡横置，附属同样适用）
                Cost = 0,                            // 卡文没有数字费用，代价是两次横置
                Forced = false,
                CardCost = new CardCostSpec
                {
                    FromZone = "本方正面角色",
                    HostSelf = false,                // 取来源控制者的场上角色，不是"本卡自身上封印的牌"
                    Count = 1,
                    Mandatory = true,
                    UntappedOnly = true,            // 已横置的僧侣不能当代价（同一张只能横一次）
                    Filter = "子类别:僧侣",
                    LocalZoneOnly = true,            // 「**本地区**的本方僧侣角色」
                    CostAction = new EffectAction
                    {
                        Verb = ActionVerb.Tap,
                        Args = new Array<string> { "目标" },
                    },
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    IsLocalZone = true,              // 「选择本地区的目标角色」
                    CanTargetSelf = true,            // 判据㉕：未写"其他/敌方" ⇒ 可含自身（此处自身是附属，无影响）
                },
                Actions = new Array<EffectAction>
                {
                    // 「一个创伤标志」——数量位写 1，**不是**"全部"（对照 LC019 的 RemoveTrauma{"目标"}）
                    new EffectAction { Verb = ActionVerb.RemoveTrauma, Args = new Array<string> { "目标", "1" } },
                    new EffectAction { Verb = ActionVerb.Predict, Args = new Array<string> { "1" } },
                },
                Duration = "瞬时",
                CardText = "行动，横置，横置一个本地区的本方僧侣角色：选择本地区的目标角色，移除该角色上的一个创伤标志。预测1。",
                FaqNote = "两次横置都是代价（本卡 ＋ 一个本地区本方僧侣，且该僧侣须未横置）；只移除 1 个创伤；随后预测1。",
            });
        }
    }
}
