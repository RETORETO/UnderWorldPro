using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using static Script.Tests.JzWmFixture;

namespace Script.Tests
{
    public sealed partial class BotPassiveLifecycleTests
    {
        public void TestTK004_XG048_ShownScoreByOrganizationAndPrintedBlades()
        {
            var g = JzWmFixture.Game();
            CardInstance Shown(string name, bool guild, bool outlaw, int seat)
            {
                var t = Probe(name, outlaw ? "罪犯" : "人类");
                t.Cost = 2;
                t.Organization = guild ? "炼金师学会" : "";
                t.Strength = 2;
                t.FirstStrikeStrength = 1;
                return g.CardManager.CreateCardInstance(t, seat);
            }
            var both = Shown("both", true, true, 1);
            var member = Shown("member", true, false, 1);
            var crook = Shown("crook", false, true, 1);
            var enemy = Shown("enemy", true, true, 2);
            int Score(CardInstance c) => g.EffectEngine.QuoteBotDuelPoints(c, c.OwnerId);
            void Expect(int guild, int outlaw) => Stable(g, () =>
            {
                Assert.AreEqual(2 + guild + outlaw, Score(both));
                Assert.AreEqual(2 + guild, Score(member));
                Assert.AreEqual(2 + outlaw, Score(crook));
                Assert.AreEqual(2, Score(enemy));
            });
            Expect(0, 0);
            var golem = Field(g, Load("TK", "TK004_lianjinjuxiang"));
            Expect(1, 0);
            var club = g.CardManager.CreateCardInstance(Load("XG", "XG048_tielongquanjisaichang"), 1);
            g.ZoneManager.AttachAndRegister(club, CouncilMarks.GetCouncil(g.ZoneManager, 1));
            Expect(1, 3);
            g.ZoneManager.MoveToHand(club, 1);
            Expect(1, 0);
            g.ZoneManager.MoveToGraveyard(golem, 1);
            Expect(0, 0);
        }

        public void TestTK003_HandOnlyPublicDoesNotEnableTokenReturn()
        {
            var g = JzWmFixture.Game();
            var police = Field(g, Load("TK", "TK003_jingcha"));
            Assert.AreEqual(CardZone.AreaZone, police.CurrentZone);
            Assert.IsFalse(police.GrantedKeywords.Contains("公开"));
            g.ZoneManager.MoveToHand(police, 1);
            Assert.IsFalse(g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Contains(police));
            Assert.IsFalse(police.GrantedKeywords.Contains("公开"));
        }

        public void TestTK009_TimeMarkers()
        {
            var g = JzWmFixture.Game();
            var priest = Field(g, Load("TK", "TK009_zhongbaijisi"));
            int stars = Icons(priest, "黑星");
            void Expect(int n) => Stable(g, () => Assert.AreEqual(stars + n, Icons(priest, "黑星")));
            g.CardManager.AddCounter(priest, "时间标志", 3);
            Expect(3);
            g.CardManager.RemoveCounter(priest, "时间标志", 2);
            Expect(1);
            g.CardManager.RemoveCounter(priest, "时间标志", 1);
            Expect(0);
        }

        public void TestJC098_JZ075_SkipSourcesWithdrawIndependently()
        {
            var g = JzWmFixture.Game();
            bool Skip(int n) => g.TurnManager.IsAreaCombatSkipped(CombatManager.CombatType.Investigation, Area(g, n));
            var crowd = Field(g, Load("JC", "JC098_xianrufengkuangderenqun"));
            Assert.IsTrue(Skip(0));
            Assert.IsFalse(Skip(1));
            var panic = g.CardManager.CreateCardInstance(Load("JZ", "JZ075_qunzhongxiesidili"), 1);
            g.ZoneManager.AttachAndRegister(panic, null, Area(g));
            g.ZoneManager.MoveToArea(crowd, Area(g, 1), 1);
            Assert.IsTrue(Skip(0));
            Assert.IsTrue(Skip(1));
            panic.SetTapped(true);
            Assert.IsFalse(Skip(0));
            panic.SetTapped(false);
            Assert.IsTrue(Skip(0));
            g.ZoneManager.MoveToHand(panic, 1);
            g.ZoneManager.MoveToGraveyard(crowd, 1);
            Assert.IsFalse(Skip(0));
            Assert.IsFalse(Skip(1));
        }

