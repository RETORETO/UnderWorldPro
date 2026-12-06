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
    /// 【毁灭·2026-11-09】地区上的**毁灭标志**（用户三条口径逐条锁死）：
    ///  ① "毁灭指在地区上**放置一个毁灭标志**"——不是"消灭地区"，也不是把地区卡移走；
    ///  ② "地区被赢取的时候会把毁灭标志**一起加入计分区**，每个毁灭标志 **-1 分**"；
    ///  ③ "每个地区最多只会有一个毁灭标志，地区**再次被毁灭标志不会增加**"。
    ///
    /// 为什么要单独守这三条：实现把标志放在**地区卡实例**的 `Counters` 上，而赢取流程里
    /// `MoveToScore` 会先 `ResetToBaseState()` 清空计数器 —— 一旦"搬完补写"那一步被删掉，
    /// 表现是"地区照常赢取、分照常加，只是毁灭标志凭空消失"，**不报错、不崩、日志也干净**。
    /// 所以 ② 必须有端到端用例（赢取后标志仍在计分区、且分数确实少了 1），不能只测 API。
    /// </summary>
    public class DestructionMarkTests : TestRunner
    {
        // ==================== 装配 ====================

        private static GameInitializer NewGame(int areas = 3)
        {
            var game = new GameInitializer { DebugSeed = 917 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            game.TurnManager.SetTriggerView(new AbandonTriggerView());   // 手工结算用例：不让触发自动入栈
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

        /// <summary>场上某地区的**地区卡实例**（毁灭标志就存在它的 `Counters` 上）。</summary>
        private static CardInstance AreaInstance(GameInitializer game, string areaUid)
            => game.AreaManager.GetAreaInstance(areaUid);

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

        /// <summary>一条只含某个动词的探针效果（走真实结算入口，不绕过动作链）。</summary>
        private static EffectData ProbeEffect(string id, ActionVerb verb, params string[] args)
        {
            var acts = new Array<EffectAction>();
            acts.Add(new EffectAction { Verb = verb, Args = new Array<string>(args) });
            return new EffectData
            {
                EffectId = id,
                Timing = EffectTiming.CouncilActivated,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = acts,
            };
        }

        // ==================== ① 每地区最多 1 个 ====================

        /// <summary>口径③：同一个地区连毁灭两次，标志数仍是 1，第二次返回 false（"没长出新标志"）。</summary>
        public void TestDestroy_同一地区最多一个标志()
        {
            var game = NewGame();
            string area = Areas(game)[0];

            Assert.IsTrue(game.AreaManager.AddDestroyMark(area), "首次毁灭必须真的放下一个标志");
            Assert.AreEqual(1, game.AreaManager.GetDestroyMarkCount(area), "首次毁灭后标志数＝1");
            Assert.IsTrue(game.AreaManager.IsAreaDestroyed(area), "有标志即『已毁灭』");

            Assert.IsFalse(game.AreaManager.AddDestroyMark(area), "同一地区再次毁灭 ⇒ 不增加（返回 false）");
            Assert.AreEqual(1, game.AreaManager.GetDestroyMarkCount(area),
                "口径③：地区**再次被毁灭标志不会增加**（不是 2）");
        }

        /// <summary>未毁灭的地区 `IsAreaDestroyed` 必须为 false —— 否则"目标已毁灭地区"的候选会全是地区。</summary>
        public void TestDestroy_未毁灭地区判定为否()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            Assert.AreEqual(0, game.AreaManager.GetDestroyMarkCount(area), "初始没有任何毁灭标志");
            Assert.IsFalse(game.AreaManager.IsAreaDestroyed(area), "没放标志就不是已毁灭");
            Assert.AreEqual(0, game.AreaManager.GetDestroyedAreaUids().Count, "『已毁灭地区』清单初始为空");
        }

        // ==================== ② 随地区进计分区 + 每个 -1 分 ====================

        /// <summary>
        /// 口径②端到端：毁灭 → 赢取该地区 ⇒ ①毁灭标志随地区卡进入计分区（没有在赢取时被清掉）；
        /// ②赢取者的总分比"同分地区未毁灭"的情形**恰好少 1**。
        /// </summary>
        public void TestDestroy_赢取后标志进计分区并扣分()
        {
            var game = NewGame(areas: 3);
            var areas = Areas(game);
            string doomed = areas[0];
            string clean = areas[1];

            int doomedScore = AreaInstance(game, doomed).Template.Score;
            Assert.IsTrue(doomedScore > 0, "用例前提：地区卡本身要有分数，否则『少 1 分』读不出来");

            Assert.IsTrue(game.AreaManager.AddDestroyMark(doomed), "先把第一个地区毁灭");

            int before = game.PlayerManager.GetScoreTotal(1);
            game.AreaManager.ResolveAreaWon(doomed, 1);
            int afterDestroyed = game.PlayerManager.GetScoreTotal(1);

            Assert.AreEqual(before + doomedScore - 1, afterDestroyed,
                "口径②：已毁灭地区被赢取 ⇒ 地区分进账，但**每个毁灭标志 -1 分**");

            bool carried = false;
            foreach (var c in game.ZoneManager.GetZoneCards(CardZone.ScoreZone, 1))
                if (c != null && c.Counters != null
                    && c.Counters.TryGetValue(AreaManager.DestroyMarkName, out int n) && n == 1) carried = true;
            Assert.IsTrue(carried,
                "口径②：毁灭标志必须**随地区卡进入计分区**（赢取时 `ResetToBaseState` 会清计数器，搬完必须补写）");

            // 对照组：同分地区**未毁灭**时赢取 ⇒ 只加地区分、一分不扣。
            // 没有这一组，"少 1 分"可能只是地区分算错（两者同值不可区分）。
            int before2 = game.PlayerManager.GetScoreTotal(1);
            int cleanScore = AreaInstance(game, clean).Template.Score;
            game.AreaManager.ResolveAreaWon(clean, 1);
            Assert.AreEqual(before2 + cleanScore, game.PlayerManager.GetScoreTotal(1),
                "未毁灭地区被赢取 ⇒ 不得扣分（-1 只属于毁灭标志，不是赢取本身）");
        }

        // ==================== DestroyArea 动词 ====================

        /// <summary>动词缺省对象＝本次结算的 `targetAreaId`：只毁灭**那一个**地区，不波及其它。</summary>
        public void TestDestroy_动词_目标地区()
        {
            var game = NewGame(areas: 3);
            var areas = Areas(game);
            var src = OnField(game, "DM_src", 1, areas[0]);

            game.EffectEngine.ResolveEffect(ProbeEffect("dm_target", ActionVerb.DestroyArea, "目标"),
                src, null, areas[2]);

            Assert.IsTrue(game.AreaManager.IsAreaDestroyed(areas[2]), "目标地区必须被毁灭");
            Assert.IsFalse(game.AreaManager.IsAreaDestroyed(areas[0]), "来源所在地区不得被牵连");
            Assert.IsFalse(game.AreaManager.IsAreaDestroyed(areas[1]), "其它地区不得被牵连");
        }

        /// <summary>"本地区"＝来源卡所在地区（JZ034①「然后毁灭**本地区**」）。</summary>
        public void TestDestroy_动词_本地区()
        {
            var game = NewGame(areas: 3);
            var areas = Areas(game);
            var src = OnField(game, "DM_src2", 1, areas[1]);

            game.EffectEngine.ResolveEffect(ProbeEffect("dm_local", ActionVerb.DestroyArea, "本地区"),
                src, null, areas[2]);

            Assert.IsTrue(game.AreaManager.IsAreaDestroyed(areas[1]), "『本地区』＝来源所在地区");
            Assert.IsFalse(game.AreaManager.IsAreaDestroyed(areas[2]),
                "『本地区』不得退化成 targetAreaId（那是『目标』的语义）");
        }

        /// <summary>"所有"＝场上每个地区都毁灭（JZ037「毁灭所有地区」），且每个仍是 1 个标志。</summary>
        public void TestDestroy_动词_所有地区()
        {
            var game = NewGame(areas: 3);
            var areas = Areas(game);
            var src = OnField(game, "DM_src3", 1, areas[0]);

            game.EffectEngine.ResolveEffect(ProbeEffect("dm_all", ActionVerb.DestroyArea, "所有"),
                src, null, null);

            Assert.AreEqual(areas.Count, game.AreaManager.GetDestroyedAreaUids().Count,
                "『所有』必须覆盖全部地区");
            foreach (var a in areas)
                Assert.AreEqual(1, game.AreaManager.GetDestroyMarkCount(a), $"地区 {a} 的标志数应为 1（每地区最多 1）");
        }

        /// <summary>
        /// 负例：既没给目标地区、来源也不在任何地区 ⇒ **一个地区都不许毁灭**。
        /// 这条守的是"猜一个地区去毁灭"——那种实现会凭空给对手制造 -1 分与触发条件，且不报错。
        /// </summary>
        public void TestDestroy_动词_无目标地区时不得瞎猜()
        {
            var game = NewGame(areas: 3);
            var areas = Areas(game);
            // 来源卡放在秘社区（不在任何地区）⇒ 连"本地区"都推不出来
            var src = game.CardManager.CreateCardInstance(Probe("DM_homeless"), 1);
            game.ZoneManager.MoveToCouncil(src, 1);

            game.EffectEngine.ResolveEffect(ProbeEffect("dm_blank", ActionVerb.DestroyArea), src, null, "");

            Assert.AreEqual(0, game.AreaManager.GetDestroyedAreaUids().Count,
                "无目标地区且来源无地区 ⇒ 不得毁灭任何地区（fail-closed）");
        }

        // ==================== 谓词 / 取值 ====================

        /// <summary>谓词 `AreaDestroyed`：读**来源卡所在地区**有无标志（JZ032「若位于已毁灭的地区」）。</summary>
        public void TestDestroy_谓词_位于已毁灭地区()
        {
            var game = NewGame(areas: 3);
            var areas = Areas(game);
            var inDoomed = OnField(game, "DM_pred1", 1, areas[0]);
            var inClean = OnField(game, "DM_pred2", 1, areas[1]);

            Assert.IsFalse(game.EffectEngine.EvaluateCondition("AreaDestroyed", inDoomed, null),
                "地区未毁灭时谓词必须为 false（不是『有地区就成立』）");

            game.AreaManager.AddDestroyMark(areas[0]);

            Assert.IsTrue(game.EffectEngine.EvaluateCondition("AreaDestroyed", inDoomed, null),
                "所在地区有毁灭标志 ⇒ 谓词成立");
            Assert.IsFalse(game.EffectEngine.EvaluateCondition("AreaDestroyed", inClean, null),
                "谓词只认来源卡**自己所在的**地区，不认场上任意一个已毁灭地区");
        }

        /// <summary>取值 `计数:已毁灭地区`：JZ033/JZ042 的"每有一个已毁灭的地区…"取数口。</summary>
        public void TestDestroy_计数_已毁灭地区()
        {
            var game = NewGame(areas: 3);
            var areas = Areas(game);
            var src = OnField(game, "DM_count", 1, areas[0]);

            var r1 = EffectValueResolver.Evaluate("计数:已毁灭地区",
                new EffectValueResolver.ValueContext
                {
                    Source = src,
                    AreaManager = game.AreaManager,
                }, out int value, out string reason);

            Assert.AreEqual(EffectValueResolver.ValueEvalResult.Ok, r1, $"取值必须成功（失败原因：{reason}）");
            Assert.AreEqual(0, value, "一个都没毁灭时必须是 0（此时 0 是正确结果）");

            game.AreaManager.AddDestroyMark(areas[0]);
            game.AreaManager.AddDestroyMark(areas[1]);

            EffectValueResolver.Evaluate("计数:已毁灭地区",
                new EffectValueResolver.ValueContext
                {
                    Source = src,
                    AreaManager = game.AreaManager,
                }, out int value2, out _);
            Assert.AreEqual(2, value2, "两个地区已毁灭 ⇒ 2");
        }

        /// <summary>
        /// "目标**已毁灭**地区"的候选筛选（JZ034②）：未毁灭的地区**不进**候选池。
        /// 只靠结算时复检是不够的——玩家会看到一个"选了也白选"的候选。
        /// </summary>
        public void TestDestroy_目标候选只含已毁灭地区()
        {
            var game = NewGame(areas: 3);
            var areas = Areas(game);
            var council = game.CardManager.CreateCardInstance(Probe("DM_council"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);

            var ability = new EffectData
            {
                EffectId = "dm_area_pick",
                Timing = EffectTiming.CouncilActivated,
                NeedsAreaTarget = true,
                AreaTargetDestroyedOnly = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.PlaceToken, Args = new Array<string> { "1", "自己" } },
                },
            };

            var beforeList = ActivateEligibility.GetAreaTargetCandidates(council, ability);
            Assert.AreEqual(0, beforeList.Count, "还没毁灭任何地区 ⇒ 候选为空");

            game.AreaManager.AddDestroyMark(areas[1]);

            var afterList = ActivateEligibility.GetAreaTargetCandidates(council, ability);
            Assert.AreEqual(1, afterList.Count, "只有一个地区已毁灭 ⇒ 候选只有 1 个");
            Assert.AreEqual(areas[1], afterList[0], "候选必须正是那个已毁灭的地区");
        }
    }
}
