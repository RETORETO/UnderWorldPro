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
    /// 【NP76/NP77/NP78·2026-11-21】CQ015 元屠、阿鼻双剑验收。
    ///
    /// <para>守六件事：</para>
    /// <list type="number">
    /// <item>结构：持续授予宿主 ［黑刀］×2（Icon ＋ 战斗两条通道）与创伤×2；`GrantedAbility` 的两段代价与动作链参数；</item>
    /// <item>授予生效：结附后宿主确实拿到黑刀2/战力+2/创伤2，且激活候选里多了这条能力；</item>
    /// <item>发动成功：宿主横置、**双剑回其拥有者手中**（不是宿主回手）、目标被消灭；</item>
    /// <item>检索：从**被消灭角色的控制者**的墓地里找出**同名**角色牌，封印到**发动者的**秘社；
    ///       不同名的角色牌**不**被封印（证明 `同名` 段有约束力）；</item>
    /// <item>拒绝：宿主**已横置**时不能发动（用户 2026-11-21 裁定：横置对附属同样有意义、已横置不能发动）；</item>
    /// <item>拒绝：代价对象（双剑）已不在场时不能发动（NP76 前置门禁）。</item>
    /// </list>
    /// </summary>
    public class Cq015BladesNp76Tests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";
        private const string AbilityId = "CQ015_G_HostActivatedSlayAndSeal";

        // ==================== rig ====================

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

        private static PlayerCardData LoadCq(string name)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(CqDir + name + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static PlayerCardData Probe(string uid, CardCategory cat, int cost, string name = null)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = name ?? ("探针_" + uid),
                Cost = cost,
                CategoryFlag = cat,
                Defense = (cat & CardCategory.Character) != 0 ? 3 : 0,
                Colors = new Array<CardColor>(),
                SubCategories = new Array<string>(),
                MagicDomains = new Array<MagicDomain>(),
            };
            t._effectsInjected = true;
            return t;
        }

        private static string FirstArea(GameInitializer g) => g.AreaManager.GetOrderedAreaUids()[0];

        /// <summary>把 CQ015 真正结附到宿主上并注册持续效果（只 MoveToAttachedZone 不会置 `IsAttached`）。</summary>
        private static CardInstance AttachSword(GameInitializer g, CardInstance host, int owner)
        {
            var sword = g.CardManager.CreateCardInstance(LoadCq("CQ015_yuantuabishuangjian"), owner);
            sword.IsAttached = true;
            sword.AttachedTo = host;
            host.AttachedCards.Add(sword);
            g.ZoneManager.MoveToAttachedZone(sword, host.ZoneDetailId ?? FirstArea(g), owner);
            g.EffectEngine.RegisterPersistent(sword);
            return sword;
        }

        private static CardInstance CouncilOf(GameInitializer g, int playerId)
        {
            var cards = g.ZoneManager.GetZoneCards(CardZone.CouncilZone, playerId);
            return cards != null && cards.Count > 0 ? cards[0] : null;
        }

        private static EffectData FindAbility(CardInstance host)
        {
            foreach (var e in ActivateEligibility.GetAllActivateAbilities(host))
                if (e != null && e.EffectId == AbilityId) return e;
            return null;
        }

        /// <summary>激活只把能力压进堆叠；用 Pass 推进到结算完毕（双方都让过）。</summary>
        private static void Settle(GameInitializer g)
        {
            for (int i = 0; i < 12 && !g.StackManager.IsEmpty; i++)
                g.TurnManager.Pass(g.TurnManager.PriorityPlayerId);
        }

        // ==================== 结构 ====================

        [Scenario("SCN-CQ015-STRUCT")]
        public void TestCQ015结构_授予内容与能力代价()
        {
            var tmpl = LoadCq("CQ015_yuantuabishuangjian");
            Assert.IsNotNull(tmpl, "CQ015 模板应能加载");

            EffectData grant = null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == "CQ015_2_GrantBladesAndAbility") grant = e;
            Assert.IsNotNull(grant, "应有一条「授予宿主」的持续效果");
            Assert.IsTrue(grant.GrantToHost, "★授予落点＝宿主（结附的角色），不是来源卡自己");
            Assert.IsTrue(grant.Scope == ZoneScope.AttachTarget, "生效区＝结附区");

            // 黑刀×2 两条通道都写；创伤2 走属性通道（与 LC025 同款）
            int iconBlack = 0, attrCombat = 0, attrTrauma = 0;
            foreach (var gr in grant.ContinuousGrants)
            {
                if (gr == null) continue;
                if (gr.Kind == "Icon" && gr.Value == "黑刀") iconBlack += gr.Amount;
                if (gr.Kind == "Attribute" && gr.Value == "战斗") attrCombat += gr.Amount;
                if (gr.Kind == "Attribute" && gr.Value == "创伤") attrTrauma += gr.Amount;
            }
            Assert.AreEqual(2, iconBlack, "★［黑刀］×2（不是 ×1）");
            Assert.AreEqual(2, attrCombat, "★［黑刀］的数值侧＝战斗 +2");
            Assert.AreEqual(2, attrTrauma, "★创伤 2（属性通道，与 LC025 同口径）");

            var ab = grant.GrantedAbility;
            Assert.IsNotNull(ab, "★应声明运行期授予的激活能力（K13 通道）");
            Assert.AreEqual(AbilityId, ab.EffectId, "能力 Id");
            Assert.AreEqual("行动", ab.ActivateWindow, "卡文「行动」");
            Assert.IsTrue(ab.ActivateCondition.Contains("横置本角色"), "★代价之一：横置宿主");
            Assert.IsTrue(ab.ActivateCondition.Contains("移回拥有者手中"), "★代价之二：把双剑移回手中");
            Assert.AreEqual("授予源", ab.ActivateCostSubject,
                "★移回的对象是**授予源**（双剑自己），不是宿主——缺了这格会把宿主移回手牌");
            Assert.AreEqual(2, ab.Actions.Count, "动作链＝消灭 + 检索");
            Assert.IsTrue(ab.Actions[0].Verb == ActionVerb.Destroy, "第一步＝消灭目标");
            Assert.IsTrue(ab.Actions[1].Verb == ActionVerb.Search, "第二步＝检索");
            Assert.AreEqual("牌库,手牌,墓地", ab.Actions[1].Args[3], "★检索范围＝三区并集");
            Assert.AreEqual("本方秘社", ab.Actions[1].Args[2], "★封印落点＝本方秘社（Q4：发动者的秘社）");
            Assert.AreEqual("上一条动作卡控制者", ab.Actions[1].Args[4], "★检索者＝被消灭角色的控制者");
            Assert.IsTrue(ab.Actions[1].Args[0].Contains("同名"), "★筛选含「同名」动态段");
            Assert.AreEqual("至多3", ab.Actions[1].Args[6], "至多三张");
        }

        // ==================== 授予生效 ====================

        [Scenario("SCN-CQ015-GRANT")]
        public void TestCQ015结附后宿主获得黑刀与创伤与能力()
        {
            var g = NewGame();
            var host = g.CardManager.CreateCardInstance(Probe("TEST_HOST", CardCategory.Character, 2), 1);
            g.ZoneManager.MoveToArea(host, FirstArea(g), 1);
            g.EffectEngine.RegisterPersistent(host);
            int baseStr = host.CurrentStrength;

            AttachSword(g, host, 1);

            Assert.IsTrue(host.HasIcon("黑刀"), "★宿主获得［黑刀］");
            Assert.AreEqual(2, IconCountRule.CountOnCard(host, "黑刀"), "★黑刀数量＝2");
            Assert.AreEqual(baseStr + 2, host.CurrentStrength, "★战力 +2（图标的存在性≠数值，两条通道都要授）");
            Assert.IsTrue(host.GrantedAttributes.TryGetValue("创伤", out int trauma) && trauma == 2,
                "★创伤 2（属性通道）");
            Assert.IsNotNull(FindAbility(host), "★宿主的激活候选里出现「行动，横置，移回手中：…」这条能力");
        }

        // ==================== 发动 ====================

        [Scenario("SCN-CQ015-ACTIVATE")]
        public void TestCQ015发动_宿主横置双剑回手并封印同名()
        {
            var g = NewGame();

            // P1：宿主 + 双剑
            var host = g.CardManager.CreateCardInstance(Probe("TEST_HOST2", CardCategory.Character, 2), 1);
            g.ZoneManager.MoveToArea(host, FirstArea(g), 1);
            g.EffectEngine.RegisterPersistent(host);
            var sword = AttachSword(g, host, 1);

            // P2：一个将被消灭的角色 + 墓地里两张同名、一张不同名
            var victim = g.CardManager.CreateCardInstance(
                Probe("TEST_VICTIM", CardCategory.Character, 1, "牺牲者"), 2);
            g.ZoneManager.MoveToArea(victim, FirstArea(g), 2);

            var sameA = g.CardManager.CreateCardInstance(
                Probe("TEST_SAME_A", CardCategory.Character, 1, "牺牲者"), 2);
            var sameB = g.CardManager.CreateCardInstance(
                Probe("TEST_SAME_B", CardCategory.Character, 1, "牺牲者"), 2);
            var other = g.CardManager.CreateCardInstance(
                Probe("TEST_OTHER", CardCategory.Character, 1, "别的人"), 2);
            g.ZoneManager.MoveToGraveyard(sameA, 2);
            g.ZoneManager.MoveToGraveyard(sameB, 2);
            g.ZoneManager.MoveToGraveyard(other, 2);

            var council = CouncilOf(g, 1);
            Assert.IsNotNull(council, "前置：P1 有秘社卡（封印落点）");
            int sealedBefore = council.SealedCards?.Count ?? 0;

            var ability = FindAbility(host);
            Assert.IsNotNull(ability, "前置：能力已在候选里");

            bool ok = g.EffectEngine.ActivateAbility(host, ability, victim);
            Assert.IsTrue(ok, "★能力应能发动（宿主未横置、双剑在场、目标合法）");
            Settle(g);   // 激活只入堆叠，动作在结算时才跑

            Assert.IsTrue(host.IsTapped, "★「横置」作用于**宿主**");
            Assert.IsTrue(sword.CurrentZone == CardZone.Hand, "★双剑移回**其拥有者手中**（不是宿主回手、不是进墓地）");
            // 只断言"已不在争夺区"：被消灭的那张进墓地后**自己也是同名牌**，会被后面的检索一并封印
            // （`牌库,手牌,墓地` 三区并集，卡文没有排除它）⇒ 不能用 `CurrentZone==Graveyard` 当死亡判据。
            Assert.IsTrue(victim.CurrentZone != CardZone.AreaZone, "★目标角色被消灭（已离开争夺区）");

            int sealedAfter = council.SealedCards?.Count ?? 0;
            Assert.AreEqual(sealedBefore + 3, sealedAfter,
                "★三张**同名**角色牌被封印到**发动者的**秘社上——墓地里的两张 ＋ **刚被消灭的那张自己**"
                + "（它此刻已在墓地，卡文没排除它；不同名那张不封）");
            Assert.IsTrue(council.SealedCards.Contains(sameA) && council.SealedCards.Contains(sameB),
                "★被封的包含墓地里那两张同名牌");
            Assert.IsTrue(council.SealedCards.Contains(victim),
                "★被消灭的那张自身也被封印（三区并集含墓地，`同名` 对它自己成立）");
            Assert.IsFalse(council.SealedCards.Contains(other), "★不同名的角色牌不该被封印");
        }

        [Scenario("SCN-CQ015-TAPPED")]
        public void TestCQ015宿主已横置_不能发动()
        {
            var g = NewGame();
            var host = g.CardManager.CreateCardInstance(Probe("TEST_HOST3", CardCategory.Character, 2), 1);
            g.ZoneManager.MoveToArea(host, FirstArea(g), 1);
            g.EffectEngine.RegisterPersistent(host);
            var sword = AttachSword(g, host, 1);

            var victim = g.CardManager.CreateCardInstance(
                Probe("TEST_VICTIM2", CardCategory.Character, 1, "牺牲者"), 2);
            g.ZoneManager.MoveToArea(victim, FirstArea(g), 2);

            var ability = FindAbility(host);
            host.SetTapped(true);   // 手动先横置

            bool ok = g.EffectEngine.ActivateAbility(host, ability, victim);
            Assert.IsFalse(ok, "★宿主已横置 ⇒ 不能发起「横置本角色」的能力（用户 2026-11-21 裁定）");
            Assert.IsTrue(sword.CurrentZone == CardZone.AttachedZone, "被拒绝时代价一分未付：双剑仍在结附区");
            Assert.IsFalse(victim.IsDying || victim.CurrentZone == CardZone.Graveyard, "被拒绝时目标不该被消灭");
        }

        [Scenario("SCN-CQ015-COST-GONE")]
        public void TestCQ015双剑离场_能力被收回()
        {
            var g = NewGame();
            var host = g.CardManager.CreateCardInstance(Probe("TEST_HOST4", CardCategory.Character, 2), 1);
            g.ZoneManager.MoveToArea(host, FirstArea(g), 1);
            g.EffectEngine.RegisterPersistent(host);
            var sword = AttachSword(g, host, 1);

            Assert.IsNotNull(FindAbility(host), "前置：结附期间能力在候选里");

            // 双剑离场（回手）⇒ 授予失效，能力随授予一起收回
            g.ZoneManager.MoveToHand(sword, 1);

            Assert.IsNull(FindAbility(host),
                "★双剑离场 ⇒ 授予的能力被收回（候选里不再出现）——也就没有「代价付了却无源」的窗口");
        }
    }
}
