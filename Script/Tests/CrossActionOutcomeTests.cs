using System.Collections.Generic;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【跨动作取值·2026-11-09】`RemoveToken` 补记动作结果。
    ///
    /// 卡文出处：JC095 唐格鲁尼 / WM072 虚实翻转「移除本地区上的所有敌方势力标志，
    /// **然后**在该地区上放置**等量**的本方势力标志」。
    ///
    /// 为什么要单独守：`RemoveToken` 原本只做了移除、**不登记数量**，
    /// 下游 `上一条动作数量` 读不到值 —— 表现是「标志照常被移除、本方一个都没放」，
    /// **不报错、不崩**，而且局面单向恶化（对手亏、你也亏），玩家很难判断是卡坏了还是自己算错。
    ///
    /// 另一条容易漏的口径：**移除 0 个也必须登记 0**。不登记会保留**更早一次动作**的数量，
    /// 于是「本来没有标志可移除」会读成「上一步放下的那 N 个」—— 这是静默错值，不是缺省。
    /// </summary>
    public class CrossActionOutcomeTests : TestRunner
    {
        // ==================== 装配 ====================

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261109 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            game.TurnManager.SetTriggerView(new AbandonTriggerView());
            return game;
        }

        private static List<string> Areas(GameInitializer game) => game.AreaManager.GetOrderedAreaUids();

        /// <summary>触发窗桩：放弃全部触发（不入堆叠）—— 手工结算动作链的用例不该被进场触发插队。</summary>
        private sealed class AbandonTriggerView : Script.Interfaces.ITriggerView
        {
            public void OpenTriggerOrderForPlayer(int ownerPlayerId,
                List<Script.Data.Effects.StackEffectInstance> triggers,
                System.Action<List<Script.Data.Effects.StackEffectInstance>> onEnterStack, System.Action onDone)
                => onDone?.Invoke();

            public void RequestTargetSelection(Script.Data.Effects.StackEffectInstance trigger, List<string> validTargetUids,
                System.Action<string> onPicked)
                => onPicked?.Invoke(null);

            public void RemoveOrderEntries(List<Script.Data.Effects.StackEffectInstance> pushed) { }
        }

        private static PlayerCardData Probe(string uid)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = 0,
                CategoryFlag = CardCategory.Character,
                Defense = 1,
            };
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static CardInstance OnField(GameInitializer game, string uid, int playerId, string area)
        {
            var card = game.CardManager.CreateCardInstance(Probe(uid), playerId);
            game.ZoneManager.MoveToArea(card, area, playerId);
            return card;
        }

        /// <summary>「移除 + 按 $X 记录数量」的探针链：第二条动作写在角色身上，用计数器读回 $X。</summary>
        private static EffectData RemoveThenRecord(string id, string amountArg, string scope)
            => new EffectData
            {
                EffectId = id,
                Timing = EffectTiming.CouncilActivated,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ValueExpr = "上一条动作数量",
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.RemoveToken,
                        Args = new Array<string> { "势力标志", amountArg, "对手", scope },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "读回数量", "$X", "自身" },
                    },
                },
            };

        // ==================== ① 实际移除数 ====================

        /// <summary>移除 2 个 ⇒ 第二条动作读到 2（不是卡文的"全部 3 个"，是**实际**移除数）。</summary>
        public void TestRemoveToken_登记实际移除数()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            var src = OnField(game, "RT_SRC", 1, area);

            game.AreaManager.AddPowerMark(area, 2, 3);
            Assert.AreEqual(3, game.AreaManager.GetPowerMark(area, 2), "用例前提：敌方有 3 个势力标志");

            game.EffectEngine.ResolveEffect(RemoveThenRecord("rt_actual", "2", "本地区"), src, null, area);

            Assert.AreEqual(1, game.AreaManager.GetPowerMark(area, 2), "移除 2 个后敌方剩 1 个");
            Assert.IsTrue(src.Counters.TryGetValue("读回数量", out int amount),
                "第二条动作必须拿到值（拿不到说明 `上一条动作数量` 求值失败）");
            Assert.AreEqual(2, amount, "读到的是**实际移除数 2**，不是剩余数、也不是期望值以外的数");
        }

        /// <summary>
        /// 口径②：**没有标志可移除时也必须登记 0**。
        /// 这里先让上一条动作产出 3（放 3 个时间标志），再移除 0 个敌方标志；
        /// 若未登记，`上一条动作数量` 会读到上一次的 3 —— 这就是"静默错值"，不会报错。
        /// </summary>
        public void TestRemoveToken_无可移除时登记0而不是残留()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            var src = OnField(game, "RT_ZERO", 1, area);

            var e = new EffectData
            {
                EffectId = "rt_zero",
                Timing = EffectTiming.CouncilActivated,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ValueExpr = "上一条动作数量",
                Actions = new Array<EffectAction>
                {
                    // 播种一个"上一条动作＝3"，让残留值有东西可读
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "时间标志", "3", "自身" },
                    },
                    // 敌方此时**没有任何**势力标志 ⇒ 移除 0 个
                    new EffectAction
                    {
                        Verb = ActionVerb.RemoveToken,
                        Args = new Array<string> { "势力标志", "全部", "对手", "本地区" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "读回数量", "$X", "自身" },
                    },
                },
            };
            game.EffectEngine.ResolveEffect(e, src, null, area);

            Assert.AreEqual(0, game.AreaManager.GetPowerMark(area, 2), "用例前提：敌方确实没有标志");
            // 放 0 个计数器不会建立条目 ⇒ 取不到就是 0；有残留时会留下 3
            int amount = src.Counters.TryGetValue("读回数量", out int recorded) ? recorded : 0;
            Assert.AreEqual(0, amount,
                "移除 0 个 ⇒ 必须登记 0；读到 3 说明 `RemoveToken` 的空分支没登记，读到了更早那次动作的残留值");
        }

        // ==================== ② 端到端：等量放置 ====================

        /// <summary>
        /// JC095 / WM072 的完整句式：移除**全部**敌方标志，然后放置**等量**本方标志。
        /// 依赖 `PlaceToken` 的数量参数能吃 `$X` —— 只测 `PlaceCounter` 的话，
        /// "等量"换成真实的势力标志落点后是否还成立就没人守。
        /// </summary>
        public void TestRemoveToken_等量放置端到端()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            var src = OnField(game, "RT_E2E", 1, area);

            game.AreaManager.AddPowerMark(area, 2, 3);

            var e = new EffectData
            {
                EffectId = "rt_e2e",
                Timing = EffectTiming.CouncilActivated,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ValueExpr = "上一条动作数量",
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.RemoveToken,
                        Args = new Array<string> { "势力标志", "全部", "对手", "本地区" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceToken,
                        // Args[2] 是**去重标签**（非空即启用「一次广播只放 1 枚」），不是归属；这里必须留空
                        Args = new Array<string> { "势力标志", "$X", "", "自身" },
                    },
                },
            };
            game.EffectEngine.ResolveEffect(e, src, null, area);

            Assert.AreEqual(0, game.AreaManager.GetPowerMark(area, 2), "敌方标志必须被移除干净");
            Assert.AreEqual(3, game.AreaManager.GetPowerMark(area, 1),
                "本方必须放上**等量**（3 个）；为 0 说明 `$X` 没拿到移除数，为 1 说明数量参数没吃到 `$X`");
        }
    }
}
