using System.Linq;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    public class JcSecondCTests : TestRunner
    {
        private const string Keeper = "JC119_shoumiren";
        private const string Traveler = "JC125_wuzhiluren";
        private const string Whisper = "JC049_shenyuanxiyu";

        private static CardInstance Field(GameInitializer g, string uid, int player = 1)
            => JzWmFixture.Field(g, JzWmFixture.Load("JC", uid), player);

        private static CardInstance Seal(GameInitializer g, CardInstance keeper, string uid, int owner = 1)
        {
            var card = BtFixture.Hand(g, uid, owner);
            Assert.IsTrue(g.TurnManager.SealCard(card, keeper, faceDown: true), "把真实手牌封印在守秘人上");
            return card;
        }

        private static AutoAnswerGateway ResolveDeath(GameInitializer g, CardInstance keeper, CardInstance pick, bool bonus = true)
        {
            var gw = TestGateway.Install(g, new AutoAnswerGateway { PreferUid = pick.UID, ForceChoiceFirst = bonus });
            Assert.IsTrue(g.CardManager.DestroyInstance(keeper), "死亡并退回封牌");
            Assert.IsTrue(g.StackManager.Entries.Any(e => e.EffectDataEffect?.EffectId == "JC119_2_RevealSealedAndFreePlayOne"),
                "守秘人自身的死亡触发应入栈");
            JzWmFixture.Invoke(g, "ResolveStackTop");
            return gw;
        }

        [Scenario("SCN-JC-DEC12-C01")]
        public void TestJC095_移走或换边仍按触发区原席移除和放置()
        {
            var g = BtFixture.Game();
            string area = JzWmFixture.Area(g), other = JzWmFixture.Area(g, 1);
            var leader = Field(g, "JC095_tanggeluni");
            g.AreaManager.AddPowerMark(area, 2, 3);
            g.AreaManager.AddPowerMark(other, 2, 1);
            g.ZoneManager.MoveToArea(leader, other, 2);
            Assert.AreEqual(2, leader.ControllerId);
            g.EffectEngine.ResolveEffect(BtFixture.Effect(leader, "JC095_1_MoveEnemyMarksToSelf"), leader,
                null, "", -1, -1, -1, null, -1, -1, sourceAreaAtTrigger: area, sourceControllerAtTrigger: 1);
            Assert.AreEqual(0, g.AreaManager.GetPowerMark(area, 2), "移除触发时对手的全部标志");
            Assert.AreEqual(3, g.AreaManager.GetPowerMark(area, 1), "原控制者按实际移除数放置");
            Assert.AreEqual(1, g.AreaManager.GetPowerMark(other, 2), "不采用当前地区");
            Assert.AreEqual(0, g.AreaManager.GetPowerMark(other, 1));
        }

        [Scenario("SCN-JC-DEC12-C02")]
        public void TestJC097_收集时锁墓地角色数并通知掠食时刻()
        {
            foreach (int count in new[] { 0, 1 })
            {
                var g = JzWmFixture.Game();
                BtFixture.Action(g);
                var moment = BtFixture.Hand(g, "BQ038_lveshishike");
                g.ZoneManager.AttachAndRegister(moment, CouncilMarks.GetCouncil(g.ZoneManager, 1));
                var striker = Field(g, "JC097_asiwang");
                striker.SetCovert(true);
                var victim = JzWmFixture.Field(g, JzWmFixture.Probe("jc097-victim"), 2);
                var far = JzWmFixture.Field(g, JzWmFixture.Probe("jc097-far"), 2, 1);
                var view = new RecordingTriggerView { PreferredUid = victim.UID };
                RecordingTriggerView.LastGame = g;
                g.TurnManager.SetTriggerView(view);
                if (count > 0) BtFixture.Grave(g, JzWmFixture.Load("JC", Traveler));
                Assert.IsTrue(g.CardManager.RevealCard(striker));
                var strike = g.StackManager.Entries.FirstOrDefault(e => e.SourceCardUid == striker.UID);
                if (count == 0)
                {
                    Assert.IsNull(strike, "零角色不发动袭击");
                    Assert.IsFalse(g.StackManager.Entries.Any(e => e.SourceCardUid == moment.UID));
                    continue;
                }
                Assert.IsNotNull(strike, "袭击必须入栈");
                Assert.AreEqual(1, strike.EventAmount);
                Assert.IsTrue(view.Candidates.Contains(striker.UID) && !view.Candidates.Contains(far.UID), "只选同区角色，含自己");
                Assert.IsTrue(g.StackManager.Entries.Any(e => e.SourceCardUid == moment.UID), "掠食时刻监听袭击入栈");
                BtFixture.Grave(g, JzWmFixture.Load("JC", Traveler));
                JzWmFixture.Settle(g);
                Assert.AreEqual(1, victim.Damage, "结算时新增墓地角色不改变锁定的 X");
            }
        }

        [Scenario("SCN-JC-DEC12-C05")]
        public void TestJC103与JC112_符合条件的免费打出同时消费两条一次性减免()
        {
            var g = BtFixture.Game();
            var artist = Field(g, "JC103_sangshilizhidehuajia");
            var cat = Field(g, "JC112_heimao");
            var card = BtFixture.Hand(g, "JC110_xianrendelvdi");
            int Mod(string channel) => g.EffectEngine.GetCostModification(1, card, card.PlayerTemplate.CardName,
                card.PlayerTemplate.Organization, channel);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(artist, BtFixture.Effect(artist, "JC103_1_CostReduce"), null));
            JzWmFixture.Settle(g);
            BtFixture.Action(g);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(cat, BtFixture.Effect(cat, "JC112_1_CostReduceDomainCard"), null));
            JzWmFixture.Settle(g);
            Assert.AreEqual(2, Mod("打出"));
            Assert.AreEqual(1, Mod("现身"), "只有画家适用于现身");
            BtFixture.Action(g);
            int before = g.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(g.TurnManager.PlayCard(1, card.UID, JzWmFixture.Area(g), freePlay: true, asIfQuick: true));
            Assert.AreEqual(before, g.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(0, Mod("打出"), "不实际减费也占用下一张");
            Assert.AreEqual(0, Mod("现身"), "两个通道共享画家的消费记录");
        }

        [Scenario("SCN-JC-DEC12-C07")]
        public void TestJC115_临时费用同一步骤清栈保留步骤末清除()
        {
            var g = BtFixture.Game();
            var fund = BtFixture.Hand(g, "JC115_beiyongzijin");
            g.ZoneManager.AttachAndRegister(fund, CouncilMarks.GetCouncil(g.ZoneManager, 1));
            var card = BtFixture.Hand(g, Traveler);
            Assert.IsTrue(g.TurnManager.PlayCard(1, card.UID, JzWmFixture.Area(g)));
            g.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(g.TurnManager.TryTapForTemporaryMana(1, fund.UID, out string reason), reason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, g.PlayerManager.GetTemporaryMana(1), "同一步骤内清空堆叠保留费用");
            var phase = g.TurnManager.CurrentPhase;
            for (int i = 0; i < 4 && phase == g.TurnManager.CurrentPhase; i++)
                g.TurnManager.Pass(g.TurnManager.PriorityPlayerId);
            Assert.IsTrue(phase != g.TurnManager.CurrentPhase);
            Assert.AreEqual(0, g.PlayerManager.GetTemporaryMana(1));
        }

        [Scenario("SCN-JC-DEC12-C08")]
        public void TestJC119_同一实例复活再死亡排除旧回手牌与新批换版牌()
        {
            var g = BtFixture.Game();
            var keeper = Field(g, Keeper);
            var old = Seal(g, keeper, Traveler);
            var first = TestGateway.Install(g);
            Assert.IsTrue(g.CardManager.DestroyInstance(keeper));
            Assert.IsTrue(g.StackManager.Entries.Any(e => e.SourceCardUid == keeper.UID), "首次死亡触发已入栈");
            first.CancelAll = true; // 仅在展示后放弃打出，不能在触发排序时提前取消。
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Hand, old.CurrentZone);
            Assert.IsTrue(first.LastOf(ChoiceRequest.Kind.SelectHandCard)?.OptionUids.Contains(old.UID) == true);
            g.ZoneManager.MoveToArea(keeper, JzWmFixture.Area(g), 1);
            var changed = Seal(g, keeper, Traveler);
            var fresh = Seal(g, keeper, Traveler);
            var second = TestGateway.Install(g);
            Assert.IsTrue(g.CardManager.DestroyInstance(keeper));
            Assert.IsTrue(g.StackManager.Entries.Any(e => e.SourceCardUid == keeper.UID), "同一实例第二次死亡触发已入栈");
            second.CancelAll = true;
            changed.BumpVersion();
            JzWmFixture.Settle(g);
            var choices = second.LastOf(ChoiceRequest.Kind.SelectHandCard);
            Assert.IsNotNull(choices, "仍须展示本批有效封牌");
            Assert.AreEqual(1, choices.OptionUids.Count, "上批未离手的牌和回手后换版的牌均被排除");
            Assert.AreEqual(fresh.UID, choices.OptionUids[0]);
            Assert.IsFalse(g.TurnManager.HasQueuedFreePlay(fresh.UID));
        }

        [Scenario("SCN-JC-DEC12-C09")]
        public void TestJC119_死亡控制者选异主牌且其余各回拥有者()
        {
            var g = BtFixture.Game();
            var keeper = Field(g, Keeper);
            var foreign = Seal(g, keeper, Traveler, 1);
            var other = Seal(g, keeper, Traveler, 2);
            g.ZoneManager.ChangeController(keeper, 2, bumpVersion: false);
            var gw = ResolveDeath(g, keeper, foreign);
            var req = gw.LastOf(ChoiceRequest.Kind.SelectHandCard);
            Assert.AreEqual(2, req.PlayerId, "由死亡时控制者选择");
            Assert.AreEqual(2, req.OptionUids.Count, "本批双方牌都公开并列入候选");
            Assert.AreEqual(2, gw.LastOf(ChoiceRequest.Kind.SelectTarget).PlayerId, "亦由该席选择落点");
            Assert.AreEqual(CardZone.Stack, foreign.CurrentZone, "由异主牌正常入栈提供响应窗口");
            Assert.AreEqual(2, foreign.ControllerId);
            Assert.AreEqual(1, foreign.OwnerId, "不改变拥有者");
            Assert.AreEqual(CardZone.Hand, other.CurrentZone);
            Assert.AreEqual(2, other.ControllerId);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AreaZone, foreign.CurrentZone);
            Assert.AreEqual(2, foreign.ControllerId);
        }

        [Scenario("SCN-JC-DEC12-C10")]
        public void TestJC119_深渊细语无需祭品普通打出仍需()
        {
            var g = BtFixture.Game();
            var keeper = Field(g, Keeper);
            var card = Seal(g, keeper, Whisper);
            int mana = g.PlayerManager.GetAvailableMana(1);
            var gw = ResolveDeath(g, keeper, card);
            Assert.AreEqual(CardZone.Stack, card.CurrentZone, "没有本方角色可供牺牲也能免费打出");
            Assert.AreEqual(0, gw.CountOf(ChoiceRequest.Kind.SelectTarget), "不产生祭品选择窗");
            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1));
            JzWmFixture.Settle(g);
            BtFixture.Action(g);
            var normal = BtFixture.Hand(g, Whisper);
            Assert.IsFalse(g.TurnManager.PlayCard(1, normal.UID), "普通打出依旧必须支付祭品");
            Assert.AreEqual(CardZone.Hand, normal.CurrentZone);
        }

        [Scenario("SCN-JC-DEC12-C10")]
        public void TestJC119_额外费用奖励可以声明或放弃且不实际扣费()
        {
            foreach (bool declare in new[] { true, false })
            {
                var g = BtFixture.Game();
                var keeper = Field(g, Keeper);
                var card = Seal(g, keeper, "CQ024_kamen");
                int mana = g.PlayerManager.GetAvailableMana(1);
                var gw = ResolveDeath(g, keeper, card, declare);
                Assert.IsTrue(gw.Requests.Any(q => q.RequestKind == ChoiceRequest.Kind.ForceChoice && q.OptionUids.Contains("skip")));
                Assert.AreEqual(CardZone.Stack, card.CurrentZone);
                Assert.AreEqual(declare, card.ExtraCostPaid, "凭据和玩家声明一致");
                Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1));
            }
        }
    }
}
