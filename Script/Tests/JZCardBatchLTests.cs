using System.Reflection;
using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>2026-11-12 裁定：古卷因宿主闪烁入墓触发；海怪为入墓后触发；道祖神实时变防。</summary>
    public class JZCardBatchLTests : TestRunner
    {
        private static GameInitializer NewGame()
        {
            var g = new GameInitializer { DebugSeed = 20261112 };
            g.InitializeAll();
            g.StartMatch();
            g.PlayerActionService.SetupInitialAreas(2);
            g.TurnManager.SetTriggerView(new EnterAllTriggerView());
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            g.TurnManager.PriorityPlayerId = 1;
            return g;
        }

        private static PlayerCardData Load(string uid)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var t = ResourceLoader.Load<PlayerCardData>("res://Cards/Data/PlayerCards/JZ/" + uid + ".tres");
            Assert.IsNotNull(t, uid + " 可加载");
            CardEffectFactory.EnsureEffects(t);
            return t;
        }

        private static PlayerCardData Probe(string uid, CardColor color = CardColor.Brown)
            => new PlayerCardData
            {
                UID = uid, CardName = uid, Cost = 0, Defense = 20,
                CategoryFlag = CardCategory.Character, Colors = new Array<CardColor> { color },
                _effectsInjected = true,
            };

        private static string Area(GameInitializer g, int i = 0) => g.AreaManager.GetOrderedAreaUids()[i];
        private static CardInstance Council(GameInitializer g) => g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
        private static int Hand(GameInitializer g, int pid = 1) => g.ZoneManager.GetZoneCards(CardZone.Hand, pid).Count;
        private static CardInstance Field(GameInitializer g, PlayerCardData t)
        {
            var c = g.CardManager.CreateCardInstance(t, 1);
            g.ZoneManager.MoveToArea(c, Area(g), 1);
            return c;
        }
        private static CardInstance Asset(GameInitializer g, CardColor color, int pid = 1)
        {
            var c = g.CardManager.CreateCardInstance(Probe("asset_" + color, color), pid);
            g.ZoneManager.MoveToAsset(c, pid);
            return c;
        }
        private static void Settle(GameInitializer g)
        {
            var resolve = typeof(TurnManager).GetMethod("ResolveStackTop", BindingFlags.Instance | BindingFlags.NonPublic);
            for (int i = 0; i < 40 && !g.StackManager.IsEmpty; i++) resolve.Invoke(g.TurnManager, null);
            Assert.IsTrue(g.StackManager.IsEmpty, "堆叠应在 40 步内清空");
        }
        private static EffectData Effect(PlayerCardData t, string id)
        {
            foreach (var e in t.EffectDataList) if (e.EffectId == id) return e;
            Assert.IsTrue(false, "缺效果 " + id);
            return null;
        }
        private static CardInstance Borrow(GameInitializer g, CardInstance host)
        {
            var c = g.CardManager.CreateCardInstance(Load("JZ007_zhoufagujuan"), 1);
            g.ZoneManager.AttachAndRegister(c, host);
            return c;
        }
        private static void Flicker(GameInitializer g, CardInstance host)
        {
            var t = Load("JZ005_shanshuo");
            var src = g.CardManager.CreateCardInstance(t, 1);
            foreach (var e in t.EffectDataList)
                if (e.Timing == EffectTiming.OnSorceryCast)
                { g.EffectEngine.ResolveEffect(e, src, host); return; }
            Assert.IsTrue(false, "缺真实 JZ005 闪烁声明");
        }

        [Scenario("SCN-JZ007-ACTIVATE-PREDICT")]
        public void TestJZ007_真实打出两种模式并核对候选与落点()
        {
            for (int mode = 0; mode < 2; mode++)
            {
                var g = NewGame();
                Asset(g, (CardColor)1);
                g.PlayerManager.GrantTemporaryMana(1, 5);
                var host = Field(g, Probe("borrow_host"));
                var book = g.CardManager.CreateCardInstance(Load("JZ007_zhoufagujuan"), 1);
                g.ZoneManager.MoveToHand(book, 1);
                var gw = new AutoAnswerGateway { ModeChoice = mode, PreferUid = mode == 0 ? host.UID : Council(g).UID };
                var probe = new ChoiceProbe(gw, g.EffectEngine);
                g.SetInputGateway(probe);
                try
                {
                    var task = g.TurnManager.PlayModeCardAsync(1, book.UID);
                    Assert.IsTrue(task.Wait(5000) && task.Result, "模式打出应成功");
                    Settle(g);
                    Assert.AreEqual(CardZone.AttachedZone, book.CurrentZone, "两种模式均真实结附");
                    Assert.IsTrue(ReferenceEquals(mode == 0 ? host : Council(g), book.AttachedTo), "落点必须服从玩家选择");
                    Assert.IsTrue(gw.Requests.Exists(r => r.RequestKind == ChoiceRequest.Kind.SelectEffectMode), "必须先选借阅或收藏");
                    Assert.AreEqual(2, gw.Requests.Count, "打出只需模式与宿主两次选择");
                    Assert.AreEqual(ChoiceRequest.Kind.SelectEffectMode, gw.Requests[0].RequestKind, "先选模式");
                    Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gw.Requests[1].RequestKind, "再选对应宿主");
                    Assert.IsTrue(gw.Requests[1].OptionUids.Contains(mode == 0 ? host.UID : Council(g).UID), "玩家选择必须存在于实际候选");
                    Assert.IsFalse(gw.Requests[1].OptionUids.Contains(mode == 0 ? Council(g).UID : host.UID), "另一模式的宿主不得混进候选");
                }
                finally { g.SetInputGateway(null); }
            }
        }

        /// <summary>B3-1：真实宿主闪烁 ⇒ 古卷进墓地后才收集、再收藏并抓两张（不是"替代离场"）。</summary>
        [Scenario("SCN-JZ007-HOST-FLICKER-COLLECT")]
        public void TestJZ007_宿主闪烁先入墓再收藏抓两张()
        {
            var g = NewGame();
            var host = Field(g, Probe("flicker_host"));
            var book = Borrow(g, host);
            int before = Hand(g);
            Flicker(g, host);
            Assert.AreEqual(CardZone.Graveyard, book.CurrentZone, "触发不是替代：古卷已经进墓地");
            Assert.AreEqual(before, Hand(g), "入墓时尚未结算抓牌");
            Assert.IsFalse(g.StackManager.IsEmpty, "已收集入墓触发");
            Settle(g);
            Assert.AreEqual(CardZone.AttachedZone, book.CurrentZone, "从墓地回到附属区");
            Assert.IsTrue(ReferenceEquals(Council(g), book.AttachedTo), "改为收藏＝结附本方秘社");
            Assert.AreEqual(before + 2, Hand(g), "然后抓两张牌");
            Assert.IsFalse(host.AttachedCards.Contains(book), "原宿主不得留下旧引用");
        }

        public void TestJZ007_普通潜伏与普通消灭均不触发收藏()
        {
            for (int mode = 0; mode < 2; mode++)
            {
                var g = NewGame();
                var host = Field(g, Probe("ordinary_host"));
                var book = Borrow(g, host);
                int before = Hand(g);
                if (mode == 0) host.SetCovert(true); else g.CardManager.DestroyInstance(book);
                Settle(g);
                Assert.AreEqual(CardZone.Graveyard, book.CurrentZone, "普通入墓保持在墓地");
                Assert.AreEqual(before, Hand(g), "没有闪烁原因，不抓牌");
            }
        }

        public void TestJZ007_闪烁原因不泄漏给另一宿主的古卷()
        {
            var g = NewGame();
            var hostA = Field(g, Probe("host_a"));
            var hostB = Field(g, Probe("host_b"));
            var a = Borrow(g, hostA);
            var b = Borrow(g, hostB);
            int before = Hand(g);
            Flicker(g, hostA);
            g.CardManager.DestroyInstance(b);
            Settle(g);
            Assert.AreEqual(CardZone.AttachedZone, a.CurrentZone, "闪烁宿主的古卷收藏");
            Assert.AreEqual(CardZone.Graveyard, b.CurrentZone, "另一个宿主的古卷只是普通消灭");
            Assert.AreEqual(before + 2, Hand(g), "只触发一次抓两张");
        }

        /// <summary>B3-1：入栈后来源离开墓地（版本已变）⇒ 收藏与抓牌整条跳过。</summary>
        [Scenario("SCN-JZ007-VERSION-LOCK")]
        public void TestJZ007_入栈后离开墓地不得被拉回也不抓牌()
        {
            var g = NewGame();
            var host = Field(g, Probe("host_version"));
            var book = Borrow(g, host);
            Flicker(g, host);
            g.ZoneManager.MoveToHand(book, 1);
            int before = Hand(g);
            Settle(g);
            Assert.AreEqual(CardZone.Hand, book.CurrentZone, "来源版本变化，不从手牌拉回收藏");
            Assert.AreEqual(before, Hand(g), "失效触发不抓牌");
        }

        // 「收藏形态才可发动预测」节点的卡级证据（B4-2）：借阅状态被拒且不付代价，结附秘社后可发动。
        [Scenario("SCN-JZ007-PREDICT-COLLECT")]
        public void TestJZ007_只有收藏状态可以发动预测()
        {
            var g = NewGame();
            var host = Field(g, Probe("activation_host"));
            var book = Borrow(g, host);
            var e = Effect(book.PlayerTemplate, "JZ007_3_ActivatePredict1");
            g.PlayerManager.GrantTemporaryMana(1, 5);
            int mana = g.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(g.EffectEngine.ActivateAbility(book, e, null, -1, null), "借阅状态没有收藏行动");
            Assert.IsFalse(book.IsTapped, "拒绝不付横置代价");
            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1), "拒绝不扣费");
            g.ZoneManager.AttachAndRegister(book, Council(g));
            Assert.IsTrue(g.EffectEngine.ActivateAbility(book, e, null, -1, null), "收藏后可发动");
            Assert.IsTrue(book.IsTapped, "横置在入栈前付清");
            Assert.AreEqual(mana - 1, g.PlayerManager.GetAvailableMana(1), "支付 1");
        }

        private static void WaterOnlyAtSecondArea(GameInitializer g)
        {
            for (int i = 0; i < 2; i++)
            {
                var c = g.AreaManager.GetAreaInstance(Area(g, i));
                // 隔离资源：不能修改 ResourceLoader 缓存中的共享地区模板。
                var t = (AreaCardData)c.AreaTemplate.Duplicate();
                t.SubCategories = new Array<string>(c.AreaTemplate.SubCategories);
                t.SubCategories.Remove("水域");
                if (i == 1) t.SubCategories.Add("水域");
                Assert.IsTrue(c.ApplyTransform(t), "夹具以私有地区模板隔离子类别");
            }
        }

        /// <summary>B3-1：从任何区域进墓都触发一次，候选只含水域地区。</summary>
        [Scenario("SCN-JZ066-DEATH-SEAL")]
        public void TestJZ066_从手牌与资产与场上入墓均触发且只选水域()
        {
            for (int route = 0; route < 3; route++)
            {
                var g = NewGame();
                WaterOnlyAtSecondArea(g);
                Asset(g, CardColor.Purple);
                var c = g.CardManager.CreateCardInstance(Load("JZ066_chenmiandehailatemiwosen"), 1);
                if (route == 0) g.ZoneManager.MoveToHand(c, 1);
                else if (route == 1) g.ZoneManager.MoveToAsset(c, 1);
                else g.ZoneManager.MoveToArea(c, Area(g), 1);
                var view = new RecordingTriggerView { PreferredUid = Area(g, 1) };
                g.TurnManager.SetTriggerView(view);
                g.ZoneManager.MoveToGraveyard(c, 1);
                Assert.AreEqual(CardZone.Graveyard, c.CurrentZone, "已进墓地，尚未结算封印");
                Assert.IsFalse(g.StackManager.IsEmpty, "入墓后才入栈");
                Settle(g);
                Assert.AreEqual(1, view.Candidates.Count, "只提供水域地区");
                Assert.AreEqual(Area(g, 1), view.Candidates[0], "普通地区不在候选内");
                Assert.AreEqual(CardZone.SealedZone, c.CurrentZone, "结算后从墓地封印");
                Assert.IsTrue(ReferenceEquals(g.AreaManager.GetAreaInstance(Area(g, 1)), c.SealedBy), "封印于选定水域");
            }
        }

        public void TestJZ066_只有对手紫资产或没有水域时不入栈()
        {
            for (int mode = 0; mode < 2; mode++)
            {
                var g = NewGame();
                WaterOnlyAtSecondArea(g);
                Asset(g, CardColor.Purple, mode == 0 ? 2 : 1);
                if (mode == 1) g.AreaManager.GetAreaInstance(Area(g, 1)).AreaTemplate.SubCategories.Remove("水域");
                var c = g.CardManager.CreateCardInstance(Load("JZ066_chenmiandehailatemiwosen"), 1);
                g.ZoneManager.MoveToHand(c, 1);
                g.ZoneManager.MoveToGraveyard(c, 1);
                Assert.IsTrue(g.StackManager.IsEmpty, "不满足本方紫资产或无合法水域，不入触发窗口");
                Assert.AreEqual(CardZone.Graveyard, c.CurrentZone, "留在墓地");
            }
        }

        /// <summary>B3-1：入栈后来源离开墓地（版本已变）⇒ 封印整条跳过。</summary>
        [Scenario("SCN-JZ066-VERSION-LOCK")]
        public void TestJZ066_入墓触发后来源离开墓地不再封印()
        {
            var g = NewGame();
            WaterOnlyAtSecondArea(g);
            Asset(g, CardColor.Purple);
            var c = g.CardManager.CreateCardInstance(Load("JZ066_chenmiandehailatemiwosen"), 1);
            g.ZoneManager.MoveToHand(c, 1);
            g.ZoneManager.MoveToGraveyard(c, 1);
            g.ZoneManager.MoveToHand(c, 1);
            Settle(g);
            Assert.AreEqual(CardZone.Hand, c.CurrentZone, "来源版本已变，不从手牌封印");
        }

        public void TestJZ066_双方顶底抓牌均受限但不计抓牌的取牌仍可用()
        {
            var g = NewGame();
            Field(g, Load("JZ066_chenmiandehailatemiwosen"));
            int notifications = 0;
            g.TurnManager.OnCardDrawn += (_, _) => notifications++;
            for (int pid = 1; pid <= 2; pid++)
            {
                int before = Hand(g, pid);
                int deck = g.TurnManager.GetDeckOf(pid).Count;
                g.TurnManager.DrawCardsForPlayer(pid, 2);
                g.TurnManager.DrawFromBottomForPlayer(pid, 2);
                Assert.AreEqual(before, Hand(g, pid), "非抓牌步骤不能抓牌（顶底都拦）");
                Assert.AreEqual(deck, g.TurnManager.GetDeckOf(pid).Count, "被禁止不是抓牌失败，不摘牌库");
                g.TurnManager.DrawFromBottomForPlayer(pid, 1, false);
                Assert.AreEqual(before + 1, Hand(g, pid), "不算抓牌的取牌不拦");
            }
            Assert.AreEqual(2, notifications, "只有两次实际取牌通知，不广播虚假的抓牌");
        }

        [Scenario("SCN-JZ066-DRAW-LIMIT")]
        public void TestJZ066_抓牌步骤放行且暗藏和离场不再限制()
        {
            var g = NewGame();
            var c = Field(g, Load("JZ066_chenmiandehailatemiwosen"));
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.StartDraw;
            int before = Hand(g);
            g.TurnManager.DrawCardsForPlayer(1, 1);
            g.TurnManager.DrawFromBottomForPlayer(1, 1);
            Assert.AreEqual(before + 2, Hand(g), "抓牌步骤顶底都放行");
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            c.SetCovert(true);
            g.TurnManager.DrawCardsForPlayer(1, 1);
            Assert.AreEqual(before + 3, Hand(g), "暗藏者不提供持续效果");
            c.SetCovert(false);
            g.ZoneManager.MoveToGraveyard(c, 1);
            g.TurnManager.DrawCardsForPlayer(1, 1);
            Assert.AreEqual(before + 4, Hand(g), "离场后限制解除");
        }

        [Scenario("SCN-JZ066-SEAL-SKIP-INVESTIGATE")]
        public void TestJZ066_只略过直接封印宿主地区的调查且离开封印即失效()
        {
            var g = NewGame();
            var c = g.CardManager.CreateCardInstance(Load("JZ066_chenmiandehailatemiwosen"), 1);
            Assert.IsTrue(g.TurnManager.SealCard(c, g.AreaManager.GetAreaInstance(Area(g))), "封印到地区");
            Assert.IsTrue(g.EffectEngine.AreaSkipsCombat(Area(g), "调查"), "封印宿主地区略过调查");
            Assert.IsFalse(g.EffectEngine.AreaSkipsCombat(Area(g), "战斗"), "战斗不略过");
            Assert.IsFalse(g.EffectEngine.AreaSkipsCombat(Area(g, 1), "调查"), "另一个地区不受影响");
            var host = Field(g, Probe("seal_host"));
            Assert.IsTrue(g.TurnManager.SealCard(c, host), "改封到角色");
            Assert.IsFalse(g.EffectEngine.AreaSkipsCombat(Area(g), "调查"), "封印于角色不是封印于地区");
            g.TurnManager.SealCard(c, g.AreaManager.GetAreaInstance(Area(g)));
            g.ZoneManager.MoveToHand(c, 1);
            Assert.IsFalse(g.EffectEngine.AreaSkipsCombat(Area(g), "调查"), "离开封印区即失效");
        }

        public void TestJZ066_封印目标筛选不限制角色正常进场地区()
        {
            var g = NewGame();
            WaterOnlyAtSecondArea(g);
            var t = Load("JZ066_chenmiandehailatemiwosen");
            Assert.IsTrue(g.EffectEngine.IsLegalPlayAreaTarget(Area(g), t), "普通地区仍可正常打出本角色");
            var c = g.CardManager.CreateCardInstance(t, 1);
            var e = Effect(t, "JZ066_3_SealAfterEnteringGraveyard");
            var legal = g.EffectEngine.GetLegalAreaTargets(c, e, null);
            Assert.IsTrue(legal.Count == 1 && legal[0] == Area(g, 1), "只有触发目标限定水域");
        }
    }
}
