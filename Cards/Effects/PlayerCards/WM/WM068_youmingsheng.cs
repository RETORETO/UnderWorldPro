using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM068 幽明生（角色 / 人类·法师·宿主·阴 / 费用 3 / 防御 1 / 梦境行者 / 副名“玉中窥鬼神”）。
    ///
    /// 卡文：**触发：每当有卡牌被封印在幽明生上时，在本地区放置一个本方势力标志。该能力每回合至多发动三次。
    ///        持续：若位于黄昏地区，或本地区有梦境，或其上封印有卡牌，幽明生获得灵体和机动。**
    ///
    /// 本批落地：① 封印触发放势力标志（含"每回合至多三次"）。
    ///
    /// 落地要点（这条差点写成"任何角色被封印都触发"）：
    ///  · 时机是 `OnSealed`，而该时机的 `SourceCard` 是**被封印的那张牌**、不是**宿主**。
    ///    自身语义门禁按 `card == ctx.SourceCard` 判 ⇒ 写在幽明生身上的效果**永远收集不到**
    ///    （`SourceCard` 是别人）。
    ///  · 因此用**本批新增**的 `SealedHostIsSelf = true`：收集侧放行自身语义，并按
    ///    `ctx.SealedHost == card`（引用相等）精确收紧。**不能**用 `SealedHostKind = Character`——
    ///    那只筛宿主种类，会把"别的角色被封印"也算进来，白送势力标志。
    ///  · 「每回合至多发动**三**次」＝`MaxUsesPerTurn = 3`（重置步骤清零；按 `EffectId` 计数）。
    ///  · 「在**本地区**放置」＝`PlaceToken` 缺省落点（来源卡当前所在地区），不写 `Args[3]`。
    ///  · 卡文无「强制」⇒ `Forced = false`（可选结算，与 WM058 同口径）。
    ///
    /// ⛔ ② 已落地（2026-11-28·D14）：三个条件**或**起来＝`PrereqSpec.AnyOf`
    ///    （`AreaHasSubCategory{"黄昏"}` ＋ 本轮新增的 `LocalAreaHasSubCategoryCard{"梦境"}`、
    ///    `SelfHasSealedCards`）。「黄昏地区」判的是**地区子类别**，TK002 授予的黄昏同样成立。
    /// </summary>
    public static class WM068_youmingsheng_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM068_youmingsheng", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 每当有卡牌被封印在幽明生上时：本地区放一个本方势力标志（每回合至多 3 次）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM068_1_SealedOnSelfPlaceMark",
                CardText = "触发：每当有卡牌被封印在幽明生上时，在本地区放置一个本方势力标志。该能力每回合至多发动三次。",
                Timing = EffectTiming.OnSealed,
                Scope = ZoneScope.AreaZone,
                SealedHostIsSelf = true,        // 宿主必须是**这张卡**（不是"任意角色"）
                Forced = false,                 // 卡文无「强制」⇒ 可选结算
                MaxUsesPerTurn = 3,
                CountTriggerUseOnPush = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceToken,
                        Args = new Array<string> { "势力标志", "1" },   // 落点缺省＝来源卡所在地区
                    },
                },
                Duration = "瞬时",
                FaqNote = "只认“封印在幽明生**自己**身上”的事件（同名的第二张不算）；缺省落点＝幽明生当前所在地区。"
                        + "每回合第 4 次起不再收集（计数在重置步骤清零）。",
            });
            // ② 持续：位于黄昏地区／本地区有梦境／其上封印有卡牌（**任一**）⇒ 灵体＋机动
            //
            // 【2026-11-28·D14 接入】与 WM050-3 同一组子前提（本轮新增 `LocalAreaHasSubCategoryCard` /
            // `SelfHasSealedCards`）。「黄昏地区」仍走 `AreaHasSubCategory`（地区子类别）——
            // 由 TK002 黄昏界域授予的黄昏同样成立，且**不**以"本地区有 TK002"为判据。
            // 「灵体」没有关键词工厂 ⇒ 手写 `Keyword{灵体}`（同 TK005）；「机动」＝`Keyword{机动}`。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM068_2_SpiritManeuverIfDuskDreamOrSealed",
                CardText = "持续：若位于黄昏地区，或本地区有梦境，或其上封印有卡牌，幽明生获得灵体和机动。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "位于黄昏地区／本地区有梦境／其上封印有卡牌（任一）",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    AnyOf = new Array<ContinuousPrereqSpec>
                    {
                        new ContinuousPrereqSpec { Kind = PrereqKind.AreaHasSubCategory, Param = "黄昏" },
                        new ContinuousPrereqSpec { Kind = PrereqKind.LocalAreaHasSubCategoryCard, Param = "梦境" },
                        new ContinuousPrereqSpec { Kind = PrereqKind.SelfHasSealedCards, Amount = 1 },
                    },
                },
                ContinuousEffect = "获得灵体和机动",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 },
                    new EffectGrant { Kind = "Keyword", Value = "机动", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "三条**或**关系，只给一份；三条全不成立时同时失去。" +
                          "地区进出、封印/解封、梦境牌进出本地区都会经 `ReevaluatePrereqs` 即时重算。",
            });
        }
    }
}
