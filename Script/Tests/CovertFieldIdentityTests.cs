using System.Linq;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    public sealed class CovertFieldIdentityTests : TestRunner
    {
        private static CardInstance New(GameInitializer g, string id, int player = 1)
            => g.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId(id), player);

        private static CardInstance Hand(GameInitializer g, string id)
        {
            var card = New(g, id);
            g.ZoneManager.MoveToHand(card, 1);
            return card;
        }

        private static CardInstance AreaAttachment(GameInitializer g, bool hidden, int area = 0)
        {
            var card = New(g, "JZ072", 2);
            g.ZoneManager.AttachAndRegister(card, null, JzWmFixture.Area(g, area));
            if (hidden) card.SetCovert(true);
            Assert.AreEqual(CardZone.AttachedZone, card.CurrentZone);
            Assert.AreEqual(hidden, card.IsCovert);
            return card;
        }

        [Scenario("SCN-R187-TAP-MAGE")]
        public void TestCQ003_BQ013_法师现身前不可支付横置代价()
        {
            foreach (var id in new[] { "CQ003", "BQ013" })
            foreach (bool reveal in new[] { false, true })
            {
                var g = BtFixture.Game();
                string from = JzWmFixture.Area(g), to = JzWmFixture.Area(g, 1);
                var victim = JzWmFixture.Field(g, ChoiceSpecTextSource.LoadByCardId("JC125"), 2);
                var spell = Hand(g, id);
                var mage = Hand(g, "JC031");
                Assert.IsTrue(g.TurnManager.DeployCovert(1, mage.UID, from));
                JzWmFixture.Settle(g);
                if (reveal) Assert.IsTrue(g.CardManager.RevealCard(mage));
                JzWmFixture.Settle(g);
                BtFixture.Action(g);
                Assert.AreEqual(reveal, g.TurnManager.GetExtraCostTapCandidates(1, "法师").Contains(mage), id);
                var before = g.PlayerManager.GetAvailableMana(1);
                bool played = id == "CQ003"
                    ? g.TurnManager.PlayCard(1, spell.UID,
                        multiChoices: new[] { TargetChoice.Area(to), TargetChoice.Card(victim.UID) },
                        extraRevealUids: new[] { mage.UID })
                    : g.TurnManager.PlayCard(1, spell.UID, targetUid: to, extraRevealUids: new[] { mage.UID });
                Assert.AreEqual(reveal, played, id + " " + g.TurnManager.LastPlayDenyReason);
                Assert.AreEqual(reveal, mage.IsTapped, id);
                if (!reveal)
                {
                    Assert.AreEqual(before, g.PlayerManager.GetAvailableMana(1));
                    Assert.AreEqual(CardZone.Hand, spell.CurrentZone);
                    Assert.IsTrue(g.StackManager.IsEmpty);
                    continue;
                }
                if (id == "BQ013") Assert.AreEqual(before - 3, g.PlayerManager.GetAvailableMana(1));
                JzWmFixture.Settle(g);
                if (id == "CQ003")
                {
                    Assert.AreEqual(to, victim.ZoneDetailId);
                    Assert.IsTrue(victim.IsTapped);
                }
            }
        }

        [Scenario("SCN-R187-DESTROY-ATTACHMENT")]
        public void TestXQ050_XG042_只消灭正面地区附属且秘密计划仍是附属()
        {
            foreach (var id in new[] { "XQ050", "XG042" })
            {
                var g = BtFixture.Game();
                var hidden = AreaAttachment(g, true);
                var visible = AreaAttachment(g, false);
                var plan = New(g, "BH005", 2);
                SecretPlanRule.SetFaceDown(plan, true);
                g.ZoneManager.AttachAndRegister(plan, CouncilMarks.GetCouncil(g.ZoneManager, 2));
                Assert.IsTrue(SecretPlanRule.IsFaceDown(plan));
                var attachments = g.ZoneManager.GetFieldAttachments(2);
                Assert.IsTrue(attachments.Contains(visible) && attachments.Contains(plan));
                Assert.IsFalse(attachments.Contains(hidden));
                if (id == "XG042") g.AreaManager.AddDestroyMark(JzWmFixture.Area(g));
                var asset = New(g, "JC031");
                g.ZoneManager.MoveToAsset(asset, 1);
                var spell = Hand(g, id);
                BtFixture.Action(g);
                bool played = id == "XQ050"
                    ? g.TurnManager.PlayCard(1, spell.UID, extraSacrificeUid: asset.UID)
                    : g.TurnManager.PlayCard(1, spell.UID, modeIndex: 1);
                Assert.IsTrue(played, id + " " + g.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(g);
                Assert.AreEqual(CardZone.AttachedZone, hidden.CurrentZone, id + " 不可消灭暗藏者");
                Assert.IsTrue(hidden.IsCovert);
                Assert.AreEqual(CardZone.Graveyard, visible.CurrentZone, id + " 正面地区附属仍被消灭");
                Assert.AreEqual(id == "XQ050" ? CardZone.Graveyard : CardZone.AttachedZone, plan.CurrentZone,
                    "秘密计划仍按附属处理，且不属于已毁灭地区");
            }
        }

        [Scenario("SCN-R187-RETURN")]
        public void TestBQ063_触手地区两类暗藏者一并回手()
        {
            var g = BtFixture.Game();
            var hidden = AreaAttachment(g, true);
            var visible = AreaAttachment(g, false);
            var far = AreaAttachment(g, true, 1);
            var ordinary = JzWmFixture.Field(g, ChoiceSpecTextSource.LoadByCardId("JC125"), 2);
            ordinary.SetCovert(true);
            JzWmFixture.Field(g, JzWmFixture.Load("TK", "TK010_chushou"));
            var spell = Hand(g, "BQ063");
            BtFixture.Action(g);
            Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID, modeIndex: 1));
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Hand, hidden.CurrentZone);
            Assert.AreEqual(CardZone.Hand, ordinary.CurrentZone);
            Assert.AreEqual(CardZone.AttachedZone, visible.CurrentZone);
            Assert.AreEqual(CardZone.AttachedZone, far.CurrentZone);
        }

        [Scenario("SCN-R187-LOCKED-AREA")]
        public void TestMSJC014_仅有地区附属也可作为锁定地点且跨区遵循洗混顺序()
        {
            var g = BtFixture.Game();
            var area = JzWmFixture.Area(g);
            var hidden = AreaAttachment(g, true);
            g.CardManager.AddCounter(hidden, "锁定标志", 1);
            Assert.IsTrue(g.EffectEngine.CollectLockedCards().SequenceEqual(new[] { hidden }));
            var ordinary = JzWmFixture.Field(g, ChoiceSpecTextSource.LoadByCardId("JC125"), 2);
            ordinary.SetCovert(true);
            g.CardManager.AddCounter(ordinary, "锁定标志", 1);
            Assert.AreEqual(2, g.ZoneManager.ShuffleCovertInArea(area, 2, new WmFeedbackD5Tests.FixedShuffleRng()));
            Assert.IsTrue(g.EffectEngine.CollectLockedCards().SequenceEqual(new[] { hidden, ordinary }));
        }
    }
}
