using System.Collections.Generic;
using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;
using Cards.Script.CouncilCards.JC;

namespace Script.Tests
{
    /// <summary>
    /// 【秘社批次四】2026-11-01 用户第五轮报障的回归锚点（9 条，逐条对应）：
    ///
    ///  ① 哨兵② 场上多个锁定者无法移动 → 结算时**弹出选择窗**让玩家选一个锁定者（`SelectZoneCard`）。
    ///  ② 隐士 开局【隐秘】标志**没经过堆叠** → 改为入堆叠（`PushActivationToStack`），解栈后才放。
    ///  ③ 计时者① / SPT② "有合法目标却置灰且显示无合法目标" → 置灰原因改由服务端在判定处产出
    ///     （`CheckActivateEffect(out reason)` → `ActivationAbilitySnap.BlockReason`），UI 只显示不猜。
    ///  ④ 梦魇②（墓地灵体角色）/ 颂亡者②（墓地死域角色）恒置灰 → `StaticSubCategory` 认**类别词**
    ///     （角色/附属/事务）且 `Param="灵体|角色"` 按 '|' 分段；投影侧补 `TargetSpec.Filter`（与候选侧同源）。
    ///  ⑤ SPT① 获得杀伤后对抗伤害没增加 → `Gain{"杀伤"}` 落到了关键字通道，改走**属性**通道。
    ///  ⑥ 貘组② 剥夺灵体后仍按灵体处理 → `HasActiveKeyword` 增加**压制层**（印刷关键字也能被剥夺，到期恢复）。
    ///  ⑦ 貘组③ 选两张牌弹了两次窗 → 选卡窗新增 `SelectCount`（缺省 1），一个窗选满 N 张才能确认。
    /// </summary>
    public class CouncilBatch4Tests : TestRunner
    {
        private const string CouncilDir = "res://Cards/Data/CouncilCards/JC/";

        private static CouncilCardData Load(string file)
            => ResourceLoader.Load<CouncilCardData>(CouncilDir + file + ".tres");

