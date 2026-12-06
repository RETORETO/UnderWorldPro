using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.CQ
{
    /// <summary>
    /// CQ032 巡游的里戈莱托（梦魇/梦境；梦境行者；费用 4）。
    /// 卡文：**传闻　进场触发：进行一次隐秘对抗。本次隐秘对抗中你所展示的梦魇牌获得+2。
    ///        触发：当你赢得一次隐秘对抗时，将一张你墓地中的牌封印在目标敌方角色上。
    ///        若封印的是梦魇牌，你获得该角色的操控权直到回合结束。**
    ///
    /// 本轮落地 ①②③（③ 见 `NP49`）：
    ///  ① 「传闻」**无条件** ⇒ 只声明持续授予关键词（与 WM012 同写法）。**不写** `KeywordEffects.Famous()`：
    ///     触发模板由 `TriggerRegistry.CollectInherentKeywordTriggers` 按关键词合成，卡侧再塞一份会重复触发。
    ///  ② `EnterTrigger` ＋ `NextSecretDuelBonus{2, "子类别:梦魇"}` 然后 `SecretDuel`（`NP45` 之后可按牌筛选）。
    ///  ③ 【NP49·2026-11-17 落地】`OnSecretDuelWon` ＋ `WinnerIsSelf`，目标＝敌方角色；动作两条：
    ///     `Seal{墓地, 目标}` → `GainControl{目标, 直到回合结束}`。
    ///     · 「从**墓地**选一张」＝ `Seal` 的 `Args[0]="墓地"`（本轮补上联机的候选选择窗，此前只有
    ///       "确定性取第一张"，玩家点不了封哪张）；
    ///     · 「**若封印的是梦魇牌**，你获得**该角色**的操控权」是**跨对象**的从属条件：`GainControl` 的目标是
    ///       **宿主角色**、判据却是**被封印的那张牌**。通道＝`Seal` 登记动作结果（`RecordActionOutcome`）
    ///       ＋ 动作级 `RequirePredicate="LastActionCardSubCategory"`、`RequireParam="Seal:梦魇"`；
    ///       另置 `ThenDependent=true`，封印没落地就整段跳过（否则会"封印失败照样夺控"）。
    /// </summary>
    public static class CQ032_xunyoudeligelaituo_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("CQ032_xunyoudeligelaituo", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 传闻（无前提）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ032_1_Famous",
                CardText = "传闻",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "传闻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = FamousKeywordRule.Keyword, Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "被从手牌或牌库置入墓地时，把本牌封印在目标角色上（触发模板由关键词合成）。",
            });

            // ② 进场触发：本次展示的梦魇牌 +2，然后进行一次隐秘对抗
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ032_2_SecretDuelWithBonus2ForNightmare",
                CardText = "进场触发：进行一次隐秘对抗。本次隐秘对抗中你所展示的梦魇牌获得+2。",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.NextSecretDuelBonus,
                        Args = new Array<string> { "2", "子类别:梦魇" },
                    },
                    new EffectAction { Verb = ActionVerb.SecretDuel },
                },
                Duration = "瞬时",
                FaqNote = "只有本次展示的那张牌是梦魇时才 +2。",
            });

            // ③ 触发：赢得隐秘对抗 → 把墓地一张牌封印到目标敌方角色上；封印的是梦魇牌则夺控到回合结束
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "CQ032_3_SealGraveCardOnEnemyThenStealIfNightmare",
                CardText = "触发：当你赢得一次隐秘对抗时，将一张你墓地中的牌封印在目标敌方角色上。" +
                           "若封印的是梦魇牌，你获得该角色的操控权直到回合结束。",
                Timing = EffectTiming.OnSecretDuelWon,
                Scope = ZoneScope.AreaZone,
                Forced = false,   // 卡文无"必须"⇒ 触发排序窗口可放弃
                Condition = new EffectCondition { Predicate = "WinnerIsSelf" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Enemy },
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    // Args：[被封印者来源＝墓地, 宿主＝本次目标（敌方角色）, 附加（无）]
                    // 第 4 位（筛选）留空＝整座墓地随便挑（卡文「将**一张**你墓地中的牌」没有类别限制；
                    // 真正决定"夺不夺控"的是下一条动作的 `RequirePredicate`，不是这里的筛选）。
                    new EffectAction
                    {
                        Verb = ActionVerb.Seal,
                        Args = new Array<string> { "墓地", "目标", "" },
                    },
                    // 「若封印的是**梦魇牌**」⇒ 判**上一条动作产出的那张牌**（不是宿主、不是来源卡）
                    new EffectAction
                    {
                        Verb = ActionVerb.GainControl,
                        Args = new Array<string> { "目标", "直到回合结束" },
                        RequirePredicate = "LastActionCardSubCategory",
                        RequireParam = "Seal:梦魇",
                        // 「若封印的是…」隐含"封印确实发生了"：封印没落地不许凭空夺控
                        ThenDependent = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "判据是**被封的那张牌**是不是梦魇，不是宿主角色、也不是本卡；封印未落地（宿主已离场等）⇒ 不夺控。" +
                          "夺控到期由时效项归还原控制者。",
            });
        }
    }
}
