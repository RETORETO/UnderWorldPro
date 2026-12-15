using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using Script.Net;
using Script.Net.Godot;

namespace Script.Tests
{
    public class BotArchetypePolicyTests : TestRunner
    {
        private static ZoneCardRef Card(GameSnapshot snap, string uid, string template, CardZone zone, int seat = 1)
        {
            var card = new ZoneCardRef
            {
                Uid = uid,
                TemplateUid = template,
                Zone = zone,
                ZoneOwnerId = seat,
                ControllerId = seat,
            };
            snap.Zones.Add(card);
            return card;
        }

        public void TestGreenOpeningPrioritizesBoxerAndKeepsPoetWithAnOpener()
        {
            var snap = new GameSnapshot { TurnCount = 1 };
            var boxer = Card(snap, "boxer", "BH007_quanjishou", CardZone.Hand);
            var poet = Card(snap, "poet", "BH009_xianqinshiren", CardZone.Hand);
            var asset = Card(snap, "asset", "BH008_zhuizonggaoshou", CardZone.Hand);
            int? CostOf(string uid) => uid == asset.Uid ? 1 : 5;
            var policy = new BotArchetypePolicy(snap, 1, "green-black-renown");
            Assert.IsTrue(policy.PlayBonus(boxer) > policy.PlayBonus(poet), "第一回合优先展开拳击手");
            Assert.IsFalse(policy.Mulligan(snap.Zones, CostOf, _ => (int)CardCategory.Character).Contains(poet.Uid),
                "有拳击手时保留诗人");

            snap.Zones.Remove(boxer);
            policy = new BotArchetypePolicy(snap, 1, "green-black-renown");
            Assert.IsTrue(policy.Mulligan(snap.Zones, CostOf, _ => (int)CardCategory.Character).Contains(poet.Uid),
                "没有开局搭档时调度诗人");
        }

        public void TestBlueConcealAvoidsDuplicateDrawEngine()
        {
            var snap = new GameSnapshot();
            var arbiter = Card(snap, "hand", "BQ030_caidingguan", CardZone.Hand);
            var policy = new BotArchetypePolicy(snap, 1, "blue-dragon-feast");
            Assert.IsTrue(policy.ConcealBonus(arbiter) > 0, "第一张裁定官可作为暗藏引擎");
            Card(snap, "hidden", arbiter.TemplateUid, CardZone.AreaZone).IsCovert = true;
            policy = new BotArchetypePolicy(snap, 1, "blue-dragon-feast");
            Assert.AreEqual(BotArchetypePolicy.Hold, policy.ConcealBonus(arbiter), "避免重复暗藏同一引擎");
        }

        public void TestRadioCountsCovertPowerAcrossAreaAndAttachedViews()
        {
            var snap = new GameSnapshot();
            var radio = Card(snap, "radio", "WM004_radio", CardZone.Hand);
            var other = Card(snap, "other", "JZ072_daoheshenshetongzi", CardZone.AttachedZone, 2);
            other.IsCovert = true;
            other.ZoneDetailId = "a";
            other.CurrentPower = 8;
            int Value() => new BotArchetypePolicy(snap, 1, "rumor-radio").ConcealBonus(radio, "a");
            int authorized = Value();
            other.Zone = CardZone.AreaZone;
            other.IsHidden = true;
            other.TemplateUid = null;
            Assert.AreEqual(authorized, Value(), "未授权时统一为争夺区暗藏者，势力不变");
            other.IsTapped = true;
            Assert.AreEqual(authorized + 12, Value(), "横置者不计势力");
            other.IsTapped = false;
            other.CovertPowerSuppressed = true;
            Assert.AreEqual(authorized + 12, Value(), "受压制者不计势力");
        }

        public void TestLockingHarvestUsesSocietyRunawayCounter()
        {
            var snap = new GameSnapshot();
            var council = Card(snap, "council", "MSBQ02_xiugesi", CardZone.CouncilZone);
            var sample = Card(snap, "sample", "BQ064_tiquyangben", CardZone.Hand);
            snap.CoreRestMarks[1] = 3;
            for (int i = 0; i < 6; i++) Card(snap, "deck" + i, null, CardZone.Deck).IsHidden = true;
            var policy = new BotArchetypePolicy(snap, 1, "shoggoth-locking");
            Assert.AreEqual(BotArchetypePolicy.Hold, policy.PlayBonus(sample), "核心区休整标志不算秘社失控标志");
            council.Counters[GameMarkers.OutOfControl] = 3;
            Assert.IsTrue(policy.PlayBonus(sample) >= 100, "达到三个失控标志时优先提取样本");
        }

        public void TestBakuMazeDoesNotTapAnAllyOrAnAlreadyTappedEnemy()
        {
            var snap = new GameSnapshot();
            var maze = Card(snap, "maze", "BQ005_duozhongmengjingmigong", CardZone.AreaZone);
            var ally = Card(snap, "ally", "BH007_quanjishou", CardZone.AreaZone);
            var opponent = Card(snap, "opponent", "BH007_quanjishou", CardZone.AreaZone, 2);
            opponent.CurrentPower = 3;
            var policy = new BotArchetypePolicy(snap, 1, "yellow-purple-baku");
            const string effect = "BQ005_3_QuickTapAnyPermanent";
            Assert.AreEqual(BotArchetypePolicy.Hold, policy.AbilityBonus(maze.Uid, effect, ally.Uid), "迷宫避开本方");
            Assert.IsTrue(policy.AbilityBonus(maze.Uid, effect, opponent.Uid) > 0, "迷宫优先横置敌方势力来源");
            opponent.IsTapped = true;
            Assert.AreEqual(BotArchetypePolicy.Hold, policy.AbilityBonus(maze.Uid, effect, opponent.Uid), "迷宫避开已经横置的对象");
        }
    }
}
