using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.LC
{
    /// <summary>
    /// LC026 莫洛托夫鸡尾酒 效果（附属 / 装备·武器，费用 1，`Defense = -1`）。
    /// 卡文：**结附于目标本方人类角色 行动1，牺牲莫洛托夫鸡尾酒：横置受此结附的角色，
    ///       然后对本地区的目标角色造成1点创伤。 墓地行动1，横置一个名为无知路人的本方角色：
    ///       将莫洛托夫鸡尾酒从本方墓地移回你的手中。**
    ///
    /// 本批实现两条：
    ///  · 第 1 条（**零新原语**）：
    ///    「行动1，牺牲莫洛托夫鸡尾酒」＝ `AttachmentActivated` ＋ `ActivateWindow="行动"` ＋ `Cost=1`
    ///    ＋ `ActivateCondition="牺牲本卡"`（代价在入堆叠前支付；牺牲＝死亡，照常触发死亡时机）。
    ///    「横置受此结附的角色」＝ `Tap{"结附宿主"}`（`ResolveHostSubject` 支持"结附宿主"）。
    ///    「**然后**对本地区的目标角色造成1点创伤」＝ `DealDamage{"1","创伤"}` ＋ `ThenDependent = true`
    ///    （卡文有"然后"⇒ 从属段：前段没落地就不做后段）。
    ///  · 第 2 条「**墓地行动**」（2026-11-07 新增通道）：
    ///    `Scope = ZoneScope.Graveyard` ＋ 同一套激活时机 ⇒ 来源卡**在墓地**时生效。
    ///    权威侧不用改（`EffectEngine.ActivateAbility` 第 0.8 步的 `IsEffectActiveInZone` 已认 `Graveyard`），
    ///    候选枚举与双击入口由本批新增的 `ActivateEligibility.HasGraveyardScopedActivation` 接线。
    ///    「横置一个名为无知路人的本方角色」＝ `CardCostSpec{FromZone="本方正面角色", Filter="名称:无知路人",
    ///    UntappedOnly, CostAction=Tap{"目标"}}`（候选本就按**来源控制者**的区域桶收，天然"本方"）。
    ///    「将本卡从本方墓地移回你的手中」＝ `MoveToZone{"自身","手牌"}`。
    ///    ⚠ 不加 `LocalZoneOnly`：来源卡在墓地时 `ZoneDetailId` 为空，一旦限定本地区会恒无候选。
    /// </summary>
    public static class LC026_moluotuofujiweijiu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("LC026_moluotuofujiweijiu", Build);

        private static void Build(PlayerCardData data)
        {
            // 打出目标＝本方人类角色（"结附于目标本方人类角色"）
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character, TargetRestriction.Friendly, "人类"),
            };
            // 结附目标的子类别筛选（"人类"）——`TargetRule.Make` 的 param 需配合 `CurrentSubCategory`
            data.TargetRules[0].Restrictions.Add(TargetRestriction.CurrentSubCategory);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC026_2_TapHostThenTrauma",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "行动",
                ActivateCondition = "牺牲本卡",      // "牺牲莫洛托夫鸡尾酒"＝本卡自己
                Cost = 1,                            // "行动**1**"
                Forced = false,
                CardText = "行动1，牺牲莫洛托夫鸡尾酒：横置受此结附的角色，然后对本地区的目标角色造成1点创伤。",
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    IsLocalZone = true,              // "对**本地区**的目标角色"
                    CanTargetSelf = true,            // 判据㉕：未写"其他/敌方"
                },
                Actions = new Array<EffectAction>
                {
                    // "横置**受此结附的角色**"＝宿主（不是本卡自己）
                    new EffectAction { Verb = ActionVerb.Tap, Args = new Array<string> { "结附宿主" } },
                    // 卡文有"然后"⇒ 从属段
                    new EffectAction
                    {
                        Verb = ActionVerb.DealDamage,
                        Args = new Array<string> { "1", "创伤" },
                        ThenDependent = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "牺牲本卡是代价（会进墓地、照常触发死亡时机）；横置的是**宿主**；1 点**创伤**（不是伤害）。",
            });

            // 墓地行动1，横置一个名为无知路人的本方角色：将本卡从本方墓地移回手中
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "LC026_3_GraveyardActionReturnToHand",
                Timing = EffectTiming.AttachmentActivated,
                Scope = ZoneScope.Graveyard,         // 「**墓地**行动」：来源卡在墓地时生效
                ActivateWindow = "行动",
                Cost = 1,                            // "行动**1**"
                Forced = false,
                CardCost = new CardCostSpec
                {
                    FromZone = "本方正面角色",
                    HostSelf = false,
                    Count = 1,
                    Mandatory = true,
                    UntappedOnly = true,             // 已横置的角色不能当代价
                    Filter = "名称:无知路人",         // 「名为**无知路人**的」＝精确卡名（`卡名:` 才是包含）
                    CostAction = new EffectAction
                    {
                        Verb = ActionVerb.Tap,
                        Args = new Array<string> { "目标" },
                    },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        RequireSourceVersionUnchanged = true,
                        Args = new Array<string> { "自身", "手牌", "正面", "", "", "锁定墓地对象" },
                    },
                },
                Duration = "瞬时",
                CardText = "墓地行动1，横置一个名为无知路人的本方角色：将莫洛托夫鸡尾酒从本方墓地移回你的手中。",
                FaqNote = "与「从墓地打出」不同：这是**在墓地里发动激活能力**（Scope=Graveyard），不经过 PlayCard。"
                        + "代价是横置一个**未横置**、卡名精确为「无知路人」的本方角色。",
            });
        }
    }
}
