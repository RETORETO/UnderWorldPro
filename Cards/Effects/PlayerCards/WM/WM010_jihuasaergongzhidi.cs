using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM010 计划：萨尔贡之笛（事务卡 / 策略·计划）。
    ///
    /// 卡文：
    ///   非资产
    ///   【隐秘】秘密计划
    ///   可推进
    ///   结附于本方秘社
    ///   强制触发：达成推进2时，牺牲计划：萨尔贡之笛，将目标印刷费用大于或等于3的角色置于其拥有者的牌库顶。
    ///   墓地触发：当你赢得隐秘对抗时，你可以将计划：萨尔贡之笛从墓地置于你的手中。
    ///
    /// 本文件承载**前置段**（非资产／秘密计划／可推进／结附落点）；两条触发见缺口清单：
    ///  · 「达成推进2时」缺**推进标志放置的广播**：`TurnManager.AdvancePlan` 走的是
    ///    `CardInstance.AddCounter`（直接改字典），**没有**经过 `CardManager.AddCounter` ⇒ 不广播
    ///    `OnMarkerPlaced`，`OnMarkerPlaced` 触发永远收不到"放下推进标志"这件事。
    ///  · 「墓地触发：当你赢得隐秘对抗时…」需要"效果在**墓地**里也能被收集"的通道，
    ///    且要能把**自身**从墓地取回手牌（现有 `Bounce` 的目标是选出来的卡，不是效果来源自身）。
    ///
    /// 落地十问要点：
    ///  · 「秘密计划 / 可推进」是**卡数据**字段，不是 `EffectData`：分别由 `SecretPlanRule` 与
    ///    `TurnManager.AdvancePlan` 读取。写进 EffectDataList 会完全失效（"看着有代码，行为没有"）。
    ///  · 「【隐秘】**秘密计划**」⇒ `SecretPlanNeedsCovertMark = true`：只有本方秘社有【隐秘】标志时
    ///    才能选"秘密打出"（没有标志时该项置灰，仍可正面打出）。
    ///  · 「结附于本方秘社」＝打出目标 `TargetKind.Council` ＋ `Friendly`（与 WM063 同款）。
    /// </summary>
    public static class WM010_jihuasaergongzhidi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM010_jihuasaergongzhidi", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 非资产
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "WM010_1_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            // ---- 以下三项是**卡数据**（不是效果）----

            // 「结附于本方秘社」
            data.TargetRules = new Array<TargetRule>
            {
                new TargetRule
                {
                    Kind = TargetKind.Council,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
            };

            // ② 【隐秘】秘密计划（可背面朝上结附在秘社上打出；效果照常生效）
            data.SecretPlan = true;
            data.SecretPlanNeedsCovertMark = true;

            // ③ 可推进（`TurnManager.AdvancePlan` 的唯一判据；缺省 false 时按钮不出现且不报错）
            data.CanAdvance = true;

            // ④ 强制触发：达成推进2时，牺牲本卡，将目标印刷费用≥3的角色置于其拥有者的牌库顶
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM010_4_Advance2PutCost3OnDeckTop",
                CardText = "强制触发：达成推进2时，牺牲计划：萨尔贡之笛，"
                         + "将目标印刷费用大于或等于3的角色置于其拥有者的牌库顶。",
                Timing = EffectTiming.OnMarkerPlaced,   // "达成推进N时"＝卡上有 N 个推进标志
                Forced = true,
                Scope = ZoneScope.AttachTarget,          // 本卡是结附在秘社上的附属
                Condition = new EffectCondition
                {
                    Predicate = "CardMarkerAtLeast",
                    Param = "推进标志,2",
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    // 「印刷费用大于或等于3」＝`CostAtLeast`（读模板印刷费用，不看任何运行期修正）
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.CostAtLeast },
                    Param = "3",
                    // 卡文没写"本方/敌方" ⇒ **不限归属**，双方的角色都可以选
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Sacrifice },
                    // 去向是**拥有者**的牌库顶（夺控场合同样回拥有者，不是控制者）
                    new EffectAction { Verb = ActionVerb.PutCardOnDeckTop, Args = new Array<string> { "目标" } },
                },
                Duration = "瞬时",
                FaqNote = "推进标志达到 2 个时强制触发：先牺牲本计划，再把**一个**印刷费用≥3 的角色"
                        + "置于其**拥有者**的牌库顶（不分敌我；是『置于牌库顶』，不洗牌）。",
            });

            // ⑤ 墓地触发：当你赢得隐秘对抗时，你可以将本卡从墓地置于你的手中
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM010_5_GraveyardReturnOnDuelWon",
                RequireSourceVersionUnchanged = true,
                CardText = "墓地触发：当你赢得隐秘对抗时，你可以将计划：萨尔贡之笛从墓地置于你的手中。",
                Timing = EffectTiming.OnSecretDuelWon,
                // 【2026-11-17 复核】「效果在墓地里也能被收集」**已有通道**：
                //  · `CardManager.GetAllInstances()` 明确包含墓地/牌库/手牌（不是只扫场上）；
                //  · `EffectEngine.ScopeMatchesZone(ZoneScope.Graveyard, CardZone.Graveyard)` 命中；
                //  · 二者之外不需任何开关——原备注「TriggerRegistry 无墓地区分支」指的是**没有分支**，
                //    而这条路径走的是通用分支（Scope 声明驱动），不是缺分支。
                Scope = ZoneScope.Graveyard,
                Forced = false,                        // 卡文「你可以」
                Condition = new EffectCondition
                {
                    // 「**你**赢得」：本卡控制者 == 本次对抗胜者。`OnSecretDuelWon` 只在分出胜者时广播
                    // （平手不广播），且收集侧把 `ctx.TriggeringPlayerId` 写进 `WinnerId` 后透传到这里。
                    Predicate = "WinnerIsSelf",
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // 「从墓地置于**你的**手中」：对象＝本卡自身，去向＝手牌（归属是**拥有者**，被夺控也回原主）
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "自身", "手牌" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "只有本卡已在墓地、且本方是本次隐秘对抗的胜者时才可发动（平手不广播「赢得」）；"
                        + "回手是可选动作，可以放弃。",
            });
        }
    }
}
