using System.Collections.Generic;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【秘密计划·2026-11-09 用户口径】"可以背面朝上结附秘社的计划"。
    ///
    /// 用户口径逐条对应到本文件的用例：
    ///  ① 打出流程同其他计划（付费/入堆叠/让过）——`TestSecretPlan_秘密打出后背面朝上且结附秘社`；
    ///  ② **背面朝上的附属所有效果都正常生效**（与暗藏者相反）——`TestSecretPlan_背面朝上时效果照常生效`；
    ///  ③ 发动「推进」以外的效果要**展示**计划卡——`TestSecretPlan_发动效果后展示`；
    ///  ④ 「【隐秘】秘密计划」只有秘社有【隐秘】标志时才算秘密计划——`TestSecretPlan_隐秘标志门禁`；
    ///  ⑤ 打出时多选一、打出后不再重判——`TestSecretPlan_打出后不因秘社标志变化重判`；
    ///  ⑥ **常态双方都只看卡背**、**控制者悬浮才看正面**、对手悬浮也不行——
    ///     `TestSecretPlan_控制者常态也只画卡背` / `TestSecretPlan_控制者悬浮可看到正面` /
    ///     `TestSecretPlan_对手悬浮仍不可见正面` / `TestSecretPlan_对手快照不含正面数据`。
    ///
    /// ⚠ **口径⑥ 于 2026-11-10 变更**：落地当天（11-09）的口径是"对手看不见 / 控制者常驻可见正面"，
    /// 用户 11-10 明确改为「秘密态UI上对双方玩家都不可见，但是控制者鼠标悬浮在卡上可以看到正面UI，
    /// 对手不行，和暗藏者类似」。因此本文件里"控制者视角应画成正面"的旧断言被**反向**——
    /// 这是**口径变更**，不是"把测试改绿"。改回去之前先读 `CardFaceRule.IsFaceUpCore` 的注释。
    ///
    /// 🔴 本文件同时守一条**结构性红线**：`IsPlanFaceDown` 不得复用 `IsCovert`。
    /// 若有人图省事把秘密计划做成"暗藏状态"，口径②立刻失效（暗藏者的持续/静止/触发全部休眠），
    /// 而且 `TestSecretPlan_背面朝上时效果照常生效` 会红——这是本文件存在的主要理由。
    /// </summary>
    public class SecretPlanTests : TestRunner
    {
        // ==================== 装配 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261109 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());
            return game;
        }

        /// <summary>把行动权推到玩家1 的行动步骤（附属＝A 档，必须处在行动步骤且持优先权）。</summary>
        private static void WaitForMyActionStep(GameInitializer game, int playerId = 1)
        {
            for (int i = 0; i < 80; i++)
            {
                bool ready = (game.TurnManager.CurrentPhase == TurnManager.TurnPhase.ActionFirst
                              || game.TurnManager.CurrentPhase == TurnManager.TurnPhase.ActionSecond)
                             && game.TurnManager.PriorityPlayerId == playerId
                             && game.StackManager.IsEmpty;
                if (ready) return;
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
            }
        }

        private static void Drain(GameInitializer game)
        {
            for (int i = 0; i < 20 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        /// <summary>
        /// 秘密计划探针：附属 + 子类别"计划" + `SecretPlan`。
        /// 另带一条"持续授予自身一个【白星】"的持续效果，用来验证口径②（背面朝上时效果仍生效）。
        /// </summary>
        private static PlayerCardData SecretPlanProbe(string uid, bool secretPlan = true,
            bool needsCovertMark = false, bool withIconGrant = true)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid,
                CardName = "秘密计划_" + uid,
                Cost = 0,
                CategoryFlag = CardCategory.Attachment,
                SubCategories = new Array<string> { "计划" },
                SecretPlan = secretPlan,
                SecretPlanNeedsCovertMark = needsCovertMark,
                // 计划卡文都写「结附于本方秘社」⇒ 打出目标规则必须声明，否则 `IsLegalPlayTarget` 一律拒绝
                TargetRules = new Array<TargetRule>
                {
                    new TargetRule
                    {
                        Kind = TargetKind.Council,
                        Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                    },
                },
            };
            if (withIconGrant)
            {
                tmpl.EffectDataList.Add(new EffectData
                {
                    EffectId = uid + "_S_Icon",
                    Timing = EffectTiming.Continuous,
                    Scope = ZoneScope.AttachTarget,
                    ContinuousPrereq = "常驻",
                    ContinuousEffect = "白星",
                    ContinuousGrants = new Array<EffectGrant>
                    {
                        new EffectGrant { Kind = "Icon", Value = "白星", Amount = 1 },
                    },
                    Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                    Duration = "常驻",
                });
            }
            tmpl._effectsInjected = true;   // 阻止 EnsureEffects 清空手填效果
            return tmpl;
        }

        private static CardInstance PlanInHand(GameInitializer game, string uid, bool secretPlan = true,
            bool needsCovertMark = false, int playerId = 1)
        {
            var card = game.CardManager.CreateCardInstance(
                SecretPlanProbe(uid, secretPlan, needsCovertMark), playerId);
            game.ZoneManager.MoveToHand(card, playerId);   // CreateCardInstance 默认进牌库
            return card;
        }

        private static CardInstance CouncilOf(GameInitializer game, int playerId)
        {
            var councils = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, playerId);
            Assert.IsTrue(councils != null && councils.Count > 0, $"用例前提：玩家{playerId} 有秘社");
            return councils[0];
        }

        // ==================== ① 秘密打出 ====================

        /// <summary>选「秘密打出」⇒ 结附本方秘社且**背面朝上**。</summary>
        public void TestSecretPlan_秘密打出后背面朝上且结附秘社()
        {
            var game = NewGame();
            WaitForMyActionStep(game);
            var council = CouncilOf(game, 1);
            var plan = PlanInHand(game, "SP_SECRET");

            bool played = game.TurnManager.PlayCard(1, plan.UID, null, council.UID,
                null, -1, null, null, false, false, playFaceDown: true);
            Assert.IsTrue(played, $"秘密计划应能秘密打出（阶段={game.TurnManager.CurrentPhase} 优先权={game.TurnManager.PriorityPlayerId}）");
            Drain(game);

            Assert.AreEqual(CardZone.AttachedZone, plan.CurrentZone, "秘密计划必须结附（附属区），不得进墓地");
            Assert.IsTrue(ReferenceEquals(plan.AttachedTo, council), "必须绑定到本方秘社实例");
            Assert.IsTrue(plan.IsPlanFaceDown, "选了『秘密打出』⇒ 落位后必须是**背面朝上**");
            Assert.IsFalse(plan.IsCovert, "🔴 秘密计划**不是**暗藏者：IsCovert 必须为 false（否则效果会全部休眠）");
        }

        /// <summary>选「正面打出」⇒ 同样的结附路径，但**不**背面朝上。</summary>
        public void TestSecretPlan_正面打出不背面朝上()
        {
            var game = NewGame();
            WaitForMyActionStep(game);
            var council = CouncilOf(game, 1);
            var plan = PlanInHand(game, "SP_OPEN");

            Assert.IsTrue(game.TurnManager.PlayCard(1, plan.UID, null, council.UID), "正面打出应成功");
            Drain(game);

            Assert.AreEqual(CardZone.AttachedZone, plan.CurrentZone);
            Assert.IsFalse(plan.IsPlanFaceDown, "正面打出不得设背面标记");
        }

        // ==================== ② 背面朝上时效果照常生效（与暗藏者相反） ====================

        /// <summary>
        /// 🔴 本包的核心口径：「背面朝上的附属**所有效果都正常生效**」。
        /// 若实现走了 `IsCovert` 那条路，`IsExertingEffects` 会是 false、持续授予根本不会登记 ⇒ 这条红。
        /// </summary>
        public void TestSecretPlan_背面朝上时效果照常生效()
        {
            var game = NewGame();
            WaitForMyActionStep(game);
            var council = CouncilOf(game, 1);
            var plan = PlanInHand(game, "SP_EFFECT");

            Assert.IsTrue(game.TurnManager.PlayCard(1, plan.UID, null, council.UID,
                null, -1, null, null, false, false, playFaceDown: true), "秘密打出应成功");
            Drain(game);

            Assert.IsTrue(plan.IsPlanFaceDown, "用例前提：已背面朝上");
            Assert.IsTrue(plan.IsExertingEffects,
                "背面朝上的秘密计划**仍在发挥效果**（『效果只在场上正面提供』这条通用红线的唯一例外）");
            Assert.IsTrue(plan.HasIcon("白星"),
                "卡上的持续授予必须照常生效（背面朝上≠效果休眠；休眠是暗藏者的口径）");
        }

        // ==================== ③ 发动效果 ⇒ 展示 ====================

        /// <summary>
        /// 背面朝上的计划**发动「推进」以外的效果**时要展示（翻为正面）。
        /// 不展示的话，对手永远不知道你在用什么能力——这正是"展示"要解决的规则问题。
        /// </summary>
        public void TestSecretPlan_发动效果后展示()
        {
            var game = NewGame();
            WaitForMyActionStep(game);
            var council = CouncilOf(game, 1);

            var tmpl = SecretPlanProbe("SP_REVEAL", withIconGrant: false);
            var ability = new EffectData
            {
                EffectId = "SP_REVEAL_ACT",
                Timing = EffectTiming.AttachmentActivated,
                Scope = ZoneScope.AttachTarget,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                },
                Forced = false,
                Duration = "瞬时",
            };
            tmpl.EffectDataList.Add(ability);
            tmpl._effectsInjected = true;

            var plan = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToHand(plan, 1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, plan.UID, null, council.UID,
                null, -1, null, null, false, false, playFaceDown: true), "秘密打出应成功");
            Drain(game);
            Assert.IsTrue(plan.IsPlanFaceDown, "用例前提：已背面朝上");

            Assert.IsTrue(game.PlayerActionService.ActivateAbility(plan, ability, null),
                "计划上的激活能力应能发动（背面朝上照常生效）");
            Assert.IsFalse(plan.IsPlanFaceDown, "发动效果后必须**展示**计划卡（翻为正面）");
        }

        // ==================== ④ 【隐秘】标志门禁 ====================

        /// <summary>
        /// 「【隐秘】秘密计划」：秘社没有【隐秘】标志 ⇒ 不能秘密打出（选项置灰）；
        /// 放一个隐秘标志 ⇒ 立刻可用。判据只读 `CouncilMarks`，不各自去数 `Counters`。
        /// </summary>
        public void TestSecretPlan_隐秘标志门禁()
        {
            var game = NewGame();
            var council = CouncilOf(game, 1);
            var plan = PlanInHand(game, "SP_COVERT", needsCovertMark: true);

            Assert.IsFalse(SecretPlanRule.CanPlayFaceDown(game.ZoneManager, plan),
                "秘社没有【隐秘】标志 ⇒ 还不能秘密打出");

            game.CardManager.AddCounter(council, CouncilMarks.Secret, 1);
            Assert.IsTrue(SecretPlanRule.CanPlayFaceDown(game.ZoneManager, plan),
                "秘社有了【隐秘】标志 ⇒ 秘密打出可用");

            // 非【隐秘】秘密计划不受标志影响
            var plain = PlanInHand(game, "SP_PLAIN", needsCovertMark: false);
            game.CardManager.AddCounter(council, CouncilMarks.Secret, -1);
            Assert.IsTrue(SecretPlanRule.CanPlayFaceDown(game.ZoneManager, plain),
                "不是【隐秘】秘密计划 ⇒ 不需要标志（缺省即可秘密打出）");
        }

        /// <summary>
        /// 【口径⑤】"只在**打出时**生效，打出后不再重判"：
        /// 先有隐秘标志秘密打出，随后把标志全部移除，卡的朝向不得因此改变。
        /// </summary>
        public void TestSecretPlan_打出后不因秘社标志变化重判()
        {
            var game = NewGame();
            WaitForMyActionStep(game);
            var council = CouncilOf(game, 1);
            game.CardManager.AddCounter(council, CouncilMarks.Secret, 1);

            var plan = PlanInHand(game, "SP_KEEP", needsCovertMark: true);
            Assert.IsTrue(game.TurnManager.PlayCard(1, plan.UID, null, council.UID,
                null, -1, null, null, false, false, playFaceDown: true), "有隐秘标志时应能秘密打出");
            Drain(game);

            game.CardManager.AddCounter(council, CouncilMarks.Secret, -1);
            Assert.IsTrue(plan.IsPlanFaceDown,
                "打出后移除【隐秘】标志**不得**把它翻正——朝向在打出时锁定，不重判");
        }

        // ==================== ⑤ 对手只看到卡背 ====================

        /// <summary>
        /// 背面朝上的计划：对手快照里只画卡背；**双方常态都只画卡背**（口径⑥·2026-11-10 变更）。
        /// 注意数据层与渲染层在此**故意不同**：控制者仍拿完整数据（悬浮预览要画正面），
        /// 但常态画面由 `CardFaceRule` 一律压成背面。
        /// </summary>
        public void TestSecretPlan_对手快照只看到卡背()
        {
            var game = NewGame();
            WaitForMyActionStep(game);
            var council = CouncilOf(game, 1);
            var plan = PlanInHand(game, "SP_HIDE");
            Assert.IsTrue(game.TurnManager.PlayCard(1, plan.UID, null, council.UID,
                null, -1, null, null, false, false, playFaceDown: true), "秘密打出应成功");
            Drain(game);

            var r = ZoneManager.ProjectCard(plan, CardZone.AttachedZone, 1);
            Assert.IsTrue(r.IsPlanFaceDown, "投影必须带背面标记（客户端据此画卡背）");
            Assert.IsTrue(SnapshotFilter.IsHiddenFor(r, 2), "对手视角：牌面必须隐藏（只看到卡背）");
            // 【口径变更·2026-11-10】数据层**仍**把控制者算"可见"：他要悬浮看得见正面，
            // 客户端就必须持有模板/卡图。改这一行会让悬浮预览变成一张空白卡。
            Assert.IsFalse(SnapshotFilter.IsHiddenFor(r, 1),
                "控制者本人的**数据**必须完整（悬浮预览靠它画正面）；『常态不可见』是 CardFaceRule 的职责");
            Assert.IsFalse(UI.CardFaceRule.IsFaceUp(r, 2), "对手视角应画成背面");
            Assert.IsFalse(UI.CardFaceRule.IsFaceUp(r, 1),
                "【用户 2026-11-10 口径变更】控制者常态**也**只画卡背（旧口径『控制者常驻可见正面』已作废）");

            // 展示之后对手即可见（否则"展示"没有任何信息效果）
            SecretPlanRule.SetFaceDown(plan, false, "用例：展示");
            var r2 = ZoneManager.ProjectCard(plan, CardZone.AttachedZone, 1);
            Assert.IsFalse(SnapshotFilter.IsHiddenFor(r2, 2), "展示后对手应能看到牌面");
        }

        // ==================== ⑥ 常态双方背面 / 控制者悬浮看正面（2026-11-10 口径） ====================

        /// <summary>
        /// 【用户 2026-11-10 口径变更】秘密态的**常态画面**：控制者与对手**都只画卡背**。
        ///
        /// 旧口径（11-09）断言"控制者视角应画成正面"，本条把它反过来。
        /// 另配一条**反向基线**（同一实例翻正后两人都能看见正面），防止有人图省事写成
        /// "秘密计划一律背面"——那会让"展示"永远失效。
        /// </summary>
        public void TestSecretPlan_控制者常态也只画卡背()
        {
            var game = NewGame();
            WaitForMyActionStep(game);
            var council = CouncilOf(game, 1);
            var plan = PlanInHand(game, "SP_BACK_BOTH");
            Assert.IsTrue(game.TurnManager.PlayCard(1, plan.UID, null, council.UID,
                null, -1, null, null, false, false, playFaceDown: true), "秘密打出应成功");
            Drain(game);
            Assert.IsTrue(plan.IsPlanFaceDown, "用例前提：已背面朝上");

            // 实例路径（单机/联机客户端共用同一份规则）
            Assert.IsFalse(UI.CardFaceRule.IsFaceUp(plan, 1), "控制者常态：只画卡背");
            Assert.IsFalse(UI.CardFaceRule.IsFaceUp(plan, 2), "对手常态：只画卡背");
            // 引用路径（快照投影，客户端 `ZoneCardRef` 侧同口径）
            var r = ZoneManager.ProjectCard(plan, CardZone.AttachedZone, 1);
            Assert.IsFalse(UI.CardFaceRule.IsFaceUp(r, 1), "控制者常态（引用路径）：只画卡背");
            Assert.IsFalse(UI.CardFaceRule.IsFaceUp(r, 2), "对手常态（引用路径）：只画卡背");

            // 反向基线：翻正之后两人都必须看见正面（证明上面的 false 确由 `IsPlanFaceDown` 造成）
            SecretPlanRule.SetFaceDown(plan, false, "用例：对照");
            var rf = ZoneManager.ProjectCard(plan, CardZone.AttachedZone, 1);
            Assert.IsTrue(UI.CardFaceRule.IsFaceUp(rf, 1), "翻正后控制者应看到正面");
            Assert.IsTrue(UI.CardFaceRule.IsFaceUp(rf, 2), "翻正后对手也应看到正面");
        }

        /// <summary>
        /// 【用户 2026-11-10】控制者**悬浮**能看到正面 —— 测"悬浮通道三件套"同时成立：
        ///  ① 该区域允许弹整卡浮层（`CardHoverPolicy`，唯一真相源）；
        ///  ② 准入判定放行（`CovertInspectRule.CanViewerSeeCardFace`，`CardPreviewBus` 注入的就是它）；
        ///  ③ 实例身上有可画的正面数据（模板 + 卡图路径），否则浮层只是空框。
        /// headless 里没有鼠标，所以不断言"弹出来了"，只断言"弹得出来"。
        /// </summary>
        public void TestSecretPlan_控制者悬浮可看到正面()
        {
            var game = NewGame();
            WaitForMyActionStep(game);
            var council = CouncilOf(game, 1);
            var plan = PlanInHand(game, "SP_HOVER_SELF");
            Assert.IsTrue(game.TurnManager.PlayCard(1, plan.UID, null, council.UID,
                null, -1, null, null, false, false, playFaceDown: true), "秘密打出应成功");
            Drain(game);
            Assert.IsTrue(plan.IsPlanFaceDown, "用例前提：已背面朝上");

            Assert.IsTrue(UI.CardHoverPolicy.For(CardZone.AttachedZone, false, false).Preview,
                "附属区必须开着悬浮整卡浮层（否则『悬浮看正面』根本无从发生）");
            Assert.IsTrue(CovertInspectRule.CanViewerSeeCardFace(plan, 1, game.CardManager),
                "控制者悬停背面计划：必须放行（用户口径：控制者悬浮可以看到正面）");
            Assert.IsNotNull(plan.PlayerTemplate, "控制者手里必须有模板，否则浮层画不出正面");
            Assert.IsFalse(string.IsNullOrEmpty(UI.CardUI.ResolveCardImagePath(plan.UID)),
                "控制者手里必须有卡图路径，否则浮层只是一只空框");
        }

        /// <summary>
        /// 【用户 2026-11-10】对手**悬浮也不行**。
        /// 这条刻意用"**带模板的真实例**"（单机/同进程回环下对手手里可能拿到的那种）来测，
        /// 而不是用联机占位——只靠 `IsHidden` 兜不住这条路径（占位才有那个标记）。
        /// </summary>
        public void TestSecretPlan_对手悬浮仍不可见正面()
        {
            var game = NewGame();
            WaitForMyActionStep(game);
            var council = CouncilOf(game, 1);
            var plan = PlanInHand(game, "SP_HOVER_ENEMY");
            Assert.IsTrue(game.TurnManager.PlayCard(1, plan.UID, null, council.UID,
                null, -1, null, null, false, false, playFaceDown: true), "秘密打出应成功");
            Drain(game);
            Assert.IsTrue(plan.IsPlanFaceDown, "用例前提：已背面朝上");
            Assert.IsNotNull(plan.PlayerTemplate, "用例前提：这是一张**带模板的真实例**（模拟单机漏出，不靠 IsHidden）");

            Assert.IsFalse(CovertInspectRule.CanViewerSeeCardFace(plan, 2, game.CardManager),
                "对手悬停背面计划必须被拒绝（口径：对手不行）");

            // 对照：展示之后对手悬浮就合法（否则"展示"没有信息意义）
            SecretPlanRule.SetFaceDown(plan, false, "用例：展示");
            Assert.IsTrue(CovertInspectRule.CanViewerSeeCardFace(plan, 2, game.CardManager),
                "展示之后对手悬浮应可看（证明上面的 false 确由『背面朝上』造成）");
        }

        /// <summary>
        /// 【用户 2026-11-10】对手**快照里不含正面数据**：真实 UID / 模板 / 计数器一个都不许漏。
        /// 只在 `CardFaceRule` 上压背面是"视觉上不给你看"，本用例守的是"数据上你就没有"。
        /// </summary>
        public void TestSecretPlan_对手快照不含正面数据()
        {
            var game = NewGame();
            WaitForMyActionStep(game);
            var council = CouncilOf(game, 1);
            var plan = PlanInHand(game, "SP_SNAP_ENEMY");
            Assert.IsTrue(game.TurnManager.PlayCard(1, plan.UID, null, council.UID,
                null, -1, null, null, false, false, playFaceDown: true), "秘密打出应成功");
            Drain(game);
            Assert.IsTrue(plan.IsPlanFaceDown, "用例前提：已背面朝上");

            // 先给它放一个推进标志：占位若带上计数器，等于把"进度"泄露给对手
            game.CardManager.AddCounter(plan, "推进标志", 2);
            var snap2 = game.BuildSnapshotFor(2);
            Assert.IsNotNull(snap2, "对手快照应能构建");

            ZoneCardRef found = null;
            foreach (var x in snap2.Zones)
                if (x != null && x.Zone == CardZone.AttachedZone && x.StableId == plan.StableId) found = x;
            Assert.IsNotNull(found, "对手快照里应有『秘社上的附属』占位（否则对手连卡背都画不出来）");
            Assert.IsTrue(found.IsHidden, "必须标记为隐藏占位");
            Assert.IsTrue(string.IsNullOrEmpty(found.TemplateUid), "占位不得携带模板 ⇒ 拿不到卡面身份");
            Assert.AreNotEqual(plan.UID, found.Uid, "占位 UID 必须与真实 UID 不同（否则客户端能反查模板）");
            Assert.AreEqual(0, found.Counters.Count, "占位不得携带计数器（『推进标志×2』会泄露进度）");
            Assert.IsFalse(UI.CardFaceRule.IsFaceUp(found, 2), "占位必须画成背面");

            // 整份快照里不许再出现这张计划的真实 UID
            foreach (var x in snap2.Zones)
                if (x != null) Assert.AreNotEqual(plan.UID, x.Uid, "对手快照里不得出现这张计划的真实 UID");
        }

        // ==================== ⑥b 入栈期（尚未落位）的可见性 ====================

        /// <summary>
        /// 【2026-11-30·P0】**秘密打出后、结算落位之前**，对手的堆叠载荷不得携带任何牌面身份。
        ///
        /// 缺口成因：`PlayFaceDown` 只记在权威堆叠条目上，`IsPlanFaceDown` 要到落位那一刻才置位；
        /// 而 `BuildSnap` 就发生在这两者之间 ⇒ 对手在响应窗口里能直接从 `Stack` 读到模板 UID / 卡名 / 卡文，
        /// 区域载荷（`CardZone.Stack`）里还另有一张真实牌。旧用例只验"落位之后"，覆盖不到这一段。
        /// </summary>
        public void TestSecretPlan_入栈期对手载荷只含卡背()
        {
            var game = NewGame();
            WaitForMyActionStep(game);
            var council = CouncilOf(game, 1);
            var plan = PlanInHand(game, "SP_STACK_ENEMY");
            var templateUid = plan.PlayerTemplate.UID;
            var realUid = plan.UID;
            int stableId = plan.StableId;

            Assert.IsTrue(game.TurnManager.PlayCard(1, plan.UID, null, council.UID,
                null, -1, null, null, false, false, playFaceDown: true), "秘密打出应成功");
            Assert.IsFalse(game.StackManager.IsEmpty, "用例前提：打出的条目还在堆叠里（尚未结算落位）");
            Assert.IsFalse(plan.IsPlanFaceDown, "用例前提：落位前 `IsPlanFaceDown` 还没置位（旧的泄露窗口就发生在这里）");

            var snap2 = game.BuildSnapshotFor(2);
            Assert.IsNotNull(snap2, "对手快照应能构建");
            Assert.IsTrue(snap2.Stack != null && snap2.Stack.Count >= 1, "对手应看到堆叠区有一条（卡背也算一条）");
            var entry = snap2.Stack[snap2.Stack.Count - 1];

            Assert.IsTrue(entry.FaceDown, "对手侧条目必须标记为『牌面隐藏』");
            Assert.IsTrue(string.IsNullOrEmpty(entry.SourceTemplateUid), "隐藏条目不得携带来源模板 UID");
            Assert.IsTrue(string.IsNullOrEmpty(entry.SourceArtPath), "隐藏条目不得携带卡图路径");
            Assert.IsTrue(string.IsNullOrEmpty(entry.EffectText), "隐藏条目不得携带标题/占位文案（可能含卡名）");
            Assert.IsTrue(string.IsNullOrEmpty(entry.EffectCardText), "隐藏条目不得携带卡文");
            Assert.IsFalse(entry.SourceIsCouncil || entry.SourceIsArea, "隐藏条目不得声称来源类别");
            Assert.AreNotEqual(realUid, entry.SourceUid, "隐藏条目的来源引用必须是占位（不得回指真实实例）");

            // 区域载荷：堆叠桶里那条必须是占位，且与条目指向同一个占位 UID
            ZoneCardRef stackRef = null;
            foreach (var x in snap2.Zones)
                if (x != null && x.Zone == CardZone.Stack) stackRef = x;
            Assert.IsNotNull(stackRef, "对手的区域载荷里应有堆叠区的占位（否则连卡背都画不出来）");
            Assert.IsTrue(stackRef.IsHidden, "堆叠区占位必须标记 IsHidden");
            Assert.IsTrue(string.IsNullOrEmpty(stackRef.TemplateUid), "堆叠区占位不得携带模板");
            Assert.AreEqual(stableId, stackRef.StableId, "占位应带稳定身份（跨快照复用同一个卡背节点）");
            Assert.AreEqual(stackRef.Uid, entry.SourceUid, "两份载荷必须指向同一个占位 UID");

            // 下发报文里不得出现任何可回查真实牌的身份
            // （模板 UID 是 ASCII，JSON 编码器不会转义它；卡名里的同一串也因此被这条覆盖）
            string wire = SnapshotSerializer.Serialize(snap2);
            Assert.IsFalse(wire.Contains("\"" + realUid + "\""), "对手报文里不得出现这张计划的真实 UID");
            Assert.IsFalse(wire.Contains(templateUid), "对手报文里不得出现模板 UID / 卡名片段");
        }

        /// <summary>
        /// 【2026-11-30·P0】同一条目在**控制者**那边必须保持完整：入栈期看得到牌面、模板与卡文。
        /// 否则"秘密打出"会变成"连自己都不知道打了什么"。
        /// </summary>
        public void TestSecretPlan_入栈期控制者仍拿到完整牌面()
        {
            var game = NewGame();
            WaitForMyActionStep(game);
            var council = CouncilOf(game, 1);
            var plan = PlanInHand(game, "SP_STACK_OWNER");

            Assert.IsTrue(game.TurnManager.PlayCard(1, plan.UID, null, council.UID,
                null, -1, null, null, false, false, playFaceDown: true), "秘密打出应成功");
            Assert.IsFalse(game.StackManager.IsEmpty, "用例前提：条目还在堆叠里");

            var snap1 = game.BuildSnapshotFor(1);
            var entry = snap1.Stack[snap1.Stack.Count - 1];
            Assert.IsFalse(entry.FaceDown, "控制者侧条目不得隐藏牌面");
            Assert.AreEqual("SP_STACK_OWNER", entry.SourceTemplateUid, "控制者应拿到来源模板");
            Assert.AreEqual(plan.UID, entry.SourceUid, "控制者的来源引用必须是真实实例");

            ZoneCardRef stackRef = null;
            foreach (var x in snap1.Zones)
                if (x != null && x.Zone == CardZone.Stack) stackRef = x;
            Assert.IsNotNull(stackRef, "控制者应看到堆叠区的真实牌");
            Assert.IsFalse(stackRef.IsHidden, "控制者的堆叠区引用不得变成占位");
            Assert.AreEqual(plan.UID, stackRef.Uid, "控制者拿到的是真实 UID");
        }

        /// <summary>
        /// 【2026-11-30·P0】对照：**正面打出**的同一张探针，双方在入栈期都看得到牌面
        /// （脱敏必须只针对 `PlayFaceDown`，不能把"打出"整体当成隐藏）。
        /// </summary>
        public void TestSecretPlan_入栈期正面打出双方都看得到牌面()
        {
            var game = NewGame();
            WaitForMyActionStep(game);
            var council = CouncilOf(game, 1);
            var plan = PlanInHand(game, "SP_STACK_OPEN");

            Assert.IsTrue(game.TurnManager.PlayCard(1, plan.UID, null, council.UID), "正面打出应成功");
            Assert.IsFalse(game.StackManager.IsEmpty, "用例前提：条目还在堆叠里");

            foreach (int viewer in new[] { 1, 2 })
            {
                var snap = game.BuildSnapshotFor(viewer);
                var entry = snap.Stack[snap.Stack.Count - 1];
                Assert.IsFalse(entry.FaceDown, $"正面打出：玩家{viewer} 侧条目不得隐藏牌面");
                Assert.AreEqual("SP_STACK_OPEN", entry.SourceTemplateUid, $"正面打出：玩家{viewer} 应拿到来源模板");
            }
        }

        /// <summary>
        /// 【2026-11-30·P0】增量报文（`SnapshotStreamState` 的第二包起＝差分）同样不得泄露牌面。
        ///
        /// `MatchHost` 的下发路径是"先按座位置过滤，再交给流状态生成全量/增量"（见 `SnapshotStream` 注释），
        /// 所以本条验的其实是**过滤必须发生在差分之前**：只要基准是过滤后的视图，差分就只会携带占位。
        /// </summary>
        public void TestSecretPlan_入栈期增量报文同样不含真相()
        {
            var game = NewGame();
            WaitForMyActionStep(game);
            var council = CouncilOf(game, 1);
            var plan = PlanInHand(game, "SP_STREAM_ENEMY");
            var templateUid = plan.PlayerTemplate.UID;
            var realUid = plan.UID;

            var stream = new SnapshotStreamState();
            string before = stream.BuildWire(game.BuildSnapshotFor(2));
            Assert.IsTrue(!stream.LastWasDelta, "第一包必须是全量（无基准）");

            Assert.IsTrue(game.TurnManager.PlayCard(1, plan.UID, null, council.UID,
                null, -1, null, null, false, false, playFaceDown: true), "秘密打出应成功");
            string after = stream.BuildWire(game.BuildSnapshotFor(2));

            Assert.IsTrue(stream.LastWasDelta, "第二包应为增量（本用例要验的正是增量路径）");
            Assert.IsFalse(after.Contains(templateUid), "增量报文里不得出现模板 UID / 卡名片段");
            Assert.IsFalse(after.Contains("\"" + realUid + "\""), "增量报文里不得出现真实 UID");
            Assert.IsFalse(before.Contains(templateUid), "全量首包同样不得出现模板 UID");
        }

        // ==================== ⑦ 负例：非秘密计划不许背面打出 ====================

        /// <summary>
        /// 普通计划（卡面没写「秘密计划」）若被传 `playFaceDown=true` 必须整次拒绝。
        /// 不拒绝的话，任何附属都能"隐身"，等于把信息隔离白送给全库。
        /// </summary>
        public void TestSecretPlan_负例_非秘密计划拒绝背面打出()
        {
            var game = NewGame();
            WaitForMyActionStep(game);
            var council = CouncilOf(game, 1);
            var plan = PlanInHand(game, "SP_NORMAL", secretPlan: false);

            Assert.IsFalse(game.TurnManager.PlayCard(1, plan.UID, null, council.UID,
                    null, -1, null, null, false, false, playFaceDown: true),
                "不是秘密计划的卡不能以『秘密打出』方式打出");
            Drain(game);

            Assert.AreEqual(CardZone.Hand, plan.CurrentZone, "被拒绝时卡必须留在手牌（不得入堆叠/落场）");
        }
    }
}
