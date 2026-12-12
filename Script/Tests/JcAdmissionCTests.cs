using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    public sealed class JcAdmissionCTests : TestRunner
    {
        private static PlayerCardData Load(string id) => ChoiceSpecTextSource.LoadByCardId(id);

        private static CardInstance Field(GameInitializer g, string id, int player = 1)
            => JzWmFixture.Field(g, Load(id), player);

        private static CardInstance Hand(GameInitializer g, string id)
            => BtFixture.Hand(g, Load(id).UID);

        [Scenario("SCN-JC091-HUMAN")]
        [Scenario("SCN-JC102-DAMAGE")]
        [Scenario("SCN-JC118-SKIP")]
        public void Test行动阶段限制_同一目标阶段外拒绝阶段内实际结算()
        {
            foreach (string id in new[] { "JC091", "JC102", "JC118" })
            {
                var g = BtFixture.Game();
                var victim = JzWmFixture.Field(g, JzWmFixture.Probe("human", "人类"), 2);
                var other = JzWmFixture.Field(g, JzWmFixture.Probe("non-human", "梦魇"), 2);
                var card = Hand(g, id);
                string area = JzWmFixture.Area(g);
                bool Play() => id == "JC118" ? g.PlayerActionService.PlayCard(1, card.UID, area, null)
                    : g.PlayerActionService.PlayCard(1, card.UID, null, victim.UID);
                int mana = g.PlayerManager.GetAvailableMana(1);
                g.TurnManager.CurrentPhase = TurnManager.TurnPhase.StartDraw;
                Assert.IsFalse(Play(), id + " 抓牌步骤拒绝");
                Assert.AreEqual(CardZone.Hand, card.CurrentZone);
                Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1));
                BtFixture.Action(g);
                if (id == "JC091")
                    Assert.IsFalse(g.PlayerActionService.PlayCard(1, card.UID, null, other.UID), "不得消灭非人类");
                Assert.IsTrue(Play(), id + " " + g.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(g);
                if (id == "JC091") Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone);
                if (id == "JC102") Assert.AreEqual(1, victim.Damage);
                if (id == "JC118")
                {
                    foreach (var step in new[] { "调查", "战斗", "势力" })
                    {
                        Assert.IsTrue(g.EffectEngine.AreaSkipsCombat(area, step), step);
                        Assert.IsFalse(g.EffectEngine.AreaSkipsCombat(JzWmFixture.Area(g, 1), step), step);
                    }
                    g.EffectEngine.ExpireTurnEndEffects(g.EffectEngine.CurrentTurn);
                    Assert.IsFalse(g.EffectEngine.AreaSkipsCombat(area, "调查"), "不跨回合");
                }
            }
        }

        private sealed class SecondArea : Script.Game.IRandomSource
        {
            public int Next(int maxExclusive) => maxExclusive > 1 ? 1 : 0;
            public int Next(int minInclusive, int maxExclusive) => minInclusive + Next(maxExclusive - minInclusive);
            public void Shuffle<T>(IList<T> list) { }
        }

        [Scenario("SCN-JC092-PUBLIC")]
        [Scenario("SCN-JC133-CHAOS")]
        public void Test墓地双槽_公开可以暗藏进场且混乱复活重新决定落点()
        {
            foreach (bool covert in new[] { true, false })
            {
                var g = BtFixture.Game();
                var subject = BtFixture.Grave(g, Load(covert ? "JC098" : "XG015"));
                var card = Hand(g, covert ? "JC092" : "JC133");
                string area = JzWmFixture.Area(g);
                g.TurnManager.SetRandomSource(new SecondArea());
                var slots = new List<TargetChoice> { TargetChoice.Area(area), TargetChoice.Card(subject.UID) };
                Assert.IsTrue(g.TurnManager.PlayCard(1, card.UID, null, null, slots), g.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(g);
                Assert.AreEqual(CardZone.AreaZone, subject.CurrentZone);
                Assert.AreEqual(covert, subject.IsCovert);
                Assert.AreEqual(covert ? area : JzWmFixture.Area(g, 1), subject.ZoneDetailId);
                if (!covert) Assert.IsTrue(subject.HasSubCategory("不死生物"));
            }
        }

        [Scenario("SCN-JC094-UNIQUE")]
        [Scenario("SCN-JC095-UNIQUE")]
        [Scenario("SCN-JC096-UNIQUE")]
        [Scenario("SCN-JC108-UNIQUE")]
        [Scenario("SCN-JC109-UNIQUE")]
        [Scenario("SCN-JC121-UNIQUE")]
        [Scenario("SCN-JC122-UNIQUE")]
        [Scenario("SCN-JC123-UNIQUE")]
        [Scenario("SCN-JC124-UNIQUE")]
        public void Test独有角色_按控制者分开限制并处理重复进场()
        {
            foreach (var (id, identity) in new[] {
                ("JC094","汀巴巴迪"), ("JC095","唐·格鲁尼"), ("JC096","阿格里帕之犬"),
                ("JC108","乔治·帕佐"), ("JC109","巴德勒"), ("JC121","空鸣御守"),
                ("JC122","哈克·亚当斯"), ("JC123","朱迪"), ("JC124","尼古拉斯·勒梅") })
            {
                var g = JzWmFixture.Game();
                var first = Field(g, id);
                var opposing = Field(g, id, 2);
                Assert.AreEqual(identity, UniqueRule.UniqueIdentity(first), id);
                if (first.HasActiveKeyword("领袖")) first.SuppressKeyword("领袖", true);
                first.SetTapped(true);
                var duplicate = Field(g, id);
                Assert.AreEqual(CardZone.Graveyard, duplicate.CurrentZone, id + " 重复进场处理");
                Assert.IsTrue(UniqueRule.SameIdentityOnField(g.CardManager, 1, identity).SequenceEqual(new[] { first }), id);
                Assert.IsTrue(UniqueRule.SameIdentityOnField(g.CardManager, 2, identity).SequenceEqual(new[] { opposing }), id);
            }
        }

        [Scenario("SCN-JC095-LEADER")]
        public void TestJC095_异名领袖也共用控制者限额()
        {
            var g = JzWmFixture.Game();
            var leader = Field(g, "JC095");
            Assert.IsTrue(LeaderRule.IsLeader(leader));
            var another = Field(g, "JC011");
            Assert.AreEqual(CardZone.Graveyard, another.CurrentZone);
            Assert.AreEqual(leader, LeaderRule.LeadersOnField(g.CardManager, 1).Single());
        }

        [Scenario("SCN-JC095-RENOWN")]
        public void TestJC095_声望进入地区对抗结束触发且横置不贡献()
        {
            foreach (bool tapped in new[] { false, true })
            {
                var g = BtFixture.Game();
                var source = Field(g, "JC095");
                JzWmFixture.Settle(g);
                source.SetTapped(tapped);
                string area = JzWmFixture.Area(g);
                int before = g.AreaManager.GetPowerMark(area, 1);
                g.TurnManager.EmitPowerCombatEnded(area);
                JzWmFixture.Settle(g);
                Assert.AreEqual(before + (tapped ? 0 : 1), g.AreaManager.GetPowerMark(area, 1));
            }
        }

        [Scenario("SCN-JC098-PUBLIC")]
        [Scenario("SCN-JC112-PUBLIC")]
        [Scenario("SCN-JC121-PUBLIC")]
        public void Test公开角色_阻止真实秘密派遣()
        {
            foreach (var id in new[] { "JC098", "JC112", "JC121" })
            {
                var g = BtFixture.Game();
                var card = Hand(g, id);
                Assert.IsTrue(card.HasPublicKeyword, id);
                Assert.IsFalse(g.PlayerActionService.DeployCovert(1, card.UID, JzWmFixture.Area(g)), id);
                Assert.AreEqual(CardZone.Hand, card.CurrentZone);
                Assert.IsTrue(g.PlayerActionService.DeployCovert(1, Hand(g, "JC125").UID, JzWmFixture.Area(g)), "同席非公开角色可派遣");
            }
        }

        [Scenario("SCN-JC099-SPIRIT")]
        [Scenario("SCN-JC111-SPIRIT")]
        [Scenario("SCN-JC113-SPIRIT")]
        [Scenario("SCN-JC121-SPIRIT")]
        public void Test灵体_实际防伤与失去关键词时的对照()
        {
            foreach (var id in new[] { "JC099", "JC111", "JC113", "JC121" })
            {
                var g = JzWmFixture.Game();
                var source = Field(g, id);
                Field(g, "JC110");
                Assert.IsTrue(DamageRules.IsSpiritPrevention(source, g.ZoneManager), id + " 领域占优可防伤");
                source.SuppressKeyword("灵体", true);
                Assert.IsFalse(DamageRules.IsSpiritPrevention(source, g.ZoneManager), id + " 失去灵体不防伤");
            }
        }

        [Scenario("SCN-JC111-EQUIPMENT")]
        [Scenario("SCN-JC112-EQUIPMENT")]
        [Scenario("SCN-JC093-TARGET")]
        [Scenario("SCN-JC101-TARGET")]
        [Scenario("SCN-JC116-TARGET")]
        public void Test不可装备_两个装备拒绝且普通角色与非装备附属不误拦()
        {
            foreach (var id in new[] { "JC111", "JC112" })
            {
                var g = BtFixture.Game();
                var host = Field(g, id);
                var normal = Field(g, "JC125");
                foreach (string gear in new[] { "JC093", "JC116" })
                {
                    var card = Hand(g, gear);
                    Assert.IsFalse(g.CardManager.IsLegalPlayTarget(card, host), id + " " + gear);
                    Assert.IsTrue(g.CardManager.IsLegalPlayTarget(card, normal), gear);
                    Assert.IsFalse(g.CardManager.IsLegalPlayTarget(card, CouncilMarks.GetCouncil(g.ZoneManager, 1)));
                }
                var abyss = Hand(g, "JC101");
                Assert.IsTrue(g.CardManager.IsLegalPlayTarget(abyss, host), "非装备仍可选择");
                Assert.IsFalse(g.CardManager.IsLegalPlayTarget(abyss, CouncilMarks.GetCouncil(g.ZoneManager, 1)));
            }
        }

        [Scenario("SCN-JC115-COUNCIL")]
        [Scenario("SCN-JC117-COUNCIL")]
        public void Test结附本方秘社_排除对方秘社()
        {
            foreach (var id in new[] { "JC115", "JC117" })
            {
                var g = BtFixture.Game();
                var card = Hand(g, id);
                Assert.IsFalse(g.PlayerActionService.PlayCard(1, card.UID, null, CouncilMarks.GetCouncil(g.ZoneManager, 2).UID));
                var own = CouncilMarks.GetCouncil(g.ZoneManager, 1);
                Assert.IsTrue(g.PlayerActionService.PlayCard(1, card.UID, null, own.UID), id);
                JzWmFixture.Settle(g);
                Assert.AreEqual(own, card.AttachedTo);
            }
        }

        [Scenario("SCN-JC109-BLADES")]
        public void TestJC109_两张封印带来两把黑刀且退回一张立即减少()
        {
            var g = BtFixture.Game();
            var host = Field(g, "JC109");
            int before = IconCountRule.CountOnCard(host, "黑刀");
            var first = Hand(g, "JC125");
            Assert.IsTrue(g.TurnManager.SealCard(first, host));
            Assert.IsTrue(g.TurnManager.SealCard(Hand(g, "JC125"), host));
            Assert.AreEqual(before + 2, IconCountRule.CountOnCard(host, "黑刀"));
            g.ZoneManager.MoveToHand(first, 1);
            Assert.AreEqual(before + 1, IconCountRule.CountOnCard(host, "黑刀"));
        }

        [Scenario("SCN-JC134-TAPPED")]
        public void TestJC134_真实事务可牺牲横置资产另一方无资产()
        {
            var g = BtFixture.Game();
            foreach (int player in new[] { 1, 2 })
                foreach (var asset in g.ZoneManager.GetZoneCards(CardZone.AssetZone, player).ToArray())
                    g.ZoneManager.MoveToHand(asset, player);
            var assetCard = Hand(g, "JC125");
            g.ZoneManager.MoveToAsset(assetCard, 1);
            assetCard.SetTapped(true);
            var eventCard = Hand(g, "JC134");
            var gateway = TestGateway.Install(g, new AutoAnswerGateway { PreferUid = assetCard.UID });
            g.EffectEngine.ResolveEffect(BtFixture.Effect(eventCard, "JC134_A_EachPlayerSacrificesAsset"), eventCard, null);
            Assert.IsTrue(gateway.Requests.Any(q => q.OptionUids.Contains(assetCard.UID)));
            Assert.AreEqual(CardZone.Graveyard, assetCard.CurrentZone, "可牺牲唯一的横置资产");
        }
    }
}
