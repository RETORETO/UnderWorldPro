using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using static Script.Tests.JzWmFixture;

namespace Script.Tests
{
    // 实卡数值来自卡文约定。状态更改后先读一次，随后重复重算，防止手动刷新掩盖丢失的通知。
    public sealed partial class BotPassiveLifecycleTests : TestRunner
    {
        private static void Stable(GameInitializer game, System.Action check)
        {
            check();
            for (int i = 0; i < 2; i++)
            {
                game.EffectEngine.ReevaluatePrereqs(1);
                game.EffectEngine.ReevaluatePrereqs(2);
                check();
            }
        }

        private static int Icons(CardInstance c, string icon) => IconCountRule.CountOnCard(c, icon);

        public void TestJZ018_WinterAndFairyCount()
        {
            var g = JzWmFixture.Game();
            Assert.IsTrue(g.EffectEngine.ReplaceCouncil(1, ChoiceSpecTextSource.LoadCouncilByCardId("MSJZ02")));
            var council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
            Assert.IsTrue(g.CardManager.TransformCard(council));
            Field(g, Probe("first", "仙灵"));
            Field(g, Probe("enemy", "仙灵"), 2);
            var general = Field(g, Load("JZ", "JZ018_dongjiangjun"));
            void Expect(int n) => Stable(g, () =>
            {
                Assert.AreEqual(n, general.CurrentDefense);
                Assert.AreEqual(n, Icons(general, "黑刀"));
                Assert.AreEqual(n, Icons(general, "黑星"));
            });
            Expect(1);
            var second = Field(g, Probe("second", "仙灵"), 1, 1);
            Expect(2);
            g.ZoneManager.MoveToHand(second, 1);
            Expect(1);
            Assert.IsTrue(g.CardManager.TransformCard(council));
            Assert.AreEqual("盛夏王廷", council.CouncilTemplate.CardName);
            Assert.AreEqual(CardZone.Graveyard, general.CurrentZone);
            Assert.AreEqual(0, Icons(general, "黑刀"));
            Assert.AreEqual(0, Icons(general, "黑星"));
        }
        private static CardInstance Piece(GameInitializer g, string id, int seat = 1)
            => g.CardManager.CreateCardInstance(Probe(id), seat);

        public void TestJC060_NoPrintedDomainAndIndependentGrantWithdrawal()
        {
            var g = JzWmFixture.Game();
            var ally = Field(g, Load("JC", "JC075_xuedijiuyuandui"), 1, 1);
            var enemy = Field(g, Probe("enemy"), 2);
            var printed = Field(g, Load("JC", "JC042_morixintu"));
            int baseBlade = Icons(ally, "黑刀"), power = ally.GetAttribute("战斗");
            int excluded = Icons(printed, "黑刀");
            void Expect(int n) => Stable(g, () =>
            {
                Assert.AreEqual(n > 0, ally.HasMagicDomain(MagicDomain.Mind), "未印刷领域的角色获心");
                Assert.AreEqual(baseBlade + n, Icons(ally, "黑刀"), "每个顾问各加一刀");
                Assert.AreEqual(power + n, ally.GetAttribute("战斗"));
                Assert.AreEqual(excluded, Icons(printed, "黑刀"), "已印刷血领域的角色不受益");
                Assert.IsFalse(printed.HasMagicDomain(MagicDomain.Mind));
                Assert.IsFalse(enemy.HasMagicDomain(MagicDomain.Mind));
            });
            Expect(0);
            var a = Field(g, Load("JC", "JC060_shenmixueguwen"));
            Expect(1);
            var b = Field(g, Load("JC", "JC060_shenmixueguwen"), 1, 1);
            Expect(2);
            g.ZoneManager.MoveToHand(a, 1);
            Expect(1);
            g.ZoneManager.MoveToHand(ally, 1);
            Expect(0);
            g.ZoneManager.MoveToArea(ally, Area(g), 1);
            Expect(1);
            g.ZoneManager.MoveToGraveyard(b, 1);
            Expect(0);
        }

