using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    public class JcAdmissionBTests : TestRunner
    {
        protected override bool CollectBetweenCases => true;

        private static PlayerCardData Load(string id) => ChoiceSpecTextSource.LoadByCardId(id);

        private static CardInstance Hand(GameInitializer g, string id)
        {
            var c = g.CardManager.CreateCardInstance(Load(id), 1);
            g.ZoneManager.MoveToHand(c, 1);
            return c;
        }

        [Scenario("SCN-JC-ADMIT-051-UNIQUE")]
        [Scenario("SCN-JC-ADMIT-051-LEADER")]
        [Scenario("SCN-JC-ADMIT-052-UNIQUE")]
        [Scenario("SCN-JC-ADMIT-052-LEADER")]
        [Scenario("SCN-JC-ADMIT-053-UNIQUE")]
        [Scenario("SCN-JC-ADMIT-066-UNIQUE")]
        [Scenario("SCN-JC-ADMIT-067-UNIQUE")]
        [Scenario("SCN-JC-ADMIT-067-LEADER")]
        [Scenario("SCN-JC-ADMIT-068-UNIQUE")]
        [Scenario("SCN-JC-ADMIT-080-UNIQUE")]
        [Scenario("SCN-JC-ADMIT-081-UNIQUE")]
        public void Test独有和领袖_手牌不占位横置占位离场释放()
        {
            foreach (var (id, name) in new[] {
                ("JC051", "诺恩纳格斯塔"), ("JC052", "诗寇蒂"), ("JC053", "鸣钟教派徽记"),
                ("JC066", "瑟琳娜"), ("JC067", "约翰·F·纳特里"), ("JC068", "阿格斯IV"),
                ("JC080", "凯拉·歌迪亚"), ("JC081", "亚洛尔") })
            {
                var g = BtFixture.Game();
                var c = Hand(g, id);
                bool leader = id == "JC051" || id == "JC052" || id == "JC067";
                bool Occupies() => UniqueRule.SameIdentityOnField(g.CardManager, 1, name).Contains(c);
                bool Leads() => LeaderRule.LeadersOnField(g.CardManager, 1).Contains(c);
                Assert.IsFalse(Occupies(), id);
                if (id == "JC053" || id == "JC068")
                {
                    var council = g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
                    Assert.IsTrue(g.CardManager.IsLegalPlayTarget(c, council), id);
                    g.ZoneManager.AttachAndRegister(c, council);
                }
                else g.ZoneManager.MoveToArea(c, JzWmFixture.Area(g), 1);
                JzWmFixture.Settle(g);
                c.SetTapped(true);
                Assert.IsTrue(Occupies(), id);
                Assert.AreEqual(leader, Leads(), id);
                Assert.IsFalse(UniqueRule.SameIdentityOnField(g.CardManager, 2, name).Contains(c), id);
                g.ZoneManager.MoveToHand(c, 1);
                Assert.IsFalse(Occupies(), id);
                Assert.IsFalse(Leads(), id);
            }
        }

        [Scenario("SCN-JC-ADMIT-056-PUBLIC")]
        [Scenario("SCN-JC-ADMIT-059-PUBLIC")]
        [Scenario("SCN-JC-ADMIT-067-PUBLIC")]
        [Scenario("SCN-JC-ADMIT-070-PUBLIC")]
        [Scenario("SCN-JC-ADMIT-072-PUBLIC")]
        [Scenario("SCN-JC-ADMIT-075-PUBLIC")]
        [Scenario("SCN-JC-ADMIT-079-PUBLIC")]
        [Scenario("SCN-JC-ADMIT-080-PUBLIC")]
        public void Test公开_实际手牌不能秘密派遣()
        {
            var g = BtFixture.Game();
            Assert.IsTrue(g.TurnManager.CanDeployCovert(Hand(g, "JC088")));
            foreach (var id in new[] { "JC056", "JC059", "JC067", "JC070", "JC072", "JC075", "JC079", "JC080" })
            {
                var c = Hand(g, id);
                Assert.IsFalse(g.TurnManager.CanDeployCovert(c), id);
                Assert.IsFalse(g.TurnManager.DeployCovert(1, c.UID, JzWmFixture.Area(g)), id);
                Assert.AreEqual(CardZone.Hand, c.CurrentZone, id);
            }
        }

        [Scenario("SCN-JC-ADMIT-067-MARK")]
        [Scenario("SCN-JC-ADMIT-067-RENOWN")]
        [Scenario("SCN-JC-ADMIT-070-RENOWN")]
        [Scenario("SCN-JC-ADMIT-070-MARK")]
        [Scenario("SCN-JC-ADMIT-076-MARK")]
        [Scenario("SCN-JC-ADMIT-076-RENOWN")]
        [Scenario("SCN-JC-ADMIT-080-RENOWN")]
        [Scenario("SCN-JC-ADMIT-080-MARK")]
        public void Test声望_正面未横置在地区对抗结束才结算()
        {
            foreach (var id in new[] { "JC067", "JC070", "JC076", "JC080" })
            foreach (bool tapped in new[] { false, true })
            {
                var g = BtFixture.Game();
                var area = JzWmFixture.Area(g);
                var actor = JzWmFixture.Field(g, Load(id));
                actor.SetTapped(tapped);
                Assert.AreEqual(tapped ? 0 : 1, RenownRule.CountRenownCharacters(g.ZoneManager, area, 1), id);
                int before = g.AreaManager.GetPowerMark(area, 1);
                g.TurnManager.EmitPowerCombatEnded(area);
                Assert.AreEqual(before, g.AreaManager.GetPowerMark(area, 1), id);
                if (!tapped) BtFixture.AssertStacked(g, actor);
                JzWmFixture.Settle(g);
                int gain = tapped ? 0 : (g.EffectEngine.AreaHasRenownDouble(area) ? 2 : 1);
                Assert.AreEqual(before + gain, g.AreaManager.GetPowerMark(area, 1), id);
            }
        }

        [Scenario("SCN-JC-ADMIT-069-EQUIP")]
        public void TestJC069_装备可选普通角色不能选警犬()
        {
            var g = BtFixture.Game();
            var dog = JzWmFixture.Field(g, Load("JC069"));
            var other = JzWmFixture.Field(g, JzWmFixture.Probe("jc069-other"));
            var equip = Hand(g, "JC093");
            Assert.IsTrue(g.CardManager.IsLegalPlayTarget(equip, other));
            Assert.IsFalse(g.CardManager.IsLegalPlayTarget(equip, dog));
        }

        [Scenario("SCN-JC-ADMIT-075-BOUNCE")]
        public void TestJC075_跨区选本方非自身实付二横置回拥有者手()
        {
            var g = BtFixture.Game();
            var c = JzWmFixture.Field(g, Load("JC075"));
            var target = JzWmFixture.Field(g, JzWmFixture.Probe("jc075-ally"), 2, 1);
            var effect = BtFixture.Effect(c, "JC075_2_ReturnAlly");
            Assert.IsFalse(ActivateEligibility.IsLegalActivateTarget(c, effect, c, g.CardManager));
            Assert.IsFalse(ActivateEligibility.IsLegalActivateTarget(c, effect, target, g.CardManager));
            g.ZoneManager.ChangeController(target, 1);
            Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(c, effect, target, g.CardManager));
            int before = g.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(c, effect, target));
            BtFixture.AssertStacked(g, c);
            Assert.AreEqual(before - 2, g.PlayerManager.GetAvailableMana(1));
            Assert.IsTrue(c.IsTapped);
            Assert.AreEqual(CardZone.AreaZone, target.CurrentZone);
            JzWmFixture.Settle(g);
            Assert.IsTrue(g.ZoneManager.GetZoneCards(CardZone.Hand, 2).Contains(target));
            Assert.IsFalse(g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Contains(target));
        }

        [Scenario("SCN-JC-ADMIT-081-SPIRIT")]
        public void TestJC081_领域领先防伤平手不防()
        {
            var g = BtFixture.Game();
            var angel = JzWmFixture.Field(g, Load("JC081"));
            g.CardManager.DealDamageToInstance(angel, 1);
            Assert.AreEqual(0, angel.Damage);
            JzWmFixture.Field(g, Load("JC081"), 2);
            g.CardManager.DealDamageToInstance(angel, 1);
            Assert.AreEqual(1, angel.Damage);
        }

        [Scenario("SCN-JC-ADMIT-087-WITHDRAW")]
        public void TestJC087_敌方赢区时撤回而非潜伏()
        {
            var g = BtFixture.Game();
            var ally = JzWmFixture.Field(g, JzWmFixture.Probe("jc087-ally"));
            var c = Hand(g, "JC087");
            TestGateway.InstallAny(g, new AutoAnswerGateway { PreferUid = ally.UID });
            var area = JzWmFixture.Area(g);
            g.ZoneManager.MoveToArea(c, area, 1);
            JzWmFixture.Settle(g);
            Assert.IsTrue(ally.IsCovert);
            Assert.IsFalse(c.IsCovert);
            g.AreaManager.ResolveAreaWon(area, 2);
            Assert.IsTrue(g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Contains(c));
            Assert.AreEqual(CardZone.Deck, ally.CurrentZone);
        }

        [Scenario("SCN-JC-ADMIT-058-DESTROY")]
        [Scenario("SCN-JC-ADMIT-088-DESTROY")]
        public void TestJC058与088_现身实选本区合法目标并复核翻面()
        {
            foreach (var id in new[] { "JC058", "JC088" })
            foreach (bool changed in new[] { false, true })
            {
                var g = BtFixture.Game();
                bool covert = id == "JC058";
                CardInstance Victim(string name, int area, int cost, bool hidden)
                {
                    var probe = JzWmFixture.Probe(name);
                    probe.Cost = cost;
                    var card = JzWmFixture.Field(g, probe, 2, area);
                    card.SetCovert(hidden);
                    return card;
                }
                var far = Victim("jc-far", 1, 2, covert);
                var wrong = Victim("jc-three", 0, 3, false);
                var valid = Victim("jc-target", 0, 2, covert);
                var other = Victim("jc-other", 0, 1, covert);
                var gateway = TestGateway.InstallAny(g, new AutoAnswerGateway { PreferUid = valid.UID });
                var c = JzWmFixture.Field(g, Load(id));
                c.SetCovert(true);
                Assert.IsTrue(g.CardManager.RevealCard(c), id);
                BtFixture.AssertStacked(g, c);
                var options = gateway.Requests.First(r => r.OptionUids != null && r.OptionUids.Contains(valid.UID)).OptionUids;
                Assert.IsTrue(options.Contains(other.UID) && !options.Contains(far.UID) &&
                    !options.Contains(wrong.UID) && !options.Contains(c.UID), id);
                if (changed)
                {
                    if (covert) Assert.IsTrue(g.CardManager.RevealCard(valid));
                    else valid.SetCovert(true);
                }
                JzWmFixture.Settle(g);
                Assert.AreEqual(changed ? CardZone.AreaZone : CardZone.Graveyard, valid.CurrentZone, id);
                Assert.AreEqual(CardZone.AreaZone, other.CurrentZone, id);
            }
        }

        [Scenario("SCN-JC-ADMIT-088-LATENT")]
        public void TestJC088_实付二潜伏且旧行动不作用于回场新版本()
        {
            foreach (bool changed in new[] { false, true })
            {
                var g = BtFixture.Game();
                var c = JzWmFixture.Field(g, Load("JC088"));
                int before = g.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(g.EffectEngine.ActivateAbility(c, BtFixture.Effect(c, "JC088_2_Latent"), null));
                BtFixture.AssertStacked(g, c);
                Assert.AreEqual(before - 2, g.PlayerManager.GetAvailableMana(1));
                Assert.IsFalse(c.IsCovert);
                if (changed)
                {
                    g.ZoneManager.MoveToHand(c, 1);
                    g.ZoneManager.MoveToArea(c, JzWmFixture.Area(g), 1);
                }
                JzWmFixture.Settle(g);
                Assert.AreEqual(!changed, c.IsCovert);
            }
        }

        [Scenario("SCN-JC-ADMIT-053-REDUCE")]
        public void TestJC053_横置实付减一且两路共享()
        {
            foreach (bool reveal in new[] { false, true })
            {
                var g = BtFixture.Game();
                var badge = Hand(g, "JC053");
                g.ZoneManager.AttachAndRegister(badge, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);
                var worm = Hand(g, "JC054");
                if (reveal)
                {
                    worm.SetCovert(true);
                    g.ZoneManager.MoveToArea(worm, JzWmFixture.Area(g), 1);
                }
                Assert.IsTrue(g.EffectEngine.ActivateAbility(badge, BtFixture.Effect(badge, "JC053_1_CostReduce"), null));
                Assert.IsTrue(badge.IsTapped);
                JzWmFixture.Settle(g);
                BtFixture.Action(g);
                int Reduction(CardInstance card, string via) => g.EffectEngine.GetCostModification(1, card,
                    card.PlayerTemplate.CardName, card.PlayerTemplate.Organization, via);
                Assert.AreEqual(1, Reduction(worm, "打出"));
                Assert.AreEqual(1, Reduction(worm, "现身"));
                Assert.AreEqual(0, Reduction(Hand(g, "JC071"), "打出"));
                int before = g.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(reveal ? g.TurnManager.RevealCovert(1, worm.UID)
                    : g.TurnManager.PlayCard(1, worm.UID, JzWmFixture.Area(g)));
                Assert.AreEqual(before - 3, g.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(0, Reduction(worm, "打出"));
                Assert.AreEqual(0, Reduction(worm, "现身"));
            }
        }

        [Scenario("SCN-JC-ADMIT-071-DEFENSE")]
        public void TestJC071_助防限本地区其他本方角色且实际支付横置()
        {
            var g = BtFixture.Game();
            var source = JzWmFixture.Field(g, Load("JC071"));
            var ally = JzWmFixture.Field(g, JzWmFixture.Probe("jc071-ally"));
            var effect = BtFixture.Effect(source, "JC071_1_DefenseUp");
            bool CanPick(CardInstance c) => ActivateEligibility.IsLegalActivateTarget(source, effect, c, g.CardManager);
            Assert.IsFalse(CanPick(source));
            Assert.IsFalse(CanPick(JzWmFixture.Field(g, JzWmFixture.Probe("jc071-foe"), 2)));
            Assert.IsFalse(CanPick(JzWmFixture.Field(g, JzWmFixture.Probe("jc071-far"), 1, 1)));
            Assert.IsTrue(CanPick(ally));
            int before = ally.CurrentDefense;
            Assert.IsTrue(g.EffectEngine.ActivateAbility(source, effect, ally));
            Assert.IsTrue(source.IsTapped);
            JzWmFixture.Settle(g);
            Assert.AreEqual(before + 1, ally.CurrentDefense);
            g.EffectEngine.ExpireTurnEndEffects(g.TurnManager.TurnCount);
            Assert.AreEqual(before, ally.CurrentDefense);
        }
    }
}
