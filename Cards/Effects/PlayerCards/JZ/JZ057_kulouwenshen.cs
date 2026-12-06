using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ057 骷髅纹身 效果（附属，`Cost = 1`）。
    /// 卡文：**结附于目标人类角色** 持续：受此结附的角色获得 +1防御力，且额外具有不死生物和骷髅类别。
    ///       行动1，横置，牺牲一个不死生物角色：将目标玩家牌库顶的两张牌置于其墓地。
    ///       若所牺牲的是骷髅角色，则你可以抓一张牌。
    ///
    /// ① 结附目标 ＝ 人类角色（**不限阵营**：卡文写"目标人类角色"，没有"本方"）
    ///   ⇒ `TargetKind.Character` + `CurrentSubCategory`/`Param="人类"`（与 JZ021 同一写法，
    ///   `Make` 的 param 必须再补一条 `CurrentSubCategory` 限制才生效）。
    ///
    /// ② 持续 ＝ `GrantToHost=true` 的三条授予（落点是**宿主**，不是纹身自己）：
    ///   `Attribute:防御 +1`、`SubCategory:不死生物`、`SubCategory:骷髅`。
    ///   ⚠ 两个类别要**各写一条** `EffectGrant`：写成一个 `"不死生物,骷髅"` 字符串在授予侧只按字面
    ///   加进类别集合，`HasSubCategory("骷髅")` 仍为 false（"额外具有 A 和 B" 是两个独立类别）。
    ///
    /// ③ 行动1，横置，牺牲一个不死生物：`AttachmentActivated` + `ActivateCondition="横置本角色"`（横置**本附属**）
    ///   ＋ `Cost=1` ＋ `SacrificeCost{SubCategories=["不死生物"]}` → 目标玩家 + `MillTopToGraveyard{"2","目标玩家"}`。
    ///
    /// ④ 「**若所牺牲的是骷髅角色，则你可以抓一张牌**」＝动作级条件 + 可选动作：
    ///   `Draw{"1"}` ＋ `RequirePredicate="所牺牲角色具有类别"` ＋ `RequireParam="骷髅"` ＋ `Optional=true`。
    ///   条件检查本条发动的牺牲代价快照。
    /// </summary>
    public static class JZ057_kulouwenshen_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ057_kulouwenshen", Build);

        private static void Build(PlayerCardData data)
        {
            // 结附目标＝人类角色（不限阵营）
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character, TargetRestriction.CurrentSubCategory, "人类"),
            };

            // 持续：宿主 +1 防御力，且额外具有不死生物与骷髅类别
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ057_1_GrantDefenseAndUndeadSkull",
                CardText = "持续：受此结附的角色获得 +1防御力，且额外具有不死生物和骷髅类别。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "+1防御力，且额外具有不死生物和骷髅类别",
                Duration = "常驻",
                GrantToHost = true,
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Attribute", Value = "防御", Amount = 1 },
                    new EffectGrant { Kind = "SubCategory", Value = "不死生物", Amount = 1 },
                    new EffectGrant { Kind = "SubCategory", Value = "骷髅", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                FaqNote = "授予落在**宿主**身上：防御 +1、类别追加「不死生物」「骷髅」（两个独立类别，不是一条复合词）。",
            });

            // 行动1，横置，牺牲一个不死生物角色：目标玩家牌库顶两张 → 其墓地
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ057_2_SacrificeUndeadMillTwo",
                CardText = "行动1，横置，牺牲一个不死生物角色：将目标玩家牌库顶的两张牌置于其墓地。",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",     // "横置"＝横置本附属自身
                Cost = 1,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                SacrificeCost = new SacrificeCostSpec
                {
                    SubCategories = new Array<string> { "不死生物" },   // "牺牲**一个不死生物角色**"
                    ExcludeSource = false,
                    AllowCovert = false,                                 // 未写"暗藏者" ⇒ 不可牺牲暗藏者
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Player,
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MillTopToGraveyard,
                        Args = new Array<string> { "2", "目标玩家" },
                    },
                    // ④ 「若所牺牲的是骷髅角色，则**你可以**抓一张牌」：动作级条件 + 可选（"可以"⇒ 由玩家决定）。
                    new EffectAction
                    {
                        Verb = ActionVerb.Draw,
                        Args = new Array<string> { "1" },
                        Optional = true,
                        RequirePredicate = "所牺牲角色具有类别",
                        RequireParam = "骷髅",
                    },
                },
                Duration = "瞬时",
                FaqNote = "代价＝横置本纹身、支付 1、牺牲一个不死生物角色；收益＝指定玩家磨两张；" +
                          "若牺牲的那个是骷髅角色，还可以再抓一张（是否抓由你决定）。",
            });
        }
    }
}
