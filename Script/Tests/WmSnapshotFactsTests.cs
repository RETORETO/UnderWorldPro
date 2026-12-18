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
    /// 【WM 十问·S01~S03·2026-11-28】共享快照消费缺口：**触发那一刻的控制者/地区**必须与放置归属同源。
    ///
    /// 三处断点（复核报告 §3）：
    ///  · S01 WM025：集合落点「本方角色所在地区」的**筛选**读实时 `ControllerId`，
    ///    而 `PlaceToken` 的**放置归属**已改读触发快照 ⇒ 一个动作里两个基准（夺控后筛新主、放旧主）。
    ///  · S02 WM060：八段计数的**阵营/地区**基线与 `PlaceToken` 缺省落点读实时值 ⇒ 换区/夺控后
    ///    「本地区的其他本方罪犯」人数与落点一起错。
    ///  · S03 WM074：`Predict` 缺省座位与 `PlaceCounter{"…","己方秘社"}` 的席位选择读实时值 ⇒
    ///    响应期夺控后预测窗开给新主、【暴露】放进新主秘社。
    ///
    /// 全部用例走**生产入口**：准备步骤发点（`EmitPoints.OnTurnStarted`）→ 收集 → 入栈 → `Settle`，
    /// 触发后再用合法出口（`ZoneManager.ChangeController` / `MoveToArea`）改变局面，验证结算读的是快照。
    /// </summary>
    public class WmSnapshotFactsTests : TestRunner
    {
        // ==================== 装配 ====================

        private static GameInitializer GameWithAreas(int areaCount)
        {
            var g = new GameInitializer { DebugSeed = 20261128 };
            g.InitializeAll();
            g.StartMatch();
            g.PlayerActionService.SetupInitialAreas(areaCount);
            g.TurnManager.SetTriggerView(new EnterAllTriggerView());
            TestGateway.Install(g, new AutoAnswerGateway());
            g.TurnManager.FirstPlayerId = 1;
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            g.TurnManager.PriorityPlayerId = 1;
            return g;
        }

        private static void EmitPrepareStep(GameInitializer g)
        {
            Assert.IsNotNull(g.TurnManager.EmitPoints, "触发发点必须已装配");
            g.TurnManager.EmitPoints.OnTurnStarted();
        }

        private static PlayerCardData ProbeWith(string uid, params EffectData[] effects)
        {
            var t = JzWmFixture.Probe(uid);
            foreach (var e in effects) t.EffectDataList.Add(e);
            return t;
        }

        /// <summary>准备步骤触发（真实发点可收集）：把 `actions` 原样作为动作表。</summary>
        private static EffectData PrepareStep(string id, string valueExpr, params EffectAction[] actions)
        {
            var e = new EffectData
            {
                EffectId = id,
                Timing = EffectTiming.OnTurnStarted,
                Scope = ZoneScope.AreaZone,
                Forced = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>(),
            };
            if (!string.IsNullOrEmpty(valueExpr)) e.ValueExpr = valueExpr;
            foreach (var a in actions) e.Actions.Add(a);
            return e;
        }

        private static StackEntry EntryOf(GameInitializer g, CardInstance card)
            => g.StackManager.Entries.FirstOrDefault(e => e.SourceCardUid == card.UID);

        private static int CouncilCount(GameInitializer g, int pid, string mark)
        {
            var council = CouncilMarks.GetCouncil(g.ZoneManager, pid);
            if (council?.Counters == null) return 0;
            return council.Counters.TryGetValue(mark, out int n) ? n : 0;
        }

        [Scenario("SCN-WM049-SCORE-DESTINATION-USES-TRIGGER-CONTROLLER")]
        public void TestWM049_入栈后来源改控仍进入触发时控制者计分区()
        {
            var game = GameWithAreas(2);
            var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM049_dengtakanhuren"), 1);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 3);
            EmitPrepareStep(game);
            var entry = EntryOf(game, source);
            Assert.IsNotNull(entry, "实卡准备步骤能力已入栈");

            TakeControlWithoutChangingVersion(game, source);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.ScoreZone, source.CurrentZone);
            Assert.IsTrue(game.ZoneManager.GetZoneCards(CardZone.ScoreZone, 1).Contains(source),
                "计分落点读入栈的控制者，不能读此刻的操控者");
            Assert.IsFalse(game.ZoneManager.GetZoneCards(CardZone.ScoreZone, 2).Contains(source));
        }

        [Scenario("SCN-WM049-SCORE-RECHECKS-TRIGGER-COUNCIL-MARKS")]
        public void TestWM049_结算重新读取原控制者的隐秘数量()
        {
            var game = GameWithAreas(2);
            var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM049_dengtakanhuren"), 1);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 3);
            EmitPrepareStep(game);
            Assert.IsNotNull(EntryOf(game, source), "前置：达到条件已入栈");

            CouncilMarks.Remove(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Secret, 3);
            TakeControlWithoutChangingVersion(game, source);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, source.CurrentZone, "原控制者未达三枚，不兑现");
            Assert.IsFalse(game.ZoneManager.GetZoneCards(CardZone.ScoreZone, 2).Contains(source));
        }

        public void Test本方秘社标志比较优先读结算控制者且保留无覆盖查询()
        {
            var game = GameWithAreas(2);
            var source = JzWmFixture.Field(game, JzWmFixture.Probe("council_comparison"), 2);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 3);
            var engine = game.EffectEngine;
            Assert.IsTrue(engine.EvaluateCondition("CouncilMarkEquals", source, null, param: "隐秘,3", effectController: 1));
            Assert.IsTrue(engine.EvaluateCondition("CouncilMarkAtLeast", source, null, param: "隐秘,3", effectController: 1));
            Assert.IsFalse(engine.EvaluateCondition("CouncilMarkBelow", source, null, param: "隐秘,3", effectController: 1));
            Assert.IsTrue(engine.EvaluateCondition("CouncilMarkEquals", source, null, param: "隐秘,0"));
            Assert.IsFalse(engine.EvaluateCondition("CouncilMarkAtLeast", source, null, param: "隐秘,3"));
            Assert.IsTrue(engine.EvaluateCondition("CouncilMarkBelow", source, null, param: "隐秘,3"));
        }

        [Scenario("SCN-ZHWM026-PREP-KEEPS-EFFECT-CONTROLLER")]
        public void TestZHWM026_响应期间初拥夺控仍按原敌方实时手牌转变()
        {
            foreach (bool opponentGainsCard in new[] { false, true })
            {
                var game = GameWithAreas(2);
                var source = PrepareGwyTrigger(game);
                if (opponentGainsCard)
                {
                    AddHandCard(game, 2, "wm026_response_card");
                    game.TurnManager.ReturnCardToDeck(game.CardManager.GetHandCardsByOwner(1).First(), 1, toTop: false);
                    Assert.AreEqual(4, game.CardManager.GetHandCardsByOwner(2).Count);
                    Assert.AreEqual(3, game.CardManager.GetHandCardsByOwner(1).Count);
                }

                TakeControlWithoutChangingVersion(game, source);
                Assert.IsTrue(source.IsTransformed, "持续夺控不使背面复原");
                JzWmFixture.Settle(game);
                Assert.AreEqual(opponentGainsCard, source.IsTransformed,
                    "对手席位取触发控制者，手牌数量取结算时的实际值");
            }
        }

        [Scenario("SCN-ZHWM026-PREP-REJECTS-CHANGED-SOURCE-VERSION")]
        public void TestZHWM026_旧背面入栈后来源恢复正面不能再次转到背面()
        {
            var game = GameWithAreas(2);
            var source = PrepareGwyTrigger(game);
            game.TurnManager.ReturnCardToDeck(game.CardManager.GetHandCardsByOwner(1).First(), 1, toTop: false);
            int version = source.VersionId;
            game.ZoneManager.ChangeController(source, 2);
            Assert.AreEqual(2, source.ControllerId);
            Assert.AreEqual(version, source.VersionId, "夺控不影响当时入栈的版本");
            Assert.IsTrue(source.IsTransformed, "夺控不改变当前卡面");
            source.BumpVersion();
            Assert.AreNotEqual(version, source.VersionId);
            Assert.IsFalse(source.IsTransformed, "真正变版才复原来源");
            JzWmFixture.Settle(game);
            Assert.IsFalse(source.IsTransformed, "旧背面效果不能重新翻回背面");
        }

        [Scenario("SCN-ZHWM026-PREP-HAND-THRESHOLD-AND-DECLINE")]
        public void TestZHWM026_准备时三张含边界可选择且四张不收集()
        {
            foreach (var (opponentHand, decline) in new[] { (3, false), (3, true), (4, false) })
            {
                var game = GameWithAreas(2);
                var source = CreateGwyBack(game, opponentHand);
                var gateway = TestGateway.Install(game, new AutoAnswerGateway { DeclineTriggerOrder = decline });
                EmitPrepareStep(game);
                var order = gateway.LastOf(Script.Net.ChoiceRequest.Kind.SelectTriggerOrder);
                if (opponentHand == 3)
                {
                    Assert.IsNotNull(order);
                    int index = order.OptionUids.IndexOf(source.UID);
                    Assert.IsTrue(index >= 0);
                    Assert.IsFalse(order.OptionForced[index], "背面触发注明可以转变");
                    Assert.AreEqual(!decline, EntryOf(game, source) != null);
                }
                else
                {
                    Assert.IsNull(order);
                    Assert.IsNull(EntryOf(game, source));
                }
                JzWmFixture.Settle(game);
                Assert.AreEqual(decline || opponentHand == 4, source.IsTransformed);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        private static CardInstance PrepareGwyTrigger(GameInitializer game)
        {
            var source = CreateGwyBack(game, 3);
            EmitPrepareStep(game);
            var entry = EntryOf(game, source);
            Assert.IsNotNull(entry, "敌方 3 张手牌，真背面准备步骤效果已入栈");
            Assert.AreEqual("ZHWM026_2_PrepTransformIfOpponentHandLe3", entry.EffectDataEffect?.EffectId);
            return source;
        }

        private static CardInstance CreateGwyBack(GameInitializer game, int opponentHand)
        {
            for (int seat = 1; seat <= 2; seat++)
            {
                foreach (var card in game.CardManager.GetHandCardsByOwner(seat).ToArray())
                    game.TurnManager.ReturnCardToDeck(card, seat, toTop: false);
                int required = seat == 1 ? 4 : opponentHand;
                for (int i = 0; i < required; i++)
                    AddHandCard(game, seat, $"wm026_hand_{seat}_{i}");
                Assert.AreEqual(required, game.CardManager.GetHandCardsByOwner(seat).Count);
            }

            var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM026_guniweier"), 1);
            Assert.IsTrue(game.CardManager.TransformCard(source));
            return source;
        }

        private static void TakeControlWithoutChangingVersion(GameInitializer game, CardInstance source)
        {
            int version = source.VersionId;
            var attachment = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC036_chuyong"), 2);
            game.ZoneManager.AttachAndRegister(attachment, source);
            Assert.AreEqual(2, source.ControllerId, "初拥的持续夺控已生效");
            Assert.AreEqual(version, source.VersionId, "持续夺控保持同一版本");
        }

        private static void AddHandCard(GameInitializer game, int seat, string id)
        {
            var card = game.CardManager.CreateCardInstance(JzWmFixture.Probe(id), seat);
            game.ZoneManager.MoveToHand(card, seat);
        }

        // ==================== S01 WM025 ====================

        /// <summary>
        /// 【S01】WM025 触发「在每个有本方吸血鬼角色的地区上放置一个本方势力标志」：
        /// 筛选基准必须是**触发控制者**，不能是结算时的实时控制者。
        ///
        /// 判别力（回退 `ResolveTokenPlacementAreas` 的 `int pid = EffectController(source)`）：
        /// 触发后 B 夺控来源 ⇒ 实时基准会把"本方"读成 B，于是只在 a1（B 的吸血鬼）放标志、且记在 B 名下 ⇒ 红。
        /// </summary>
        [Scenario("SCN-WM025-COLLECTION-BASE-AT-TRIGGER")]
        public void TestWM025_集合落点按触发控制者筛选()
        {
            var g = GameWithAreas(2);
            string a0 = JzWmFixture.Area(g, 0), a1 = JzWmFixture.Area(g, 1);

            // A 的吸血鬼在 a0（与来源同区）；B 的吸血鬼在 a1 —— 两边分处不同地区
            var probe = JzWmFixture.Field(g, ProbeWith("probe_wm025_marks",
                    PrepareStep("P_WM025", null, new EffectAction
                    {
                        Verb = ActionVerb.PlaceToken,
                        // [类型, 数量, 去重标签, 集合落点, 子类别过滤] —— 与 WM025_3 逐字同形
                        Args = new Array<string> { "势力标志", "1", "", "本方角色所在地区", "吸血鬼" },
                    })), 1, 0);
            JzWmFixture.Field(g, JzWmFixture.Probe("p_a_vamp", "吸血鬼"), 1, 0);
            JzWmFixture.Field(g, JzWmFixture.Probe("p_b_vamp", "吸血鬼"), 2, 1);

            EmitPrepareStep(g);
            var entry = EntryOf(g, probe);
            Assert.IsNotNull(entry, "准备步骤触发必须经生产入口进堆叠");
            Assert.AreEqual(1, entry.StackEffect?.ControllerId, "前置：条目记录触发控制者 A");

            // 触发之后、结算之前夺控（合法出口）
            g.ZoneManager.ChangeController(probe, 2);
            Assert.AreEqual(2, probe.ControllerId, "前置：B 已夺控来源");

            JzWmFixture.Settle(g);
            Assert.AreEqual(1, g.AreaManager.GetPowerMark(a0, 1),
                "★筛选基准＝触发控制者 A：A 的吸血鬼在 a0 ⇒ 只有 a0 得到 A 的标志");
            Assert.AreEqual(0, g.AreaManager.GetPowerMark(a1, 2),
                "★不能按实时控制者 B 去数 B 的吸血鬼（a1）并放给 B");
            Assert.AreEqual(0, g.AreaManager.GetPowerMark(a0, 2), "也不能把 a0 的标志记到 B 名下");
        }

        // ==================== S02 WM060 ====================

        /// <summary>
        /// 【S02】WM060 现身触发：「在本地区上放置X个本方势力标志，X＝本地区的其他本方罪犯数量之和」。
        /// 计数基准（谁/哪个地区）与缺省落点都必须是**触发那一刻**的事实。
        ///
        /// 判别力：
        ///  · 回退 `ScopedZoneCountRule` 的 `self`/`本地区` 快照 ⇒ ③ 换区后数到 a1 的 0 人（X=0 不发动）⇒ 红；
        ///  · 回退 `ResolveTokenPlacementArea` 缺省落点 ⇒ ② 标志落到新地区 a1 ⇒ 红。
        /// </summary>
        [Scenario("SCN-WM060-COUNT-AND-LANDING-AT-TRIGGER")]
        public void TestWM060_区域计数与缺省落点按触发快照()
        {
            const string eid = "P_WM060";
            var effect = () => PrepareStep(eid, "计数:区域:争夺区:角色:自己:罪犯:本地区:排除自身",
                new EffectAction
                {
                    Verb = ActionVerb.PlaceToken,
                    // Args[1]＝$X，Args[2] 空 ⇒ 缺省落点＝来源所在地区（与 WM060_2 逐字同形）
                    Args = new Array<string> { "势力标志", "$X" },
                });

            // ① 基线：来源留场 ⇒ X＝a0 的 1 名其他本方罪犯
            {
                var g = GameWithAreas(2);
                string a0 = JzWmFixture.Area(g, 0);
                var probe = JzWmFixture.Field(g, ProbeWith("probe_wm060_base", effect()), 1, 0);
                JzWmFixture.Field(g, JzWmFixture.Probe("p_a_crim", "罪犯"), 1, 0);
                EmitPrepareStep(g);
                Assert.IsNotNull(EntryOf(g, probe), "基线：准备步骤触发入栈");
                JzWmFixture.Settle(g);
                Assert.AreEqual(1, g.AreaManager.GetPowerMark(a0, 1), "基线：X=1 ⇒ a0 上 A 得 1 枚");
            }

            // ② 结算前换地区：来源从 a0 移到 a1（a1 没有本方罪犯）⇒ 人数与落点都必须是 a0
            {
                var g = GameWithAreas(2);
                string a0 = JzWmFixture.Area(g, 0), a1 = JzWmFixture.Area(g, 1);
                var probe = JzWmFixture.Field(g, ProbeWith("probe_wm060_move", effect()), 1, 0);
                JzWmFixture.Field(g, JzWmFixture.Probe("p_a_crim", "罪犯"), 1, 0);
                JzWmFixture.Field(g, JzWmFixture.Probe("p_b_crim", "罪犯"), 2, 1);

                EmitPrepareStep(g);
                Assert.IsNotNull(EntryOf(g, probe), "触发入栈");
                g.ZoneManager.MoveToArea(probe, a1, 1);
                Assert.AreEqual(a1, probe.ZoneDetailId, "前置：来源已换到 a1");

                JzWmFixture.Settle(g);
                Assert.AreEqual(0, g.AreaManager.GetPowerMark(a1, 1),
                    "★不能跟着来源的实时位置落到 a1（缺省落点＝触发时刻的地区）");
                Assert.AreEqual(1, g.AreaManager.GetPowerMark(a0, 1),
                    "★人数按触发时刻的 a0（1 名其他本方罪犯），落点也是 a0");
            }

            // ③ 结算前夺控：来源转给 B ⇒ 计数仍按 A（触发控制者）在 a0 的罪犯，标志也记 A
            {
                var g = GameWithAreas(2);
                string a0 = JzWmFixture.Area(g, 0), a1 = JzWmFixture.Area(g, 1);
                var probe = JzWmFixture.Field(g, ProbeWith("probe_wm060_steal", effect()), 1, 0);
                JzWmFixture.Field(g, JzWmFixture.Probe("p_a_crim", "罪犯"), 1, 0);
                // B 在 a0 放 3 名罪犯：若按实时控制者计数会得到 3（而不是 A 的 1）
                JzWmFixture.Field(g, JzWmFixture.Probe("p_b_c1", "罪犯"), 2, 0);
                JzWmFixture.Field(g, JzWmFixture.Probe("p_b_c2", "罪犯"), 2, 0);
                JzWmFixture.Field(g, JzWmFixture.Probe("p_b_c3", "罪犯"), 2, 0);
                _ = a1;

                EmitPrepareStep(g);
                Assert.IsNotNull(EntryOf(g, probe), "触发入栈");
                g.ZoneManager.ChangeController(probe, 2);
                Assert.AreEqual(2, probe.ControllerId, "前置：B 已夺控来源");

                JzWmFixture.Settle(g);
                Assert.AreEqual(1, g.AreaManager.GetPowerMark(a0, 1),
                    "★计数基准＝触发控制者 A ⇒ X=1（A 在 a0 的 1 名其他罪犯）");
                Assert.AreEqual(0, g.AreaManager.GetPowerMark(a0, 2),
                    "★不能数到 B 的 3 名罪犯并把 3 枚标志记给 B");
            }
        }

        // ==================== S03 WM074 ====================

        /// <summary>
        /// 【S03】WM074「行动1，横置：预测1。在本方秘社上放置一个【暴露】」：
        /// 预测窗的座位与【暴露】的秘社都必须是**发动那一刻**的席位。
        ///
        /// 判别力：回退 `Predict` 缺省座位 / `PlaceCounterOnCouncilSet` 的 `self` ⇒
        /// 触发后 B 夺控来源，预测请求的 `PlayerId` 变成 2、【暴露】进 B 的秘社 ⇒ 两段红。
        /// </summary>
        [Scenario("SCN-WM074-PREDICT-AND-COUNCIL-AT-TRIGGER")]
        public void TestWM074_预测席位与秘社放置按触发控制者()
        {
            var g = GameWithAreas(2);
            var gateway = TestGateway.Install(g, new AutoAnswerGateway());
            var probe = JzWmFixture.Field(g, ProbeWith("probe_wm074_predict",
                    PrepareStep("P_WM074", null,
                        new EffectAction { Verb = ActionVerb.Predict, Args = new Array<string> { "1" } },
                        new EffectAction
                        {
                            Verb = ActionVerb.PlaceCounter,
                            Args = new Array<string> { CouncilMarks.Exposed, "1", "己方秘社" },
                        })), 1, 0);

            EmitPrepareStep(g);
            var entry = EntryOf(g, probe);
            Assert.IsNotNull(entry, "准备步骤触发入栈");
            Assert.AreEqual(1, entry.StackEffect?.ControllerId, "前置：条目记录触发控制者 A");

            g.ZoneManager.ChangeController(probe, 2);
            Assert.AreEqual(2, probe.ControllerId, "前置：B 已夺控来源");

            JzWmFixture.Settle(g);

            var predictReq = gateway.LastOf(Script.Net.ChoiceRequest.Kind.Prediction);
            Assert.IsNotNull(predictReq, "预测必须走生产请求（有网关 ⇒ 下发 Prediction）");
            Assert.AreEqual(1, predictReq.PlayerId,
                "★预测窗必须开给**发动那一刻**的席位 A（不是夺控后的 B）");
            Assert.AreEqual(1, CouncilCount(g, 1, CouncilMarks.Exposed),
                "★【暴露】进 A 的秘社（发动那一刻的「本方秘社」）");
            Assert.AreEqual(0, CouncilCount(g, 2, CouncilMarks.Exposed),
                "★不能按实时控制者放进 B 的秘社");
        }
    }
}
