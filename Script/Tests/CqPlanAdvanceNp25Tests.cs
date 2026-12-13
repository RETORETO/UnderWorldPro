using System.Collections.Generic;
using System.Reflection;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【NP25·2026-11-20】计划推进原语与 CQ004 三档互斥落地验收。
    ///
    /// <para>本套件守五件事，一条用例一件事：</para>
    /// <list type="number">
    /// <item>三张计划卡的卡级前缀一致（结附本方秘社／【隐秘】秘密计划／可推进）；</item>
    /// <item>新谓词 `AdvanceInRange` 让三档**互斥**（推进数只落进一条）；</item>
    /// <item>档5 的 `SequentialSlots` 顺序槽执行：**抓一张只抓一次**，角色回手、附属消灭各就各位；</item>
    /// <item>目标丢失不影响剩余动作（用户 2026-11-20 口径）；</item>
    /// <item>「牺牲计划」是**入堆叠前的发动代价**（`ActivateCondition="牺牲本卡"`），不是动作链第一步
    ///       —— 用户 2026-11-20 裁定「附属允许在代价层 Sacrifice」。</item>
    /// </list>
    ///
    /// <para>**为什么不用 `ResolveEffect` 直调**：`ResolveEffect` 绕过激活门禁与堆叠，测不出「推进 3 时档1 会不会
    /// 也亮」。本套件一律走 `ActivateAbility`（含 `ConditionAllowsActivation` 门禁）＋ `ResolveStackTop` 真实结算。</para>
    /// </summary>
    public class CqPlanAdvanceNp25Tests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261201 };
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
            string dir = CqDir;
            if (name.StartsWith("XG", System.StringComparison.Ordinal))
                dir = "res://Cards/Data/PlayerCards/XG/";
            else if (name.StartsWith("BH", System.StringComparison.Ordinal))
                dir = "res://Cards/Data/PlayerCards/BH/";
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(dir + name + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList) if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static PlayerCardData Probe(string uid, CardCategory cat, CardColor color = CardColor.Yellow,
            string[] subs = null)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 1, CategoryFlag = cat,
                Defense = cat == CardCategory.Character ? 3 : -1,
                Colors = new Array<CardColor> { color },
                SubCategories = new Array<string>(),
                MagicDomains = new Array<MagicDomain>(),
            };
            if (subs != null) foreach (var s in subs) t.SubCategories.Add(s);
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId, string area)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, area, playerId);
            game.EffectEngine.RegisterPersistent(card);
            return card;
        }

        /// <summary>把一张附属真正**结附**到宿主上（只 `MoveToArea` 会让大类仍是"角色"，候选口径会拒）。</summary>
        private static CardInstance AttachTo(GameInitializer game, CardInstance att, CardInstance host,
            string area, int owner)
        {
            game.ZoneManager.AttachAndRegister(att, host, area, entryControllerId: owner);
            Assert.AreEqual(CardZone.AttachedZone, att.CurrentZone);
            Assert.AreEqual(host, att.AttachedTo);
            return att;
        }

        private static void Asset(GameInitializer game, string uid, int playerId, CardColor color)
            => game.ZoneManager.MoveToAsset(
                game.CardManager.CreateCardInstance(Probe(uid, CardCategory.Character, color), playerId), playerId);

        private static void PutCouncils(GameInitializer game)
        {
            var data = Godot.ResourceLoader.Load<CouncilCardData>("res://Cards/Data/CouncilCards/JC/MSJC015_yinshi.tres");
            for (int pid = 1; pid <= 2; pid++)
            {
                game.ZoneManager.ClearCouncilZone(pid);
                game.ZoneManager.MoveToCouncil(game.CardManager.CreateCardInstance(data, pid), pid);
            }
        }

        private static int HandCount(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.Hand, pid).Count;

        private static void SettleAll(GameInitializer game)
        {
            var m = typeof(TurnManager).GetMethod("ResolveStackTop", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(m, "找不到 ResolveStackTop（改名了就更新本用例）");
            for (int guard = 0; guard < 40; guard++)
            {
                if (game.TurnManager.StackManagerRef == null || game.TurnManager.StackManagerRef.IsEmpty) return;
                m.Invoke(game.TurnManager, null);
            }
            Assert.IsTrue(false, "堆叠 40 轮仍未跑空");
        }

        /// <summary>「具有〈声望〉的角色牌」＝模板固有词条：`Continuous` 效果里的 `ContinuousGrants{Keyword,声望}`。</summary>
        private static CardInstance RenownCharacter(GameInitializer game, string uid, int cost, int playerId)
        {
            var t = Probe(uid, CardCategory.Character);
            t.Cost = cost;
            t.EffectDataList.Add(new EffectData
            {
                EffectId = uid + "_kw_renown",
                Timing = EffectTiming.Continuous,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "声望", Amount = 1 },
                },
                Duration = "常驻",
            });
            return game.CardManager.CreateCardInstance(t, playerId);
        }

        /// <summary>把一张牌放到某玩家牌库**顶**（后放的在上）。</summary>
        private static void ToDeckTop(GameInitializer game, CardInstance card, int playerId)
            => game.ZoneManager.MoveToDeckTop(card, playerId);

        /// <summary>把 CQ004 真打出并结附到本方秘社，返回计划实例。</summary>
        private static CardInstance PlayPlan(GameInitializer game) => PlayAnyPlan(game, "CQ004_jihuazhujiebowuxue");

        /// <summary>把任意「计划」卡真打出并结附到本方秘社（费用 1 ＋ 黄忠诚 1，与三张卡的卡面一致）。</summary>
        private static CardInstance PlayAnyPlan(GameInitializer game, string tmplUid)
        {
            PutCouncils(game);
            // 三张计划卡的忠诚需求不同（CQ004＝黄1；XG021／BH032＝绿1）⇒ 两种颜色资产各放一张，覆盖全部。
            Asset(game, "T_np25_loy_y", 1, CardColor.Yellow);
            Asset(game, "T_np25_loy_gray", 1, CardColor.Gray);   // XG021／BH032 的 Color=4 = 灰
            var tmpl = LoadCq(tmplUid);
            Assert.IsNotNull(tmpl, $"前置：加载 {tmplUid}");
            var plan = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToHand(plan, 1);
            game.PlayerManager.GrantTemporaryMana(1, 6);
            string council = CouncilMarks.GetCouncil(game.ZoneManager, 1).UID;
            Assert.IsTrue(game.TurnManager.PlayCard(1, plan.UID, null, council), "前置：计划成功结附本方秘社");
            SettleAll(game);      // 打出只是入堆叠；结附要到结算落地
            Assert.AreEqual(CardZone.AttachedZone, plan.CurrentZone, "前置：计划在结附区");
            return plan;
        }

        private static void Advance(GameInitializer game, CardInstance plan, int marks)
            => game.CardManager.AddCounter(plan, "推进标志", marks);

        // ==================== 0 · 三张计划卡的前缀声明一致 ====================

        /// <summary>
        /// 三张计划卡（CQ004／BH032／XG021）的**卡级前缀**必须一致：结附本方秘社 / 【隐秘】秘密计划 /
        /// 需本方秘社【隐秘】/ 可推进。任一缺失都会让"秘密计划"整条链失效（写进 EffectDataList 完全无效）。
        ///
        /// ★转红方式：去掉任一张卡的 `CanAdvance` 或 `SecretPlanNeedsCovertMark` ⇒ 对应断言红。
        /// </summary>
        [Scenario("SCN-NP25-PLAN-PREFIX-ALL")]
        public void TestNp25_三张计划卡前缀声明一致()
        {
            foreach (var uid in new[]
                     {
                         "CQ004_jihuazhujiebowuxue",
                         "BH032_jihuachuangshiji",
                         "XG021_jihuahuanyingyingxiong",
                     })
            {
                var t = LoadCq(uid);
                Assert.IsNotNull(t, $"加载 {uid}");
                Assert.IsTrue(t.SecretPlan, $"{uid}：是【隐秘】秘密计划");
                Assert.IsTrue(t.SecretPlanNeedsCovertMark, $"{uid}：秘密打出需本方秘社【隐秘】");
                Assert.IsTrue(t.CanAdvance, $"{uid}：可推进");
                Assert.AreEqual(1, t.TargetRules?.Count ?? 0, $"{uid}：只有一条打出目标规则");
                Assert.AreEqual(TargetKind.Council, t.TargetRules[0].Kind, $"{uid}：结附于秘社");
                bool friendly = false;
                foreach (var r in t.TargetRules[0].Restrictions) if (r == TargetRestriction.Friendly) friendly = true;
                Assert.IsTrue(friendly, $"{uid}：只接受**本方**秘社");
            }
        }

        // ==================== 1 · 三档互斥 ====================

        /// <summary>
        /// 承诺：`AdvanceInRange` 是**左闭右开**区间（`1,3` / `3,5` / `5`），推进数只落进一条。
        ///
        /// ★转红方式：把档3 的 `Param` 改成 `"3"`（丢掉上限）⇒ 推进 5 时档3 与档5 同时为真，本用例红。
        /// </summary>
        [Scenario("SCN-CQ004-4-TIER-MUTEX")]
        public void TestNp25_推进三档互斥()
        {
            var game = NewGame();
            var plan = PlayPlan(game);
            var tmpl = plan.PlayerTemplate;
            var t1 = Find(tmpl, "CQ004_4_Tier1Draw");
            var t3 = Find(tmpl, "CQ004_4_Tier3BounceCharacter");
            var t5 = Find(tmpl, "CQ004_4_Tier5BounceAndDestroy");
            Assert.IsNotNull(t1, "档1 效果存在");
            Assert.IsNotNull(t3, "档3 效果存在");
            Assert.IsNotNull(t5, "档5 效果存在");

            for (int marks = 0; marks <= 6; marks++)
            {
                // 每个推进数重新计数（AddCounter 只加不减，先用 RemoveCounter 清位不划算 —— 直接新建实例更干净）
                var fresh = game.CardManager.CreateCardInstance(tmpl, 1);
                game.ZoneManager.MoveToAttachedZone(fresh, plan.ZoneDetailId, 1);
                if (marks > 0) game.CardManager.AddCounter(fresh, "推进标志", marks);

                var opens = new List<string>();
                foreach (var e in new[] { t1, t3, t5 })
                    if (ActivateEligibility.ConditionAllowsActivation(e, fresh)) opens.Add(e.EffectId);

                int expect = marks == 0 ? 0 : (marks < 3 ? 1 : (marks < 5 ? 1 : 1));
                Assert.AreEqual(expect, opens.Count,
                    $"推进 {marks} 时应有 {expect} 档可发动，实际 [{string.Join(",", opens)}]");
                if (marks >= 1 && marks <= 2) Assert.AreEqual("CQ004_4_Tier1Draw", opens[0], $"推进 {marks} 属档1");
                if (marks >= 3 && marks <= 4) Assert.AreEqual("CQ004_4_Tier3BounceCharacter", opens[0], $"推进 {marks} 属档3");
                if (marks >= 5) Assert.AreEqual("CQ004_4_Tier5BounceAndDestroy", opens[0], $"推进 {marks} 属档5");
            }
        }

        // ==================== 2 · 档5 顺序槽：抓一只一次 ====================

        /// <summary>
        /// 档5＝抓1 ＋ 角色回手 ＋ 附属消灭。**抓牌只跑一遍**（这是 `SequentialSlots` 存在的唯一理由：
        /// 逐槽执行会让动作序列对两个槽各跑一遍 ⇒ 抓两张、且 Bounce/Destroy 各误伤另一张）。
        ///
        /// ★转红方式：把 `SequentialSlots` 置 false（回到逐槽执行）⇒ 手牌 +2、角色与附属互串，三条断言全红。
        /// </summary>
        [Scenario("SCN-CQ004-4-TIER5")]
        public void TestNp25_CQ004_档5抓牌一次且角色回手附属消灭()
        {
            var game = NewGame();
            var plan = PlayPlan(game);
            string area = game.AreaManager.GetOrderedAreaUids()[0];

            var host = OnField(game, Probe("T_np25_host", CardCategory.Character), 2, area);
            // 附属**挂在另一个宿主**上：若挂在 host 上，"角色回手"会连带把附属带走（D49 随宿主离场），
            // 「附属被消灭」就变成了一句自动成立的空话 —— 两个宿主才测得出 Destroy 真的动手了。
            var host2 = OnField(game, Probe("T_np25_host_b", CardCategory.Character), 2, area);
            var att = AttachTo(game, game.CardManager.CreateCardInstance(
                Probe("T_np25_att", CardCategory.Attachment), 2), host2, area, 2);

            Advance(game, plan, 5);
            int handBefore = HandCount(game, 1);

            var tier5 = Find(plan.PlayerTemplate, "CQ004_4_Tier5BounceAndDestroy");
            Assert.IsTrue(ActivateEligibility.ConditionAllowsActivation(tier5, plan), "前置：推进 5 ⇒ 档5 可发动");

            bool ok = game.EffectEngine.ActivateAbility(plan, tier5, host, -1, null, null, null, null, null,
                new List<string> { host.UID, att.UID });
            Assert.IsTrue(ok, "激活入堆叠");
            SettleAll(game);

            Assert.AreEqual(handBefore + 1, HandCount(game, 1), "★抓一张：只抓**一次**（逐槽执行会抓两次）");
            Assert.AreEqual(CardZone.Hand, host.CurrentZone, "★目标角色回其拥有者手上");
            Assert.AreEqual(CardZone.Graveyard, att.CurrentZone, "★目标附属被消灭（进墓地）");
            Assert.AreEqual(CardZone.Graveyard, plan.CurrentZone, "前置/代价：计划自身已牺牲进墓地");
        }

        // ==================== 3 · 目标丢失不影响其余 ====================

        /// <summary>
        /// 用户 2026-11-20 口径：档5 两个取对象动作**互不影响**。这里让角色在结算前先回手
        /// （＝槽①目标"丢失"），断言：附属照样被消灭、抓牌照做、且**不**因为 Bounce 跳过而阻断后续动作。
        ///
        /// ★转红方式：把 Bounce 的 `IsOnField` 护栏换成 `MarkActionIneffective`（或在 `SequentialSlots` 分支里
        /// 改用完整 `Validate`，让目标丢失整条作废）⇒ 附属不再被消灭，第二条断言红。
        /// </summary>
        [Scenario("SCN-CQ004-4-TIER5-LOST")]
        public void TestNp25_CQ004_档5角色丢失不影响消灭附属()
        {
            var game = NewGame();
            var plan = PlayPlan(game);
            string area = game.AreaManager.GetOrderedAreaUids()[0];

            var host = OnField(game, Probe("T_np25_host2", CardCategory.Character), 2, area);
            // 附属挂**另一个**宿主：否则"角色回手"会连带带走附属，「附属照样消灭」就测不出 Destroy 是否执行
            var host2 = OnField(game, Probe("T_np25_host2_b", CardCategory.Character), 2, area);
            var att = AttachTo(game, game.CardManager.CreateCardInstance(
                Probe("T_np25_att2", CardCategory.Attachment), 2), host2, area, 2);

            Advance(game, plan, 5);
            int handBefore = HandCount(game, 1);
            var tier5 = Find(plan.PlayerTemplate, "CQ004_4_Tier5BounceAndDestroy");

            Assert.IsTrue(game.EffectEngine.ActivateAbility(plan, tier5, host, -1, null, null, null, null, null,
                new List<string> { host.UID, att.UID }), "激活入堆叠");

            // 结算前把槽①的角色移走 ⇒ 槽①目标"丢失"
            game.ZoneManager.MoveToHand(host, 2);
            SettleAll(game);

            Assert.AreEqual(CardZone.Hand, host.CurrentZone, "角色已在手牌（Bounce 不会再把它搬一次）");
            Assert.AreEqual(CardZone.Graveyard, att.CurrentZone, "★槽①丢失不影响槽②：附属照样被消灭");
            Assert.AreEqual(handBefore + 1, HandCount(game, 1), "★抓牌照做（不因前一个取对象动作跳过而阻断）");
        }

        [Scenario("SCN-CQ004-4-TIER5-ATTACHMENT-REQUIRED-WHEN-AVAILABLE")]
        public void TestNp25_CQ004_档5有合法附属时必须选且附属丢失不阻断抓牌回手()
        {
            var game = NewGame();
            var plan = PlayPlan(game);
            string area = JzWmFixture.Area(game);
            var character = OnField(game, Probe("cq004_bounce", CardCategory.Character), 2, area);
            JzWmFixture.Asset(game, 2, CardColor.Black);
            JzWmFixture.Asset(game, 2, CardColor.Black);
            var attachment = BtFixture.Hand(game, "XG028_weijinpinlinshishourongsuo", 2);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(game.TurnManager.PlayCard(2, attachment.UID, targetUid: area, freePlay: true),
                "违禁品临时收容所可打出并结附于地区");
            SettleAll(game);
            Assert.AreEqual(CardZone.AttachedZone, attachment.CurrentZone);

            BtFixture.Action(game);
            Advance(game, plan, 5);
            var tier5 = Find(plan.PlayerTemplate, "CQ004_4_Tier5BounceAndDestroy");
            Assert.IsFalse(game.EffectEngine.ActivateAbility(plan, tier5, character, -1, null, null, null, null, null,
                new List<string> { character.UID, "" }), "权威入口拒绝客户端省略必选目标");
            Assert.AreEqual(CardZone.AttachedZone, plan.CurrentZone);

            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var activation = game.TurnManager.ActivateAbilityWithChoicesAsync(1, plan.UID, tier5.EffectId, null, -1);
            gateway.AnswerAt(0, character.UID);
            var request = gateway.PendingRequestAt(0);
            Assert.IsNotNull(request);
            Assert.IsTrue(request.OptionUids.Contains(attachment.UID));
            Assert.IsFalse(request.OptionUids.Contains(plan.UID));
            Assert.IsTrue(request.ForceChoice);
            Assert.IsFalse(request.SlotOptional);
            gateway.AnswerAt(0, "");
            Assert.IsTrue(activation.IsCompleted && !activation.Result);
            Assert.AreEqual(CardZone.AttachedZone, plan.CurrentZone);
            Assert.IsTrue(game.StackManager.IsEmpty);

            activation = game.TurnManager.ActivateAbilityWithChoicesAsync(1, plan.UID, tier5.EffectId, null, -1);
            gateway.AnswerAt(0, character.UID);
            gateway.AnswerAt(0, attachment.UID);
            Assert.IsTrue(activation.IsCompleted && activation.Result);
            Assert.AreEqual(CardZone.Graveyard, plan.CurrentZone);

            int handBefore = HandCount(game, 1);
            game.ZoneManager.MoveToHand(attachment, 2);
            SettleAll(game);
            Assert.AreEqual(handBefore + 1, HandCount(game, 1));
            Assert.AreEqual(CardZone.Hand, character.CurrentZone);
            Assert.AreEqual(CardZone.Hand, attachment.CurrentZone);
        }

        [Scenario("SCN-CQ004-4-TIER5-NO-ATTACHMENT-CANDIDATE")]
        public void TestNp25_CQ004_档5没有合法附属时仍抓牌回手()
        {
            var game = NewGame();
            var plan = PlayPlan(game);
            var character = OnField(game, Probe("cq004_bounce_only", CardCategory.Character), 2, JzWmFixture.Area(game));
            Advance(game, plan, 5);
            int handBefore = HandCount(game, 1);

            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var activation = game.TurnManager.ActivateAbilityWithChoicesAsync(1, plan.UID,
                "CQ004_4_Tier5BounceAndDestroy", null, -1);
            gateway.AnswerAt(0, character.UID);
            Assert.IsTrue(activation.IsCompleted && activation.Result);
            Assert.AreEqual(1, gateway.Requests.Count);
            Assert.AreEqual(CardZone.Graveyard, plan.CurrentZone);
            SettleAll(game);
            Assert.AreEqual(handBefore + 1, HandCount(game, 1));
            Assert.AreEqual(CardZone.Hand, character.CurrentZone);
        }

        // ==================== 4 · 档3 单目标路径 ====================

        /// <summary>
        /// 档3＝抓1 ＋ 角色回手。证明"互斥"没有把中间档吃掉，且单目标路径不受顺序槽改动影响。
        ///
        /// ★转红方式：把档3 的 `Param` 改成 `"1,3"`（与档1 重叠）⇒ 推进 3 时档1 也亮（由上一条守），
        /// 本条则会在"档3 不可发动"处红。
        /// </summary>
        [Scenario("SCN-CQ004-4-TIER3")]
        public void TestNp25_CQ004_档3抓牌并回手角色()
        {
            var game = NewGame();
            var plan = PlayPlan(game);
            string area = game.AreaManager.GetOrderedAreaUids()[0];
            var host = OnField(game, Probe("T_np25_host3", CardCategory.Character), 2, area);

            Advance(game, plan, 3);
            int handBefore = HandCount(game, 1);
            var tier3 = Find(plan.PlayerTemplate, "CQ004_4_Tier3BounceCharacter");

            Assert.IsTrue(ActivateEligibility.ConditionAllowsActivation(tier3, plan), "前置：推进 3 ⇒ 档3 可发动");
            Assert.IsTrue(game.EffectEngine.ActivateAbility(plan, tier3, host, -1, null, null, null, null, null, null),
                "激活入堆叠");
            SettleAll(game);

            Assert.AreEqual(handBefore + 1, HandCount(game, 1), "抓一张");
            Assert.AreEqual(CardZone.Hand, host.CurrentZone, "目标角色回手");
            Assert.AreEqual(CardZone.Graveyard, plan.CurrentZone, "计划已牺牲");
        }

        [Scenario("SCN-CQ004-4-TIER1")]
        public void TestNp25_CQ004_档1只抓牌不搬角色()
        {
            var game = NewGame();
            var plan = PlayPlan(game);
            string area = game.AreaManager.GetOrderedAreaUids()[0];
            var host = OnField(game, Probe("T_np25_host1", CardCategory.Character), 2, area);

            Advance(game, plan, 1);
            int handBefore = HandCount(game, 1);
            var t1 = Find(plan.PlayerTemplate, "CQ004_4_Tier1Draw");
            Assert.IsTrue(ActivateEligibility.ConditionAllowsActivation(t1, plan), "前置：推进 1 ⇒ 档1 可发动");
            Assert.IsTrue(game.EffectEngine.ActivateAbility(plan, t1, null), "激活入堆叠");
            SettleAll(game);

            Assert.AreEqual(handBefore + 1, HandCount(game, 1), "抓一张");
            Assert.AreEqual(CardZone.AreaZone, host.CurrentZone, "★档1 不含「角色回手」：角色仍在场");
            Assert.AreEqual(CardZone.Graveyard, plan.CurrentZone, "计划已牺牲");
        }

        // ==================== 5 · XG021：费用 < X 的声望角色 + 地区一 ====================

        /// <summary>
        /// XG021 ④：牺牲后按 X（＝推进标志数）检索「费用 **&lt;** X 的声望角色牌」，进场到**地区一**，然后洗牌。
        ///
        /// 守三件：严格小于（费用＝X 的不该命中）、声望词条（无声望的不该命中）、固定落点地区一。
        /// ★转红方式：把筛选的 `费用<$X` 改回 `费用<=$X` ⇒ 费用＝X 的那张也被取走，第一条断言红。
        /// </summary>
        [Scenario("SCN-XG021-4-SEARCH-RENOWN")]
        public void TestNp25_XG021_牺牲后按推进数检索声望角色()
        {
            var game = NewGame();
            var plan = PlayAnyPlan(game, "XG021_jihuahuanyingyingxiong");
            string area1 = game.AreaManager.GetOrderedAreaUids()[0];

            var cheap = RenownCharacter(game, "T_np25_xg_cheap", 1, 1);
            var pricey = RenownCharacter(game, "T_np25_xg_pricey", 3, 1);
            var plain = game.CardManager.CreateCardInstance(Probe("T_np25_xg_plain", CardCategory.Character), 1);
            ToDeckTop(game, pricey, 1);
            ToDeckTop(game, plain, 1);
            ToDeckTop(game, cheap, 1);

            Advance(game, plan, 2);   // X=2 ⇒ 费用<2 ⇒ 只有 cheap（费用 1）
            int deckBefore = game.ZoneManager.GetZoneCards(CardZone.Deck, 1).Count;
            var eff = Find(plan.PlayerTemplate, "XG021_4_SacrificeSearchRenown");
            Assert.IsTrue(game.EffectEngine.ActivateAbility(plan, eff, null), "激活入堆叠");
            SettleAll(game);

            Assert.AreEqual(CardZone.AreaZone, cheap.CurrentZone, "★费用<X 的声望角色被检索进场");
            Assert.AreEqual(area1, cheap.ZoneDetailId, "★落在**地区一**");
            Assert.AreEqual(CardZone.Deck, pricey.CurrentZone, "★费用＝X 的**不**命中（严格小于）");
            Assert.AreEqual(CardZone.Deck, plain.CurrentZone, "★无声望的不命中");
            Assert.AreEqual(deckBefore - 1, game.ZoneManager.GetZoneCards(CardZone.Deck, 1).Count,
                "牌库少一张（取走的那张）");
            Assert.AreEqual(CardZone.Graveyard, plan.CurrentZone, "计划已牺牲");
        }

        // ==================== 6 · BH032：牌库顶 X 张 + 其余置底 ====================

        private sealed class BottomShuffleProbe : Script.Game.IRandomSource
        {
            public int ShuffledCount;
            public int Next(int maxExclusive) => 0;
            public int Next(int minInclusive, int maxExclusive) => minInclusive;
            public void Shuffle<T>(IList<T> cards)
            {
                ShuffledCount = cards.Count;
                if (cards.Count == 2) (cards[0], cards[1]) = (cards[1], cards[0]);
            }
        }

        /// <summary>
        /// BH032 ④：牺牲后从**牌库顶 X 张**里找「费用 ≤ X 的角色牌」进场到目标地区，其余按随机顺序置于牌库底。
        ///
        /// 守三件：范围只到 X 张（第 X+1 张不该被找到）、其余**置底而非洗整库**、落点＝目标地区。
        /// ★转红方式：把 `Args[2]` 的「余牌置底」去掉 ⇒ 退回"洗整库"，两条"在牌库底"断言红。
        /// </summary>
        [Scenario("SCN-BH032-4-TOP-N-REST-BOTTOM")]
        public void TestNp25_BH032_牌库顶X张检索其余置底()
        {
            var game = NewGame();
            var plan = PlayAnyPlan(game, "BH032_jihuachuangshiji");
            var areas = game.AreaManager.GetOrderedAreaUids();
            string targetArea = areas[1];

            var inside = game.CardManager.CreateCardInstance(Probe("T_np25_bh_in", CardCategory.Character), 1);
            inside.PlayerTemplate.Cost = 2;
            var alsoInside = game.CardManager.CreateCardInstance(Probe("T_np25_bh_in2", CardCategory.Character), 1);
            alsoInside.PlayerTemplate.Cost = 5;
            var outside = game.CardManager.CreateCardInstance(Probe("T_np25_bh_out", CardCategory.Character), 1);
            outside.PlayerTemplate.Cost = 1;

            var third = game.CardManager.CreateCardInstance(Probe("T_np25_bh_in3", CardCategory.Character), 1);
            third.PlayerTemplate.Cost = 5;
            ToDeckTop(game, outside, 1);
            ToDeckTop(game, third, 1);
            ToDeckTop(game, alsoInside, 1);
            ToDeckTop(game, inside, 1);

            Advance(game, plan, 3); // 顶三张仅 inside 符合费用要求。
            var random = new BottomShuffleProbe();
            game.TurnManager.SetRandomSource(random);
            int deckBefore = game.ZoneManager.GetZoneCards(CardZone.Deck, 1).Count;
            var eff = Find(plan.PlayerTemplate, "BH032_4_SacrificeTopDeckSearch");
            Assert.IsTrue(game.EffectEngine.ActivateAbility(plan, eff, null, -1, null, targetArea),
                "激活入堆叠（目标地区＝第二区）");
            SettleAll(game);

            Assert.AreEqual(CardZone.AreaZone, inside.CurrentZone, "★牌库顶范围内的角色被检索进场");
            Assert.AreEqual(targetArea, inside.ZoneDetailId, "★落在**目标地区**");
            Assert.AreEqual(CardZone.Deck, outside.CurrentZone, "★第 X+1 张不在范围内，留在牌库");
            Assert.AreEqual(deckBefore - 1, game.ZoneManager.GetZoneCards(CardZone.Deck, 1).Count,
                "牌库少一张（取走的）");

            var deck = game.ZoneManager.GetZoneCards(CardZone.Deck, 1);
            Assert.AreEqual(2, random.ShuffledCount, "仅用本局随机源洗混两张余牌");
            Assert.AreEqual(third.UID, deck[deck.Count - 2].UID, "置底顺序遵循注入的随机源");
            Assert.AreEqual(alsoInside.UID, deck[deck.Count - 1].UID,
                "★范围内没被取走的 alsoInside 被置到**牌库底**（最后一张）");
            Assert.AreEqual(outside.UID, deck[0].UID,
                "★不洗整库：范围外的 outside 仍在牌库顶（洗整库会被打乱）");
            Assert.AreEqual(CardZone.Graveyard, plan.CurrentZone, "计划已牺牲");
        }

        // ==================== 7 · 「牺牲计划」＝入堆叠前的代价 ====================

        /// <summary>
        /// 用户 2026-11-20 裁定「**附属允许在代价层 Sacrifice**」：三张计划卡的「牺牲计划」一律
        /// `ActivateCondition="牺牲本卡"`（入堆叠**之前**支付），动作链里**不许**再出现 `Sacrifice`。
        ///
        /// 两个判别点：
        ///  · 结构：三张卡的 ④ 都声明了 `牺牲本卡`，且动作里没有 `ActionVerb.Sacrifice`
        ///    （动作层会「先入堆叠、再在结算里牺牲」——结算被打断/被响应时结果不同）；
        ///  · 行为：`ActivateAbility` 返回 true 的**那一刻**（已入堆叠、**尚未结算**）卡已在墓地。
        ///    动作层实现在这一刻卡还在附属区 ⇒ 这条断言就是「代价层」与「动作层」的分水岭。
        ///
        /// ★转红方式：把 `ActivateCondition` 删掉（改回 `new EffectAction{Verb=Sacrifice}`）
        /// ⇒ 第三、四条断言红（卡仍在附属区）且动作扫描红。
        /// </summary>
        [Scenario("SCN-NP25-PLAN-COST-IS-SACRIFICE")]
        public void TestNp25_牺牲计划是入堆叠前的代价()
        {
            var game = NewGame();
            var plan = PlayPlan(game);

            // ---- 结构：三张计划卡（CQ004／BH032／XG021）的 ④ 都是「代价」而非「动作」 ----
            foreach (var pair in new (string tmpl, string effectId)[]
                     {
                         ("CQ004_jihuazhujiebowuxue", "CQ004_4_Tier5BounceAndDestroy"),
                         ("CQ004_jihuazhujiebowuxue", "CQ004_4_Tier3BounceCharacter"),
                         ("CQ004_jihuazhujiebowuxue", "CQ004_4_Tier1Draw"),
                         ("BH032_jihuachuangshiji", "BH032_4_SacrificeTopDeckSearch"),
                         ("XG021_jihuahuanyingyingxiong", "XG021_4_SacrificeSearchRenown"),
                     })
            {
                var tmpl = LoadCq(pair.tmpl);
                var e = Find(tmpl, pair.effectId);
                Assert.IsNotNull(e, $"前置：{pair.tmpl} 有 {pair.effectId}");
                Assert.AreEqual("牺牲本卡", e.ActivateCondition,
                    $"★{pair.effectId}：「牺牲计划」必须是**入堆叠前的代价**（附属允许在代价层 Sacrifice）");
                foreach (var a in e.Actions)
                    Assert.AreNotEqual(ActionVerb.Sacrifice, a?.Verb,
                        $"★{pair.effectId}：动作链里不许再有 Sacrifice（那是「先入堆叠再付」，与卡文相反）");
            }

            // ---- 行为：入堆叠那一刻，卡已经付掉了 ----
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var host = OnField(game, Probe("T_np25_cost_host", CardCategory.Character), 2, area);
            var host2 = OnField(game, Probe("T_np25_cost_host_b", CardCategory.Character), 2, area);
            var att = AttachTo(game, game.CardManager.CreateCardInstance(
                Probe("T_np25_cost_att", CardCategory.Attachment), 2), host2, area, 2);
            Advance(game, plan, 5);

            var tier5 = Find(plan.PlayerTemplate, "CQ004_4_Tier5BounceAndDestroy");
            int handBefore = HandCount(game, 1);
            Assert.IsTrue(game.EffectEngine.ActivateAbility(plan, tier5, host, -1, null, null, null, null, null,
                new List<string> { host.UID, att.UID }), "激活入堆叠");

            Assert.AreEqual(CardZone.Graveyard, plan.CurrentZone,
                "★代价已在入堆叠前付掉（动作层实现下此刻它还在附属区）");
            Assert.IsFalse(game.TurnManager.StackManagerRef.IsEmpty, "★此刻确实已入堆叠（先付后入）");

            SettleAll(game);
            Assert.AreEqual(handBefore + 1, HandCount(game, 1), "结算照常：抓一张");
            Assert.AreEqual(CardZone.Hand, host.CurrentZone, "结算照常：角色回手");
            Assert.AreEqual(CardZone.Graveyard, att.CurrentZone, "结算照常：附属消灭");
        }
    }
}
