using System.Linq;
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
    /// <summary>真实纹身能力的牺牲代价、类别快照与地区落点。</summary>
    public class JZCardBatchGTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JZ/";

        // ==================== 夹具 ====================

        private static PlayerCardData Load(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>(Dir + fileName + ".tres");
            Assert.IsNotNull(tmpl, $"{fileName}.tres 应可加载");
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261111 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        private static string AreaAt(GameInitializer game, int i)
            => game.AreaManager.GetOrderedAreaUids()[i];

        private static PlayerCardData Probe(string uid, CardCategory cat = CardCategory.Character,
            int defense = 2, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = 0,
                CategoryFlag = cat,
                Strength = 1,
                Defense = defense,
            };
            foreach (var s in subs ?? System.Array.Empty<string>()) t.SubCategories.Add(s);
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tmpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static void SettleAll(GameInitializer game)
        {
            var m = typeof(TurnManager).GetMethod("ResolveStackTop", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(m, "找不到 ResolveStackTop（改名了就更新本用例）");
            for (int guard = 0; guard < 40; guard++)
            {
                if (game.TurnManager.StackManagerRef == null || game.TurnManager.StackManagerRef.IsEmpty) return;
                m.Invoke(game.TurnManager, null);
            }
            Assert.IsTrue(false, "堆叠 40 轮仍未跑空（疑似触发死循环）");
        }

        private static int HandCount(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.Hand, pid).Count;

        private static int DeckCount(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.Deck, pid).Count;

        private static int GraveCount(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.Graveyard, pid).Count;

        /// <summary>
        /// 自答网关：**只对"可选动作要不要做"回『执行』**，其余请求一律回取消
        /// （与 `ChoiceProbe` 未设 `Answer` 时的 fail-closed 口径一致，避免把用例挂死）。
        /// 为什么必须注入：JZ057 的"**你可以**抓一张牌"是动作级 `Optional`，
        /// `EffectEngine.AskOptionalActionAsync` 在 `HasGateway == false` 时按"不执行"处理 ⇒ 抓不到牌，
        /// 用例会误判成"条件没命中"。
        /// </summary>
        private static ChoiceProbe InstallYesGateway(GameInitializer game)
        {
            var probe = new ChoiceProbe(null, game.EffectEngine)
            {
                Answer = req =>
                {
                    bool yes = req?.Prompt != null && req.Prompt.Contains("可以选择执行");
                    return yes
                        ? new ChoiceResult { RequestId = req.RequestId, SelectedUid = EffectEngine.DirectAskYesUid }
                        : new ChoiceResult { RequestId = req?.RequestId, Cancelled = true };
                },
            };
            game.SetInputGateway(probe);
            return probe;
        }

        // ==================== ① JZ076 结构 ====================

        /// <summary>
        /// JZ076 大天狗纹身 ③「行动，横置，牺牲一个罪犯角色：若**所牺牲角色所在地区**上没有本方势力标志，
        /// 则**在该地区**上放置一个本方势力标志」。
        ///
        /// 判别点：
        ///  · 条件是**动作级** `RequirePredicate`（"然后若…则…"），不是整条效果的 `Condition`；
        ///  · 落点必须写 `"所牺牲角色所在地区"`，**不能**写 `"自身"`（牺牲可以发生在别的地区，那样会答错）；
        ///  · 谓词只否**本方**标志（`地区无势力标志` 是"双方都为 0"，语义更严 ⇒ 敌占区会漏放）。
        /// </summary>
        public void TestJZ076_结构_代价地区落点与动作级条件()
        {
            var t = Load("JZ076_datiangouwenshen");
            var e = FindEffect(t, "JZ076_3_SacrificeCrookPlaceMark");
            Assert.IsNotNull(e, "应有『牺牲一个罪犯角色：在该地区放标志』这条");

            Assert.AreEqual(EffectTiming.AttachmentActivated, e.Timing, "附属的激活能力");
            Assert.AreEqual("行动", e.ActivateWindow, "卡文「**行动**，横置」");
            Assert.AreEqual("横置本角色", e.ActivateCondition, "横置本附属是代价");
            Assert.AreEqual(0, e.Cost, "卡文没有「行动N」⇒ 不收费用");
            Assert.IsFalse(e.Forced, "卡文没有「强制/必须」⇒ 可选");
            Assert.AreEqual("Always", e.Condition?.Predicate, "整条效果无条件（条件落在动作上，否则会在结算开头按选定目标重判）");

            Assert.IsNotNull(e.SacrificeCost, "「牺牲一个罪犯角色」＝牺牲代价");
            Assert.AreEqual(1, e.SacrificeCost.SubCategories?.Count, "代价限定一个类别");
            Assert.AreEqual("罪犯", e.SacrificeCost.SubCategories[0], "「牺牲一个**罪犯**角色」");
            Assert.IsFalse(e.SacrificeCost.AllowCovert, "卡文没写「暗藏者」⇒ 不能牺牲暗藏者");

            Assert.AreEqual(1, e.Actions.Count, "一条动作");
            Assert.AreEqual(ActionVerb.PlaceToken, e.Actions[0].Verb, "放置势力标志走 `PlaceToken`");
            Assert.AreEqual("势力标志", e.Actions[0].Args[0], "是地区势力标志");
            Assert.AreEqual("", e.Actions[0].Args[2], "去重标签留空（这条能力没有「每次广播只放一枚」的窗口语义）");
            Assert.AreEqual("所牺牲角色所在地区", e.Actions[0].Args[3],
                "落点＝**被牺牲那张卡**所在地区（写「自身」会落到纹身所在地区）");
            Assert.AreEqual("所牺牲角色所在地区无本方势力标志", e.Actions[0].RequirePredicate,
                "「若…没有**本方**势力标志」——不是「双方都为 0」，也不能写成整条效果的门禁");
        }

        // ==================== ② JZ076 行为：牺牲在别地区 → 标志落在那个地区 ====================

        /// <summary>
        /// 纹身结附在 **A 地区**的宿主上，牺牲的角色却在 **B 地区** ⇒ 标志必须落在 **B**，A 一枚都不长。
        /// 这是"落点不能写 `自身`"的**行为级**证据（写 `自身` 时这条会红）。
        /// </summary>
        [Scenario("SCN-JZ076-GRANT-GUARD-CROOK")]
        public void TestJZ076_牺牲的角色在别地区_标志落在那个地区()
        {
            var game = NewGame(areas: 2);
            var areaA = AreaAt(game, 0);
            var areaB = AreaAt(game, 1);
            var tmpl = Load("JZ076_datiangouwenshen");
            var e = FindEffect(tmpl, "JZ076_3_SacrificeCrookPlaceMark");

            var host = OnField(game, Probe("JZ076_host"), 1, areaA);
            var tattoo = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.AttachAndRegister(tattoo, host, areaA);

            // 罪犯角色在 **B 地区**（与纹身所在地区不同）
            var crook = OnField(game, Probe("JZ076_crook", CardCategory.Character, 2, "罪犯"), 1, areaB);

            Assert.AreEqual(0, game.AreaManager.GetPowerMark(areaB, 1), "前置：B 地区没有本方标志");
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(areaA, 1), "前置：A 地区没有本方标志");

            Assert.IsTrue(game.EffectEngine.ActivateAbility(tattoo, e, null, -1, crook.UID),
                "发动应被接受（牺牲 B 地区的罪犯角色）");
            SettleAll(game);

            Assert.AreEqual(CardZone.Graveyard, crook.CurrentZone, "代价：被牺牲的罪犯进了墓地");
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(areaB, 1),
                "标志落在**所牺牲角色所在地区**（B）");
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(areaA, 1),
                "纹身所在的 A 地区**不长**标志（写「自身」就会在这里多一枚）");
            Assert.IsTrue(tattoo.IsTapped, "本附属被横置（代价）");
        }

        // ==================== ③ JZ076 反面：该地区已有本方标志 → 不放 ====================

        /// <summary>
        /// 同一条能力，牺牲的角色所在地区**已经有本方标志** ⇒ 一枚都不加（动作级条件拦住）。
        /// 再加一条**更锋利**的对照：该地区有**敌方**标志、本方为 0 ⇒ **要放**。
        /// 这一条正是"用 `地区无势力标志`（双方都 0）会答错"的判据——那样敌占区会漏放。
        /// </summary>
        public void TestJZ076_已有本方标志不放_仅敌方标志照放()
        {
            var game = NewGame(areas: 2);
            var areaA = AreaAt(game, 0);
            var areaB = AreaAt(game, 1);
            var tmpl = Load("JZ076_datiangouwenshen");
            var e = FindEffect(tmpl, "JZ076_3_SacrificeCrookPlaceMark");

            // —— 情形一：B 已有**本方**标志 ⇒ 不放
            var host1 = OnField(game, Probe("JZ076_host1"), 1, areaA);
            var tattoo1 = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.AttachAndRegister(tattoo1, host1, areaA);
            var crook1 = OnField(game, Probe("JZ076_crook1", CardCategory.Character, 2, "罪犯"), 1, areaB);
            game.AreaManager.AddPowerMark(areaB, 1, 1);
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(areaB, 1), "前置：B 已有 1 枚本方标志");

            Assert.IsTrue(game.EffectEngine.ActivateAbility(tattoo1, e, null, -1, crook1.UID), "发动仍被接受");
            SettleAll(game);
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(areaB, 1),
                "该地区已有本方标志 ⇒ 不再放置（1 枚不变）");

            // —— 情形二：A 只有**敌方**标志、本方为 0 ⇒ 照放
            // ⚠ 观测方式：`AreaManager.AddPowerMark` 的既有规则是"**本方新增量优先抵扣对方已有标记**"，
            //   所以"放一枚"在一个有 2 枚敌方标志的地区上，结果是**敌方 2→1、本方仍 0**（被抵扣掉了）。
            //   因此这里用"敌方数变化"当动作是否执行的证据，而不用"本方 ≥ 1"（那个断言在引擎规则下恒为 0）。
            var host2 = OnField(game, Probe("JZ076_host2"), 1, areaA);
            var tattoo2 = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.AttachAndRegister(tattoo2, host2, areaA);
            var crook2 = OnField(game, Probe("JZ076_crook2", CardCategory.Character, 2, "罪犯"), 1, areaA);
            game.AreaManager.AddPowerMark(areaA, 2, 2);
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(areaA, 1), "前置：A 的本方标志为 0");
            Assert.AreEqual(2, game.AreaManager.GetPowerMark(areaA, 2), "前置：A 的敌方标志为 2");

            Assert.IsTrue(game.EffectEngine.ActivateAbility(tattoo2, e, null, -1, crook2.UID), "发动仍被接受");
            SettleAll(game);
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(areaA, 2),
                "敌占区（我方 0）⇒ 动作照执行：新放的那枚抵掉 1 枚敌方标志（2→1）。"
                + "（复用 `地区无势力标志` 的「双方都 0」口径会判成不放 ⇒ 敌方标志保持 2 枚）");
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(areaA, 1),
                "本方仍为 0（新增量全部用于抵扣）——这是 `AddPowerMark` 的既有规则，不是本次语义");
        }

        // ==================== ④ JZ057 结构 ====================

        /// <summary>
        /// JZ057 骷髅纹身 ④「若**所牺牲的是骷髅角色**，则**你可以**抓一张牌」。
        ///
        /// 判别点：
        ///  · 必须是**第二个动作**（"抓一张"接在"磨两张"之后，不是整条效果的前置条件）；
        ///  · 条件用动作级 `RequirePredicate="所牺牲角色具有类别"` ＋ `RequireParam="骷髅"`；
        ///  · "你可以" ⇒ `Optional=true`（由玩家决定，不能替玩家抓）。
        /// </summary>
        public void TestJZ057_结构_牺牲骷髅才可选抓牌()
        {
            var t = Load("JZ057_kulouwenshen");
            var e = FindEffect(t, "JZ057_2_SacrificeUndeadMillTwo");
            Assert.IsNotNull(e, "应有『牺牲一个不死生物：磨两张』这条");
            Assert.AreEqual(2, e.Actions.Count, "磨两张 + 条件抓牌，共两条动作");
            Assert.AreEqual(ActionVerb.MillTopToGraveyard, e.Actions[0].Verb, "第一条：磨牌");
            Assert.AreEqual(ActionVerb.Draw, e.Actions[1].Verb, "第二条：抓牌");
            Assert.AreEqual("1", e.Actions[1].Args[0], "抓一张");
            Assert.IsTrue(e.Actions[1].Optional, "「**你可以**抓一张牌」⇒ 可选动作（未注入网关时按「不执行」）");
            Assert.AreEqual("所牺牲角色具有类别", e.Actions[1].RequirePredicate,
                "「若**所牺牲的是**骷髅角色」——动作级条件，读的是代价卡而不是目标");
            Assert.AreEqual("骷髅", e.Actions[1].RequireParam, "类别＝骷髅");
            Assert.AreEqual("Always", e.Condition?.Predicate,
                "整条效果无条件（条件若写成 `Condition.Predicate`，会在结算开头按选定目标重判而答错）");
        }

        // ==================== ⑤ JZ057 行为：牺牲骷髅 vs 非骷髅 ====================

        /// <summary>
        /// 同一条能力各跑一次，只改"被牺牲的那个是不是骷髅"：
        ///  · 牺牲**骷髅**角色 ⇒ 磨 2 张 **且**额外抓 1 张（探针网关对"可以选择执行"回『执行』）；
        ///  · 牺牲**非骷髅**的不死生物 ⇒ 磨 2 张、**不**抓牌。
        ///
        /// 负例：移除堆叠条目的牺牲快照 ⇒ 两组都会变成"不抓"（第一组红）；
        /// 类别谓词恒真 ⇒ 第二组红。
        /// </summary>
        [Scenario("SCN-JZ057-GRANT-UNDEAD-MILL")]
        public void TestJZ057_牺牲骷髅才额外抓牌()
        {
            var game = NewGame(areas: 2);
            var area = AreaAt(game, 0);
            var tmpl = Load("JZ057_kulouwenshen");
            var e = FindEffect(tmpl, "JZ057_2_SacrificeUndeadMillTwo");
            InstallYesGateway(game);
            // JZ057 的行动能力带「行动1」（`Cost=1`）：本作用"横置资产"当费用，光有角色没有资产
            // ⇒ `GetAvailableMana` 为 0 ⇒ 引擎在费用校验处直接拒发（`⛔ 费用不足`）。
            // 测试里给 1 点临时费用即可（与"横置一张资产"等价，且不引入额外的横置态干扰断言）。
            game.PlayerManager.GrantTemporaryMana(1, 1);

            // —— 情形一：牺牲**骷髅**角色
            var hostA = OnField(game, Probe("JZ057_hostA"), 1, area);
            var tattooA = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.AttachAndRegister(tattooA, hostA, area);
            var skull = OnField(game, Probe("JZ057_skull", CardCategory.Character, 2, "不死生物", "骷髅"), 1, area);

            int hand1 = HandCount(game, 1);
            int deck1 = DeckCount(game, 2);
            Assert.IsTrue(game.EffectEngine.ActivateAbility(tattooA, e, null, 2, skull.UID),
                "发动应被接受（牺牲骷髅角色，目标玩家＝P2）");
            SettleAll(game);

            Assert.AreEqual(CardZone.Graveyard, skull.CurrentZone, "代价：骷髅角色进墓地");
            Assert.AreEqual(deck1 - 2, DeckCount(game, 2), "第一条动作：目标玩家牌库顶两张进墓地");
            Assert.AreEqual(hand1 + 1, HandCount(game, 1),
                "所牺牲的是**骷髅** ⇒ 额外抓一张（条件命中 + 可选动作为『执行』）");

            // —— 情形二：牺牲**非骷髅**的不死生物
            game.PlayerManager.GrantTemporaryMana(1, 1);   // 第二次发动再付 1（临时费用每次发动扣一次）
            var hostB = OnField(game, Probe("JZ057_hostB"), 1, area);
            var tattooB = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.AttachAndRegister(tattooB, hostB, area);
            var zombie = OnField(game, Probe("JZ057_zombie", CardCategory.Character, 2, "不死生物"), 1, area);

            int hand2 = HandCount(game, 1);
            int deck2 = DeckCount(game, 2);
            Assert.IsTrue(game.EffectEngine.ActivateAbility(tattooB, e, null, 2, zombie.UID),
                "发动应被接受（牺牲非骷髅的不死生物）");
            SettleAll(game);

            Assert.AreEqual(CardZone.Graveyard, zombie.CurrentZone, "代价：不死生物进墓地");
            Assert.AreEqual(deck2 - 2, DeckCount(game, 2), "磨两张照常（与类别无关）");
            Assert.AreEqual(hand2, HandCount(game, 1),
                "所牺牲的**不是**骷髅 ⇒ 不抓牌（条件不命中，连询问都不该发）");
        }

        [Scenario("SCN-JZ057-PAID-SACRIFICE-SNAPSHOT")]
        public void TestJZ057_同一来源两次发动及同一代价卡再死仍按各次类别()
        {
            var game = NewGame();
            string area = AreaAt(game, 0);
            var template = Load("JZ057_kulouwenshen");
            var effect = FindEffect(template, "JZ057_2_SacrificeUndeadMillTwo");
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            game.PlayerManager.GrantTemporaryMana(1, 2);

            var host = OnField(game, Probe("jz057-host"), 1, area);
            var tattoo = game.CardManager.CreateCardInstance(template, 1);
            game.ZoneManager.AttachAndRegister(tattoo, host, area);
            var victim = OnField(game, Probe("jz057-victim", CardCategory.Character, 2, "不死生物"), 1, area);
            victim.Grant("SubCategory", "骷髅", 1);
            int hand = HandCount(game, 1);
            int opposingDeck = DeckCount(game, 2);

            Assert.IsTrue(game.EffectEngine.ActivateAbility(tattoo, effect, null, 2, victim.UID));
            // 行动不能响应另一个行动。夹具先保留第一个真实条目，第二次合法支付后再将两条按栈序复验。
            var first = game.StackManager.RemoveWhere(_ => true).Single();
            game.ZoneManager.MoveToArea(victim, AreaAt(game, 1), 1);
            tattoo.SetTapped(false);
            Assert.IsFalse(victim.HasSubCategory("骷髅"), "复活后的同一个实例已失去第一次支付时的骷髅类别");
            BtFixture.Action(game);
            Assert.IsTrue(game.EffectEngine.ActivateAbility(tattoo, effect, null, 2, victim.UID));
            var second = game.StackManager.RemoveWhere(_ => true).Single();
            Assert.IsTrue(game.StackManager.Push(first));
            Assert.IsTrue(game.StackManager.Push(second));
            game.ZoneManager.ChangeController(host, 2);
            game.ZoneManager.ChangeController(tattoo, 2);

            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.AreEqual(hand, HandCount(game, 1), "第二次支付没有骷髅类别");
            Assert.AreEqual(0, gateway.PendingCount);
            Assert.AreEqual(opposingDeck - 2, DeckCount(game, 2));
            JzWmFixture.Invoke(game, "ResolveStackTop");
            var draw = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, draw?.RequestKind);
            Assert.AreEqual(1, draw.PlayerId, "只有原发动者可以选择抓牌");
            gateway.AnswerAt(0, EffectEngine.DirectAskYesUid);
            Assert.AreEqual(hand + 1, HandCount(game, 1), "第一次支付仍可选择抓一张");
            Assert.AreEqual(opposingDeck - 4, DeckCount(game, 2));
        }

        [Scenario("SCN-JZ076-PAID-SACRIFICE-SNAPSHOT")]
        public void TestJZ076_两次代价分别保留地区且本方按发动座位在结算时检查()
        {
            var game = NewGame();
            string areaA = AreaAt(game, 0);
            string areaB = AreaAt(game, 1);
            var template = Load("JZ076_datiangouwenshen");
            var effect = FindEffect(template, "JZ076_3_SacrificeCrookPlaceMark");
            var host = OnField(game, Probe("jz076-host"), 1, areaA);
            var tattoo = game.CardManager.CreateCardInstance(template, 1);
            game.ZoneManager.AttachAndRegister(tattoo, host, areaA);
            var victim = OnField(game, Probe("jz076-victim", CardCategory.Character, 2, "罪犯"), 1, areaA);

            Assert.IsTrue(game.EffectEngine.ActivateAbility(tattoo, effect, null, -1, victim.UID));
            var first = game.StackManager.RemoveWhere(_ => true).Single();
            game.ZoneManager.MoveToArea(victim, areaB, 1);
            tattoo.SetTapped(false);
            BtFixture.Action(game);
            Assert.IsTrue(game.EffectEngine.ActivateAbility(tattoo, effect, null, -1, victim.UID));
            var second = game.StackManager.RemoveWhere(_ => true).Single();
            Assert.IsTrue(game.StackManager.Push(first));
            Assert.IsTrue(game.StackManager.Push(second));

            game.AreaManager.AddPowerMark(areaA, 2, 1);
            game.AreaManager.AddPowerMark(areaB, 1, 1);
            game.ZoneManager.ChangeController(host, 2);
            game.ZoneManager.ChangeController(tattoo, 2);
            Assert.AreEqual(2, tattoo.EffectiveControllerId);

            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(areaB, 1), "标志在支付后新增，阻止第二条放置");
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(areaA, 1));
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(areaA, 2));
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(areaA, 1), "第一条放置的标志被敌方标志抵掉");
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(areaA, 2), "原发动座位在第一次支付地区抵掉敌方一枚");
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(areaB, 2));
        }
    }
}