        public void TestJC059_XG017_LocalAndGlobalDefense()
        {
            var g = JzWmFixture.Game();
            var ally = Field(g, Load("LC", "LC005_jiaotangzhishi"));
            var other = Field(g, Probe("plain"));
            var enemy = Field(g, Load("LC", "LC005_jiaotangzhishi"), 2);
            int defense = ally.CurrentDefense;
            void Expect(int local, int global) => Stable(g, () =>
            {
                Assert.AreEqual(defense + local + global, ally.CurrentDefense, "声望角色享受两种加成");
                Assert.AreEqual(20 + local, other.CurrentDefense, "无声望只享受同区加成");
                Assert.AreEqual(defense, enemy.CurrentDefense, "敌方声望角色不受益");
            });
            var guard = Field(g, Load("JC", "JC059_anquanbaoweibumen"));
            Expect(1, 0);
            var expert = Field(g, Load("XG", "XG017_zhuanjiayantaohui"), 1, 1);
            Expect(1, 1);
            g.ZoneManager.MoveToArea(guard, Area(g, 1), 1);
            Expect(0, 1);
            g.ZoneManager.MoveToArea(guard, Area(g), 1);
            Expect(1, 1);
            g.ZoneManager.MoveToHand(expert, 1);
            Expect(1, 0);
            g.ZoneManager.MoveToHand(guard, 1);
            Expect(0, 0);
        }

        public void TestXG016_OpposingDefensePerMarker()
        {
            var g = JzWmFixture.Game();
            var ally = Field(g, Probe("ally"));
            var enemy = Field(g, Probe("enemy"), 2, 1);
            void Expect(int a, int b) => Stable(g, () =>
            {
                Assert.AreEqual(20 + a, ally.CurrentDefense, "本方按自身时间标志数");
                Assert.AreEqual(20 + b, enemy.CurrentDefense, "敌方按自身时间标志数");
            });
            g.CardManager.AddCounter(ally, "时间标志", 2);
            g.CardManager.AddCounter(enemy, "时间标志", 3);
            Expect(0, 0);
            var one = Field(g, Load("XG", "XG016_jishirendaisenpazuo"));
            Expect(2, -3);
            var two = Field(g, Load("XG", "XG016_jishirendaisenpazuo"), 2);
            Expect(0, 0);
            g.ZoneManager.MoveToHand(one, 1);
            Expect(-2, 3);
            g.CardManager.RemoveCounter(enemy, "时间标志", 2);
            Expect(-2, 1);
            g.ZoneManager.MoveToHand(two, 2);
            Expect(0, 0);
        }

