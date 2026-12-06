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
    /// 【XQ 卡效果·批 C1】结附 / 持续授予族（2026-10-31）。
    /// 这一批的**同一组原语**＝"结附 + 给宿主持续加成"（`Scope=AttachTarget` + `GrantToHost`），
    /// 外加两个本批暴露的小件：
    ///   · `KeywordEffects.Withdraw()` 的生效区修复（原写死 `AreaZone`，结附类附属全失效）；
    ///   · `TargetSpec.ExcludeAttachHost`（「结附在**另一个**目标角色上」）；
    ///   · `ActionVerb.Attach` 支持**重新结附**（摘旧宿主 + `AttachAndRegister`）。
    ///
    /// 覆盖：XQ014 鲜血、XQ042 幻华、XQ047 防弹战术背心。
    ///
    /// ⚠ 本批纪律（同批 A/B）：真实 `.tres` 加载；先证"该发生的发生了"；不拿 `PlayCard` 返回值当效果证据；
    /// 筛选类必须构造"只有一个候选且它不该被选中"的场合。
    /// </summary>
    public class XQCardBatchC1Tests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/XQ/";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261103 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            return game;
        }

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
                    UID = $"T_xqc_asset_{pid}_{i}", CardName = $"探针资产_{pid}_{i}",
                    Cost = 0, CategoryFlag = CardCategory.Attachment, Defense = -1,
                };
                assetTpl.Colors.Add(color);
                assetTpl._effectsInjected = true;
                var asset = game.CardManager.CreateCardInstance(assetTpl, pid);
                game.ZoneManager.MoveToAsset(asset, pid);
            }
        }

        /// <summary>
        /// 推堆叠：固定次数让过（与 `P3DeathSealTests` 同款写法）。
        /// ⚠ 不要加"条数没变就 break"的早退——响应窗口是**双方各自让过**才结算，
        /// 单方 Pass 之后条数本来就不变（XQ042 曾因此假失败：进场触发已入栈却没被结算）。
        /// </summary>
        private static void ResolveStack(GameInitializer game)
        {
            for (int i = 0; i < 12 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        private static CardInstance CardInHand(GameInitializer game, string uid, int pid)
        {
            var c = game.CardManager.CreateCardInstance(Load(uid), pid);
            game.ZoneManager.MoveToHand(c, pid);
            return c;
        }

        // ==================== ① XQ014 鲜血（结附吸血鬼角色 · 给宿主 +1 防御与［黑刀］） ====================

        /// <summary>结构：打出目标＝**吸血鬼角色**（当前子类别口径）；持续授予**给宿主**，防御与图标两条通道都写。</summary>
        public void TestXQ014_结构_结附吸血鬼并给宿主加成()
        {
            var tmpl = Load("XQ014_xianxue");
            Assert.IsNotNull(tmpl.TargetRules, "XQ014 应声明打出目标规则");
            Assert.AreEqual(1, tmpl.TargetRules.Count, "只有一条目标规则：吸血鬼角色");
            Assert.AreEqual(TargetKind.Character, tmpl.TargetRules[0].Kind, "目标＝角色");
            Assert.IsTrue(tmpl.TargetRules[0].Restrictions.Contains(TargetRestriction.CurrentSubCategory),
                "『吸血鬼』读**当前**子类别（被初拥改写成的吸血鬼也算）");
            Assert.AreEqual("吸血鬼", tmpl.TargetRules[0].Param, "筛选参数＝吸血鬼");

            var e = Find(tmpl, "XQ014_A_GrantHostDefenseAndBlade");
            Assert.IsNotNull(e, "XQ014 应有持续授予效果");
            Assert.AreEqual(EffectTiming.Continuous, e.Timing, "持续效果");
            Assert.AreEqual(ZoneScope.AttachTarget, e.Scope, "结附类附属的生效区＝附属区");
            Assert.IsTrue(e.GrantToHost, "**授予结附的角色**（不是本卡自己）");

            bool hasDef = false, hasIcon = false;
            foreach (var g in e.ContinuousGrants)
            {
                if (g == null) continue;
                if (g.Kind == "Attribute" && g.Value == "防御" && g.Amount == 1) hasDef = true;
                if (g.Kind == "Icon" && g.Value == "黑刀") hasIcon = true;
            }
            Assert.IsTrue(hasDef, "『+1 防御力』必须落成 Attribute 授予");
            Assert.IsTrue(hasIcon, "『［黑刀］』必须落成 Icon 授予（只写 Attribute 战斗会漏掉图标类判定）");
        }

        /// <summary>行为：结附到吸血鬼角色上 ⇒ 宿主的当前防御 +1 且获得［黑刀］。</summary>
        [Scenario("SCN-XQ014-ADMISSION-F98CDDD01A")]
        public void TestXQ014_结附后宿主获得防御与黑刀()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Blue, 5);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            var vamp = OnField(game, Probe("T_xqc_014_vamp", defense: 2, "吸血鬼"), 2, a0);
            int defBefore = vamp.CurrentDefense;
            Assert.IsFalse(vamp.HasIcon("黑刀"), "前置：宿主本来没有［黑刀］");

            var card = CardInHand(game, "XQ014_xianxue", 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, null, vamp.UID),
                "前置：结附于吸血鬼角色应能打出（费用 1 / 蓝 已备齐、目标已传）");
            ResolveStack(game);

            Assert.AreEqual(defBefore + 1, vamp.CurrentDefense, "**受此结附的角色 +1 防御力**");
            Assert.IsTrue(vamp.HasIcon("黑刀"), "**受此结附的角色获得［黑刀］**");
        }

        /// <summary>
        /// **决定性负例**：场上只有**非吸血鬼**角色 ⇒ 没有合法目标（若枚举被忽略，它会成为目标）。
        /// </summary>
        [Scenario("SCN-XQ014-ADMISSION-3BDAEEF821")]
        public void TestXQ014_非吸血鬼不是合法目标()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Blue, 5);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            var human = OnField(game, Probe("T_xqc_014_human", defense: 2, "人类"), 2, a0);
            int defBefore = human.CurrentDefense;

            var card = CardInHand(game, "XQ014_xianxue", 1);
            bool played = game.PlayerActionService.PlayCard(1, card.UID, null, human.UID);
            ResolveStack(game);

            Assert.AreEqual(defBefore, human.CurrentDefense,
                "**非吸血鬼角色不该被结附**（否则说明『吸血鬼』筛选被忽略）");
            Assert.IsFalse(human.HasIcon("黑刀"), "也不该获得［黑刀］");
            // 打出本身可能因"无合法目标"被拒绝，也可能因其它门禁被拒绝 —— 两种都不影响上面的断言。
            _ = played;
        }

        // ==================== ② XQ042 幻华（结附地区 · 撤回 · 进场抓牌） ====================

        /// <summary>结构：结附地区；撤回词条已登记；进场触发抓一张牌。</summary>
        public void TestXQ042_结构_撤回与进场抓牌()
        {
            var tmpl = Load("XQ042_huanhua");
            Assert.AreEqual(1, tmpl.TargetRules.Count, "只有一条目标规则");
            Assert.AreEqual(TargetKind.Area, tmpl.TargetRules[0].Kind, "卡文『结附于目标地区』");

            var w = Find(tmpl, "XQ042_A_Withdraw");
            Assert.IsNotNull(w, "撤回词条必须由卡脚本登记（.tres 只放文本）");
            Assert.AreEqual(ZoneScope.Specified, w.Scope,
                "**撤回不得写死 AreaZone**：结附类附属在 AttachedZone，写死会让关键词授不上（本批修的既有缺陷）");


            var enter = Find(tmpl, "XQ042_B_EnterDrawOne");
            Assert.IsNotNull(enter, "应有『进场触发：抓一张牌』");
            Assert.AreEqual(EffectTiming.EnterTrigger, enter.Timing, "进场触发");
            Assert.AreEqual(ActionVerb.Draw, enter.Actions[0].Verb, "动作＝抓牌");
            Assert.AreEqual("1", enter.Actions[0].Args[0], "抓 1 张");
        }

        /// <summary>
        /// 行为：打出结附到地区 ⇒ **撤回关键词真的授上了**（这是本批修复的核心：原先写死 AreaZone ⇒ 授不上），
        /// 且抓了一张牌（用牌库数下降来验，手牌数会被"打出消耗 1 张"抵消）。
        /// </summary>
        [Scenario("SCN-XQ042-ADMISSION-17F5CDF050")]
        public void TestXQ042_结附后获得撤回并抓牌()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Purple, 5);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            var card = CardInHand(game, "XQ042_huanhua", 1);
            int deckBefore = game.ZoneManager.GetZoneCards(CardZone.Deck, 1).Count;

            Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, a0, null),
                "前置：结附于地区应能打出（费用 1 / 紫 已备齐、目标已传）");
            ResolveStack(game);

            Assert.AreEqual(CardZone.AttachedZone, card.CurrentZone, "结附地区的附属落在附属区");
            // ⚠ 必须断言 HasKeyword（运行期授予账本），不能用 HasActiveKeyword：
            // 后者会回落到 PlayerTemplate.HasInherentKeyword（直接扫模版 ContinuousGrants，**与生效区无关**）
            // ⇒ 把 Scope 写死回 AreaZone 时照样绿（本批负例实测过，是假绿）。
            Assert.IsTrue(card.HasKeyword("撤回"),
                "**撤回关键词必须真的登记进运行期授予账本**（修复前：Withdraw 写死 AreaZone ⇒ ScopeMatchesZone(AttachedZone)=false ⇒ 不登记）");
            Assert.AreEqual(deckBefore - 1, game.ZoneManager.GetZoneCards(CardZone.Deck, 1).Count,
                "**进场触发抓了一张牌**");
        }

        // ==================== ③ XQ047 防弹战术背心（重结附 · 宿主 +1 防御） ====================

        /// <summary>结构：「行动2」＝行动窗 + Cost 2；目标要求"另一个"（排除当前宿主）；持续给宿主 +1 防御。</summary>
        public void TestXQ047_结构_行动2重结附()
        {
            var tmpl = Load("XQ047_fangdanzhanshubeixin");
            Assert.AreEqual(TargetKind.Character, tmpl.TargetRules[0].Kind, "结附于目标角色");

            var re = Find(tmpl, "XQ047_1_ReattachToAnother");
            Assert.IsNotNull(re, "应有『将本卡结附在另一个目标角色上』");
            Assert.AreEqual(EffectTiming.AttachmentActivated, re.Timing, "附属的激活能力");
            Assert.AreEqual("行动", re.ActivateWindow, "『行动2』⇒ 自己的行动步骤");
            Assert.AreEqual(2, re.Cost, "**『行动2』的 2 就是费用**（项目口径，与 JC033 行动1→Cost1 同款）");
            Assert.IsTrue(re.Target.ExcludeAttachHost, "**『另一个』目标角色 ⇒ 排除当前结附宿主**");
            Assert.AreEqual(ActionVerb.Attach, re.Actions[0].Verb, "动作＝重新结附");

            var cont = Find(tmpl, "XQ047_2_GrantHostDefense");
            Assert.IsNotNull(cont, "应有『受此结附的角色获得 +1 防御力』");
            Assert.IsTrue(cont.GrantToHost, "授予结附的角色");
            Assert.AreEqual(ZoneScope.AttachTarget, cont.Scope, "结附类生效区");
        }

        /// <summary>行为：结附到角色 ⇒ 宿主 +1 防御；行动2 重新结附到另一个角色 ⇒ 加成跟着换宿主。</summary>
        [Scenario("SCN-XQ047-ADMISSION-FED5B0898A")]
        public void TestXQ047_行动2重新结附到另一个角色()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Brown, 8);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            var hostA = OnField(game, Probe("T_xqc_047_a", defense: 2), 1, a0);
            var hostB = OnField(game, Probe("T_xqc_047_b", defense: 2), 1, a0);
            int defA0 = hostA.CurrentDefense;
            int defB0 = hostB.CurrentDefense;

            var vest = CardInHand(game, "XQ047_fangdanzhanshubeixin", 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, vest.UID, null, hostA.UID),
                "前置：结附到角色 A 应能打出（费用 1、无颜色要求）");
            ResolveStack(game);
            Assert.AreEqual(defA0 + 1, hostA.CurrentDefense, "前置：A 获得了 +1 防御");
            Assert.AreEqual(defB0, hostB.CurrentDefense, "前置：B 还没有加成");

            // 行动2：重新结附到 B
            var re = Find(vest.PlayerTemplate, "XQ047_1_ReattachToAnother");
            Assert.IsNotNull(re, "应能取到『重新结附』效果");
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            game.PlayerActionService.ActivateAbility(vest, re, hostB);

            Assert.IsFalse(game.StackManager.IsEmpty, "『行动2』应入堆叠（费用/阶段已备齐）");
            ResolveStack(game);

            Assert.IsTrue(ReferenceEquals(hostB, vest.AttachedTo), "**重新结附到 B**");
            Assert.IsFalse(hostA.AttachedCards.Contains(vest), "**旧宿主 A 必须被摘掉**（否则两个宿主同时拥有它）");
            Assert.AreEqual(defB0 + 1, hostB.CurrentDefense, "**加成跟着换到 B 身上**");
            Assert.AreEqual(defA0, hostA.CurrentDefense, "A 失去加成，回到原防御力");
        }

        /// <summary>
        /// **决定性负例**：`ExcludeAttachHost` 让"当前宿主"在结算复检时被判不合法。
        /// 这条直接测判定层（取候选是私有的，但复检是公开真相源）。
        /// </summary>
        [Scenario("SCN-XQ047-ADMISSION-4F0D71551B")]
        public void TestXQ047_当前宿主不是合法目标()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Brown, 8);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            var hostA = OnField(game, Probe("T_xqc_047_host", defense: 2), 1, a0);
            var other = OnField(game, Probe("T_xqc_047_other", defense: 2), 1, a0);

            var vest = CardInHand(game, "XQ047_fangdanzhanshubeixin", 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, vest.UID, null, hostA.UID), "前置：结附到 A");
            ResolveStack(game);

            var re = Find(vest.PlayerTemplate, "XQ047_1_ReattachToAnother");
            Assert.IsNotNull(re, "应能取到效果");

            var sameHost = TargetValidity.Check(vest, hostA, re.Target);
            Assert.IsFalse(sameHost.valid, "**当前结附宿主不是合法目标**（卡文『另一个』）");

            var okOther = TargetValidity.Check(vest, other, re.Target);
            Assert.IsTrue(okOther.valid, "另一个角色是合法目标");
        }
    }
}
