using System.Collections.Generic;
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
    /// 【XQ 卡效果·批 A】横置 / 重置族（2026-10-31）。
    /// 这一批用**同一组原语**：目标选择 + 姿态变化（`Tap`）＋（本批顺带补的两个小件）
    ///   · `EffectTiming.EnterTriggerOther` —— **旁观进场**触发；
    ///   · `TargetRestriction.DefenseAtLeast` —— "防御力大于或等于 N" 的目标筛选；
    ///   · `Tap{"自身"}` —— 卡文「将其横置」指向来源卡自己。
    ///
    /// 覆盖：XQ003 力场束缚（事务卡 · 快速行动 · 横置目标角色）
    ///      XQ005 天火的捷列娃（领袖 · 旁观进场 · 每回合一次）
    ///      XQ011 伊丽莎白（撤回 杀伤1 · 进入地区可横置自身 → 消灭本地区防御≥3 目标）
    ///
    /// ⚠ 三条纪律（《测试规范》§七之四）：
    ///  ① 每张卡先用**真实 `.tres`** 加载（不是自造探针）——否则"效果登记漏了"这类问题测不出来；
    ///  ② 触发类断言必须**先证明会触发**（入栈 + 结算后状态真的变），再证"不该触发的不触发"；
    ///  ③ 不拿 `PlayCard` 的返回值当"效果生效"的证据：那是打出**合法性**，与效果结算无关。
    /// </summary>
    public class XQCardTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/XQ/";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261101 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            return game;
        }

        /// <summary>加载**真实卡数据**并装配效果（`CardEffectFactory.EnsureEffects` 会调用本包的 Register）。</summary>
        private static PlayerCardData Load(string uid)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + uid + ".tres");
            Assert.IsNotNull(tmpl, $"{uid} 的 .tres 应可加载");
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        /// <summary>造一张探针卡（只用于**被作用的对象**，不用来验效果）。</summary>
        private static PlayerCardData Probe(string uid, int defense = 2, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = CardCategory.Character, Defense = defense,
            };
            foreach (var s in subs) t.SubCategories.Add(s);
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static string Area(GameInitializer game, int index)
            => game.AreaManager.GetOrderedAreaUids()[index];

        /// <summary>「获得 +N 防御力」的最小效果（只为验证 `DefenseAtLeast` 读**当前**值）。</summary>
        private static EffectData GainDefense(int n)
        {
            var act = new EffectAction { Verb = ActionVerb.Gain };
            act.Args.Add("防御");
            act.Args.Add(n.ToString());
            return new EffectData
            {
                EffectId = "T_xq_gaindef",
                Timing = EffectTiming.OnSorceryCast,
                Actions = new Godot.Collections.Array<EffectAction> { act },
                Duration = "瞬时",
            };
        }

        /// <summary>把某玩家摆进"此刻确实能打出手牌"的状态（阶段/优先权/费用/忠诚都齐）。</summary>
        private static void PlayableFor(GameInitializer game, int pid, CardColor color, int mana)
        {
            var tm = game.TurnManager;
            tm.FirstPlayerId = pid;
            tm.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            tm.PriorityPlayerId = pid;
            for (int i = 0; i < mana; i++)
            {
                var assetTpl = new PlayerCardData
                {
                    UID = $"T_xq_asset_{pid}_{i}", CardName = $"探针资产_{pid}_{i}",
                    Cost = 0, CategoryFlag = CardCategory.Attachment, Defense = -1,
                };
                assetTpl.Colors.Add(color);
                assetTpl._effectsInjected = true;
                var asset = game.CardManager.CreateCardInstance(assetTpl, pid);
                game.ZoneManager.MoveToAsset(asset, pid);
            }
        }

        /// <summary>推一次堆叠（两个玩家各让过一次 = 一条效果结算完）。</summary>
        private static void ResolveStack(GameInitializer game)
        {
            for (int guard = 0; guard < 8 && !game.StackManager.IsEmpty; guard++)
            {
                int before = game.StackManager.Entries.Count;
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
                if (game.StackManager.Entries.Count == before && guard > 0) break;
            }
        }

        private static int StackCount(GameInitializer game) => game.StackManager.Entries.Count;

        // ==================== ① XQ003 力场束缚（事务卡 · 快速行动 · 横置目标角色） ====================

        /// <summary>结构：事务卡打出即结算；「快速行动」＝`PlayTiming.Response`，且**不得**带阶段锁。</summary>
        public void TestXQ003_结构_快速行动事务卡()
        {
            var tmpl = Load("XQ003_lichangshufu");
            var e = Find(tmpl, "XQ003_1_TapCharacter");
            Assert.IsNotNull(e, "XQ003 应有『横置目标角色』效果");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "事务卡打出即结算");
            Assert.AreEqual(PlayTiming.Response, e.PlayTiming, "**快速行动 ⇒ Response**（写成 MainPhase 会让它在响应窗打不出来）");
            Assert.IsFalse(tmpl.LimitToActionPhaseOnly,
                "**不得**设『只能在行动阶段打出』——那与『快速行动』直接矛盾（句式索引 §1.3 记过 3 次同类事故）");
            Assert.AreEqual(TargetKind.Character, e.Target?.Kind, "目标＝角色");
            Assert.IsTrue(e.Target.NeedsSelection, "需要选目标");
            Assert.IsFalse(e.Target.IsLocalZone, "卡文没写『本地区』⇒ 不限地区");
            Assert.AreEqual(1, e.Actions.Count, "只有一个动作：横置");
            Assert.AreEqual(ActionVerb.Tap, e.Actions[0].Verb, "动作＝横置");
        }

        /// <summary>行为：真实打出去 ⇒ 目标角色被横置（打之前必须先证明它是竖着的，否则"横置"没有信息量）。</summary>
        [Scenario("SCN-XQ003-ADMISSION-00DF022B9A")]
        public void TestXQ003_打出后横置目标角色()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Yellow, 6);   // XQ003 的 ColorLoyalty=1 ⇒ 黄（枚举 棕0 黄1 … 红8）
            var areas = game.AreaManager.GetOrderedAreaUids();

            var spell = game.CardManager.CreateCardInstance(Load("XQ003_lichangshufu"), 1);
            game.ZoneManager.MoveToHand(spell, 1);

            var victim = OnField(game, Probe("T_xq003_v", defense: 2), 2, areas[0]);
            Assert.IsFalse(victim.IsTapped, "前置：目标初始是竖着的");

            Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID, null, victim.UID),
                "前置：快速行动事务卡应能正常打出（费用/忠诚已备齐、目标已传）");
            ResolveStack(game);

            Assert.IsTrue(victim.IsTapped, "**目标角色被横置**（事务卡效果真的结算了）");
        }

        // ==================== ② XQ005 天火的捷列娃（旁观进场 · 每回合一次） ====================

        /// <summary>结构：领袖词条已登记；触发用**旁观进场**时机（不是自身进场）。</summary>
        public void TestXQ005_结构_领袖与旁观进场()
        {
            var tmpl = Load("XQ005_tianhuodejieliewa");

            EffectData leader = null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.ContinuousGrants != null)
                    foreach (var g in e.ContinuousGrants)
                        if (g?.Kind == "Keyword" && g.Value == "领袖") leader = e;
            Assert.IsNotNull(leader, "**领袖**必须由卡脚本登记（.tres 只放文本，不参与装配）");

            var trig = Find(tmpl, "XQ005_1_AllyMageEnterTapCharacter");
            Assert.IsNotNull(trig, "XQ005 应有『法师进场时横置目标角色』");
            Assert.AreEqual(EffectTiming.EnterTriggerOther, trig.Timing,
                "**旁观进场**（另一个法师进场也算）——用 EnterTrigger 会被『仅自身事件卡』规则丢掉，永远收不到");
            Assert.AreEqual("类别:角色;子类别:法师", trig.EventCardFilter, "事件卡筛选：角色 + 法师子类别");
            Assert.AreEqual("本方", trig.EventCardRelation, "『本方』法师角色");
            Assert.IsFalse(trig.EventCardExcludeSelf,
                "**卡文含『天火的捷列娃』自身** ⇒ 不排除事件卡＝本卡（写成 true 会漏掉它自己进场那次）");
            Assert.AreEqual(1, trig.MaxUsesPerTurn, "『该能力每回合只能发动一次』");
            Assert.AreEqual(ActionVerb.Tap, trig.Actions[0].Verb, "动作＝横置");
        }

        /// <summary>**含自身**：本卡自己进场也要触发（卡文「天火的捷列娃**或**另一个…」）。</summary>
        [Scenario("SCN-XQ005-ADMISSION-A5D5D15AF7")]
        public void TestXQ005_自身进场也触发()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            TestGateway.Install(game, new AutoAnswerGateway());

            var self = OnField(game, Load("XQ005_tianhuodejieliewa"), 1, areas[0]);

            var entries = game.StackManager.Entries;
            bool found = false;
            foreach (var en in entries)
                if (en != null && en.SourceCardUid == self.UID) found = true;
            Assert.IsTrue(found, "**本卡自己是法师 ⇒ 它进场时该触发也应入栈**（卡文写的是『捷列娃或另一个本方法师』）");
        }

        /// <summary>**旁观语义**：敌方法师进场不触发、本方法师进场触发（同一对局内对照，排除"其实都会触发"）。</summary>
        [Scenario("SCN-XQ005-ADMISSION-E95162FF28")]
        public void TestXQ005_只认本方法师()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var gateway = new AutoAnswerGateway { DeclineTriggerOrder = true };
            TestGateway.Install(game, gateway);

            // 放弃自身进场触发，保留同一回合的发动次数，再测旁观进场筛选。
            var self = OnField(game, Load("XQ005_tianhuodejieliewa"), 1, areas[0]);
            gateway.DeclineTriggerOrder = false;
            int baseline = StackCount(game);
            Assert.AreEqual(0, baseline, "放弃自身进场触发，不入栈");
            Assert.AreEqual(0, self.GetAbilityUsesThisTurn("XQ005_1_AllyMageEnterTapCharacter"), "放弃不占发动次数");

            // ① 敌方（玩家2）法师进场 ⇒ 不收集
            OnField(game, Probe("T_xq005_enemy", 2, "人类", "法师"), 2, areas[0]);
            Assert.AreEqual(baseline, StackCount(game),
                "**敌方法师进场不该触发**（条件要求『本方』）");

            // ② 本方（玩家1）**非法师**角色进场 ⇒ 仍不收集（证明 `子类别:法师` 真的在筛）
            OnField(game, Probe("T_xq005_allynp", 2, "人类", "猎手"), 1, areas[0]);
            Assert.AreEqual(baseline, StackCount(game),
                "**本方非法师角色进场不该触发**（否则说明子类别筛选被忽略）");

            // ③ 本方（玩家1）法师进场 ⇒ 收集（与 ② 只差『子类别』一个变量）
            OnField(game, Probe("T_xq005_ally", 2, "人类", "法师"), 1, areas[0]);
            Assert.AreEqual(baseline + 1, StackCount(game),
                "**本方法师进场应触发**（同一对局内只差『阵营』『子类别』两个受控变量）");
        }

        /// <summary>每回合一次在成功入栈时占用，结算前后均禁止再次发动。</summary>
        [Scenario("SCN-XQ005-ADMISSION-A80B4503EF")]
        public void TestXQ005_每回合只能发动一次()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var victim = OnField(game, Probe("T_xq005_v", defense: 2), 2, areas[0]);
            TestGateway.Install(game, new AutoAnswerGateway { PreferUid = victim.UID });

            var self = OnField(game, Load("XQ005_tianhuodejieliewa"), 1, areas[0]);
            Assert.IsFalse(victim.IsTapped, "前置：目标还没被横置");
            Assert.AreEqual(1, StackCount(game), "自身进场触发已经入栈");
            Assert.AreEqual(1, self.GetAbilityUsesThisTurn("XQ005_1_AllyMageEnterTapCharacter"), "成功入栈即占用本回合次数");
            OnField(game, Probe("T_xq005_while_pending", 2, "人类", "法师"), 1, areas[0]);
            Assert.AreEqual(1, StackCount(game), "首条等待结算时，第二名本方法师进场也不能再入栈");

            ResolveStack(game);
            Assert.AreEqual(1, self.GetAbilityUsesThisTurn("XQ005_1_AllyMageEnterTapCharacter"), "结算不重复计次");
            Assert.IsTrue(self.IsAbilityLimitReached("XQ005_1_AllyMageEnterTapCharacter", 1),
                "第一次触发结算后应登记『本回合已用 1 次』");
            Assert.IsTrue(victim.IsTapped, "第一次触发应真的横置了目标（否则下面『不再触发』没有对照）");

            victim.SetTapped(false);   // 复位，用来观察第二次触发是否真的发生
            int before = StackCount(game);

            OnField(game, Probe("T_xq005_ally2", 2, "人类", "法师"), 1, areas[0]);
            Assert.AreEqual(before, StackCount(game),
                "**已达每回合上限 ⇒ 第二个法师进场合集里收不到这条触发**");
            Assert.IsFalse(victim.IsTapped, "第二次没有触发，目标自然也没被横置");
        }

        // ==================== ③ XQ011 伊丽莎白（进入地区 · 可横置自身 → 消灭防御≥3） ====================

        /// <summary>结构：撤回 + 杀伤1 已登记；进入地区触发；目标带"防御力≥3"筛选；动作链＝横置自身 → 消灭。</summary>
        public void TestXQ011_结构()
        {
            var tmpl = Load("XQ011_yilishabaizhigengniao");

            bool hasWithdraw = false, hasKill = false;
            foreach (var e in tmpl.EffectDataList)
            {
                if (e?.ContinuousGrants == null) continue;
                foreach (var g in e.ContinuousGrants)
                {
                    if (g == null) continue;
                    if (g.Kind == "Keyword" && g.Value == "撤回") hasWithdraw = true;
                    if (g.Kind == "Attribute" && g.Value == "杀伤" && g.Amount == 1) hasKill = true;
                }
            }
            Assert.IsTrue(hasWithdraw, "**撤回**必须由卡脚本登记");
            Assert.IsTrue(hasKill, "**杀伤1** 必须由卡脚本登记");

            var act = Find(tmpl, "XQ011_1_EnterTapSelfThenDestroyHighDefense");
            Assert.IsNotNull(act, "XQ011 应有『进入地区』触发");
            Assert.AreEqual(EffectTiming.OnMove, act.Timing, "『进入一个地区』＝位置变更之后（进场与跨地区移动都覆盖）");
            Assert.IsFalse(act.Forced, "卡文『你可以』⇒ 非强制（触发排序窗里由控制者决定）");
            Assert.IsTrue(act.Target.IsLocalZone, "『位于本地区』");
            Assert.IsTrue(act.Target.Restrictions.Contains(TargetRestriction.DefenseAtLeast),
                "**防御力大于或等于 3** 必须落成目标筛选（此前精筛里没有『防御力』维度）");
            Assert.AreEqual("3", act.Target.Param, "门槛值 3");
            Assert.AreEqual(2, act.Actions.Count, "『横置自身 → 消灭』两个动作");
            Assert.AreEqual(ActionVerb.Tap, act.Actions[0].Verb, "① 横置");
            Assert.AreEqual("自身", act.Actions[0].Args[0], "① 横置的是**本卡自身**（卡文『将其横置』）");
            Assert.AreEqual(ActionVerb.Destroy, act.Actions[1].Verb, "② 消灭");
            Assert.IsTrue(act.Actions[1].ThenDependent, "② 是卡文『若你如此做』的从属段");
        }

        /// <summary>行为：进入一个有"防御3角色"的地区 ⇒ 自身被横置 **且** 该角色被消灭。</summary>
        [Scenario("SCN-XQ011-1-NORMAL")]
        [Scenario("SCN-XQ011-ADMISSION-8FCFD22010")]
        public void TestXQ011_进入地区横置自身并消灭高防御角色()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            var a1 = Area(game, 1);
            TestGateway.Install(game, new AutoAnswerGateway());

            // 高防御目标放在 a1；本卡先落在 a0（那里没有合法目标 ⇒ 那次触发什么都不会发生）
            var big = OnField(game, Probe("T_xq011_big", defense: 3), 2, a1);
            var weak = OnField(game, Probe("T_xq011_weak", defense: 2), 2, a1);
            var eliz = OnField(game, Load("XQ011_yilishabaizhigengniao"), 1, a0);

            Assert.IsFalse(eliz.IsTapped, "前置：伊丽莎白是竖着的");
            Assert.IsFalse(big.IsTapped, "前置：目标竖着");
            Assert.IsFalse(big.IsDying, "前置：目标还在场上");

            // 进入 a1 ⇒ OnMove 触发
            game.ZoneManager.MoveToArea(eliz, a1, 1);
            ResolveStack(game);

            Assert.IsTrue(eliz.IsTapped, "**『你可以将其横置』⇒ 自身被横置**");
            Assert.IsTrue(big.IsDying || big.CurrentZone == CardZone.Graveyard,
                "**防御3 的目标角色被消灭**");
            Assert.IsFalse(weak.IsDying, "防御2 的角色不是合法目标（门槛 3）⇒ 不能被消灭");
            Assert.AreEqual(CardZone.AreaZone, weak.CurrentZone, "防御2 的目标仍在场上");
        }

        /// <summary>
        /// **防御不足 ⇒ 没有合法目标 ⇒ 整条触发不发生**（这才是 `DefenseAtLeast` 的决定性判据）。
        /// 只放一个防御2 的角色：若门槛失效，伊丽莎白会横置自己并把那个角色消灭（负例必红）。
        /// </summary>
        [Scenario("SCN-XQ011-ADMISSION-5ECB9C1BEE")]
        public void TestXQ011_防御不足时没有合法目标()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            var a1 = Area(game, 1);
            TestGateway.Install(game, new AutoAnswerGateway());

            var weak = OnField(game, Probe("T_xq011_only_weak", defense: 2), 2, a1);
            var eliz = OnField(game, Load("XQ011_yilishabaizhigengniao"), 1, a0);

            game.ZoneManager.MoveToArea(eliz, a1, 1);
            ResolveStack(game);

            Assert.IsFalse(eliz.IsTapped,
                "**没有防御≥3 的目标 ⇒ 触发不成立**，不该先把自己横置（横置了才发现没目标＝白付代价）");
            Assert.IsFalse(weak.IsDying, "防御2 的角色不能被消灭");
            Assert.AreEqual(CardZone.AreaZone, weak.CurrentZone, "防御2 的角色仍在场上");
        }

        /// <summary>
        /// 目标筛选读的是**当前**防御力（卡文写"防御力"而非"印刷防御力"）：
        /// 印刷 2 防的角色被 `Gain{"防御","+1"}` 抬到 3 ⇒ 应成为合法目标。
        /// 这条同时给 `DefenseAtLeast` 做了负例对照（若读印刷值，本用例必红）。
        /// </summary>
        [Scenario("SCN-XQ011-ADMISSION-647945477B")]
        public void TestXQ011_防御力门槛读当前值()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            var a1 = Area(game, 1);
            TestGateway.Install(game, new AutoAnswerGateway());

            var buffed = OnField(game, Probe("T_xq011_buffed", defense: 2), 2, a1);
            // 用引擎的 Gain 走一遍真实加成通道（不直接改字段）：当前防御 2 → 3
            game.EffectEngine.ResolveEffect(GainDefense(1), buffed, buffed);
            Assert.AreEqual(3, buffed.CurrentDefense, "前置：当前防御力已被抬到 3");

            var eliz = OnField(game, Load("XQ011_yilishabaizhigengniao"), 1, a0);
            game.ZoneManager.MoveToArea(eliz, a1, 1);
            ResolveStack(game);

            Assert.IsTrue(buffed.IsDying || buffed.CurrentZone == CardZone.Graveyard,
                "**读当前防御力** ⇒ 印刷 2 防但当前 3 防的角色应被消灭");
        }

        /// <summary>
        /// 【F04·2026-11-13】目标筛选读**当前**防御力 ⇒ 印刷防御 1 **不构成**"自身永不合法"：
        /// 把自身当前防御抬到 3 后，触发取目标的候选集合**必须含自身**；未抬时不含（负例对照）。
        /// 只加 `Target.CanTargetSelf`；`Tap{"自身"}` 与 `Destroy` 的 `ThenDependent` 一律不动。
        /// </summary>
        [Scenario("SCN-XQ011-ADMISSION-84AC39FF7C")]
        public void TestXQ011_当前防御达三时自身进入候选()
        {
            var game = new GameInitializer { DebugSeed = 20261113 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(3);   // 需要两个干净地区做两次"进入"

            var a0 = Area(game, 0);
            var a1 = Area(game, 1);
            var a2 = Area(game, 2);
            var view = new RecordingTriggerView();
            RecordingTriggerView.LastGame = game;
            game.TurnManager.SetTriggerView(view);

            var first = OnField(game, Probe("T_xq011_cand1", defense: 3), 2, a1);
            var second = OnField(game, Probe("T_xq011_cand2", defense: 3), 2, a2);
            var tmpl = Load("XQ011_yilishabaizhigengniao");
            var eliz = OnField(game, tmpl, 1, a0);
            Assert.AreEqual(1, eliz.CurrentDefense, "前置：印刷防御 1");

            // ① 未增益：自身防御 1 < 门槛 3 ⇒ 候选只有别人
            game.ZoneManager.MoveToArea(eliz, a1, 1);
            Assert.IsTrue(view.Candidates.Count > 0, "前置：地区里有防御3角色 ⇒ 触发走到取目标");
            Assert.IsFalse(view.Candidates.Contains(eliz.UID), "防御 1 的自身不是合法候选（门槛 3）");
            Assert.IsTrue(view.Candidates.Contains(first.UID), "对照：防御3 的别人是合法候选");
            ResolveStack(game);

            // ② 走引擎通道把**当前**防御抬到 3（不直接改字段）
            game.EffectEngine.ResolveEffect(GainDefense(2), eliz, eliz);
            Assert.AreEqual(3, eliz.CurrentDefense, "前置：当前防御已抬到 3");

            view.PreferredUid = eliz.UID;
            game.ZoneManager.MoveToArea(eliz, a2, 1);

            Assert.IsTrue(view.Candidates.Contains(eliz.UID),
                "**当前防御 3 ⇒ 自身必须进入候选**（旧豁免理由『印刷防御 1』读错了口径）");
            Assert.IsTrue(view.Candidates.Contains(second.UID), "别的防御3 角色仍是候选（不是被替换掉）");

            ResolveStack(game);
            Assert.IsTrue(eliz.IsDying || eliz.CurrentZone == CardZone.Graveyard,
                "『若你如此做，消灭…』⇒ 自身成为目标后被消灭（ThenDependent 段照常执行）");

            // 注：这里**不**断言"已横置"——消灭自身时 `ResetToBaseValues` 会清掉姿态（同 F01 的离场重置），
            // 横置不可观测。F04 的边界（只加自指、不动 `Tap` 与 `ThenDependent`）由下面三条结构断言钉住。
            var act = Find(tmpl, "XQ011_1_EnterTapSelfThenDestroyHighDefense");
            Assert.AreEqual(ActionVerb.Tap, act.Actions[0].Verb, "① 仍是『横置』");
            Assert.AreEqual("自身", act.Actions[0].Args[0], "① 横置的仍是本卡自身");
            Assert.IsTrue(act.Actions[1].ThenDependent, "② 仍是『若你如此做』的从属段");
        }
    }
}
