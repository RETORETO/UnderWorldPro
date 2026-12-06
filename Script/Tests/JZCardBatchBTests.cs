using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【JZ 批 B1·2026-11-10】纹身附属族的前两张：JZ021 仙子之翼刺青、JZ039 恶魔刺青。
    ///
    /// 四张纹身（JZ021/039/057/076）同构：**结附于人类角色 → 持续授予宿主 → 行动+横置+牺牲某类角色**。
    /// 本批只落两张能完整表达的；JZ057/JZ076 的尾巴依赖「激活代价牺牲卡的引用」（引擎目前 `out _` 丢弃），
    /// 已登记为缺口，不在此批硬造（见 `原语需求-JZ.md`）。
    ///
    /// 覆盖点：
    ///  · 结构：持续授予**四条通道**分别对应卡文的四件事（Icon / Attribute:战斗 / Attribute:杀伤 / SubCategory），
    ///    以及行动能力的窗口、费用、横置条件、牺牲白名单、目标阵营；
    ///  · 行为：授予落点＝**宿主**（`GrantToHost`），附属自身不获得——这条最容易写错，写错时卡"看起来能用"；
    ///  · 行为：JZ021 的【先手标志】持续前提（本批新增 `PrereqKind.FirstPlayerMark`）真的按玩家分叉；
    ///  · 结构：JZ021「结附于目标**本方**人类角色」的两道 restriction 都在（缺一处就放行非法目标）。
    /// </summary>
    public class JZCardBatchBTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JZ/";

        // ==================== 夹具 ====================

        private static GameInitializer NewGame(int areas = 1)
        {
            var game = new GameInitializer { DebugSeed = 20261110 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static PlayerCardData Load(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + fileName + ".tres");
            Assert.IsNotNull(tmpl, $"{fileName}.tres 应可加载");
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static string FirstArea(GameInitializer game)
            => game.AreaManager.GetOrderedAreaUids()[0];

        private static PlayerCardData Probe(string uid, CardCategory category = CardCategory.Character,
            params string[] subs)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = 0,
                CategoryFlag = category,
                Defense = 3,
            };
            foreach (var s in subs ?? System.Array.Empty<string>()) tmpl.SubCategories.Add(s);
            tmpl._effectsInjected = true;
            return tmpl;
        }

        /// <summary>把附属结附到宿主（模拟生产路径的结附落地 ＋ 持续效果登记）。</summary>
        private static void Attach(GameInitializer game, CardInstance host, CardInstance attachment)
        {
            attachment.IsAttached = true;
            attachment.AttachedTo = host;
            host.AttachedCards.Add(attachment);
            game.ZoneManager.MoveToAttachedZone(attachment, host.ZoneDetailId ?? FirstArea(game),
                attachment.ControllerId);
            EffectEngine.Instance.RegisterPersistent(attachment);
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        // ==================== ① JZ039 结构 ====================

        /// <summary>
        /// JZ039 恶魔刺青：「结附于目标人类角色 持续：受此结附的角色获得［黑刀］和杀伤1，且额外具有恶魔类别。
        /// 行动1，横置，牺牲一个恶魔角色：目标敌方玩家牺牲一个角色。」
        ///
        /// 四条授予**各走各的通道**，一条都不能少也不能混：
        ///  · ［黑刀］＝`Icon`（存在性/展示）**＋** `Attribute:战斗`（数值）——只写 Icon 会"图标在、战力没加"；
        ///  · 杀伤1 ＝ `Attribute:杀伤`（不是 Keyword）；
        ///  · 恶魔 ＝ `SubCategory`（不是 Keyword、不是 Icon）。
        /// </summary>
        public void TestJZ039_结构()
        {
            var t = Load("JZ039_emociqing");

            // 打出目标＝人类角色
            Assert.IsTrue(t.TargetRules != null && t.TargetRules.Count == 1, "JZ039 应有且仅有一条打出目标规则");
            Assert.AreEqual(TargetKind.Character, t.TargetRules[0].Kind, "打出目标大类＝角色");

            var cont = FindEffect(t, "JZ039_1_GrantToHost");
            Assert.IsNotNull(cont, "JZ039 应有『持续授予』效果");
            Assert.IsTrue(cont.GrantToHost, "授予落点＝**宿主**（受此结附的角色）");
            Assert.AreEqual(4, cont.ContinuousGrants.Count, "卡文四件事＝四条授予（黑刀图标/战斗/杀伤/恶魔类别）");

            bool hasIcon = false, hasCombat = false, hasKill = false, hasDemon = false;
            foreach (var g in cont.ContinuousGrants)
            {
                if (g.Kind == "Icon" && g.Value == "黑刀") hasIcon = true;
                if (g.Kind == "Attribute" && g.Value == "战斗") hasCombat = true;
                if (g.Kind == "Attribute" && g.Value == "杀伤") hasKill = true;
                if (g.Kind == "SubCategory" && g.Value == "恶魔") hasDemon = true;
            }
            Assert.IsTrue(hasIcon, "［黑刀］走 Icon 通道（`HasIcon` 才认得到）");
            Assert.IsTrue(hasCombat, "［黑刀］必须**同时**授予 Attribute:战斗 +1，否则图标在、战力没加");
            Assert.IsTrue(hasKill, "杀伤1 走 Attribute:杀伤（与 `KeywordEffects.Kill()` 同一口径）");
            Assert.IsTrue(hasDemon, "「额外具有恶魔类别」走 SubCategory（不是 Keyword、不是 Icon）");

            var act = FindEffect(t, "JZ039_2_SacrificeDemonThenEnemySacrifices");
            Assert.IsNotNull(act, "JZ039 应有『行动』激活效果");
            Assert.AreEqual(EffectTiming.AttachmentActivated, act.Timing, "附属的激活时机＝AttachmentActivated");
            Assert.AreEqual("行动", act.ActivateWindow, "「行动」窗口");
            Assert.AreEqual(1, act.Cost, "「行动**1**」⇒ Cost=1");
            Assert.IsTrue(act.ActivateCondition != null && act.ActivateCondition.Contains("横置本角色"),
                "「横置」＝横置本附属自身（本作惯例写法）");
            Assert.IsNotNull(act.SacrificeCost, "「牺牲一个恶魔角色」是**发动代价**（不是效果动作）");
            Assert.AreEqual(1, act.SacrificeCost.SubCategories.Count, "代价白名单只收一个子类别");
            Assert.AreEqual("恶魔", act.SacrificeCost.SubCategories[0], "代价白名单＝恶魔");
            Assert.IsFalse(act.SacrificeCost.ExcludeSource, "卡文未写「另一个」⇒ 可牺牲来源自身");
            Assert.IsFalse(act.SacrificeCost.AllowCovert, "卡文未写「暗藏者」⇒ 不可牺牲暗藏者");

            Assert.AreEqual(TargetKind.Player, act.Target?.Kind, "「目标**敌方玩家**」是玩家目标");
            Assert.IsTrue(act.Target != null && act.Target.Restrictions.Contains(TargetRestriction.Enemy),
                "「**敌方**玩家」⇒ 目标须带 Enemy");
            Assert.AreEqual(1, act.Actions?.Count ?? 0, "只有一个效果动作");
            Assert.AreEqual(ActionVerb.SacrificeChoice, act.Actions[0].Verb, "由被指定玩家自己选牺牲哪个角色");
        }

        // ==================== ② JZ039 行为：授予落到宿主 ====================

        /// <summary>
        /// 结附后：**宿主**拿到黑刀图标/战斗+1/杀伤1/恶魔类别，**附属自己**什么都不该有。
        ///
        /// 负例判别力：把 `GrantToHost` 去掉（缺省 false＝授予来源卡自身）⇒ 本用例前四条全红。
        /// </summary>
        [Scenario("SCN-JZ039-GRANT-HOST")]
        public void TestJZ039_授予落到宿主()
        {
            var game = NewGame();
            string area = FirstArea(game);

            var host = game.CardManager.CreateCardInstance(Probe("JZ039_host", subs: "人类"), 1);
            game.ZoneManager.MoveToArea(host, area, 1);
            int combatBefore = host.GetAttribute("战斗");

            var tattoo = game.CardManager.CreateCardInstance(Load("JZ039_emociqing"), 1);
            Attach(game, host, tattoo);

            Assert.IsTrue(host.HasIcon("黑刀"), "宿主获得［黑刀］图标");
            Assert.AreEqual(combatBefore + 1, host.GetAttribute("战斗"), "宿主战力 +1（黑刀的数值通道）");
            Assert.AreEqual(1, host.GetAttribute("杀伤"), "宿主获得杀伤1");
            Assert.IsTrue(host.HasSubCategory("恶魔"), "宿主额外具有恶魔类别");

            Assert.IsFalse(tattoo.HasIcon("黑刀"), "附属自身不获得黑刀（授予落点＝宿主）");
            Assert.IsFalse(tattoo.HasSubCategory("恶魔"), "附属自身不获得恶魔类别");

            EffectEngine.Instance.UnregisterPersistent(tattoo);
            Assert.IsFalse(host.HasIcon("黑刀"), "附属注销 → 宿主身上的黑刀被精确撤销");
            Assert.IsFalse(host.HasSubCategory("恶魔"), "附属注销 → 恶魔类别被撤销");
        }

        // ==================== ③ JZ021 结构 ====================

        /// <summary>
        /// JZ021 仙子之翼刺青：「结附于目标本方人类角色 持续：受此结附的角色额外具有仙灵类别。
        /// 若你具有【先手标志】，该角色获得屏障。 行动，横置，牺牲一个仙灵角色：放置一个［黑刀］标志。」
        ///
        /// 两条「持续：」必须拆成两条 EffectData —— 前提不同（类别恒生效、屏障看先手标志），
        /// 塞一条里就只能二选一。
        /// </summary>
        public void TestJZ021_结构()
        {
            var t = Load("JZ021_xianzizhiyiciqing");

            Assert.IsTrue(t.TargetRules != null && t.TargetRules.Count == 1, "JZ021 应有且仅有一条打出目标规则");
            Assert.AreEqual(TargetKind.Character, t.TargetRules[0].Kind, "打出目标大类＝角色");
            Assert.IsTrue(t.TargetRules[0].Restrictions.Contains(TargetRestriction.Friendly),
                "「目标**本方**人类角色」⇒ 必须有 Friendly");
            Assert.IsTrue(t.TargetRules[0].Restrictions.Contains(TargetRestriction.CurrentSubCategory),
                "「**人类**角色」⇒ 必须有 CurrentSubCategory");
            Assert.AreEqual("人类", t.TargetRules[0].Param, "CurrentSubCategory 的 Param＝人类");

            var fairy = FindEffect(t, "JZ021_1_GrantFairySubCategory");
            Assert.IsNotNull(fairy, "JZ021 应有『额外具有仙灵类别』持续效果");
            Assert.IsTrue(fairy.GrantToHost, "授予落点＝宿主");
            Assert.AreEqual("SubCategory", fairy.ContinuousGrants[0].Kind, "仙灵是类别");
            Assert.AreEqual("仙灵", fairy.ContinuousGrants[0].Value, "仙灵");

            var barrier = FindEffect(t, "JZ021_2_BarrierIfFirstPlayer");
            Assert.IsNotNull(barrier, "JZ021 应有『有先手标志则获得屏障』持续效果");
            Assert.IsTrue(barrier.GrantToHost, "屏障也授予宿主");
            Assert.IsNotNull(barrier.PrereqSpec, "屏障带**持续前提**（不是无条件授予）");
            Assert.AreEqual(PrereqKind.FirstPlayerMark, barrier.PrereqSpec.Kind,
                "前提＝先手标志（`EvaluatePrereq` 通道，与 `EvaluateCondition` 的文本谓词不是同一入口）");
            Assert.AreEqual("Keyword", barrier.ContinuousGrants[0].Kind, "屏障是关键字");

            var act = FindEffect(t, "JZ021_3_SacrificeFairyPlaceBlackBlade");
            Assert.IsNotNull(act, "JZ021 应有『行动』激活效果");
            Assert.AreEqual(0, act.Cost, "卡文「行动」后无数字 ⇒ Cost=0");
            Assert.IsTrue(act.ActivateCondition != null && act.ActivateCondition.Contains("横置本角色"),
                "「横置」＝横置本附属自身");
            Assert.IsNotNull(act.SacrificeCost, "「牺牲一个仙灵角色」是发动代价");
            Assert.AreEqual("仙灵", act.SacrificeCost.SubCategories[0], "代价白名单＝仙灵");
            Assert.AreEqual(TargetKind.Character, act.Target?.Kind, "效果目标是角色");
            Assert.IsTrue(act.Target != null && act.Target.CanTargetSelf,
                "卡文「目标角色」未排除自身 ⇒ CanTargetSelf=true");
            Assert.AreEqual(ActionVerb.PlaceCounter, act.Actions[0].Verb, "在目标角色上放标志");
        }

        // ==================== ④ JZ021 行为：先手标志按玩家分叉 ====================

        /// <summary>
        /// 【先手标志】前提必须**按控制者**判，不是"全场有先手方就都生效"：
        /// 同一个附属分别结附到先手方角色与非先手方角色上，只有先手方那边拿到屏障。
        ///
        /// 负例判别力：
        ///  · 把 `PrereqKind.FirstPlayerMark` 分支写成恒 false ⇒ 先手方那条断言红；
        ///  · 写成恒 true（或去掉 PrereqSpec）⇒ 非先手方那条断言红。
        ///    （用 `pm.IsFirstPlayer(1)` 现取现比，因此不依赖 DebugSeed 落在谁身上。）
        /// </summary>
        [Scenario("SCN-JZ021-GRANT-FAIRY")]
        public void TestJZ021_先手标志按玩家分叉()
        {
            var game = NewGame();
            string area = FirstArea(game);

            var pm = game.TurnManager.PlayerManagerRef;
            Assert.IsNotNull(pm, "前置：需要 PlayerManager 才能判先手标志");
            bool p1First = pm.IsFirstPlayer(1);

            var host1 = game.CardManager.CreateCardInstance(Probe("JZ021_h1", subs: "人类"), 1);
            game.ZoneManager.MoveToArea(host1, area, 1);
            var host2 = game.CardManager.CreateCardInstance(Probe("JZ021_h2", subs: "人类"), 2);
            game.ZoneManager.MoveToArea(host2, area, 2);

            Assert.IsFalse(host1.HasKeyword("屏障"), "前置：结附前玩家1 的角色没有屏障");
            Assert.IsFalse(host2.HasKeyword("屏障"), "前置：结附前玩家2 的角色没有屏障");

            Attach(game, host1, game.CardManager.CreateCardInstance(Load("JZ021_xianzizhiyiciqing"), 1));
            Attach(game, host2, game.CardManager.CreateCardInstance(Load("JZ021_xianzizhiyiciqing"), 2));

            Assert.AreEqual(p1First, host1.HasKeyword("屏障"),
                $"玩家1 {(p1First ? "是" : "不是")}先手 ⇒ 其角色屏障应{(p1First ? "生效" : "不生效")}");
            Assert.AreEqual(!p1First, host2.HasKeyword("屏障"),
                $"玩家2 {(!p1First ? "是" : "不是")}先手 ⇒ 其角色屏障应{(!p1First ? "生效" : "不生效")}");

            // 无条件的仙灵类别两条都该有（证明不是整条持续效果都没生效）
            Assert.IsTrue(host1.HasSubCategory("仙灵"), "玩家1 的宿主获得仙灵类别（无条件那条）");
            Assert.IsTrue(host2.HasSubCategory("仙灵"), "玩家2 的宿主获得仙灵类别（无条件那条）");
        }

        // ==================== ⑤ JZ021 只能结附本方人类 ====================

        /// <summary>
        /// 「结附于目标**本方**人类角色」：本方人类可打；敌方人类不可打；本方非人类也不可打。
        /// 负例判别力：卡级 `TargetRules` 去掉 `Friendly` ⇒ 敌方那条红；去掉 `CurrentSubCategory` ⇒ 非人类那条红。
        /// </summary>
        public void TestJZ021_只能结附本方人类()
        {
            var game = NewGame();
            string area = FirstArea(game);

            var mineHuman = game.CardManager.CreateCardInstance(Probe("JZ021_ok", subs: "人类"), 1);
            game.ZoneManager.MoveToArea(mineHuman, area, 1);
            var enemyHuman = game.CardManager.CreateCardInstance(Probe("JZ021_enemy", subs: "人类"), 2);
            game.ZoneManager.MoveToArea(enemyHuman, area, 2);
            var mineSpirit = game.CardManager.CreateCardInstance(Probe("JZ021_spirit", subs: "灵体"), 1);
            game.ZoneManager.MoveToArea(mineSpirit, area, 1);

            var tattoo = game.CardManager.CreateCardInstance(Load("JZ021_xianzizhiyiciqing"), 1);
            tattoo.ControllerId = 1;
            tattoo.CurrentZone = CardZone.Hand;

            Assert.IsTrue(game.CardManager.IsLegalPlayTarget(tattoo, mineHuman), "本方人类角色可被结附");
            Assert.IsFalse(game.CardManager.IsLegalPlayTarget(tattoo, enemyHuman),
                "敌方人类角色不可被结附（卡文限本方）");
            Assert.IsFalse(game.CardManager.IsLegalPlayTarget(tattoo, mineSpirit),
                "本方**非人类**角色不可被结附（卡文限人类）");
        }
    }
}
