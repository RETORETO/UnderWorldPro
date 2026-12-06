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
    /// 【P3·K1】"**玩家选择**"型动态值 → **JC083 睿智的斯芬克司**（用户口径 **A31** ＋ **A36**）：
    ///  · 准备步骤触发：**选择一个数字**（范围 **0～20**）→ 公开展示你牌库顶一张 →
    ///    印刷费用**相同** → 置入**手牌**（**不算抓牌**：不广播 `OnDraw`）；**不同** → 置入**牌库底**；
    ///  · 取值交互＝**复用既有数值输入窗**（`（已删除的）IGameUIHooks.PromptNumberInput`）：结算**之前**弹窗并挂起，
    ///    回调里写回选择值 → 重入结算；**取消 / 无 UI → 该效果不发动**（fail-closed，绝不替玩家猜数字）；
    ///  · **X=0 合法**：此处的 X 是"猜测值"而非"数量"，故不套用"X=0 ⇒ 效果不发动"
    ///    （否则猜不到"印刷费用为 0 的牌"）；对照 JC055② 的"至少移除 1 个"。
    /// </summary>
    public class P4ChooseNumberTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        /// <summary>记录总线下发的所有事件（纯观察，不接触发收集）。</summary>
        private sealed class RecordingBus
        {
            public readonly List<GameEvent> Events = new List<GameEvent>();
            public GameEventBus Bus { get; }
            public RecordingBus()
            {
                Bus = new GameEventBus();
                Bus.SetDispatch((e, c) => Events.Add(e));
            }
            public int Count(GameEvent e)
            {
                int n = 0;
                foreach (var x in Events) if (x == e) n++;
                return n;
            }
        }

        private static GameInitializer NewGame(int areas = 1)
        {
            var game = new GameInitializer { DebugSeed = 833 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        /// <summary>把游戏的触发系统接到"记录总线"上，供断言 `OnDraw` 是否广播（与 `P3DrawFromBottomTests` 同款）。</summary>
        private static RecordingBus WireRecordingBus(GameInitializer game)
        {
            var rec = new RecordingBus();
            var registry = new TriggerRegistry(rec.Bus);
            rec.Bus.SetDispatch((e, c) =>
            {
                rec.Events.Add(e);
                registry.HandleEvent(e, c);
            });
            var emit = new TriggerEmitPoints(rec.Bus);
            game.TurnManager.SetTriggerSystem(registry, emit, rec.Bus);
            return rec;
        }

        private static PlayerCardData Load(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + fileName + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static PlayerCardData Probe(string uid, int cost)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost,
                CategoryFlag = CardCategory.Sorcery,
            };
            tmpl._effectsInjected = true;
            return tmpl;
        }

        /// <summary>把一张"牌库顶"探针放进某玩家的牌库顶（牌库约定：索引 0＝牌库顶）。</summary>
        private static CardInstance DeckTop(GameInitializer game, int playerId, string uid, int cost)
        {
            var card = game.CardManager.CreateCardInstance(Probe(uid, cost), playerId);
            game.ZoneManager.MoveToDeckTop(card, playerId);
            return card;
        }

        /// <summary>数值输入框桩：记录范围并按脚本回包（-1＝取消）。</summary>


        /// <summary>就位：把 JC083 放到场上并返回它的效果数据（来源卡＝该角色）。</summary>
        private static (CardInstance card, EffectData effect) Ready(GameInitializer game, int playerId)
        {
            var card = game.CardManager.CreateCardInstance(Load("JC083_ruizhidesifenkesi"), playerId);
            game.ZoneManager.MoveToArea(card, FirstArea(game), playerId);
            return (card, FindEffect(card.PlayerTemplate, "JC083_A_GuessTopDeckCost"));
        }

        private static string FirstArea(GameInitializer game)
        {
            var uids = game.AreaManager?.GetOrderedAreaUids();
            return (uids != null && uids.Count > 0) ? uids[0] : "AreaSlot_1";
        }

        // ==================== ① 结构 ====================

        public void TestChooseNumber_JC083结构()
        {
            var tmpl = Load("JC083_ruizhidesifenkesi");
            var e = FindEffect(tmpl, "JC083_A_GuessTopDeckCost");
            Assert.IsNotNull(e, "JC083 应有『选择数字 → 展示牌库顶』效果");
            Assert.AreEqual(EffectTiming.OnTurnStarted, e.Timing, "时机＝准备步骤");
            Assert.AreEqual("玩家选择", e.ValueExpr, "取值表达式＝玩家选择（K1 首次落地）");
            Assert.AreEqual(0, e.ValueMin, "A31：数字范围下限 0");
            Assert.AreEqual(20, e.ValueMax, "A31：数字范围上限 20");
            Assert.AreEqual(ActionVerb.RevealTopAndTakeIfCostIs, e.Actions[0].Verb, "动作＝展示库顶并按费用分流");
            Assert.AreEqual("$X", e.Actions[0].Args[0], "期望费用＝玩家所选数字（$X 占位符）");
        }

        // ==================== ② 费用相同 → 置入手牌且**不算抓牌** ====================

        public void TestChooseNumber_费用相同入手不算抓牌()
        {
            var game = NewGame();
            var rec = WireRecordingBus(game);
            var (card, effect) = Ready(game, 1);
            var top = DeckTop(game, 1, "TS_cn_top3", cost: 3);

            var gw = TestGateway.Install(game, new AutoAnswerGateway { NumberAnswer = 3 });

            int onDrawBefore = rec.Count(GameEvent.OnDraw);
            game.EffectEngine.ResolveEffect(effect, card, null, "", -1, -1, -1);

            Assert.AreEqual(1, gw.CountOf(Script.Net.ChoiceRequest.Kind.NumberInput), "弹了一次数值输入窗");
            Assert.AreEqual(0, gw.LastOf(Script.Net.ChoiceRequest.Kind.NumberInput)?.NumberMin, "窗口下限＝0（A31）");
            Assert.AreEqual(20, gw.LastOf(Script.Net.ChoiceRequest.Kind.NumberInput)?.NumberMax, "窗口上限＝20（A31）");
            Assert.AreEqual(CardZone.Hand, top.CurrentZone, "费用相同 → 库顶牌**置入手牌**");
            Assert.AreEqual(onDrawBefore, rec.Count(GameEvent.OnDraw), "**不算抓牌**：不广播 OnDraw");
        }

        // ==================== ③ 费用不同 → 置入牌库底 ====================

        public void TestChooseNumber_费用不同置入牌库底()
        {
            var game = NewGame();
            var (card, effect) = Ready(game, 1);
            int deckBefore = game.TurnManager.GetDeckOf(1).Count;
            var top = DeckTop(game, 1, "TS_cn_top4", cost: 4);      // 成为牌库顶（索引 0）
            int deckAfter = game.TurnManager.GetDeckOf(1).Count;

            var gw = TestGateway.Install(game, new AutoAnswerGateway { NumberAnswer = 7 });               // 与库顶费用 4 不同

            game.EffectEngine.ResolveEffect(effect, card, null, "", -1, -1, -1);

            var deck = game.TurnManager.GetDeckOf(1);
            Assert.AreEqual(1, gw.CountOf(Script.Net.ChoiceRequest.Kind.NumberInput), "弹窗被调用");
            Assert.AreEqual(deckAfter, deck.Count, "牌仍留在牌库（没有入手）");
            Assert.AreEqual(CardZone.Deck, top.CurrentZone, "费用不同 → 该牌留在牌库");
            Assert.AreEqual(top.UID, deck[deck.Count - 1].UID, "且被**置于牌库底**（库约定：索引 0＝顶）");
            Assert.AreEqual(deckBefore + 1, deck.Count, "牌库总数不变（前置探针仍在）");
        }

        // ==================== ④ 选择 0 是合法猜测（不适用"X=0 不发动"） ====================

        public void TestChooseNumber_选择0合法且照常结算()
        {
            var game = NewGame();
            var (card, effect) = Ready(game, 1);
            var top = DeckTop(game, 1, "TS_cn_top0", cost: 0);

            var gw = TestGateway.Install(game, new AutoAnswerGateway { NumberAnswer = 0 });

            game.EffectEngine.ResolveEffect(effect, card, null, "", -1, -1, -1);

            Assert.AreEqual(1, gw.CountOf(Script.Net.ChoiceRequest.Kind.NumberInput), "弹窗被调用");
            Assert.AreEqual(CardZone.Hand, top.CurrentZone,
                "X=0 是**合法猜测**（该卡的 X 是猜测值而非数量）→ 费用为 0 的库顶牌入手");
        }

        // ==================== ⑤ 取消 → 不发动 ====================

        public void TestChooseNumber_取消则不发动()
        {
            var game = NewGame();
            var (card, effect) = Ready(game, 1);
            var top = DeckTop(game, 1, "TS_cn_top1", cost: 1);

            var gw = TestGateway.Install(game, new AutoAnswerGateway { CancelAll = true });   // 回包＝取消
            int handBefore = game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;

            game.EffectEngine.ResolveEffect(effect, card, null, "", -1, -1, -1);

            Assert.AreEqual(1, gw.CountOf(Script.Net.ChoiceRequest.Kind.NumberInput), "弹窗被调用");
            Assert.AreEqual(CardZone.Deck, top.CurrentZone, "取消 → 效果不发动，牌库顶不变");
            Assert.AreEqual(handBefore, game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "没有牌进入手牌");
        }

        // ==================== ⑥ 无 UI → 不发动（fail-closed） ====================

        public void TestChooseNumber_无UI则不发动()
        {
            var game = NewGame();
            var (card, effect) = Ready(game, 1);
            var top = DeckTop(game, 1, "TS_cn_top9", cost: 9);
            TestGateway.Clear(game);   // 无 UI、无网关（headless 兜底）

            game.EffectEngine.ResolveEffect(effect, card, null, "", -1, -1, -1);

            Assert.AreEqual(CardZone.Deck, top.CurrentZone, "无 UI → 不发动，牌库顶不变");
            Assert.IsFalse(game.EffectEngine.HasPlayerChosenValue, "未残留玩家选择值");
        }

        // ==================== ⑦ 空牌库 → 无事发生（不崩） ====================

        public void TestChooseNumber_空牌库无事发生()
        {
            var game = NewGame();
            var (card, effect) = Ready(game, 1);
            // 清空该玩家牌库
            foreach (var c in new List<CardInstance>(game.ZoneManager.GetZoneCards(CardZone.Deck, 1)))
                game.ZoneManager.MoveToGraveyard(c, 1);
            Assert.AreEqual(0, game.ZoneManager.GetZoneCards(CardZone.Deck, 1).Count, "前置：牌库为空");

            var gw = TestGateway.Install(game, new AutoAnswerGateway { NumberAnswer = 2 });
            game.EffectEngine.ResolveEffect(effect, card, null, "", -1, -1, -1);   // 不抛异常即可

            Assert.AreEqual(1, gw.CountOf(Script.Net.ChoiceRequest.Kind.NumberInput), "仍先问数字");
        }

        // ==================== ⑧ 【S09·U02】边界 20 接受、越界拒绝（不夹取、不猜） ====================

        /// <summary>
        /// 裁定 **U02**：卡池中不存在费用超过 20 的卡，**保留 0～20**，不做无上限输入改造。
        /// 本用例钉住两件事：
        ///  · **上限 20 本身是可用的**（库顶费用 20 + 猜 20 ⇒ 入手）——否则"保留 20"只是声明；
        ///  · **越界回包被拒**（回 21 ⇒ 该效果不发动、库顶牌不动）。判据是 `chosen < min || chosen > max`
        ///    走"不发动"分支；若哪天改成 `Clamp`，21→20 会让费用 21 的库顶牌入手，这里会红。
        /// 夹具里刻意让库顶费用＝**21**：只有"越界未被夹取"时它才会留在牌库。
        /// </summary>
        [Scenario("SCN-JC083-A-BOUNDARY-0-20")]
        [Scenario("SCN-JC083-A-OUT-OF-RANGE-REJECTED")]
        public void TestChooseNumber_边界20接受越界被拒()
        {
            // ① 上限 20：费用 20 的库顶牌 + 猜 20 ⇒ 置入手牌
            var game = NewGame();
            var (card, effect) = Ready(game, 1);
            var top20 = DeckTop(game, 1, "TS_cn_top20", cost: 20);
            var gw20 = TestGateway.Install(game, new AutoAnswerGateway { NumberAnswer = 20 });

            game.EffectEngine.ResolveEffect(effect, card, null, "", -1, -1, -1);
            Assert.AreEqual(1, gw20.CountOf(Script.Net.ChoiceRequest.Kind.NumberInput), "弹了一次数值窗");
            Assert.AreEqual(20, gw20.LastOf(Script.Net.ChoiceRequest.Kind.NumberInput)?.NumberMax, "窗口上限＝20（U02）");
            Assert.AreEqual(CardZone.Hand, top20.CurrentZone, "猜 20 命中费用 20 ⇒ 入手（上限可用）");

            // ② 越界 21：同一套夹具里回 21 ⇒ 不发动（牌留在牌库，不夹取成 20）
            var game2 = NewGame();
            var (card2, effect2) = Ready(game2, 1);
            var top21 = DeckTop(game2, 1, "TS_cn_top21", cost: 21);
            int deckBefore = game2.TurnManager.GetDeckOf(1).Count;
            var gw21 = TestGateway.Install(game2, new AutoAnswerGateway { NumberAnswer = 21 });

            game2.EffectEngine.ResolveEffect(effect2, card2, null, "", -1, -1, -1);
            Assert.AreEqual(1, gw21.CountOf(Script.Net.ChoiceRequest.Kind.NumberInput), "窗口仍会先问");
            Assert.AreEqual(CardZone.Deck, top21.CurrentZone, "★越界回包 ⇒ 效果不发动（若直接采信 21，这里会红）");
            Assert.AreEqual(deckBefore, game2.TurnManager.GetDeckOf(1).Count, "牌库张数不变（没有入手）");
            Assert.IsFalse(game2.EffectEngine.HasPlayerChosenValue, "也没有把越界值残留成玩家选择值");

            // ③ 越界不被"夹取"：库顶费用 20 + 回 21，若实现改成 clamp(21→20) 就会入手，故必须留在牌库。
            var game3 = NewGame();
            var (card3, effect3) = Ready(game3, 1);
            var top20b = DeckTop(game3, 1, "TS_cn_top20b", cost: 20);
            var gw21b = TestGateway.Install(game3, new AutoAnswerGateway { NumberAnswer = 21 });

            game3.EffectEngine.ResolveEffect(effect3, card3, null, "", -1, -1, -1);
            Assert.AreEqual(CardZone.Deck, top20b.CurrentZone,
                "★越界不得被夹取成 20（改成 Clamp 时这里会红）");
        }
    }
}
