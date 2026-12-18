using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【B3-1 身份锁·2026-11-26】`RequireSourceVersionUnchanged` 在本批四张卡上的真实证据。
    ///
    /// 为什么必须新写：这四张卡原有用例是「读 `EffectData` 字段 + 手工 `ResolveEffect`」，
    /// 证明的是**写法对**。身份锁的真实语义是「**结算时**来源版本变了就整条不结算」——
    /// 如果收集侧压根没收到、或者 `sourceVersionId` 在途中被丢成 -1（`BtSourceLockReproTests`
    /// 记录的 P03 缺陷形态），结构断言一条都不会红。
    ///
    /// 本类的两个判别点：
    ///  · **机动**（JZ047 正面 / ZHWM048 背面）：真实 `ManeuverTrigger` 事件经 `TriggerRegistry` 收集出条目，
    ///    再用**真实版本号**结算 ⇒ 会移动；**版本已变**再结算 ⇒ 一步都不动。
    ///  · **WM048 快速行动1：转变**：真实激活（付费＋不横置）⇒ 同一实例换面到 ZHWM048；
    ///    没钱时整次被拒且不换面。
    /// </summary>
    public class Sys03VersionLockTests : TestRunner
    {
        // ==================== ① 机动：真实收集 + 版本锁 ====================

        /// <summary>
        /// 用真实 `GameEventBus` + `TriggerRegistry` 收集一次机动（与 `DoPreCombat` 同一个事件与同一套收集逻辑），
        /// 入栈交给 `TurnManager` 自己的 `RunTriggerPhase`（反射取，和夹具取 `ResolveStackTop` 同一手法）——
        /// 这样条目会带上真实 `SourceVersionId`，版本锁才有判据。
        /// </summary>
        private static void EmitManeuver(GameInitializer g, params CardInstance[] cards)
        {
            var bus = new GameEventBus();
            var phase = typeof(TurnManager).GetMethod("RunTriggerPhase",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
                null, new[] { typeof(List<StackEffectInstance>), typeof(System.Action) }, null);
            Assert.IsNotNull(phase, "缺 `TurnManager.RunTriggerPhase(List,Action)` —— 收集无法入栈");
            var registry = new TriggerRegistry(bus)
            {
                EffectEngineRef = g.EffectEngine,
                GetAllInstances = () => cards.ToList(),
                RunTriggerPhase = list => phase.Invoke(g.TurnManager, new object[] { list, null }),
            };
            Assert.IsNotNull(registry, "收集器不得为空");
            bus.Emit(GameEvent.ManeuverTrigger, new TriggerContext { TargetAreaId = JzWmFixture.Area(g, 0) });
        }

        /// <summary>
        /// 只收集、不入栈：用于观察「条目长什么样」（是否带版本锁、动作是不是移动）。
        /// </summary>
        private static List<StackEffectInstance> CollectManeuver(GameInitializer g, params CardInstance[] cards)
        {
            var bus = new GameEventBus();
            var found = new List<StackEffectInstance>();
            var registry = new TriggerRegistry(bus)
            {
                EffectEngineRef = g.EffectEngine,
                GetAllInstances = () => cards.ToList(),
                RunTriggerPhase = list => found.AddRange(list),
            };
            bus.Emit(GameEvent.ManeuverTrigger, new TriggerContext { TargetAreaId = JzWmFixture.Area(g, 0) });
            return found;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string id)
        {
            foreach (var e in tmpl.EffectDataList) if (e.EffectId == id) return e;
            Assert.IsTrue(false, "缺效果 " + id);
            return null;
        }

        [Scenario("SCN-JZ047-MANEUVER-REAL-MOVE")]
        [Scenario("SCN-ZHWM048-MANEUVER-REAL-MOVE")]
        public void Test机动_真实收集出条目并在版本变化后跳过移动()
        {
            var cases = new[]
            {
                ("JZ", "JZ047_leiniao", "JZ047_2_Maneuver", "雷鸟"),
                ("WM", "ZHWM048_lindongzhifengyingdila", "ZHWM048_1_StealthManeuver", "英迪拉背面"),
            };
            foreach (var (pack, uid, effectId, label) in cases)
            {
                // ---- 甲：来源未变 ⇒ 真的移动到选定的另一地区 ----
                var g = JzWmFixture.Game();
                TestGateway.InstallAny(g, new PendingGateway());
                // ZHWM048 的机动带「本方秘社【隐秘】≥1」前提 ⇒ 不给标志就压根不收集
                if (pack == "WM") CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
                var tmpl = JzWmFixture.Load(pack, uid);
                var card = JzWmFixture.Field(g, tmpl, 1, 0);
                Assert.IsNotNull(FindEffect(tmpl, effectId), $"{label}：模板必须有这条机动效果");
                var area0 = card.ZoneDetailId;

                var got = CollectManeuver(g, card);
                Assert.AreEqual(1, got.Count, $"{label}：对抗前窗口必须收集出**一条**机动（实际 {got.Count}）");
                Assert.IsTrue(got[0].EffectDataRef != null && got[0].EffectDataRef.EffectId == effectId,
                    $"{label}：收集到的条目必须是这张卡自己的机动");
                Assert.IsTrue(got[0].EffectDataRef.RequireSourceVersionUnchanged,
                    $"{label}：机动条目必须带来源版本锁（否则离场后还会移动）");
                Assert.AreEqual(ActionVerb.Move, got[0].EffectDataRef.Actions[0].Verb,
                    $"{label}：机动的动作是**移动**，不是别的");

                EmitManeuver(g, card);
                Assert.IsFalse(g.StackManager.IsEmpty, $"{label}：机动条目必须真的入栈");
                JzWmFixture.Settle(g);
                Assert.AreNotEqual(area0, card.ZoneDetailId,
                    $"{label}：来源未变 ⇒ 真的移动到选定地区（版本锁不得误杀）");

                // ---- 乙：来源已换身份 ⇒ 一步都不动 ----
                var g2 = JzWmFixture.Game();
                TestGateway.InstallAny(g2, new PendingGateway());
                if (pack == "WM") CouncilMarks.Add(g2.ZoneManager, g2.CardManager, 1, CouncilMarks.Secret, 1);
                var tmpl2 = JzWmFixture.Load(pack, uid);
                var card2 = JzWmFixture.Field(g2, tmpl2, 1, 0);
                var area = card2.ZoneDetailId;
                EmitManeuver(g2, card2);
                Assert.IsFalse(g2.StackManager.IsEmpty, $"{label}：前置——机动已入栈");
                int versionAtPush = card2.VersionId;
                card2.SetCovert(true);                       // 结算前翻面＝身份已变（规则书：翻面即旧目标丢失）
                Assert.IsTrue(card2.VersionId > versionAtPush, $"{label}：前置——翻面必须刷新版本号");
                JzWmFixture.Settle(g2);
                Assert.AreEqual(area, card2.ZoneDetailId,
                    $"{label}：★版本已变 ⇒ 结算整条跳过，角色不得移动（身份锁的唯一意义）");
            }
        }

        // ==================== ② WM048 快速行动1：转变 ====================

        private static void Priority(GameInitializer g, int pid)
        {
            g.TurnManager.FirstPlayerId = pid;
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            g.TurnManager.PriorityPlayerId = pid;
        }

        [Scenario("SCN-WM048-STALE-TRANSFORM-LIFO")]
        [Scenario("SCN-ZHWM048-STALE-TRANSFORM-LIFO")]
        public void TestWM048_两面重复发动只有先结算的一条转变()
        {
            foreach (bool fromBack in new[] { false, true })
            {
                var game = BtFixture.Game();
                var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM048_lindongzhifengyingdila"));
                if (fromBack) Assert.IsTrue(game.CardManager.TransformCard(source));
                var effect = BtFixture.Effect(source, (fromBack ? "ZHWM048" : "WM048") + "_2_QuickTransform");
                int version = source.VersionId;
                int mana = game.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, effect, null));
                if (game.TurnManager.PriorityPlayerId == 2) game.PlayerActionService.Pass(2);
                Assert.AreEqual(1, game.TurnManager.PriorityPlayerId);
                Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, effect, null));
                Assert.AreEqual(2, game.StackManager.Entries.Count(e => e.SourceCardUid == source.UID
                    && e.SourceVersionId == version), "两次发动都锁同一版本");
                Assert.AreEqual(mana - 2, game.PlayerManager.GetAvailableMana(1));

                JzWmFixture.Invoke(game, "ResolveStackTop");
                Assert.AreEqual(!fromBack, source.IsTransformed);
                Assert.AreNotEqual(version, source.VersionId);
                int afterFirst = source.VersionId;
                JzWmFixture.Settle(game);
                Assert.AreEqual(!fromBack, source.IsTransformed, "下层旧面能力不能把新面转回去");
                Assert.AreEqual(afterFirst, source.VersionId);
                Assert.AreEqual(mana - 2, game.PlayerManager.GetAvailableMana(1), "已支付代价不退还");
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-WM004-FLICKER-STALE-SOURCE")]
        public void TestWM004_响应闪烁换版后旧闪烁不重复执行() => AssertWm004StaleSource(false);

        [Scenario("SCN-WM004-BOUNCE-STALE-SOURCE")]
        public void TestWM004_响应闪烁换版后旧回手不处理新身份() => AssertWm004StaleSource(true);

        private static void AssertWm004StaleSource(bool bounce)
        {
            var game = BtFixture.Game();
            var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM004_xiangweizhuanhuashi"));
            var cost = BtFixture.Hand(game, "WM005_jiangongshijie");
            TestGateway.InstallAny(game, new AutoAnswerGateway { PreferUid = cost.UID });
            var effect = BtFixture.Effect(source, bounce ? "WM004_3_QuickDiscardReturnSelf" : "WM004_2_QuickFlickerSelf");
            int version = source.VersionId;
            int mana = game.PlayerManager.GetAvailableMana(1);
            var activation = game.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID, effect.EffectId, null, -1);
            Assert.IsTrue(activation.IsCompletedSuccessfully && activation.Result);
            Assert.AreEqual(version, game.StackManager.Entries.Single(e => e.SourceCardUid == source.UID).SourceVersionId);
            Assert.AreEqual(bounce ? CardZone.Graveyard : CardZone.Hand, cost.CurrentZone);
            Assert.AreEqual(mana - (bounce ? 0 : 2), game.PlayerManager.GetAvailableMana(1));

            if (game.TurnManager.PriorityPlayerId == 2) game.PlayerActionService.Pass(2);
            var response = BtFixture.Hand(game, "JZ005_shanshuo");
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, response.UID, null, source.UID));
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.AreEqual(CardZone.Graveyard, response.CurrentZone);
            int afterResponse = source.VersionId;
            Assert.AreNotEqual(version, afterResponse);
            JzWmFixture.Settle(game);

            Assert.AreEqual(afterResponse, source.VersionId, "旧能力不能处理闪烁后留下的新版本");
            Assert.AreEqual(CardZone.AreaZone, source.CurrentZone);
            Assert.AreEqual(bounce ? CardZone.Graveyard : CardZone.Hand, cost.CurrentZone);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
        }

        [Scenario("SCN-WM013-MOVE-STALE-SOURCE-KEEP-ALLY")]
        [Scenario("SCN-WM013-MOVE-STALE-ALLY-KEEP-SOURCE")]
        public void TestWM013_只跳过已换版的移动对象()
        {
            foreach (string changed in new[] { "", "来源", "同伴" })
            {
                var game = BtFixture.Game();
                var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM013_zhihuichejiubao"));
                var ally = JzWmFixture.Field(game, JzWmFixture.Probe("wm013_move_ally"));
                string origin = source.ZoneDetailId;
                string destination = JzWmFixture.Area(game, 1);
                var effect = BtFixture.Effect(source, "WM013_3_MoveSelfAndAllyToAdjacent");
                Assert.IsTrue(game.EffectEngine.ActivateAbility(source, effect, ally, -1, null, destination));
                Assert.IsTrue(source.IsTapped);
                BtFixture.AssertStacked(game, source);

                if (changed.Length > 0)
                {
                    var changedCard = changed == "来源" ? source : ally;
                    int version = changedCard.VersionId;
                    if (game.TurnManager.PriorityPlayerId == 2) game.PlayerActionService.Pass(2);
                    var response = BtFixture.Hand(game, "JZ005_shanshuo");
                    Assert.IsTrue(game.PlayerActionService.PlayCard(1, response.UID, null, changedCard.UID));
                    JzWmFixture.Invoke(game, "ResolveStackTop");
                    Assert.AreEqual(CardZone.Graveyard, response.CurrentZone);
                    Assert.AreNotEqual(version, changedCard.VersionId);
                }
                JzWmFixture.Settle(game);
                Assert.AreEqual(changed == "同伴" ? origin : destination, ally.ZoneDetailId, "只移动仍合法的同伴");
                Assert.AreEqual(changed == "来源" ? origin : destination, source.ZoneDetailId,
                    "同伴换版时指挥车仍移动，指挥车换版本身才不移动");
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-WM039-STALE-SOURCE-KEEPS-COUNCIL-ACTION")]
        public void TestWM039_响应闪烁后仍移除暴露但不向新版本授予黑眼()
        {
            var game = BtFixture.Game();
            var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM039_PSCjingshenfenxishi"));
            var ability = BtFixture.Effect(source, "WM039_2_RemoveExposedGainBlackEye");
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            CouncilMarks.Add(council, game.CardManager, CouncilMarks.Exposed, 2);
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, ability, null));
            int version = source.VersionId;

            if (game.TurnManager.PriorityPlayerId == 2) game.PlayerActionService.Pass(2);
            var response = BtFixture.Hand(game, "JZ005_shanshuo");
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, response.UID, null, source.UID));
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.AreEqual(CardZone.Graveyard, response.CurrentZone);
            Assert.AreNotEqual(version, source.VersionId);
            Assert.IsFalse(source.HasIcon("黑眼"));
            JzWmFixture.Settle(game);

            Assert.AreEqual(1, CouncilMarks.CountOn(council, CouncilMarks.Exposed), "先行移除暴露仍结算");
            Assert.IsFalse(source.HasIcon("黑眼"), "旧条目不得向闪烁后的新版本授予黑眼");
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
        }

        [Scenario("SCN-WM076-ENTRY-CONTROL-LOCKS-SOURCE")]
        public void TestWM076_真实进场夺控只处理原版本且不能夺控墓地的卧底()
        {
            foreach (bool respond in new[] { false, true })
            {
                var game = BtFixture.Game();
                var source = BtFixture.Hand(game, "WM076_wodi");
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, source.UID, JzWmFixture.Area(game)));
                JzWmFixture.Invoke(game, "ResolveStackTop");
                var entry = game.StackManager.Entries.Single(e => e.SourceCardUid == source.UID);
                Assert.AreEqual("WM076_1_OpponentTakesControl", entry.EffectDataEffect?.EffectId);
                Assert.AreEqual(2, entry.TargetPlayerId);
                Assert.AreEqual(CardZone.AreaZone, source.CurrentZone);
                Assert.AreEqual(1, source.ControllerId);
                int version = source.VersionId;
                if (respond)
                {
                    BtFixture.Response(game, "JC091_mousha", source);
                    JzWmFixture.Invoke(game, "ResolveStackTop");
                    Assert.AreEqual(CardZone.Graveyard, source.CurrentZone);
                    Assert.AreNotEqual(version, source.VersionId);
                }
                JzWmFixture.Settle(game);
                Assert.AreEqual(respond ? CardZone.Graveyard : CardZone.AreaZone, source.CurrentZone);
                Assert.AreEqual(respond ? 1 : 2, source.ControllerId, "只能移交进场时的场上原版本");
                if (!respond) Assert.AreEqual(version, source.VersionId, "卧底原地换操控者不变版");
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-WM039-GAIN-WITHOUT-EXPOSED")]
        public void TestWM039_没有暴露可移除时仍独立获得黑眼()
        {
            var game = BtFixture.Game();
            var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM039_PSCjingshenfenxishi"));
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var ability = BtFixture.Effect(source, "WM039_2_RemoveExposedGainBlackEye");
            Assert.AreEqual(0, CouncilMarks.CountOn(council, CouncilMarks.Exposed));
            Assert.IsFalse(source.HasIcon("黑眼"));
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, ability, null));
            BtFixture.AssertStacked(game, source);
            JzWmFixture.Settle(game);
            Assert.AreEqual(0, CouncilMarks.CountOn(council, CouncilMarks.Exposed));
            Assert.IsTrue(source.HasIcon("黑眼"), "卡文的黑眼授予独立于移除暴露是否成功");
        }

        [Scenario("SCN-WM049-PREP-SCORE-LOCKED-SOURCE")]
        public void TestWM049_准备步骤计分失去原版本时保留场上的新版本()
        {
            foreach (bool respond in new[] { false, true })
            {
                var game = BtFixture.Game();
                var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM049_dengtakanhuren"));
                CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 3);
                game.TurnManager.EmitPoints.OnTurnStarted();
                BtFixture.AssertStacked(game, source);
                Assert.AreEqual(CardZone.AreaZone, source.CurrentZone);
                int version = source.VersionId;

                if (respond)
                {
                    if (game.TurnManager.PriorityPlayerId == 2) game.PlayerActionService.Pass(2);
                    var response = BtFixture.Hand(game, "JZ005_shanshuo");
                    Assert.IsTrue(game.PlayerActionService.PlayCard(1, response.UID, null, source.UID));
                    JzWmFixture.Invoke(game, "ResolveStackTop");
                    Assert.AreEqual(CardZone.Graveyard, response.CurrentZone);
                    Assert.AreNotEqual(version, source.VersionId);
                }
                JzWmFixture.Settle(game);
                Assert.AreEqual(respond ? CardZone.AreaZone : CardZone.ScoreZone, source.CurrentZone,
                    "旧效果不能把换版后的灯塔看护人置入计分区");
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-WM033-TIME-MARKER-LOCKS-ENTRY")]
        [Scenario("SCN-WM034-TIME-MARKER-LOCKS-ENTRY")]
        [Scenario("SCN-WM077-TIME-MARKER-LOCKS-ENTRY")]
        public void TestWM时间标志_响应闪烁只为新进场的版本放置一次()
        {
            foreach (var (cardId, effectId) in new[]
            {
                ("WM033_zhonglouguaike", "WM033_1_TimeMarker"),
                ("WM034_xiaoshidewuerde", "WM034_1b_Marker"),
                ("WM077_zhinangtuan", "WM077_1_TimeMarker1"),
            })
            {
                var game = BtFixture.Game();
                var source = BtFixture.Hand(game, cardId);
                Assert.IsTrue(game.TurnManager.PlayCard(1, source.UID, JzWmFixture.Area(game), freePlay: true));
                JzWmFixture.Invoke(game, "ResolveStackTop");
                int original = source.VersionId;
                Assert.IsTrue(game.StackManager.Entries.Any(e => e.SourceCardUid == source.UID
                    && e.SourceVersionId == original && e.EffectDataEffect?.EffectId == effectId));
                Assert.IsFalse(source.Counters.ContainsKey("时间标志"));

                if (game.TurnManager.PriorityPlayerId == 2) game.PlayerActionService.Pass(2);
                var response = BtFixture.Hand(game, "JZ005_shanshuo");
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, response.UID, null, source.UID));
                JzWmFixture.Invoke(game, "ResolveStackTop");
                Assert.AreEqual(CardZone.Graveyard, response.CurrentZone);
                Assert.AreNotEqual(original, source.VersionId);
                Assert.IsTrue(game.StackManager.Entries.Any(e => e.SourceCardUid == source.UID
                    && e.SourceVersionId == source.VersionId && e.EffectDataEffect?.EffectId == effectId));
                JzWmFixture.Settle(game);

                Assert.IsTrue(source.Counters.TryGetValue("时间标志", out int markers));
                Assert.AreEqual(1, markers, cardId + "：只结算新版本进场触发的标志");
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-WM080-QUICK-SEAL-LOCKS-HOST")]
        public void TestWM080_封印宿主响应闪烁后不封入新版本()
        {
            var game = BtFixture.Game();
            var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM080_miyagelei"));
            source.SetTapped(false);
            var template = JzWmFixture.Probe("wm080_seal_subject");
            template.MagicDomains.Add(MagicDomain.Blood);
            var target = JzWmFixture.Field(game, template, 2);
            var ability = BtFixture.Effect(source, "WM080_2_QuickSealLocalDomainCharacter");
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, ability, target));
            Assert.IsTrue(source.IsTapped);
            BtFixture.AssertStacked(game, source);
            RespondWithFlicker(game, source);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, target.CurrentZone, "旧条目不能封进新版本的米娅");
            Assert.IsNull(target.SealedBy);
        }

        [Scenario("SCN-WM080-PREP-TRAUMA-LOCKS-RECIPIENT")]
        public void TestWM080_准备步骤的旧创伤不写入仍有封印的新版本()
        {
            var game = BtFixture.Game();
            var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM080_miyagelei"));
            source.SetTapped(false);
            var originalSeal = BtFixture.Hand(game, "WM005_jiangongshijie");
            Assert.IsTrue(game.TurnManager.SealCard(originalSeal, source));
            game.TurnManager.EmitPoints.OnTurnStarted();
            Assert.AreEqual("WM080_3_PrepareTraumaIfSealed", game.StackManager.Top?.EffectDataEffect?.EffectId);
            int version = source.VersionId;
            // 人工制造身份失效但保留封印，以单独覆盖版本闸门；实际夺控不变版。
            source.BumpVersionForTransition();
            Assert.AreNotEqual(version, source.VersionId);
            Assert.AreEqual(CardZone.SealedZone, originalSeal.CurrentZone);
            Assert.AreEqual(source, originalSeal.SealedBy, "结算条件仍满足，只隔离来源版本变化");
            JzWmFixture.Settle(game);
            Assert.AreEqual(0, source.Trauma, "身份变动后的同 UID 卡不能受到旧准备触发的创伤");
        }

        [Scenario("SCN-WM034-PREP-SACRIFICE-LOCKS-SOURCE")]
        public void TestWM034_准备步骤的旧牺牲不处理已换版的乌尔德()
        {
            var game = BtFixture.Game();
            var source = BtFixture.Hand(game, "WM034_xiaoshidewuerde");
            Assert.IsTrue(game.TurnManager.PlayCard(1, source.UID, JzWmFixture.Area(game), freePlay: true));
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, source.Counters["时间标志"]);
            game.CardManager.RemoveCounter(source, "时间标志", 1);
            game.TurnManager.EmitPoints.OnTurnStarted();
            Assert.AreEqual("WM034_3_SacrificeWithoutTimeMarkers", game.StackManager.Top?.EffectDataEffect?.EffectId);
            int original = source.VersionId;
            source.BumpVersion();
            Assert.AreNotEqual(original, source.VersionId);
            Assert.IsFalse(source.Counters.ContainsKey("时间标志"), "换版后仍无时间标志，只隔离来源版本变化");
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, source.CurrentZone, "旧准备触发不得牺牲换版后的乌尔德");
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
        }

        [Scenario("SCN-WM097-PLACE-TIME-MARKER-LOCKS-SOURCE")]
        public void TestWM097_旧快速行动不向换版后的计时器放时间标志()
        {
            var game = BtFixture.Game();
            var source = BtFixture.Hand(game, "WM097_shuaibianjishiqi");
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, source.UID, targetCardUid: council.UID));
            JzWmFixture.Settle(game);
            BtFixture.Action(game);
            var effect = BtFixture.Effect(source, "WM097_1_TapPlaceTimeMarker");
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, effect, null));
            Assert.IsTrue(source.IsTapped);
            int original = source.VersionId;
            // 单独模拟身份失效，不改附属关系；实际夺控不变版。
            source.BumpVersionForTransition();
            Assert.AreNotEqual(original, source.VersionId);
            Assert.AreEqual(council, source.AttachedTo);
            JzWmFixture.Settle(game);
            Assert.IsFalse(source.Counters.ContainsKey("时间标志"), "只能给发动时的计时器版本放置标志");
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
        }

        [Scenario("SCN-WM097-MOVE-TIME-MARKERS-LOCKS-SOURCE")]
        public void TestWM097_旧快速行动不搬走换版后计时器上的时间标志()
        {
            var game = BtFixture.Game();
            var source = BtFixture.Hand(game, "WM097_shuaibianjishiqi");
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, source.UID, targetCardUid: council.UID));
            JzWmFixture.Settle(game);
            CouncilMarks.Add(council, game.CardManager, CouncilMarks.Secret);
            var target = JzWmFixture.Field(game, JzWmFixture.Probe("wm097_recipient"));
            game.CardManager.AddCounter(source, "时间标志", 3);
            game.CardManager.AddCounter(target, "时间标志", 1);
            BtFixture.Action(game);
            var effect = BtFixture.Effect(source, "WM097_2_MoveAllTimeMarkersToTarget");
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, effect, target));
            Assert.IsTrue(source.IsTapped);
            int original = source.VersionId;
            source.BumpVersionForTransition();
            Assert.AreNotEqual(original, source.VersionId);
            Assert.IsFalse(source.Counters.ContainsKey("时间标志"));
            game.CardManager.AddCounter(source, "时间标志", 2);
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, target.Counters["时间标志"], "旧条目不得搬走新版本上的标志");
            Assert.AreEqual(2, source.Counters["时间标志"]);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
        }

        private static void RespondWithFlicker(GameInitializer game, CardInstance subject)
        {
            int version = subject.VersionId;
            if (game.TurnManager.PriorityPlayerId == 2) game.PlayerActionService.Pass(2);
            var response = BtFixture.Hand(game, "JZ005_shanshuo");
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, response.UID, null, subject.UID));
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.AreEqual(CardZone.Graveyard, response.CurrentZone);
            Assert.AreNotEqual(version, subject.VersionId);
        }

        [Scenario("SCN-WM048-QUICK-TRANSFORM-REAL")]
        // 这条同时是 WM048 的边界证据：费用不足 ⇒ 整次被拒且不换面（已有的 BOUNDARY 声明场景需要真实绑定）
        [Scenario("SCN-WM048-BOUNDARY-777C39E48C")]
        public void TestWM048_快速行动转变真实执行()
        {
            // ---- 甲：付费 1 ⇒ 同一实例换面到 ZHWM048，且**不横置** ----
            var g = JzWmFixture.Game();
            var card = JzWmFixture.Field(g, JzWmFixture.Load("WM", "WM048_lindongzhifengyingdila"), 1, 0);
            g.PlayerManager.GrantTemporaryMana(1, 5);
            Priority(g, 1);
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            var attachmentData = JzWmFixture.Probe("wm048_transform_attachment");
            attachmentData.CategoryFlag = CardCategory.Attachment;
            var attachment = g.CardManager.CreateCardInstance(attachmentData, 1);
            g.ZoneManager.AttachAndRegister(attachment, card);
            var seal = g.CardManager.CreateCardInstance(JzWmFixture.Probe("wm048_transform_seal"), 2);
            Assert.IsTrue(g.TurnManager.SealCard(seal, card));
            g.CardManager.AddCounter(card, "时间标志");
            int before = card.VersionId;
            int mana = g.PlayerManager.GetAvailableMana(1);

            var task = g.TurnManager.ActivateAbilityWithChoicesAsync(1, card.UID, "WM048_2_QuickTransform", null, -1);
            Assert.IsTrue(task.Wait(5000), "激活不得死等（窗口应被自动应答）");
            Assert.IsTrue(task.Result, "快速行动1：转变应发动成功");
            JzWmFixture.Settle(g);   // 激活只是入栈；转变在结算时执行
            Assert.IsTrue(card.IsTransformed, "★转变后同一实例换到**背面**");
            Assert.AreEqual("ZHWM048_lindongzhifengyingdila", card.Template?.UID, "当前面＝易形者背面");
            Assert.IsFalse(card.IsTapped, "卡文没有「横置」⇒ 发动后仍是重置状态");
            Assert.AreEqual(mana - 1, g.PlayerManager.GetAvailableMana(1), "费用 1 必须真的付掉");
            Assert.IsTrue(g.StackManager.IsEmpty, "瞬时效果结算完堆叠应清空");
            Assert.AreEqual(before + 1, card.VersionId);
            Assert.AreEqual(1, card.Counters["时间标志"]);
            Assert.AreEqual(card, attachment.AttachedTo);
            Assert.AreEqual(card, seal.SealedBy);

            Priority(g, 1);
            var revert = g.TurnManager.ActivateAbilityWithChoicesAsync(1, card.UID, "ZHWM048_2_QuickTransform", null, -1);
            Assert.IsTrue(revert.Wait(5000) && revert.Result, "背面的快速转变也必须实付后正常发动");
            JzWmFixture.Settle(g);
            Assert.IsFalse(card.IsTransformed);
            Assert.AreEqual("WM048_lindongzhifengyingdila", card.Template.UID);
            Assert.AreEqual(before + 2, card.VersionId, "转回同样只变一次");
            Assert.AreEqual(mana - 2, g.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(1, card.Counters["时间标志"]);
            Assert.AreEqual(card, attachment.AttachedTo);
            Assert.AreEqual(card, seal.SealedBy);

            // ---- 乙：费用不足 ⇒ 整次被拒且不换面 ----
            var g2 = JzWmFixture.Game();
            var card2 = JzWmFixture.Field(g2, JzWmFixture.Load("WM", "WM048_lindongzhifengyingdila"), 1, 0);
            Priority(g2, 1);
            TestGateway.InstallAny(g2, new PendingGateway());
            var denied = g2.TurnManager.ActivateAbilityWithChoicesAsync(1, card2.UID, "WM048_2_QuickTransform", null, -1);
            Assert.IsTrue(denied.Wait(5000), "拒绝路径也不得死等");
            Assert.IsFalse(denied.Result, "没有费用 ⇒ 发动被拒");
            Assert.IsFalse(card2.IsTransformed, "被拒不得换面");
        }
    }
}