        private static EffectData Opt(CouncilCardData c, int optIndex, int effectIndex = 0)
            => c.ActivationOptions[optIndex].EffectDataList[effectIndex];

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261101 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static GameInitializer NewLobbyGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261101 };
            game.InitializeAll();
            game.DealOpeningHands();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        /// <summary>探针卡：可指定类别 / 子类别 / 词条 / 魔法领域 / 战力。</summary>
        private static PlayerCardData Probe(string uid, CardCategory cat = CardCategory.Character,
            int cost = 0, string keyword = null, string subCategory = null, MagicDomain? domain = null)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost, CategoryFlag = cat,
                Defense = cat == CardCategory.Character ? 2 : -1,
            };
            if (subCategory != null) t.SubCategories.Add(subCategory);
            if (domain != null) t.MagicDomains.Add(domain.Value);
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
                    Probe($"TS_cb4_asset_{playerId}_{i}", CardCategory.Attachment), playerId);
                game.ZoneManager.MoveToAsset(asset, playerId);
            }
        }

        private static void EnterActionStep(GameInitializer game, int playerId = 1)
        {
            game.TurnManager.FirstPlayerId = playerId;
            game.TurnManager.PriorityPlayerId = playerId;
            game.TurnManager.EnterPhase(playerId == 1 ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond);
        }

        // ==================== ① 哨兵②：多个锁定者要玩家选 ====================

        public void TestShaobing_移动者不能占用后槽唯一锁定者()
        {
            foreach (bool another in new[] { false, true })
            {
                var game = NewGame();
                var council = game.CardManager.CreateCardInstance(Load("MSJC014_shaobing"), 1);
                game.ZoneManager.MoveToCouncil(council, 1);
                EnterActionStep(game);
                GiveAssets(game, 1, 6);
                var areas = game.AreaManager.GetOrderedAreaUids();
                var locked = JzWmFixture.Field(game, Probe("locked"), 1, 1);
                locked.AddCounter("锁定标志", 1);
                var mover = JzWmFixture.Field(game, Probe("mover"));
                if (another)
                    JzWmFixture.Field(game, Probe("second"), 2).AddCounter("锁定标志", 1);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                var effect = Opt(Load("MSJC014_shaobing"), 1);
                var task = game.TurnManager.ActivateAbilityWithChoicesAsync(1, council.UID, effect.EffectId, null, -1);
                var first = gateway.PendingRequestAt(0);
                Assert.IsNotNull(first);
                Assert.IsTrue(first.OptionUids.Contains(mover.UID));
                Assert.AreEqual(another, first.OptionUids.Contains(locked.UID),
                    "若占用唯一锁定者会导致下一必选槽无解，不应将它作为第一槽候选");
                gateway.AnswerAt(0, mover.UID);
                Assert.IsTrue(gateway.PendingRequestAt(0).OptionUids.Contains(locked.UID));
                gateway.AnswerAt(0, locked.UID);
                Assert.IsTrue(task.IsCompletedSuccessfully && task.Result);
                Assert.AreEqual(0, gateway.PendingCount);
                DrainStack(game);
                Assert.AreEqual(areas[1], mover.ZoneDetailId);
            }
        }

        /// <summary>
        /// 【B-MSJC014-1】用户实测："场上如果有多个有锁定标记的暗藏者无法正常移动，需要额外弹出一个选择窗，
        /// 玩家选择一个目标有锁定标记的暗藏者"。
        ///
        /// 【2026-11-01·批次五 改口径】用户随后明确："效果**进入堆叠的时候**就需要取目标暗藏者"——
        /// 所以这个选择窗从"结算时弹"前移到"**入堆叠前**弹"（`TargetSlots` 逐槽询问）。
        /// 本用例锁：多个锁定者时槽②候选是全部锁定者，选**第二个** ⇒ 入栈就把目的地锁定为它所在地区，
        /// 解栈后角色真的到了那里（不是确定性第一个）。
        /// </summary>
        public void TestShaobing_多个锁定者必须让玩家选()
        {
            var game = NewGame();
            var council = game.CardManager.CreateCardInstance(Load("MSJC014_shaobing"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);
            EnterActionStep(game);
            GiveAssets(game, 1, 6);
            var areas = game.AreaManager.GetOrderedAreaUids();
            string areaA = areas[0], areaB = areas[1];

            // 两个"敌方暗藏者"，各在不同地区，各带一个锁定标志
            var covertA = game.CardManager.CreateCardInstance(Probe("TS_cb4_covert_a"), 2);
            game.ZoneManager.MoveToArea(covertA, areaA, 2);
            covertA.SetCovert(true);
            covertA.AddCounter("锁定标志", 1);
            var covertB = game.CardManager.CreateCardInstance(Probe("TS_cb4_covert_b"), 2);
            game.ZoneManager.MoveToArea(covertB, areaB, 2);
            covertB.SetCovert(true);
            covertB.AddCounter("锁定标志", 1);

            // 被移动的本方角色（在地区 A，确保"移动"真的发生了：目的地是地区 B）
            var mine = game.CardManager.CreateCardInstance(Probe("TS_cb4_mine"), 1);
            game.ZoneManager.MoveToArea(mine, areaA, 1);

            var e2 = Opt(Load("MSJC014_shaobing"), 1);
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            var task = game.TurnManager.ActivateAbilityWithChoicesAsync(1, council.UID, e2.EffectId, null, -1);
            _ = task;

            var req0 = gw.PendingRequestAt(0);
            Assert.IsNotNull(req0, "两槽 ⇒ 入堆叠前必须先问槽①");
            Assert.AreEqual("请选择要移动的本方角色", req0.Prompt, "槽①＝被移动的本方角色");
            gw.AnswerAt(0, mine.UID);

            var req1 = gw.PendingRequestAt(0);
            Assert.IsNotNull(req1, "槽①答完立刻问槽②（多个锁定者时玩家必须能挑）");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, req1.RequestKind, "卡目标走选目标通道");
            Assert.AreEqual(2, req1.OptionUids.Count, "两个锁定者都应出现在候选里");
            Assert.IsTrue(req1.OptionUids.Contains(covertB.UID), "第二个锁定者也必须可选（否则等于没得选）");
            gw.AnswerAt(0, covertB.UID);
            Assert.AreEqual(0, gw.PendingCount, "两槽答完即入堆叠，不再有第三窗");

            var entry = game.StackManager.Entries[0];
            // 【2026-11-01·哨兵② 用户口径】目的地**不再**在入堆叠时静态解算进 `TargetAreaId`——
            // 而是结算时由 `Move{"目标","目标2所在地区"}` 读槽②暗藏者**当前**地区动态解析（以暗藏者为目标，
            // 不是以地区为目标）。故 `TargetAreaId` 应为空，槽②记的是玩家选的那张卡。
            Assert.AreEqual("", entry.TargetAreaId ?? "", "目的地不在入堆叠时静态锁定（以暗藏者为目标）");
            Assert.AreEqual(covertB.UID, entry.TargetCardUids[1], "槽②记的是玩家选的那张");

            DrainStack(game);
            Assert.AreEqual(areaB, mine.ZoneDetailId, "结算后角色在玩家所选锁定者的地区（不是确定性第一个）");
        }

        /// <summary>只有一个锁定者时，槽②候选只有 1 张、结算阶段**不再二次询问**。</summary>
        public void TestShaobing_单个锁定者不弹窗()
        {
            var game = NewGame();
            var council = game.CardManager.CreateCardInstance(Load("MSJC014_shaobing"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);
            EnterActionStep(game);
            GiveAssets(game, 1, 6);
            var areas = game.AreaManager.GetOrderedAreaUids();
            var covert = game.CardManager.CreateCardInstance(Probe("TS_cb4_covert_only"), 2);
            game.ZoneManager.MoveToArea(covert, areas[1], 2);
            covert.SetCovert(true);
            covert.AddCounter("锁定标志", 1);
            var mine = game.CardManager.CreateCardInstance(Probe("TS_cb4_mine2"), 1);
            game.ZoneManager.MoveToArea(mine, areas[0], 1);

            var gw = TestGateway.InstallAny(game, new PendingGateway());
            _ = game.TurnManager.ActivateAbilityWithChoicesAsync(1, council.UID,
                Opt(Load("MSJC014_shaobing"), 1).EffectId, null, -1);

            Assert.AreEqual(1, gw.PendingCount, "第一槽还没答，此时只有一个待回应请求（严格串行）");
            gw.AnswerAt(0, mine.UID);
            var req1 = gw.PendingRequestAt(0);
            Assert.IsNotNull(req1, "槽②必须问（卡文『目标具有锁定标志的角色或暗藏者』是玩家选的，不是引擎猜的）");
            Assert.AreEqual(1, req1.OptionUids.Count, "只有一个锁定者 ⇒ 候选 1 张");
            gw.AnswerAt(0, covert.UID);

            Assert.AreEqual(0, gw.PendingCount, "结算阶段不该再多弹一次窗（目的地已在入堆叠时锁定）");
            DrainStack(game);
            Assert.AreEqual(areas[1], mine.ZoneDetailId, "直接移动到该锁定者所在地区");
        }

        // ==================== ② 隐士：开局标志要经过堆叠 ====================

        /// <summary>
        /// 【B-MSJC015-2】用户口径："隐士秘社放置隐秘标志的效果没有经过堆叠直接生效了，需要经过堆叠"。
        /// 断言：执行开局效果后**堆叠里有条目**、标志**还没放**；解栈之后标志才 +1。
        /// </summary>
        public void TestYinshi_开局标志经过堆叠()
        {
            var game = NewLobbyGame();
            var council = game.CardManager.CreateCardInstance(Load("MSJC015_yinshi"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);

            game.ApplyCouncilOpeningEffectsOnce();
            Assert.IsTrue(game.StackManager.Entries.Count >= 1,
                "开局效果必须作为堆叠条目入栈（用户口径：经过堆叠，对手有机会响应）");
            council.Counters.TryGetValue("隐秘", out int before);
            Assert.AreEqual(0, before, "入栈那一刻还没结算 ⇒ 标志不该已经放好");

            game.TurnManager.StartGame();
            EnterActionStep(game);
            for (int i = 0; i < 40 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);

            Assert.IsTrue(game.StackManager.IsEmpty, "解栈后堆叠应为空");
            Assert.IsTrue(council.Counters.TryGetValue("隐秘", out int after), "解栈后秘社上应出现【隐秘】标志");
            Assert.AreEqual(1, after, "恰好 1 个");
        }

        // ==================== ③ 置灰原因必须说真话 ====================

        /// <summary>
        /// 【B-MSJC013-1】用户口径："有合法目标却显示无合法目标"——原因是 UI 只能按"次数/前置/已横置"三条猜，
        /// 其余一律显示"（无合法目标）"。现在原因由服务端判定处产出并随投影下发。
        /// 本用例用"费用不足"这种**与目标无关**的原因验证：投影必须给出"费用不足"而不是"无合法卡目标"。
        /// </summary>
        public void TestProjection_置灰原因由服务端产出()
        {
            var game = NewGame();
            var council = game.CardManager.CreateCardInstance(Load("MSJC013_jishizhe"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);
            EnterActionStep(game);
            // 不给资产 ⇒ 计时者①（2 费）不可发动，唯一不满足的就是费用

            var view = LegalityProjection.Build(game.CardManager, game.PlayerManager,
                game.TurnManager, game.ZoneManager, 1);
            ActivationAbilitySnap snap = null;
            foreach (var a in view.ActivationAbilities)
                if (a.EffectId == "MSJC013_1_PlaceTimeCounter") { snap = a; break; }

            Assert.IsNotNull(snap, "投影必须包含全部激活能力（含不可发动的）");
            Assert.IsFalse(snap.Activatable, "0 资产时 2 费能力不可发动");
            Assert.IsTrue(!string.IsNullOrEmpty(snap.BlockReason), "不可发动必须带回原因（否则 UI 只能瞎猜）");
            Assert.IsTrue(snap.BlockReason.Contains("费用"),
                $"原因必须说真话：本条真实原因是费用不足，实际得到「{snap.BlockReason}」");
        }

        // ==================== ④ 墓地目标：类别词 + '|' 分段 + Filter ====================

        /// <summary>
        /// 【B-MSJC017-1】梦魇族群②"将你墓地中的目标**灵体角色**置于你的牌库顶"：
        /// 卡数据用 `Param="灵体|角色"` 让 `HasKeyword` 与 `StaticSubCategory` 共用，
        /// 而两条限制原先都按**整串**比对 ⇒ 恒 false ⇒ 按钮永远灰。
        /// </summary>
        public void TestMengyan_墓地灵体角色可作为目标()
        {
            var game = NewGame();
            var council = game.CardManager.CreateCardInstance(Load("MSJC017_mengyanzuqun"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);
            GiveAssets(game, 1, 10);
            EnterActionStep(game);
            var spirit = game.CardManager.CreateCardInstance(Probe("TS_cb4_spirit", keyword: "灵体", subCategory: "人类"), 1);
            game.ZoneManager.MoveToGraveyard(spirit, 1);
            var plain = game.CardManager.CreateCardInstance(Probe("TS_cb4_plain", subCategory: "人类"), 1);
            game.ZoneManager.MoveToGraveyard(plain, 1);

            var e2 = Opt(Load("MSJC017_mengyanzuqun"), 1);
            var cands = TargetZonePool.Collect(e2.Target, 1, game.ZoneManager, game.PlayerManager, null);
            Assert.AreEqual(1, cands.Count, "只有『灵体角色』合格（普通角色不合格）");
            Assert.AreEqual(spirit.UID, cands[0].UID, "命中的必须是那张灵体角色");

            var view = LegalityProjection.Build(game.CardManager, game.PlayerManager,
                game.TurnManager, game.ZoneManager, 1);
            foreach (var a in view.ActivationAbilities)
            {
                if (a.EffectId != "MSJC017_2_SpiritGraveyardToDeckTop") continue;
                Assert.IsTrue(a.Activatable, "墓地里有合法目标 ⇒ 该能力必须可发动（用户实测：一直置灰）");
                var tg = view.AbilityTargets.Find(x => x.EffectId == a.EffectId && x.SourceUid == a.SourceUid);
                Assert.IsNotNull(tg, "投影必须下发候选");
                Assert.AreEqual(1, tg.TargetUids.Count, "候选恰好 1 张（与服务端候选同源）");
                Assert.AreEqual(spirit.UID, tg.TargetUids[0], "投影候选＝那张灵体角色");
            }
        }

        /// <summary>
        /// 【B-MSJC016-2】颂亡者②"你墓地中的目标【死】领域的角色牌"：
        /// ① `StaticSubCategory("角色")` 读模板子类别恒 false（数据里只有"人类/法师"）⇒ 需认**类别词**；
        /// ② 投影侧不走 `TargetSpec.Filter` ⇒ 整座墓地都算候选（与服务端候选侧不一致）。
        /// </summary>
        public void TestSongwang_墓地死域角色可作为目标且过滤生效()
        {
            var game = NewGame();
            var council = game.CardManager.CreateCardInstance(Load("MSJC016_songwangzhe"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);
            var dead = game.CardManager.CreateCardInstance(
                Probe("TS_cb4_dead", subCategory: "人类", domain: MagicDomain.Death), 1);
            game.ZoneManager.MoveToGraveyard(dead, 1);
            var alive = game.CardManager.CreateCardInstance(
                Probe("TS_cb4_nodeath", subCategory: "人类", domain: MagicDomain.Mind), 1);
            game.ZoneManager.MoveToGraveyard(alive, 1);

            var e2 = Opt(Load("MSJC016_songwangzhe"), 1);
            var cands = TargetZonePool.Collect(e2.Target, 1, game.ZoneManager, game.PlayerManager, null);
            Assert.AreEqual(1, cands.Count, "只有【死】领域的角色牌合格");
            Assert.AreEqual(dead.UID, cands[0].UID, "命中的必须是死领域那张");

            var view = LegalityProjection.Build(game.CardManager, game.PlayerManager,
                game.TurnManager, game.ZoneManager, 1);
            foreach (var a in view.ActivationAbilities)
            {
                if (a.EffectId != "MSJC016_2_SealSevenThenReanimate") continue;
                var tg = view.AbilityTargets.Find(x => x.EffectId == a.EffectId && x.SourceUid == a.SourceUid);
                Assert.IsNotNull(tg, "投影必须下发候选");
                Assert.AreEqual(1, tg.TargetUids.Count,
                    "投影候选必须和服务端候选同源（旧实现把整座墓地都算进去，是因为没走 TargetSpec.Filter）");
                Assert.AreEqual(dead.UID, tg.TargetUids[0], "候选＝死领域角色牌");
            }
        }

        /// <summary>类别词回退：`StaticSubCategory("角色")` 对真角色通过、对事务牌不通过（子类别里根本没有"角色"这个词）。</summary>
        public void TestStaticSubCategory_认类别词()
        {
            var game = NewGame();
            var ch = game.CardManager.CreateCardInstance(Probe("TS_cb4_ch", subCategory: "人类"), 1);
            var sor = game.CardManager.CreateCardInstance(
                Probe("TS_cb4_sor", CardCategory.Sorcery), 1);

            var rs = new Array<TargetRestriction> { TargetRestriction.StaticSubCategory };
            Assert.IsTrue(TargetValidity.CheckRestrictions(rs, "角色", ch, 1, game.PlayerManager),
                "『角色』说的是类别，必须按 CategoryFlag 判（子类别里没有这个词）");
            Assert.IsFalse(TargetValidity.CheckRestrictions(rs, "角色", sor, 1, game.PlayerManager),
                "事务牌不是角色");

            Assert.IsTrue(TargetValidity.CheckRestrictions(rs, "人类", ch, 1, game.PlayerManager),
                "传统子类别写法不受影响");
            Assert.IsFalse(TargetValidity.CheckRestrictions(rs, "法师", ch, 1, game.PlayerManager),
                "拼错的子类别仍 fail-closed");

            // '|' 分段：任一段命中即通过（灵体不是子类别、角色不是关键字，两侧天然互斥）
            var rs2 = new Array<TargetRestriction> { TargetRestriction.StaticSubCategory, TargetRestriction.HasKeyword };
            Assert.IsTrue(TargetValidity.CheckRestrictions(rs2, "灵体|角色", ch, 1, game.PlayerManager) == false,
                "只有类别没有灵体 ⇒ 两条限制 AND 起来不通过");
        }

        // ==================== ⑤ SPT①：杀伤走属性通道 ====================

        /// <summary>
        /// 【B-MSJC011-1】用户实测："让角色获得杀伤后，参与战斗对抗获胜分配的伤害没有增加"。
        /// 根因：`Gain{"杀伤"}` 落到 `ApplyGain` 的 default 分支 ⇒ 记成**关键字**，
        /// 而伤害分配读 `GetAttribute("杀伤")`（属性通道）⇒ 数值恒 0。
        /// </summary>
        [Scenario("SCN-MSJC011-KILL")]
        public void TestSPT_获得杀伤走属性通道()
        {
            var game = NewGame();
            var council = game.CardManager.CreateCardInstance(Load("MSJC011_SPTzhixingbu"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);
            GiveAssets(game, 1, 6);
            EnterActionStep(game);

            string area = game.AreaManager.GetOrderedAreaUids()[0];
            var target = game.CardManager.CreateCardInstance(Probe("TS_cb4_kill_target", subCategory: "人类"), 1);
            game.ZoneManager.MoveToArea(target, area, 1);
            Assert.AreEqual(0, target.GetAttribute("杀伤"), "初始没有杀伤");

            bool ok = game.EffectEngine.ActivateAbility(council, Opt(Load("MSJC011_SPTzhixingbu"), 0), target);
            Assert.IsTrue(ok, "费用/时机满足 ⇒ 应能发动");
            for (int i = 0; i < 40 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);

            Assert.AreEqual(1, target.GetAttribute("杀伤"),
                "『杀伤』必须进**属性**通道（伤害分配读的就是它；记成关键字则伤害一点不加）");
            Assert.IsFalse(target.HasKeyword("杀伤"),
                "不该再落到关键字通道（那是旧缺陷的表现）");
        }

        /// <summary>
        /// 【B-MSJC011-2】用户实测："S.P.T.执行部 4 费效果**是以地区为目标**，目前无论如何按钮置灰并且
        /// 显示无合法目标，理论上不可能无合法目标（因为是以地区为目标的效果）"。
        ///
        /// 这条不是"文案不对"，是**判定口径不对**：`NeedsAreaTarget` 的能力玩家选的是**地区**，
        /// 地区永远存在 ⇒ 不该因为"该地区里暂时没有符合条件的角色"就把按钮锁死。
        /// 本用例在**场上一个角色都没有**（最严苛）时断言它仍可发动，并打印判定给出的原因。
        /// </summary>
        public void TestSPT_四费以地区为目标不该置灰()
        {
            var game = NewGame();
            var council = game.CardManager.CreateCardInstance(Load("MSJC011_SPTzhixingbu"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);
            GiveAssets(game, 1, 3);
            EnterActionStep(game);
            // 刻意不放置任何角色：以地区为目标的群体效果，此时仍应"可选地区"（只是结算时集合为空）

            var view = LegalityProjection.Build(game.CardManager, game.PlayerManager,
                game.TurnManager, game.ZoneManager, 1);
            ActivationAbilitySnap snap = null;
            foreach (var a in view.ActivationAbilities)
                if (a.EffectId == "MSJC011_2_GrantWithdrawInArea") { snap = a; break; }

            Assert.IsNotNull(snap, "投影必须包含该能力");
            Assert.IsTrue(snap.Activatable,
                $"以**地区**为目标的能力不该因为『地区内暂时没有合格角色』而置灰（判定原因：{snap.BlockReason}）");
            // 客户端置灰读的是**整卡**这一层（`IsActivationEffectDisabled`：整卡不可发动 ⇒ 每条都灰），
            // 所以必须同时锁住"秘社卡出现在 ActivatableUids 里"。
            Assert.IsTrue(view.ActivatableUids.Contains(council.UID),
                "秘社卡可发动 ⇒ 必须进 ActivatableUids（否则客户端把整张秘社的每条能力都置灰）");
        }

        // ==================== ⑥ 貘组②：失去灵体要真的失去 ====================

        /// <summary>
        /// 【B-MSJC010-3】用户实测："貘组效果剥夺灵体效果后卡依然能受到伤害" —— 即"剥夺"没有生效。
        /// 根因：`Lose{灵体}` 只 `Revoke("Keyword")`（清运行期授予），而 `HasActiveKeyword` 还会回退到
        /// **模板固有声明** ⇒ 卡面印刷的【灵体】永远剥夺不掉。本用例锁"剥夺后不再按灵体防止伤害"。
        /// </summary>
        [Scenario("SCN-MSJC010-SPIRIT")]
        public void TestMozu_失去灵体后不再防止伤害()
        {
            var game = NewGame();
            string area = game.AreaManager.GetOrderedAreaUids()[0];
            var spirit = game.CardManager.CreateCardInstance(Probe("TS_cb4_sp_big", keyword: "灵体", domain: MagicDomain.Mind), 1);
            game.ZoneManager.MoveToArea(spirit, area, 1);
            // 对手在本地区没有领域图标、本方有 ⇒ 灵体应当防止伤害
            Assert.IsTrue(DamageRules.IsSpirit(spirit), "夹具：这张卡是灵体（印刷声明）");
            Assert.IsTrue(DamageRules.IsSpiritPrevention(spirit, game.ZoneManager),
                "本方图标 > 对手 ⇒ 灵体应当防止这次伤害");

            var council = game.CardManager.CreateCardInstance(Load("MSJC010_mozu"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);
            var e = Opt(Load("MSJC010_mozu"), 1, 1);   // ②-b 失去灵体
            game.EffectEngine.ResolveEffect(e, council, spirit);

            Assert.IsFalse(spirit.HasActiveKeyword("灵体"),
                "『失去灵体』必须连**印刷**灵体一起按掉（旧实现只清运行期授予 ⇒ 形同无效）");
            Assert.IsFalse(DamageRules.IsSpiritPrevention(spirit, game.ZoneManager),
                "失去灵体后不再防止伤害（用户实测：剥夺后防御/免疫仍在）");
        }

        // ==================== ⑦ 貘组③：两张牌一个窗选满 ====================

        /// <summary>
        /// 【B-MSJC010-4】用户口径："弹出了两次窗口，有点复杂，改造成支持选择多张卡，
        /// 貘组改成一个窗口内选择两张卡……选下两张卡才能点击确认"。
        /// 断言：代价只下发**一次**请求且 `SelectCount==2`；回包两张后才真正支付。
        /// </summary>
        [Scenario("SCN-MSJC010-DEPLOY")]
        public void TestMozu_两张牌代价只弹一个窗()
        {
            var game = NewGame();
            var council = game.CardManager.CreateCardInstance(Load("MSJC010_mozu"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);
            GiveAssets(game, 1, 10);
            EnterActionStep(game);
            string area = game.AreaManager.GetOrderedAreaUids()[0];

            var sealedA = game.CardManager.CreateCardInstance(Probe("TS_cb4_seal_a"), 1);
            var sealedB = game.CardManager.CreateCardInstance(Probe("TS_cb4_seal_b"), 1);
            Assert.IsTrue(game.TurnManager.SealCard(sealedA, council), "封印 A");
            Assert.IsTrue(game.TurnManager.SealCard(sealedB, council), "封印 B");

            var gw = TestGateway.InstallAny(game, new PendingGateway());
            var e3 = Opt(Load("MSJC010_mozu"), 2);   // ③ 4 费：2 张封印牌入牌库底 + 角色牌进场
            var task = game.TurnManager.ActivateAbilityWithChoicesAsync(1, council.UID, e3.EffectId, null, -1);
            GD.Print($"[TestMozu] 激活链目标地区={area}");

            // 第 1 窗＝目标地区（`NeedsAreaTarget`），先答掉它
            var areaReq = gw.PendingRequestAt(0);
            Assert.IsNotNull(areaReq, "激活链先问目标地区");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, areaReq.RequestKind, "目标地区窗");
            gw.AnswerAt(0, area);

            var req = gw.PendingRequestAt(0);
            Assert.IsNotNull(req, "必须挂起『选 2 张代价』的窗");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectZoneCard, req.RequestKind, "封印区没有场上 UI ⇒ 卡面窗");
            Assert.AreEqual(2, req.SelectCount,
                "同一个请求要承载『选 2 张』（旧实现 N 张弹 N 次，用户实测『弹出了两次窗口』）");
            Assert.AreEqual(2, req.OptionUids.Count, "两张封印牌都在候选里");

            gw.AnswerManyAt(0, sealedA.UID, sealedB.UID);
            Assert.AreEqual(0, gw.PendingCount, "付完代价后不该再问第二遍");

            if (!task.IsCompleted) { /* 防火墙：本链应已同步完成 */ }
            Assert.AreEqual(CardZone.Deck, sealedA.CurrentZone, "选中的封印牌应被置于牌库底");
            Assert.AreEqual(CardZone.Deck, sealedB.CurrentZone, "两张都要支付");
        }
    }
}
