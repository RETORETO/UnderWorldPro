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
    /// 【NP67·2026-11-18】CQ018 任秋雨 ＋ CQ038 天之丛云 ＋ 新字段 `EventCardHasCounter`。
    ///
    /// 本批两处判据（细节见工单 NP67）：
    ///  ① **「事件卡身上有某标志」此前没有任何表达通道**：`EventCardFilter` 走 `DeckSearchFilter`，
    ///     那张语法的字段表里没有"标志"维度；写进 `Condition` 会在结算时按"玩家选定的目标"重判。
    ///     新增 `EffectData.EventCardHasCounter`，判定收口 `TriggerRegistry.HasCounterForGate`
    ///     （死亡走 `HadCounterAtDeath` 快照、非死亡离场读实时 `Counters`——两者不可互换，理由见该方法注释）。
    ///  ② **「离场」按工程口径覆盖非死亡离场与死亡两条**（规则书 §8.5 把两者分成两个事件，
    ///     但卡面语义要把宿主死亡也算进去，否则 CQ038 的主体功能失效）。两条时机各一条效果，
    ///     死亡**不**广播 `OnCardLeft` ⇒ 不会重复触发。
    ///
    /// 反向验证（逐条实测转红后恢复，结果见工单 §8）：
    ///  ① 去掉 `EventCardHasCounter` ⇒ 「有标志才抓」两条红；
    ///  ② `EventCardRelation` 置空 ⇒ 「本方不抓」红；
    ///  ③ CQ038 去掉 `EventCardIsAttachHost` ⇒ 「非宿主不触发」红；
    ///  ④ CQ018 哨兵谓词写成 `秘社为` ⇒ 谓词用例红；
    ///  ⑤ CQ018② 去掉 `KindAlt=Covert` ⇒ 「暗藏者也中招」红；
    ///  ⑥ CQ038④ 去掉 `RequirePredicate` ⇒ 「无隐秘不抓牌」红。
    /// </summary>
    public class Np67Tests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";
        private const string CouncilDir = "res://Cards/Data/CouncilCards/JC/";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261128 };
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
            MagicDomain[] domains = null)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost, CategoryFlag = cat,
                Strength = 0, Defense = defense,
                Colors = new Array<CardColor> { color },
                MagicDomains = new Array<MagicDomain>(),
                SubCategories = new Array<string>(),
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

        /// <summary>某时机有几条效果（A13 用它守"死亡侧不得再挂第二条副本"）。</summary>
        private static int CountTiming(PlayerCardData tmpl, EffectTiming timing)
        {
            int n = 0;
            if (tmpl?.EffectDataList == null) return 0;
            foreach (var e in tmpl.EffectDataList) if (e != null && e.Timing == timing) n++;
            return n;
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

        /// <summary>往资产区放一张指定颜色／领域的卡（忠诚是**从资产区现算**的）。</summary>
        private static void Asset(GameInitializer game, string uid, int playerId,
            CardColor color = CardColor.Brown, MagicDomain[] domains = null)
            => game.ZoneManager.MoveToAsset(
                game.CardManager.CreateCardInstance(Probe(uid, color: color, domains: domains), playerId), playerId);

        private static void PutCouncils(GameInitializer game, string council = "MSJC015_yinshi")
        {
            var data = Godot.ResourceLoader.Load<CouncilCardData>(CouncilDir + council + ".tres");
            for (int pid = 1; pid <= 2; pid++)
            {
                game.ZoneManager.ClearCouncilZone(pid);
                game.ZoneManager.MoveToCouncil(game.CardManager.CreateCardInstance(data, pid), pid);
            }
        }

        private static int HandCount(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.Hand, pid)?.Count ?? 0;

        private static int Counter(CardInstance card, string marker)
            => card?.Counters != null && card.Counters.TryGetValue(marker, out int n) ? n : 0;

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

        private sealed class RecordingBus
        {
            public readonly List<(GameEvent Evt, TriggerContext Ctx)> Events = new List<(GameEvent, TriggerContext)>();
            public GameEventBus Bus { get; }
            public RecordingBus()
            {
                Bus = new GameEventBus();
                Bus.SetDispatch((e, c) => Events.Add((e, c)));
            }
        }

        /// <summary>只做收集、不入栈的注册表（借 `Np40MarkerCopyTests` 的做法）。</summary>
        private static TriggerRegistry Collector(GameInitializer game, IEnumerable<CardInstance> scan,
            List<StackEffectInstance> collected)
        {
            var reg = new TriggerRegistry(new GameEventBus())
            {
                EffectEngineRef = game.EffectEngine,
                GetAllInstances = () => new List<CardInstance>(scan),
            };
            reg.RunTriggerPhase = list => { if (list != null) collected.AddRange(list); };
            return reg;
        }

        // ==================== 形态 ====================

        public void TestNp67_CQ018形态()
        {
            var tmpl = LoadCq("CQ018_renqiuyu");

            var gate = Find(tmpl, "CQ018_1_LockMarkerIfSentinel");
            Assert.IsNotNull(gate, "CQ018-2（隐秘对抗后放锁定标志）必须已落地");
            Assert.AreEqual(EffectTiming.OnSecretDuelEnded, gate.Timing, "时机＝隐秘对抗结束（含平手）");
            Assert.AreEqual("秘社是", gate.Condition?.Predicate, "★「秘社为哨兵」比的是**秘社卡名**");
            Assert.AreEqual("哨兵", gate.Condition?.Param, "参数＝哨兵");
            Assert.IsFalse(gate.Forced, "卡文写「你可以」⇒ 可选");
            Assert.AreEqual(TargetKind.Covert, gate.Target?.KindAlt, "★「角色**或**暗藏者」");

            var enter = Find(tmpl, "CQ018_2_LockMarkerAllEnemyLocal");
            Assert.IsNotNull(enter, "CQ018-3（进场全体放标志）必须已落地");
            Assert.AreEqual(EffectTiming.EnterTrigger, enter.Timing, "时机＝进场触发");
            Assert.AreEqual(MassMode.AllInArea, enter.Target?.MassMode, "★「所有」＝群体动作，不是逐个指定");
            Assert.AreEqual(TargetKind.Covert, enter.Target?.KindAlt, "★暗藏者也要中招");
            Assert.IsTrue(enter.Target?.Restrictions != null
                          && enter.Target.Restrictions.Contains(TargetRestriction.Enemy), "只针对敌方");
            Assert.IsFalse(enter.Forced, "起头是「进场触发：」不是「进场强制触发：」⇒ 可选（§8.3.3）");

            var leave = Find(tmpl, "CQ018_3_DrawOnLockedEnemyLeave");
            Assert.IsNotNull(leave, "CQ018④⑤ 的非死亡离场侧必须已落地");
            Assert.AreEqual(EffectTiming.OnCardLeft, leave.Timing, "时机＝离场");
            Assert.AreEqual("锁定标志", leave.EventCardHasCounter, "★「其上有锁定标志」走新字段");
            Assert.AreEqual("敌方", leave.EventCardRelation, "「敌方角色或暗藏者」");

            // 【A13·2026-11-19 用户裁定】"任意形式从争夺区前往非争夺区都算离场" ⇒ 死亡从 `OnCardLeft` 广播，
            // 因此**不再**挂第二条 `OnCardDied`（挂了两条会在同一次死亡上各触发一次）。
            Assert.IsNull(Find(tmpl, "CQ018_4_DrawOnLockedEnemyDie"),
                "★A13 裁定后死亡走 OnCardLeft，不得再挂 OnCardDied 副本（会双触发）");
            Assert.AreEqual(1, CountTiming(tmpl, EffectTiming.OnCardLeft), "离场时机只应有一条");
        }

        [Scenario("SCN-CQ038-NONASSET")]
        public void TestNp67_CQ038形态()
        {
            var tmpl = LoadCq("CQ038_tianzhicongyun");

            var na = Find(tmpl, "CQ038_1_NonAsset");
            Assert.IsNotNull(na, "CQ038① 非资产必须已落地");

            Assert.IsNotNull(tmpl.TargetRules, "CQ038② 结附目标必须已声明");
            Assert.AreEqual(1, tmpl.TargetRules.Count, "★单条规则（多条 TargetRule 是 OR）");
            var rule = tmpl.TargetRules[0];
            Assert.AreEqual(TargetKind.Character, rule.Kind, "结附于角色");
            Assert.IsTrue(rule.Restrictions != null && rule.Restrictions.Contains(TargetRestriction.CurrentSubCategory),
                "★读实例当前子类别");
            Assert.AreEqual("人类", rule.Param, "子类别＝人类");
            Assert.IsFalse(rule.Restrictions != null && rule.Restrictions.Contains(TargetRestriction.Friendly),
                "★卡文没有「本方」二字——不要照抄 CQ023 断钢剑（那张写的是「本方人类角色」）");

            var grant = Find(tmpl, "CQ038_2_GrantToHost");
            Assert.IsNotNull(grant, "CQ038③ 授予宿主必须已落地");
            Assert.IsTrue(grant.GrantToHost, "授予落在结附的角色上");
            Assert.AreEqual(5, grant.ContinuousGrants?.Count ?? 0, "双图标＋双属性＋声望");
            bool hasRenown = false;
            foreach (var g in grant.ContinuousGrants)
                if (g.Kind == "Keyword" && g.Value == "声望") hasRenown = true;
            Assert.IsTrue(hasRenown, "★授予「声望」（运行期授予会由 RuntimeTriggerTemplates 合成触发形态）");

            var leave = Find(tmpl, "CQ038_3_BounceOnHostLeave");
            Assert.IsNotNull(leave, "CQ038④ 离场侧必须已落地");
            // 【A13·2026-11-19】死亡也走 `OnCardLeft` ⇒ 只留一条；旧 `CQ038_4` 已删除，不得复活。
            Assert.IsNull(Find(tmpl, "CQ038_4_BounceOnHostDie"),
                "★A13 裁定后不得再挂 OnCardDied 副本（宿主死亡会回手两次）");
            foreach (var e in new[] { leave })
            {
                Assert.IsTrue(e.EventCardIsAttachHost, "★事件卡须是本卡的结附宿主");
                Assert.AreEqual(ZoneScope.AttachTarget, e.Scope, "附属在结附状态下生效");
                Assert.AreEqual(2, e.Actions?.Count ?? 0, "回手 ＋ 抓牌两步");
                Assert.AreEqual(ActionVerb.MoveToZone, e.Actions[0].Verb, "第一步＝移回手牌");
                Assert.AreEqual("自身", e.Actions[0].Args[0], "对象＝本卡自己");
                Assert.AreEqual("手牌", e.Actions[0].Args[1], "去向＝手牌");
                Assert.AreEqual("CouncilMarkAtLeast|隐秘,1", e.Actions[1].RequirePredicate,
                    "★抓牌那一步受「若本方秘社上有【隐秘】」约束");
            }
        }

        // ==================== CQ018 · 进场全体放标志 ====================

        /// <summary>
        /// 走进场触发：本地区所有**敌方**角色与暗藏者各一个锁定标志；
        /// 本方角色不中招、别的地区的敌方不中招。真实打出路径（付费 → 进场 → 触发 → 结算）。
        /// </summary>
        [Scenario("SCN-CQ018-2-ALL-ENEMY-IN-AREA")]
        public void TestNp67_CQ018_进场对全体敌方放标志()
        {
            var game = NewGame();
            var areas = Areas(game);
            PutCouncils(game);
            for (int i = 0; i < 3; i++) Asset(game, $"T_np67_loy{i}", 1, CardColor.Gray);   // 灰忠诚 3

            var tmpl = LoadCq("CQ018_renqiuyu");
            Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, tmpl), "前置：灰忠诚足够");

            var enemyA = OnField(game, Probe("T_np67_e1"), 2, areas[0]);
            var enemyB = OnField(game, Probe("T_np67_e2"), 2, areas[0]);
            var covert = OnField(game, Probe("T_np67_cov"), 2, areas[0]);
            covert.SetCovert(true);
            var ally = OnField(game, Probe("T_np67_ally"), 1, areas[0]);
            var farEnemy = OnField(game, Probe("T_np67_far"), 2, areas[1]);

            var me = InHand(game, tmpl, 1);
            game.PlayerManager.GrantTemporaryMana(1, 6);
            Assert.IsTrue(game.TurnManager.PlayCard(1, me.UID, areas[0]), "前置：能打出（费用 4＋灰忠诚 3）");
            SettleAll(game);

            Assert.AreEqual(1, Counter(enemyA, "锁定标志"), "★本地区敌方角色各 1 个");
            Assert.AreEqual(1, Counter(enemyB, "锁定标志"), "★本地区敌方角色各 1 个");
            Assert.AreEqual(1, Counter(covert, "锁定标志"), "★暗藏者也中招（KindAlt=Covert）");
            Assert.AreEqual(0, Counter(ally, "锁定标志"), "本方角色不中招");
            Assert.AreEqual(0, Counter(farEnemy, "锁定标志"), "别地区的敌方不中招（「本地区」）");
        }

        // ==================== CQ018 · 哨兵谓词 ====================

        /// <summary>
        /// 「若本方秘社为哨兵」比的是**秘社卡名**：哨兵（MSJC014）成立、别的秘社不成立。
        /// ★判据从**卡数据**里取（不是用例里另写一份 "秘社是"）：
        /// 把卡上谓词写成 `秘社为`／`秘社组织` 会去比**组织名**，第一条断言即红。
        /// </summary>
        [Scenario("SCN-CQ018-1-SENTINEL-COUNCIL-ONLY")]
        public void TestNp67_CQ018_哨兵谓词比卡名()
        {
            var game = NewGame();
            var tmpl = LoadCq("CQ018_renqiuyu");
            var gate = Find(tmpl, "CQ018_1_LockMarkerIfSentinel");
            Assert.IsNotNull(gate, "前置：CQ018-2 已落地");

            PutCouncils(game, "MSJC014_shaobing");      // 哨兵
            var src = OnField(game, Probe("T_np67_src"), 1, Areas(game)[0]);
            Assert.IsTrue(
                game.EffectEngine.EvaluateCondition(gate.Condition.Predicate, src, null, src, 1, null, gate.Condition.Param),
                "★卡上声明的谓词必须让「秘社＝哨兵」成立（写成 `秘社为` 会去比组织名 ⇒ 本断言红）");

            PutCouncils(game, "MSJC015_yinshi");        // 换成隐士
            Assert.IsFalse(
                game.EffectEngine.EvaluateCondition(gate.Condition.Predicate, src, null, src, 1, null, gate.Condition.Param),
                "★秘社不是哨兵 ⇒ 条件不成立");
        }

        // ==================== CQ018 · 事件卡标志门禁 ====================

        /// <summary>
        /// 非死亡离场：只有当**敌方**且**其上有锁定标志**时收集。
        /// ★这条同时钉住三件事：标志门禁存在、敌方关系生效、本方带标志不触发。
        /// </summary>
        [Scenario("SCN-CQ018-3-DRAW-ON-LEAVE")]
        [Scenario("SCN-CQ018-3-NO-MARK-NO-DRAW")]
        public void TestNp67_CQ018_带标志的敌方离场才收()
        {
            var game = NewGame();
            var tmpl = LoadCq("CQ018_renqiuyu");
            var self = OnField(game, tmpl, 1, Areas(game)[0]);
            var enemyWith = OnField(game, Probe("T_np67_ew"), 2, Areas(game)[1]);
            var enemyWithout = OnField(game, Probe("T_np67_en"), 2, Areas(game)[1]);
            var allyWith = OnField(game, Probe("T_np67_aw"), 1, Areas(game)[1]);
            game.CardManager.AddCounter(enemyWith, "锁定标志", 1);
            game.CardManager.AddCounter(allyWith, "锁定标志", 1);

            var collected = new List<StackEffectInstance>();
            var reg = Collector(game, new[] { self }, collected);

            TriggerContext Ctx(CardInstance evt) => new TriggerContext
            {
                SourceCard = evt,
                ContextCard = evt,
                TriggeringPlayerId = evt.ControllerId,
            };

            reg.HandleEvent(GameEvent.OnCardLeft, Ctx(enemyWith));
            Assert.AreEqual(1, collected.Count, "★敌方且带锁定标志 ⇒ 收集到 1 条");

            collected.Clear();
            reg.HandleEvent(GameEvent.OnCardLeft, Ctx(enemyWithout));
            Assert.AreEqual(0, collected.Count, "★没有锁定标志 ⇒ 不收集");

            collected.Clear();
            reg.HandleEvent(GameEvent.OnCardLeft, Ctx(allyWith));
            Assert.AreEqual(0, collected.Count, "★本方带标志 ⇒ 不收集（「敌方」）");
        }

        /// <summary>
        /// 死亡侧：走 `HadCounterAtDeath` 快照。构造方式＝先给标志 → `ResolveDeath` 之前的状态
        /// 由 `CardManager.ResolveDeath` 内部抓快照；本用例直接置 `IsDying` ＋ 快照，模拟广播时点。
        /// </summary>
        [Scenario("SCN-CQ018-3-DRAW-ON-DEATH")]
        public void TestNp67_CQ018_带标志的敌方死亡也收()
        {
            var game = NewGame();
            var tmpl = LoadCq("CQ018_renqiuyu");
            var self = OnField(game, tmpl, 1, Areas(game)[0]);
            var enemy = OnField(game, Probe("T_np67_die"), 2, Areas(game)[1]);
            game.CardManager.AddCounter(enemy, "锁定标志", 1);

            // 模拟死亡广播时点：IsDying 已置、快照已抓、计数器随后被清空（进墓地会清）
            enemy.IsDying = true;
            enemy.SnapshotCountersAtDeath();
            enemy.RemoveCounter("锁定标志", 99);

            var collected = new List<StackEffectInstance>();
            var reg = Collector(game, new[] { self }, collected);
            // 【A13】死亡现在广播 **OnCardLeft**（不再是 OnCardDied）——同一次事件只能收一次。
            reg.HandleEvent(GameEvent.OnCardLeft, new TriggerContext
            {
                SourceCard = enemy,
                ContextCard = enemy,
                TriggeringPlayerId = enemy.ControllerId,
                SourceZoneAtTrigger = CardZone.AreaZone,
                SourceAreaAtTrigger = enemy.ZoneDetailId,
            });

            Assert.AreEqual(1, collected.Count,
                "★必须读**死亡快照**：计数器已被清空，读实时值会漏（这条就是快照口径的守门）");
        }

        /// <summary>抓牌是行为面：直调效果后手牌 +1。</summary>
        public void TestNp67_CQ018_触发抓一张()
        {
            var game = NewGame();
            var tmpl = LoadCq("CQ018_renqiuyu");
            var self = OnField(game, tmpl, 1, Areas(game)[0]);
            int before = HandCount(game, 1);

            var e = Find(tmpl, "CQ018_3_DrawOnLockedEnemyLeave");
            game.EffectEngine.ResolveEffect(e, self, null, Areas(game)[0]);
            Assert.AreEqual(before + 1, HandCount(game, 1), "★「抓一张牌」");
        }

        // ==================== CQ038 · 结附与授予 ====================

        private static (GameInitializer Game, CardInstance Sword, CardInstance Host) SetupAttached()
        {
            var game = NewGame();
            var areas = Areas(game);
            PutCouncils(game);
            Asset(game, "T_np67_divine", 1, CardColor.Brown, new[] { MagicDomain.Divine });   // 神圣领域忠诚 1
            var tmpl = LoadCq("CQ038_tianzhicongyun");
            var host = OnField(game, Probe("T_np67_host", new[] { "人类" }, defense: 4), 1, areas[0]);
            var sword = InHand(game, tmpl, 1);
            game.PlayerManager.GrantTemporaryMana(1, 6);
            Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, tmpl), "前置：神圣领域忠诚 1 足够");
            Assert.IsTrue(game.TurnManager.PlayCard(1, sword.UID, areas[0], host.UID), "前置：能结附到人类角色上");
            SettleAll(game);
            return (game, sword, host);
        }

        [Scenario("SCN-CQ038-2-HOST-GETS-ICONS")]
        public void TestNp67_CQ038_结附并授予宿主()
        {
            var (game, sword, host) = SetupAttached();

            Assert.AreEqual(CardZone.AttachedZone, sword.CurrentZone, "前置：本卡在附属区");
            Assert.IsTrue(ReferenceEquals(host, sword.AttachedTo), "前置：结附于该人类角色");

            Assert.AreEqual(1, IconCountRule.CountOnCard(host, "黑刀"), "★宿主获得［黑刀］");
            Assert.AreEqual(1, IconCountRule.CountOnCard(host, "黑星"), "★宿主获得［黑星］");
            Assert.IsTrue(host.HasKeyword("声望"), "★宿主获得声望");
        }

        // ==================== CQ038 · 宿主离场 / 死亡 ====================

        /// <summary>秘社有【隐秘】⇒ 宿主的对手效果让宿主回手：本卡跟着回手，且抓一张。</summary>
        [Scenario("SCN-CQ038-3-BOUNCE-AND-DRAW")]
        public void TestNp67_CQ038_宿主离场回手并抓牌()
        {
            var (game, sword, host) = SetupAttached();
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            CouncilMarks.Add(council, game.CardManager, CouncilMarks.Secret, 1);
            int before = HandCount(game, 1);

            var e = Find(LoadCq("CQ038_tianzhicongyun"), "CQ038_3_BounceOnHostLeave");
            game.EffectEngine.ResolveEffect(e, sword, null, host.ZoneDetailId);

            Assert.AreEqual(CardZone.Hand, sword.CurrentZone, "★「将天之丛云移回其拥有者手上」");
            Assert.AreEqual(1, sword.OwnerId, "回的是**拥有者**手牌");
            // 手牌 +2 ＝ 本卡自己回手（+1）＋ 抓一张（+1）
            Assert.AreEqual(before + 2, HandCount(game, 1), "★秘社有【隐秘】⇒ 回手之外再抓一张");
        }

        /// <summary>秘社没有【隐秘】⇒ 只回手，**不抓牌**（`RequirePredicate` 只管这一步，不回滚回手）。</summary>
        [Scenario("SCN-CQ038-3-BOUNCE-NO-SECRET")]
        public void TestNp67_CQ038_无隐秘只回手不抓牌()
        {
            var (game, sword, host) = SetupAttached();
            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret), "前置：秘社无【隐秘】");
            int before = HandCount(game, 1);

            var e = Find(LoadCq("CQ038_tianzhicongyun"), "CQ038_3_BounceOnHostLeave");
            game.EffectEngine.ResolveEffect(e, sword, null, host.ZoneDetailId);

            Assert.AreEqual(CardZone.Hand, sword.CurrentZone, "回手照常发生");
            // 手牌 +1 ＝ 只有本卡自己回手，没有抓牌
            Assert.AreEqual(before + 1, HandCount(game, 1), "★没有【隐秘】⇒ 不抓牌");
        }

        /// <summary>宿主死亡：本卡也回手（这是「离场时移回手上」的主体功能，见工单 §3）。</summary>
        public void TestNp67_CQ038_宿主死亡也回手()
        {
            var (game, sword, host) = SetupAttached();
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            CouncilMarks.Add(council, game.CardManager, CouncilMarks.Secret, 1);
            int before = HandCount(game, 1);

            var e = Find(LoadCq("CQ038_tianzhicongyun"), "CQ038_3_BounceOnHostLeave");
            game.EffectEngine.ResolveEffect(e, sword, null, host.ZoneDetailId);

            Assert.AreEqual(CardZone.Hand, sword.CurrentZone, "★宿主死亡 ⇒ 本卡回手而不是跟着进墓地");
            Assert.AreEqual(before + 2, HandCount(game, 1), "秘社有【隐秘】⇒ 回手 ＋ 抓一张");
        }

        /// <summary>
        /// 门禁面：事件卡**不是**本卡宿主时不收集。
        /// ★去掉 `EventCardIsAttachHost` 后，任何角色离场都会把这张附属拉回手。
        /// </summary>
        [Scenario("SCN-CQ038-3-NO-TRIGGER-NON-HOST")]
        public void TestNp67_CQ038_非宿主离场不触发()
        {
            var (game, sword, host) = SetupAttached();
            var other = OnField(game, Probe("T_np67_other", new[] { "人类" }), 1, Areas(game)[1]);

            var collected = new List<StackEffectInstance>();
            var reg = Collector(game, new[] { sword }, collected);

            reg.HandleEvent(GameEvent.OnCardLeft, new TriggerContext
            {
                SourceCard = other, ContextCard = other, TriggeringPlayerId = 1,
            });
            Assert.AreEqual(0, collected.Count, "★离场的是别的角色 ⇒ 不收集");

            reg.HandleEvent(GameEvent.OnCardLeft, new TriggerContext
            {
                SourceCard = host, ContextCard = host, TriggeringPlayerId = 1,
            });
            Assert.AreEqual(1, collected.Count, "★离场的是宿主 ⇒ 收集到 1 条");
        }

        // ==================== CQ038④：真实宿主死亡 ＋ "然后"从属（CQ-F12·2026-11-30）====================

        /// <summary>
        /// **真实**宿主死亡（不是直接结算探针）：死亡发点 → 收集 → 入堆叠 → 结算回手 ＋ 抓牌。
        ///
        /// 卡文「…将天之丛云移回其拥有者手上，**然后**若本方秘社上有【隐秘】，抓一张牌」。
        /// ★旧用例只 `ResolveEffect(e, sword, null, …)`：宿主根本没死，死亡发点那条链一次都没走。
        /// </summary>
        [Scenario("SCN-CQ038-REAL-HOST-DEATH")]
        public void TestCQ038_真实宿主死亡触发回手与抓牌()
        {
            var (game, sword, host) = SetupAttached();
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            CouncilMarks.Add(council, game.CardManager, CouncilMarks.Secret, 1);
            int before = HandCount(game, 1);

            Assert.IsTrue(game.CardManager.ResolveDeath(host, CardManager.DeathCause.Destroy), "前置：宿主真的死亡");
            Assert.AreEqual(CardZone.Graveyard, host.CurrentZone, "前置：宿主进墓地");
            Assert.AreEqual("CQ038_3_BounceOnHostLeave", game.StackManager.Top?.EffectDataEffect?.EffectId,
                "★死亡/离场发点把本卡的回手触发收集并入栈");

            JzWmFixture.Invoke(game, "ResolveStackTop");

            Assert.AreEqual(CardZone.Hand, sword.CurrentZone, "★宿主死亡 ⇒ 本卡回手（不是跟着进墓地）");
            Assert.AreEqual(1, sword.OwnerId, "回的是**拥有者**手牌");
            Assert.AreEqual(before + 2, HandCount(game, 1), "★回手 ＋ 秘社有【隐秘】再抓一张");
        }

        /// <summary>
        /// 从属段：回手**没做成** ⇒ 「然后…抓一张」不执行。
        ///
        /// 用指示物做隔离探针：指示物"离开场上即消失"，`MoveToZone{"自身","手牌"}` 不会把手牌数 +1
        /// （`MoveToHand` 在 `VanishTokenIfLeavingPlay` 就返回）⇒ 迁区消费者必须报告失败，
        /// 后段（`ThenDependent` 的抓牌）才被跳过。旧实现不登记结果 ⇒ 白抓一张。
        /// </summary>
        [Scenario("SCN-CQ038-BOUNCE-FAIL-THEN-SKIP")]
        public void TestCQ038_回手未落地则后段不抓牌()
        {
            var game = NewGame();
            PutCouncils(game);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            CouncilMarks.Add(council, game.CardManager, CouncilMarks.Secret, 1);
            var area = Areas(game)[0];

            // 指示物探针：自带一条「回手，然后抓一张」的动作链（结构照抄 CQ038④）。
            // ⚠ UID 必须带 `TK` 前缀：指示物身份按 UID 前缀/模板目录判（`TokenLifecycleRule.IsTokenTemplate`），
            //   光有 `CardCategory.Token` 位不算指示物。
            var tokenTmpl = Probe("TK_f12_token", cat: CardCategory.TokenCharacter);
            tokenTmpl.EffectDataList.Add(new EffectData
            {
                EffectId = "T_f12_bounce_then_draw",
                Timing = EffectTiming.OnTurnStarted,
                Forced = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Godot.Collections.Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.MoveToZone, Args = new Godot.Collections.Array<string> { "自身", "手牌" } },
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Godot.Collections.Array<string> { "1" }, ThenDependent = true },
                },
                Duration = "瞬时",
            });
            var token = OnField(game, tokenTmpl, 1, area);
            int before = HandCount(game, 1);

            game.EffectEngine.ResolveEffect(tokenTmpl.EffectDataList[0], token, null, area);

            Assert.AreEqual(before, HandCount(game, 1), "★回手没落地（指示物直接消失）⇒ 后段不抓牌");
        }
    }
}
