using System.Collections.Generic;
using System.Reflection;
using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【门禁接入·2026-11-18】CQ003 / CQ007 的**真实卡生产路径**验收场景。
    ///
    /// <para>**为什么单独一个套件**：`规则/卡片验收承诺.json` 每条承诺都要求 `requiredScenarios`
    /// 由真实存在的用例方法通过 `[Scenario]` 背书，而门禁文档明确写着「原语可用合成对象测边界，
    /// 但不能取代真实卡生产路径验收」。`Np63Tests` / `Np64Tests` 里已有的用例大量直接
    /// `ResolveEffect(...)`（那是**原语边界**），不能拿来冒充卡验收。</para>
    ///
    /// <para>**本套件的三条纪律**：
    /// ① 一律从真实 `.tres` 模板 + `AllEffects.RegisterAll()` 装配（不手搓 `EffectData`）；
    /// ② 一律走 `TurnManager.PlayCard`（付费 → 入栈 → 结算）或真实进场广播，不直调 `ResolveEffect`；
    /// ③ 拒绝类断言必须同时锁住"**不是因为别的原因失败**"——CQ003 要「黄忠诚 1」、CQ007 要「蓝忠诚 1」，
    /// 而「忠诚不足」也走 `return false`，只写 `IsFalse(PlayCard(...))` 会因错误原因变绿。</para>
    ///
    /// <para>场景 ID 与 `规则/卡片验收承诺.json` 一一对应，改名/删除即门禁 `BindingMissing`。</para>
    /// </summary>
    public class CqAdmissionTests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";
        private const string CouncilDir = "res://Cards/Data/CouncilCards/JC/";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261127 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(3);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        private static List<string> Areas(GameInitializer game) => game.AreaManager.GetOrderedAreaUids();

        private static PlayerCardData LoadCq(string name)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(CqDir + name + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static PlayerCardData Probe(string uid, string[] subs = null, int defense = 3,
            CardCategory cat = CardCategory.Character, CardColor color = CardColor.Brown, int cost = 2)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost, CategoryFlag = cat,
                Strength = 0, Defense = defense,
                Colors = new Array<CardColor> { color },
                SubCategories = new Array<string>(),
            };
            if (subs != null) foreach (var s in subs) t.SubCategories.Add(s);
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId, string area)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, area, playerId);
            EffectEngine.Instance.RegisterPersistent(card);
            return card;
        }

        private static CardInstance InHand(GameInitializer game, PlayerCardData tmpl, int playerId)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToHand(card, playerId);
            return card;
        }

        /// <summary>往资产区放一张指定颜色的卡（忠诚是**从资产区现算**的，改不动字典）。</summary>
        private static void Asset(GameInitializer game, string uid, int playerId, CardColor color)
            => game.ZoneManager.MoveToAsset(
                game.CardManager.CreateCardInstance(Probe(uid, color: color), playerId), playerId);

        private static void PutCouncils(GameInitializer game)
        {
            var data = Godot.ResourceLoader.Load<CouncilCardData>(CouncilDir + "MSJC015_yinshi.tres");
            for (int pid = 1; pid <= 2; pid++)
            {
                game.ZoneManager.ClearCouncilZone(pid);
                game.ZoneManager.MoveToCouncil(game.CardManager.CreateCardInstance(data, pid), pid);
            }
        }

        /// <summary>把堆叠跑空（无视图时触发按收集顺序入栈但不自动结算）。</summary>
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

        // ==================== CQ003 · 额外费用（Cards/ExtraCost） ====================

        /// <summary>
        /// 承诺：额外费用**可选**、**恰好一个**、且**一分钱都不减**；付了就把凭据写进实例，
        /// 且凭据必须活到入栈之后（写在支付阶段会被 `ResetToBaseState` 清掉）。
        /// </summary>
        [Scenario("SCN-CQ003-EXTRA-COST-TAP-ONE-DISCOUNT-NONE")]
        public void TestCQ003_额外费用_横置一个法师且不减费()
        {
            var game = NewGame();
            var areas = Areas(game);
            Asset(game, "T_adm003_loy", 1, CardColor.Yellow);          // 黄忠诚 1
            var tmpl = LoadCq("CQ003_kongjianzhuanyishu");
            var spell = InHand(game, tmpl, 1);
            var mage = OnField(game, Probe("T_adm003_mage", new[] { "法师" }), 1, areas[0]);
            var victim = OnField(game, Probe("T_adm003_v1"), 2, areas[0]);
            game.PlayerManager.GrantTemporaryMana(1, 5);
            Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, tmpl), "前置：黄忠诚足够");

            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            var choices = new List<TargetChoice>
            {
                TargetChoice.Area(areas[1]),
                TargetChoice.Card(victim.UID),
            };
            bool ok = game.TurnManager.PlayCard(1, spell.UID, null, null, choices, -1,
                null, new List<string> { mage.UID });

            Assert.IsTrue(ok, "额外费用合法 ⇒ 应能打出");
            Assert.AreEqual(1, manaBefore - game.PlayerManager.GetAvailableMana(1),
                "★实付＝基础费用 1 点：额外费用**不减费**（与 LC008「每横置一个减 1」不同）");
            Assert.IsTrue(mage.IsTapped, "被选中的法师被横置（这是代价）");
            Assert.IsTrue(spell.ExtraCostPaid,
                "★支付凭据必须活到入栈之后（`ResetToBaseState` 有一行 `ExtraCostPaid = false`）");
        }

        /// <summary>承诺：卡文是「**你可以**横置一个」⇒ 不横置也能正常打出，且凭据为 false。</summary>
        [Scenario("SCN-CQ003-EXTRA-COST-DECLINE-ALLOWED")]
        public void TestCQ003_额外费用_不支付也能打出()
        {
            var game = NewGame();
            var areas = Areas(game);
            Asset(game, "T_adm003_loy2", 1, CardColor.Yellow);
            var tmpl = LoadCq("CQ003_kongjianzhuanyishu");
            var spell = InHand(game, tmpl, 1);
            var mage = OnField(game, Probe("T_adm003_mage2", new[] { "法师" }), 1, areas[0]);
            var victim = OnField(game, Probe("T_adm003_v2"), 2, areas[0]);
            game.PlayerManager.GrantTemporaryMana(1, 5);
            Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, tmpl), "前置：黄忠诚足够");

            var choices = new List<TargetChoice>
            {
                TargetChoice.Area(areas[1]),
                TargetChoice.Card(victim.UID),
            };
            bool ok = game.TurnManager.PlayCard(1, spell.UID, null, null, choices, -1, null, null);

            Assert.IsTrue(ok, "『你可以』⇒ 不横置也能打出");
            Assert.IsFalse(mage.IsTapped, "没选就不该横置任何法师");
            Assert.IsFalse(spell.ExtraCostPaid, "没付额外费用 ⇒ 凭据为 false");
        }

        /// <summary>
        /// 承诺：卡文是「横置**一个**」⇒ 传两个候选必须**拒绝**，不得静默只取第一个。
        /// 拒绝时不扣费、不横置、卡留在手牌。
        /// </summary>
        [Scenario("SCN-CQ003-EXTRA-COST-REJECT-TWO")]
        public void TestCQ003_额外费用_两个候选拒绝()
        {
            var game = NewGame();
            var areas = Areas(game);
            Asset(game, "T_adm003_loy3", 1, CardColor.Yellow);
            var tmpl = LoadCq("CQ003_kongjianzhuanyishu");
            var spell = InHand(game, tmpl, 1);
            var m1 = OnField(game, Probe("T_adm003_m1", new[] { "法师" }), 1, areas[0]);
            var m2 = OnField(game, Probe("T_adm003_m2", new[] { "法师" }), 1, areas[0]);
            var victim = OnField(game, Probe("T_adm003_v3"), 2, areas[0]);
            game.PlayerManager.GrantTemporaryMana(1, 5);
            Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, tmpl),
                "前置：忠诚足够（否则 IsFalse 会因『忠诚不足』这个**别的原因**变绿）");
            int manaBefore = game.PlayerManager.GetAvailableMana(1);

            var choices = new List<TargetChoice>
            {
                TargetChoice.Area(areas[1]),
                TargetChoice.Card(victim.UID),
            };
            bool ok = game.TurnManager.PlayCard(1, spell.UID, null, null, choices, -1,
                null, new List<string> { m1.UID, m2.UID });

            Assert.IsFalse(ok, "★『一个』⇒ 两个候选必须拒绝");
            Assert.IsFalse(m1.IsTapped || m2.IsTapped, "拒绝时不得已经横置任何角色（代价白付）");
            Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1), "拒绝时不得扣费");
            Assert.AreEqual(CardZone.Hand, spell.CurrentZone, "卡留在手牌");
        }

        /// <summary>承诺：候选判据＝本方、场上、角色、**未横置**、子类别含「法师」。</summary>
        [Scenario("SCN-CQ003-EXTRA-COST-REJECT-TAPPED")]
        public void TestCQ003_额外费用_已横置候选拒绝()
        {
            var game = NewGame();
            var areas = Areas(game);
            Asset(game, "T_adm003_loy4", 1, CardColor.Yellow);
            var tmpl = LoadCq("CQ003_kongjianzhuanyishu");
            var spell = InHand(game, tmpl, 1);
            var mage = OnField(game, Probe("T_adm003_mt", new[] { "法师" }), 1, areas[0]);
            mage.SetTapped(true);
            var victim = OnField(game, Probe("T_adm003_v4"), 2, areas[0]);
            game.PlayerManager.GrantTemporaryMana(1, 5);
            Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, tmpl), "前置：忠诚足够");

            var choices = new List<TargetChoice>
            {
                TargetChoice.Area(areas[1]),
                TargetChoice.Card(victim.UID),
            };
            bool ok = game.TurnManager.PlayCard(1, spell.UID, null, null, choices, -1,
                null, new List<string> { mage.UID });

            Assert.IsFalse(ok, "★已横置的角色不能作为横置代价（拒绝，不静默放行）");
            Assert.AreEqual(CardZone.Hand, spell.CurrentZone, "卡留在手牌");
        }

        public void TestCQ003_联机选区选人和额外费用必须在同一次打出中提交()
        {
            foreach (var path in new[] { "pay", "decline", "cancel", "same-area", "stale" })
            {
                var game = NewGame();
                var areas = Areas(game);
                Asset(game, "T_online_yellow", 1, CardColor.Yellow);
                var spell = InHand(game, LoadCq("CQ003_kongjianzhuanyishu"), 1);
                var mage = OnField(game, Probe("T_online_mage", new[] { "法师" }), 1, areas[0]);
                var victim = OnField(game, Probe("T_online_victim"), 2, areas[0]);
                game.PlayerManager.GrantTemporaryMana(1, 5);
                int mana = game.PlayerManager.GetAvailableMana(1);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                Assert.IsTrue(game.PlayerActionService.TryBeginExtraCostPlayOnline(1, spell.UID, null, null));
                var targets = gateway.PendingRequestAt(0);
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.FieldMultiPick, targets?.RequestKind, path);
                Assert.IsTrue(targets.OptionUids.Contains(victim.UID));
                Assert.IsTrue(targets.OptionAreaUids.Contains(areas[1]));
                gateway.AnswerFieldAt(0, areas[path == "same-area" ? 0 : 1], victim.UID);
                if (path != "same-area")
                {
                    var payment = gateway.PendingRequestAt(0);
                    Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectHandCards, payment?.RequestKind, path);
                    Assert.IsTrue(payment.OptionUids.Contains(mage.UID));
                    Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
                    if (path == "stale") game.ZoneManager.MoveToHand(victim, 2);
                    if (path == "cancel") gateway.AnswerAt(0, null);
                    else if (path == "decline") gateway.AnswerManyAt(0);
                    else gateway.AnswerManyAt(0, mage.UID);
                }
                Assert.AreEqual(0, gateway.PendingCount, path);
                bool success = path is "pay" or "decline";
                Assert.AreEqual(success, !game.StackManager.IsEmpty, path);
                Assert.AreEqual(success ? 1 : 0, mana - game.PlayerManager.GetAvailableMana(1), path);
                Assert.AreEqual(path == "pay", mage.IsTapped, path);
                if (!success)
                {
                    Assert.AreEqual(CardZone.Hand, spell.CurrentZone, path);
                    continue;
                }
                Assert.AreEqual(path == "pay", spell.ExtraCostPaid);
                SettleAll(game);
                Assert.AreEqual(areas[1], victim.ZoneDetailId, path);
                Assert.AreEqual(path == "pay", victim.IsTapped, path);
            }
        }

        // ==================== CQ003 · 行动（Effects/CQ003_1） ====================

        /// <summary>
        /// 承诺：已支付额外费用 ⇒ 结算时角色**移动到选定地区**且**被横置**。
        /// 走完整生产路径：`PlayCard` → 入栈 → `ResolveStackTop`。
        /// </summary>
        [Scenario("SCN-CQ003-PAID-MOVE-AND-TAP")]
        public void TestCQ003_结算_已支付则移动并横置()
        {
            var game = NewGame();
            var areas = Areas(game);
            Asset(game, "T_adm003_loy5", 1, CardColor.Yellow);
            var tmpl = LoadCq("CQ003_kongjianzhuanyishu");
            var spell = InHand(game, tmpl, 1);
            var mage = OnField(game, Probe("T_adm003_m3", new[] { "法师" }), 1, areas[0]);
            var victim = OnField(game, Probe("T_adm003_v5"), 2, areas[0]);
            game.PlayerManager.GrantTemporaryMana(1, 5);
            Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, tmpl), "前置：黄忠诚足够");

            var choices = new List<TargetChoice>
            {
                TargetChoice.Area(areas[2]),
                TargetChoice.Card(victim.UID),
            };
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, null, null, choices, -1,
                null, new List<string> { mage.UID }), "前置：能打出");
            SettleAll(game);

            Assert.AreEqual(areas[2], victim.ZoneDetailId, "★结算后角色在选定地区");
            Assert.AreEqual(CardZone.AreaZone, victim.CurrentZone, "仍在场上（不是被送去别的区）");
            Assert.IsTrue(victim.IsTapped, "★已支付额外费用 ⇒ 该角色被横置");
        }

        /// <summary>
        /// 承诺：未支付 ⇒ 角色**照样移动**、但**不横置**（`ElseBranch` 不能留空，否则整张卡白打）。
        /// </summary>
        [Scenario("SCN-CQ003-UNPAID-MOVE-ONLY")]
        public void TestCQ003_结算_未支付只移动()
        {
            var game = NewGame();
            var areas = Areas(game);
            Asset(game, "T_adm003_loy6", 1, CardColor.Yellow);
            var tmpl = LoadCq("CQ003_kongjianzhuanyishu");
            var spell = InHand(game, tmpl, 1);
            var victim = OnField(game, Probe("T_adm003_v6"), 2, areas[0]);
            game.PlayerManager.GrantTemporaryMana(1, 5);
            Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, tmpl), "前置：黄忠诚足够");

            var choices = new List<TargetChoice>
            {
                TargetChoice.Area(areas[2]),
                TargetChoice.Card(victim.UID),
            };
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, null, null, choices, -1, null, null),
                "前置：不付额外费用也能打出");
            SettleAll(game);

            Assert.AreEqual(areas[2], victim.ZoneDetailId, "★未支付也**照样移动**");
            Assert.IsFalse(victim.IsTapped, "★未支付 ⇒ 不横置");
        }

        /// <summary>
        /// 承诺：「移动至**另一个**地区」⇒ 已在目标地区内的敌方角色**不能选**（拒绝，不是原地移动）。
        /// 走真实打出路径：`MultiTargetSlots.Validate` 在入栈前拦下。
        /// </summary>
        [Scenario("SCN-CQ003-NO-SAME-AREA-TARGET")]
        public void TestCQ003_目标_不能原地移动()
        {
            var game = NewGame();
            var areas = Areas(game);
            Asset(game, "T_adm003_loy7", 1, CardColor.Yellow);
            var tmpl = LoadCq("CQ003_kongjianzhuanyishu");
            var spell = InHand(game, tmpl, 1);
            var stay = OnField(game, Probe("T_adm003_stay"), 2, areas[2]);   // 已在目标地区
            game.PlayerManager.GrantTemporaryMana(1, 5);
            Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, tmpl),
                "前置：忠诚足够（否则拒绝的原因会是忠诚而不是『原地移动』）");

            var choices = new List<TargetChoice>
            {
                TargetChoice.Area(areas[2]),
                TargetChoice.Card(stay.UID),
            };
            bool ok = game.TurnManager.PlayCard(1, spell.UID, null, null, choices, -1, null, null);

            Assert.IsFalse(ok, "★已在目标地区的角色不能被选（『另一个地区』）");
            Assert.AreEqual(areas[2], stay.ZoneDetailId, "该角色没有被「移动」到原地");
            Assert.AreEqual(CardZone.Hand, spell.CurrentZone, "卡留在手牌");
        }

        // ==================== CQ007 · 进场触发（Effects/CQ007_1） ====================

        /// <summary>
        /// 承诺：进场时本方秘社没有【隐秘】⇒ 放一个【隐秘】。走真实打出路径（付费 → 进场 → 触发 → 结算）。
        /// </summary>
        [Scenario("SCN-CQ007-ENTER-PLACE-SECRET")]
        public void TestCQ007_进场_放置隐秘()
        {
            var game = NewGame();
            var areas = Areas(game);
            PutCouncils(game);
            Asset(game, "T_adm007_loy", 1, CardColor.Blue);            // 蓝忠诚 1
            var tmpl = LoadCq("CQ007_feibi");
            var feibi = InHand(game, tmpl, 1);
            game.PlayerManager.GrantTemporaryMana(1, 5);
            Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, tmpl), "前置：蓝忠诚足够");
            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret),
                "前置：本方秘社没有【隐秘】");

            Assert.IsTrue(game.TurnManager.PlayCard(1, feibi.UID, areas[0]), "前置：能打出（进场触发才有机会发生）");
            SettleAll(game);

            Assert.AreEqual(1, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret),
                "★进场触发放了一个【隐秘】");
            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Secret),
                "只放本方秘社，不碰对手");
        }

        /// <summary>
        /// 承诺：条件是**放置前**判定的——已有【隐秘】就不做事（不是"每张菲碧都送一个"）。
        /// </summary>
        [Scenario("SCN-CQ007-ENTER-NO-DUPLICATE")]
        public void TestCQ007_进场_已有隐秘不重复()
        {
            var game = NewGame();
            var areas = Areas(game);
            PutCouncils(game);
            Asset(game, "T_adm007_loy2", 1, CardColor.Blue);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            CouncilMarks.Add(council, game.CardManager, CouncilMarks.Secret, 1);
            Assert.AreEqual(1, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret), "前置：已有 1 个");

            var tmpl = LoadCq("CQ007_feibi");
            var feibi = InHand(game, tmpl, 1);
            game.PlayerManager.GrantTemporaryMana(1, 5);
            Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, tmpl), "前置：蓝忠诚足够");

            Assert.IsTrue(game.TurnManager.PlayCard(1, feibi.UID, areas[0]), "前置：能打出");
            SettleAll(game);

            Assert.AreEqual(1, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret),
                "★没有多放（仍是 1 个）");
        }
    }
}