        public void TestBH039_BH050_MarksAndSeals()
        {
            var g = JzWmFixture.Game();
            var child = Field(g, Load("BH", "BH039_yunhepandeliulanger"));
            var lady = Field(g, Load("BH", "BH050_modengnvlang"));
            int white = Icons(child, "白眼"), black = Icons(lady, "黑眼");
            void Expect(int n, int m) => Stable(g, () =>
            {
                Assert.AreEqual(white + n, Icons(child, "白眼"));
                Assert.AreEqual(black + m, Icons(lady, "黑眼"));
            });
            var a = Piece(g, "first");
            var b = Piece(g, "second");
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 2, CouncilMarks.Secret, 2);
            g.TurnManager.SealCard(Piece(g, "other"), child);
            Expect(0, 0);
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 3);
            g.TurnManager.SealCard(a, lady);
            g.TurnManager.SealCard(b, lady);
            Expect(3, 2);
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Exposed, 2);
            g.TurnManager.ReturnCardToDeck(a, 1, toTop: true);
            Expect(1, 1);
            CouncilMarks.Remove(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret);
            g.TurnManager.ReturnCardToDeck(b, 1, toTop: true);
            Expect(0, 0);
        }

        public void TestBH052_WolfMovesAndLeaves()
        {
            var g = JzWmFixture.Game();
            var wolf = Field(g, Load("BH", "BH052_toulanghuishuang"));
            int black = Icons(wolf, "黑眼"), defense = wolf.CurrentDefense;
            void Expect(int n) => Stable(g, () =>
            {
                Assert.AreEqual(black + n, Icons(wolf, "黑眼"));
                Assert.AreEqual(defense + n, wolf.CurrentDefense);
            });
            Field(g, Probe("enemy", "狼"), 2);
            var one = Field(g, Probe("one", "狼"), 1, 1);
            Expect(0);
            var two = Field(g, Probe("two", "狼"));
            Expect(1);
            g.ZoneManager.MoveToArea(one, Area(g), 1);
            Expect(2);
            g.ZoneManager.MoveToGraveyard(two, 1);
            Expect(1);
            g.ZoneManager.MoveToArea(wolf, Area(g, 1), 1);
            Expect(0);
        }

        public void TestJC018_AssetDomainCountAndRemoval()
        {
            var g = JzWmFixture.Game();
            var target = Field(g, Load("JC", "JC018_morenchuanren"));
            int n = Icons(target, "黑刀");
            void Expect(int delta) => Stable(g, () => Assert.AreEqual(n + delta, Icons(target, "黑刀")));
            Asset(g, 2, CardColor.Yellow, MagicDomain.Mind);
            Asset(g, 1, CardColor.Yellow, MagicDomain.Divine);
            Expect(0);
            var a = Asset(g, 1, CardColor.Yellow, MagicDomain.Mind);
            var b = Asset(g, 1, CardColor.Green, MagicDomain.Mind);
            Expect(2);
            g.ZoneManager.MoveToHand(a, 1);
            Expect(1);
            g.ZoneManager.MoveToGraveyard(b, 1);
            Expect(0);
        }

        public void TestCQ006_JC051_FairyAndOrganization()
        {
            var g = JzWmFixture.Game();
            var sect = Field(g, Load("JC", "JC042_morixintu"), 1, 1);
            var ally = Field(g, Probe("local", "仙灵"));
            var enemy = Field(g, Probe("enemy", "仙灵"), 2);
            int baseStar = Icons(sect, "白星");
            void Expect(int stars, int eyes) => Stable(g, () =>
            {
                Assert.AreEqual(baseStar + stars, Icons(sect, "白星"));
                Assert.AreEqual(eyes, Icons(ally, "黑眼"));
                Assert.AreEqual(0, Icons(ally, "白星"));
                Assert.AreEqual(0, Icons(enemy, "黑眼"));
            });
            var source = Field(g, Load("JC", "JC051_nuoennagesita"));
            Expect(1, 0);
            // 两张均为领袖，先撤下第一位再进场。
            g.ZoneManager.MoveToGraveyard(source, 1);
            Expect(0, 0);
            var queen = Field(g, Load("CQ", "CQ006_maibunvwang"), 1, 1);
            Expect(0, 1);
            g.ZoneManager.MoveToHand(queen, 1);
            Expect(0, 0);
        }

        public void TestCQ017_LocalFactionAndStackedBlade()
        {
            var g = JzWmFixture.Game();
            var ally = Field(g, Load("BQ", "BQ053_laokanshou"));
            var other = Field(g, Load("JC", "JC075_xuedijiuyuandui"));
            int n = Icons(ally, "黑刀");
            void Expect(int delta, bool retreat) => Stable(g, () =>
            {
                Assert.AreEqual(n + delta, Icons(ally, "黑刀"));
                Assert.AreEqual(retreat, ally.HasActiveKeyword("撤回"));
                Assert.IsFalse(other.HasActiveKeyword("撤回"));
            });
            var a = Field(g, Load("CQ", "CQ017_shaolangzhongwei"));
            Expect(1, true);
            var b = Field(g, Load("JC", "JC060_shenmixueguwen"));
            Expect(2, true);
            g.ZoneManager.MoveToArea(ally, Area(g, 1), 1);
            Expect(1, false);
            g.ZoneManager.MoveToArea(ally, Area(g), 1);
            Expect(2, true);
            g.ZoneManager.MoveToHand(a, 1);
            Expect(1, false);
            g.ZoneManager.MoveToHand(b, 1);
            Expect(0, false);
        }

        public void TestJC045_TimeCountersChangePowerAndLeave()
        {
            var g = JzWmFixture.Game();
            var card = Field(g, Load("JC", "JC045_zhongbaijisi"));
            int power = card.GetAttribute("势力"), stars = Icons(card, "黑星");
            void Expect(int n) => Stable(g, () =>
            {
                Assert.AreEqual(power + n, card.GetAttribute("势力"), "实际势力");
                Assert.AreEqual(stars + n, Icons(card, "黑星"), "黑星数");
            });
            g.CardManager.AddCounter(card, "时间标志", 3);
            Expect(3);
            g.CardManager.RemoveCounter(card, "时间标志", 2);
            Expect(1);
            g.ZoneManager.MoveToHand(card, 1);
            Expect(0);
            g.ZoneManager.MoveToArea(card, Area(g), 1);
            Expect(0);
        }

        public void TestWM050_TwoCouncilsAddAndWithdrawIndependently()
        {
            var g = JzWmFixture.Game();
            var card = Field(g, Load("WM", "WM050_gaowenkaersen"));
            int attack = card.GetAttribute("战斗"), blades = Icons(card, "黑刀"), defense = card.CurrentDefense;
            void Expect(int n) => Stable(g, () =>
            {
                Assert.AreEqual(attack + 2 * n, card.GetAttribute("战斗"), "双方暴露加战斗");
                Assert.AreEqual(blades + 2 * n, Icons(card, "黑刀"), "双方暴露加黑刀");
                Assert.AreEqual(defense + n, card.CurrentDefense, "双方暴露加防御");
            });
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Exposed, 1);
            Expect(1);
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 2, CouncilMarks.Exposed, 2);
            Expect(3);
            CouncilMarks.Remove(g.ZoneManager, g.CardManager, 1, CouncilMarks.Exposed);
            Expect(2);
            CouncilMarks.Remove(g.ZoneManager, g.CardManager, 2, CouncilMarks.Exposed, 1);
            Expect(1);
            g.ZoneManager.MoveToGraveyard(card, 1);
            Expect(0);
        }

        public void TestWM050_WM068_OverlappingAlternativesDoNotRevokeEarly()
        {
            var g = JzWmFixture.Game();
            int index = Enumerable.Range(0, 2).First(i => !g.AreaManager.AreaHasSubCategory(Area(g, i), "黄昏"));
            var knight = Field(g, Load("WM", "WM050_gaowenkaersen"), 1, index);
            var spirit = Field(g, Load("WM", "WM068_youmingsheng"), 1, index);
            void Expect(bool first, bool second) => Stable(g, () =>
            {
                Assert.AreEqual(first, knight.HasActiveKeyword("声望"));
                Assert.AreEqual(first, knight.HasActiveKeyword("屏障"));
                Assert.AreEqual(first, knight.HasMagicDomain(MagicDomain.Divine));
                Assert.AreEqual(second, spirit.HasActiveKeyword("灵体"));
                Assert.AreEqual(second, spirit.HasActiveKeyword("机动"));
            });
            var remote = Field(g, Probe("remote", "梦境"), 1, 1 - index);
            Expect(false, false);
            var dream = Field(g, Probe("local", "梦境"), 2, index);
            Expect(true, true);
            var a = Piece(g, "seal-one");
            var b = Piece(g, "seal-two");
            g.TurnManager.SealCard(a, knight);
            g.TurnManager.SealCard(b, spirit);
            g.ZoneManager.MoveToHand(dream, 2);
            Expect(true, true);
            g.TurnManager.ReturnCardToDeck(a, 1, toTop: false);
            Expect(false, true);
            g.TurnManager.ReturnCardToDeck(b, 1, toTop: false);
            Expect(false, false);
            g.ZoneManager.MoveToArea(remote, Area(g, index), 1);
            Expect(true, true);
            g.ZoneManager.MoveToHand(remote, 1);
            Expect(false, false);
        }

        public void TestWM075_TwoIndependentAttachmentsAndPrintedIcons()
        {
            var g = JzWmFixture.Game();
            var t = Probe("printed");
            t.FirstStrikeInvestigation = 2;
            t.Investigation = 1;
            var host = Field(g, t);
            CardInstance Attach()
            {
                var c = g.CardManager.CreateCardInstance(Load("WM", "WM075_diliugan"), 1);
                g.ZoneManager.AttachAndRegister(c, host);
                return c;
            }
            void Expect(int white, int black) => Stable(g, () =>
            {
                Assert.AreEqual(white, Icons(host, "白眼"));
                Assert.AreEqual(black, Icons(host, "黑眼"));
            });
            var a = Attach();
            var b = Attach();
            Expect(4, 1);
            host.Grant("SubCategory", "宿主");
            g.EffectEngine.ReevaluatePrereqs(1);
            Expect(2, 3);
            g.ZoneManager.MoveToGraveyard(a, 1);
            Expect(2, 2);
            host.Revoke("SubCategory", "宿主");
            g.EffectEngine.ReevaluatePrereqs(1);
            Expect(3, 1);
            g.ZoneManager.MoveToHand(b, 1);
            Expect(2, 1);
        }

        public void TestJC109_WM029_SealCountAndIndependentCounter()
        {
            var g = JzWmFixture.Game();
            var holder = Field(g, Load("JC", "JC109_chenlundebadelei"));
            var politician = Field(g, Load("WM", "WM029_beixiepodezhengyao"));
            var a = Piece(g, "a");
            var b = Piece(g, "b");
            var c = Piece(g, "c");
            int x = holder.GetAttribute("战斗");
            void Expect(int n, bool renown, bool barrier) => Stable(g, () =>
            {
                Assert.AreEqual(x + n, holder.GetAttribute("战斗"), "自身封印数");
                Assert.AreEqual(renown, politician.HasActiveKeyword("声望"));
                Assert.AreEqual(barrier, politician.HasActiveKeyword("屏障"));
            });
            Expect(0, false, false);
            g.TurnManager.SealCard(a, holder);
            g.TurnManager.SealCard(b, holder);
            g.TurnManager.SealCard(c, politician);
            Expect(2, false, true);
            g.CardManager.AddCounter(politician, "时间标志");
            Expect(2, true, true);
            g.TurnManager.ReturnCardToDeck(a, 1, toTop: true);
            g.TurnManager.ReturnCardToDeck(c, 1, toTop: true);
            Expect(1, true, false);
            g.CardManager.RemoveCounter(politician, "时间标志");
            g.TurnManager.ReturnCardToDeck(b, 1, toTop: true);
            Expect(0, false, false);
        }

        public void TestBQ056_WM078_OpposingMarkerTypesAndMovement()
        {
            var g = JzWmFixture.Game();
            var detective = Field(g, Load("BQ", "BQ056_bianyijingtan"));
            var hound = Field(g, Load("WM", "WM078_mixueliequan"));
            int white = Icons(detective, "白眼"), black = Icons(hound, "黑眼");
            void Expect(int w, int b) => Stable(g, () =>
            {
                Assert.AreEqual(white + w, Icons(detective, "白眼"), "便衣警探白眼");
                Assert.AreEqual(black + b, Icons(hound, "黑眼"), "觅血猎犬黑眼");
            });
            var enemy = Field(g, Probe("marked"), 2, 1);
            g.CardManager.AddCounter(hound, "锁定标志");
            g.CardManager.AddCounter(enemy, "创伤标志");
            Expect(0, 0);
            g.ZoneManager.MoveToArea(enemy, Area(g), 2);
            Expect(0, 1);
            g.CardManager.AddCounter(enemy, "锁定标志", 2);
            Expect(1, 1);
            g.CardManager.RemoveCounter(enemy, "创伤标志");
            Expect(1, 1);
            g.CardManager.RemoveCounter(enemy, "锁定标志", 2);
            Expect(0, 0);
            g.CardManager.AddCounter(enemy, "锁定标志");
            Expect(1, 1);
            g.ZoneManager.MoveToHand(enemy, 2);
            Expect(0, 0);
        }

        public void TestBQ096_BQ097_SevenSealsAndBothSides()
        {
            var g = JzWmFixture.Game();
            var a = Field(g, Load("BQ", "BQ096_lieyanningfufeizhuola"));
            var b = Field(g, Load("BQ", "BQ097_huibai"));
            int w = Icons(a, "白眼"), eye = Icons(b, "黑眼"), star = Icons(b, "黑星");
            void Expect(int n) => Stable(g, () =>
            {
                Assert.AreEqual(w + 3 * n, Icons(a, "白眼"));
                Assert.AreEqual(eye + n, Icons(b, "黑眼"));
                Assert.AreEqual(star + n, Icons(b, "黑星"));
            });
            var council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
            for (int i = 0; i < 6; i++) g.TurnManager.SealCard(Piece(g, "s" + i), council);
            g.TurnManager.SealCard(Piece(g, "enemy", 2), CouncilMarks.GetCouncil(g.ZoneManager, 2));
            Expect(0);
            var seventh = Piece(g, "s7");
            var eighth = Piece(g, "s8");
            g.TurnManager.SealCard(seventh, council);
            Expect(1);
            g.TurnManager.SealCard(eighth, council);
            Expect(1);
            g.TurnManager.ReturnCardToDeck(seventh, 1, toTop: false);
            Expect(1);
            g.TurnManager.ReturnCardToDeck(eighth, 1, toTop: false);
            Expect(0);
        }

        public void TestCQ001_FriendlyCategoryUnionAndLastSourceLeaves()
        {
            var g = JzWmFixture.Game();
            var src = Field(g, Load("CQ", "CQ001_daolingyuanpeienxi"));
            void Expect(bool shield, bool mobile) => Stable(g, () =>
            {
                Assert.AreEqual(shield, src.HasActiveKeyword("屏障"));
                Assert.AreEqual(mobile, src.HasActiveKeyword("机动"));
            });
            Field(g, Probe("enemy", "人工智能", "机械"), 2);
            Expect(false, false);
            var one = Field(g, Probe("one", "人工智能", "机械"), 1, 1);
            var two = Field(g, Probe("two", "机械", "魔像"));
            Expect(true, true);
            Assert.AreEqual(1, Icons(one, "黑眼"), "人工智能获得黑眼");
            Assert.AreEqual(1, Icons(two, "黑刀"), "同一卡命中两个子类别只吃一次光环");
            g.ZoneManager.MoveToHand(one, 1);
            Assert.AreEqual(0, Icons(one, "黑眼"), "受益者离场撤销黑眼");
            Expect(false, true);
            g.ZoneManager.MoveToHand(src, 1);
            Assert.AreEqual(0, Icons(two, "黑刀"), "来源离场必须撤销黑刀");
            Expect(false, false);
        }

        public void TestJC016_JZ048_FriendlyAndEnemyPresence()
        {
            var g = JzWmFixture.Game();
            var agent = Field(g, Load("JC", "JC016_zhixingbujingrui"));
            var rogue = Field(g, Load("JZ", "JZ048_jietoujiefei"));
            int white = Icons(agent, "白眼"), black = Icons(agent, "黑星"), stars = Icons(rogue, "黑星");
            void Expect(int enemy, int extra) => Stable(g, () =>
            {
                Assert.AreEqual(white - enemy, Icons(agent, "白眼"));
                Assert.AreEqual(black - enemy, Icons(agent, "黑星"));
                Assert.AreEqual(stars + extra, Icons(rogue, "黑星"));
            });
            var other = Field(g, Probe("other", "罪犯"), 2);
            Expect(1, 0);
            var ally = Field(g, Probe("ally", "罪犯"), 1, 1);
            Expect(1, 0);
            g.ZoneManager.MoveToArea(ally, Area(g), 1);
            Expect(1, 1);
            g.ZoneManager.MoveToArea(other, Area(g, 1), 2);
            Expect(0, 1);
            g.ZoneManager.MoveToGraveyard(ally, 1);
            Expect(0, 0);
        }

        public void TestLC030_TwoWeaponsAndNonWeapon()
        {
            var g = JzWmFixture.Game();
            var host = Field(g, Load("LC", "LC030_Jluobocihaidiao"));
            int str = host.GetAttribute("战斗"), def = host.CurrentDefense;
            CardInstance Add(string uid, string category)
            {
                var t = Probe(uid, category);
                t.CategoryFlag = CardCategory.Attachment;
                var card = g.CardManager.CreateCardInstance(t, 1);
                g.ZoneManager.AttachAndRegister(card, host);
                return card;
            }
            void Expect(int n) => Stable(g, () =>
            {
                Assert.AreEqual(str + n, host.GetAttribute("战斗"));
                Assert.AreEqual(def + n, host.CurrentDefense);
                Assert.AreEqual(2, host.GetAttribute("护卫"));
            });
            Add("ordinary", "神社");
            Expect(0);
            var a = Add("one", "武器");
            var b = Add("two", "武器");
            Expect(2);
            g.ZoneManager.MoveToGraveyard(a, 1);
            Expect(1);
            g.ZoneManager.MoveToHand(b, 1);
            Expect(0);
        }

        public void TestJC084_XG026_MarksAndMovement()
        {
            var g = JzWmFixture.Game();
            var a = Field(g, Load("JC", "JC084_jietouhunhun"));
            var b = Field(g, Load("XG", "XG026_kanchangdashou"));
            int n = Icons(a, "白星"), m = Icons(a, "白眼"), y = Icons(b, "白星");
            void Expect(int own, int other, int guard) => Stable(g, () =>
            {
                Assert.AreEqual(n + own, Icons(a, "白星"));
                Assert.AreEqual(m + other, Icons(a, "白眼"));
                Assert.AreEqual(y + guard, Icons(b, "白星"));
            });
            g.AreaManager.AddPowerMark(Area(g), 1, 2);
            Expect(1, 0, 1);
            g.AreaManager.AddPowerMark(Area(g), 2, 1);
            // 先抵消一个本方标志，尚无敌方标志。改为敌方占优后才授予白眼。
            Expect(1, 0, 1);
            g.ZoneManager.MoveToArea(a, Area(g, 1), 1);
            Expect(0, 0, 1);
            g.AreaManager.AddPowerMark(Area(g), 2, 2);
            Expect(0, 0, 0);
            g.ZoneManager.MoveToArea(a, Area(g), 1);
            Expect(0, 1, 0);
            g.AreaManager.RemovePowerMark(Area(g), 2, 1);
            Expect(0, 0, 0);
        }
    }
}
