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
    /// 【JZ 批 C·2026-11-10】跨机制族 8 张 ＋ 本批新增的 3 个原语。
    ///
    /// 本批新增引擎能力（都在**不改默认行为**的前提下增量）：
    ///  · **`KeywordEffects.Slow()` ＋ `SlowKeywordRule`**：迟缓＝"该角色横置进场"，
    ///    判定唯一收口 `ZoneManager.MoveToArea`（`FireMoved` 之后、`EnterTrigger` 之前）；
    ///  · **`PrereqKind.AreaHasOtherFriendlySubCategory`**：本地区有其他本方某类角色（布尔开关）；
    ///  · **`SacrificeChoice` 的 `Args[1]="对手"`**：显式取来源控制者的对手。
    ///
    /// 每条用例注释里标了「负例」＝把哪个守卫改掉会让它变红（《测试规范》§10.3b：假绿唯一解法＝负例）。
    /// </summary>
    public class JZCardBatchCTests : TestRunner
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
            var game = new GameInitializer { DebugSeed = 20261110 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        private static string FirstArea(GameInitializer game)
            => game.AreaManager.GetOrderedAreaUids()[0];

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

        /// <summary>把某玩家手牌压到 n 张（多出来的直接进墓地，不走触发）。</summary>
        private static void TrimHandTo(GameInitializer game, int pid, int n)
        {
            var hand = game.ZoneManager.GetZoneCards(CardZone.Hand, pid);
            for (int i = hand.Count - 1; i >= n && i >= 0; i--)
                game.CardManager.MoveCardToGraveyard(hand[i]);
        }

        // ==================== ① 迟缓原语：进场即横置 ====================

        /// <summary>
        /// 迟缓＝"该角色**横置进场**"（JZ049 卡面括注即定义）。
        ///
        /// 三个判别点：
        ///  · 带迟缓的角色**进地区即横置**（模板固有通道：`KeywordEffects.Slow()` 落在 `ContinuousGrants`）；
        ///  · 不带迟缓的角色进场**不横置**（防止"把进场一律横置"这种假绿写法）；
        ///  · **争夺区→争夺区的机动不重新横置**（不是"进场"）——这条必须是"先重置再移动"才能验：
        ///    若把判定写在 `MoveToArea` 外层（不判 `fromZone != AreaZone`）⇒ 第三条红。
        ///
        /// 负例：把 `SlowKeywordRule.ShouldEnterTapped` 改成 `return false` ⇒ 第一条红；
        /// 改成 `return true` ⇒ 第二条红；去掉 `fromZone != AreaZone` 判据 ⇒ 第三条红。
        /// </summary>
        public void Test迟缓_进场即横置()
        {
            var game = NewGame(areas: 2);
            var a0 = game.AreaManager.GetOrderedAreaUids()[0];
            var a1 = game.AreaManager.GetOrderedAreaUids()[1];

            var slowTmpl = Probe("slow_probe");
            var slow = KeywordEffects.Slow();
            slow.EffectId = "slow_probe_1_Slow";
            slowTmpl.EffectDataList.Add(slow);
            Assert.IsTrue(slowTmpl.HasInherentKeyword(SlowKeywordRule.Keyword),
                "前置：模板固有通道应能识别迟缓（`HasInherentKeyword` 读 ContinuousGrants）");

            var slowCard = OnField(game, slowTmpl, 1, a0);
            Assert.IsTrue(slowCard.IsTapped, "带迟缓的角色进地区即**横置**");

            var plain = OnField(game, Probe("plain_probe"), 1, a0);
            Assert.IsFalse(plain.IsTapped, "没有迟缓的角色进场不横置");

            // 争夺区→争夺区的机动：不是进场 ⇒ 不重新横置
            plain.SetTapped(false);
            game.ZoneManager.MoveToArea(plain, a1, 1);
            Assert.IsFalse(plain.IsTapped, "争夺区→争夺区的机动**不**触发迟缓");

            slowCard.SetTapped(false);                 // 手动重置后跨区机动：同样不该被重新横置
            game.ZoneManager.MoveToArea(slowCard, a1, 1);
            Assert.IsFalse(slowCard.IsTapped, "已重置的迟缓角色机动到另一地区不会被重新横置");
        }

        // ==================== ② JZ049 结构 ====================

        /// <summary>
        /// JZ049 蹒跚行尸「迟缓（该角色横置进场） 进场触发：将目标玩家牌库顶的两张牌置于其墓地。」
        /// 负例：把 `Args` 的 "目标玩家" 改成 "自己" ⇒ 第三条断言红（磨的是发动者而不是选定的玩家）。
        /// </summary>
        public void TestJZ049_结构()
        {
            var t = Load("JZ049_panshanxingshi");

            var slow = FindEffect(t, "JZ049_1_Slow");
            Assert.IsNotNull(slow, "JZ049 应有『迟缓』");
            Assert.AreEqual(EffectTiming.Continuous, slow.Timing, "关键词是持续效果");
            Assert.IsTrue(t.HasInherentKeyword(SlowKeywordRule.Keyword), "迟缓应为**卡面固有**关键词");

            var e = FindEffect(t, "JZ049_2_MillTwoTargetPlayerOnEnter");
            Assert.IsNotNull(e, "JZ049 应有进场触发");
            Assert.AreEqual(EffectTiming.EnterTrigger, e.Timing, "「**进场**触发」");
            Assert.AreEqual(TargetKind.Player, e.Target?.Kind, "目标是**玩家**");
            Assert.AreEqual(1, e.Actions.Count, "只有一个动作");
            Assert.AreEqual(ActionVerb.MillTopToGraveyard, e.Actions[0].Verb, "磨牌动词");
            Assert.AreEqual("2", e.Actions[0].Args[0], "两张");
            Assert.AreEqual("目标玩家", e.Actions[0].Args[1], "「置于**其**墓地」⇒ 磨的是选定玩家");
            Assert.IsFalse(e.Forced, "卡文只写「触发：」⇒ 非强制");
        }

        // ==================== ③ JZ048 持续前提：本地区有其他本方罪犯 ====================

        /// <summary>
        /// JZ048 街头劫匪「持续：**若本地区有其他本方罪犯角色**，则获得［黑星］和+1防御力。」
        ///
        /// 三个判别点：
        ///  · 本地区没有其他罪犯 ⇒ 什么都不给（地区里只有它自己也不行——「**其他**」）；
        ///  · 另一个本方罪犯进场 ⇒ **当场**获得（`FireMoved → ReevaluatePrereqs(双方)` 自动重算）；
        ///  · 那个罪犯被移走 ⇒ **当场**失去（撤销走登记键，不需要卡脚本做事）。
        ///
        /// 负例：把前提 `Kind` 改成 `AreaMarkOwner` ⇒ 第一条就红（判的是地区势力标志）；
        /// 去掉"排除自身"（`ReferenceEquals` 那行）⇒ 第一条红（自己算成"其他"）；
        /// 去掉 `TargetKind.Character` 那道过滤不会变红（本用例没摆暗藏者）——故此处显式加一个暗藏者断言。
        /// </summary>
        [Scenario("SCN-JZ048-LOCAL-CROOK-PREREQUISITE")]
        public void TestJZ048_本地区有其他本方罪犯才获得()
        {
            var game = NewGame(areas: 2);
            var area = FirstArea(game);
            var crook = OnField(game, Load("JZ048_jietoujiefei"), 1, area);
            int baseDefense = crook.CurrentDefense;   // 街头劫匪印刷防御 1（不写死，避免卡面数值改动后假红）

            Assert.IsFalse(crook.HasIcon("黑星"), "前置：本地区没有其他本方罪犯 ⇒ 没有［黑星］");
            Assert.AreEqual(0, crook.GetAttribute("势力"), "前置：势力 +0");

            var other = OnField(game, Probe("JZ048_other", CardCategory.Character, 2, "罪犯"), 1, area);
            Assert.IsTrue(crook.HasIcon("黑星"), "另一个本方罪犯进场 ⇒ 立刻获得［黑星］");
            Assert.AreEqual(1, crook.GetAttribute("势力"), "［黑星］的数值通道：势力 +1");
            Assert.AreEqual(baseDefense + 1, crook.CurrentDefense, "并 +1 防御力");

            game.CardManager.MoveCardToGraveyard(other);
            Assert.IsFalse(crook.HasIcon("黑星"), "那个罪犯离场 ⇒ 立刻失去［黑星］");
            Assert.AreEqual(baseDefense, crook.CurrentDefense, "防御力恢复");

            // "角色"判据：暗藏者不算角色 ⇒ 不算"其他本方罪犯角色"
            var covert = OnField(game, Probe("JZ048_covert", CardCategory.Character, 2, "罪犯"), 1, area);
            covert.SetCovert(true);
            Assert.IsFalse(crook.HasIcon("黑星"), "暗藏者不是「角色」⇒ 不满足前提");

            // 敌方罪犯也不算（"**本方**"）
            covert.SetCovert(false);
            game.CardManager.MoveCardToGraveyard(covert);
            OnField(game, Probe("JZ048_enemy", CardCategory.Character, 2, "罪犯"), 2, area);
            Assert.IsFalse(crook.HasIcon("黑星"), "敌方罪犯不满足「**本方**」");
        }

        // ==================== ④ JZ024 现身触发：对手手牌≤3 ====================

        /// <summary>
        /// JZ024 卡迪纳追迹人「**现身触发：若有敌方玩家的手牌数量少于或等于三张，
        /// 则该玩家牺牲一个本地区的角色。**」
        ///
        /// 两个判别点：
        ///  · 条件成立 ⇒ **对手**（不是自己）牺牲其在**本地区**的角色；
        ///  · 条件不成立（手牌 ≥4）⇒ 什么都不做。
        ///
        /// 负例：把 `Args[1]` 从 `"对手"` 改成 `"自己"` ⇒ 第一条断言红（变成自己牺牲）；
        /// 把条件谓词改成 `Always` ⇒ 第二条断言红。
        /// </summary>
        public void TestJZ024_对手手牌少则牺牲()
        {
            var game = NewGame(areas: 2);
            var area = FirstArea(game);
            var tracer = OnField(game, Load("JZ024_kadinazhuijiren"), 1, area);
            var enemyMine = OnField(game, Probe("JZ024_enemy_char"), 2, area);
            var myChar = OnField(game, Probe("JZ024_my_char"), 1, area);

            var e = FindEffect(Load("JZ024_kadinazhuijiren"), "JZ024_1_UncoverForceSacrificeIfFewHands");
            Assert.IsNotNull(e, "JZ024 应有现身触发");
            Assert.AreEqual(EffectTiming.UncoverTrigger, e.Timing, "「**现身**触发」");

            // 条件不成立：对手手牌 4 张
            TrimHandTo(game, 2, 3);
            Assert.AreEqual(3, game.ZoneManager.GetZoneCards(CardZone.Hand, 2).Count,
                "前置：对手手牌压到 3 张（条件成立）");
            // 再抽一张 → 4 张 ⇒ 条件不成立
            game.TurnManager.DrawCardsForPlayer(2, 1);
            Assert.AreEqual(4, game.ZoneManager.GetZoneCards(CardZone.Hand, 2).Count, "前置：对手 4 张手牌");

            game.EffectEngine.ResolveEffect(e, tracer, null, area);
            SettleAll(game);
            Assert.AreEqual(CardZone.AreaZone, enemyMine.CurrentZone, "手牌 4 张 ⇒ 条件不成立，对手角色不动");

            // 条件成立：手牌 3 张
            TrimHandTo(game, 2, 3);
            game.EffectEngine.ResolveEffect(e, tracer, null, area);
            SettleAll(game);

            Assert.AreEqual(CardZone.Graveyard, enemyMine.CurrentZone, "手牌 ≤3 ⇒ **对手**牺牲其在本地区的角色");
            Assert.AreEqual(CardZone.AreaZone, myChar.CurrentZone, "本方角色不受影响（「该玩家」＝对手）");
        }

        // ==================== ⑤ JZ064 双入口触发 ====================

        /// <summary>
        /// JZ064 幽灵鲸「灵体 触发：当**另一个**本方灵体角色进场**或**一张本方灵体角色牌被封印时，
        /// 将你牌库底的一张牌置于手中。」
        ///
        /// 判别点：一个动作两个入口 ⇒ **两条** `EffectData`（`Timing` 只能填一个）；
        /// 进场那条必须 `EventCardExcludeSelf`（「**另一个**」）；封印那条**同样**要排除自身
        /// （2026-11-26 用户裁定：“效果要求**其他**卡被封印，自己被封印不能触发”）。
        /// 负例：把封印那条的 `Timing` 也写成 `EnterTriggerOther` ⇒ 第一条断言红（缺 OnSealed 入口）。
        /// </summary>
        public void TestJZ064_结构()
        {
            var t = Load("JZ064_youlingjing");
            Assert.IsTrue(t.HasInherentKeyword("灵体"), "幽灵鲸自身是灵体");

            var enter = FindEffect(t, "JZ064_2_SelfTriggerOnOtherSpiritEnter");
            Assert.IsNotNull(enter, "应有『另一个本方灵体角色进场』入口");
            Assert.AreEqual(EffectTiming.EnterTriggerOther, enter.Timing, "旁观者视角的进场触发");
            Assert.AreEqual("本方", enter.EventCardRelation, "「**本方**」");
            Assert.IsTrue(enter.EventCardExcludeSelf, "「**另一个**」⇒ 排除自身");
            Assert.IsTrue(enter.EventCardFilter.Contains("关键字:灵体"), "按关键字筛灵体");
            Assert.IsTrue(enter.EventCardFilter.Contains("类别:角色"), "只算角色");
            Assert.AreEqual(ActionVerb.DrawFromBottom, enter.Actions[0].Verb, "牌库底（不是 Draw）");
            Assert.AreEqual("1", enter.Actions[0].Args[0], "一张");

            var sealedE = FindEffect(t, "JZ064_3_SelfTriggerOnOwnSpiritSealed");
            Assert.IsNotNull(sealedE, "应有『本方灵体角色牌被封印』入口");
            Assert.AreEqual(EffectTiming.OnSealedOther, sealedE.Timing, "旁观封印时机，共用原封印广播");
            // 【2026-11-26 用户裁定】"JZ064 的效果要求**其他**卡被封印，自己被封印是不能触发的"
            // ⇒ 封印那条也要排除自身（旧口径"没有『另一个』的要求"已被推翻）。
            Assert.IsTrue(sealedE.EventCardExcludeSelf, "封印那条同样要求「其他」卡（自封不触发）");
            Assert.IsFalse(sealedE.ObserveSelfSealOnField,
                "`ObserveSelfSealOnField` 必须撤掉——它唯一的用途就是放行自封");
            Assert.AreEqual(ActionVerb.DrawFromBottom, sealedE.Actions[0].Verb, "同一动作");
        }

        // ==================== ⑥ JZ041 宿主受伤 → 额外创伤 ====================

        /// <summary>
        /// JZ041 衰败之环「结附于目标角色 进场触发：预测2。
        /// 触发：**每当受到此结附的角色受到伤害时**，对该角色额外造成1点创伤。」
        ///
        /// 判别点：伤害那句必须 `EventCardIsAttachHost`（宿主）＋ `TargetIsEventCard`（作用对象＝受损的宿主），
        /// 且只挂 `OnDamaged`（**不含** `OnTrauma`，否则自己的创伤会自激）。
        /// 负例：把 `EventCardIsAttachHost` 去掉 ⇒ 收不到（任何角色受伤都会触发，第二条断言会红）；
        /// 把 `Timing` 改成 `OnTrauma` ⇒ 第一条（打伤害时就该追加创伤）红。
        /// </summary>
        public void TestJZ041_宿主受伤追加创伤()
        {
            var game = NewGame(areas: 2);
            var area = FirstArea(game);
            var host = OnField(game, Probe("JZ041_host", CardCategory.Character, 5), 1, area);

            var ringTmpl = Load("JZ041_shuaibaizhihuan");
            var ring = game.CardManager.CreateCardInstance(ringTmpl, 1);
            game.ZoneManager.AttachAndRegister(ring, host, area);
            AssertAttached(ring, host);

            var dmg = new EffectData
            {
                EffectId = "T_JZ041_dmg",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.DealDamage, Args = new Array<string> { "1" } },
                },
            };
            int before = host.Damage;
            game.EffectEngine.ResolveEffect(dmg, host, host, area);
            SettleAll(game);

            Assert.AreEqual(before + 1, host.Damage, "前置：先吃到 1 点伤害");
            Assert.AreEqual(1, host.Trauma, "受到伤害后**额外**追加 1 点创伤（衰败之环）");

            // 只对宿主生效：另一个角色受伤不追加创伤
            var bystander = OnField(game, Probe("JZ041_bystander", CardCategory.Character, 5), 1, area);
            game.EffectEngine.ResolveEffect(dmg, host, bystander, area);
            SettleAll(game);
            Assert.AreEqual(0, bystander.Trauma, "非宿主受伤不触发衰败之环");
        }

        public void TestJZ041_LethalHitDoesNotDamageGraveyard()
        {
            var g = NewGame();
            var host = OnField(g, Probe("fragile", CardCategory.Character, 1), 1, FirstArea(g));
            var ring = g.CardManager.CreateCardInstance(Load("JZ041_shuaibaizhihuan"), 1);
            g.ZoneManager.AttachAndRegister(ring, host, FirstArea(g));
            AssertAttached(ring, host);
            g.CardManager.DealDamageFrom(ring, host, 1);
            Assert.AreEqual(CardZone.Graveyard, host.CurrentZone);
            Assert.IsFalse(g.StackManager.IsEmpty, "受伤触发已入栈");
            SettleAll(g);
            Assert.AreEqual(0, host.Trauma, "宿主已经死亡，不能向墓地中的卡追加创伤");
        }

        public void TestJZ041_ReenteredHostDoesNotInheritOldHit()
        {
            var g = NewGame();
            var host = OnField(g, Probe("blink", CardCategory.Character, 5), 1, FirstArea(g));
            var ring = g.CardManager.CreateCardInstance(Load("JZ041_shuaibaizhihuan"), 1);
            g.ZoneManager.AttachAndRegister(ring, host, FirstArea(g));
            g.CardManager.DealDamageFrom(ring, host, 1);
            Assert.IsFalse(g.StackManager.IsEmpty);
            int old = host.VersionId;
            g.ZoneManager.MoveToHand(host, 1);
            g.ZoneManager.MoveToArea(host, FirstArea(g), 1);
            Assert.IsTrue(host.VersionId != old);
            SettleAll(g);
            Assert.AreEqual(0, host.Trauma, "回手再进场已是新版本");
        }

        private static void AssertAttached(CardInstance ring, CardInstance host)
        {
            Assert.AreEqual(host, ring.AttachedTo, "前置：衰败之环应结附在宿主上");
        }

        // ==================== ⑦ JZ053 结构 ====================

        /// <summary>
        /// JZ053 尸舞舒拉密兹「进场触发：将你墓地中的目标【死】角色牌置于你的手中。」
        /// 负例：把 `Filter` 的「领域:死亡」写成「领域:死」⇒ 候选恒空（`TryParseDomain` 只认全名）。
        /// </summary>
        public void TestJZ053_结构()
        {
            var t = Load("JZ053_shiwushulamizi");
            var e = FindEffect(t, "JZ053_1_DeathCharacterFromGraveToHand");
            Assert.IsNotNull(e, "JZ053 应有进场触发");
            Assert.AreEqual(EffectTiming.EnterTrigger, e.Timing, "「**进场**触发」");
            Assert.AreEqual(TargetKind.Graveyard, e.Target?.Kind, "目标在**墓地**");
            Assert.IsTrue(e.Target.Restrictions.Contains(TargetRestriction.Friendly), "「**你**墓地中的」");
            Assert.AreEqual("角色", e.Target.Param, "「…的**角色牌**」");
            Assert.AreEqual("领域:死亡", e.Target.Filter, "【死】领域必须写全名「死亡」");
            Assert.AreEqual(ActionVerb.MoveToZone, e.Actions[0].Verb, "移回");
            Assert.AreEqual("手牌", e.Actions[0].Args[1], "置于**你的手中**");
        }

        // ==================== ⑧ JZ062 结构 ====================

        /// <summary>
        /// JZ062 幻境之茧「不能移动 进场触发：从你的牌库中寻找一张费用≤3 的非人类【紫】角色牌，
        /// 将该牌封印在幻境之茧上，然后洗牌。」
        /// 负例：把 `!子类别:人类` 的 `!` 去掉 ⇒ 变成"必须是人类"（负例可另写一条行为用例，本处先钉结构）。
        /// </summary>
        [Scenario("SCN-JZ062-STATIC-CANNOT-MOVE")]
        public void TestJZ062_结构()
        {
            var t = Load("JZ062_huanjingzhijian");

            var mv = FindEffect(t, "JZ062_1_CannotMove");
            Assert.IsNotNull(mv, "JZ062 应有『不能移动』");
            Assert.AreEqual(EffectTiming.Continuous, mv.Timing,
                "静止规则必须挂 Continuous（写 Static ⇒ 恒空、静默失效）");
            Assert.AreEqual(StaticKind.CannotMoveWhileUnattached, mv.StaticEffects[0].Kind, "不能移动的静止种类");
            Assert.AreEqual(CardCategory.Character, t.CategoryFlag, "幻境之茧是**角色**卡（category=1，子类别 梦境）");

            var e = FindEffect(t, "JZ062_2_EnterSearchPurpleNonHumanSealSelf");
            Assert.IsNotNull(e, "应有进场检索");
            Assert.AreEqual(EffectTiming.EnterTrigger, e.Timing, "「**进场**触发」");
            Assert.IsTrue(e.RequireSourceVersionUnchanged, "把牌库牌封印到自身 ⇒ 自身失效则不结算");
            var args = e.Actions[0].Args;
            Assert.AreEqual(ActionVerb.Search, e.Actions[0].Verb, "检索");
            Assert.IsTrue(args[0].Contains("费用<=3"), "「印刷费用小于或等于3费」");
            Assert.IsTrue(args[0].Contains("!子类别:人类"), "「**非**人类」（段前缀 `!`＝取反）");
            Assert.IsTrue(args[0].Contains("颜色:紫"), "【紫】");
            Assert.IsTrue(args[0].Contains("类别:角色"), "角色牌");
            Assert.AreEqual("封印", args[1], "去向＝封印");
            Assert.AreEqual("自身", args[2], "封印在**自己**身上");
        }

        // ==================== ⑨ JZ075 结附城市地区 → 略过调查对抗 ====================

        /// <summary>
        /// JZ075 群众歇斯底里「结附于目标**城市**地区。持续：**只要未横置**，
        /// 受此结附的地区略过调查对抗步骤。」
        ///
        /// 三个判别点：
        ///  · 结附目标＝地区，且"城市"由 `PlayAreaSubCategory` 承担（打出/结附的是同一个 UID）；
        ///  · 未横置 ⇒ 该地区的**调查**步骤被跳过（`IsAreaCombatSkipped`），**战斗/势力**不受影响；
        ///  · 横置 ⇒ 立刻失效（`TappedChanged → ReevaluatePrereqs`）；重置 ⇒ 立刻恢复。
        ///
        /// 负例：把前提 `SelfUntapped` 去掉 ⇒ 第二条断言红（横置了还在跳）；
        /// 把 `StaticEffects` 删掉 ⇒ 第一条断言红。
        /// </summary>
        [Scenario("SCN-JZ075-UNTAPPED-SKIP-INVESTIGATION")]
        public void TestJZ075_未横置则略过调查()
        {
            var game = NewGame(areas: 2);
            var area = FirstArea(game);

            var tmpl = Load("JZ075_qunzhongxiesidili");
            var e = FindEffect(tmpl, "JZ075_1_SkipInvestigationWhileUntapped");
            Assert.IsNotNull(e, "JZ075 应有持续效果");
            Assert.AreEqual("城市", e.PlayAreaSubCategory, "「结附于目标**城市**地区」");
            Assert.AreEqual(PrereqKind.SelfUntapped, e.PrereqSpec?.Kind, "「**只要未横置**」");
            Assert.AreEqual(StaticKind.SkipAreaCombat, e.StaticEffects[0].Kind, "略过对抗");
            Assert.AreEqual("调查", e.StaticEffects[0].Param, "只略过**调查**");

            var card = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.AttachAndRegister(card, null, area);
            Assert.IsFalse(card.IsTapped, "前置：未横置");

            Assert.IsTrue(game.TurnManager.IsAreaCombatSkipped(CombatManager.CombatType.Investigation, area),
                "未横置 ⇒ 该地区略过**调查**对抗");
            Assert.IsFalse(game.TurnManager.IsAreaCombatSkipped(CombatManager.CombatType.Strength, area),
                "只影响调查，战斗照常");

            card.SetTapped(true);
            Assert.IsFalse(game.TurnManager.IsAreaCombatSkipped(CombatManager.CombatType.Investigation, area),
                "横置 ⇒ 立刻失效");

            card.SetTapped(false);
            Assert.IsTrue(game.TurnManager.IsAreaCombatSkipped(CombatManager.CombatType.Investigation, area),
                "重置 ⇒ 立刻恢复");
        }
    }
}
