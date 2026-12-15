using System.Collections.Generic;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【秘社批次五】2026-11-01 用户第六轮报障的回归锚点（窗口规范 + 授予灵体 + 封印限制）：
    ///
    ///  ① 颂亡者② / 梦魇族群②"选墓地却弹错窗口" ⇒ 激活取目标必须按 **cat-1 / cat-2** 分流
    ///     （`CardPickChannel.Decide`：墓地属 cat-2 ⇒ 卡面选择窗；争夺区角色属 cat-1 ⇒ 场上高亮点选）。
    ///  ② 计时者①"秘社上没有附属时按钮置灰" ⇒ 混合目标（`Kind=Character + KindAlt=Attachment`）
    ///     必须把**争夺区那一半**也并进候选（`TargetZonePool.CollectUnified`）；旧实现只扫非争夺区。
    ///  ③ 颂亡者② 顺序：卡文"选择目标地区，令你墓地中的目标…角色牌正面进场"＝**先地区后卡**，
    ///     由服务端逐项下发（`ActivateAbilityWithChoicesAsync`），客户端不再本地先选卡。
    ///  ④ 貘组② 授予灵体：走完整激活链路（含牌作代价 + 入堆叠 + 解栈）后目标**真的**防止伤害。
    ///  ⑤ seal：一张已被封印的卡**可以**改封到另一个宿主（旧实现提示"先 unseal"，而 unseal 不存在）。
    ///  ⑥ 哨兵②"效果进入堆叠的时候就需要取目标暗藏者" ⇒ 两个 `TargetSlot` 在**入堆叠前**逐槽询问，
    ///     目的地＝槽②所在地区（入栈即锁定），不再是结算时引擎自动挑第一个锁定者。
    /// </summary>
    public class CouncilBatch5Tests : TestRunner
    {
        private const string CouncilDir = "res://Cards/Data/CouncilCards/JC/";

        private static CouncilCardData Load(string file)
            => ResourceLoader.Load<CouncilCardData>(CouncilDir + file + ".tres");

        private static EffectData Opt(CouncilCardData c, int optIndex, int effectIndex = 0)
            => c.ActivationOptions[optIndex].EffectDataList[effectIndex];

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261102 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static PlayerCardData Probe(string uid, CardCategory cat = CardCategory.Character,
            int cost = 0, string keyword = null, string sub = null)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost, CategoryFlag = cat,
                Defense = cat == CardCategory.Character ? 2 : -1,
            };
            if (sub != null) t.SubCategories.Add(sub);
            if (keyword != null)
            {
                var e = new EffectData { Timing = EffectTiming.Continuous };
                e.ContinuousGrants.Add(new EffectGrant { Kind = "Keyword", Value = keyword });
                t.EffectDataList.Add(e);
            }
            t._effectsInjected = true;
            return t;
        }

        private static void GiveAssets(GameInitializer game, int playerId, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var asset = game.CardManager.CreateCardInstance(
                    Probe($"TS_cb5_asset_{playerId}_{i}", CardCategory.Attachment), playerId);
                game.ZoneManager.MoveToAsset(asset, playerId);
            }
        }

        private static void EnterActionStep(GameInitializer game, int playerId = 1)
        {
            game.TurnManager.FirstPlayerId = playerId;
            game.TurnManager.PriorityPlayerId = playerId;
            game.TurnManager.EnterPhase(playerId == 1 ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond);
        }

        // ==================== ② 计时者①：混合目标必须并入争夺区 ====================

        /// <summary>
        /// 【B-MSJC013-2】用户实测："计时者的效果放置时间标志，**在秘社上没有附属的时候**按钮置灰了"。
        ///
        /// 根因：`TargetSpec{Kind=Character, KindAlt=Attachment}` 是**混合**声明，而 `TargetZonePool.Collect`
        /// 只枚举非争夺区 ⇒ "角色"那一半永远是 0 张。场上只有角色时 `HasLegalTarget`＝false ⇒ 能力恒置灰。
        /// 本用例锁：0 张附属、只有 1 个角色时该能力**可发动**。
        /// </summary>
        [Scenario("SCN-MSJC013-TARGET")]
        public void TestJishizhe_没有附属只有角色也能发动()
        {
            var game = NewGame();
            var council = game.CardManager.CreateCardInstance(Load("MSJC013_jishizhe"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);
            EnterActionStep(game);
            GiveAssets(game, 1, 6);

            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var charA = game.CardManager.CreateCardInstance(Probe("TS_cb5_char_only"), 1);
            game.ZoneManager.MoveToArea(charA, area, 1);

            var e1 = Opt(Load("MSJC013_jishizhe"), 0);
            Assert.IsTrue(ActivateEligibility.HasLegalTarget(council, e1, game.CardManager, game.PlayerManager),
                "场上有一个角色 ⇒ 『目标角色或附属』必须有合法目标（旧实现只看附属区 ⇒ 恒 0 ⇒ 按钮置灰）");
            Assert.IsTrue(ActivateEligibility.CheckActivateEffect(council, e1, game.TurnManager, game.PlayerManager,
                    game.CardManager, out string why),
                $"0 附属 + 1 角色时该能力必须可发动（服务端原因：{why}）");
        }

        /// <summary>
        /// 【B-MSJC013-3】用户实测："同时有**结附于秘社的附属**和**角色**都可以放置标记的时候应该弹出 CAT2"。
        ///
        /// 结附于秘社的附属是 **cat-2**（渲染在秘社旁、折叠成角标），争夺区角色是 cat-1。
        /// 按《选卡找卡UI优化方案》规则甲：候选里只要混进一张 cat-2 ⇒ **整单**走卡面选择窗。
        /// </summary>
        [Scenario("SCN-MSJC013-TARGET")]
        public void TestJishizhe_角色与秘社附属同时候选要走选择窗()
        {
            var game = NewGame();
            var council = game.CardManager.CreateCardInstance(Load("MSJC013_jishizhe"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);
            EnterActionStep(game);
            GiveAssets(game, 1, 6);

            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var charA = game.CardManager.CreateCardInstance(Probe("TS_cb5_char_mix"), 1);
            game.ZoneManager.MoveToArea(charA, area, 1);
            var att = game.CardManager.CreateCardInstance(Probe("TS_cb5_att_council", CardCategory.Attachment), 1);
            game.ZoneManager.AttachAndRegister(att, council);

            var e1 = Opt(Load("MSJC013_jishizhe"), 0);
            var pile = TargetZonePool.CollectUnified(e1.Target, council.ControllerId,
                game.CardManager, game.ZoneManager, game.PlayerManager, council.ZoneDetailId, council);
            Assert.IsTrue(pile.Contains(charA), "争夺区角色（cat-1 那一半）必须在候选里——否则玩家只能选附属");
            Assert.IsTrue(pile.Contains(att), "结附于秘社的附属（cat-2）也必须在候选里");
            Assert.AreEqual(2, pile.Count, "恰好两个候选（不多不少）");

            var kind = CardPickChannel.Decide(pile, 1, multiSelect: false);
            Assert.AreEqual(PickPresentation.CardGridWindow, kind,
                "候选里混有『结附于秘社的附属』⇒ 整单必须走卡面选择窗（CAT2），不能只给场上高亮");
        }

        /// <summary>
        /// 【B-MSJC014-4】卡文："选择目标本方角色，将其移动到**目标**具有锁定标志的角色或暗藏者所在的地区"
        /// —— 第二个"目标"只是**目的地锚点**，被移动的只有第一个目标。
        ///
        /// 引擎的 `ExecuteMultiTargetActions` 是"对每个已选卡目标各跑一遍动作序列"（JC021 语义），
        /// 若不加区分，哨兵②会把锁定者也 `Move` 一遍（实测日志出现两条"机动"）。
        /// 本用例锁契约：`ChosenExecCardUids`（执行用）滤掉 `ReferenceOnly` 槽，
        /// 而 `ChosenCardUids`（校验/入栈用）**保留**两槽（目标丢失判定与日志追溯都需要）。
        /// </summary>
        public void TestShaobing_参照槽不参与逐目标执行()
        {
            var e2 = Opt(Load("MSJC014_shaobing"), 1);
            var choices = MultiTargetSlots.Reconstruct(e2, "AREA_X",
                new List<string> { "UID_MOVER", "UID_ANCHOR" }, null);

            var exec = MultiTargetSlots.ChosenExecCardUids(e2, choices);
            Assert.AreEqual(1, exec.Count, "只有槽①（被移动的角色）是动作主体");
            Assert.AreEqual("UID_MOVER", exec[0], "执行对象＝槽①");

            var all = MultiTargetSlots.ChosenCardUids(e2, choices);
            Assert.AreEqual(2, all.Count, "校验/入栈仍保留两槽（目标丢失判定需要槽②）");
        }

        // ==================== ① 计时者②：消灭"角色**和附属**" ====================
        /// <summary>
        /// 【B-MSJC013-4】卡文："消灭所有其上有三个或更多时间标志的**角色和附属**，然后每有一个角色或附属
        /// 因此法被消灭，就抓一张牌。"
        ///
        /// 旧实现只扫 `CardZone.AreaZone` ⇒ **附属永远不在候选里**（附属一律存于 `AttachedZone`，
        /// 结附于角色/秘社/地区都一样）。而 ① 恰好能给"结附于秘社的附属"放标志 ⇒
        /// "标志放得上、永远清不掉"的死局。本用例锁：角色与附属都被消灭、标志不足的留下、按实际消灭数抓牌。
        /// </summary>
        [Scenario("SCN-R187-TIME")]
        public void TestJishizhe_消灭时间标志时附属必须与角色一并清理()
        {
            var game = NewGame();
            var council = game.CardManager.CreateCardInstance(Load("MSJC013_jishizhe"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);
            EnterActionStep(game);
            GiveAssets(game, 1, 6);
            var area = game.AreaManager.GetOrderedAreaUids()[0];

            var marked = game.CardManager.CreateCardInstance(Probe("TS_cb5_tm_char"), 1);
            game.ZoneManager.MoveToArea(marked, area, 1);
            marked.AddCounter("时间标志", 3);

            // 结附于秘社的附属 —— ① 的合法目标，② 也必须能清掉
            var att = game.CardManager.CreateCardInstance(Probe("TS_cb5_tm_att", CardCategory.Attachment), 1);
            game.ZoneManager.AttachAndRegister(att, council);
            att.AddCounter("时间标志", 3);

            var notEnough = game.CardManager.CreateCardInstance(Probe("TS_cb5_tm_low"), 1);
            game.ZoneManager.MoveToArea(notEnough, area, 1);
            notEnough.AddCounter("时间标志", 2);

            var covert = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JC125"), 2);
            game.ZoneManager.MoveToArea(covert, area, 2);
            var attachedCovert = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ072"), 2);
            game.ZoneManager.AttachAndRegister(attachedCovert, null, area);
            foreach (var card in new[] { covert, attachedCovert })
            {
                card.SetCovert(true);
                card.AddCounter("时间标志", 3); // 翻背会清空原标志，直接构造背面已有标志的边界。
                Assert.AreEqual(3, card.Counters["时间标志"]);
            }

            int handBefore = game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;

            var e2 = Opt(Load("MSJC013_jishizhe"), 1);
            Assert.IsTrue(game.EffectEngine.ActivateAbility(council, e2, null, -1,
                null, null, null, null, null), "3 费 + 横置 ⇒ 可以发动");
            DrainStack(game);

            Assert.AreEqual(CardZone.Graveyard, marked.CurrentZone, "≥3 个时间标志的角色必须被消灭");
            Assert.AreEqual(CardZone.Graveyard, att.CurrentZone,
                "≥3 个时间标志的**附属**也必须被消灭（卡文『角色和附属』；旧实现只扫争夺区 ⇒ 永远漏掉）");
            Assert.AreEqual(CardZone.AreaZone, notEnough.CurrentZone, "只有 2 个标志 ⇒ 不消灭");
            Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone, "有三个时间标志的暗藏者不算角色");
            Assert.AreEqual(CardZone.AttachedZone, attachedCovert.CurrentZone, "潜伏中的地区角色也不算附属");
            Assert.IsTrue(covert.IsCovert && attachedCovert.IsCovert);
            Assert.AreEqual(handBefore + 2, game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count,
                "每有一个角色或附属因此法被消灭就抓一张牌 ⇒ 实际消灭 2 张 ⇒ 抓 2 张");
        }

        // ==================== ①③ 颂亡者②：先地区、后墓地卡（且是选择窗） ====================
        /// <summary>
        /// 【B-MSJC016-3】用户实测："颂亡者墓地角色进场效果**弹出了错误的窗口**，检查一下弹出窗口规范，
        /// 选卡范围墓地应当弹出 CAT2"。
        ///
        /// 断言三件事：① 第一问是**目标地区**（卡文顺序）；② 第二问是**墓地卡**；③ 墓地候选按 cat-2 呈现。
        /// （旧实现由客户端先弹"请点场上高亮的卡"、目标却是墓地 ⇒ 玩家卡在点不动的窗上。）
        /// </summary>
        [Scenario("SCN-MSJC016-RAISE")]
        public void TestSongwang_先选地区后选墓地卡且墓地走选择窗()
        {
            var game = NewGame();
            var council = game.CardManager.CreateCardInstance(Load("MSJC016_songwangzhe"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);
            EnterActionStep(game);
            GiveAssets(game, 1, 10);

            var dead = game.CardManager.CreateCardInstance(Probe("TS_cb5_dead", CardCategory.Character), 1);
            dead.PlayerTemplate.MagicDomains.Add(MagicDomain.Death);
            game.ZoneManager.MoveToGraveyard(dead, 1);

            var e2 = Opt(Load("MSJC016_songwangzhe"), 1);
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            var task = game.TurnManager.ActivateAbilityWithChoicesAsync(1, council.UID, e2.EffectId, null, -1);
            _ = task;

            var req0 = gw.PendingRequestAt(0);
            Assert.IsNotNull(req0, "需选地区 + 需选卡：第一问必须挂起");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, req0.RequestKind, "第一问走选目标通道");
            var areas = game.AreaManager.GetOrderedAreaUids();
            Assert.IsTrue(req0.OptionUids.Count > 0 && req0.OptionUids.Contains(areas[0]),
                "第一问的候选必须是**地区**（卡文：选择目标地区…然后令墓地中的牌进场）");

            gw.AnswerAt(0, areas[0]);

            // 答完后待回应列表会**移除**已答项 ⇒ 下一条又是索引 0（不是 1）。
            var req1 = gw.PendingRequestAt(0);
            Assert.IsNotNull(req1, "选完地区后必须再问卡目标（旧实现由客户端先问卡，顺序相反）");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, req1.RequestKind, "卡目标同样走选目标通道");
            Assert.AreEqual(1, req1.OptionUids.Count, "墓地中只有 1 张【死】领域角色牌");
            Assert.AreEqual(dead.UID, req1.OptionUids[0], "候选就是那张死域角色（不在候选里的牌不能被选）");

            // ③ 呈现规范：这张候选在**墓地** ⇒ cat-2 ⇒ 卡面选择窗
            var insts = new List<CardInstance>();
            foreach (var u in req1.OptionUids)
            {
                var i = game.CardManager.GetInstance(u);
                if (i != null) insts.Add(i);
            }
            Assert.AreEqual(PickPresentation.CardGridWindow, CardPickChannel.Decide(insts, 1, false),
                "墓地目标必须走卡面选择窗（CAT2）——旧实现塞进『点场上高亮的卡』的提示窗，玩家无从点选");
        }

        // ==================== ① 颂亡者②：七张封印要排除目标卡 + 真封印到秘社 ====================

        /// <summary>
        /// 【B-MSJC016-4】用户实测："颂亡者封印七张卡到秘社将目标卡置入地区的效果**没有把卡封印到秘社**"；
        /// 且"至少墓地有 8 张卡才能用，因为选 7 张封印卡时不能选那张要置入地区的目标卡"。
        ///
        /// 两条根因：① `CardCost.CostAction = Seal{"自身","自身"}` 的 `subjectSide="自身"` 走
        /// `ResolveSeal` 的 default 分支 `SealAndReport(source, …)` ⇒ 把**秘社自己**封印了（选中那张根本没动）；
        /// ② `GetCardCostCandidates` 不排除目标卡 ⇒ 那张"要进场的死域角色"也能被选作封印代价。
        ///
        /// 本用例锁：① `GetCardCostCandidates(..., exclude=目标卡)` 候选不含目标卡（7 张封印候选里没有它）；
        /// ② 结算后 7 张真的进 `SealedCards`（不是秘社自封）；③ 目标卡正面进场到所选地区。
        /// </summary>
        [Scenario("SCN-MSJC016-RAISE")]
        public void TestSongwang_七张封印排除目标卡且真封印到秘社()
        {
            var game = NewGame();
            var council = game.CardManager.CreateCardInstance(Load("MSJC016_songwangzhe"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);
            EnterActionStep(game);
            GiveAssets(game, 1, 10);
            var area = game.AreaManager.GetOrderedAreaUids()[0];

            // 目标卡＝墓地中的【死】领域角色（要正面进场的那张）
            var target = game.CardManager.CreateCardInstance(Probe("TS_cb5_dead_char", CardCategory.Character), 1);
            target.PlayerTemplate.MagicDomains.Add(MagicDomain.Death);
            game.ZoneManager.MoveToGraveyard(target, 1);

            // 7 张普通牌（可作封印代价）+ 目标卡，共 8 张在墓地
            var seals = new List<CardInstance>();
            for (int i = 0; i < 7; i++)
            {
                var c = game.CardManager.CreateCardInstance(Probe("TS_cb5_sealgy" + i), 1);
                game.ZoneManager.MoveToGraveyard(c, 1);
                seals.Add(c);
            }

            var e2 = Opt(Load("MSJC016_songwangzhe"), 1);

            // ① 候选排除目标卡：7 张封印候选里**不含**那张死域角色
            var cands = game.EffectEngine.GetCardCostCandidates(council, e2.CardCost, target);
            Assert.AreEqual(7, cands.Count, "墓地 8 张 − 目标卡 1 张 = 7 张封印候选");
            Assert.IsFalse(cands.Contains(target), "『要进场的死域角色』不能同时被选作封印代价");
            Assert.IsTrue(cands.Contains(seals[0]) && cands.Contains(seals[6]), "7 张普通牌都在候选里");

            // ② 走完整激活链：选地区 → 选目标卡 → 选 7 张封印卡 → 入堆叠 → 解栈
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            var task = game.TurnManager.ActivateAbilityWithChoicesAsync(1, council.UID, e2.EffectId, null, -1);
            _ = task;

            var reqArea = gw.PendingRequestAt(0);
            Assert.IsNotNull(reqArea, "第一问＝目标地区");
            gw.AnswerAt(0, area);

            var reqTarget = gw.PendingRequestAt(0);
            Assert.IsNotNull(reqTarget, "第二问＝卡目标（要进场的死域角色）");
            Assert.IsTrue(reqTarget.OptionUids.Contains(target.UID), "目标卡候选就是那张死域角色");
            gw.AnswerAt(0, target.UID);

            var reqCost = gw.PendingRequestAt(0);
            Assert.IsNotNull(reqCost, "第三问＝7 张封印代价");
            Assert.AreEqual(7, reqCost.SelectCount, "一次选满 7 张");
            Assert.AreEqual(7, reqCost.OptionUids.Count, "代价候选恰 7 张（不含目标卡）");
            Assert.IsFalse(reqCost.OptionUids.Contains(target.UID), "代价窗里不得出现那张目标卡（它要进场，不能被封印）");
            var sealUids = new List<string>();
            foreach (var s in seals) sealUids.Add(s.UID);
            gw.AnswerManyAt(0, sealUids.ToArray());

            DrainStack(game);

            // ③ 7 张真的封印到秘社（不是秘社自封）
            Assert.AreEqual(7, council.SealedCards?.Count ?? 0, "七张牌必须真的封印在颂亡者上（旧实现 Seal{自身} 把秘社自己封印了）");
            foreach (var s in seals)
                Assert.IsTrue(council.SealedCards.Contains(s), $"封印候选 {s.UID} 应进入秘社的 SealedCards");
            Assert.AreEqual(CardZone.SealedZone, seals[0].CurrentZone, "封印牌进入封印区");
            Assert.AreEqual(council, seals[0].SealedBy, "封印牌指向颂亡者宿主");

            // ④ 目标卡正面进场到所选地区
            Assert.AreEqual(CardZone.AreaZone, target.CurrentZone, "目标死域角色必须正面进场到争夺区");
            Assert.AreEqual(area, target.ZoneDetailId, "进场到玩家所选的目标地区");
        }

        // ==================== ① 梦魇族群②：墓地目标 ====================        /// <summary>
        /// 【B-MSJC017-2】用户实测："梦魇族群选择墓地的角色应当弹出 CAT2"。
        /// 服务端候选 + 呈现形态一起断言：候选恰 1 张灵体角色，形态＝卡面选择窗。
        /// </summary>
        [Scenario("SCN-MSJC017-GRAVE")]
        public void TestMengyan_墓地候选必须走卡面选择窗()
        {
            var game = NewGame();
            var council = game.CardManager.CreateCardInstance(Load("MSJC017_mengyanzuqun"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);
            EnterActionStep(game);
            GiveAssets(game, 1, 8);

            var spirit = game.CardManager.CreateCardInstance(
                Probe("TS_cb5_spirit", CardCategory.Character, keyword: "灵体"), 1);
            game.ZoneManager.MoveToGraveyard(spirit, 1);
            var plain = game.CardManager.CreateCardInstance(Probe("TS_cb5_plain", CardCategory.Character), 1);
            game.ZoneManager.MoveToGraveyard(plain, 1);

            var e2 = Opt(Load("MSJC017_mengyanzuqun"), 1);
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            var task = game.TurnManager.ActivateAbilityWithChoicesAsync(1, council.UID, e2.EffectId, null, -1);
            _ = task;

            var req = gw.PendingRequestAt(0);
            Assert.IsNotNull(req, "墓地目标必须由服务端下发选择请求");
            Assert.AreEqual(1, req.OptionUids.Count, "只有那张灵体角色合法");
            Assert.AreEqual(spirit.UID, req.OptionUids[0], "普通角色不是『灵体角色』，不得进候选");

            var insts = new List<CardInstance> { spirit };
            Assert.AreEqual(PickPresentation.CardGridWindow, CardPickChannel.Decide(insts, 1, false),
                "墓地候选 ⇒ CAT2（卡面 + 所在区域标签 + 确认）");
        }

        // ==================== 哨兵②：争夺区角色＝CAT1 ====================

        /// <summary>
        /// 【B-MSJC014-2】用户口径："哨兵效果移动本方角色到目标有锁定标志的暗藏者地区**应当弹出 CAT1**"。
        /// 被移动者是我方争夺区角色（cat-1）⇒ 场上高亮 + 左键点选，**不**弹卡面选择窗。
        /// </summary>
        public void TestShaobing_本方角色候选按cat1呈现()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var mine = game.CardManager.CreateCardInstance(Probe("TS_cb5_mine"), 1);
            game.ZoneManager.MoveToArea(mine, area, 1);

            var kind = CardPickChannel.Decide(new List<CardInstance> { mine }, 1, false);
            Assert.AreEqual(PickPresentation.FieldSingle, kind,
                "争夺区角色是 cat-1 ⇒ 场上高亮 + 点选（CAT1），不是卡面选择窗");
        }

        /// <summary>
        /// 【B-MSJC014-3】用户口径："哨兵效果移动本方角色到目标有锁定标志的暗藏者地区**应当弹出 CAT1，
        /// 并且效果进入堆叠的时候就需要取目标暗藏者**"。
        ///
        /// 卡文："选择目标本方角色，将其移动到目标具有锁定标志的角色或暗藏者所在的地区" ——
        /// 两个卡目标都在**发动时**选定，缺一不可；旧实现由引擎在结算时"按地区顺序取第一个带锁定标志的卡"
        /// （玩家没得选，且与卡文的"目标"措辞不符）。
        ///
        /// 本用例锁四件事：
        ///  ① 两个槽都挂在**入堆叠之前**（不是结算时）；
        ///  ② 槽①（被移动的本方角色）与槽②（具锁定标志的角色/暗藏者）**分两次**请求、候选互不串；
        ///  ③ `StackEntry.TargetCardUids` 与槽序对齐（两个 UID 都在，且顺序＝槽序）；
        ///  ④ `StackEntry.TargetAreaId` ＝**槽②所在地区**（玩家选谁就去谁那儿，入栈即锁定）。
        /// </summary>
        [Scenario("SCN-MSJC014-MOVE")]
        public void TestShaobing_两个槽在入堆叠前逐槽询问且目的地由槽二决定()
        {
            var game = NewGame();
            var council = game.CardManager.CreateCardInstance(Load("MSJC014_shaobing"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);
            EnterActionStep(game);
            GiveAssets(game, 1, 6);

            var areas = game.AreaManager.GetOrderedAreaUids();
            string areaA = areas[0], areaB = areas[1];

            var mover = game.CardManager.CreateCardInstance(Probe("TS_cb5_mover"), 1);
            game.ZoneManager.MoveToArea(mover, areaA, 1);

            // 槽②的合法候选：敌方**暗藏者** + 锁定标志（卡文"角色或暗藏者"，故用暗藏者验证 IncludeCovert）
            var locked = game.CardManager.CreateCardInstance(Probe("TS_cb5_locked"), 2);
            game.ZoneManager.MoveToArea(locked, areaB, 2);
            locked.SetCovert(true);                 // 暗藏者（`IsCovert` 是 `MapInstanceToTargetKind` 的判据）
            locked.AddCounter("锁定标志", 1);

            // 干扰项：我方另一个角色（无标志）——不得进槽②候选
            var bystander = game.CardManager.CreateCardInstance(Probe("TS_cb5_bystander"), 1);
            game.ZoneManager.MoveToArea(bystander, areaB, 1);

            var e2 = Opt(Load("MSJC014_shaobing"), 1);
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            var task = game.TurnManager.ActivateAbilityWithChoicesAsync(1, council.UID, e2.EffectId, null, -1);
            _ = task;

            // ---------- 槽①：被移动的本方角色 ----------
            var req0 = gw.PendingRequestAt(0);
            Assert.IsNotNull(req0, "哨兵② 两个卡目标槽 ⇒ 入堆叠前必须挂起询问（旧实现在结算时才问）");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, req0.RequestKind, "卡目标走选目标通道");
            Assert.AreEqual("请选择要移动的本方角色", req0.Prompt, "第一问是卡文顺序里的第一个目标");
            Assert.AreEqual(2, req0.OptionUids.Count, "我方两个争夺区角色都是候选");
            Assert.IsTrue(req0.OptionUids.Contains(mover.UID), "被移动者候选含我方角色");
            Assert.IsFalse(req0.OptionUids.Contains(locked.UID), "敌方暗藏者不能作为『本方角色』");
            Assert.AreEqual(PickPresentation.FieldSingle,
                CardPickChannel.Decide(new List<CardInstance> { mover, bystander }, 1, false),
                "槽①全是争夺区角色 ⇒ CAT1（场上高亮 + 点选）");

            gw.AnswerAt(0, mover.UID);

            // ---------- 槽②：具锁定标志的角色/暗藏者 ----------
            var req1 = gw.PendingRequestAt(0);
            Assert.IsNotNull(req1, "槽①答完必须**立刻**问槽②（进入堆叠时就要取目标暗藏者）");
            Assert.AreEqual("请选择具有锁定标志的角色或暗藏者", req1.Prompt, "第二问是目的地参照");
            Assert.AreEqual(1, req1.OptionUids.Count, "只有那张带锁定标志的暗藏者");
            Assert.AreEqual(locked.UID, req1.OptionUids[0], "无标志的我方角色不得进候选");
            Assert.AreEqual(PickPresentation.FieldSingle,
                CardPickChannel.Decide(new List<CardInstance> { locked }, 1, false),
                "槽②是争夺区暗藏者 ⇒ CAT1（用户口径：应当弹出 CAT1）");

            gw.AnswerAt(0, locked.UID);
            Assert.AreEqual(0, gw.PendingCount, "两槽答完不得再问第三个窗");

            // ---------- 入堆叠：两个槽的选定结果都锁定 ----------
            Assert.AreEqual(1, game.StackManager.Entries.Count, "选完两槽即入堆叠");
            var entry = game.StackManager.Entries[0];
            Assert.AreEqual(2, entry.TargetCardUids.Count,
                "`TargetCardUids` 必须与 `TargetSlots` 同序同数（槽①被移动者 + 槽②锁定者）");
            Assert.AreEqual(mover.UID, entry.TargetCardUids[0], "槽序①＝被移动的本方角色");
            Assert.AreEqual(locked.UID, entry.TargetCardUids[1], "槽序②＝具锁定标志的暗藏者");

            // ---------- 解栈：移动到槽②暗藏者**当前**所在地区（动态，非入栈时静态地区快照） ----------
            DrainStack(game);
            Assert.AreEqual(CardZone.AreaZone, mover.CurrentZone, "被移动者仍在争夺区");
            Assert.AreEqual(areaB, mover.ZoneDetailId, "移动到槽②暗藏者**当前**所在地区（areaB）");
        }

        /// <summary>
        /// 【B-MSJC014-2 用户口径·批次六】"移动角色**以暗藏者为目标**…会因为这个暗藏者版本号变动效果丢失"。
        /// 槽②暗藏者翻面（`SetCovert` 会 `BumpVersion`）⇒ 结算前 `PruneLostMultiTargets` 把它从 `TargetCardUids`
        /// 剔除 ⇒ `Move{"目标","目标2所在地区"}` 读不到槽②卡 ⇒ 目的地为空 ⇒ **不移动**（效果丢失）。
        /// </summary>
        [Scenario("SCN-MSJC014-MOVE")]
        public void TestShaobing_暗藏者翻面则移动效果丢失()
        {
            var game = NewGame();
            var council = game.CardManager.CreateCardInstance(Load("MSJC014_shaobing"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);
            EnterActionStep(game);
            GiveAssets(game, 1, 6);

            var areas = game.AreaManager.GetOrderedAreaUids();
            string areaA = areas[0], areaB = areas[1];

            var mover = game.CardManager.CreateCardInstance(Probe("TS_cb5_mover_flip"), 1);
            game.ZoneManager.MoveToArea(mover, areaA, 1);

            var locked = game.CardManager.CreateCardInstance(Probe("TS_cb5_locked_flip"), 2);
            game.ZoneManager.MoveToArea(locked, areaB, 2);
            locked.SetCovert(true);
            locked.AddCounter("锁定标志", 1);

            var e2 = Opt(Load("MSJC014_shaobing"), 1);
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            var task = game.TurnManager.ActivateAbilityWithChoicesAsync(1, council.UID, e2.EffectId, null, -1);
            _ = task;

            gw.AnswerAt(0, mover.UID);    // 槽①：被移动者
            gw.AnswerAt(0, locked.UID);   // 槽②：暗藏者
            Assert.AreEqual(1, game.StackManager.Entries.Count, "入堆叠");

            // 入堆叠后、结算前：暗藏者翻面 ⇒ 版本号变动（`SetCovert` BumpVersion）
            locked.SetCovert(false);

            DrainStack(game);
            Assert.AreEqual(CardZone.AreaZone, mover.CurrentZone, "被移动者仍留在争夺区");
            Assert.AreEqual(areaA, mover.ZoneDetailId,
                "暗藏者翻面（版本号变动）⇒ 效果丢失 ⇒ 移动**没有**发生（仍在原地区 areaA）");
        }

        // ==================== ④ 貘组②：授予灵体（完整链路） ====================

        /// <summary>
        /// 【B-MSJC010-5】用户实测："貘组效果**授予灵体**后依然受到伤害就死亡了"。
        ///
        /// 走**完整**激活链路（牌作代价 → 入堆叠 → 解栈），再验证"灵体真的挡住了伤害"：
        /// `IsSpiritPrevention` 为 true 是伤害收口 `CardManager.DealDamageToInstance` 的唯一入口判据。
        /// 旧用例只锁了"剥夺"方向，授予方向没有任何锚点 ⇒ 这次一起补上。
        /// </summary>
        [Scenario("SCN-MSJC010-SPIRIT")]
        public void TestMozu_授予灵体后确实防止伤害()
        {
            var game = NewGame();
            var council = game.CardManager.CreateCardInstance(Load("MSJC010_mozu"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);
            EnterActionStep(game);
            GiveAssets(game, 1, 6);

            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var target = game.CardManager.CreateCardInstance(Probe("TS_cb5_grant_tgt"), 1);
            game.ZoneManager.MoveToArea(target, area, 1);
            // 本方领域图标占优（灵体是**条件型**防止：本方图标 > 对手 才生效）
            for (int i = 0; i < 2; i++)
            {
                var dom = game.CardManager.CreateCardInstance(Probe($"TS_cb5_dom_{i}"), 1);
                dom.PlayerTemplate.MagicDomains.Add(MagicDomain.Death);
                game.ZoneManager.MoveToArea(dom, area, 1);
            }
            Assert.IsFalse(DamageRules.IsSpiritPrevention(target, game.ZoneManager), "前置：授予前不是灵体");

            // 代价：一张封印在貘组上的牌
            var cost = game.CardManager.CreateCardInstance(Probe("TS_cb5_seal_cost", CardCategory.Sorcery), 1);
            game.ZoneManager.MoveToHand(cost, 1);
            Assert.IsTrue(game.TurnManager.SealCard(cost, council), "前置：代价牌已封印在貘组上");

            var e2a = Opt(Load("MSJC010_mozu"), 1, 0);
            bool ok = game.EffectEngine.ActivateAbility(council, e2a, target, -1,
                null, null, null, null, new List<string> { cost.UID });
            Assert.IsTrue(ok, "2 费 + 一张封印牌作代价 ⇒ 可以发动");

            DrainStack(game);

            Assert.IsTrue(target.HasActiveKeyword("灵体"), "解栈后目标必须真的获得【灵体】");
            Assert.IsTrue(DamageRules.IsSpiritPrevention(target, game.ZoneManager),
                "灵体必须真的防止伤害（条件满足：本方领域图标 > 对手）——否则『授予灵体』是空转");
            Assert.IsFalse(council.HasActiveKeyword("灵体"), "效果不能落到秘社自己身上（『目标』解析错了的典型症状）");
        }

        // ==================== ⑤ seal：可以改封到新宿主 ====================

        /// <summary>
        /// 【B-SEAL-1】【B-MSJC010-5】用户口径 2026-11-01："检查一下 seal 有没有禁止一张已经被封印的卡再次封印给其他卡，**不应该限制**"。
        ///
        /// 旧实现：`SealCard` 见 `SealedBy != null` 直接失败，PM 面板还会提示"…已经被…封印，先 unseal"，
        /// 而 `unseal` 在生产里不存在 ⇒ 玩家被指引去做一件做不到的事。
        /// 现在：改封＝先摘掉旧宿主上的关联（旧宿主无封印卡时 `IsSealed` 复位），再建新关联。
        /// </summary>
        public void TestSeal_已被封印的卡可以改封到新宿主()
        {
            var game = NewGame();
            var hostA = game.CardManager.CreateCardInstance(Load("MSJC010_mozu"), 1);
            game.ZoneManager.MoveToCouncil(hostA, 1);
            var hostB = game.CardManager.CreateCardInstance(Load("MSJC016_songwangzhe"), 2);
            game.ZoneManager.MoveToCouncil(hostB, 2);

            var seal = game.CardManager.CreateCardInstance(Probe("TS_cb5_seal", CardCategory.Sorcery), 1);
            game.ZoneManager.MoveToHand(seal, 1);

            Assert.IsTrue(game.TurnManager.SealCard(seal, hostA), "第一次封印成功");
            Assert.IsTrue(hostA.SealedCards.Contains(seal) && hostA.IsSealed, "旧宿主记录到它");

            Assert.IsTrue(game.TurnManager.SealCard(seal, hostB),
                "已被封印的卡**必须**能改封到另一个宿主（旧实现直接失败）");
            Assert.AreEqual(hostB, seal.SealedBy, "封印指向新宿主");
            Assert.IsTrue(hostB.SealedCards.Contains(seal), "新宿主的列表里有它");
            Assert.IsFalse(hostA.SealedCards.Contains(seal), "旧宿主的列表里不再有它（不留幽灵条目）");
            Assert.IsFalse(hostA.IsSealed, "旧宿主已无封印卡 ⇒ IsSealed 复位");
        }
    }
}
