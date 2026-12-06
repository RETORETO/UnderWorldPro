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
    /// 【S03】目标判定共同入口：`TargetValidity.Evaluate`（阶段化）＋ 试点 BUG 回归。
    ///
    /// 修的是同一类缺陷的三个面孔（J01）：
    ///  · JC039／JC117 是**附属卡**，卡面打出规则只写"结附于本方秘社"（`Council + Friendly`）；
    ///    激活能力自己的目标声明（本方【王座会】角色 / 本方角色）在旧 `IsLegalActivateTarget` 里
    ///    落进"没有与激活大类一致的打出规则 ⇒ 大类过了就返回 true"的旁路 ⇒ **能力自带的限制被整段跳过**，
    ///    敌方角色、别家组织角色都被当成合法目标，投影/高亮/意图入口一起错；
    ///  · XQ039 同一旁路还顺带绕过了 pile 目标的**结构化 `Filter`**（"你墓地中的目标**角色牌**"），
    ///    FIX05 补的 `MatchesPileFilter` 只在"无打出规则"那条分支生效，打不到这里。
    ///
    /// 纪律：`IsLegalActivateTarget` 是所有消费者（`LegalityProjection`、`GodotIntentRouter`、
    /// `ArenaOl` 候选高亮、`EffectEngine.ActivateAbility` 代价前门禁、`HasLegalTarget`）的**唯一**入口，
    /// 因此本套件既直接断言它，也断言它的两个下游形态（投影清单、权威发起结果），
    /// 并用 `TargetValidity.Evaluate` 的三种阶段上下文验证"候选/发动/结算同解"。
    /// </summary>
    public class RuleManagementTargetTests : TestRunner
    {
        private const string JcDir = "res://Cards/Data/PlayerCards/JC/";
        private const string XqDir = "res://Cards/Data/PlayerCards/XQ/";

        // ==================== 夹具（与 XQCardBatchETests 同款，独立整套避免跨文件耦合） ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261114 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            return game;
        }

        private static PlayerCardData Load(string dir, string uid)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>(dir + uid + ".tres");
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

        /// <summary>合成探针卡（不落盘、不改真实资源）。`org` 非空时写入 `Organization`（"本方【王座会】角色"要用）。</summary>
        private static PlayerCardData Probe(string uid, CardCategory cat = CardCategory.Character,
            string org = null, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0, CategoryFlag = cat, Defense = 2,
            };
            if (!string.IsNullOrEmpty(org)) t.Organization = org;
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

        private static CardInstance Attach(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToAttachedZone(c, area, pid);
            return c;
        }

        private static CardInstance Grave(GameInitializer game, PlayerCardData tpl, int pid)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToGraveyard(c, pid);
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
                    UID = $"T_s03_asset_{pid}_{i}", CardName = $"探针资产_{pid}_{i}",
                    Cost = 0, CategoryFlag = CardCategory.Attachment, Defense = -1,
                };
                assetTpl.Colors.Add(color);
                assetTpl._effectsInjected = true;
                var asset = game.CardManager.CreateCardInstance(assetTpl, pid);
                game.ZoneManager.MoveToAsset(asset, pid);
            }
        }

        private static void ResolveStack(GameInitializer game)
        {
            for (int i = 0; i < 12 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        private static TargetSpec Spec(TargetKind kind, params TargetRestriction[] restrictions)
        {
            var s = new TargetSpec { Kind = kind, NeedsSelection = true };
            if (restrictions != null && restrictions.Length > 0)
            {
                s.Restrictions = new Godot.Collections.Array<TargetRestriction>();
                foreach (var r in restrictions) s.Restrictions.Add(r);
            }
            return s;
        }

        /// <summary>
        /// 按**真实阶段**构造上下文（F08 修正）：此前 Selection／Activation 都造 Selection 上下文，
        /// 于是"三阶段一致"实际上是"拿 Selection 跑三遍"，两阶段一旦分叉这条用例抓不住。
        /// </summary>
        private static bool Eval(TargetSpec spec, CardInstance target, GameInitializer game,
            TargetEvaluationStage stage, int controller = 1, CardInstance source = null)
        {
            var pm = game.PlayerManager;
            var ctx = stage switch
            {
                TargetEvaluationStage.Resolution => TargetEvaluationContext.Resolution(null, pm, null, controller),
                TargetEvaluationStage.Activation => TargetEvaluationContext.Activation(source, pm, controller),
                _ => TargetEvaluationContext.Selection(source, pm, controller),
            };
            return TargetValidity.Evaluate(spec, target, ctx).valid;
        }

        // ==================== ④ F07／F08：OR 语义与真实入口 ====================

        /// <summary>
        /// `Kind` 与 `KindAlt` 是两个**独立备选**：任一成立即通过（F07 静态反例）。
        /// 旧实现把"地区大类不接受卡实例"写成优先级高于主分支的提前返回，主分支本来成立也被杀。
        /// </summary>
        public void TestTarget_Area混合KindAlt不误杀另一合法分支()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            var ch = OnField(game, Probe("T_f07_char", CardCategory.Character), 1, a0);
            var sor = OnField(game, Probe("T_f07_sor", CardCategory.Sorcery), 1, a0);

            var areaOnly = new TargetSpec { Kind = TargetKind.Area };
            var charThenArea = new TargetSpec { Kind = TargetKind.Character, KindAlt = TargetKind.Area };
            var areaThenChar = new TargetSpec { Kind = TargetKind.Area, KindAlt = TargetKind.Character };

            Assert.IsFalse(Eval(areaOnly, ch, game, TargetEvaluationStage.Selection),
                "角色实例不能当作地区槽位");
            Assert.IsTrue(Eval(charThenArea, ch, game, TargetEvaluationStage.Selection),
                "Kind=Character 主分支成立时不得被 KindAlt=Area 的守卫杀掉（F07 反例）");
            Assert.IsTrue(Eval(areaThenChar, ch, game, TargetEvaluationStage.Selection),
                "Kind=Area 不成立时必须真的去试 KindAlt=Character");
            Assert.IsFalse(Eval(charThenArea, sor, game, TargetEvaluationStage.Selection),
                "两个分支都不成立（非角色且非地区槽位）⇒ 不合法");
            Assert.IsFalse(Eval(areaThenChar, sor, game, TargetEvaluationStage.Selection),
                "反排列两分支都不成立 ⇒ 不合法");
        }

        /// <summary>
        /// Activation 阶段必须真的用 Activation 上下文（带来源实例）。
        /// 用 `ExcludeAttachHost`（"结附在另一个目标角色上"）做区分：来源当前宿主不是合法目标，
        /// 而纯候选枚举（无来源）不该受这条限制——两者的差异只有真传来源才看得出来。
        /// </summary>
        public void TestTarget_Activation确实使用Activation上下文()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            var host = OnField(game, Probe("T_f08_host", CardCategory.Character), 1, a0);
            var src = Attach(game, Load(JcDir, "JC003_weimuhuwei"), 1, a0);
            src.AttachedTo = host;

            var spec = new TargetSpec
            {
                Kind = TargetKind.Character, NeedsSelection = true, ExcludeAttachHost = true,
            };

            Assert.IsFalse(Eval(spec, host, game, TargetEvaluationStage.Activation, 1, src),
                "Activation 上下文必须带来源：当前宿主不满足『另一个目标角色』");
            Assert.IsTrue(Eval(spec, host, game, TargetEvaluationStage.Selection, 1, null),
                "候选枚举（无来源）不受宿主限制——若这里也判 false，说明辅助又把两阶段写成同一上下文");
        }

        /// <summary>
        /// 真实意图路由（`GodotIntentRouter` -> `PlayerActionService` -> 引擎）也必须拒绝非法目标，
        /// 并且**在代价之前**拒绝：这条路径是"客户端上行"的真实入口，不能只靠直接调引擎证明。
        /// </summary>
        [Scenario("SCN-JC039-2-ENEMY-REJECTED")]
        [Scenario("SCN-JC039-2-OTHER-ORG-REJECTED")]
        public void TestJC039_真实意图路由拒绝非法目标()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Blue, 5);
            // **故意不装网关**：有网关时"卡目标激活"会先被 `TryBeginActivationChoiceOnline` 接管
            // （服务端按顺序问目标，异步），同步的目标门禁根本走不到。这里要验的正是**同步门禁**本身
            // ——它是"客户端直接上行一个 targetUid"时唯一挡在代价之前的东西。
            var a0 = Area(game, 0);
            var cm = game.CardManager;
            var pm = game.PlayerManager;

            var src = Attach(game, Load(JcDir, "JC039_wangzuohuihuiji"), 1, a0);
            var e = Find(Load(JcDir, "JC039_wangzuohuihuiji"), "JC039_2_LatentAlly");
            var good = OnField(game, Probe("T_f08_jc039_good", CardCategory.Character, "王座会"), 1, a0);
            var enemy = OnField(game, Probe("T_f08_jc039_enemy", CardCategory.Character, "王座会"), 2, a0);

            var router = new Script.Net.Godot.GodotIntentRouter(game.PlayerActionService, cm, null);

            int manaBefore = pm.GetAvailableMana(1);
            string illegalMsg = null;
            // 【2026-11-17·R01】路由签名带"已认证请求者"：本夹具是座位1单人对局
            try { router.ActivateAbility(src.UID, e.EffectId, enemy.UID, 1); }
            catch (System.Exception ex) { illegalMsg = ex.Message; }
            Assert.IsNotNull(illegalMsg, "路由必须拒绝非法目标（敌方【王座会】角色）");
            Assert.IsTrue(illegalMsg.Contains("激活目标非法"), "拒绝原因应是目标非法，实际：" + illegalMsg);
            Assert.AreEqual(manaBefore, pm.GetAvailableMana(1), "被拒时不得扣费");
            Assert.IsFalse(src.IsTapped, "被拒时不得横置");
            Assert.AreEqual(0, game.StackManager.Entries.Count, "被拒时不得入栈");

            // 对照：同一路由下换合法目标，不应再报"激活目标非法"
            string legalMsg = null;
            try { router.ActivateAbility(src.UID, e.EffectId, good.UID, 1); }
            catch (System.Exception ex) { legalMsg = ex.Message; }
            Assert.IsFalse(legalMsg != null && legalMsg.Contains("激活目标非法"),
                "合法目标不应被路由判成非法：" + (legalMsg ?? "（无异常）"));
        }

        /// <summary>
        /// JC117 真实发动后目标角色**确实移动**，非法请求零代价。
        /// 只断言"资格为 true"不足以证明接线（F08）：这里走完整发动并检查落脚地区。
        /// </summary>
        [Scenario("SCN-JC117-1-LEGAL")]
        [Scenario("SCN-JC117-1-ENEMY-REJECTED")]
        public void TestJC117_真实发动移动且非法请求零代价()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Black, 5);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);
            var a1 = Area(game, 1);
            var pm = game.PlayerManager;

            var src = Attach(game, Load(JcDir, "JC117_hongyanhangban"), 1, a0);
            var e = Find(Load(JcDir, "JC117_hongyanhangban"), "JC117_1_MoveFriendlyToTargetArea");
            var ally = OnField(game, Probe("T_f08_jc117_ally"), 1, a0);
            var enemy = OnField(game, Probe("T_f08_jc117_enemy"), 2, a0);

            int manaBefore = pm.GetAvailableMana(1);
            Assert.IsFalse(game.EffectEngine.ActivateAbility(src, e, enemy, -1, null, a1, null),
                "敌方角色为目标 ⇒ 必须在代价前拒绝");
            Assert.AreEqual(manaBefore, pm.GetAvailableMana(1), "被拒时不得扣费");
            Assert.IsFalse(src.IsTapped, "被拒时不得横置");
            Assert.AreEqual(0, game.StackManager.Entries.Count, "被拒时不得入栈");
            Assert.AreEqual(a0, ally.ZoneDetailId, "被拒时旁观角色不得移动");

            Assert.IsTrue(game.EffectEngine.ActivateAbility(src, e, ally, -1, null, a1, null),
                "对照：合法目标＋合法目的地区应能发动");
            ResolveStack(game);
            Assert.AreEqual(a1, ally.ZoneDetailId, "结算后目标角色应移动到选定地区");
        }

        // ==================== ① JC039：投影与权威同解，敌方/别家组织被排除 ====================

        /// <summary>
        /// JC039 激活②「令目标本方【王座会】角色潜伏」：卡面打出规则是"结附于本方秘社"，
        /// 与激活大类（角色）不同 ⇒ 旧实现走 `return !hasMatchingRule` 旁路，`Friendly + Organization` 全被跳过。
        /// </summary>
        public void TestJC039_投影及路由排除敌方与非王座会角色()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Blue, 5);          // JC039 颜色＝蓝（索引 6）
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);
            var cm = game.CardManager;
            var pm = game.PlayerManager;

            var src = Attach(game, Load(JcDir, "JC039_wangzuohuihuiji"), 1, a0);
            var e = Find(Load(JcDir, "JC039_wangzuohuihuiji"), "JC039_2_LatentAlly");
            Assert.IsNotNull(e, "JC039 应有『令目标本方【王座会】角色潜伏』能力");

            var good = OnField(game, Probe("T_s03_jc039_good", CardCategory.Character, "王座会"), 1, a0);
            var otherOrg = OnField(game, Probe("T_s03_jc039_otherorg", CardCategory.Character, "银十字"), 1, a0);
            var enemy = OnField(game, Probe("T_s03_jc039_enemy", CardCategory.Character, "王座会"), 2, a0);

            Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(src, e, good, cm, pm),
                "对照：本方【王座会】角色是合法目标");
            Assert.IsFalse(ActivateEligibility.IsLegalActivateTarget(src, e, otherOrg, cm, pm),
                "本方**其他组织**角色不合法（Organization 限制必须生效，旧实现会放过）");
            Assert.IsFalse(ActivateEligibility.IsLegalActivateTarget(src, e, enemy, cm, pm),
                "**敌方**【王座会】角色不合法（Friendly 限制必须生效，旧实现会放过）");
            Assert.IsTrue(ActivateEligibility.HasLegalTarget(src, e, cm, pm),
                "场上存在本方【王座会】角色 ⇒ 能力应判为有合法目标");

            // —— 投影（`LegalityProjection` 只调 `IsLegalActivateTarget`，不复制判定）——
            var view = LegalityProjection.Build(cm, pm, game.TurnManager, game.ZoneManager, 1);
            Assert.IsNotNull(view, "投影应可生成");
            var entry = (Script.Net.AbilityTargetSnap)null;
            foreach (var it in view.AbilityTargets)
                if (it.SourceUid == src.UID && it.EffectId == e.EffectId) { entry = it; break; }
            Assert.IsNotNull(entry, "投影应下发该能力的合法目标清单");
            Assert.IsTrue(entry.TargetUids.Contains(good.UID), "投影含本方【王座会】角色");
            Assert.IsFalse(entry.TargetUids.Contains(otherOrg.UID), "投影**不含**别家组织角色");
            Assert.IsFalse(entry.TargetUids.Contains(enemy.UID), "投影**不含**敌方角色");

            // —— 权威发起（意图入口 `GodotIntentRouter` 走同一函数）：非法目标零代价 ——
            int manaBefore = pm.GetAvailableMana(1);
            Assert.IsFalse(game.EffectEngine.ActivateAbility(src, e, enemy, -1, null, null, null, null, null),
                "伪造敌方角色为目标 ⇒ 必须在代价前拒绝");
            Assert.AreEqual(manaBefore, pm.GetAvailableMana(1), "费用未付");
            Assert.IsFalse(src.IsTapped, "未被横置");
            Assert.AreEqual(0, game.StackManager.Entries.Count, "未入堆叠");

            // 对照：同一环境里换合法目标应能真的发动（否则上面的"被拒"可能只是环境不满足）
            Assert.IsTrue(game.EffectEngine.ActivateAbility(src, e, good, -1, null, null, null, null, null),
                "对照：合法目标应能发动（证明拒绝是目标原因，不是环境原因）");
        }

        // ==================== ② JC117：本方角色可移，敌方不可；行动阶段内响应与"不能原地移动"保留 ====================

        /// <summary>
        /// JC117「快速行动1，横置：将目标本方角色移动到目标地区。该能力只能在行动阶段发动。」
        /// 旧实现同样是"打出规则＝结附秘社 ⇒ 激活限制被跳过"，会把敌方角色当合法目标。
        /// </summary>
        [Scenario("SCN-JC117-1-SAME-AREA-REJECTED")]
        public void TestJC117_候选与权威同解本方及合法目的地区()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Black, 5);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);
            var cm = game.CardManager;
            var pm = game.PlayerManager;

            var src = Attach(game, Load(JcDir, "JC117_hongyanhangban"), 1, a0);
            var tmpl = Load(JcDir, "JC117_hongyanhangban");
            var e = Find(tmpl, "JC117_1_MoveFriendlyToTargetArea");
            Assert.IsNotNull(e, "JC117 应有『将目标本方角色移动到目标地区』能力");

            var ally = OnField(game, Probe("T_s03_jc117_ally"), 1, a0);
            var enemy = OnField(game, Probe("T_s03_jc117_enemy"), 2, a0);

            Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(src, e, ally, cm, pm),
                "本方角色是合法目标（对照）");
            Assert.IsFalse(ActivateEligibility.IsLegalActivateTarget(src, e, enemy, cm, pm),
                "**敌方**角色不是合法目标（『目标本方角色』必须生效）");

            // 保留既有裁定：窗口仍是"快速"（拥有优先权即可，可在对手行动步骤**响应**），
            // "只能在行动阶段"是另一层**阶段白名单**，不能合并成"行动"窗口。
            Assert.AreEqual("快速", e.ActivateWindow, "『快速行动1』⇒ 响应档窗口（保留 2026-10-30 裁定）");
            Assert.IsTrue(e.OnlyPhases != null && e.OnlyPhases.Contains("行动阶段"),
                "『该能力只能在行动阶段发动』⇒ 阶段白名单仍在");
            Assert.IsTrue(e.NeedsAreaTarget, "另需选定目标地区");
            Assert.IsTrue(e.AreaTargetExcludesCardArea, "FAQ：不能原地移动");

            // 不能原地移动：目标地区候选不含该角色当前所在地区
            var areas = game.EffectEngine.GetLegalAreaTargets(src, e, ally);
            Assert.IsTrue(areas != null && areas.Count > 0, "应仍有其他地区可选");
            Assert.IsFalse(areas.Contains(a0), "不能选择角色当前所在地区（不能原地移动）");
        }

        // ==================== ③ XQ039：墓地类别 + 本方限制，候选/发动/结算三处同解 ====================

        /// <summary>
        /// XQ039 激活②「将你墓地中的目标角色牌置于你的牌库顶」：`Graveyard + Friendly + Filter="类别:角色"`。
        /// 旧实现里打出规则（结附秘社）与激活大类（墓地）不一致 ⇒ 走旁路，只判"在墓地" ⇒
        /// 敌方墓地角色、甚至墓地里的**事务/附属牌**都合法。
        /// 同时断言"被拒之前没付过钱"（假验收防线）。
        /// </summary>
        [Scenario("SCN-XQ039-2-NONCHARACTER-REJECTED")]
        [Scenario("SCN-XQ039-2-ENEMY-REJECTED")]
        public void TestXQ039_墓地类别与本方限制各入口一致()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Black, 5);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);
            var cm = game.CardManager;
            var pm = game.PlayerManager;

            var src = Attach(game, Load(XqDir, "XQ039_fangbeihuiji"), 1, a0);
            var e = Find(Load(XqDir, "XQ039_fangbeihuiji"), "XQ039_2_GraveyardCharacterToDeckTop");
            Assert.IsNotNull(e, "XQ039 应有『你墓地中的目标角色牌置于你的牌库顶』能力");
            Assert.AreEqual(TargetKind.Graveyard, e.Target.Kind, "目标大类＝墓地");

            var good = Grave(game, Probe("T_s03_xq039_good"), 1);
            var sorceryTpl = Probe("T_s03_xq039_sorcery", CardCategory.Sorcery);
            var sorcery = Grave(game, sorceryTpl, 1);
            var enemyChar = Grave(game, Probe("T_s03_xq039_enemy"), 2);

            // 三个入口：发动（Activation）／候选（Selection）／结算（Resolution）
            foreach (var stage in new[] { TargetEvaluationStage.Selection, TargetEvaluationStage.Activation })
            {
                Assert.IsTrue(Eval(e.Target, good, game, stage, 1), $"{stage}：本方墓地角色合法");
                Assert.IsFalse(Eval(e.Target, sorcery, game, stage, 1), $"{stage}：墓地事务牌不是『角色牌』（Filter 必须生效）");
                Assert.IsFalse(Eval(e.Target, enemyChar, game, stage, 1), $"{stage}：敌方墓地角色不是『你墓地』");
            }
            Assert.IsTrue(Eval(e.Target, good, game, TargetEvaluationStage.Resolution, 1), "Resolution：本方墓地角色仍合法");
            Assert.IsFalse(Eval(e.Target, sorcery, game, TargetEvaluationStage.Resolution, 1),
                "Resolution：事务牌仍不合法（结算与候选同解）");
            Assert.IsFalse(Eval(e.Target, enemyChar, game, TargetEvaluationStage.Resolution, 1),
                "Resolution：敌方墓地角色仍不合法");

            Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(src, e, good, cm, pm), "入口函数：本方墓地角色合法");
            Assert.IsFalse(ActivateEligibility.IsLegalActivateTarget(src, e, sorcery, cm, pm), "入口函数：事务牌不合法");
            Assert.IsFalse(ActivateEligibility.IsLegalActivateTarget(src, e, enemyChar, cm, pm), "入口函数：敌方墓地角色不合法");

            // 假验收防线：非法请求必须"零扣费／零横置／零入栈"
            int manaBefore = pm.GetAvailableMana(1);
            Assert.IsFalse(game.EffectEngine.ActivateAbility(src, e, enemyChar, -1, null, null, null, null, null),
                "伪造敌方墓地角色 ⇒ 代价前拒绝");
            Assert.AreEqual(manaBefore, pm.GetAvailableMana(1), "费用未付");
            Assert.IsFalse(src.IsTapped, "未被横置");
            Assert.AreEqual(0, game.StackManager.Entries.Count, "未入堆栈");

            Assert.IsTrue(game.EffectEngine.ActivateAbility(src, e, good, -1, null, null, null, null, null),
                "对照：合法目标应能发动");
            Assert.AreEqual(manaBefore - 2, pm.GetAvailableMana(1), "『快速行动2』⇒ 合法发动后确实付了 2 费");
        }

        // ==================== ④ 打出规则不参与激活语义 + 各目标声明分支不误拦 ====================

        /// <summary>
        /// 【S03 核心契约】同一份激活目标声明，**带不带卡面打出规则**必须给出完全一样的结论。
        /// 旧实现把打出规则当激活约束（"同源"），于是同一能力在两张卡上结论不同。
        /// </summary>
        public void TestTarget_带打出规则与不带打出规则的激活等价()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Black, 5);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);
            var cm = game.CardManager;
            var pm = game.PlayerManager;

            // A：带打出规则（结附于本方秘社，与激活大类「角色」不一致——旧实现的旁路条件）
            var withRules = Probe("T_s03_rules_with", CardCategory.Attachment, "王座会");
            withRules.TargetRules = new Godot.Collections.Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };
            var srcA = Attach(game, withRules, 1, a0);

            // B：完全不带打出规则
            var withoutRules = Probe("T_s03_rules_without", CardCategory.Attachment, "王座会");
            var srcB = Attach(game, withoutRules, 1, a0);

            var ability = new EffectData
            {
                EffectId = "T_s03_equiv",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "快速",
                ActivateCondition = "横置本角色",
                Cost = 0,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    Restrictions = new Godot.Collections.Array<TargetRestriction>
                    {
                        TargetRestriction.Friendly, TargetRestriction.Organization,
                    },
                    Param = "王座会",
                },
                Actions = new Godot.Collections.Array<EffectAction>(),
            };

            var good = OnField(game, Probe("T_s03_equiv_good", CardCategory.Character, "王座会"), 1, a0);
            var otherOrg = OnField(game, Probe("T_s03_equiv_org", CardCategory.Character, "银十字"), 1, a0);
            var enemy = OnField(game, Probe("T_s03_equiv_enemy", CardCategory.Character, "王座会"), 2, a0);

            foreach (var t in new[] { good, otherOrg, enemy })
            {
                bool a = ActivateEligibility.IsLegalActivateTarget(srcA, ability, t, cm, pm);
                bool b = ActivateEligibility.IsLegalActivateTarget(srcB, ability, t, cm, pm);
                Assert.AreEqual(a, b, $"打出规则不得改变激活结论（目标 {t.PlayerTemplate?.CardName}）");
            }
            Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(srcA, ability, good, cm, pm),
                "对照：本方【王座会】角色在两张卡上都合法");
            Assert.IsFalse(ActivateEligibility.IsLegalActivateTarget(srcA, ability, enemy, cm, pm),
                "对照：敌方角色在两张卡上都不合法");
        }

        /// <summary>各目标声明分支不能被"统一评估"误拦：KindAlt／SpecAlt／IncludeCovert／自指／附属·秘社·堆叠／pile Filter。</summary>
        public void TestTarget_目标声明各分支不误拦()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Black, 3);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);
            var cm = game.CardManager;
            var pm = game.PlayerManager;

            var charFriendly = OnField(game, Probe("T_s03_br_friend"), 1, a0);
            var charEnemy = OnField(game, Probe("T_s03_br_enemy"), 2, a0);
            var attach = Attach(game, Probe("T_s03_br_attach", CardCategory.Attachment), 1, a0);
            var grave = Grave(game, Probe("T_s03_br_grave"), 1);

            // KindAlt：目标附属**或**角色
            var kindAlt = Spec(TargetKind.Attachment);
            kindAlt.KindAlt = TargetKind.Character;
            Assert.IsTrue(Eval(kindAlt, attach, game, TargetEvaluationStage.Activation), "KindAlt：附属合法");
            Assert.IsTrue(Eval(kindAlt, charFriendly, game, TargetEvaluationStage.Activation), "KindAlt：角色也合法");
            Assert.IsFalse(Eval(kindAlt, grave, game, TargetEvaluationStage.Activation), "KindAlt：墓地牌不合法");

            // SpecAlt：结附秘社**或**本方角色（整条 OR）
            var specAlt = Spec(TargetKind.Council);
            specAlt.SpecAlt = Spec(TargetKind.Character, TargetRestriction.Friendly);
            Assert.IsTrue(Eval(specAlt, charFriendly, game, TargetEvaluationStage.Activation), "SpecAlt：本方角色经别名那条合法");
            Assert.IsFalse(Eval(specAlt, charEnemy, game, TargetEvaluationStage.Activation), "SpecAlt：敌方角色仍不合法");

            // IncludeCovert："角色或暗藏者"
            var covert = OnField(game, Probe("T_s03_br_covert"), 1, a0);
            covert.SetCovert(true);
            var noCovert = Spec(TargetKind.Character, TargetRestriction.Friendly);
            var withCovert = Spec(TargetKind.Character, TargetRestriction.Friendly);
            withCovert.IncludeCovert = true;
            Assert.IsFalse(Eval(noCovert, covert, game, TargetEvaluationStage.Activation), "未声明 IncludeCovert ⇒ 暗藏者不算『角色』");
            Assert.IsTrue(Eval(withCovert, covert, game, TargetEvaluationStage.Activation), "声明 IncludeCovert ⇒ 暗藏者合法");

            // 自指：CanTargetSelf 才放行来源自己
            var self = OnField(game, Probe("T_s03_br_self"), 1, a0);
            var selfAbility = new EffectData
            {
                EffectId = "T_s03_self", Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速", Cost = 0,
                Target = Spec(TargetKind.Character, TargetRestriction.Friendly),
                Actions = new Godot.Collections.Array<EffectAction>(),
            };
            Assert.IsFalse(ActivateEligibility.IsLegalActivateTarget(self, selfAbility, self, cm, pm),
                "未声明 CanTargetSelf ⇒ 自身不是合法目标");
            selfAbility.Target.CanTargetSelf = true;
            Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(self, selfAbility, self, cm, pm),
                "声明 CanTargetSelf ⇒ 自身合法（JC003/JC019 口径）");

            // pile Filter：只对 pile 声明生效，争夺区声明的自然语言 Filter 不得被结构化解析
            var graveSpec = Spec(TargetKind.Graveyard, TargetRestriction.Friendly);
            graveSpec.Filter = "类别:角色";
            Assert.IsTrue(Eval(graveSpec, grave, game, TargetEvaluationStage.Activation), "pile Filter 满足 ⇒ 合法");
            var areaSpec = Spec(TargetKind.Character, TargetRestriction.Friendly);
            areaSpec.Filter = "或暗藏者";     // 争夺区存量写法：不是检索语法
            Assert.IsTrue(Eval(areaSpec, charFriendly, game, TargetEvaluationStage.Activation),
                "争夺区声明的自然语言 Filter 不得把候选判死（只走 IncludeCovert 兼容分支）");
        }

        // ==================== ⑤ 选择后属性变化：阶段策略必须说清楚 ====================

        /// <summary>
        /// "同一瞬间各入口一致" **不等于** "变化后结论永远不变"。既定的阶段策略是：
        ///  · 敌我（Friendly/Enemy）按**入栈快照**判 ⇒ 目标被夺控后，结算复检仍按发动那一刻的敌我；
        ///  · 子类别／组织／费用等属性**按当前值**判（子类别路径不刷版本号，见 `TargetValidity` 类头纠正）；
        ///  · 区域/朝向变化 ⇒ `LeftZone`/`Covert`。
        /// </summary>
        public void TestTarget_选择后属性变化按既定阶段策略复检()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Black, 3);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);
            var pm = game.PlayerManager;

            var target = OnField(game, Probe("T_s03_stage", CardCategory.Character, null, "人类"), 1, a0);
            var spec = Spec(TargetKind.Character, TargetRestriction.Friendly, TargetRestriction.CurrentSubCategory);
            spec.Param = "人类";

            Assert.IsTrue(Eval(spec, target, game, TargetEvaluationStage.Activation), "选择瞬间：本方人类角色合法");
            Assert.IsTrue(Eval(spec, target, game, TargetEvaluationStage.Resolution, 1), "结算（快照=1）：仍合法");

            // ① **来源**被夺控（入栈后换边）：敌我按**入栈快照**判 ⇒ 结算不因来源换边而改结论。
            //    （受快照保护的是"来源控制者"这一侧；目标自己被夺控属于目标属性变化，见下条。）
            Assert.IsTrue(Eval(spec, target, game, TargetEvaluationStage.Resolution, 1),
                "结算复检用**入栈快照**控制者（1）⇒ 来源事后被夺控也不改变敌我结论");
            Assert.IsFalse(Eval(spec, target, game, TargetEvaluationStage.Activation, 2),
                "同一目标若按**实时**来源控制者（2）判 ⇒ 『本方』不成立（这正是快照要挡住的口径漂移）");

            // ② 目标自己被夺控：目标是"当前属性"，按当前值判 ⇒ 对原控制者不再本方
            target.ControllerId = 2;
            Assert.IsTrue(Eval(spec, target, game, TargetEvaluationStage.Resolution, 2),
                "目标换边后对新控制者（2）本方成立");
            Assert.IsFalse(Eval(spec, target, game, TargetEvaluationStage.Resolution, 1),
                "目标换边后对原控制者（1）不再是『本方』——快照只保护来源侧，不保护目标侧");
            target.ControllerId = 1;

            // ③ 子类别失去：按**当前**值判（不刷版本号，必须由属性复检接住）
            target.CurrentSubCategories.Remove("人类");
            Assert.IsFalse(Eval(spec, target, game, TargetEvaluationStage.Resolution, 1),
                "子类别失去 ⇒ 即便敌我仍按快照，子类别这一维按当前值判 ⇒ 不合法");

            // ③ 离场：两个阶段都判丢失（区域是"同一瞬间一致"之外唯一不能靠快照豁免的一维）
            game.ZoneManager.MoveToGraveyard(target, 1);
            var after = Eval(spec, target, game, TargetEvaluationStage.Resolution, 1);
            Assert.IsFalse(after, "离场后结算复检判丢失（『角色』大类不再满足）");
        }

        // ==================== ⑥ 三个阶段对同一实例的结论必须同解（守住候选池的统一改造） ====================

        /// <summary>
        /// `TargetZonePool.MatchesOne` 已改为调用 `TargetValidity.Evaluate`（Selection）。
        /// 本用例用一张"区域 × 大类"矩阵守住"候选侧 / 发动侧 / 结算侧"三处不再分叉。
        /// </summary>
        [Scenario("SCN-CONTRACT-TARGET-STAGE-PARITY")]
        public void TestTarget_三个阶段对同一实例结论一致()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Black, 3);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            var charFriendly = OnField(game, Probe("T_s03_matrix_char"), 1, a0);
            var attach = Attach(game, Probe("T_s03_matrix_attach", CardCategory.Attachment), 1, a0);
            var grave = Grave(game, Probe("T_s03_matrix_grave"), 1);

            var specs = new[]
            {
                (name: "角色", spec: Spec(TargetKind.Character, TargetRestriction.Friendly)),
                (name: "附属", spec: Spec(TargetKind.Attachment)),
                (name: "墓地", spec: Spec(TargetKind.Graveyard)),
            };
            var targets = new[] { charFriendly, attach, grave };

            foreach (var (name, spec) in specs)
            {
                foreach (var t in targets)
                {
                    bool selection = Eval(spec, t, game, TargetEvaluationStage.Selection);
                    bool activation = Eval(spec, t, game, TargetEvaluationStage.Activation);
                    bool resolution = Eval(spec, t, game, TargetEvaluationStage.Resolution);
                    bool kindOnly = TargetValidity.KindAccepts(spec, t);
                    string tag = $"声明 {name} × 实例 {t.PlayerTemplate?.CardName}";
                    Assert.AreEqual(selection, activation, $"{tag}：候选侧与发动侧必须同解");
                    Assert.AreEqual(selection, resolution, $"{tag}：候选侧与结算侧必须同解");
                    Assert.AreEqual(selection, kindOnly, $"{tag}：大类判定（KindAccepts）必须与整条判定一致（本条无其它限制）");
                }
            }
        }
    }
}
