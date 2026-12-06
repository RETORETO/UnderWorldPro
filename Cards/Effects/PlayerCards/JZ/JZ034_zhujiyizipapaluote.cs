using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ034 猪猡以自帕帕洛特 效果（角色 / 化身·法师·邪教徒，`Cost = 6`，鸣钟教派）。
    /// 卡文：领袖 进场触发：牺牲另一个本地区的角色，然后毁灭本地区。
    ///       触发：每当另一个角色死亡时，在目标已毁灭地区上放置一个本方势力标志。
    ///
    /// 本轮交付：**领袖** ＋ **进场触发**。
    ///  · 领袖＝`KeywordEffects.Leader()`（唯一性由 `LeaderRule` 消费，超限立刻选一个牺牲）；
    ///  · 进场触发：`SacrificeChoice{"另一个角色","自己","本地区"}` ＋ `DestroyArea{"本地区"}`（`ThenDependent`）。
    ///    「**另一个**」由 `SacrificeChoice` 的 `Args[0]` 前缀驱动（2026-11-10 新增：`kind` 含"另一个"
    ///    ⇒ 候选池排除来源卡自身），既有的 `"角色"` 调用方行为逐字不变；
    ///    ⚠ 2026-11-24 修正：`CollectSacrificePicks` 的默认口径是"无合法候选＝跳过、不置动作失败"
    ///    （"每位玩家各牺牲"类卡依赖它），因此本卡显式声明 `RequireActualSacrifice = true`：
    ///    没真的牺牲到角色（含选定对象在窗口期间失效且无替代）⇒ 记未做成 ⇒「然后」的毁灭不执行。
    ///
    /// **② 「每当另一个角色死亡时，在目标已毁灭地区上放置一个本方势力标志」**
    /// （2026-11-11 用户裁定"可以扩写"触发效果的『目标地区』选择后补上）：
    ///  · 「每当**另一个**角色死亡时」＝`Timing = OnCardDied` ＋ `EventCardFilter = "类别:角色"`
    ///    ＋ `EventCardExcludeSelf = true`（"另一个"＝排除本卡自己）。
    ///    三者都是**收集层门禁**：事件卡（死掉那张）是既成事实，写进 `Condition` 会在结算时按
    ///    选定目标重判、被 `ElseBranch` 吞掉（本仓踩过）。
    ///  · 「在**目标已毁灭地区**上」＝`Target.Kind = Area` ＋ `NeedsSelection = true`
    ///    ＋ `AreaTargetDestroyedOnly = true`。旧实现开不出"选地区"这一步（`TriggerRegistry.IsAreaTarget`
    ///    只认机动词条），本轮扩写为 `NeedsAreaTarget || Kind==Area || KindAlt==Area` 后普通触发也能开窗；
    ///    开不开窗仍由 `StackEffectInstance.RequiresTarget = IsAreaTarget && Target.NeedsSelection` 决定
    ///    ⇒ 别的触发效果行为逐字不变。
    ///  · 「放置一个本方势力标志」＝`PlaceToken{"势力标志","1","","目标地区"}`
    ///    （`Args[3]` 落点选择器取"目标地区"，缺省会落到来源卡所在地区——本卡死了之后那个值是空的）。
    /// </summary>
    public static class JZ034_zhujiyizipapaluote_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ034_zhujiyizipapaluote", Build);

        private static void Build(PlayerCardData data)
        {
            var leader = KeywordEffects.Leader();
            leader.EffectId = "JZ034_K_Leader";
            data.EffectDataList.Add(leader);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ034_1_EnterSacrificeOtherThenDestroyArea",
                CardText = "进场触发：牺牲另一个本地区的角色，然后毁灭本地区。",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // 「牺牲**另一个**本地区的角色」：由该玩家自己选（不是对手选）
                    new EffectAction
                    {
                        Verb = ActionVerb.SacrificeChoice,
                        Args = new Array<string> { "另一个角色", "自己", "本地区" },
                        // 【2026-11-24 用户反馈】「牺牲…，**然后**毁灭本地区」：牺牲没做成（本地区没有
                        // 另一个角色 / 选定对象在窗口期间失效且没有替代候选）⇒ 「然后」段不得毁灭。
                        // 共享口径里"无对象不算失败"（JC065 那种独立句依赖它），故必须由本动作显式声明。
                        RequireActualSacrifice = true,
                    },
                    // 「**然后**毁灭本地区」：牺牲需要真的落地这一段才算完整
                    new EffectAction
                    {
                        Verb = ActionVerb.DestroyArea,
                        Args = new Array<string> { "本地区" },
                        ThenDependent = true,
                    },
                },
                Duration = "瞬时",
                FaqNote = "进场时牺牲**本地区另一个**角色（不含自己，由你选），然后给本地区放一个毁灭标志。"
                        + "毁灭＝放标志，不是消灭地区；每地区至多 1 个标志，已有则不再增加。",
            });

            // ---- ② 每当另一个角色死亡时，在目标已毁灭地区放一个本方势力标志 ----
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ034_2_PlaceMarkOnDestroyedAreaOnOtherDeath",
                CardText = "触发：每当另一个角色死亡时，在目标已毁灭地区上放置一个本方势力标志。",
                Timing = EffectTiming.OnCardDied,
                EventCardFilter = "类别:角色",        // 事件卡（死掉的那张）必须是角色
                EventCardExcludeSelf = true,          // "**另一个**"＝排除本卡自己
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                AreaTargetDestroyedOnly = true,       // 候选只认已毁灭地区（EffectData 级门禁）
                Target = new TargetSpec
                {
                    Kind = TargetKind.Area,           // "在**目标已毁灭地区**上"
                    NeedsSelection = true,            // 由发动者选一个地区（开窗）
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceToken,
                        // [标志类型, 数量, 去重标签, 落点选择器]
                        // 落点写 `目标地区`：本卡自己可能已经死了，缺省落点会去读来源卡的 ZoneDetailId
                        Args = new Array<string> { "势力标志", "1", "", "目标地区" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "死掉的必须是**角色**且**不是主祭自己**；由你选一个**已毁灭**的地区，在上面放一个本方势力标志。"
                        + "没有已毁灭地区时这半个效果什么都不做（不是动作失败）。",
            });
        }
    }
}
