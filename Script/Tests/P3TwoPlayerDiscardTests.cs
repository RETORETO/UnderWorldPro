using System.Collections.Generic;
using System.Linq;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【P3·"每位玩家各弃一张"的多玩家弃牌编排 + JC041 禁婆②】
    /// 卡文：现身强制触发：每位玩家各弃一张手牌。
    ///
    /// 交付：
    ///  · `Discard{1, "双方", "自选"}` 全链路可跑：`ResolvePlayerSide("双方")` → 双方各**依次**询问
    ///    （`（已删除的）IGameUIHooks.PromptDiscard(discarderId, chooserPlayerId = 自己)`），各自自选一张后**分批**落地
    ///    （每批一次 `TurnManager.DiscardCards` → `OnDiscard` 每批**只广播一次**，用户 2026-09 口径）；
    ///  · JC041：`UncoverTrigger` + `Forced = true`（**强制**触发，不需要目标）。
    /// </summary>
    public class P3TwoPlayerDiscardTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 173 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static PlayerCardData Load(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + fileName + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static List<string> Areas(GameInitializer game) => game.AreaManager.GetOrderedAreaUids();

        private static PlayerCardData Probe(string uid)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = CardCategory.Character, Defense = 1,
            };
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        /// <summary>触发排序窗口桩：全部按默认顺序入堆叠。</summary>
        private sealed class EnterAllTriggerView : Script.Interfaces.ITriggerView
        {
            public void OpenTriggerOrderForPlayer(int ownerPlayerId,
                List<Script.Data.Effects.StackEffectInstance> triggers,
                System.Action<List<Script.Data.Effects.StackEffectInstance>> onEnterStack, System.Action onDone)
                => onEnterStack?.Invoke(triggers);

            public void RequestTargetSelection(Script.Data.Effects.StackEffectInstance trigger, List<string> validTargetUids,
                System.Action<string> onPicked)
                => onPicked?.Invoke(validTargetUids != null && validTargetUids.Count > 0 ? validTargetUids[0] : null);

            public void RemoveOrderEntries(List<Script.Data.Effects.StackEffectInstance> pushed) { }
        }



        private static void ResolveStackOnce(GameInitializer game)
        {
            for (int i = 0; i < 2 && !game.StackManager.IsEmpty; i++)
            {
                int p = game.TurnManager.PriorityPlayerId;
                game.TurnManager.Pass(p);
            }
        }

        // ==================== ① 结构 ====================

        public void TestTwoPlayerDiscard_JC041结构()
        {
            var tmpl = Load("JC041_jinpo");
            Assert.IsNotNull(tmpl, "JC041 模板应可加载");
            var e = FindEffect(tmpl, "JC041_1_EachPlayerDiscardsOne");
            Assert.IsNotNull(e, "JC041 应有『现身强制触发：每位玩家各弃一张手牌』");
            Assert.AreEqual(EffectTiming.UncoverTrigger, e.Timing, "时机＝现身触发");
            Assert.IsTrue(e.Forced, "『强制触发』→ Forced=true");
            Assert.AreEqual(ActionVerb.Discard, e.Actions[0].Verb, "动作＝弃牌");
            Assert.AreEqual("1", e.Actions[0].Args[0], "各弃 1 张");
            Assert.AreEqual("双方", e.Actions[0].Args[1], "弃牌者＝双方");
            Assert.AreEqual("自选", e.Actions[0].Args[2], "各自自选");
            Assert.IsFalse(e.Target.NeedsSelection, "不需要选目标");
        }

        // ==================== ② 端到端：现身 → 双方各弃一张 ====================

        [Scenario("SCN-JC-ADMIT-041-DISCARD")]
        public void TestTwoPlayerDiscard_现身触发双方各弃一张()
        {
            var game = NewGame();
            string area = Areas(game)[0];

            var jinpo = game.CardManager.CreateCardInstance(Load("JC041_jinpo"), 1);
            game.ZoneManager.MoveToArea(jinpo, area, 1);
            jinpo.SetCovert(true);

            game.TurnManager.SetTriggerView(new EnterAllTriggerView());
            // 【5-B】原 `DiscardRecorder`（（已删除的）IGameUIHooks）改接网关：自选弃牌＝`Kind.SelectHandCard`（PlayerId＝选择者＝弃牌者）
            var gw = TestGateway.Install(game);

            int hand1Before = game.TurnManager.GetHandOf(1).Count;
            int hand2Before = game.TurnManager.GetHandOf(2).Count;

            game.CardManager.RevealCard(jinpo);   // 现身 → UncoverTrigger

            Assert.IsFalse(game.StackManager.IsEmpty, "强制触发应入堆叠");
            ResolveStackOnce(game);

            Assert.AreEqual(2, gw.CountOf(Script.Net.ChoiceRequest.Kind.SelectHandCard), "应分别询问**两位玩家**各一次");
            var askedPlayers = new System.Collections.Generic.List<int>();
            foreach (var q in gw.Requests)
                if (q.RequestKind == Script.Net.ChoiceRequest.Kind.SelectHandCard) askedPlayers.Add(q.PlayerId);
            Assert.IsTrue(askedPlayers.Contains(1) && askedPlayers.Contains(2), "两位玩家都被问到");
            foreach (int chooser in askedPlayers)
                Assert.IsTrue(chooser == 1 || chooser == 2, "自选 → 选择者就是弃牌者本人");
            Assert.AreEqual(hand1Before - 1, game.TurnManager.GetHandOf(1).Count, "P1 弃 1 张");
            Assert.AreEqual(hand2Before - 1, game.TurnManager.GetHandOf(2).Count, "P2 弃 1 张");
            Assert.IsFalse(jinpo.IsCovert, "现身已生效");
        }

        /// <summary>无 UI（headless）→ 双方各按确定性兜底弃第一张（仍各弃一张）。</summary>
        public void TestTwoPlayerDiscard_无UI兜底也各弃一张()
        {
            var game = NewGame();
            string area = Areas(game)[0];

            var jinpo = game.CardManager.CreateCardInstance(Load("JC041_jinpo"), 1);
            game.ZoneManager.MoveToArea(jinpo, area, 1);
            jinpo.SetCovert(true);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());
            TestGateway.Clear(game);   // 无 UI、无网关（headless 兜底）

            int hand1Before = game.TurnManager.GetHandOf(1).Count;
            int hand2Before = game.TurnManager.GetHandOf(2).Count;

            game.CardManager.RevealCard(jinpo);
            ResolveStackOnce(game);

            Assert.AreEqual(hand1Before - 1, game.TurnManager.GetHandOf(1).Count, "P1 弃 1 张（兜底第一张）");
            Assert.AreEqual(hand2Before - 1, game.TurnManager.GetHandOf(2).Count, "P2 弃 1 张（兜底第一张）");
        }

        // ==================== ③【2026-09 修复】双方弃牌＝先手优先 + 严格串行 ====================



        /// <summary>
        /// 用户实测：「弃牌效果需要按玩家优先权顺序弃牌，第一个玩家弃牌结束才会给第二个需要弃牌的玩家
        /// 弹出弃牌框」。修复前单机实测"已打开窗口=[1,2]、待回应=2"⇒ 两个弃牌框同时弹出。
        /// 本用例锁定：① 顺序＝**先手优先**（`TurnManager.FirstPlayerId` 先，与 JC046 每位玩家同款）；
        /// ② 严格串行——前一位回应（并真正弃掉）之后，才打开下一位的窗口。
        /// </summary>
        /// 【B-JC041-2】报障原话：「第一个玩家没有弃牌结束第二个玩家不能弃牌」——修复前两个弃牌框同时弹出。
        [Scenario("SCN-JC-ADMIT-041-DISCARD")]
        public void TestTwoPlayerDiscard_先手优先且严格串行()
        {
            var game = NewGame();
            string area = Areas(game)[0];

            var jinpo = game.CardManager.CreateCardInstance(Load("JC041_jinpo"), 1);
            game.ZoneManager.MoveToArea(jinpo, area, 1);
            jinpo.SetCovert(true);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());

            // 【5-B】原 `AsyncDiscardRecorder`（异步窗桩）改接**手动应答网关**：请求挂起＝窗口待回应，
            // `PendingCount` 恒 ≤1 就是原来的"严格串行"判据。
            var gw = TestGateway.InstallAny(game, new PendingGateway());

            game.CardManager.RevealCard(jinpo);
            ResolveStackOnce(game);

            // ① 只打开**一位**玩家的窗口（串行）
            Assert.AreEqual(1, gw.PendingCount, "同一时刻只应有**一个**待回应的弃牌请求（严格串行）");
            // ② 顺序＝先手优先
            int first = game.TurnManager.FirstPlayerId;
            Assert.AreEqual(first, gw.PendingRequestAt(0)?.PlayerId, "先问先手玩家（先手优先顺序）");

            int firstHandBefore = game.TurnManager.GetHandOf(first).Count;

            // 【2026-10-29·反下标错位】第一次回答**显式选最末候选**（不用 `AnswerOldest` 的"恒选首个"）：
            // 只选首个时，"选中 → 生效"之间发生下标错位（选乙弃甲）也照样绿；
            // 这里改成"指定一张 + 断言手牌里少的就是那一张"，让这类错位可被抓到（审计：`ChoicePickOrderAuditTests`）。
            var firstReq = gw.PendingRequestAt(0);
            Assert.IsTrue(firstReq?.OptionUids != null && firstReq.OptionUids.Count >= 2,
                "前置：该玩家手牌应有 ≥2 张候选（否则'选非首个'与'选首个'没有区别）");
            string designated = firstReq.OptionUids[firstReq.OptionUids.Count - 1];
            Assert.IsTrue(firstReq.OptionUids[0] != designated, "前置：指定的牌必须不是首个候选");
            var handBeforeUids = game.TurnManager.GetHandOf(first).Select(c => c.UID).ToList();
            Assert.IsTrue(handBeforeUids.Contains(designated), "前置：指定的牌应在他的手牌里");

            gw.AnswerAt(0, designated);
            Assert.IsFalse(game.TurnManager.GetHandOf(first).Any(c => c.UID == designated),
                "被弃掉的必须是指定的那一张（弃了首张＝下标/语义错位）");
            Assert.AreEqual(firstHandBefore - 1, game.TurnManager.GetHandOf(first).Count,
                "第一位玩家回应后**立即落地**（下一位的候选不受影响）");
            Assert.AreEqual(1, gw.PendingCount, "第一位弃完后才轮到第二位（仍只有一个待回应）");
            Assert.AreEqual(first == 1 ? 2 : 1, gw.PendingRequestAt(0)?.PlayerId, "第二位＝另一位玩家");

            gw.AnswerOldest();
            Assert.AreEqual(0, gw.PendingCount, "两位都完成");
        }
    }
}
