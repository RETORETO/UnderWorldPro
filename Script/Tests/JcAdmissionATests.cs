using System;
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
    public sealed class JcAdmissionATests : TestRunner
    {
        protected override bool CollectBetweenCases => true;

        private static PlayerCardData Load(string id) => ChoiceSpecTextSource.LoadByCardId(id);
        private static CardInstance Field(GameInitializer g, string id, int seat = 1, int area = 0)
            => JzWmFixture.Field(g, Load(id), seat, area);
        private static CardInstance Hand(GameInitializer g, string id, int seat = 1)
        {
            var c = g.CardManager.CreateCardInstance(Load(id), seat);
            g.ZoneManager.MoveToHand(c, seat);
            return c;
        }
        private static CardInstance Council(GameInitializer g, int seat = 1)
            => g.ZoneManager.GetZoneCards(CardZone.CouncilZone, seat).Single();
        private static CardInstance Badge(GameInitializer g, string id, int seat = 1)
        {
            var badge = g.CardManager.CreateCardInstance(Load(id), seat);
            g.ZoneManager.AttachAndRegister(badge, Council(g, seat));
            return badge;
        }

        [Scenario("SCN-JC-ADMIT-UNIQUE")]
        public void Test独有_各方可各有一张且同身份第二张必须收敛()
        {
            foreach (var (id, identity) in new[]
            {
                ("JC010", "费南迪尔"), ("JC011", "德莫斯提尼"), ("JC012", "帷幕守望徽记"),
                ("JC023", "范·弥尔顿"), ("JC024", "S．P．T董事局"), ("JC025", "猎手论坛徽记"),
                ("JC026", "洛特尼科夫"), ("JC034", "心兽之道"), ("JC037", "克里斯蒂娜"),
                ("JC038", "列恩"), ("JC040", "安普莎")
            })
            {
                var g = JzWmFixture.Game();
                CardInstance Place(int seat)
                {
                    if (Load(id).CategoryFlag == CardCategory.Character) return Field(g, id, seat);
                    var item = g.CardManager.CreateCardInstance(Load(id), seat);
                    // 隔离道途上限，避免因触发另一条规则而误判独有生效。
                    if (id == "JC034")
                        item.ExternalSubCategoryOverride = (_, sub) => sub == "道途"
                            ? SubCategoryOverride.Removed : SubCategoryOverride.None;
                    g.ZoneManager.AttachAndRegister(item, Council(g, seat));
                    return item;
                }
                var first = Place(1);
                var enemy = Place(2);
                Assert.AreEqual(identity, UniqueRule.UniqueIdentity(first), id);
                if (first.HasActiveKeyword("领袖")) first.SuppressKeyword("领袖", true);
                first.SetTapped(true);
                var other = Place(1);
                Assert.AreEqual(1, new[] { first, other }.Count(c => c.CurrentZone == CardZone.Graveyard), id);
                Assert.AreEqual(1, UniqueRule.SameIdentityOnField(g.CardManager, 1, identity).Count, id);
                Assert.IsTrue(UniqueRule.SameIdentityOnField(g.CardManager, 2, identity).SequenceEqual(new[] { enemy }), id);
            }
        }

        [Scenario("SCN-JC-ADMIT-LEADER")]
        public void Test领袖_不同身份也共享名额且不与敌方冲突()
        {
            foreach (string id in new[] { "JC010", "JC011", "JC023", "JC024", "JC037", "JC038" })
            {
                var g = JzWmFixture.Game();
                var leader = Field(g, id);
                Assert.IsTrue(LeaderRule.IsLeader(leader), id);
                var enemy = Field(g, id, 2);
                var rival = Field(g, id == "JC010" ? "JC011" : "JC010");
                Assert.AreEqual(1, new[] { leader, rival }.Count(c => c.CurrentZone == CardZone.Graveyard), id);
                Assert.AreEqual(1, LeaderRule.LeadersOnField(g.CardManager, 1).Count, id);
                Assert.AreEqual(CardZone.AreaZone, enemy.CurrentZone, id);
            }
        }

        [Scenario("SCN-JC-ADMIT-COUNCIL")]
        public void Test秘社结附_逐张校验双方宿主与打出落点()
        {
            foreach (string id in new[] { "JC009", "JC012", "JC025", "JC033", "JC034", "JC039" })
            {
                var g = BtFixture.Game();
                var item = Hand(g, id);
                Assert.IsFalse(g.CardManager.IsLegalPlayTarget(item, Council(g, 2)), id);
                Assert.IsTrue(g.CardManager.IsLegalPlayTarget(item, Council(g)), id);
                Assert.IsTrue(g.TurnManager.PlayCard(1, item.UID, targetCardUid: Council(g).UID), id);
                JzWmFixture.Settle(g);
                Assert.AreEqual(Council(g), item.AttachedTo, id);
            }
            foreach (string id in new[] { "JC027", "JC035" })
            {
                var g = BtFixture.Game();
                var item = Hand(g, id);
                Assert.IsFalse(g.TurnManager.PlayCard(1, item.UID, targetCardUid: Council(g).UID), id);
                Assert.IsTrue(g.TurnManager.PlayCard(1, item.UID, JzWmFixture.Area(g)), id);
                JzWmFixture.Settle(g);
                Assert.AreEqual(CardZone.AttachedZone, item.CurrentZone, id);
                Assert.AreEqual(JzWmFixture.Area(g), item.ZoneDetailId, id);
            }
        }

        [Scenario("SCN-JC-ADMIT-NO-GEAR")]
        public void TestJC001和030_拒绝装备仍允许非装备()
        {
            foreach (string id in new[] { "JC001", "JC030" })
            {
                var g = BtFixture.Game();
                var host = Field(g, id);
                var other = Field(g, "JC003");
                var gear = Hand(g, "JC020");
                Assert.IsTrue(g.CardManager.IsLegalPlayTarget(gear, other), id);
                Assert.IsFalse(g.CardManager.IsLegalPlayTarget(gear, host), id);
                Assert.IsFalse(g.TurnManager.PlayCard(1, gear.UID, targetCardUid: host.UID), id);
                var curse = Hand(g, "JC089");
                Assert.IsTrue(g.CardManager.IsLegalPlayTarget(curse, host), id);
            }
        }

        [Scenario("SCN-JC-ADMIT-DOMAIN")]
        public void TestJC001和018和030_忠诚阈值与逐点缩放随资产进出重算()
        {
            var g = BtFixture.Game();
            var owl = Field(g, "JC001");
            var blade = Field(g, "JC018");
            var bat = Field(g, "JC030");
            int power = blade.CurrentStrength;
            void Check(int count)
            {
                Assert.AreEqual(count >= 2 ? 1 : 0, owl.CurrentIconCount("先手调查"), "猫头鹰仅在两心时获白眼");
                Assert.AreEqual(power + count, blade.CurrentStrength, "魔刃传人每心加一黑刀");
                Assert.AreEqual(count >= 2 ? 1 : 0, bat.CurrentIconCount("调查"), "蝙蝠两血加一黑眼");
                Assert.AreEqual(count >= 2, bat.HasSubCategory("吸血鬼"));
                Assert.IsFalse(bat.HasStaticSubCategory("吸血鬼"));
            }
            Check(0);
            var one = JzWmFixture.Asset(g, 1, CardColor.Gray, MagicDomain.Mind, MagicDomain.Blood);
            Check(1);
            var two = JzWmFixture.Asset(g, 1, CardColor.Gray, MagicDomain.Mind, MagicDomain.Blood);
            Check(2);
            g.ZoneManager.MoveToHand(two, 1);
            Check(1);
            g.ZoneManager.MoveToHand(one, 1);
            Check(0);
        }

        [Scenario("SCN-JC-ADMIT-002")]
        [Scenario("SCN-JC-ADMIT-STRIKE")]
        public void Test现身_横置或袭击只能对本地区角色且按各自数值生效()
        {
            foreach (string id in new[] { "JC002", "JC023", "JC029", "JC030" })
            {
                var g = BtFixture.Game();
                var local = JzWmFixture.Field(g, JzWmFixture.Probe("local"), 2);
                var remote = JzWmFixture.Field(g, JzWmFixture.Probe("remote"), 2, 1);
                var source = Field(g, id);
                Assert.IsTrue(g.StackManager.IsEmpty, "正面直接登场不能冒充现身");
                source.SetCovert(true);
                var gw = TestGateway.Install(g, new AutoAnswerGateway { PreferUid = local.UID });
                g.CardManager.RevealCard(source);
                BtFixture.AssertStacked(g, source);
                var req = gw.LastOf(ChoiceRequest.Kind.SelectTarget);
                Assert.IsNotNull(req, id);
                Assert.IsTrue(req.OptionUids.Contains(local.UID) && !req.OptionUids.Contains(remote.UID), id);
                JzWmFixture.Settle(g);
                Assert.AreEqual(id == "JC002", local.IsTapped, id);
                Assert.AreEqual(id == "JC002" ? 0 : id == "JC023" ? 2 : 1, local.Damage, id);
                Assert.IsFalse(remote.IsTapped || remote.Damage != 0, id);
            }
        }

        [Scenario("SCN-JC-ADMIT-003")]
        public void TestJC003_跨区横置正面或暗藏者且可选自身()
        {
            foreach (bool covert in new[] { true, false })
            {
                var g = BtFixture.Game();
                var guard = Field(g, "JC003");
                var target = Field(g, "JC125", 2, 1);
                target.SetCovert(covert);
                var skill = BtFixture.Effect(guard, "JC003_1_Tap");
                Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(guard, skill, guard, g.CardManager, g.PlayerManager));
                int mana = g.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(g.EffectEngine.ActivateAbility(guard, skill, target));
                Assert.IsTrue(guard.IsTapped && !target.IsTapped);
                Assert.AreEqual(mana - 2, g.PlayerManager.GetAvailableMana(1));
                JzWmFixture.Settle(g);
                Assert.IsTrue(target.IsTapped);
            }
        }

        [Scenario("SCN-JC-ADMIT-005")]
        public void TestJC005_无心只选结附角色的附属有心时可选秘社附属且锁宣告条件()
        {
            var g = BtFixture.Game();
            var spell = Hand(g, "JC005");
            var badge = Badge(g, "JC012", 2);
            var gear = Hand(g, "JC020", 2);
            g.ZoneManager.AttachAndRegister(gear, Field(g, "JC125", 2));
            Assert.IsTrue(g.CardManager.IsLegalPlayTarget(spell, gear));
            Assert.IsFalse(g.CardManager.IsLegalPlayTarget(spell, badge));
            var asset = JzWmFixture.Asset(g, 1, CardColor.Gray, MagicDomain.Mind);
            Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID, targetCardUid: badge.UID));
            g.ZoneManager.MoveToHand(asset, 1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, badge.CurrentZone);
            Assert.AreEqual(CardZone.AttachedZone, gear.CurrentZone);
        }

        [Scenario("SCN-JC-ADMIT-006")]
        public void TestJC006_无领域不能选有领域的易主角色回拥有者手牌()
        {
            var g = BtFixture.Game();
            var spell = Hand(g, "JC006");
            var blank = Field(g, "JC016", 2);
            var ownerTwo = Field(g, "JC003", 2);
            g.ZoneManager.MoveToArea(ownerTwo, JzWmFixture.Area(g), 1);
            Assert.IsFalse(g.CardManager.IsLegalPlayTarget(spell, blank));
            Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID, targetCardUid: ownerTwo.UID));
            JzWmFixture.Settle(g);
            Assert.IsTrue(g.TurnManager.GetHandOf(2).Contains(ownerTwo));
            Assert.IsFalse(g.TurnManager.GetHandOf(1).Contains(ownerTwo));
        }

        [Scenario("SCN-JC-ADMIT-009")]
        public void TestJC009_打出后封印易主角色再遏制且科研所离场归还拥有者()
        {
            var g = BtFixture.Game();
            var area = JzWmFixture.Area(g);
            g.AreaManager.AddPowerMark(area, 2, 2);
            var victim = Field(g, "JC125", 2, 1);
            g.ZoneManager.ChangeController(victim, 1);
            var lab = Hand(g, "JC009");
            TestGateway.Install(g, new AutoAnswerGateway { PreferUid = victim.UID });
            Assert.IsTrue(g.TurnManager.PlayCard(1, lab.UID, targetCardUid: Council(g).UID));
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.SealedZone, victim.CurrentZone);
            Assert.AreEqual(lab, victim.SealedBy);
            Assert.AreEqual(1, g.AreaManager.GetPowerMark(area, 2));
            g.ZoneManager.MoveToGraveyard(lab, 1);
            Assert.IsNull(victim.SealedBy);
            Assert.IsTrue(g.TurnManager.GetHandOf(2).Contains(victim));
            Assert.IsFalse(g.TurnManager.GetHandOf(1).Contains(victim));
        }

        [Scenario("SCN-JC-ADMIT-010")]
        public void TestJC010_灵体授予且只消灭已横置角色()
        {
            var g = BtFixture.Game();
            var leader = Field(g, "JC010");
            Assert.IsTrue(DamageRules.IsSpirit(leader));
            var target = Field(g, "JC125", 2, 1);
            var skill = BtFixture.Effect(leader, "JC010_1_DestroyTapped");
            Assert.IsFalse(g.EffectEngine.ActivateAbility(leader, skill, target));
            Assert.IsFalse(leader.IsTapped);
            target.SetTapped(true);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(leader, skill, target));
            Assert.IsTrue(leader.IsTapped);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, target.CurrentZone);
        }

        [Scenario("SCN-JC-ADMIT-RENOWN")]
        [Scenario("SCN-JC-ADMIT-FAME")]
        public void TestJC011和018和023_声望或威名按所属时点只放一枚且横置不计()
        {
            foreach (string id in new[] { "JC011", "JC018", "JC023" })
            foreach (bool tapped in new[] { true, false })
            {
                var g = BtFixture.Game();
                var unit = Field(g, id);
                string area = JzWmFixture.Area(g);
                Assert.IsTrue(unit.HasActiveKeyword(id == "JC011" ? "声望" : "威名"), id);
                unit.SetTapped(tapped);
                int before = g.AreaManager.GetPowerMark(area, 1);
                if (id == "JC011") g.TurnManager.EmitPowerCombatEnded(area);
                else g.TurnManager.EmitPoints.OnCombatWon(1, area);
                Assert.AreEqual(tapped ? 0 : 1, g.StackManager.Entries.Count(e => e.SourceCardUid == unit.UID), id);
                JzWmFixture.Settle(g);
                Assert.AreEqual(before + (tapped ? 0 : 1), g.AreaManager.GetPowerMark(area, 1), id);
            }
        }

        [Scenario("SCN-JC-ADMIT-014-PUBLIC")]
        public void TestJC014_拒绝秘密派遣不扣费()
        {
            var g = BtFixture.Game();
            var knight = Hand(g, "JC014");
            int before = g.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(g.PlayerActionService.DeployCovert(1, knight.UID, JzWmFixture.Area(g)));
            Assert.AreEqual(CardZone.Hand, knight.CurrentZone);
            Assert.AreEqual(before, g.PlayerManager.GetAvailableMana(1));
            Assert.IsTrue(g.PlayerActionService.DeployCovert(1, Hand(g, "JC003").UID, JzWmFixture.Area(g)));
        }

        [Scenario("SCN-JC-ADMIT-MANEUVER")]
        public void TestJC014和023_对抗前选择其他地区移动()
        {
            foreach (string id in new[] { "JC014", "JC023" })
            {
                var g = BtFixture.Game();
                var unit = Field(g, id);
                string dest = JzWmFixture.Area(g, 1);
                TestGateway.Install(g, new AutoAnswerGateway { PreferUid = dest });
                g.TurnManager.CurrentPhase = TurnManager.TurnPhase.PreCombat;
                JzWmFixture.Invoke(g, "DoPreCombat");
                BtFixture.AssertStacked(g, unit);
                Assert.AreEqual(dest, g.StackManager.Top.TargetAreaId, id);
                JzWmFixture.Settle(g);
                Assert.AreEqual(dest, unit.ZoneDetailId, id);
            }
        }

        [Scenario("SCN-JC-ADMIT-016-DAMAGE")]
        public void TestJC016_杀伤一仅在有效参战时加入分配()
        {
            foreach (bool tapped in new[] { false, true })
            {
                var g = JzWmFixture.Game();
                Field(g, "JC016").SetTapped(tapped);
                int amount = -1;
                void Capture(CombatManager.CombatType type, int winner, int damage, int slot, Action done)
                { amount = damage; done?.Invoke(); }
                g.CombatManager.OnCombatWindowRequired += Capture;
                try { g.CombatManager.ResolveCombatFromDebug(CombatManager.CombatType.Strength, 1, 1, 3); }
                finally { g.CombatManager.OnCombatWindowRequired -= Capture; }
                Assert.AreEqual(tapped ? 3 : 4, amount);
            }
        }

        [Scenario("SCN-JC-ADMIT-021-PHASE")]
        public void TestJC021_合法槽组合在对抗前仍不得打出()
        {
            var g = BtFixture.Game();
            var spell = Hand(g, "JC021");
            var hero = Field(g, "JC125");
            var choices = new List<TargetChoice>
            {
                TargetChoice.Area(JzWmFixture.Area(g, 1)), TargetChoice.Card(hero.UID), TargetChoice.Empty
            };
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.PreCombat;
            Assert.IsFalse(g.TurnManager.PlayCard(1, spell.UID, null, null, choices));
            BtFixture.Action(g);
            Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID, null, null, choices));
            JzWmFixture.Settle(g);
            Assert.AreEqual(JzWmFixture.Area(g, 1), hero.ZoneDetailId);
        }

        [Scenario("SCN-JC-ADMIT-025-REBATE")]
        [Scenario("SCN-JC-ADMIT-042")]
        public void TestJC025和042_费用按组织或血领域命中且一次消费不串通道()
        {
            foreach (string id in new[] { "JC025", "JC042" })
            {
                var g = BtFixture.Game();
                bool hunter = id == "JC025";
                var source = hunter ? Badge(g, id) : Field(g, id);
                var skill = BtFixture.Effect(source, hunter ? "JC025_1_CostReduce" : "JC042_1_CostReduce2");
                Assert.IsTrue(g.EffectEngine.ActivateAbility(source, skill, null));
                JzWmFixture.Settle(g);
                if (hunter) Assert.IsTrue(source.IsTapped);
                else Assert.AreEqual(CardZone.Graveyard, source.CurrentZone);
                var hit = Hand(g, hunter ? "JC016" : "JC029");
                int Quote(CardInstance card, string channel = "打出")
                    => g.EffectEngine.GetCostModification(1, card, card.PlayerTemplate.CardName, card.PlayerTemplate.Organization, channel);
                Assert.AreEqual(0, Quote(Hand(g, "JC003")));
                Assert.AreEqual(hunter ? 1 : 2, Quote(hit));
                Assert.AreEqual(hunter ? 1 : 0, Quote(hit, "现身"));
                if (!hunter) Assert.AreEqual(2, Quote(Hand(g, "JC044")), "非血的鸣钟教派也命中");
                int before = g.PlayerManager.GetAvailableMana(1);
                BtFixture.Action(g);
                Assert.IsTrue(g.TurnManager.PlayCard(1, hit.UID, JzWmFixture.Area(g)));
                Assert.AreEqual(before - (hunter ? 2 : 0), g.PlayerManager.GetAvailableMana(1));
                JzWmFixture.Settle(g);
                var next = Hand(g, hunter ? "JC016" : "JC044");
                Assert.AreEqual(0, Quote(next));
                Assert.AreEqual(0, Quote(next, "现身"));
            }
        }

        [Scenario("SCN-JC-ADMIT-012-RESOLVE")]
        [Scenario("SCN-JC-ADMIT-025-PAID")]
        public void TestJC012和025_徽记横置牺牲付一费后横置角色或展示猎手()
        {
            foreach (string id in new[] { "JC012", "JC025" })
            {
                var g = BtFixture.Game();
                var badge = Badge(g, id);
                var target = Field(g, "JC125", 2);
                var hunter = g.CardManager.CreateCardInstance(Load("JC014"), 1);
                g.ZoneManager.MoveToDeckTop(hunter, 1);
                TestGateway.Install(g, new AutoAnswerGateway { PreferUid = hunter.UID });
                int before = g.PlayerManager.GetAvailableMana(1);
                var skill = BtFixture.Effect(badge, id == "JC012" ? "JC012_2_Tap" : "JC025_2_SearchHunter");
                int badgeDeaths = 0;
                g.CardManager.OnCardDied += card => { if (card == badge) badgeDeaths++; };
                var outcome = Script.Net.PublicHistoryOutcome.Incomplete;
                g.TurnManager.OnStackEntryFinished += entry =>
                {
                    if (entry.EffectDataEffect?.EffectId == skill.EffectId) outcome = entry.HistoryOutcome;
                };
                Assert.IsTrue(g.EffectEngine.ActivateAbility(badge, skill, id == "JC012" ? target : null));
                Assert.AreEqual(before - 1, g.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(CardZone.Graveyard, badge.CurrentZone);
                JzWmFixture.Settle(g);
                if (id == "JC012")
                {
                    Assert.IsTrue(target.IsTapped && target.CurrentZone == CardZone.AreaZone);
                    Assert.AreEqual(1, badgeDeaths);
                    Assert.AreEqual(Script.Net.PublicHistoryOutcome.Succeeded, outcome,
                        "横置与牺牲已在发动前支付，结算不得再次牺牲墓地里的徽记");
                }
                else
                {
                    Assert.AreEqual(CardZone.Hand, hunter.CurrentZone);
                    Assert.IsTrue(g.TurnManager.ToSnapshot().RevealLog.Any(e => e.Card?.Uid == hunter.UID));
                }
            }
        }

        [Scenario("SCN-JC-ADMIT-044")]
        public void TestJC044_强制进场标志可支付行动遏制一()
        {
            var g = BtFixture.Game();
            var area = JzWmFixture.Area(g);
            g.AreaManager.AddPowerMark(area, 2, 2);
            var source = Field(g, "JC044");
            BtFixture.AssertStacked(g, source);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, source.Counters["时间标志"]);
            var ability = BtFixture.Effect(source, "JC044_B_RemoveTimeMarkerToCurb");
            BtFixture.Action(g);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(source, ability, null, -1, null, null, source.UID));
            Assert.IsFalse(source.Counters.TryGetValue("时间标志", out var count) && count > 0);
            Assert.AreEqual(2, g.AreaManager.GetPowerMark(area, 2));
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, g.AreaManager.GetPowerMark(area, 2));
        }
    }
}
