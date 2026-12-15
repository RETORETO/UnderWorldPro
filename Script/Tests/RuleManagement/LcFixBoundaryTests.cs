using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>修复新增反例，主体始终为真实LC资源；可在任务基线上独立运行。</summary>
    public sealed class LcFixBoundaryTests : TestRunner
    {
        private static PlayerCardData Load(string id) => ChoiceSpecTextSource.LoadByCardId(id);
        private static CardInstance Hand(GameInitializer g, string id)
        { var c = g.CardManager.CreateCardInstance(Load(id), 1); g.ZoneManager.MoveToHand(c, 1); return c; }
        private static EffectData Effect(CardInstance c, string id) => c.PlayerTemplate.EffectDataList.First(e => e.EffectId == id);
        private static void Top(GameInitializer g) => JzWmFixture.Invoke(g, "ResolveStackTop");
        private static void Tick(GameInitializer g) { for (int i = 0; i < 8; i++) Top(g); }
        private sealed class Choices : IInputGateway
        {
            public readonly List<ChoiceRequest> Requests = new();
            public ChoiceRequest Current;
            public TaskCompletionSource<ChoiceResult> Completion;
            public Task<ChoiceResult> RequestChoice(int player, ChoiceRequest q)
            {
                Requests.Add(q);
                if (q.RequestKind == ChoiceRequest.Kind.SelectTriggerOrder)
                {
                    var r = new ChoiceResult { RequestId = q.RequestId };
                    for (int i = 0; i < q.OptionUids.Count; i++) r.SelectedIndices.Add(i);
                    return Task.FromResult(r);
                }
                Current = q; Completion = new(); return Completion.Task;
            }
            public bool Answer(ChoiceResult r) { r.RequestId = Current.RequestId; return Completion.TrySetResult(r); }
        }

        [Scenario("SCN-LC-FIX-TARGET-RECHECK")]
        public void TestLC008_取目标后变成人类不消灭新类别()
        {
            var g = BtFixture.Game(); var source = Hand(g, "LC008");
            var victim = JzWmFixture.Field(g, JzWmFixture.Probe("lcfix-changing", "怪物"), 2);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, source.UID, null, victim.UID));
            victim.Grant("SubCategory", "人类", 1); Tick(g);
            Assert.AreEqual(CardZone.AreaZone, victim.CurrentZone, "结算重新读取当前类别");
            Assert.AreEqual(CardZone.Graveyard, source.CurrentZone, "事务按目标丢失清理");
        }

        [Scenario("SCN-LC-FIX-LEGACY-NATURAL-FILTER")]
        public void TestLC目标修复_未声明结构筛选的真实驱魔人仍可发动并消灭合法目标()
        {
            var g = BtFixture.Game(); var source = JzWmFixture.Field(g, Load("JC015"));
            var tpl = JzWmFixture.Probe("lcfix-legacy-monster", "怪物"); tpl.Cost = 3;
            var target = JzWmFixture.Field(g, tpl, 2);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(source, Effect(source, "JC015_QuMoRen_Activate"), target));
            Assert.AreEqual(CardZone.Graveyard, source.CurrentZone, "真实牺牲代价"); Tick(g);
            Assert.AreEqual(CardZone.Graveyard, target.CurrentZone, "自然语言Filter保留旧限制消费者");
        }

        [Scenario("SCN-LC-FIX-CHURCH-PAYMENT")]
        public void TestLC010_合法目标零创伤同一代价对象及费用失效边界()
        {
            foreach (int trauma in new[] { 0, 1, 2 })
            {
                var g = BtFixture.Game(); string area = JzWmFixture.Area(g);
                var source = g.CardManager.CreateCardInstance(Load("LC010"), 1); g.ZoneManager.AttachAndRegister(source, null, area);
                var target = JzWmFixture.Field(g, JzWmFixture.Probe("lcfix-church-monk", "僧侣"));
                target.AddCounter(CardInstance.TraumaMarkCounter, trauma == 1 ? 1 : 0);
                if (trauma == 2) target.SetTapped(true);
                int mana = g.PlayerManager.GetAvailableMana(1);
                var e = Effect(source, "LC010_3_TapMonkRemoveTraumaPredict");
                bool accepted = g.EffectEngine.ActivateAbility(source, e, target, -1, null, null, null, null, new List<string> { target.UID });
                Assert.AreEqual(trauma != 2, accepted);
                Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1));
                if (!accepted) { Assert.IsFalse(source.IsTapped); continue; }
                Assert.IsTrue(source.IsTapped && target.IsTapped, "两项横置均在入栈前支付");
                var gw = TestGateway.InstallAny(g, new PendingGateway()); Top(g);
                Assert.AreEqual(1, gw.CountOf(ChoiceRequest.Kind.Prediction), "独立预测恰好一次，零创伤也执行");
                Assert.AreEqual(0, target.Trauma);
                gw.AnswerManyAt(0, gw.PendingRequestAt(0).OptionUids.ToArray()); Tick(g);
                Assert.IsFalse(g.EffectEngine.HasPendingInput); Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1));
            }
        }

        [Scenario("SCN-LC-FIX-CHURCH-LOCAL-LOSS")]
        public void TestLC010_目标跨地区未变版也只预测不移除旧目标创伤()
        {
            var g = BtFixture.Game(); string area = JzWmFixture.Area(g);
            var source = g.CardManager.CreateCardInstance(Load("LC010"), 1); g.ZoneManager.AttachAndRegister(source, null, area);
            var cost = JzWmFixture.Field(g, JzWmFixture.Probe("lcfix-local-cost", "僧侣"));
            var target = JzWmFixture.Field(g, JzWmFixture.Probe("lcfix-local-target")); target.AddCounter(CardInstance.TraumaMarkCounter, 1);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(source, Effect(source, "LC010_3_TapMonkRemoveTraumaPredict"),
                target, -1, null, null, null, null, new List<string> { cost.UID }));
            int version = target.VersionId;
            string other = g.AreaManager.GetOrderedAreaUids().First(a => a != area);
            g.ZoneManager.MoveToArea(target, other, 1); Assert.AreEqual(version, target.VersionId, "争夺区迁区不刷版本");
            var gw = TestGateway.InstallAny(g, new PendingGateway()); Top(g);
            Assert.AreEqual(1, target.Trauma, "已丢失的本地区目标不再移除创伤");
            Assert.AreEqual(ChoiceRequest.Kind.Prediction, gw.PendingRequestAt(0).RequestKind, "独立预测仍执行");
            gw.AnswerManyAt(0, gw.PendingRequestAt(0).OptionUids.ToArray()); Tick(g);
            Assert.IsFalse(g.EffectEngine.HasPendingInput);
        }

        [Scenario("SCN-LC-FIX-SAGE-RECHECK")]
        public void TestLC014_选定后组织变化不得授予护盾()
        {
            var g = BtFixture.Game(); g.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.StartPrepare;
            var tpl = JzWmFixture.Probe("lcfix-sage"); tpl.Organization = "圣贤";
            var target = JzWmFixture.Field(g, tpl); var source = Hand(g, "LC014");
            Assert.IsTrue(g.EffectEngine.ActivateAbility(source, Effect(source, "LC014_3_4_OmenPreventDamage"), target));
            tpl.Organization = "其他"; Tick(g);
            Assert.IsFalse(g.EffectEngine.HasDamageShield(target), "身份未变也必须复检组织");
        }

        [Scenario("SCN-LC-FIX-EXTRA-COUNTS")]
        public void TestLC008_额外费用零一多张真实支付且不提前横置()
        {
            foreach (int count in new[] { 0, 1, 2 })
            {
                var g = BtFixture.Game(); var source = Hand(g, "LC008");
                var monks = new[] { JzWmFixture.Field(g, JzWmFixture.Probe("lcfix-m1", "僧侣")),
                    JzWmFixture.Field(g, JzWmFixture.Probe("lcfix-m2", "僧侣")) };
                var victim = JzWmFixture.Field(g, JzWmFixture.Probe("lcfix-victim", "怪物"), 2);
                var gw = TestGateway.InstallAny(g, new PendingGateway()); int mana = g.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(g.PlayerActionService.TryBeginExtraCostPlayOnline(1, source.UID, null, victim.UID));
                Assert.AreEqual(0, monks.Count(c => c.IsTapped));
                Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1));
                Assert.IsTrue(g.TurnManager.IsAtomicLocked, "真实挂起持锁");
                gw.AnswerManyAt(0, monks.Take(count).Select(c => c.UID).ToArray());
                Assert.AreEqual(count, monks.Count(c => c.IsTapped));
                Assert.AreEqual(mana - (3 - count), g.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(CardZone.Stack, source.CurrentZone); Tick(g);
                Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone);
            }
        }

        [Scenario("SCN-LC-FIX-EXTRA-REJECT")]
        public void TestLC008_费用选择取消变版横置及非法提交均不半支付()
        {
            foreach (string mode in new[] { "取消", "变版", "横置", "非法", "重复", "不足" })
            {
                var g = BtFixture.Game(); var source = Hand(g, "LC008");
                var monk = JzWmFixture.Field(g, JzWmFixture.Probe("lcfix-cost", "僧侣"));
                var victim = JzWmFixture.Field(g, JzWmFixture.Probe("lcfix-cost-victim", "怪物"), 2);
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                Assert.IsTrue(g.PlayerActionService.TryBeginExtraCostPlayOnline(1, source.UID, null, victim.UID));
                if (mode == "变版") monk.BumpVersion();
                if (mode == "横置") monk.SetTapped(true);
                if (mode == "不足") g.PlayerManager.SpendMana(1, g.PlayerManager.GetAvailableMana(1));
                int mana = g.PlayerManager.GetAvailableMana(1);
                if (mode == "取消") gw.AnswerAt(0, "");
                else if (mode == "非法") gw.AnswerManyAt(0, victim.UID);
                else if (mode == "重复") gw.AnswerManyAt(0, monk.UID, monk.UID);
                else gw.AnswerManyAt(0, monk.UID);
                Assert.AreEqual(CardZone.Hand, source.CurrentZone, mode);
                Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1), mode + "不扣费");
                if (mode != "横置") Assert.IsFalse(monk.IsTapped, mode + "不横置");
                Assert.IsTrue(g.StackManager.IsEmpty, mode + "不入栈");
            }
        }

        [Scenario("SCN-LC-FIX-REVIVE-CHOICE")]
        public void TestLC009_自己宿主选是选否及取消回场意愿()
        {
            foreach (int mode in new[] { 0, 1, 2 })
            {
                var g = BtFixture.Game(); var host = JzWmFixture.Field(g, JzWmFixture.Probe("lcfix-revive"));
                var source = g.CardManager.CreateCardInstance(Load("LC009"), 1); g.ZoneManager.AttachAndRegister(source, host);
                var gw = TestGateway.InstallAny(g, new Choices());
                g.CardManager.ResolveDeath(host, CardManager.DeathCause.Destroy); Tick(g);
                Assert.AreEqual(ChoiceRequest.Kind.SelectEffectMode, gw.Current.RequestKind, "真实是/否意愿协议");
                Assert.AreEqual(1, gw.Current.PlayerId);
                Assert.AreEqual(CardZone.Graveyard, host.CurrentZone, "回答前不回场");
                var session = g.EffectEngine.CurrentSettlement;
                var r = new ChoiceResult { Cancelled = mode == 2 }; r.SelectedIndices.Add(mode == 0 ? 0 : 1);
                gw.Answer(r);
                Assert.IsFalse(g.EffectEngine.HasPendingSettlement || g.TurnManager.IsAtomicLocked);
                Assert.IsNull(g.StackManager.Resolving);
                Assert.AreEqual(1, session.TailRuns);
                Assert.AreEqual(mode == 0 ? CardZone.AreaZone : CardZone.Graveyard, host.CurrentZone);
                if (mode == 0) Assert.IsTrue(host.IsTapped);
                Assert.AreEqual(CardZone.Graveyard, source.CurrentZone, "附属随宿主离场，无再次牺牲费用");
            }
        }

        [Scenario("SCN-LC-FIX-REVIVE-IDENTITY")]
        public void TestLC009_回场询问期间宿主墓地再移动不复活新身份()
        {
            var g = BtFixture.Game(); var host = JzWmFixture.Field(g, JzWmFixture.Probe("lcfix-revive-old"));
            var source = g.CardManager.CreateCardInstance(Load("LC009"), 1); g.ZoneManager.AttachAndRegister(source, host);
            var gw = TestGateway.InstallAny(g, new Choices());
            g.CardManager.ResolveDeath(host, CardManager.DeathCause.Destroy); Tick(g);
            Assert.IsNotNull(gw.Current);
            g.ZoneManager.MoveToHand(host, 1); g.ZoneManager.MoveToGraveyard(host, 1);
            var r = new ChoiceResult(); r.SelectedIndices.Add(0); gw.Answer(r); Tick(g);
            Assert.AreEqual(CardZone.Graveyard, host.CurrentZone, "新身份不能被旧死亡触发复活");
            Assert.IsFalse(host.IsTapped);
        }

        [Scenario("SCN-LC-FIX-SHIELD-LIFETIME")]
        public void TestLC014_护盾回场失效其他对象仍受保护且回合末清理()
        {
            var g = BtFixture.Game(); g.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.StartPrepare;
            CardInstance Protect(string key)
            {
                var tpl = JzWmFixture.Probe(key); tpl.Organization = "圣贤";
                var target = JzWmFixture.Field(g, tpl); var source = Hand(g, "LC014");
                Assert.IsTrue(g.EffectEngine.ActivateAbility(source, Effect(source, "LC014_3_4_OmenPreventDamage"), target));
                Tick(g); return target;
            }
            var first = Protect("lcfix-shield1"); var second = Protect("lcfix-shield2");
            g.EffectEngine.ReevaluateAuras(1); g.EffectEngine.ReevaluateAuras(1);
            Assert.IsTrue(g.EffectEngine.HasDamageShield(first));
            string area = first.ZoneDetailId; g.ZoneManager.MoveToHand(first, 1); g.ZoneManager.MoveToArea(first, area, 1);
            Assert.IsFalse(g.EffectEngine.HasDamageShield(first));
            Assert.IsTrue(g.EffectEngine.HasDamageShield(second));
            g.EffectEngine.ExpireTurnEndEffects(int.MaxValue);
            Assert.IsFalse(g.EffectEngine.HasDamageShield(second));
        }

        [Scenario("SCN-LC-FIX-SCAN-SETS")]
        public void TestLC015_强制扫描只有江莲只有江月及空集合不误封敌方()
        {
            foreach (string id in new[] { "LC017", "LC016", "" })
            {
                var g = BtFixture.Game(); JzWmFixture.Asset(g, 1, CardColor.White, Enum.GetValues<MagicDomain>());
                var enemy = JzWmFixture.Field(g, Load("LC017"), 2);
                var other = JzWmFixture.Field(g, JzWmFixture.Probe("lcfix-name-near"));
                CardInstance match = id.Length > 0 ? JzWmFixture.Field(g, Load(id)) : null;
                var source = Hand(g, "LC015"); var gw = TestGateway.InstallAny(g, new PendingGateway());
                var council = g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
                Assert.IsTrue(g.PlayerActionService.PlayCard(1, source.UID, null, council.UID)); Tick(g);
                Assert.AreEqual(match == null ? 0 : 1, source.SealedCards.Count);
                if (match != null) Assert.IsTrue(source.SealedCards.Contains(match));
                Assert.AreEqual(CardZone.AreaZone, enemy.CurrentZone);
                Assert.AreEqual(CardZone.AreaZone, other.CurrentZone);
                Assert.IsFalse(gw.Requests.Any(q => q.RequestKind == ChoiceRequest.Kind.SelectTarget
                    || q.RequestKind == ChoiceRequest.Kind.ForceChoice), "非目标且强制");
            }
        }

        [Scenario("SCN-LC-FIX-COUNCIL-POSITIVE")]
        public void TestLC018_正确秘社合法对照与错误秘社明确原因()
        {
            var yellows = Enumerable.Range(1, 135).Select(n => Load("JC" + n.ToString("000")))
                .Where(c => c != null && !c.IsUnique && c.Colors.Contains(CardColor.Yellow))
                .GroupBy(c => c.CardName).Select(g => g.First()).Take(13).ToList();
            Assert.AreEqual(13, yellows.Count, "13个不同名黄牌，各不超过2张，合计25张");
            string Deck(string council) => System.Text.Json.JsonSerializer.Serialize(new
            {
                deckName = "LC018正反对照", cards = yellows.Select((c, i) => new { templatePath = c.ResourcePath, copies = i < 12 ? 2 : 1 })
                    .Concat(new[] { new { templatePath = Load("JC125").ResourcePath, copies = 24 },
                        new { templatePath = Load("LC018").ResourcePath, copies = 1 } }).ToArray(),
                councils = new[] { new { templatePath = council, copies = 1 } }
            });
            var v = new Script.Net.Godot.GameDeckValidator();
            Assert.IsTrue(v.Validate(Deck("res://Cards/Data/CouncilCards/JC/MSJC001_weimushouwang.tres"), null,
                out _, out _, out _, out string reason), reason);
            Assert.IsFalse(v.Validate(Deck("res://Cards/Data/CouncilCards/JC/MSJC009_mishe.tres"), null,
                out _, out _, out _, out reason));
            Assert.IsTrue(reason.Contains("帷幕守望") && reason.Contains("限定") || reason.Contains("仅限"), reason);
        }

        [Scenario("SCN-LC-FIX-PREDICTION-ORDER")]
        public void TestLC024_预测第二张置顶后才抓到该张且重复回包不重抓()
        {
            var g = BtFixture.Game(); var gw = TestGateway.InstallAny(g, new Choices());
            int before = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            var source = JzWmFixture.Field(g, Load("LC024")); Top(g);
            Assert.AreEqual(ChoiceRequest.Kind.Prediction, gw.Current.RequestKind);
            Assert.AreEqual(before, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);
            Assert.AreEqual(CardZone.AreaZone, source.CurrentZone);
            string second = gw.Current.OptionUids[1]; var r = new ChoiceResult(); r.SelectedUids.Add(second);
            Assert.IsTrue(gw.Answer(r)); Tick(g);
            Assert.IsTrue(g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Any(c => c.UID == second));
            Assert.AreEqual(before + 1, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);
            Assert.IsFalse(gw.Answer(r)); Tick(g);
            Assert.AreEqual(before + 1, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);
            Assert.IsFalse(g.EffectEngine.HasPendingInput);
        }

        [Scenario("SCN-LC-FIX-PREDICTION-RESET")]
        public void TestLC024_换局旧预测回包不得归牌或抓牌()
        {
            var g = BtFixture.Game(); var gw = TestGateway.InstallAny(g, new Choices());
            JzWmFixture.Field(g, Load("LC024")); Top(g);
            Assert.AreEqual(ChoiceRequest.Kind.Prediction, gw.Current.RequestKind);
            g.EffectEngine.ResetAll();
            int before = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            var deck = g.DeckManager.GetDeckPlayer1().Select(c => c.UID).ToArray();
            var r = new ChoiceResult(); r.SelectedUids.Add(gw.Current.OptionUids[0]); gw.Answer(r);
            Assert.AreEqual(before, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);
            Assert.AreEqual(string.Join(",", deck), string.Join(",", g.DeckManager.GetDeckPlayer1().Select(c => c.UID)));
            Assert.IsFalse(g.EffectEngine.HasPendingInput);
        }

        [Scenario("SCN-LC-FIX-REVIVE-ENTRY-CONTROLLER")]
        public void TestLC009_宿主回场广播即由死亡前控制者操控()
        {
            var g = BtFixture.Game(); var host = JzWmFixture.Field(g, JzWmFixture.Probe("lcfix-entry-controller"));
            g.ZoneManager.ChangeController(host, 2);
            var source = g.CardManager.CreateCardInstance(Load("LC009"), 1); g.ZoneManager.AttachAndRegister(source, host);
            var gw = TestGateway.InstallAny(g, new Choices());
            g.CardManager.ResolveDeath(host, CardManager.DeathCause.Destroy); Tick(g);
            Assert.AreEqual(ChoiceRequest.Kind.SelectEffectMode, gw.Current.RequestKind);
            int controllerAtEntry = -1;
            g.ZoneManager.OnCardEnteredArea += c => { if (ReferenceEquals(c, host)) controllerAtEntry = c.ControllerId; };
            var r = new ChoiceResult(); r.SelectedIndices.Add(0); gw.Answer(r); Tick(g);
            Assert.AreEqual(2, controllerAtEntry, "不能先以拥有者进场、广播后才夺控");
            Assert.AreEqual(1, host.OwnerId); Assert.AreEqual(2, host.ControllerId);
        }

        [Scenario("SCN-LC-FIX-PREDICTION-SORCERY")]
        public void TestLC013_预测挂起后确认才抓牌并按无地区选择正常送墓()
        {
            var g = BtFixture.Game(); var source = Hand(g, "LC013");
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            int before = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, source.UID, null, null)); Top(g);
            Assert.AreEqual(ChoiceRequest.Kind.Prediction, gw.PendingRequestAt(0).RequestKind);
            Assert.AreEqual(CardZone.Stack, source.CurrentZone);
            Assert.AreEqual(before - 1, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);
            gw.AnswerManyAt(0, gw.PendingRequestAt(0).OptionUids.ToArray()); Tick(g);
            Assert.AreEqual(before, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);
            Assert.AreEqual(CardZone.Graveyard, source.CurrentZone);
            Assert.IsFalse(g.EffectEngine.HasPendingInput);
        }

        [Scenario("SCN-LC-FIX-SEARCH-THEN-MARK")]
        public void TestLC016_真实准备检索挂起期间不先放势力标志()
        {
            var g = BtFixture.Game(); var source = JzWmFixture.Field(g, Load("LC016"));
            var spell = g.CardManager.CreateCardInstance(Load("LC017"), 1); g.ZoneManager.MoveToDeckBottom(spell, 1, true);
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            g.TurnManager.EnterPhase(global::TurnManager.TurnPhase.StartPrepare);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gw.PendingRequestAt(0).RequestKind, "真实准备触发先选地区");
            string area = gw.PendingRequestAt(0).OptionUids[0]; gw.AnswerAt(0, area); Top(g);
            var q = gw.PendingRequestAt(0); Assert.IsNotNull(q, "真实完整脚本进入检索挂起");
            Assert.IsTrue(q.OptionUids.Contains(spell.UID));
            int marks = g.AreaManager.GetPowerMark(area, 1);
            Assert.AreEqual(CardZone.Deck, spell.CurrentZone);
            Assert.AreEqual(0, marks, "检索未完成不提前执行独立后段");
            gw.AnswerAt(0, spell.UID); Tick(g);
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
            Assert.AreEqual(marks + 1, g.AreaManager.GetPowerMark(area, 1));
            Assert.AreEqual(CardZone.AreaZone, source.CurrentZone);
        }

        [Scenario("SCN-LC016-SETTLEMENT-EMPTY-SEARCH")]
        public void TestLC016_空检索直接完成并继续独立放标志()
        {
            var g = BtFixture.Game();
            foreach (var card in g.TurnManager.GetDeckOf(1).ToArray())
                if (card.HasSubCategory("法术") || card.HasSubCategory("阴"))
                    g.ZoneManager.MoveToGraveyard(card, card.OwnerId);
            var source = JzWmFixture.Field(g, Load("LC016"));
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            g.TurnManager.EnterPhase(global::TurnManager.TurnPhase.StartPrepare);
            var request = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, request?.RequestKind);
            string area = request.OptionUids[0];
            gw.AnswerAt(0, area);
            Assert.AreEqual(source.UID, g.StackManager.Top?.SourceCardUid);
            Top(g);
            Assert.AreEqual(0, gw.CountOf(ChoiceRequest.Kind.SelectDeckCard));
            Assert.AreEqual(1, g.AreaManager.GetPowerMark(area, 1));
            Assert.IsFalse(g.EffectEngine.HasPendingSettlement || g.TurnManager.IsAtomicLocked);
            Assert.IsNull(g.StackManager.Resolving);
        }

        [Scenario("SCN-LC-FIX-SEAL-THEN-PREDICT")]
        public void TestLC017_真实准备封印挂起后才下发预测()
        {
            var g = BtFixture.Game(); var source = JzWmFixture.Field(g, Load("LC017"));
            var spell = g.CardManager.CreateCardInstance(Load("LC017"), 1); g.ZoneManager.MoveToGraveyard(spell, 1);
            var another = g.CardManager.CreateCardInstance(Load("LC017"), 1); g.ZoneManager.MoveToGraveyard(another, 1);
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            g.TurnManager.EnterPhase(global::TurnManager.TurnPhase.StartPrepare); Top(g);
            Assert.IsNotNull(gw.PendingRequestAt(0));
            Assert.IsFalse(gw.Requests.Any(q => q.RequestKind == ChoiceRequest.Kind.Prediction));
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
            gw.AnswerAt(0, spell.UID);
            Assert.IsTrue(source.SealedCards.Contains(spell));
            Assert.AreEqual(ChoiceRequest.Kind.Prediction, gw.PendingRequestAt(0).RequestKind);
            gw.AnswerManyAt(0, gw.PendingRequestAt(0).OptionUids.ToArray()); Tick(g);
            Assert.IsFalse(g.EffectEngine.HasPendingInput);
        }

        [Scenario("SCN-LC005-RENOWN-EVENT")]
        public void TestLC005_未横置有声望在对抗结束获得势力()
        {
            foreach (bool tapped in new[] { false, true })
            {
                var g = BtFixture.Game();
                var card = JzWmFixture.Field(g, Load("LC005"));
                card.SetTapped(tapped);
                Assert.IsTrue(card.HasKeyword("声望"));
                int before = g.AreaManager.GetPowerMark(card.ZoneDetailId, 1);
                g.TurnManager.EmitPowerCombatEnded(card.ZoneDetailId);
                JzWmFixture.Settle(g);
                Assert.AreEqual(before + (tapped ? 0 : 1), g.AreaManager.GetPowerMark(card.ZoneDetailId, 1));
            }
        }

        [Scenario("SCN-LC005-ENTER-LOYALTY")]
        public void TestLC005_进场时有圣即可结算前失去不拦截()
        {
            var g = BtFixture.Game();
            var target = JzWmFixture.Field(g, JzWmFixture.Probe("lc005-other"), 2);
            var asset = JzWmFixture.Asset(g, 1, CardColor.White, MagicDomain.Divine);
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            var source = JzWmFixture.Field(g, Load("LC005"));
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gw.PendingRequestAt(0)?.RequestKind);
            gw.AnswerAt(0, target.UID);
            BtFixture.AssertStacked(g, source);
            g.ZoneManager.MoveToHand(asset, 1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, target.Counters.TryGetValue(CardInstance.DefenseMarkCounter, out var amount) ? amount : 0);
        }

        [Scenario("SCN-LC018-DEATH-LOYALTY")]
        public void TestLC018_夺控死亡看死前席位两心且入栈后不重验()
        {
            foreach (int seat in new[] { 1, 2 })
            {
                var g = BtFixture.Game();
                var target = JzWmFixture.Field(g, JzWmFixture.Probe("lc018-victim"));
                var other = JzWmFixture.Field(g, JzWmFixture.Probe("lc018-other"), 2, 1);
                var source = JzWmFixture.Field(g, Load("LC018"));
                g.ZoneManager.ChangeController(source, 2);
                var asset = JzWmFixture.Asset(g, seat, CardColor.White, MagicDomain.Mind);
                JzWmFixture.Asset(g, seat, CardColor.White, MagicDomain.Mind);
                g.CardManager.ResolveDeath(source, CardManager.DeathCause.Destroy);
                if (seat == 2) BtFixture.AssertStacked(g, source);
                else Assert.IsTrue(g.StackManager.IsEmpty);
                g.ZoneManager.MoveToHand(asset, seat);
                JzWmFixture.Settle(g);
                Assert.AreEqual(seat == 2 ? 1 : 0, target.Damage);
                Assert.AreEqual(0, other.Damage);
            }
        }

        [Scenario("SCN-LC019-TAP-COST")]
        public void TestLC019_横置并付二才入栈已横置拒绝且不收费()
        {
            foreach (bool tapped in new[] { false, true })
            {
                var g = BtFixture.Game();
                var doctor = JzWmFixture.Field(g, Load("LC019"));
                doctor.SetTapped(tapped);
                var target = JzWmFixture.Field(g, JzWmFixture.Probe("lc019-patient"));
                target.AddCounter(CardInstance.TraumaMarkCounter, 2);
                int before = g.PlayerManager.GetAvailableMana(1);
                bool ok = g.EffectEngine.ActivateAbility(doctor, Effect(doctor, "LC019_1_RemoveAllTraumaFromLocalTarget"), target);
                Assert.AreEqual(!tapped, ok);
                Assert.AreEqual(tapped, g.StackManager.IsEmpty);
                Assert.IsTrue(doctor.IsTapped);
                Assert.AreEqual(before - (tapped ? 0 : 2), g.PlayerManager.GetAvailableMana(1));
                JzWmFixture.Settle(g);
                Assert.AreEqual(tapped ? 2 : 0, target.Trauma);
            }
        }

        [Scenario("SCN-LC002-UNCOVER-VERSION")]
        public void TestLC002_高费敌人进场后换版不能沿用旧现身()
        {
            var g = BtFixture.Game();
            var watcher = g.CardManager.CreateCardInstance(Load("LC002"), 1);
            watcher.SetCovert(true);
            g.ZoneManager.MoveToArea(watcher, JzWmFixture.Area(g), 1);
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            JzWmFixture.Field(g, Load("LC018"), 2);
            BtFixture.AssertStacked(g, watcher);
            int version = watcher.VersionId;
            watcher.SetCovert(false);
            watcher.SetCovert(true);
            Assert.IsTrue(version != watcher.VersionId);
            JzWmFixture.Settle(g);
            Assert.IsTrue(watcher.IsCovert);
            Assert.AreEqual(0, gw.PendingCount);
        }

        [Scenario("SCN-LC015-PREPARE-GATE")]
        public void TestLC015_准备时封有江月即可取回结算时的墓地集合()
        {
            foreach (bool sealedAtStart in new[] { true, false })
            {
                var g = BtFixture.Game();
                var source = g.CardManager.CreateCardInstance(Load("LC015"), 1);
                g.ZoneManager.AttachAndRegister(source, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);
                JzWmFixture.Settle(g);
                var yue = Hand(g, "LC016");
                if (sealedAtStart) Assert.IsTrue(g.TurnManager.SealCard(yue, source));
                g.TurnManager.EnterPhase(global::TurnManager.TurnPhase.StartPrepare);
                if (sealedAtStart) BtFixture.AssertStacked(g, source);
                else Assert.IsTrue(g.StackManager.IsEmpty);
                if (sealedAtStart) g.ZoneManager.MoveToHand(yue, 1);
                Assert.IsFalse(source.SealedCards.Contains(yue));
                var late = BtFixture.Grave(g, Load("LC017"));
                JzWmFixture.Settle(g);
                Assert.AreEqual(sealedAtStart ? CardZone.Hand : CardZone.Graveyard, late.CurrentZone);
            }
        }

        [Scenario("SCN-LC008-MONK-ATTACHMENT")]
        public void TestLC008_横置纯僧侣附属减费且不认暗藏僧侣()
        {
            var g = BtFixture.Game();
            var source = Hand(g, "LC008");
            var target = JzWmFixture.Field(g, JzWmFixture.Probe("lc008-other", "怪物"), 2);
            var church = g.CardManager.CreateCardInstance(Load("LC010"), 1);
            g.ZoneManager.AttachAndRegister(church, null, target.ZoneDetailId);
            var hidden = JzWmFixture.Field(g, Load("LC005"));
            hidden.SetCovert(true);
            int before = g.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(g.TurnManager.PlayCard(1, source.UID, targetCardUid: target.UID,
                extraRevealUids: new List<string> { hidden.UID }));
            Assert.AreEqual(before, g.PlayerManager.GetAvailableMana(1));
            Assert.IsTrue(g.TurnManager.PlayCard(1, source.UID, targetCardUid: target.UID,
                extraRevealUids: new List<string> { church.UID }));
            Assert.IsTrue(church.IsTapped);
            Assert.IsFalse(hidden.IsTapped);
            Assert.AreEqual(before - 2, g.PlayerManager.GetAvailableMana(1));
        }

        [Scenario("SCN-LC010-MONK-COST")]
        public void TestLC010_本方正面僧侣角色可含地区附属角色但不含纯附属和暗藏()
        {
            var g = BtFixture.Game();
            var source = g.CardManager.CreateCardInstance(Load("LC010"), 1);
            g.ZoneManager.AttachAndRegister(source, null, JzWmFixture.Area(g));
            var hidden = JzWmFixture.Field(g, Load("LC005"));
            hidden.SetCovert(true);
            var resident = g.CardManager.CreateCardInstance(Load("JZ072"), 1);
            g.ZoneManager.AttachAndRegister(resident, null, JzWmFixture.Area(g));
            int beforeDefense = resident.CurrentDefense;
            resident.Grant("SubCategory", "僧侣", 1);
            g.EffectEngine.ReevaluateAuras(1);
            Assert.AreEqual(beforeDefense + 1, resident.CurrentDefense, "光环与代价同样承认地区附属角色");
            var effect = Effect(source, "LC010_3_TapMonkRemoveTraumaPredict");
            var candidates = g.EffectEngine.GetCardCostCandidates(source, effect.CardCost);
            Assert.AreEqual(1, candidates.Count);
            Assert.IsTrue(candidates.Contains(resident));
            Assert.IsFalse(g.EffectEngine.ActivateAbility(source, effect, resident, -1, null, null, null, null, new List<string> { hidden.UID }));
            Assert.IsFalse(source.IsTapped);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(source, effect, resident, -1, null, null, null, null, new List<string> { resident.UID }));
            Assert.IsTrue(source.IsTapped && resident.IsTapped);
        }

        [Scenario("SCN-LC011-INVESTIGATION-HISTORICAL")]
        public void TestLC011_调查参与只在获胜时检查且只略过原地区战斗()
        {
            foreach (var change in new[] { "横置", "移动", "离场" })
            {
                var game = JzWmFixture.Game();
                var elder = JzWmFixture.Field(game, Load("LC011"));
                string area = elder.ZoneDetailId;
                string other = JzWmFixture.Area(game, 1);
                elder.SetTapped(true);
                game.TurnManager.EmitPoints.OnInvestigationWon(1, area);
                elder.SetTapped(false);
                game.TurnManager.EmitPoints.OnInvestigationWon(1, other);
                game.TurnManager.EmitPoints.OnInvestigationWon(2, area);
                Assert.IsTrue(game.StackManager.IsEmpty, "未参与、异地区和对手获胜都不收集");

                game.TurnManager.EmitPoints.OnInvestigationWon(1, area);
                BtFixture.AssertStacked(game, elder);
                switch (change)
                {
                    case "横置": elder.SetTapped(true); break;
                    case "移动": game.ZoneManager.MoveToArea(elder, other, 1); break;
                    case "离场": game.ZoneManager.MoveToHand(elder, 1); break;
                }
                JzWmFixture.Settle(game);
                Assert.IsTrue(game.EffectEngine.AreaSkipsCombat(area, "战斗"), change + "不改变该次调查的参与事实");
                Assert.IsFalse(game.EffectEngine.AreaSkipsCombat(other, "战斗"));
                Assert.IsFalse(game.EffectEngine.AreaSkipsCombat(area, "势力"));
            }
        }

        [Scenario("SCN-LC017-SEAL-SOURCE-VERSION")]
        public void TestLC017_准备触发后江莲离场再回场不为新版本封印或预测()
        {
            var game = BtFixture.Game();
            var source = JzWmFixture.Field(game, Load("LC017"));
            var card = BtFixture.Grave(game, Load("LC016"));
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            game.TurnManager.EnterPhase(global::TurnManager.TurnPhase.StartPrepare);
            BtFixture.AssertStacked(game, source);
            string area = source.ZoneDetailId;
            int version = source.VersionId;
            game.ZoneManager.MoveToHand(source, 1);
            game.ZoneManager.MoveToArea(source, area, 1);
            Assert.IsTrue(source.VersionId != version);
            JzWmFixture.Settle(game);
            Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.SelectZoneCard));
            Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.Prediction));
            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone);
            Assert.IsFalse(source.SealedCards.Contains(card));
            Assert.IsFalse(game.EffectEngine.HasPendingInput);
        }

        [Scenario("SCN-LC023-TAP-SOURCE-VERSION")]
        public void TestLC023_现身后来源换版只横置仍有效的另一目标()
        {
            var game = BtFixture.Game();
            var target = JzWmFixture.Field(game, Load("LC021"), 2);
            var source = game.CardManager.CreateCardInstance(Load("LC023"), 1);
            source.SetCovert(true);
            game.ZoneManager.MoveToArea(source, target.ZoneDetailId, 1);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            game.CardManager.RevealCard(source);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerAt(0, target.UID);
            BtFixture.AssertStacked(game, source);
            int version = source.VersionId;
            game.ZoneManager.MoveToHand(source, 1);
            game.ZoneManager.MoveToArea(source, target.ZoneDetailId, 1);
            Assert.IsTrue(source.VersionId != version);
            JzWmFixture.Settle(game);
            Assert.IsFalse(source.IsTapped, "新版本不承受旧触发的自身横置");
            Assert.IsTrue(target.IsTapped, "另一目标横置并不从属于自身横置");
        }

        [Scenario("SCN-LC026-GRAVE-SOURCE-VERSION")]
        public void TestLC026_墓地行动被葬礼响应后不能从牌库回手()
        {
            CheckGraveResponse(false);
            CheckGraveResponse(true);
        }

        private void CheckGraveResponse(bool reenter)
        {
            var game = BtFixture.Game();
            var source = BtFixture.Grave(game, Load("LC026"));
            var walker = JzWmFixture.Field(game, Load("XQ052"));
            var effect = Effect(source, "LC026_3_GraveyardActionReturnToHand");
            walker.SetCovert(true);
            Assert.IsFalse(game.EffectEngine.GetCardCostCandidates(source, effect.CardCost).Contains(walker),
                "暗藏者不能用印刷名支付角色代价");
            walker.SetCovert(false);
            game.PlayerActionService.ActivateAbility(source, effect, null);
            BtFixture.AssertStacked(game, source);
            Assert.IsTrue(walker.IsTapped);
            BtFixture.Response(game, "XQ049_zangli", source);
            Top(game);
            Assert.AreEqual(CardZone.Deck, source.CurrentZone, "葬礼先将墓地的来源置于牌库底");
            if (reenter) game.ZoneManager.MoveToGraveyard(source, 1);
            JzWmFixture.Settle(game);
            Assert.AreEqual(reenter ? CardZone.Graveyard : CardZone.Deck, source.CurrentZone, "旧墓地行动不能取回新版本");
            Assert.IsTrue(walker.IsTapped, "已付代价保留");
        }

        [Scenario("SCN-LC-FIX-COMBAT-REAL-TIMER")]
        public void TestLC关联_真实战斗请求等待本人确认()
        {
            var transport = new LoopbackTransport(); transport.Start();
            var gateway = new NetworkInputGateway(transport);
            try
            {
                var req = new ChoiceRequest { RequestKind = ChoiceRequest.Kind.CombatStrength, ForceChoice = true };
                var task = gateway.RequestChoice(1, req);
                Assert.IsFalse(task.IsCompleted, "真实生产请求仍挂起");
                Assert.AreEqual(1, gateway.PendingCount(1));
                Assert.AreEqual(req.RequestId, gateway.PeekPendingRequest(1)?.RequestId);
                var result = new ChoiceResult { RequestId = req.RequestId, Confirmed = true };
                Assert.IsTrue(gateway.TryHandleResult(ChoiceSerializer.SerializeResult(result), 1), "按真实协议提交确认");
                Assert.IsTrue(task.IsCompleted); Assert.IsFalse(task.Result.Cancelled);
                Assert.IsTrue(task.Result.Confirmed);
                Assert.AreEqual(0, gateway.PendingCount());
            }
            finally { transport.Stop(); }
        }
    }
}
