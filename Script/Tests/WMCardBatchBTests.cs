using System.Linq;
using Cards.Effects.PlayerCards.WM;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【WM 卡效果·批 B①】2026-11-09 —— 帷幕包第二批 10 张。
    ///
    /// 本批吃的是"原语已就位"的三族：
    ///  · **附属持续授予**（WM020/038/063/097）：`data.TargetRules` ＋ `GrantToHost` ＋ `ContinuousGrants`；
    ///  · **秘社标志族**（WM039/042/063）：`PlaceCounter`/`RemoveCounter` 的 `所有秘社`/`己方秘社` 落点；
    ///  · **跨动作取值 / 关键词**（WM021/028/033/052/072）：`SecretDuelShownBonus`、传闻持续授予、
    ///    `上一条动作数量`、`先手标志` 谓词。
    ///
    /// 每条断言都能指回卡文的某几个字（`FaqNote` 里写了出处），不做"效果条数对就行"的松散断言。
    /// </summary>
    public class WMCardBatchBTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/WM/";

        // ==================== 夹具 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261109 };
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

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static string FirstArea(GameInitializer game)
            => game.AreaManager.GetOrderedAreaUids()[0];

        private static PlayerCardData Probe(string uid)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = CardCategory.Attachment, Defense = -1,
            };
            t._effectsInjected = true;
            return t;
        }

        /// <summary>给某玩家若干资产（可用费用＝资产区未横置卡数）。</summary>
        private static void GiveAssets(GameInitializer game, int playerId, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var asset = game.CardManager.CreateCardInstance(Probe($"TS_wm_b_asset_{playerId}_{i}"), playerId);
                game.ZoneManager.MoveToAsset(asset, playerId);
            }
        }

        /// <summary>把玩家摆到"自己的行动步骤 + 持有优先权 + 堆叠为空"（行动窗口的前提）。</summary>
        private static void EnterActionStep(GameInitializer game, int playerId = 1)
        {
            game.TurnManager.FirstPlayerId = playerId;
            game.TurnManager.PriorityPlayerId = playerId;
            game.TurnManager.EnterPhase(playerId == 1 ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond);
        }

        /// <summary>连续让过直到堆叠清空。</summary>
        private static void ResolveAll(GameInitializer game)
        {
            for (int i = 0; i < 60 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        private static EffectGrant Grant(EffectData e, string kind, string value)
            => e?.ContinuousGrants?.FirstOrDefault(g => g != null && g.Kind == kind && g.Value == value);

        // ==================== WM020 奥德修斯E型外骨骼 ====================

        /// <summary>
        /// 「结附于**目标人类角色**」⇒ `TargetRules` 大类＋印刷子类别；
        /// 「［黑刀］［黑刀］和+1防御力」＝ Icon×2（存在性）＋ Attribute 战斗 2（数值）＋ Attribute 防御 1。
        /// 漏 `Attribute:战斗` 的症状是"图标有了、战力不加"，不报错（JC019 同款坑）。
        /// </summary>
        [Scenario("SCN-WM020-WIRING-0EA14CA311")]
        public void TestWM020_结附人类与图标数值双通道()
        {
            var tmpl = Load("WM020_aodexiusiExingwaiguge");

            Assert.IsNotNull(tmpl.TargetRules, "附属必须声明打出目标（否则能结附到地区/秘社上）");
            Assert.AreEqual(1, tmpl.TargetRules.Count, "只有一条结附目标规则");
            Assert.IsTrue(tmpl.TargetRules[0].Kind == TargetKind.Character, "结附目标大类＝角色");
            Assert.IsTrue(tmpl.TargetRules[0].Restrictions.Contains(TargetRestriction.StaticSubCategory), "「人类」＝印刷子类别");
            Assert.AreEqual("人类", tmpl.TargetRules[0].Param, "子类别参数应为『人类』");

            var e = Find(tmpl, "WM020_1_HostIconsAndDefense");
            Assert.IsNotNull(e, "应有『获得［黑刀］［黑刀］和+1防御力』");
            Assert.IsTrue(e.GrantToHost, "授予落点＝结附的宿主");
            Assert.AreEqual(2, Grant(e, "Icon", "黑刀")?.Amount ?? 0, "［黑刀］［黑刀］＝2 个图标");
            Assert.AreEqual(2, Grant(e, "Attribute", "战斗")?.Amount ?? 0, "黑刀数值走 `Attribute:战斗`（2 点）");
            Assert.AreEqual(1, Grant(e, "Attribute", "防御")?.Amount ?? 0, "+1 防御力");
        }

        /// <summary>
        /// 【隐秘】机动 / 【暴露】护卫2 是**两条各自带前提**的持续效果：
        /// 一条 EffectData 只能有一个 `PrereqSpec`，塞进同一条会让两个关键词共用一个标志前提。
        /// </summary>
        [Scenario("SCN-WM020-WIRING-FEF17FAF28")]
        [Scenario("SCN-WM020-WIRING-A0414A4917")]
        public void TestWM020_两条关键词各判各的标志()
        {
            var tmpl = Load("WM020_aodexiusiExingwaiguge");

            var maneuver = Find(tmpl, "WM020_2_HostManeuverIfSecret");
            Assert.IsNotNull(maneuver, "应有『【隐秘】机动』");
            Assert.IsTrue(maneuver.PrereqSpec != null && maneuver.PrereqSpec.Kind == PrereqKind.CouncilMark, "前提＝秘社标志");
            Assert.AreEqual(CouncilMarks.Secret, maneuver.PrereqSpec.Param, "前提标志＝【隐秘】");
            Assert.IsNotNull(Grant(maneuver, "Keyword", "机动"), "授予关键词＝机动");

            var guard = Find(tmpl, "WM020_3_HostGuardIfExposed");
            Assert.IsNotNull(guard, "应有『【暴露】护卫2』");
            Assert.AreEqual(CouncilMarks.Exposed, guard.PrereqSpec?.Param, "前提标志＝【暴露】");
            Assert.AreEqual(2, Grant(guard, "Attribute", "护卫")?.Amount ?? 0, "护卫2 走属性账本");
        }

        // ==================== WM021 秘闻记录官 ====================

        /// <summary>
        /// 「持续：在进行隐秘对抗时，你所展示的**吸血鬼**牌获得+2」＝ 持续型展示加成；
        /// 「隐秘：+5」是卡数据，**不得**在效果里再写一条（会加两遍）。断言效果表里没有第二条。
        /// </summary>
        [Scenario("SCN-WM021-WIRING-D43E4F527E")]
        public void TestWM021_持续展示加成与数据隐秘值分离()
        {
            var tmpl = Load("WM021_miwenjiluguan");
            var e = Find(tmpl, "WM021_1_ShownVampireBonus");
            Assert.IsNotNull(e, "应有『你所展示的吸血鬼牌获得+2』");
            Assert.IsTrue(e.Timing == EffectTiming.Continuous, "持续型 ⇒ Continuous");
            Assert.AreEqual(2, e.SecretDuelShownBonus, "加成 +2");
            Assert.AreEqual("子类别:吸血鬼", e.SecretDuelShownBonusFilter, "筛选＝吸血鬼");

            Assert.IsTrue(tmpl.SecretValue == 5, $"「隐秘：+5」应在卡数据 SecretValue 上（实际 {tmpl.SecretValue}）");
            Assert.IsFalse(tmpl.EffectDataList.Any(x => x != null && x.Timing == EffectTiming.OnSecretDuelWon),
                "不得用『赢得隐秘对抗』的触发去重复实现隐秘值");
        }

        // ==================== WM028 曼纽的阴影厅堂 ====================

        /// <summary>
        /// 「准备步骤**强制**触发」＝ `OnTurnStarted` ＋ `Forced=true`；
        /// 「若你具有【先手标志】」＝ 谓词 `具有先手标志`（来源控制者状态，不依赖目标 ⇒ 可写在 `Predicate`）。
        /// </summary>
        [Scenario("SCN-WM028-WIRING-2E2B43F223")]
        public void TestWM028_准备步骤强制与先手标志()
        {
            var tmpl = Load("WM028_manniudeyinyingtingtang");

            Assert.IsTrue(tmpl.TargetRules[0].Kind == TargetKind.Council, "结附于秘社");
            Assert.IsTrue(tmpl.TargetRules[0].Restrictions.Contains(TargetRestriction.Friendly), "「本方」");

            var e = Find(tmpl, "WM028_1_PrepareSecretDuelIfFirstPlayer");
            Assert.IsNotNull(e, "应有准备步骤触发");
            Assert.IsTrue(e.Timing == EffectTiming.OnTurnStarted, "准备步骤 ⇒ OnTurnStarted");
            Assert.IsTrue(e.Forced, "卡文写「强制」⇒ 不可放弃");
            Assert.AreEqual("具有先手标志", e.Condition?.Predicate, "前提＝先手标志");
            Assert.AreEqual(1, e.Actions.Count, "单动作");
            Assert.IsTrue(e.Actions[0].Verb == ActionVerb.SecretDuel, "进行一次隐秘对抗");
        }

        // ==================== WM033 钟楼怪客 ====================

        /// <summary>
        /// 「**【隐秘】**传闻」必须用**持续授予**声明关键词（触发模板由引擎按关键词合成），
        /// 并把秘社标志前提挂在**那条持续效果**上；否则没有【隐秘】标志时也会触发传闻。
        /// </summary>
        [Scenario("SCN-WM033-WIRING-0AE6913E24")]
        public void TestWM033_隐秘传闻的前提挂在持续条目上()
        {
            var tmpl = Load("WM033_zhonglouguaike");

            var famous = Find(tmpl, "WM033_2_FamousIfSecret");
            Assert.IsNotNull(famous, "应有【隐秘】传闻");
            Assert.IsTrue(famous.Timing == EffectTiming.Continuous, "关键词＝持续授予（不是把触发模板塞进效果表）");
            Assert.IsNotNull(Grant(famous, "Keyword", FamousKeywordRule.Keyword), "授予的关键词＝传闻");
            Assert.AreEqual(CouncilMarks.Secret, famous.PrereqSpec?.Param, "前提＝本方秘社有【隐秘】");

            Assert.IsTrue(tmpl.HasInherentKeyword(FamousKeywordRule.Keyword), "模板层必须能认出「本卡具有传闻」");
        }

        /// <summary>
        /// 「移除一个时间标志」是**代价** ⇒ `CounterCost`（付不出就不能发动）；
        /// 「本方墓地中的法术或灾难牌」⇒ 目标区 Graveyard ＋ 两个子类别是 OR。
        /// </summary>
        [Scenario("SCN-WM033-WIRING-D41E9868BC")]
        public void TestWM033_时间标志代价与墓地取回()
        {
            var tmpl = Load("WM033_zhonglouguaike");
            var e = Find(tmpl, "WM033_3_RemoveTimeToRecoverSpell");
            Assert.IsNotNull(e, "应有『行动，移除一个时间标志：从本方墓地取回…』");

            Assert.IsNotNull(e.CounterCost, "移除时间标志是代价（CounterCost），不是动作");
            Assert.AreEqual(1, e.CounterCost.Amount, "代价 1 个");
            Assert.IsTrue(e.CounterCost.Markers.Contains("时间标志") && e.CounterCost.Markers.Contains("时间标记"),
                "「标志/标记」两种写法都要列（否则某种写法下付不出）");
            Assert.AreEqual(1, e.MaxUsesPerTurn, "每回合只能发动一次");

            Assert.IsTrue(e.Target.Kind == TargetKind.Graveyard, "目标在墓地");
            Assert.AreEqual("子类别:法术,灾难", e.Target.Filter, "「法术或灾难」＝ OR");
            Assert.IsTrue(e.Target.Restrictions.Contains(TargetRestriction.Friendly), "「本方」墓地");
            Assert.IsTrue(e.Actions[0].Verb == ActionVerb.Bounce, "移回手中＝Bounce");
        }

        // ==================== WM038 信徒烙印 ====================

        /// <summary>
        /// 三句均已接线：宿主类别、进场向宿主放标志、牺牲邪教徒减费。
        /// 宿主标志主体原语及真实结附行为见 JzWmLifecyclePrimitiveTests / JzWmCardWiringTests。
        /// </summary>
        [Scenario("SCN-WM038-WIRING-D77FD50733")]
        [Scenario("SCN-WM038-WIRING-FA24B6AF84")]
        [Scenario("SCN-WM038-WIRING-41E358E7D6")]
        public void TestWM038_类别授予与减费代价()
        {
            var tmpl = Load("WM038_xintulaoyin");

            var e1 = Find(tmpl, "WM038_1_HostGainsCultist");
            Assert.IsNotNull(e1, "应有『宿主额外具有邪教徒类别』");
            Assert.IsTrue(e1.GrantToHost, "授予落点＝宿主");
            Assert.IsNotNull(Grant(e1, "SubCategory", "邪教徒"), "类别授予走 `SubCategory`");

            var e3 = Find(tmpl, "WM038_3_TapSacCultistDiscount");
            Assert.IsNotNull(e3, "应有『快速行动，横置，牺牲一个邪教徒…』");
            Assert.IsTrue(e3.Timing == EffectTiming.AttachmentActivated, "附属的激活能力");
            Assert.AreEqual("快速", e3.ActivateWindow, "「快速行动」");
            Assert.AreEqual("横置本角色", e3.ActivateCondition, "「横置」＝横置本附属");
            Assert.IsTrue(e3.SacrificeCost != null && e3.SacrificeCost.SubCategories.Contains("邪教徒"), "「牺牲一个邪教徒」");

            var gain = e3.Actions[0];
            Assert.IsTrue(gain.Verb == ActionVerb.Gain, "费用减少走 Gain");
            Assert.AreEqual("费用减少", gain.Args[0], "属性＝费用减少");
            Assert.AreEqual("2", gain.Args[1], "−2");
            Assert.AreEqual("组织:鸣钟教派", gain.Args[2], "「鸣钟教派牌」＝组织筛选");
            Assert.AreEqual("一次性", gain.Args[3], "「下一张」＝一次性");

            var e2 = Find(tmpl, "WM038_2_EnterHostCounter");
            Assert.IsNotNull(e2, "应有进场向结附宿主放置时间标志");
            Assert.AreEqual(EffectTiming.EnterTrigger, e2.Timing, "标志在进场时放置");
            Assert.AreEqual(ActionVerb.PlaceCounter, e2.Actions[0].Verb, "使用标志原语");
            Assert.AreEqual("时间标志", e2.Actions[0].Args[0], "标志类型");
            Assert.AreEqual("1", e2.Actions[0].Args[1], "放置一个");
            Assert.AreEqual("结附宿主", e2.Actions[0].Args[2], "主体必须是宿主，不能落在附属自身");
            Assert.AreEqual(3, tmpl.EffectDataList.Count, "三句各有独立效果声明");
        }

        // ==================== WM039 P．S．C．精神分析师 ====================

        /// <summary>
        /// 「从**本方秘社**上移除一个【暴露】」＝秘社集合写法（秘社不是可选目标）；
        /// 卡文用逗号连接两段，授予图标独立结算。
        /// </summary>
        [Scenario("SCN-WM039-WIRING-D6E8C298E6")]
        public void TestWM039_秘社标志移除与授予独立()
        {
            var tmpl = Load("WM039_PSCjingshenfenxishi");
            var e = Find(tmpl, "WM039_2_RemoveExposedGainBlackEye");
            Assert.IsNotNull(e, "应有『行动1：移除一个【暴露】，获得［黑眼］』");
            Assert.AreEqual(1, e.Cost, "行动1");
            Assert.AreEqual(1, e.MaxUsesPerTurn, "每回合只能发动一次");

            var rm = e.Actions[0];
            Assert.IsTrue(rm.Verb == ActionVerb.RemoveCounter, "秘社标志走 RemoveCounter（不是 RemoveToken）");
            Assert.AreEqual(CouncilMarks.Exposed, rm.Args[0], "移除的是【暴露】");
            Assert.AreEqual("1", rm.Args[1], "一个");
            Assert.AreEqual("己方秘社", rm.Args[2], "本方秘社（秘社集合写法）");

            Assert.IsFalse(e.Actions[1].ThenDependent, "卡文没有要求移除成功才授予黑眼");
            Assert.AreEqual("黑眼", e.Actions[1].Args[0], "获得［黑眼］");
        }

        /// <summary>行为：秘社上有【暴露】时发动 ⇒ 标志 −1 且本卡获得［黑眼］（图标＋调查双通道）。</summary>
        public void TestWM039_行为_移除暴露并获得黑眼()
        {
            var game = NewGame();
            var tmpl = Load("WM039_PSCjingshenfenxishi");
            var card = OnField(game, tmpl, 1, FirstArea(game));

            GiveAssets(game, 1, 3);      // 行动1 的费用
            EnterActionStep(game);       // 「行动」窗口：自己的行动步骤 + 有行动权 + 空堆叠

            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 2);
            int before = CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed);
            Assert.IsTrue(before >= 1, $"前置：本方秘社应有【暴露】标志（实际 {before}）");

            var e = Find(tmpl, "WM039_2_RemoveExposedGainBlackEye");
            bool ok = game.EffectEngine.ActivateAbility(card, e, null);
            Assert.IsTrue(ok, "有【暴露】标志时应能发动");
            ResolveAll(game);            // 激活只是入堆叠，移除与授予发生在结算

            Assert.AreEqual(before - 1, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed),
                "发动后本方秘社【暴露】应 −1");
            Assert.IsTrue(card.HasIcon("黑眼"), "本卡应获得［黑眼］图标");
            Assert.IsTrue(card.GetAttribute("调查") >= 1, "［黑眼］应同时进入调查属性");
        }

        // ==================== WM042 新闻管控 ====================

        /// <summary>
        /// 事务卡的「快速行动」＝ `PlayTiming.Response`（写成 MainPhase＋限行动阶段会让"快速"失效）；
        /// 「选择一项」＝ `Modes`，与 `Actions` **不能并存**（并存时 `Actions` 被忽略）。
        /// </summary>
        [Scenario("SCN-WM042-WIRING-33B7B04644")]
        [Scenario("SCN-WM042-WIRING-76F26B6361")]
        [Scenario("SCN-WM042-WIRING-27DEB2577C")]
        [Scenario("SCN-WM042-WIRING-1CAC2EAD65")]
        public void TestWM042_二选一与所有秘社落点()
        {
            var tmpl = Load("WM042_xinwenguankong");

            var famous = Find(tmpl, "WM042_1_Famous");
            Assert.IsNotNull(famous, "「传闻」＝持续授予关键词");
            Assert.IsNotNull(Grant(famous, "Keyword", FamousKeywordRule.Keyword), "授予「传闻」");

            var e = Find(tmpl, "WM042_2_AllCouncilsExposed");
            Assert.IsNotNull(e, "应有『快速行动：选择一项…』");
            Assert.IsTrue(e.PlayTiming == PlayTiming.Response, "「快速行动」⇒ Response");
            Assert.IsTrue(e.Actions.Count == 0, "选择一项时不得同时写 Actions（会与 Modes 冲突）");
            Assert.AreEqual(2, e.Modes.Count, "两项");

            Assert.IsTrue(e.Modes[0].Actions[0].Verb == ActionVerb.PlaceCounter, "① 放置");
            Assert.AreEqual("所有秘社", e.Modes[0].Actions[0].Args[2], "「在所有秘社上各…」＝秘社集合写法");
            Assert.IsTrue(e.Modes[1].Actions[0].Verb == ActionVerb.RemoveCounter, "② 移除");
            Assert.AreEqual("所有秘社", e.Modes[1].Actions[0].Args[2], "同上");
            Assert.AreEqual(CouncilMarks.Exposed, e.Modes[1].Actions[0].Args[0], "移除的是【暴露】");
        }

        // ==================== WM052 隐居 ====================

        /// <summary>
        /// 「展示手中角色牌 → 以暗藏者置于目标地区」＝ `PlaceHandCardToArea`（**展示**必须写，否则变成偷偷放）；
        /// 「若本方秘社为隐士，预测1」是**动作级**条件 —— 写成整条门禁会让"放卡"一起不发动。
        /// </summary>
        [Scenario("SCN-WM052-WIRING-5743215328")]
        public void TestWM052_展示入场与动作级条件()
        {
            var tmpl = Load("WM052_yinju");
            var e = Find(tmpl, "WM052_2_PlaceHandCharacterCovert");
            Assert.IsNotNull(e, "应有行动能力");
            Assert.IsTrue(e.NeedsAreaTarget, "「目标地区」⇒ 打出时选地区");

            var place = e.Actions[0];
            Assert.IsTrue(place.Verb == ActionVerb.PlaceHandCardToArea, "从手中放置");
            Assert.AreEqual("类别:角色", place.Args[0], "只要角色牌");
            Assert.AreEqual("暗藏", place.Args[1], "以暗藏者状态");
            Assert.AreEqual("展示", place.Args[3], "卡文要求展示（FAQ：公开角色牌也可以）");

            var predict = e.Actions[1];
            Assert.IsTrue(predict.Verb == ActionVerb.Predict, "预测1");
            Assert.AreEqual("秘社是", predict.RequirePredicate, "「若本方秘社为隐士」应落在动作级条件上");
            Assert.AreEqual("隐士", predict.RequireParam, "秘社卡名＝隐士");
            Assert.IsTrue(e.Condition == null || e.Condition.Predicate == "Always",
                "不得把「隐士」写成整条效果的 Predicate（否则不是隐士时连放卡都不做）");
        }

        // ==================== WM063 黑市 ====================

        /// <summary>
        /// 「若**敌方**秘社上有【隐秘】，则敌方玩家也可以发动」＝ `BothSidesPrereq`（判**发动者**自己的秘社），
        /// 三条激活能力都要挂；「弃一张X牌」＝ `CardCost`（弃不出拒绝发动）。
        /// </summary>
        [Scenario("SCN-WM063-WIRING-B9F15E1300")]
        [Scenario("SCN-WM063-WIRING-BE9607561E")]
        [Scenario("SCN-WM063-WIRING-867D17D0E3")]
        public void TestWM063_双向发动与弃牌代价()
        {
            var tmpl = Load("WM063_heishi");
            Assert.IsTrue(tmpl.TargetRules[0].Kind == TargetKind.Council, "结附于秘社");

            var expected = new (string id, string filter)[]
            {
                ("WM063_1_DiscardSorceryDraw", "类别:事务"),
                ("WM063_2_DiscardCharacterCurb", "类别:角色"),
                ("WM063_3_DiscardAttachmentPlaceBlackBlade", "类别:附属"),
            };

            foreach (var (id, filter) in expected)
            {
                var e = Find(tmpl, id);
                Assert.IsNotNull(e, $"应有 {id}");
                Assert.AreEqual("秘社标志:隐秘:1", e.BothSidesPrereq, $"{id} 应带条件式双向发动");
                Assert.IsNotNull(e.CardCost, $"{id} 的「弃一张…」是代价");
                Assert.AreEqual("手牌", e.CardCost.FromZone, $"{id} 从手牌弃");
                Assert.AreEqual(filter, e.CardCost.Filter, $"{id} 的类别筛选");
                Assert.IsTrue(e.CardCost.AsDiscard, $"{id} 走弃牌出口（要广播 OnDiscard）");
            }

            var curb = Find(tmpl, "WM063_2_DiscardCharacterCurb");
            Assert.IsTrue(curb.Actions[0].Verb == ActionVerb.Curb, "「遏制2」");
            Assert.AreEqual("2", curb.Actions[0].Args[0], "遏制 2");

            var blade = Find(tmpl, "WM063_3_DiscardAttachmentPlaceBlackBlade");
            Assert.IsTrue(blade.Actions[0].Verb == ActionVerb.PlaceCounter, "放的是**标志**，不是图标授予");
            Assert.AreEqual("黑刀", blade.Actions[0].Args[0], "［黑刀］能力图标标志");
            Assert.AreEqual("目标", blade.Actions[0].Args[2], "放在目标角色上");
        }

        // ==================== WM072 虚实翻转 ====================

        /// <summary>
        /// 「移除…然后放置**等量**」＝ 跨动作取值：`上一条动作数量`。`Args[2]` 去重标签必须留空；
        /// 落点是「目标地区」而不是默认的"来源所在地区"（事务卡没有地区，写错会静默落空）。
        /// </summary>
        [Scenario("SCN-WM072-WIRING-6C3B3E5518")]
        public void TestWM072_跨动作等量放置()
        {
            var tmpl = Load("WM072_xushifanzhuan");
            var e = Find(tmpl, "WM072_2_SwapEnemyMarksToOwn");
            Assert.IsNotNull(e, "应有『移除…然后放置等量…』");
            Assert.IsTrue(e.NeedsAreaTarget, "「目标地区」");
            Assert.AreEqual("上一条动作数量", e.ValueExpr, "等量＝上一条动作的实际数量");

            Assert.AreEqual(2, e.Actions.Count, "先移除、后放置");
            var rm = e.Actions[0];
            Assert.IsTrue(rm.Verb == ActionVerb.RemoveToken, "地区势力标志走 RemoveToken");
            Assert.AreEqual("全部", rm.Args[1], "所有");
            Assert.AreEqual("对手", rm.Args[2], "敌方");
            Assert.AreEqual("目标地区", rm.Args[3], "落点＝目标地区");

            var place = e.Actions[1];
            Assert.IsTrue(place.Verb == ActionVerb.PlaceToken, "放置本方势力标志");
            Assert.AreEqual("$X", place.Args[1], "数量＝等量");
            Assert.AreEqual("", place.Args[2], "去重标签必须留空（普通放置不传）");
            Assert.AreEqual("目标地区", place.Args[3], "同地区");
        }

        // ==================== WM097 衰变计时器 ====================

        /// <summary>
        /// 「横置」付在本附属上，时间标志通过 `MoveAllCounters` 的类别参数限定。
        /// 本方秘社有【隐秘】是发动门禁，由生产行为用例验证响应期间移除隐秘后的结果。
        /// </summary>
        [Scenario("SCN-WM097-WIRING-129E07D93B")]
        [Scenario("SCN-WM097-WIRING-D40C9650EC")]
        public void TestWM097_横置与标志整组搬移()
        {
            var tmpl = Load("WM097_shuaibianjishiqi");

            var e1 = Find(tmpl, "WM097_1_TapPlaceTimeMarker");
            Assert.IsNotNull(e1, "应有『快速行动，横置：放一个时间标志』");
            Assert.AreEqual("横置本角色", e1.ActivateCondition, "横置的是本附属");
            Assert.AreEqual("自身", e1.Actions[0].Args[2], "标志放在本卡上");

            var e2 = Find(tmpl, "WM097_2_MoveAllTimeMarkersToTarget");
            Assert.IsNotNull(e2, "应有『把所有时间标志移到目标』");
            Assert.AreEqual("CouncilMarkAtLeast", e2.Condition?.Predicate, "发动条件是本方秘社标志阈值");
            Assert.AreEqual("隐秘,1", e2.Condition.Param);
            Assert.IsTrue(e2.Condition.PredicateAtTriggerOnly, "结算不再次判断发动前提");
            Assert.IsTrue(e2.Target.Kind == TargetKind.Character && e2.Target.KindAlt == TargetKind.Attachment,
                "目标＝角色或附属");

            var mv = e2.Actions[0];
            Assert.IsTrue(mv.Verb == ActionVerb.MoveAllCounters, "整组搬移");
            Assert.AreEqual("自身", mv.Args[0], "来源＝本卡");
            Assert.AreEqual("目标", mv.Args[1], "目的＝本次 target（不是槽号）");
            Assert.AreEqual("时间标志", mv.Args[2], "只移动时间标志");
        }
    }
}
