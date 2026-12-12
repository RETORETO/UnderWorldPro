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
    /// 【XG 三批·2026-11-17】原语 NP57（按标志数双向缩放防御）＋ NP60（图标计数减费／图标目标筛选）。
    ///
    /// 覆盖：
    ///  · `NP57` XG016④「在本方角色上每有一个时间标志 +1 防御／敌方角色 -1」——
    ///    结构（两条方向相反的 `StaticEffect`）＋ 行为（本方 +2、**敌方 -2**、再加一个当场 +3）。
    ///  · `NP60` XG031④「每有一个具有［黑眼］或［白眼］图标的**敌方**角色，打出**或翻面**费用 -1」——
    ///    结构（`DynamicDiscount` ＋ 新表达式 ＋ `AppliesOnCovert`）＋ 求值（本方不计）＋ 旧卡缺省不变。
    ///  · `NP60` XG031⑤「对目标具有［黑眼］或［白眼］图标的角色造成1点创伤」——
    ///    目标筛选（并集、运行期授予也算、先手图标分开折属性）。
    ///
    /// 反向验证（已实测）：
    ///  ① 把 `RefreshMarkerScaledDefense` 的"敌方"归属判据删掉（本方/敌方都 +）⇒ 第二条行为断言转红；
    ///  ② 把 `计数:角色按图标` 换成 `计数:区域:争夺区:角色:对手`（不筛图标）⇒ 求值断言转红。
    /// </summary>
    public class XgThirdBatchTests : TestRunner
    {
        private const string XgDir = "res://Cards/Data/PlayerCards/XG/";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261121 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(3);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        private static PlayerCardData Load(string name)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(XgDir + name + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static PlayerCardData LoadPath(string path)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(path);
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        /// <summary>造一张探针角色（不注册任何效果，只用来当"受体"）。</summary>
        private static PlayerCardData Probe(string uid, int defense = 3, int strength = 0,
            int investigation = 0, int firstStrikeInvestigation = 0, int cost = 1)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost, CategoryFlag = CardCategory.Character,
                Defense = defense, Strength = strength,
                Investigation = investigation, FirstStrikeInvestigation = firstStrikeInvestigation,
            };
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance Place(GameInitializer game, PlayerCardData tmpl, int pid, int areaIndex)
        {
            var c = game.CardManager.CreateCardInstance(tmpl, pid);
            game.ZoneManager.MoveToArea(c, game.AreaManager.GetOrderedAreaUids()[areaIndex], pid);
            return c;
        }

        // ==================== ① NP57 结构 ====================

        /// <summary>本方 +1 与敌方 -1 是**两个方向** ⇒ 必须是两条 `StaticEffect`（不是一条的缩放）；
        /// 若写成一条，方向就丢了一半（本用例把两段的归属与符号逐字锁死）。</summary>
        public void TestNp57_XG016持续条声明两个方向()
        {
            var tmpl = Load("XG016_jishirendaisenpazuo");
            var e = Find(tmpl, "XG016_4_DefensePerTimeMarker");
            Assert.IsNotNull(e, "XG016 应有『每有一个时间标志 ±1 防御』这条持续");
            Assert.AreEqual(EffectTiming.Static, e.Timing,
                "静止形态（`DefensePerMarkerBySide` 只在 Static 分支登记；写 Continuous 会静默失效）");
            Assert.AreEqual(2, e.StaticEffects.Count, "本方 +1 与敌方 -1 ⇒ 两条");
            var ps = new List<string>();
            foreach (var s in e.StaticEffects)
            {
                Assert.AreEqual(StaticKind.DefensePerMarkerBySide, s.Kind, "标记种类");
                ps.Add(s.Param);
            }
            Assert.IsTrue(ps.Contains("时间标志:本方:+1"), "本方每有一个时间标志 +1");
            Assert.IsTrue(ps.Contains("时间标志:敌方:-1"), "★敌方每有一个时间标志 -1（符号相反）");
        }

        // ==================== ② NP57 行为 ====================

        /// <summary>增减量取**每张卡自己的标志数**、且按归属定号：
        /// 本方 2 个标志 ⇒ +2；敌方 2 个标志 ⇒ **-2**；再加一个 ⇒ 当场 +3（重算跟随）。</summary>
        [Scenario("SCN-XG016-DEF-PER-MARKER")]
        public void TestNp57_按标志数双向缩放防御()
        {
            var game = NewGame();
            var host = Place(game, Load("XG016_jishirendaisenpazuo"), 1, 0);
            EffectEngine.Instance.RegisterPersistent(host);

            var my = Place(game, Probe("pg_my", defense: 3), 1, 0);
            var foe = Place(game, Probe("pg_foe", defense: 3), 2, 0);
            Assert.AreEqual(3, my.CurrentDefense, "前置：本方探针防御 3");
            Assert.AreEqual(3, foe.CurrentDefense, "前置：敌方探针防御 3");

            game.CardManager.AddCounter(my, "时间标志", 2);
            game.CardManager.AddCounter(foe, "时间标志", 2);
            Assert.AreEqual(5, my.CurrentDefense, "本方角色 2 个时间标志 ⇒ 防御 +2");
            Assert.AreEqual(1, foe.CurrentDefense, "★敌方角色 2 个时间标志 ⇒ 防御 -2（不是 +2）");

            game.CardManager.AddCounter(my, "时间标志", 1);
            Assert.AreEqual(6, my.CurrentDefense, "再放一个 ⇒ 当场变成 +3（标志变化即重算）");
        }

        // ==================== ③ NP60 目标筛选 ====================

        /// <summary>「具有［黑眼］或［白眼］图标」＝并集，且读**当前实际**图标（印刷 ＋ 授予）。</summary>
        public void TestNp60_目标筛选按图标并集且含授予()
        {
            var game = NewGame();
            var src = Place(game, Probe("pg_src"), 1, 0);
            var black = Place(game, Probe("pg_black", investigation: 1), 1, 0);
            var white = Place(game, Probe("pg_white", firstStrikeInvestigation: 1), 1, 0);
            var none = Place(game, Probe("pg_none"), 1, 0);
            var granted = Place(game, Probe("pg_granted"), 1, 0);
            granted.Grant("Attribute", "调查", 1);   // 运行期授予一个【黑眼】

            var spec = new TargetSpec
            {
                Kind = TargetKind.Character,
                Restrictions = new Array<TargetRestriction> { TargetRestriction.HasAbilityIcon },
                Param = "黑眼,白眼",
            };
            Assert.IsTrue(TargetValidity.Check(src, black, spec).valid, "印刷【黑眼】命中");
            Assert.IsTrue(TargetValidity.Check(src, white, spec).valid, "★印刷【白眼】也命中（清单是并集）");
            Assert.IsFalse(TargetValidity.Check(src, none, spec).valid, "两种图标都没有 ⇒ 不命中");
            Assert.IsTrue(TargetValidity.Check(src, granted, spec).valid,
                "★运行期被授予【黑眼】的角色也要命中（读授予账本，不读印刷值）");
        }

        // ==================== ④ NP60 减费 ====================

        /// <summary>「每有一个具有［黑眼］或［白眼］图标的**敌方**角色，费用减1」：
        /// 结构（表达式逐字 ＋ `AppliesOnCovert`）＋ 求值（本方带图标**不计**）＋ 旧卡缺省不变。</summary>
        [Scenario("SCN-XG031-DISCOUNT-EXPR")]
        public void TestNp60_敌方图标角色数决定减费()
        {
            var game = NewGame();
            var tmpl = Load("XG031_mizhicuimilakuiya");
            Assert.IsNotNull(tmpl.ExtraCost, "XG031 应有额外费用（动态减费）");
            Assert.AreEqual(ExtraCostKind.DynamicDiscount, tmpl.ExtraCost.Kind, "动态减费形态");
            Assert.AreEqual("计数:角色按图标:黑眼,白眼:敌方", tmpl.ExtraCost.DiscountExpr,
                "每有一个带［黑眼］或［白眼］的**敌方**角色 ⇒ 减 1");
            Assert.IsTrue(tmpl.ExtraCost.AppliesOnCovert,
                "★卡文写『打出**或翻面**』⇒ 翻面通道也要减（旧卡缺省 false）");

            // 旧卡缺省不变：JZ033 卡文只写「正面打出」
            var jz = LoadPath("res://Cards/Data/PlayerCards/JZ/JZ033_shirixingmo.tres");
            Assert.IsNotNull(jz?.ExtraCost, "JZ033 有动态减费");
            Assert.IsFalse(jz.ExtraCost.AppliesOnCovert,
                "★JZ033 只写『正面打出』⇒ 缺省 false（现身路径逐字不变，不放宽）");

            // 求值：敌方 2 个带图标角色、本方 1 个带图标（不计）
            var carrier = Place(game, Probe("pg_carrier"), 1, 0);
            Place(game, Probe("pg_f1", investigation: 1), 2, 1);
            Place(game, Probe("pg_f2", firstStrikeInvestigation: 1), 2, 2);
            Place(game, Probe("pg_own", investigation: 1), 1, 1);
            Place(game, Probe("pg_f3"), 2, 0);   // 敌方**无图标**角色：必须不被计入（否则"按图标"没验到）

            var ctx = new EffectValueResolver.ValueContext
            {
                Source = carrier,
                CardManager = game.CardManager,
                ZoneManager = game.ZoneManager,
                PlayerManager = game.TurnManager.PlayerManagerRef,
                AreaManager = game.AreaManager,
            };
            var st = EffectValueResolver.Evaluate(tmpl.ExtraCost.DiscountExpr, in ctx, out int v, out string why);
            Assert.AreEqual(EffectValueResolver.ValueEvalResult.Ok, st, "表达式应可求值：" + why);
            Assert.AreEqual(2, v, "★敌方 2 个带图标角色 ⇒ 减 2（本方那个、以及敌方**无图标**那个都不计）");
        }

        // ==================== ⑦ XG048 结附本方秘社 ＋ 进场隐秘对抗 ====================

        /// <summary>「结附于本方秘社」是**打出目标规则**（与 JC009 同款），不是效果条目；
        /// 「进场触发：进行一次隐秘对抗」是 `EnterTrigger` ＋ `SecretDuel`。
        /// 早先这两条挂在「附属进场触发是否广播待核」上——用户指出 **JC009 早已实现**，理由作废。</summary>
        public void TestXg048_结附本方秘社与进场隐秘对抗()
        {
            var game = NewGame();
            var tmpl = Load("XG048_tielongquanjisaichang");

            Assert.IsNotNull(tmpl.TargetRules, "附属应有打出目标规则");
            bool councilFriendly = false;
            foreach (var r in tmpl.TargetRules)
                if (r.Kind == TargetKind.Council && r.Restrictions.Contains(TargetRestriction.Friendly))
                    councilFriendly = true;
            Assert.IsTrue(councilFriendly, "★结附于**本方秘社**（`Council` ＋ `Friendly`，与 JC009 同款）");

            var e = Find(tmpl, "XG048_4_SecretDuelOnEnter");
            Assert.IsNotNull(e, "应有『进场触发：进行一次隐秘对抗』");
            Assert.AreEqual(EffectTiming.EnterTrigger, e.Timing, "时机＝进场触发");
            Assert.AreEqual(1, e.Actions.Count, "一条动作");
            Assert.AreEqual(ActionVerb.SecretDuel, e.Actions[0].Verb, "动作＝发起隐秘对抗");

            // 声明能被触发收集器取到（"附属进场会不会广播"已由 JC009 证实，此处只锁声明可收集）
            var card = game.CardManager.CreateCardInstance(tmpl, 1);
            var collected = EffectEngine.Instance.CollectTriggers(card, EffectTiming.EnterTrigger);
            bool found = false;
            foreach (var c in collected) if (c?.EffectId == "XG048_4_SecretDuelOnEnter") found = true;
            Assert.IsTrue(found, "进场触发条目能被 `CollectTriggers` 收集到");
        }

        // ==================== ⑥ NP61 每回合首张 ≥6 费牌减 2 ====================

        /// <summary>「每个回合中你所打出**或付费翻面**的第一张**印刷费用 ≥6** 的牌，费用 -2」：
        /// 结构（新 `费用:>=6` 词项 ＋ 组合通道 ＋ PerTurn）＋ 行为（≥6 命中／5 费不命中／
        /// 两条通道**共享**"第一张"计数）。</summary>
        public void TestNp61_每回合首张六费牌减二()
        {
            var game = NewGame();
            EffectEngine.Instance.CurrentTurn = game.TurnManager.TurnCount;

            var tmpl = Load("XG039_zhuchanggeshou");
            var mod = Find(tmpl, "XG039_2_DiscountFirstBigCardPerTurn");
            Assert.IsNotNull(mod, "应有『每回合第一张 ≥6 费牌 -2』");
            Assert.AreEqual(EffectTiming.Continuous, mod.Timing, "费用修正只在 Continuous 分支登记");
            Assert.IsNotNull(mod.ContinuousCostMod, "应声明持续费用修正");
            Assert.AreEqual(2, mod.ContinuousCostMod.Amount, "减 2（正值＝减费）");
            Assert.AreEqual("费用:>=6", mod.ContinuousCostMod.Filter, "只认印刷费用 ≥6 的牌");
            Assert.AreEqual("打出,现身", mod.ContinuousCostMod.CostScope,
                "★打出**或**付费翻面 ⇒ 两条支付通道（组合语法）");
            Assert.IsTrue(mod.ContinuousCostMod.PerTurn, "每回合可再生的一次性");

            var host = Place(game, tmpl, 1, 0);
            EffectEngine.Instance.RegisterPersistent(host);

            var big = game.CardManager.CreateCardInstance(Probe("pg_cost6", cost: 6), 1);
            var small = game.CardManager.CreateCardInstance(Probe("pg_cost5", cost: 5), 1);

            Assert.AreEqual(2, EffectEngine.Instance.GetCostModification(1, big, big.PlayerTemplate.CardName, "", "打出"),
                "6 费牌走打出通道 ⇒ 减 2");
            Assert.AreEqual(2, EffectEngine.Instance.GetCostModification(1, big, big.PlayerTemplate.CardName, "", "现身"),
                "★同一条也覆盖付费翻面通道");
            Assert.AreEqual(0, EffectEngine.Instance.GetCostModification(1, small, small.PlayerTemplate.CardName, "", "打出"),
                "5 费牌不到门槛 ⇒ 不减");

            // 用掉"第一张"（走打出通道）后，**翻面通道**同样不再减 —— 两条通道共享同一份计数
            EffectEngine.Instance.ConsumeCostModification(1, big, "", "打出");
            Assert.AreEqual(0, EffectEngine.Instance.GetCostModification(1, big, big.PlayerTemplate.CardName, "", "打出"),
                "本回合打出通道已用掉 ⇒ 不再减");
            Assert.AreEqual(0, EffectEngine.Instance.GetCostModification(1, big, big.PlayerTemplate.CardName, "", "现身"),
                "★打出用掉后，翻面也不再减（共享『第一张』计数）");
        }

        // ==================== ⑤ XG031⑤ 行动能力结构 ====================

        /// <summary>「行动，横置：对目标具有［黑眼］或［白眼］图标的角色造成1点创伤」——</summary>
        public void TestXg031_行动横置造成创伤()
        {
            var tmpl = Load("XG031_mizhicuimilakuiya");
            var act = Find(tmpl, "XG031_5_TraumaIconCharacter");
            Assert.IsNotNull(act, "应有『行动，横置：造成1点创伤』");
            Assert.AreEqual("行动", act.ActivateWindow, "行动窗口（不是快速行动）");
            Assert.IsTrue((act.ActivateCondition ?? "").Contains("横置本角色"), "发动代价＝横置自身");
            Assert.AreEqual(TargetKind.Character, act.Target?.Kind, "目标是角色");
            Assert.IsTrue(act.Target.Restrictions.Contains(TargetRestriction.HasAbilityIcon),
                "目标须具有能力图标");
            Assert.AreEqual("黑眼,白眼", act.Target.Param, "两种图标取并集");
            Assert.AreEqual(1, act.Actions.Count, "一条动作");
            Assert.AreEqual(ActionVerb.DealDamage, act.Actions[0].Verb, "造成伤害");
            Assert.AreEqual("创伤", act.Actions[0].Args[1], "类型是**创伤**（不是普通伤害）");
        }

        // ==================== ⑨ NP62 展示牌按自身印刷图标数 +X ====================

        private static PlayerCardData OutlawProbe(string uid, int cost, int blackBlades, int whiteBlades,
            bool outlaw = true)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost, CategoryFlag = CardCategory.Character,
                Defense = 1, Strength = blackBlades, FirstStrikeStrength = whiteBlades,
            };
            if (outlaw) t.SubCategories.Add("罪犯");
            t._effectsInjected = true;
            return t;
        }

        private static int MarkCount(GameInitializer game, int pid, string mark)
            => CouncilMarks.CountFor(game.ZoneManager, pid, mark);

        /// <summary>把双方手牌与牌库清空，让"步骤①取牌库顶"的输入完全可控
        /// （照抄 `SecretDuelTests.ClearHandsAndDecks`：直接往列表里塞不会更新 `CurrentZone`）。</summary>
        private static void ClearHandsAndDecks(GameInitializer game)
        {
            for (int pid = 1; pid <= 2; pid++)
            {
                foreach (var c in new List<CardInstance>(game.CardManager.GetHandCardsByOwner(pid)))
                    game.ZoneManager.MoveToGraveyard(c, pid);
                foreach (var c in new List<CardInstance>(game.TurnManager.GetDeckOf(pid)))
                {
                    game.TurnManager.RemoveCardFromDeckOf(pid, c);
                    game.ZoneManager.MoveToGraveyard(c, pid);
                }
            }
        }

        private static EffectData PlainDuelEffect()
            => new EffectData
            {
                EffectId = "T_Np62_Duel",
                Timing = EffectTiming.OnSorceryCast,
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.SecretDuel },
                },
                Duration = "瞬时",
            };

        /// <summary>XG048⑤「持续：进行隐秘对抗时，你展示的罪犯角色牌 +X，X＝该牌印刷的黑刀+白刀图标数」。
        ///
        /// 端到端判别力（不靠读字段，靠**对抗结果**）：
        ///  · 正例：展示 1 费罪犯角色（印刷 2 黑刀 + 1 白刀）⇒ 1+3 = 4 > 3 ⇒ P1 胜；
        ///  · 反例：展示同样印刷、但**非罪犯**的角色 ⇒ 不加 ⇒ 1 < 3 ⇒ P2 胜。
        ///    反例是本用例的命门：把筛选写成空串（全匹配）时它立刻转红。
        /// </summary>
        [Scenario("SCN-XG048-ACTUAL-DUEL-PRINTED-BLADES")]
        public void TestNp62_展示罪犯角色牌按自身印刷图标数加成()
        {
            var game = NewGame();
            var xg = game.CardManager.CreateCardInstance(Load("XG048_tielongquanjisaichang"), 1);
            var council = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
            // ⚠ 结附会顺带触发 ④「进场触发：进行一次隐秘对抗」——先让它跑完，再清场重来，
            //   否则那场对抗会消耗掉我们精心摆好的牌库顶。
            game.ZoneManager.MoveToAttachedZone(xg, council.ZoneDetailId ?? "", 1);
            Assert.AreEqual(CardZone.AttachedZone, xg.CurrentZone, "XG048 应停在附属区（持续效果才生效）");

            // ---- 正例：罪犯角色（印刷 2 黑刀 + 1 白刀） ----
            ClearHandsAndDecks(game);
            int before1 = MarkCount(game, 1, CouncilMarks.Secret);
            var outlaw = game.CardManager.CreateCardInstance(OutlawProbe("T_np62_outlaw", 1, 2, 1), 1);
            game.ZoneManager.MoveToDeckTop(outlaw, 1, toTop: true);
            var opp = game.CardManager.CreateCardInstance(OutlawProbe("T_np62_opp", 3, 0, 0, outlaw: false), 2);
            game.ZoneManager.MoveToDeckTop(opp, 2, toTop: true);
            game.EffectEngine.ResolveEffect(PlainDuelEffect(), outlaw, null);
            Assert.AreEqual(before1 + 1, MarkCount(game, 1, CouncilMarks.Secret),
                "★正例：1 费 + X3（印刷 2 黑刀 + 1 白刀）= 4 > 3 ⇒ P1 胜（不加成则 1 < 3，P2 胜）");

            // ---- 反例：同样印刷、但不是罪犯角色 ⇒ 筛选不命中 ----
            ClearHandsAndDecks(game);
            int before2 = MarkCount(game, 1, CouncilMarks.Secret);
            var plain = game.CardManager.CreateCardInstance(OutlawProbe("T_np62_plain", 1, 2, 1, outlaw: false), 1);
            game.ZoneManager.MoveToDeckTop(plain, 1, toTop: true);
            var opp2 = game.CardManager.CreateCardInstance(OutlawProbe("T_np62_opp2", 3, 0, 0, outlaw: false), 2);
            game.ZoneManager.MoveToDeckTop(opp2, 2, toTop: true);
            game.EffectEngine.ResolveEffect(PlainDuelEffect(), plain, null);
            Assert.AreEqual(before2, MarkCount(game, 1, CouncilMarks.Secret),
                "★反例：非罪犯角色 ⇒ 不加成（1 < 3 ⇒ P1 不胜；筛选若写成空串这里会变 4 > 3 而转红）");
        }

        /// <summary>「X 为该牌**能力栏内印刷的**图标数」——运行期被授予的［黑刀］**不计入**。
        /// 这一条只能在求值层验：光看对抗结果分不出"印刷 3"与"印刷 3 + 授予 2"。
        /// 同时锁住"第 5 段只认 `印刷`"（拼错不能静默退化成印刷＋授予）。</summary>
        public void TestNp62_印刷口径不含运行期授予()
        {
            var game = NewGame();
            var probe = game.CardManager.CreateCardInstance(OutlawProbe("T_np62_print", 1, 2, 1), 1);
            game.ZoneManager.MoveToHand(probe, 1);
            probe.Grant("Attribute", "战斗", 2);          // 模拟光环授予两个［黑刀］
            Assert.AreEqual(2, probe.GetAttribute("战斗"), "前置：授予账本里确有 2 个战斗（黑刀）");

            var source = game.CardManager.CreateCardInstance(OutlawProbe("T_np62_src", 1, 0, 0), 1);
            var ctx = new EffectValueResolver.ValueContext
            {
                Source = source, Target = probe, ZoneManager = game.ZoneManager, CardManager = game.CardManager,
            };

            Assert.AreEqual(EffectValueResolver.ValueEvalResult.Ok,
                EffectValueResolver.Evaluate("计数:图标:黑刀,白刀:目标", in ctx, out int withGrant, out _),
                "4 段写法应可用");
            Assert.AreEqual(5, withGrant, "4 段（缺省）＝印刷 3 ＋ 授予 2");

            Assert.AreEqual(EffectValueResolver.ValueEvalResult.Ok,
                EffectValueResolver.Evaluate("计数:图标:黑刀,白刀:目标:印刷", in ctx, out int printed, out _),
                "★5 段 `印刷` 应可用");
            Assert.AreEqual(3, printed, "★`印刷` 只数卡面：黑刀 2 + 白刀 1 ＝ 3（授予的 2 个黑刀不算）");

            Assert.AreEqual(EffectValueResolver.ValueEvalResult.Fail,
                EffectValueResolver.Evaluate("计数:图标:黑刀,白刀:本方:印刷", in ctx, out _, out _),
                "★玩家级求和没有『印刷』口径 ⇒ 必须显式失败，不能悄悄退回印刷＋授予");

            Assert.AreEqual(EffectValueResolver.ValueEvalResult.Fail,
                EffectValueResolver.Evaluate("计数:图标:黑刀,白刀:目标:印错", in ctx, out _, out _),
                "★第 5 段拼错 ⇒ 失败（不许静默当成'不用印刷'）");
        }
    }
}
