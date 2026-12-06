using System.Collections.Generic;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【裁定批次·2026-11-19】A13／A14／A2／NP71／A1／A3 六条裁定的落地守门。
    ///
    /// <para>与 NP68／NP70 同性质：**原语边界**测试（直调 `ResolveEffect`、直接驱动 `TriggerRegistry`），
    /// 不是门禁要的"真实卡生产路径"；门禁接入仍归 NP69。</para>
    ///
    /// <para>每条裁定都成对写：一条证明新行为成立、一条证明"不该发生的没发生"。
    /// 标 ★ 的位置是注入缺陷后会转红的断言（逐条实跑结果见工单 NP69／本批变更说明）。</para>
    ///
    /// <para>⚠ 本类里"离场"两条用例走**真实发点**：把 `ZoneManager` 的 `TriggerEmitPoints` 换成本套件
    /// 自己的一对（`GameEventBus` ＋ `TriggerRegistry`），于是 `MoveToGraveyard`/`SetCovert` 的广播
    /// 从头跑到尾——而不是直接 `HandleEvent` 假装事件发生过（那样删掉发点也不会红）。</para>
    /// </summary>
    public class CqRulings20261119Tests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261119 };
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

        private static PlayerCardData Probe(string uid, int defense = 3, int cost = 2)
            => new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost, CategoryFlag = CardCategory.Character,
                Strength = 0, Defense = defense,
                Colors = new Array<CardColor> { CardColor.Brown },
                SubCategories = new Array<string>(),
                _effectsInjected = true,
            };

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId, string area)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, area, playerId);
            EffectEngine.Instance.RegisterPersistent(card);
            return card;
        }

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList) if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        /// <summary>
        /// 把 `ZoneManager` 的**发点**接到本套件自己的收集器上（不接 `TurnManager` 的排序窗口）：
        /// 收集到的触发只堆进 <paramref name="collected"/>，由用例断言条数。
        /// 这样"发点被删/被复制成两份"这类缺陷会被看见，而不是靠直接 `HandleEvent` 假装。
        /// </summary>
        private static void BindEmit(GameInitializer game, IEnumerable<CardInstance> scan,
            List<StackEffectInstance> collected)
        {
            var bus = new GameEventBus();
            var reg = new TriggerRegistry(bus)
            {
                EffectEngineRef = game.EffectEngine,
                GetAllInstances = () => new List<CardInstance>(scan),
            };
            reg.RunTriggerPhase = list => { if (list != null) collected.AddRange(list); };
            game.ZoneManager.SetTriggerEmitPoints(new TriggerEmitPoints(bus) { EffectEngineRef = game.EffectEngine });
        }

        /// <summary>「当一张卡离场时」的旁观者探针：唯一一条 `OnCardLeft`，无目标、非强制。</summary>
        private static PlayerCardData LeaveWatcherProbe(string uid)
        {
            var tmpl = Probe(uid);
            tmpl.EffectDataList.Add(new EffectData
            {
                EffectId = "T_left_once",
                Timing = EffectTiming.OnCardLeft,
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "离场记录", "1", "自身" },
                    },
                },
                Duration = "瞬时",
            });
            tmpl._effectsInjected = true;
            return tmpl;
        }

        // ==================== A14：能力图标标志＝+1 该图标 ====================

        /// <summary>
        /// ★A14 核心：［黑刀］**标志**给 战斗 +1，且 `CountOnCard` 把它算进"图标数量"。
        /// 注入缺陷（`CountOnCard` 去掉 `IconMarkCount`，或 `RebuildAttributeFields` 去掉图标标志）⇒ 红。
        /// </summary>
        public void TestA14_黑刀标志计入属性与图标数()
        {
            var game = NewGame();
            var tmpl = LoadCq("CQ021_sheshengrengongtailang");
            var card = OnField(game, tmpl, 1, Areas(game)[0]);
            int strBefore = card.CurrentStrength;
            int iconBefore = IconCountRule.CountOnCard(card, "黑刀,白刀");

            game.CardManager.AddCounter(card, "黑刀", 1);

            Assert.AreEqual(strBefore + 1, card.CurrentStrength, "★［黑刀］标志＝+1 战斗能力图标 ⇒ 战斗 +1");
            Assert.AreEqual(iconBefore + 1, IconCountRule.CountOnCard(card, "黑刀,白刀"),
                "★「图标数量之和」必须看得见标志（否则 CQ021 ③④ 脱节）");
            Assert.IsTrue(card.HasIcon("黑刀"), "标志也让它「具有［黑刀］图标」");
        }

        /// <summary>★标志**不进印刷口径**：XG048「能力栏内印刷的」不能被标志污染。</summary>
        public void TestA14_图标标志不算印刷图标()
        {
            var game = NewGame();
            var tmpl = LoadCq("CQ021_sheshengrengongtailang");
            var card = OnField(game, tmpl, 1, Areas(game)[0]);
            int printedBefore = IconCountRule.CountPrintedOnCard(card, "黑刀,白刀");

            game.CardManager.AddCounter(card, "黑刀", 2);

            Assert.AreEqual(printedBefore, IconCountRule.CountPrintedOnCard(card, "黑刀,白刀"),
                "★「印刷的」只数卡面，标志不算（注入：把标志加进 CountPrintedOnCard ⇒ 红）");
        }

        /// <summary>★移除/搬走标志 ⇒ 属性与图标数一起回落（同一本账，不残留）。</summary>
        public void TestA14_移除标志回落()
        {
            var game = NewGame();
            var tmpl = LoadCq("CQ021_sheshengrengongtailang");
            var card = OnField(game, tmpl, 1, Areas(game)[0]);
            int strBase = card.CurrentStrength;

            game.CardManager.AddCounter(card, "黑刀", 2);
            Assert.AreEqual(strBase + 2, card.CurrentStrength, "前置：两个标志＝+2");
            card.RemoveCounter("黑刀", 2);

            Assert.AreEqual(strBase, card.CurrentStrength, "★移除标志后战斗必须回落（注入：不重算 ⇒ 红）");
            Assert.IsFalse(card.HasIcon("黑刀"), "标志清零后不再具有该图标");
        }

        /// <summary>六个图标各自折算到哪条属性——**读侧**口径表（对抗/卡面实际读的那几个字段）。</summary>
        private static int ReadAttr(CardInstance card, string attr) => attr switch
        {
            "调查" => card.CurrentInvestigation,
            "战斗" => card.CurrentStrength,
            "势力" => card.CurrentPower,
            "先手调查" => card.FirstStrikeInvestigationTotal,
            "先手战斗" => card.FirstStrikeStrengthTotal,
            "先手势力" => card.FirstStrikePowerTotal,
            _ => int.MinValue,
        };

        /// <summary>实例上的"先手"字段（卡面投影/UI 读它们，与 `*Total` 是两条口径）。无对应字段 ⇒ -1。</summary>
        private static int ReadFirstStrikeField(CardInstance card, string attr) => attr switch
        {
            "先手调查" => card.CurrentFirstStrikeInvestigation,
            "先手战斗" => card.CurrentFirstStrikeStrength,
            _ => -1,   // 先手势力没有实例字段（模板＋账本＋标志直接在 `FirstStrikePowerTotal` 汇合）
        };

        /// <summary>
        /// ★映射唯一真源：`CardInstance` 里的图标→属性表必须与 `EffectEngine.IconToAttribute` 逐条一致，
        /// 且每个标志**恰好 +1**（不是 +2/+3）。
        ///
        /// 注入缺陷会各自转红：把 `IconMarkToAttribute` 的某一项写错（如 白星→势力）⇒ 对应属性不动而跑到别处；
        /// 在 `RebuildAttributeFields` 里重复加（先手战斗曾同时在"赋值行"和"叠加行"各加一次）⇒ 读到 +2。
        /// </summary>
        public void TestA14_图标映射与引擎一致且各加一()
        {
            foreach (var icon in new[] { "黑刀", "黑眼", "黑星", "白眼", "白刀", "白星" })
            {
                string attr = EffectEngine.IconToAttribute(icon);
                Assert.IsNotNull(attr, $"引擎未登记图标 {icon}");

                var game = NewGame();
                var card = OnField(game, Probe("T_a14_map_" + icon), 1, Areas(game)[0]);
                int before = ReadAttr(card, attr);
                int fieldBefore = ReadFirstStrikeField(card, attr);
                Assert.IsTrue(before >= 0, $"{icon}→{attr} 不在本用例的读数表里（新增属性要同时补 `ReadAttr`）");

                game.CardManager.AddCounter(card, icon, 1);
                Assert.AreEqual(before + 1, ReadAttr(card, attr),
                    $"★一个［{icon}］标志必须使「{attr}」恰好 +1（当前 {before}→{ReadAttr(card, attr)}）");
                if (fieldBefore >= 0)
                    Assert.AreEqual(fieldBefore + 1, ReadFirstStrikeField(card, attr),
                        $"★实例字段「{attr}」也必须恰好 +1（曾双算：赋值行与叠加行各加一次 ⇒ +2）");
                Assert.AreEqual(1, card.IconMarkCount(icon), $"{icon} 标志应记为 1 个");

                // 其余 5 条属性不得被这个标志带动（防"写错映射但两条基数恰好相等"混过去）
                foreach (var other in new[] { "调查", "战斗", "势力", "先手调查", "先手战斗", "先手势力" })
                {
                    if (other == attr) continue;
                    Assert.AreEqual(0, ReadAttr(card, other), $"［{icon}］标志不应影响「{other}」");
                }
            }
        }

        // ==================== A2 ＋ A14：CQ021 死亡触发 ====================

        /// <summary>
        /// ★死亡瞬间：X＝印刷［白刀］＋［黑刀］＋**死亡时残留的标志**，按快照读（进墓地会清空计数器）。
        /// 注入缺陷（`ValueExpr` 去掉 `:死亡快照`）⇒ 标志部分丢失 ⇒ X 变小 ⇒ 红。
        /// </summary>
        [Scenario("SCN-CQ021-4-DRAW-X-AT-DEATH")]
        public void TestA2_CQ021死亡按快照抓X()
        {
            var game = NewGame();
            var tmpl = LoadCq("CQ021_sheshengrengongtailang");
            var card = OnField(game, tmpl, 1, Areas(game)[0]);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            CouncilMarks.Add(council, game.CardManager, CouncilMarks.Secret, 1);

            int printed = IconCountRule.CountPrintedOnCard(card, "黑刀,白刀");
            game.CardManager.AddCounter(card, "黑刀", 2);
            int expected = printed + 2;

            card.IsDying = true;
            card.SnapshotCountersAtDeath();
            game.ZoneManager.MoveToGraveyard(card, 1);
            int handBefore = game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;

            var e = Find(tmpl, "CQ021_4_DeathDrawByIconCount");
            Assert.IsNotNull(e, "CQ021④ 死亡触发必须已落地（A2 裁定）");
            game.EffectEngine.ResolveEffect(e, card, null, Areas(game)[0]);

            Assert.AreEqual(handBefore + expected, game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count,
                $"★X 应＝印刷 {printed} ＋ 标志 2 ＝ {expected}（按死亡快照读）");
            Assert.IsTrue(expected > 0, "前置：X 必须大于 0，否则本用例证明不了抓牌");
        }

        /// <summary>秘社没有【隐秘】⇒ 整条不发动（条件在结算时复检）。</summary>
        [Scenario("SCN-CQ021-4-NO-SECRET-NO-DRAW")]
        public void TestA2_CQ021无隐秘不抓()
        {
            var game = NewGame();
            var tmpl = LoadCq("CQ021_sheshengrengongtailang");
            var card = OnField(game, tmpl, 1, Areas(game)[0]);
            game.CardManager.AddCounter(card, "黑刀", 1);
            card.IsDying = true;
            card.SnapshotCountersAtDeath();
            game.ZoneManager.MoveToGraveyard(card, 1);
            int handBefore = game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;

            var e = Find(tmpl, "CQ021_4_DeathDrawByIconCount");
            game.EffectEngine.ResolveEffect(e, card, null, Areas(game)[0]);

            Assert.AreEqual(handBefore, game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count,
                "★「若本方秘社上有【隐秘】」不成立 ⇒ 不抓（注入：删条件 ⇒ 红）");
        }

        // ==================== A13：离场含死亡 ＋ 翻面为背面 ====================

        /// <summary>
        /// ★A13：死亡也算离场 ⇒ `MoveToGraveyard` 广播 `OnCardLeft`，且**恰好一次**。
        /// 注入缺陷：删掉 `MoveToGraveyard` 里那条广播 ⇒ 0（红）；又挂一条 `OnCardDied` 副本 ⇒ 2（红）。
        /// </summary>
        public void TestA13_死亡广播离场()
        {
            var game = NewGame();
            var watcher = OnField(game, LeaveWatcherProbe("T_a13_w"), 1, Areas(game)[0]);
            var victim = OnField(game, Probe("T_a13_die"), 2, Areas(game)[0]);

            var collected = new List<StackEffectInstance>();
            BindEmit(game, new[] { watcher, victim }, collected);

            game.ZoneManager.MoveToGraveyard(victim, 2);

            Assert.AreEqual(1, collected.Count,
                "★死亡＝离场，且只广播一次（0＝发点缺失；2＝又挂了 OnCardDied 副本，会抓两张/回手两次）");
            Assert.AreEqual(watcher, collected[0].Source, "触发应来自留场的旁观者");
            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone, "前置：卡确实进了墓地");
        }

        /// <summary>
        /// ★A13：**场上**角色正面→背面也广播离场；**手牌**里翻面不广播。
        /// 注入缺陷（`SetCovert` 不调钩子 ⇒ 前者 0；钩子不判区域 ⇒ 后者 1）⇒ 红。
        /// </summary>
        public void TestA13_翻面为背面算离场()
        {
            var game = NewGame();
            var watcher = OnField(game, LeaveWatcherProbe("T_a13_w2"), 1, Areas(game)[0]);
            var onField = OnField(game, Probe("T_a13_flip_field"), 2, Areas(game)[0]);

            var collected = new List<StackEffectInstance>();
            BindEmit(game, new[] { watcher, onField }, collected);

            onField.SetCovert(true);
            Assert.IsTrue(onField.IsCovert, "前置：确实翻成背面");
            Assert.AreEqual(1, collected.Count, "★场上正面→背面＝离场，广播一次");

            // 手牌里翻面不是离场（卡文/裁定只看"从争夺区前往非争夺区"与"场上翻背"）
            collected.Clear();
            var inHand = game.CardManager.CreateCardInstance(Probe("T_a13_flip_hand"), 1);
            game.ZoneManager.MoveToHand(inHand, 1);
            collected.Clear();                       // MoveToHand 自身的离场广播（若有）不算本例
            inHand.SetCovert(true);
            Assert.IsTrue(inHand.IsCovert, "前置：手牌也可以翻成背面");
            Assert.AreEqual(0, collected.Count, "★手牌翻面不得算作离场");
        }

        // ==================== NP71：同名共享 ====================

        private static PlayerCardData SameNameProbe(string name)
        {
            var tmpl = Probe("T_np71_" + name, cost: 1);
            tmpl.CardName = name;
            tmpl.EffectDataList.Add(new EffectData
            {
                EffectId = "T_np71_Once",
                Timing = EffectTiming.Continuous,       // 只为能被 ResolveEffect 直调
                Forced = false,
                SameNameOncePerTurn = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { "时间标志", "1", "自身" },
                    },
                },
                Duration = "瞬时",
            });
            tmpl._effectsInjected = true;
            return tmpl;
        }

        /// <summary>
        /// ★NP71：三张**同名**角色各触发一次，但**效果只生效一次**（按卡名去重）。
        /// 注入缺陷（去掉 `SameNameOncePerTurn` 分支）⇒ 三张各放一个标志 ⇒ 红。
        /// </summary>
        public void TestNP71_同名同效果只生效一次()
        {
            var game = NewGame();
            var tmpl = SameNameProbe("测试同名");
            var a = OnField(game, tmpl, 1, Areas(game)[0]);
            var b = OnField(game, tmpl, 1, Areas(game)[0]);
            var c = OnField(game, tmpl, 1, Areas(game)[1]);
            var e = Find(tmpl, "T_np71_Once");

            game.EffectEngine.ResolveEffect(e, a, null, Areas(game)[0]);
            game.EffectEngine.ResolveEffect(e, b, null, Areas(game)[0]);
            game.EffectEngine.ResolveEffect(e, c, null, Areas(game)[1]);

            int total = a.IconMarkCount("时间标志") + b.IconMarkCount("时间标志") + c.IconMarkCount("时间标志");
            Assert.AreEqual(1, total, "★同名角色发动一样的效果，每回合只生效一次（三张也只放一个标志）");
        }

        /// <summary>不同卡名 ⇒ 各自生效（"同名"才共享）。</summary>
        public void TestNP71_不同卡名各自生效()
        {
            var game = NewGame();
            var t1 = SameNameProbe("测试甲");
            var t2 = SameNameProbe("测试乙");
            var a = OnField(game, t1, 1, Areas(game)[0]);
            var b = OnField(game, t2, 1, Areas(game)[0]);

            game.EffectEngine.ResolveEffect(Find(t1, "T_np71_Once"), a, null, Areas(game)[0]);
            game.EffectEngine.ResolveEffect(Find(t2, "T_np71_Once"), b, null, Areas(game)[0]);

            Assert.AreEqual(2, a.IconMarkCount("时间标志") + b.IconMarkCount("时间标志"),
                "★不同卡名各生效一次＝两次落地（注入：去重键里去掉卡名 ⇒ 只剩一个 ⇒ 红）");
        }

        // ==================== A1：CQ039 计分区 ====================

        /// <summary>
        /// ★A1：「计分区域的**本地区**仅指本卡」。
        /// 先证明光环本身有效（同在争夺区 ⇒ 工程师拿得到［白眼］［黑星］），再把超元域移进计分区
        /// ⇒ 争夺区的工程师**拿不到**。两段合起来才说明"红线成立"，避免"因为光环根本没生效"混过去。
        /// </summary>
        public void TestA1_CQ039计分区本地区只指本卡()
        {
            var game = NewGame();
            var areas = Areas(game);
            var engineerTmpl = Probe("T_a1_engineer");
            engineerTmpl.SubCategories = new Array<string> { "工程师" };
            var engineer = OnField(game, engineerTmpl, 1, areas[0]);

            var cq = game.CardManager.CreateCardInstance(LoadCq("CQ039_chaoyuanyu"), 1);
            game.ZoneManager.MoveToArea(cq, areas[0], 1);
            game.EffectEngine.RegisterPersistent(cq);
            game.EffectEngine.ReevaluateAuras(1);

            Assert.IsTrue(engineer.HasIcon("白眼"), "前置：同在争夺区时光环有效（否则本例证明不了红线）");
            Assert.IsTrue(engineer.HasIcon("黑星"), "前置：［黑星］同样生效");

            game.ZoneManager.MoveToScore(cq, 1);
            game.EffectEngine.ReevaluateAuras(1);

            Assert.IsFalse(engineer.HasIcon("白眼"),
                "★计分区时「本地区」只指本卡 ⇒ 争夺区的工程师拿不到［白眼］");
            Assert.IsFalse(engineer.HasIcon("黑星"), "★同上：［黑星］也不给");
        }

        /// <summary>A1：CQ039 **可以被建立为资产**（FAQ 明写；当前无【非资产】⇒ 基础行动放行）。</summary>
        public void TestA1_CQ039可建立资产()
        {
            var game = NewGame();
            var tmpl = LoadCq("CQ039_chaoyuanyu");
            var card = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToHand(card, 1);

            bool hasNonAsset = false;
            if (tmpl.EffectDataList != null)
                foreach (var e in tmpl.EffectDataList)
                    if (e?.EffectId != null && e.EffectId.EndsWith("_NonAsset", System.StringComparison.Ordinal))
                        hasNonAsset = true;
            Assert.IsFalse(hasNonAsset, "★CQ039 不得声明【非资产】（A1 裁定：这张卡允许被建立为资产）");

            bool ok = game.TurnManager.EstablishAsset(1, card.UID);

            Assert.IsTrue(ok, "★A1 裁定：这张卡允许被建立为资产");
            Assert.AreEqual(CardZone.AssetZone, card.CurrentZone, "进资产区");
        }

        // ==================== A3：CQ004 前置 ====================

        [Scenario("SCN-CQ004-ADVANCE-ELIGIBLE")]
        public void TestA3_CQ004前置数据()
        {
            var tmpl = LoadCq("CQ004_jihuazhujiebowuxue");
            Assert.IsNotNull(tmpl, "CQ004 数据必须存在");
            Assert.IsTrue(tmpl.SecretPlan, "【隐秘】秘密计划（卡数据字段）");
            Assert.IsTrue(tmpl.SecretPlanNeedsCovertMark, "秘密打出需要本方秘社【隐秘】");
            Assert.IsTrue(tmpl.CanAdvance, "可推进");
            Assert.IsNotNull(tmpl.TargetRules, "结附落点必须声明");
            Assert.AreEqual(TargetKind.Council, tmpl.TargetRules[0].Kind, "结附于秘社");
            Assert.IsTrue(tmpl.TargetRules[0].Restrictions.Contains(TargetRestriction.Friendly),
                "「**本方**秘社」");
            bool nonAsset = false;
            foreach (var e in tmpl.EffectDataList)
                if (e?.EffectId == "CQ004_1_NonAsset") nonAsset = true;
            Assert.IsTrue(nonAsset, "非资产必须声明");

            // ★④ 已于 NP25 落地为**三条互斥档位**（推进1／3／5，各自 `AdvanceInRange` 圈档），
            //   断言换成"三档都在 ＋ 不再有任何单条空壳"。旧 ID `CQ004_4_SacrificeByAdvance` 是
            //   「一个效果装两种目标大类」时代的占位，**不许复活**（复活＝回到被否掉的写法）。
            Assert.IsNull(Find(tmpl, "CQ004_4_SacrificeByAdvance"),
                "★旧的单条 ④ 写法（角色＋附属两种大类塞一个效果）已作废，不得复活");
            int tiers = 0;
            foreach (var e in tmpl.EffectDataList)
                if (e?.EffectId != null && e.EffectId.StartsWith("CQ004_4_Tier", System.StringComparison.Ordinal)) tiers++;
            Assert.AreEqual(3, tiers, "④ 必须是三条互斥档位（推进1／3／5）");
        }
    }
}
