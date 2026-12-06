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
    /// 【NP69·2026-11-19】CQ004 / CQ008 / CQ018 / CQ020 / CQ021 / CQ038 的**门禁接入**验收。
    ///
    /// <para>**为什么单独一个套件**：`规则/卡片验收承诺.json` 里每条承诺的 `requiredScenarios` 必须由
    /// 真实方法用 `[Scenario]` 背书，而门禁文档要求「原语可用合成对象测边界，但不能取代真实卡生产路径验收」。
    /// NP67／NP68／NP70 的用例大量直调 `ResolveEffect`（原语边界），本套件补的是**真实路径**那一半：
    /// 一律从真实 `.tres` + `AllEffects.RegisterAll()` 装配，一律走 `PlayCard` / `RevealCard`（真实发点）/
    /// `ActivateAbility` / `EstablishAsset`，不手搓 `EffectData`、不直调 `ResolveEffect` 冒充。</para>
    ///
    /// <para>**形状 vs 行为**：数据位断言（`SecretPlan`、`CanTargetSelf`、`SameNameOncePerTurn`）只能证明
    /// 「声明写对了」，证明不了「门禁真的拦得住」。故每条承诺都尽量配一条**门禁/行为**断言，
    /// 并在方法注释里点明「注入什么会让它转红」。</para>
    ///
    /// <para>**场景 ID 与 `规则/卡片验收承诺.json` 一一对应**，改名/删除即门禁 `BindingMissing`。</para>
    /// </summary>
    public class CqAdmissionNp69Tests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";
        private const string CouncilDir = "res://Cards/Data/CouncilCards/JC/";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261129 };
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
            CardCategory cat = CardCategory.Character, CardColor color = CardColor.Brown, int cost = 2,
            string cardName = null, string unique = null, MagicDomain[] domains = null)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = cardName ?? ("探针_" + uid), Cost = cost, CategoryFlag = cat,
                Strength = 0, Defense = defense,
                Colors = new Array<CardColor> { color },
                SubCategories = new Array<string>(),
                UniqueField = unique,
                MagicDomains = new Array<MagicDomain>(),
            };
            if (domains != null) foreach (var d in domains) t.MagicDomains.Add(d);
            if (subs != null) foreach (var s in subs) t.SubCategories.Add(s);
            t._effectsInjected = true;
            return t;
        }

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList) if (e != null && e.EffectId == effectId) return e;
            return null;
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

        /// <summary>往资产区放一张指定颜色/领域的卡（忠诚是从资产区**现算**的）。</summary>
        private static void Asset(GameInitializer game, string uid, int playerId, CardColor color,
            MagicDomain[] domains = null)
            => game.ZoneManager.MoveToAsset(
                game.CardManager.CreateCardInstance(Probe(uid, color: color, domains: domains), playerId), playerId);

        private static void PutCouncils(GameInitializer game)
        {
            var data = Godot.ResourceLoader.Load<CouncilCardData>(CouncilDir + "MSJC015_yinshi.tres");
            for (int pid = 1; pid <= 2; pid++)
            {
                game.ZoneManager.ClearCouncilZone(pid);
                game.ZoneManager.MoveToCouncil(game.CardManager.CreateCardInstance(data, pid), pid);
            }
        }

        private static int HandCount(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.Hand, pid).Count;

        private static int DeckCount(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.Deck, pid).Count;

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

        // ==================== CQ004 · 计划：诸界博物学 ====================

        /// <summary>
        /// 承诺：`SecretPlanNeedsCovertMark` ⇒ **只有本方秘社有【隐秘】**时才允许秘密打出；
        /// 不够格时把「秘密打出」选项**置灰**（`BuildPlayChoiceAvailability` 返回 false），
        /// 而不是让玩家点了才报错，也不是偷偷放行。
        ///
        /// ★转红方式：把 `MeetsCovertMarkPrereq` 的 `CountFor(...) > 0` 改成 `true`（或删 `SecretPlanNeedsCovertMark`
        /// 的数据位）⇒ 无标志时的两条断言红。
        /// </summary>
        [Scenario("SCN-CQ004-SECRET-PLAN-NEEDS-MARK")]
        public void TestNp69_CQ004_秘密打出门禁只认本方秘社隐秘()
        {
            var game = NewGame();
            PutCouncils(game);
            var tmpl = LoadCq("CQ004_jihuazhujiebowuxue");
            var plan = InHand(game, tmpl, 1);
            Assert.IsTrue(tmpl.SecretPlanNeedsCovertMark, "前置：本卡是「【隐秘】秘密计划」");

            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret),
                "前置：本方秘社没有【隐秘】");
            Assert.IsFalse(SecretPlanRule.CanPlayFaceDown(game.ZoneManager, plan),
                "★无【隐秘】⇒ 不能秘密打出");

            var avail = SecretPlanRule.BuildPlayChoiceAvailability(game.ZoneManager, plan,
                new System.Collections.Generic.List<bool> { true });
            Assert.AreEqual(2, avail.Count, "模式窗两个选项：正面打出／秘密打出");
            Assert.IsTrue(avail[0], "正面打出不需要额外门禁");
            Assert.IsFalse(avail[1], "★「秘密打出」置灰（不是报错、不是静默放行）");

            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            CouncilMarks.Add(council, game.CardManager, CouncilMarks.Secret, 1);

            Assert.IsTrue(SecretPlanRule.CanPlayFaceDown(game.ZoneManager, plan),
                "★有【隐秘】⇒ 可秘密打出");
            avail = SecretPlanRule.BuildPlayChoiceAvailability(game.ZoneManager, plan,
                new System.Collections.Generic.List<bool> { true });
            Assert.IsTrue(avail[1], "★选项恢复可选");
        }

        /// <summary>
        /// 承诺：结附目标是「**本方**秘社」（`TargetRules{Council, Friendly}`）。
        /// 真实路径：`PlayCard` 指向对手秘社必须整张被拒、卡留手牌；指向本方秘社能正常结附。
        ///
        /// ★转红方式：把 `TargetRestriction.Friendly` 去掉 ⇒ 第一条（对手秘社被拒）红。
        /// </summary>
        [Scenario("SCN-CQ004-ATTACH-FRIENDLY-COUNCIL")]
        public void TestNp69_CQ004_只能结附本方秘社()
        {
            // ① 对手秘社必须被拒（单独一局，排除"同名计划已在场"这类干扰）
            var enemyGame = NewGame();
            PutCouncils(enemyGame);
            Asset(enemyGame, "T_np69_loy_y", 1, CardColor.Yellow);          // 黄忠诚 1
            var enemyTmpl = LoadCq("CQ004_jihuazhujiebowuxue");
            var toEnemy = InHand(enemyGame, enemyTmpl, 1);
            enemyGame.PlayerManager.GrantTemporaryMana(1, 8);
            Assert.IsTrue(enemyGame.PlayerManager.CanPayLoyalty(1, enemyTmpl),
                "前置：黄忠诚足够（否则 IsFalse 会因『忠诚不足』这个别的原因变绿）");

            string enemyCouncil = CouncilMarks.GetCouncil(enemyGame.ZoneManager, 2).UID;
            Assert.IsFalse(enemyGame.TurnManager.PlayCard(1, toEnemy.UID, null, enemyCouncil),
                "★「结附于**本方**秘社」⇒ 对手秘社不能选");
            Assert.AreEqual(CardZone.Hand, toEnemy.CurrentZone, "被拒后留在手牌（没有白结附）");

            // ② 本方秘社能正常结附
            var game = NewGame();
            PutCouncils(game);
            Asset(game, "T_np69_loy_y2", 1, CardColor.Yellow);
            var tmpl = LoadCq("CQ004_jihuazhujiebowuxue");
            var toMine = InHand(game, tmpl, 1);
            game.PlayerManager.GrantTemporaryMana(1, 8);
            Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, tmpl), "前置：黄忠诚足够");

            string myCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 1).UID;
            Assert.IsTrue(game.TurnManager.PlayCard(1, toMine.UID, null, myCouncil),
                "本方秘社可以结附（卡文「结附于本方秘社」）");
            SettleAll(game);
            Assert.AreEqual(CardZone.AttachedZone, toMine.CurrentZone, "★结附到秘社上");
        }

        /// <summary>
        /// 承诺：「非资产」⇒ **不能用于【建立资产】基础行动**。
        ///
        /// 拒绝类断言必须同时锁「不是因为别的原因失败」：同一时刻同一座位，普通卡**能**建立资产，
        /// 说明上面的拒绝不是"阶段不对/次数用完/找不到实例"。
        ///
        /// ★转红方式：删掉 `CQ004_1_NonAsset` ⇒ 第一条断言（被拒）红。
        /// </summary>
        [Scenario("SCN-CQ004-NONASSET-BLOCKS-ASSET")]
        public void TestNp69_CQ004_非资产不能建立资产()
        {
            var game = NewGame();
            var tmpl = LoadCq("CQ004_jihuazhujiebowuxue");
            var plan = InHand(game, tmpl, 1);
            var normal = InHand(game, Probe("T_np69_norm"), 1);

            Assert.IsFalse(game.TurnManager.EstablishAsset(1, plan.UID),
                "★【非资产】不能用于建立资产基础行动（规则文本）");
            Assert.AreEqual(CardZone.Hand, plan.CurrentZone, "被拒后留在手牌");

            Assert.IsTrue(game.TurnManager.EstablishAsset(1, normal.UID),
                "★对照：同一时刻普通卡能建立资产 ⇒ 上面的拒绝不是阶段/次数/实例问题");
            Assert.AreEqual(CardZone.AssetZone, normal.CurrentZone, "对照卡确实进了资产区");
        }

        // ==================== CQ008 · 诡异三姐妹 ====================

        /// <summary>
        /// 承诺：现身触发——从牌库找一张**同名牌**，展示后以**暗藏者**状态置于**本地区**。
        /// 走真实发点：`CardManager.RevealCard`（那条唯一会广播 `UncoverTrigger` 的路径），
        /// 因此"删掉广播"或"落点改成本地区以外"都会红。
        ///
        /// ★转红方式：`Args[1]` 由 `暗藏进场` 改成 `进场` ⇒ 暗藏断言红；落点改成"目标地区" ⇒ 地区断言红。
        /// </summary>
        [Scenario("SCN-CQ008-1-SEARCH-SISTER-AS-COVERT")]
        public void TestNp69_CQ008_1_现身触发检索同名牌()
        {
            var game = NewGame();
            var areas = Areas(game);
            var tmpl = LoadCq("CQ008_guiyisanjiemei");

            // 以「暗藏者」进场：先翻面再进场（不在场上时翻面不会广播离场）
            var src = game.CardManager.CreateCardInstance(tmpl, 1);
            src.SetCovert(true);
            game.ZoneManager.MoveToArea(src, areas[0], 1);
            EffectEngine.Instance.RegisterPersistent(src);
            Assert.IsTrue(src.IsCovert, "前置：以暗藏者状态在场");

            var sister = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToDeckTop(sister, 1);
            int inAreaBefore = CountSisters(game, areas[0], 1);

            game.CardManager.RevealCard(src);          // ← 真实发点：EnterTrigger + UncoverTrigger
            SettleAll(game);

            Assert.IsFalse(src.IsCovert, "前置：已现身为正面");
            Assert.AreEqual(inAreaBefore + 1, CountSisters(game, areas[0], 1),
                "★检索到的同名牌落在**本地区**（不是玩家另选地区）");
            Assert.IsTrue(sister.IsCovert, "★以**暗藏者**状态落地（`暗藏进场` 先翻面再进场）");
        }

        /// <summary>
        /// 承诺：「同名角色该能力每回合只能触发一次」＝**全部可触发、按实例各算各的**，
        /// 再加一把**按卡名**的锁（NP71 用户裁定）。
        ///
        /// 本条只钉**数据位**：词条同时声明 `MaxUsesPerTurn=1`（按实例）与 `SameNameOncePerTurn=true`（按卡名）。
        /// 语义（三张同名各触发一次、只生效一次）由 `CqRulings20261119Tests.TestNP71_*` 在原语层证明；
        /// 真实卡的准备步骤链路要过玩家窗口，本轮不做（已在执行记录里登记）。
        ///
        /// ★转红方式：删 `SameNameOncePerTurn = true` ⇒ 红；把它改成 `MaxUsesPerTurn` 的替代 ⇒ 也红。
        /// </summary>
        [Scenario("SCN-CQ008-2-SAME-NAME-LOCK-DECLARED")]
        public void TestNp69_CQ008_2_同名锁与实例次数同时声明()
        {
            var tmpl = LoadCq("CQ008_guiyisanjiemei");
            var prepare = Find(tmpl, "CQ008_2_PrepareStepSearchUniqueVampire");
            Assert.IsNotNull(prepare, "准备步骤触发必须已落地");
            Assert.AreEqual(1, prepare.MaxUsesPerTurn, "按**实例**计次：三张同名都能触发");
            Assert.IsTrue(prepare.SameNameOncePerTurn,
                "★按**卡名**去重：同名角色发动一样的效果只会生效一次（NP71 裁定）");
            Assert.AreEqual("操控同名角色", prepare.Condition?.Predicate, "条件谓词");
            Assert.AreEqual("诡异三姐妹,3", prepare.Condition?.Param, "三个同名牌");
        }

        // ==================== CQ020 · 湖中夫人 ====================

        /// <summary>
        /// 承诺：**条件减费**——操控名为「阿瓦隆隐士」的角色时费用 -2，且**永不阻塞**（不满足＝全价）。
        /// 走真实付费路径：比较付费前后的可用法力。
        ///
        /// ★转红方式：`DiscountAmount` 改成 1 ⇒ 实付断言红；`ConditionParam` 改成别的卡名 ⇒ 红。
        /// </summary>
        [Scenario("SCN-CQ020-DISCOUNT-WITH-HERMIT")]
        public void TestNp69_CQ020_操控隐士实付少两点()
        {
            var game = NewGame();
            var areas = Areas(game);
            PutCouncils(game);
            Asset(game, "T_np69_loy_w", 1, CardColor.White);           // 白忠诚 1
            var tmpl = LoadCq("CQ020_huzhongfuren");
            var lady = InHand(game, tmpl, 1);
            OnField(game, Probe("T_np69_hermit", cardName: "阿瓦隆隐士"), 1, areas[0]);
            Assert.IsTrue(game.EffectEngine.ControlsNamedCharacter(1, "阿瓦隆隐士"),
                "前置：本方场上有阿瓦隆隐士");
            game.PlayerManager.GrantTemporaryMana(1, 10);
            Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, tmpl), "前置：白忠诚足够");

            int before = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, lady.UID, areas[0]), "减费后应能打出");
            int paid = before - game.PlayerManager.GetAvailableMana(1);
            Assert.AreEqual(tmpl.Cost - 2, paid,
                $"★实付应＝费用 {tmpl.Cost} － 2 ＝ {tmpl.Cost - 2}（实际 {paid}）");
        }

        /// <summary>
        /// 承诺：减费**不是强制的**——场上没有「阿瓦隆隐士」时按全价打出，卡不会因为减费条件不满足而打不出。
        ///
        /// ★转红方式：`Mandatory` 改成 true ⇒ 第一条（能打出）红。
        /// </summary>
        [Scenario("SCN-CQ020-DISCOUNT-NOT-MANDATORY")]
        public void TestNp69_CQ020_无隐士按全价打出()
        {
            var game = NewGame();
            var areas = Areas(game);
            PutCouncils(game);
            Asset(game, "T_np69_loy_w2", 1, CardColor.White);
            var tmpl = LoadCq("CQ020_huzhongfuren");
            var lady = InHand(game, tmpl, 1);
            game.PlayerManager.GrantTemporaryMana(1, 10);
            Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, tmpl), "前置：白忠诚足够");
            Assert.IsFalse(game.EffectEngine.ControlsNamedCharacter(1, "阿瓦隆隐士"),
                "前置：场上没有阿瓦隆隐士");

            int before = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, lady.UID, areas[0]), "★不减费也照样能打出");
            Assert.AreEqual(tmpl.Cost, before - game.PlayerManager.GetAvailableMana(1),
                "★全价（减费条件不满足 ⇒ 一分不减）");
        }

        /// <summary>
        /// 承诺：三选一各放**一个对应图标的标志**（卡文写了「标志」二字 ⇒ `PlaceCounter`，不是 `Gain`）。
        /// 三个模式各跑一遍真实激活链路（`ActivateAbility` 带 `modeIndex`）。
        ///
        /// ★转红方式：某个 mode 的 `Args[0]` 换成别的图标 ⇒ 对应断言红；把 `PlaceCounter` 改成 `Gain`
        /// ⇒ `IconMarkCount`（读 `Counters`）为 0。
        /// </summary>
        [Scenario("SCN-CQ020-4-MODE-EYE")]
        [Scenario("SCN-CQ020-4-MODE-BLADE")]
        [Scenario("SCN-CQ020-4-MODE-STAR")]
        public void TestNp69_CQ020_4_三模式各放对应图标标志()
        {
            var names = new[] { "黑眼", "黑刀", "黑星" };
            for (int mode = 0; mode < names.Length; mode++)
            {
                var game = NewGame();
                var areas = Areas(game);
                var tmpl = LoadCq("CQ020_huzhongfuren");
                var src = OnField(game, tmpl, 1, areas[0]);
                var target = OnField(game, Probe("T_np69_mt" + mode), 2, areas[0]);
                var e = Find(tmpl, "CQ020_4_PlaceIconMarker");
                Assert.IsNotNull(e, "④ 三选一必须已落地");

                Assert.IsTrue(game.EffectEngine.ActivateAbility(src, e, target, -1,
                        null, null, null, null, null, null, modeIndex: mode),
                    $"模式 {mode + 1}（{names[mode]}）应能发动");
                SettleAll(game);

                Assert.AreEqual(1, target.IconMarkCount(names[mode]),
                    $"★模式 {mode + 1} 放的是［{names[mode]}］标志（读 `Counters`）");
                Assert.AreEqual(0, src.IconMarkCount(names[mode]), "来源自身不得收到目标的标志");
                foreach (var other in names)
                    if (other != names[mode])
                        Assert.AreEqual(0, target.IconMarkCount(other), "三选一：不得同时放别的标志");
            }
        }

        /// <summary>
        /// 承诺：「在**另一个**目标角色上」⇒ 不能指定自己。
        ///
        /// 判据取**真实取目标入口** `ActivateEligibility.IsLegalActivateTarget`——候选枚举、
        /// 客户端投影、拖拽落点、双击取目标共用这一处，故"能不能点到自己"由它回答。
        /// 另配一条对照（别的角色合法），否则"恒 false"也能让断言变绿。
        ///
        /// ⚠ 已知缺口（本轮登记，未擅自改共享门禁）：`EffectEngine.ActivateAbility` 的
        /// `activationTargetGate` 在 `data.HasModes` 且非 pile 声明时**整段跳过**，于是模式类激活能力
        /// 在服务端入口不复检目标（`CanTargetSelf` 与精筛都不拦）。当前由取目标阶段的判据兜住，
        /// 但伪造上行仍可绕过——要不要收紧（改成按选定模式的 `TargetFor(modeIndex)` 判）等用户发话。
        ///
        /// ★转红方式：`CanTargetSelf` 改成 true ⇒ 第二条断言红。
        /// </summary>
        [Scenario("SCN-CQ020-4-NOT-SELF")]
        public void TestNp69_CQ020_4_不能指定自己()
        {
            var game = NewGame();
            var areas = Areas(game);
            var tmpl = LoadCq("CQ020_huzhongfuren");
            var src = OnField(game, tmpl, 1, areas[0]);
            var other = OnField(game, Probe("T_np69_ot"), 2, areas[0]);
            var e = Find(tmpl, "CQ020_4_PlaceIconMarker");
            Assert.IsFalse(e.Target?.CanTargetSelf ?? true, "前置：数据位声明「另一个」");

            Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(src, e, other, game.CardManager,
                    game.PlayerManager),
                "对照：别的角色是合法目标（否则下面的 IsFalse 可能只是『恒不可选』）");
            Assert.IsFalse(ActivateEligibility.IsLegalActivateTarget(src, e, src, game.CardManager,
                    game.PlayerManager),
                "★「**另一个**目标角色」⇒ 来源自身不是合法目标");
        }

        /// <summary>
        /// 承诺：「该能力每回合只能发动一次」——同一实例第二次发动被拒，换一张同名卡仍可发动
        /// （按**实例**计次，与 NP71 的卡名锁是两条，各管一段）。
        ///
        /// ★转红方式：删 `MaxUsesPerTurn=1` ⇒ 第二次发动变成 true（红）。
        /// </summary>
        [Scenario("SCN-CONTRACT-MODE-TARGET-SOURCE")]
        public void TestModeTarget_缺省继承显式无目标和独立目标分别保留()
        {
            var effect = new EffectData
            {
                Target = new TargetSpec { Kind = TargetKind.Character },
                Modes =
                {
                    new EffectMode(),
                    new EffectMode { Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false } },
                    new EffectMode { Target = new TargetSpec { Kind = TargetKind.Attachment } },
                },
            };
            Assert.IsTrue(ReferenceEquals(effect.Target, effect.TargetFor(0)));
            Assert.AreEqual(TargetKind.None, effect.TargetFor(1).Kind);
            Assert.AreEqual(TargetKind.Attachment, effect.TargetFor(2).Kind);
        }

        [Scenario("SCN-CQ020-4-ONCE-PER-TURN", "TURN_INSTANCE_LIMIT")]
        public void TestNp69_CQ020_4_每回合只能发动一次()
        {
            var game = NewGame();
            var areas = Areas(game);
            var tmpl = LoadCq("CQ020_huzhongfuren");
            var src = OnField(game, tmpl, 1, areas[0]);
            var targetA = OnField(game, Probe("T_np69_tg_a"), 2, areas[0]);
            var targetB = OnField(game, Probe("T_np69_tg_b"), 2, areas[0]);
            var e = Find(tmpl, "CQ020_4_PlaceIconMarker");

            Assert.IsTrue(game.EffectEngine.ActivateAbility(src, e, targetA, -1,
                    null, null, null, null, null, null, modeIndex: 1), "第一次应能发动");
            SettleAll(game);

            Assert.IsFalse(game.EffectEngine.ActivateAbility(src, e, targetB, -1,
                    null, null, null, null, null, null, modeIndex: 1),
                "★同一实例本回合第二次发动必须被拒");
            Assert.AreEqual(0, targetB.IconMarkCount("黑刀"), "被拒 ⇒ 目标上什么也没放");

            game.ZoneManager.MoveToHand(src, 1);
            var other = OnField(game, tmpl, 1, areas[0]);
            Assert.IsTrue(game.EffectEngine.ActivateAbility(other, e, targetB, -1,
                    null, null, null, null, null, null, modeIndex: 1),
                "★按实例计次：另一张同名卡仍能发动（不是按卡名锁）");
        }

        // ==================== CQ038 · 天之丛云 ====================

        /// <summary>
        /// 承诺：宿主获得的授予**随结附关系撤销**——本卡离场后原宿主不再有［黑刀］［黑星］与声望。
        /// 这条钉的是「持续登记真的会撤销」，而不只是"授予写上了"。
        ///
        /// ★转红方式：把持续条目改成一次性写入（不走 `RegisterPersistent`）⇒ 撤销断言红。
        /// </summary>
        [Scenario("SCN-CQ038-2-REVOKE-ON-DETACH")]
        public void TestNp69_CQ038_2_武器离场后宿主失去授予()
        {
            var game = NewGame();
            var areas = Areas(game);
            PutCouncils(game);
            Asset(game, "T_np69_divine", 1, CardColor.Brown, new[] { MagicDomain.Divine });
            var tmpl = LoadCq("CQ038_tianzhicongyun");
            var host = OnField(game, Probe("T_np69_host", new[] { "人类" }, defense: 4), 1, areas[0]);
            var sword = InHand(game, tmpl, 1);
            game.PlayerManager.GrantTemporaryMana(1, 10);
            Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, tmpl),
                "前置：忠诚足够（否则「打不出」会是忠诚不足，不是结附失败）");
            Assert.IsTrue(game.TurnManager.PlayCard(1, sword.UID, areas[0], host.UID),
                "前置：能结附到人类角色上");
            SettleAll(game);

            Assert.AreEqual(1, IconCountRule.CountOnCard(host, "黑刀"), "前置：授予已生效");
            Assert.IsTrue(host.HasKeyword("声望"), "前置：声望已授予");

            game.ZoneManager.MoveToGraveyard(sword, 1);

            Assert.AreEqual(0, IconCountRule.CountOnCard(host, "黑刀"), "★本卡离场 ⇒ ［黑刀］撤销");
            Assert.AreEqual(0, IconCountRule.CountOnCard(host, "黑星"), "★［黑星］撤销");
            Assert.IsFalse(host.HasKeyword("声望"), "★声望也随之失去");
        }

        private static int CountSisters(GameInitializer game, string area, int pid)
        {
            int n = 0;
            foreach (var c in game.ZoneManager.GetZoneCards(CardZone.AreaZone, pid))
                if (c != null && c.ZoneDetailId == area && c.PlayerTemplate?.CardName == "诡异三姐妹") n++;
            return n;
        }
    }
}