        public void TestJZ071_DiscountTracksOwnerCategoryAndSource()
        {
            var g = JzWmFixture.Game();
            CardInstance Hand(string id, int seat, string kind, CardCategory category)
            {
                var t = Probe(id, kind);
                t.Cost = 3;
                t.CategoryFlag = category;
                var c = g.CardManager.CreateCardInstance(t, seat);
                g.ZoneManager.MoveToHand(c, seat);
                return c;
            }
            var ally = Hand("ally", 1, "式神", CardCategory.Character);
            var enemy = Hand("enemy", 2, "式神", CardCategory.Character);
            var other = Hand("other", 1, "阴阳师", CardCategory.Character);
            var item = Hand("gear", 1, "式神", CardCategory.Attachment);
            int Mod(CardInstance c, string channel = "打出") =>
                g.EffectEngine.GetCostModification(c.OwnerId, c, c.PlayerTemplate.CardName, "", channel);
            void Expect(int n) => Stable(g, () =>
            {
                Assert.AreEqual(n, Mod(ally));
                Assert.AreEqual(0, Mod(ally, "现身"));
                Assert.AreEqual(0, Mod(enemy));
                Assert.AreEqual(0, Mod(other));
                Assert.AreEqual(0, Mod(item));
            });
            Expect(0);
            var source = Field(g, Load("JZ", "JZ071_tuyumenzhenzhizi"));
            Expect(1);
            g.ZoneManager.MoveToHand(source, 1);
            Expect(0);
            g.ZoneManager.MoveToArea(source, Area(g), 1);
            Expect(1);
        }

        public void TestWM074_LC010_LocalEffectsAfterMovement()
        {
            var g = JzWmFixture.Game();
            var monk = Field(g, Probe("monk", "僧侣"));
            var enemy = Field(g, Probe("enemy", "僧侣"), 2);
            var plain = Field(g, Probe("other"));
            CardInstance Attach(string id)
            {
                var a = g.CardManager.CreateCardInstance(Load(id[..2], id), 1);
                g.ZoneManager.AttachAndRegister(a, null, Area(g));
                return a;
            }
            void Expect(bool local, bool slow, int defense) => Stable(g, () =>
            {
                Assert.AreEqual(slow && local, monk.HasActiveKeyword("迟缓"));
                Assert.AreEqual(slow, enemy.HasActiveKeyword("迟缓"));
                Assert.AreEqual(slow, plain.HasActiveKeyword("迟缓"));
                Assert.AreEqual(20 + (local ? defense : 0), monk.CurrentDefense);
                Assert.AreEqual(20, enemy.CurrentDefense);
                Assert.AreEqual(20, plain.CurrentDefense);
            });
            Expect(true, false, 0);
            var garden = Attach("WM074_xiaojingfenchadehuayuan");
            var one = Attach("LC010_shenggonghuijiaotang");
            Expect(true, true, 1);
            var two = Attach("LC010_shenggonghuijiaotang");
            Expect(true, true, 2);
            g.ZoneManager.MoveToArea(monk, Area(g, 1), 1);
            Expect(false, true, 2);
            g.ZoneManager.MoveToArea(monk, Area(g), 1);
            g.ZoneManager.MoveToHand(one, 1);
            Expect(true, true, 1);
            g.ZoneManager.MoveToGraveyard(garden, 1);
            Expect(true, false, 1);
            g.ZoneManager.MoveToHand(two, 1);
            Expect(true, false, 0);
        }

        public void TestJZ057_JZ070_JZ076_IndependentTattoos()
        {
            var g = JzWmFixture.Game();
            var host = Field(g, Load("JZ", "JZ070_fulangxisike"));
            int defense = host.CurrentDefense, eye = Icons(host, "黑眼");
            void Expect(int skull, int crook) => Stable(g, () =>
            {
                Assert.AreEqual(defense + 2 * skull + crook, host.CurrentDefense);
                Assert.AreEqual(eye + skull + crook, Icons(host, "黑眼"));
                Assert.AreEqual(skull > 0, host.HasSubCategory("骷髅"));
                Assert.AreEqual(skull > 0, host.HasSubCategory("不死生物"));
                Assert.AreEqual(crook > 0, host.HasSubCategory("罪犯"));
                Assert.AreEqual(crook, host.GetAttribute("护卫"));
            });
            Expect(0, 0);
            var a = g.CardManager.CreateCardInstance(Load("JZ", "JZ057_kulouwenshen"), 1);
            var b = g.CardManager.CreateCardInstance(Load("JZ", "JZ076_datiangouwenshen"), 1);
            g.ZoneManager.AttachAndRegister(a, host);
            Expect(1, 0);
            g.ZoneManager.AttachAndRegister(b, host);
            Expect(1, 1);
            g.ZoneManager.MoveToHand(a, 1);
            Expect(0, 1);
            g.ZoneManager.MoveToGraveyard(b, 1);
            Expect(0, 0);
        }

