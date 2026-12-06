using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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

        [Scenario("SCN-LC-FIX-COMBAT-REAL-TIMER")]
        public void TestLC关联_真实战斗请求即使配置覆盖也不启动定时器()
        {
            var transport = new LoopbackTransport(); transport.Start();
            var gateway = new NetworkInputGateway(transport) { TimeoutProvider = _ => 1 };
            try
            {
                var req = new ChoiceRequest { RequestKind = ChoiceRequest.Kind.CombatStrength, ForceChoice = true };
                var task = gateway.RequestChoice(1, req);
                Assert.IsFalse(task.IsCompleted, "真实生产请求仍挂起");
                var pending = (IDictionary)typeof(NetworkInputGateway).GetField("_pending", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(gateway);
                object entry = pending[req.RequestId]; Assert.IsNotNull(entry);
                Assert.IsNull(entry.GetType().GetField("Timer").GetValue(entry), "生产计时器未创建，而非只改常量");
                var result = new ChoiceResult { RequestId = req.RequestId, Confirmed = true };
                Assert.IsTrue(gateway.TryHandleResult(ChoiceSerializer.SerializeResult(result), 1), "按真实协议提交确认");
                Assert.IsTrue(task.IsCompleted); Assert.IsFalse(task.Result.Cancelled);
            }
            finally { transport.Stop(); }
        }
    }
}
