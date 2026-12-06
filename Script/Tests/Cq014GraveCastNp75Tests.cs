using System.Collections.Generic;
using System.Linq;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【NP75·2026-11-21】CQ014 盖罗涅的召令①「有条件的墓地打出 ＋ 弃一张【红】牌作额外费用」验收。
    ///
    /// <para>守五件事：</para>
    /// <list type="number">
    /// <item>结构：额外费用是 `DiscardColored("红")` ＋ `OnlyWhenSourceZone="墓地"`（不是无条件、不是展示）；</item>
    /// <item>许可：场上**有**名为盖罗涅的正面角色时，本卡可从墓地打出（`PlayPermissionZone="墓地"`）；</item>
    /// <item>拒绝：**没有**盖罗涅时不能从墓地打出（证明许可是前提门控的，不是"墓地行动"那种无条件 bool）；</item>
    /// <item>条件性：从**手牌**正常打出时**不弃**红牌（`OnlyWhenSourceZone` 生效）；</item>
    /// <item>fail-closed：手牌里没有【红】牌时，从墓地打出被拒（该额外费用必须支付）。</item>
    /// </list>
    ///
    /// <para>⚠ 本套件不守 ②（多地区生成）：`Cq014AreaAllocNp79Tests` 单独守（NP79 分配窗）。</para>
    /// </summary>
    public class Cq014GraveCastNp75Tests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";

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

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList) if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        /// <summary>造一张探针卡（角色需给 Defense；颜色决定忠诚/费用点数）。</summary>
        private static PlayerCardData Probe(string uid, CardCategory cat, int cost,
            string name = null, params CardColor[] colors)
            => ProbeU(uid, cat, cost, name, null, colors);

        /// <summary>同上，可显式给独有字段（F08 的"相似名字"反例需要它）。</summary>
        private static PlayerCardData ProbeU(string uid, CardCategory cat, int cost,
            string name, string uniqueField, params CardColor[] colors)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = name ?? ("探针_" + uid),
                UniqueField = uniqueField,
                Cost = cost,
                CategoryFlag = cat,
                Defense = (cat & CardCategory.Character) != 0 ? 3 : 0,
                Colors = new Array<CardColor>(),
                SubCategories = new Array<string>(),
                MagicDomains = new Array<MagicDomain>(),
            };
            foreach (var c in colors) { t.Colors.Add(c); }
            t._effectsInjected = true;
            return t;
        }

        /// <summary>给 P1 铺 3 张红资产（费用 3 ＋ 忠诚【红】2 都够）。</summary>
        private static void FundRed(GameInitializer g)
        {
            for (int i = 0; i < 3; i++)
            {
                var a = g.CardManager.CreateCardInstance(
                    Probe("TEST_RED_ASSET_" + i, CardCategory.Token, 0, null, CardColor.Red), 1);
                g.ZoneManager.MoveToAsset(a, 1);
            }
        }

        /// <summary>
        /// 【CQ-F08·2026-11-30】把**真实 CQ012**（全名「深渊惧影盖罗涅」、独有字段「盖罗涅」）放进地区。
        ///
        /// 必须用真实资源：旧用例自造了全名恰为「盖罗涅」的探针，于是"按完整卡名等值判定"
        /// 这条**错误实现**也能当场打出（测试绿、规则错）。真实卡的独有身份才是「盖罗涅」。
        /// </summary>
        private static CardInstance PlaceRealGailuonie(GameInitializer g, string areaUid, int pid = 1)
        {
            var tmpl = LoadCq("CQ012_shenyuanjuyinggailuonie");
            Assert.IsNotNull(tmpl, "真实 CQ012 模板应能加载");
            Assert.AreEqual("盖罗涅", tmpl.UniqueField, "★CQ012 的独有身份＝盖罗涅（卡文「名为盖罗涅的角色」指这一维）");
            Assert.AreEqual("深渊惧影盖罗涅", tmpl.CardName, "★全名带前缀：按全名等值判定不可能命中");
            var inst = g.CardManager.CreateCardInstance(tmpl, pid);
            g.ZoneManager.MoveToArea(inst, areaUid, pid);
            return inst;
        }

        /// <summary>
        /// 清空起始手牌：`NewGame()` 会发 6 张，颜色随机 ⇒ 不清空的话「候选只有 N 张红牌」
        /// 这类断言会被起始手牌里的红牌打乱（也会让「没有红牌」的负例**因为别的原因**通过）。
        /// 移到墓地即可（弃牌候选只看手牌区）。
        /// </summary>
        private static void ClearHand(GameInitializer g, int playerId)
        {
            var hand = new List<CardInstance>(g.ZoneManager.GetZoneCards(CardZone.Hand, playerId)
                                              ?? new List<CardInstance>());
            foreach (var c in hand) g.ZoneManager.MoveToGraveyard(c, playerId);
        }

        // ==================== 用例 ====================

        [Scenario("SCN-CQ014-STRUCT")]
        public void TestCQ014结构_额外费用与墓地自许可()
        {
            var tmpl = LoadCq("CQ014_gailuoniedezhaoling");
            Assert.IsNotNull(tmpl, "CQ014 模板应能加载");

            // 额外费用：弃红牌、只在墓地来源时收、必须支付
            Assert.IsNotNull(tmpl.ExtraCost, "CQ014 应声明额外费用");
            Assert.IsTrue(tmpl.ExtraCost.Kind == ExtraCostKind.DiscardColored,
                "★额外费用种类＝弃指定颜色手牌（不是展示、不是横置）");
            Assert.AreEqual("红", tmpl.ExtraCost.DiscardColor, "颜色＝【红】");
            Assert.IsTrue(tmpl.ExtraCost.Mandatory, "卡文是「需要弃」⇒ 必须支付");
            Assert.AreEqual("墓地", tmpl.ExtraCost.OnlyWhenSourceZone,
                "★只在从墓地打出时收（从手牌正常打出不弃）");

            // 持续效果：墓地生效 ＋ 墓地自许可 ＋ 前提＝操控名为盖罗涅的角色
            var e = Find(tmpl, "CQ014_1_PlayFromGraveyardIfGailuonie");
            Assert.IsNotNull(e, "应有一条墓地自许可的持续效果");
            Assert.IsTrue(e.Timing == EffectTiming.Continuous, "是持续效果");
            Assert.IsTrue(e.Scope == ZoneScope.Graveyard, "★生效区＝墓地（本卡在墓地时才判前提/发许可）");
            Assert.AreEqual("墓地", e.PlayPermissionZone, "允许的来源区＝墓地");
            Assert.IsTrue(e.PlayPermissionSelfOnly, "只许可本卡自己，不是所有卡");
            Assert.IsNotNull(e.PrereqSpec, "前提必须走结构化 PrereqSpec（文本字段不参与运行期重判）");
            Assert.IsTrue(e.PrereqSpec.Kind == PrereqKind.ControlsUniqueCharacter,
                "★前提种类＝操控**独有身份**为X的角色（CQ-F08：比 UniqueField，不是完整卡名）");
            Assert.AreEqual("盖罗涅", e.PrereqSpec.Param, "前提独有身份＝盖罗涅");
        }

        // 【JZ-A01·2026-11-24】第二个参数＝准入档案：本场景同时是"来源区打出"（`PlayPermissionZone`）的必需场景。
        [Scenario("SCN-CQ014-GRAVE-CAST", "SOURCE_ZONE_PLAY")]
        public void TestCQ014有盖罗涅_可从墓地打出且弃掉红牌()
        {
            var g = NewGame();
            FundRed(g);

            // 场上有一张**真实的**盖罗涅（CQ012：全名「深渊惧影盖罗涅」，独有字段「盖罗涅」）
            PlaceRealGailuonie(g, g.AreaManager.GetOrderedAreaUids()[0]);

            var spellTmpl = LoadCq("CQ014_gailuoniedezhaoling");
            var spell = g.CardManager.CreateCardInstance(spellTmpl, 1);
            g.ZoneManager.MoveToGraveyard(spell, 1);

            // 手牌里的一张红牌（将被弃）
            var red = g.CardManager.CreateCardInstance(
                Probe("TEST_HAND_RED", CardCategory.Token, 0, null, CardColor.Red), 1);
            g.ZoneManager.MoveToHand(red, 1);

            bool ok = g.TurnManager.PlayCard(1, spell.UID, null, null, null, -1, null,
                new List<string> { red.UID });
            Assert.IsTrue(ok, "★场上有盖罗涅 ⇒ 本卡可从墓地打出");
            Assert.IsTrue(red.CurrentZone == CardZone.Graveyard,
                "★额外费用已支付：指定的【红】手牌进了墓地");
        }

        [Scenario("SCN-CQ014-NO-GAILUONIE")]
        public void TestCQ014无盖罗涅_墓地打出被拒()
        {
            var g = NewGame();
            FundRed(g);

            var spellTmpl = LoadCq("CQ014_gailuoniedezhaoling");
            var spell = g.CardManager.CreateCardInstance(spellTmpl, 1);
            g.ZoneManager.MoveToGraveyard(spell, 1);

            var red = g.CardManager.CreateCardInstance(
                Probe("TEST_HAND_RED2", CardCategory.Token, 0, null, CardColor.Red), 1);
            g.ZoneManager.MoveToHand(red, 1);

            bool ok = g.TurnManager.PlayCard(1, spell.UID, null, null, null, -1, null,
                new List<string> { red.UID });
            Assert.IsFalse(ok, "★没有盖罗涅 ⇒ 不能从墓地打出（许可受前提门控，不是无条件「墓地行动」）");
            Assert.IsTrue(red.CurrentZone == CardZone.Hand, "被拒绝时那张红牌不该被弃");
        }

        /// <summary>
        /// 【CQ-F08·2026-11-30】名字里含「盖罗涅」但**独有身份不是**盖罗涅的角色 ⇒ 不满足前提。
        ///
        /// 这条守的是"不许把具名判定改成模糊/包含匹配"：CQ014 卡文说的是名为**盖罗涅**的角色
        /// （＝CQ012 的独有身份），「盖罗涅的学徒」只是名字里带这个词组。
        /// </summary>
        [Scenario("SCN-CQ014-FUZZY-NO")]
        public void TestCQ014相似名字不算_墓地打出被拒()
        {
            var g = NewGame();
            FundRed(g);

            var lookalike = g.CardManager.CreateCardInstance(
                ProbeU("TEST_LOOKALIKE", CardCategory.Character, 1, "盖罗涅的学徒", null), 1);
            g.ZoneManager.MoveToArea(lookalike, g.AreaManager.GetOrderedAreaUids()[0], 1);

            var spell = g.CardManager.CreateCardInstance(LoadCq("CQ014_gailuoniedezhaoling"), 1);
            g.ZoneManager.MoveToGraveyard(spell, 1);
            var red = g.CardManager.CreateCardInstance(
                Probe("TEST_HAND_RED_LOOK", CardCategory.Token, 0, null, CardColor.Red), 1);
            g.ZoneManager.MoveToHand(red, 1);

            bool ok = g.TurnManager.PlayCard(1, spell.UID, null, null, null, -1, null,
                new List<string> { red.UID });
            Assert.IsFalse(ok, "★名字里含「盖罗涅」但独有身份不是盖罗涅 ⇒ 不满足前提（不做模糊匹配）");
            Assert.IsTrue(red.CurrentZone == CardZone.Hand, "被拒绝时不该弃牌");
        }

        /// <summary>【CQ-F08】前提读的是"正面角色"：**暗藏**的 CQ012 不算（卡文「角色」指正面角色）。</summary>
        [Scenario("SCN-CQ014-COVERT-NO")]
        public void TestCQ014暗藏盖罗涅不算_墓地打出被拒()
        {
            var g = NewGame();
            FundRed(g);

            var gailuonie = PlaceRealGailuonie(g, g.AreaManager.GetOrderedAreaUids()[0]);
            gailuonie.SetCovert(true);
            Assert.IsTrue(gailuonie.IsCovert, "前置：CQ012 已是暗藏状态");

            var spell = g.CardManager.CreateCardInstance(LoadCq("CQ014_gailuoniedezhaoling"), 1);
            g.ZoneManager.MoveToGraveyard(spell, 1);
            var red = g.CardManager.CreateCardInstance(
                Probe("TEST_HAND_RED_COVERT", CardCategory.Token, 0, null, CardColor.Red), 1);
            g.ZoneManager.MoveToHand(red, 1);

            bool ok = g.TurnManager.PlayCard(1, spell.UID, null, null, null, -1, null,
                new List<string> { red.UID });
            Assert.IsFalse(ok, "★暗藏的盖罗涅不算「操控名为盖罗涅的角色」⇒ 不能从墓地打出");
            Assert.IsTrue(red.CurrentZone == CardZone.Hand, "被拒绝时不该弃牌");
        }

        /// <summary>【CQ-F08】前提按**控制者**判：敌方的 CQ012 不算「你操控」。</summary>
        [Scenario("SCN-CQ014-ENEMY-NO")]
        public void TestCQ014敌方盖罗涅不算_墓地打出被拒()
        {
            var g = NewGame();
            FundRed(g);

            PlaceRealGailuonie(g, g.AreaManager.GetOrderedAreaUids()[1], pid: 2);

            var spell = g.CardManager.CreateCardInstance(LoadCq("CQ014_gailuoniedezhaoling"), 1);
            g.ZoneManager.MoveToGraveyard(spell, 1);
            var red = g.CardManager.CreateCardInstance(
                Probe("TEST_HAND_RED_ENEMY", CardCategory.Token, 0, null, CardColor.Red), 1);
            g.ZoneManager.MoveToHand(red, 1);

            bool ok = g.TurnManager.PlayCard(1, spell.UID, null, null, null, -1, null,
                new List<string> { red.UID });
            Assert.IsFalse(ok, "★敌方操控的盖罗涅不满足「你操控」⇒ 不能从墓地打出");
            Assert.IsTrue(red.CurrentZone == CardZone.Hand, "被拒绝时不该弃牌");
        }

        [Scenario("SCN-CQ014-HAND-NO-DISCARD")]
        public void TestCQ014从手牌打出_不弃牌()
        {
            var g = NewGame();
            FundRed(g);

            var spellTmpl = LoadCq("CQ014_gailuoniedezhaoling");
            var spell = g.CardManager.CreateCardInstance(spellTmpl, 1);
            g.ZoneManager.MoveToHand(spell, 1);

            var red = g.CardManager.CreateCardInstance(
                Probe("TEST_HAND_RED3", CardCategory.Token, 0, null, CardColor.Red), 1);
            g.ZoneManager.MoveToHand(red, 1);

            // 不传 extraRevealUids：若 `OnlyWhenSourceZone` 没生效，这里会因为"必须支付但未指定"被拒
            bool ok = g.TurnManager.PlayCard(1, spell.UID, null, null);
            Assert.IsTrue(ok, "★从手牌打出不受「弃红牌」这条额外费用约束");
            Assert.IsTrue(red.CurrentZone == CardZone.Hand, "★手牌打出不该弃掉红牌");
        }

        [Scenario("SCN-CQ014-NO-RED")]
        public void TestCQ014没有红牌_墓地打出被拒()
        {
            var g = NewGame();
            FundRed(g);
            ClearHand(g, 1);   // 起始手牌颜色随机 ⇒ 先清空，"没有红牌"才是真前提

            PlaceRealGailuonie(g, g.AreaManager.GetOrderedAreaUids()[0]);

            var spellTmpl = LoadCq("CQ014_gailuoniedezhaoling");
            var spell = g.CardManager.CreateCardInstance(spellTmpl, 1);
            g.ZoneManager.MoveToGraveyard(spell, 1);

            // 手牌里只有蓝/无色牌，没有【红】
            var notRed = g.CardManager.CreateCardInstance(
                Probe("TEST_HAND_BLUE", CardCategory.Token, 0, null, CardColor.Blue), 1);
            g.ZoneManager.MoveToHand(notRed, 1);

            bool ok = g.TurnManager.PlayCard(1, spell.UID, null, null, null, -1, null,
                new List<string> { notRed.UID });
            Assert.IsFalse(ok, "★没有合法【红】手牌 ⇒ 该额外费用付不出 ⇒ 不能从墓地打出（fail-closed）");
            Assert.IsTrue(notRed.CurrentZone == CardZone.Hand, "非法指定的牌不该被动");
        }

        // ==================== 原语：生成指示物「横置进场」====================
        // 「横置进场」是**独立原语**（NP75 落地），用 `GenerateToken` 的 Args 标志表达，
        // 缺省不横置（旧卡行为逐字不变）⇒ 在这里单独钉住；② 的分配窗另见 `Cq014AreaAllocNp79Tests`。

        /// <summary>造一个只有一条「生成指示物」动作的探针，`flag` 为空＝旧写法（不横置）。</summary>
        private static CardInstance MakeTokenProbe(GameInitializer g, string uid, string flag)
        {
            var probe = Probe(uid, CardCategory.Token, 0);
            var args = new Array<string> { "TK008_xiejiaotu", "2", "目标地区" };
            if (!string.IsNullOrEmpty(flag)) args.Add(flag);
            probe.EffectDataList.Add(new EffectData
            {
                EffectId = uid + "_1",
                Timing = EffectTiming.EnterTrigger,
                Forced = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.GenerateToken, Args = args },
                },
            });
            return g.CardManager.CreateCardInstance(probe, 1);
        }

        [Scenario("SCN-CQ014-TOKEN-TAP")]
        public void TestCQ014横置进场原语()
        {
            var g = NewGame();
            var areas = g.AreaManager.GetOrderedAreaUids();

            // A：带 `横置进场` 标志 → 两个指示物都应是横置的
            var withFlag = MakeTokenProbe(g, "TEST_TAP_WITH", "横置进场");
            g.ZoneManager.MoveToArea(withFlag, areas[0], 1);
            EffectEngine.Instance.ResolveEffect(withFlag.PlayerTemplate.EffectDataList[0], withFlag, null, areas[0]);

            var tapped = g.ZoneManager.GetZoneCards(CardZone.AreaZone, 0, areas[0])
                .Where(c => c != null && c.PlayerTemplate?.UID == "TK008_xiejiaotu").ToList();
            Assert.AreEqual(2, tapped.Count, "生成 2 个邪教徒指示物");
            Assert.IsTrue(tapped.All(c => c.IsTapped), "★「横置进场」：生成即横置");

            // B：旧写法（不带标志）→ 不横置（标志位缺省＝旧行为逐字不变，不能"顺手全横置"）
            var plain = MakeTokenProbe(g, "TEST_TAP_PLAIN", null);
            g.ZoneManager.MoveToArea(plain, areas[1], 1);
            EffectEngine.Instance.ResolveEffect(plain.PlayerTemplate.EffectDataList[0], plain, null, areas[1]);

            var upright = g.ZoneManager.GetZoneCards(CardZone.AreaZone, 0, areas[1])
                .Where(c => c != null && c.PlayerTemplate?.UID == "TK008_xiejiaotu").ToList();
            Assert.AreEqual(2, upright.Count, "对照组也生成 2 个");
            Assert.IsTrue(upright.All(c => !c.IsTapped), "★不带标志 ⇒ 不横置（旧行为不变）");
        }

        // ==================== 选择窗（联机回环）====================
        // 额外费用是**必须支付**的费用 ⇒ 服务端必须弹窗（不能靠"未指指定就失败"把玩家堵死），
        // 且弹窗只在**从墓地打出**时出现（`OnlyWhenSourceZone`）、候选只列**该颜色**的手牌。

        /// <summary>联机桩：记请求并脚本化回包（只处理 `SelectHandCards`）。</summary>
        private sealed class DiscardGateway : Script.Net.IInputGateway
        {
            public readonly List<Script.Net.ChoiceRequest> Requests = new List<Script.Net.ChoiceRequest>();
            public bool CancelHandCards;
            public readonly List<string> Answers = new List<string>();

            public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(int playerId,
                Script.Net.ChoiceRequest req)
            {
                Requests.Add(req);
                var res = new Script.Net.ChoiceResult { RequestId = req.RequestId };
                if (req.RequestKind == Script.Net.ChoiceRequest.Kind.SelectHandCards)
                {
                    res.Cancelled = CancelHandCards;
                    res.Confirmed = !CancelHandCards;
                    foreach (var uid in Answers) res.SelectedUids.Add(uid);
                }
                else res.Cancelled = true;
                return System.Threading.Tasks.Task.FromResult(res);
            }
        }

        /// <summary>前置：盖罗涅在场 ＋ CQ014 在墓地 ＋ 手里两张红一张蓝。</summary>
        private static (CardInstance spell, CardInstance redA, CardInstance redB, CardInstance blue)
            SetupWindow(GameInitializer g)
        {
            FundRed(g);
            ClearHand(g, 1);   // 起始手牌颜色随机 ⇒ 清空后候选才是"恰好两张红牌"
            PlaceRealGailuonie(g, g.AreaManager.GetOrderedAreaUids()[0]);

            var spell = g.CardManager.CreateCardInstance(LoadCq("CQ014_gailuoniedezhaoling"), 1);
            g.ZoneManager.MoveToGraveyard(spell, 1);

            var redA = g.CardManager.CreateCardInstance(
                Probe("TEST_W_RED_A", CardCategory.Token, 0, "红甲", CardColor.Red), 1);
            var redB = g.CardManager.CreateCardInstance(
                Probe("TEST_W_RED_B", CardCategory.Token, 0, "红乙", CardColor.Red), 1);
            var blue = g.CardManager.CreateCardInstance(
                Probe("TEST_W_BLUE", CardCategory.Token, 0, "蓝丙", CardColor.Blue), 1);
            g.ZoneManager.MoveToHand(redA, 1);
            g.ZoneManager.MoveToHand(redB, 1);
            g.ZoneManager.MoveToHand(blue, 1);
            return (spell, redA, redB, blue);
        }

        [Scenario("SCN-CQ014-WINDOW-ZONE")]
        public void TestCQ014选择窗_只在墓地来源出现()
        {
            var g = NewGame();
            var (spell, redA, _, _) = SetupWindow(g);
            var tmpl = spell.PlayerTemplate;

            Assert.IsTrue(g.TurnManager.NeedsExtraCostRevealChoice(tmpl, spell),
                "★在墓地 ⇒ 需要弹『弃一张红牌』的窗");
            var cands = g.TurnManager.GetExtraCostDiscardCandidates(1, spell, "红");
            Assert.AreEqual(2, cands.Count, "★候选只列【红】手牌（蓝牌不列）");
            Assert.IsFalse(cands.Contains(spell), "★正在打出的本卡不在候选里（不能自己给自己付费）");

            // 同一张卡回到手牌：这条额外费用不适用 ⇒ 不该弹窗（`OnlyWhenSourceZone` 的唯一判据）
            g.ZoneManager.MoveToHand(spell, 1);
            Assert.IsFalse(g.TurnManager.NeedsExtraCostRevealChoice(tmpl, spell),
                "★从手牌打出不弹窗（卡文只对墓地打出提这条费用）");
        }

        [Scenario("SCN-CQ014-WINDOW-PICK")]
        public void TestCQ014联机_弹窗弃牌后成功打出()
        {
            var g = NewGame();
            var (spell, redA, redB, blue) = SetupWindow(g);
            var gw = new DiscardGateway { Answers = { redA.UID } };
            g.TurnManager.InputGateway = gw;

            bool ok = g.TurnManager.PlayWithExtraCostAsync(1, spell.UID, null, null).GetAwaiter().GetResult();

            Assert.IsTrue(ok, "★联机回环：选了红牌 ⇒ 从墓地打出成功");
            Assert.AreEqual(1, gw.Requests.Count, "只弹一次窗");
            var req = gw.Requests[0];
            Assert.IsTrue(req.RequestKind == Script.Net.ChoiceRequest.Kind.SelectHandCards, "窗类型＝手牌多选窗");
            Assert.IsTrue(req.ForceChoice, "★弃牌是费用（force）：不提供『跳过』");
            Assert.AreEqual(1, req.NumberMin, "必须恰好 1 张（下限 1）");
            Assert.AreEqual(1, req.NumberMax, "必须恰好 1 张（上限 1）");
            Assert.AreEqual(2, req.OptionUids.Count, "★候选只有两张红牌");
            Assert.IsFalse(req.OptionUids.Contains(blue.UID), "★蓝牌不该出现在候选里");
            Assert.IsTrue(redA.CurrentZone == CardZone.Graveyard, "★选中的红牌已弃进墓地（代价已付）");
            Assert.IsTrue(redB.CurrentZone == CardZone.Hand, "没选中的那张不动");
        }

        [Scenario("SCN-CQ014-WINDOW-CANCEL")]
        public void TestCQ014联机_取消弹窗则整次中止()
        {
            var g = NewGame();
            var (spell, redA, _, _) = SetupWindow(g);
            var gw = new DiscardGateway { CancelHandCards = true };
            g.TurnManager.InputGateway = gw;

            bool ok = g.TurnManager.PlayWithExtraCostAsync(1, spell.UID, null, null).GetAwaiter().GetResult();

            Assert.IsFalse(ok, "★取消＝不打出（卡仍留在墓地、费用一分未付）");
            Assert.IsTrue(spell.CurrentZone == CardZone.Graveyard, "牌没被打出，仍在墓地");
            Assert.IsTrue(redA.CurrentZone == CardZone.Hand, "代价一分未付：红牌仍在手牌");
        }
    }
}