        private static void CheckPath(string uid)
        {
            var g = JzWmFixture.Game();
            var path = g.CardManager.CreateCardInstance(Load(uid[..2], uid), 1);
            var council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
            void Expect(bool active) => Stable(g, () =>
            {
                Assert.AreEqual(active, PathRule.RuleDeclaredOnField(g.CardManager, g.EffectEngine, 1));
                Assert.IsFalse(PathRule.RuleDeclaredOnField(g.CardManager, g.EffectEngine, 2));
            });
            Expect(false);
            g.ZoneManager.AttachAndRegister(path, council);
            Expect(true);
            var plain = Probe("second", "道途");
            plain.CategoryFlag = CardCategory.Attachment;
            var second = g.CardManager.CreateCardInstance(plain, 1);
            g.ZoneManager.AttachAndRegister(second, council);
            Assert.AreEqual(1, PathRule.PathsOnField(g.CardManager, 1).Count);
            Assert.AreEqual(CardZone.Graveyard, second.CurrentZone);
            g.ZoneManager.MoveToHand(path, 1);
            Expect(false);
            g.ZoneManager.AttachAndRegister(path, council);
            Expect(true);
        }

        public void TestJC034_Path() => CheckPath("JC034_xinshouzhidao");
        public void TestWM027_Path() => CheckPath("WM027_yinyingzhidao");
        public void TestXQ013_Path() => CheckPath("XQ013_fenxuezhidao");

        public void TestJC030_JC085_BloodAndDeathThresholds()
        {
            var g = JzWmFixture.Game();
            var bat = Field(g, Load("JC", "JC030_juxingbianfu"));
            var zombie = Field(g, Load("JC", "JC085_fushengxingshi"));
            void Expect(int blood, int death) => Stable(g, () =>
            {
                Assert.AreEqual(blood, Icons(bat, "黑眼"));
                Assert.AreEqual(blood > 0, bat.HasSubCategory("吸血鬼"));
                Assert.AreEqual(death, Icons(zombie, "白星"));
            });
            var first = Asset(g, 1, CardColor.Yellow, MagicDomain.Blood);
            Asset(g, 2, CardColor.Yellow, MagicDomain.Death);
            Expect(0, 0);
            var bone = Asset(g, 1, CardColor.Yellow, MagicDomain.Death);
            Expect(0, 1);
            Asset(g, 1, CardColor.Yellow, MagicDomain.Blood);
            Expect(1, 1);
            g.ZoneManager.MoveToHand(bone, 1);
            Expect(1, 0);
            g.ZoneManager.MoveToHand(first, 1);
            Expect(0, 0);
        }

        public void TestJC066_MirrorReturnsToPrintedIcons()
        {
            var g = JzWmFixture.Game();
            var mirror = Field(g, Load("JC", "JC066_fengmopingselinna"));
            var t = Probe("warrior");
            t.Strength = 2;
            t.FirstStrikePower = 1;
            var victim = Field(g, t, 2);
            int blade = Icons(mirror, "黑刀"), star = Icons(mirror, "白星");
            void Expect(int n) => Stable(g, () =>
            {
                Assert.AreEqual(blade + 2 * n, Icons(mirror, "黑刀"));
                Assert.AreEqual(star + n, Icons(mirror, "白星"));
            });
            Expect(0);
            g.TurnManager.SealCard(victim, mirror);
            Expect(1);
            g.TurnManager.ReturnCardToDeck(victim, 2, toTop: true);
            Expect(0);
        }

        public void TestJC077_JC121_DamageRedirectExpires()
        {
            foreach (bool attached in new[] { false, true })
            {
                var g = JzWmFixture.Game();
                var ally = Field(g, Probe("ally"));
                // 两个代受者都有灵体。先压平领域差，避免把防止伤害误报为重定向失败。
                var rival = Probe("rival");
                for (int i = 0; i < 3; i++) rival.MagicDomains.Add(MagicDomain.Mind);
                Field(g, rival, 2);
                var guard = g.CardManager.CreateCardInstance(Load("JC",
                    attached ? "JC121_kongmingyushou" : "JC077_biyoushengling"), 1);
                if (attached) g.ZoneManager.AttachAndRegister(guard, ally);
                else g.ZoneManager.MoveToArea(guard, Area(g), 1);
                g.CardManager.DealDamageFrom(ally, ally, 1);
                Assert.AreEqual(0, ally.Damage);
                Assert.AreEqual(CardZone.Graveyard, guard.CurrentZone, "防御 1 的代受者应死亡");
                g.CardManager.DealDamageFrom(ally, ally, 1);
                Assert.AreEqual(1, ally.Damage);
            }
        }
    }
}
