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
    /// 【XQ 卡效果·批 D】封印族（2026-11-02）。
    /// 这一批的**同一组原语**＝"封印"的三个方向：**把手里/牌库里的牌封上去**、**自己被封时触发**、
    /// **检索后直接封上去**。三张卡都**没有新增原语**（`Seal` 的 `手牌` 主体、`Search` 的 `封印` 去向、
    /// `OnSealed` 自身语义都是现成的）——本批的价值在于把这三条路径**接到真实卡上并用行为用例锁住**。
    ///
    /// 覆盖：XQ040 催眠术表演者、XQ041 启迪之梦、XQ044 随风入梦。
    /// （XQ006 入梦的费南迪尔仍卡在「防止**非战斗**伤害」的筛选维度，见 `原语需求-XQ.md`，本批不碰。）
    /// </summary>
    public class XQCardBatchDTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/XQ/";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261105 };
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
                    UID = $"T_xqd_asset_{pid}_{i}", CardName = $"探针资产_{pid}_{i}",
                    Cost = 0, CategoryFlag = CardCategory.Attachment, Defense = -1,
                };
                assetTpl.Colors.Add(color);
                assetTpl._effectsInjected = true;
                var asset = game.CardManager.CreateCardInstance(assetTpl, pid);
                game.ZoneManager.MoveToAsset(asset, pid);
            }
        }

        /// <summary>推堆叠：固定次数让过（不早退——响应窗口要双方各自让过才结算）。</summary>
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

        // ==================== ① XQ040 催眠术表演者（行动2 横置：抓一张 → 封一张手牌到目标角色） ====================

        /// <summary>结构：角色激活 + 行动窗 + 横置 + 费用 2；目标＝角色；动作链**先抓后封**。</summary>
        public void TestXQ040_结构_行动2抓牌封印手牌()
        {
            var tmpl = Load("XQ040_cuimianshubiaoyanzhe");
            var e = Find(tmpl, "XQ040_1_DrawThenSealHandOnTarget");
            Assert.IsNotNull(e, "应有『行动2，横置：抓一张牌，然后将一张你的手牌封印在目标角色上』");
            Assert.AreEqual(EffectTiming.CharacterActivated, e.Timing, "角色自身的激活能力");
            Assert.AreEqual("行动", e.ActivateWindow, "『行动』窗（自己的行动步骤 + 堆叠为空）");
            Assert.AreEqual(2, e.Cost, "**『行动2』的 2 就是费用**");
            Assert.IsTrue(e.ActivateCondition != null && e.ActivateCondition.Contains("横置"),
                "『横置』＝横置本角色（发动代价）");
            Assert.AreEqual(TargetKind.Character, e.Target.Kind, "目标角色");

            Assert.AreEqual(2, e.Actions.Count, "两条动作：抓牌 → 封印");
            Assert.AreEqual(ActionVerb.Draw, e.Actions[0].Verb, "**先抓牌**（顺序反了会少一个手牌候选）");
            Assert.AreEqual(ActionVerb.Seal, e.Actions[1].Verb, "再封印");
            Assert.AreEqual("手牌", e.Actions[1].Args[0], "被封的是**自己的手牌**");
            Assert.AreEqual("目标", e.Actions[1].Args[1], "宿主＝目标角色");
        }

        /// <summary>行为：发动后抓到一张、并把**一张手牌**封印到目标角色上（手牌净数不变＝+1 抓 −1 封）。</summary>
        [Scenario("SCN-XQ040-1-NORMAL")]
        [Scenario("SCN-XQ040-ADMISSION-273B546387")]
        public void TestXQ040_发动后抓牌并封印一张手牌()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Purple, 5);   // XQ040 Colors=[5]＝Purple
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            var actor = OnField(game, Load("XQ040_cuimianshubiaoyanzhe"), 1, a0);
            var victim = OnField(game, Probe("T_xqd_040_host"), 2, a0);

            // 保证手牌里有货（起手牌之外再塞两张探针）
            game.ZoneManager.MoveToHand(game.CardManager.CreateCardInstance(Probe("T_xqd_040_h1"), 1), 1);
            game.ZoneManager.MoveToHand(game.CardManager.CreateCardInstance(Probe("T_xqd_040_h2"), 1), 1);

            int handBefore = game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            int deckBefore = game.ZoneManager.GetZoneCards(CardZone.Deck, 1).Count;
            Assert.AreEqual(0, victim.SealedCards.Count, "前置：目标角色身上没有封印牌");

            var e = Find(Load("XQ040_cuimianshubiaoyanzhe"), "XQ040_1_DrawThenSealHandOnTarget");
            Assert.IsTrue(game.EffectEngine.ActivateAbility(actor, e, victim), "『行动2，横置』应能发动");
            ResolveStack(game);

            Assert.AreEqual(deckBefore - 1, game.ZoneManager.GetZoneCards(CardZone.Deck, 1).Count,
                "**抓了一张牌**（牌库 -1）");
            Assert.AreEqual(1, victim.SealedCards.Count, "**一张手牌被封印到目标角色上**");
            Assert.AreEqual(handBefore, game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count,
                "手牌净数不变：+1（抓）−1（封）");
            Assert.IsTrue(actor.IsTapped, "横置本角色（发动代价）");
        }

        // ==================== ② XQ041 启迪之梦（灵体 · 被封印时抓一张） ====================

        /// <summary>结构：灵体常驻授予；`OnSealed` 触发要显式声明 `Scope=SealedZone`（否则收集不到）+ 自身语义。</summary>
        public void TestXQ041_结构_灵体与被封印触发()
        {
            var tmpl = Load("XQ041_qidizhimeng");

            var spirit = Find(tmpl, "XQ041_A_Spirit");
            Assert.IsNotNull(spirit, "卡文以『灵体』开头，必须真的授予该关键字（否则伤害防止规则读不到）");
            Assert.AreEqual(EffectTiming.Continuous, spirit.Timing, "常驻授予");
            bool hasSpirit = false;
            foreach (var g in spirit.ContinuousGrants)
                if (g != null && g.Kind == "Keyword" && g.Value == "灵体") hasSpirit = true;
            Assert.IsTrue(hasSpirit, "授予的关键字必须是『灵体』");

            var e = Find(tmpl, "XQ041_B_OnSealedDrawOne");
            Assert.IsNotNull(e, "应有『当启迪之梦被封印在一个角色上时，抓一张牌』");
            Assert.AreEqual(EffectTiming.OnSealed, e.Timing, "被封印时机");
            Assert.AreEqual(ZoneScope.SealedZone, e.Scope,
                "**触发时来源卡在封印区**：不显式声明 Scope ⇒ 默认区（角色＝AreaZone）不匹配 ⇒ 永远收集不到");
            Assert.IsTrue(e.Condition != null && e.Condition.Predicate == "TriggerBySelf",
                "『当**启迪之梦**被封印时』＝只认自身（OnSealed 是「任何卡被封印」都广播）");
            Assert.AreEqual(ActionVerb.Draw, e.Actions[0].Verb, "动作＝抓一张");
        }

        /// <summary>行为：把它封印到一个角色上 ⇒ 抓一张牌。</summary>
        [Scenario("SCN-XQ041-ADMISSION-AE8A5F68E0")]
        public void TestXQ041_被封印时抓一张()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Purple, 5);
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            var host = OnField(game, Probe("T_xqd_041_host"), 2, a0);
            var card = OnField(game, Load("XQ041_qidizhimeng"), 1, a0);
            int deckBefore = game.ZoneManager.GetZoneCards(CardZone.Deck, 1).Count;

            Assert.IsTrue(game.TurnManager.SealCard(card, host, false), "前置：封印应成功");
            ResolveStack(game);

            Assert.AreEqual(CardZone.SealedZone, card.CurrentZone, "前置：启迪之梦进了封印区");
            Assert.AreEqual(deckBefore - 1, game.ZoneManager.GetZoneCards(CardZone.Deck, 1).Count,
                "**被封印时抓了一张牌**");
        }

        // ==================== ③ XQ044 随风入梦（行动：检索梦境牌 → 封印到目标角色 → 洗牌） ====================

        /// <summary>结构：事务卡即结算；目标＝角色；检索筛选『子类别:梦境』，去向＝封印。</summary>
        public void TestXQ044_结构_检索梦境牌封印()
        {
            var tmpl = Load("XQ044_suifengrumeng");
            var e = Find(tmpl, "XQ044_1_SearchDreamSealOnTarget");
            Assert.IsNotNull(e, "应有『行动：从你的牌库中寻找一张梦境牌…』");
            Assert.AreEqual(EffectTiming.OnSorceryCast, e.Timing, "事务卡打出即结算");
            Assert.AreEqual(TargetKind.Character, e.Target.Kind, "目标角色");

            var a = e.Actions[0];
            Assert.AreEqual(ActionVerb.Search, a.Verb, "动作＝检索");
            Assert.AreEqual("子类别:梦境", a.Args[0], "只找【梦境】牌");
            Assert.AreEqual("封印", a.Args[1], "**去向＝封印**（不是加入手牌）");
            Assert.AreEqual(1, e.Actions.Count,
                "只写一条检索：检索收尾已洗牌，再写 `Shuffle` 会白洗两次");
        }

        /// <summary>行为：牌库里有一张【梦境】牌 ⇒ 打出后它被封印在目标角色上（而不是进手牌）。</summary>
        [Scenario("SCN-XQ044-ADMISSION-BC943F5975")]
        public void TestXQ044_梦境牌被封印到目标角色上()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Purple, 5);   // XQ044 Colors=[5]＝Purple
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            var target = OnField(game, Probe("T_xqd_044_target"), 2, a0);

            // 牌库里塞一张唯一的【梦境】牌（其余牌都没有该子类别 ⇒ 候选唯一）
            var dream = game.CardManager.CreateCardInstance(Probe("T_xqd_044_dream", subs: "梦境"), 1);
            game.ZoneManager.MoveToDeckBottom(dream, 1);

            var card = CardInHand(game, "XQ044_suifengrumeng", 1);
            // ⚠ 必须在**加入待打出的那张牌之后**取基准，否则期望值会偏 1（本轮实测踩到）
            int handBefore = game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, null, target.UID),
                "前置：打出随风入梦（费用 2 / 紫已备齐、目标已传）");
            ResolveStack(game);

            Assert.AreEqual(CardZone.SealedZone, dream.CurrentZone,
                "**检索到的【梦境】牌被封印**（去向＝封印，不是进手牌）");
            Assert.AreEqual(1, target.SealedCards.Count, "封在目标角色上");
            Assert.AreEqual(handBefore - 1, game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count,
                "手牌只有打出消耗的 −1（检索牌**没有**进手牌）");
        }

        // ==================== 【FIX06·2026-11-14】事务卡异步结算与送墓时机 ====================

        /// <summary>
        /// 检索窗口真实挂起时，事务卡**必须还在待结算堆叠区**（不能因为 `ResolveSorcery` 同步返回就送墓）。
        /// 旧实现：`ResolveEntry` 的 finally 立刻送墓 ⇒ 窗口期卡已在墓地，
        /// 检索候选（`TargetKind.Graveyard` 类）能把本卡自己选出来，客户端墓地区位也错。
        /// </summary>
        [Scenario("SCN-XQ044-ADMISSION-DBFAAC65EE")]
        public void TestXQ044_检索挂起时事务仍未进墓()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Purple, 5);
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            var a0 = Area(game, 0);
            var target = OnField(game, Probe("T_fix06_044_target"), 2, a0);

            var dream = game.CardManager.CreateCardInstance(Probe("T_fix06_044_dream", subs: "梦境"), 1);
            game.ZoneManager.MoveToDeckBottom(dream, 1);

            var card = CardInHand(game, "XQ044_suifengrumeng", 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, null, target.UID), "前置：打出随风入梦");
            Assert.AreEqual(CardZone.Stack, card.CurrentZone, "前置：事务卡在堆叠区");

            ResolveStack(game);   // 结算开始 ⇒ 检索窗挂起

            Assert.IsTrue(gw.PendingCount > 0, "检索窗口已真实挂起（不是自动应答）");
            Assert.AreEqual(CardZone.Stack, card.CurrentZone,
                "**检索挂起期间事务卡仍未进墓**（送墓必须等整条效果链结束）");
            Assert.AreEqual(0, game.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Count,
                "墓地区也不应出现它");
        }

        /// <summary>回包后：完成封印／洗牌，事务卡**只清理一次**（进墓一次、不重复移动）。</summary>
        [Scenario("SCN-XQ044-1-CLEANUP-ONCE")]
        [Scenario("SCN-XQ044-ADMISSION-B33BD6DD12")]
        public void TestXQ044_选择完成封印洗牌后仅清理一次()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Purple, 5);
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            var a0 = Area(game, 0);
            var target = OnField(game, Probe("T_fix06_044_clean_target"), 2, a0);

            var dream = game.CardManager.CreateCardInstance(Probe("T_fix06_044_clean_dream", subs: "梦境"), 1);
            game.ZoneManager.MoveToDeckBottom(dream, 1);

            var card = CardInHand(game, "XQ044_suifengrumeng", 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, null, target.UID), "前置：打出");
            ResolveStack(game);
            Assert.IsTrue(gw.PendingCount > 0, "前置：检索窗挂起");

            gw.AnswerAt(0, dream.UID);   // 选那张梦境牌

            Assert.AreEqual(CardZone.SealedZone, dream.CurrentZone, "检索到的梦境牌被封印（后续动作完成）");
            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "整条链结束后事务卡进墓");
            Assert.AreEqual(1, game.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Count,
                "**只清理一次**（墓地只有这张事务卡，不重复移动/重复广播）");
            Assert.AreEqual(0, gw.PendingCount, "链条走完，不再挂起");
        }

        /// <summary>
        /// 目标失效 ⇒ 按既有 D16 契约终止结算，事务卡仍正常收尾一次（无锁泄漏、无重复清理）。
        /// ⚠ XQ044 是**强制检索**（卡文没有"你可以寻找"，`Args[5]` 非"可以"）⇒ 检索窗取消会 fail-safe
        /// 兜底取第一张，不是"不取牌"；这里用"目标变版失效"验收尾路径，避免把既有契约写成 bug。
        /// </summary>
        [Scenario("SCN-XQ044-ADMISSION-ECC4DF6B98")]
        public void TestXQ044_取消或目标失效也正常结束()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Purple, 5);
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            var a0 = Area(game, 0);
            var target = OnField(game, Probe("T_fix06_044_cancel_target"), 2, a0);

            var dream = game.CardManager.CreateCardInstance(Probe("T_fix06_044_cancel_dream", subs: "梦境"), 1);
            game.ZoneManager.MoveToDeckBottom(dream, 1);

            var card = CardInHand(game, "XQ044_suifengrumeng", 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, null, target.UID), "前置：打出");

            target.BumpVersion();   // 入栈后目标换了身份 ⇒ D16 判定目标丢失
            ResolveStack(game);

            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "目标失效也要正常收尾：事务卡进墓一次");
            Assert.AreEqual(1, game.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Count, "不重复清理");
            Assert.AreEqual(CardZone.Deck, dream.CurrentZone, "结算被终止 ⇒ 未检索，梦境牌留在牌库");
            Assert.AreEqual(0, gw.PendingCount, "不留悬挂窗口");
            Assert.IsFalse(game.TurnManager.IsAtomicLocked, "无决策持锁泄漏");
        }

        /// <summary>
        /// 【FIX06】整链结束的清理必须**尊重效果已指定的去向**：效果把本卡移到牌库/封印/计分区后，
        /// 不得再"因为不在墓地就收进墓地"（旧实现就是这么干的，XQ002 实测被拽回墓地）。
        ///
        /// 真实卡：XQ002 轮回秘仪（事务卡；动作① `ShuffleIntoDeck{"自身"}`＝本卡洗回其拥有者牌库）。
        /// 第二段回归"同步（无挂起）普通事务仍正常收尾一次"，避免为了修异步把同步路径改坏。
        /// ★负例：把 `FlushPendingSorceryCleanup` 改成无条件送墓 ⇒ 第一段红。
        /// </summary>
        [Scenario("SCN-XQ044-1-EFFECT-PLACED-ELSEWHERE")]
        public void Test事务清理_效果指定其他去向不被送墓覆盖()
        {
            // ---- ① 效果自身把本卡洗回牌库 ⇒ 清理不得覆盖 ----
            {
                var game = NewGame();
                PlayableFor(game, 1, CardColor.Yellow, 6);
                var card = CardInHand(game, "XQ002_lunhuimiyi", 1);
                Assert.IsTrue(game.TurnManager.PlayCard(1, card.UID, targetPlayerId: 2),
                    "前置：打出轮回秘仪（目标玩家＝2）");
                ResolveStack(game);

                Assert.AreEqual(CardZone.Deck, card.CurrentZone,
                    "★本卡被 `ShuffleIntoDeck{\"自身\"}` 洗回牌库 ⇒ 清理不得把它拽回墓地");
                foreach (var g in game.ZoneManager.GetZoneCards(CardZone.Graveyard, 1))
                    Assert.IsFalse(ReferenceEquals(g, card), "★墓地里绝不能出现它");
            }

            // ---- ② 同步（自动应答、无真挂起）普通事务仍正常送墓一次 ----
            {
                var game = NewGame();
                PlayableFor(game, 1, CardColor.Purple, 5);
                TestGateway.Install(game);   // 自动应答 ⇒ 检索窗不真挂起，验证同步收尾路径
                var target = OnField(game, Probe("T_fix06_sync_target"), 2, Area(game, 0));
                var dream = game.CardManager.CreateCardInstance(Probe("T_fix06_sync_dream", subs: "梦境"), 1);
                game.ZoneManager.MoveToDeckBottom(dream, 1);

                var card = CardInHand(game, "XQ044_suifengrumeng", 1);
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, null, target.UID),
                    "前置：打出随风入梦");
                ResolveStack(game);

                Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "同步事务仍按原契约进墓");
                Assert.AreEqual(1, game.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Count,
                    "只送墓一次（不重复清理）");
                Assert.IsFalse(game.TurnManager.IsAtomicLocked, "无持锁泄漏");
            }
        }
        // ==================== 【XQ044·2026-11-16】"出栈 ≠ 结算完毕"（堆叠区 UI 提前淡出） ====================

        /// <summary>
        /// 用户反馈第 5 条："XQ044 加入堆叠后，开始结算后过几秒，堆叠区内的 XQ044 UI 就自动淡出了"。
        ///
        /// 根因：`ResolveTop()` 一弹出条目，`ToSnapshot()` 就不再带它。同步结算只差一帧看不出问题，
        /// 但事务卡的检索窗会**挂起若干秒**，客户端在这期间收到的每份快照都"堆叠少一条"
        /// ⇒ `RefreshStackUI` 的签名差异判"消失" ⇒ `RetireStackEntry` 淡出。
        ///
        /// 口径：出栈只是"轮到它了"，卡本体仍在 `CardZone.Stack`、效果也还没跑完 ⇒ 展示上要继续在。
        /// 实现上分成两个槽位：`Entries`（还有几条待结算，两端必须逐条相等）与 `Resolving`（仅供展示）。
        /// </summary>
        [Scenario("SCN-XQ044-ADMISSION-0538DBB937")]
        public void TestXQ044_结算挂起期堆叠快照仍保留该条目()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Purple, 5);
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            var a0 = Area(game, 0);
            var target = OnField(game, Probe("T_xq044_snap_target"), 2, a0);
            var dream = game.CardManager.CreateCardInstance(Probe("T_xq044_snap_dream", subs: "梦境"), 1);
            game.ZoneManager.MoveToDeckBottom(dream, 1);

            var card = CardInHand(game, "XQ044_suifengrumeng", 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, null, target.UID), "前置：打出随风入梦");

            var before = game.StackManager.ToSnapshot();
            Assert.AreEqual(1, before.Count, "前置：待结算快照 1 条");
            Assert.IsFalse(before[0].Resolving, "前置：它还没轮到结算");

            ResolveStack(game);   // 开始结算 ⇒ 检索窗真实挂起
            Assert.IsTrue(gw.PendingCount > 0, "前置：检索窗已挂起（结算没跑完）");

            var during = game.StackManager.ToSnapshot();
            Assert.AreEqual(1, during.Count,
                "★结算挂起期间快照必须仍带这一条（旧实现：弹出即消失 ⇒ 客户端条目提前淡出）");
            Assert.IsTrue(during[0].Resolving, "★标记为『结算中』，客户端据此放进展示槽位");
            Assert.AreEqual(card.UID, during[0].SourceUid, "正是那张事务卡");
            Assert.AreEqual(0, game.StackManager.Entries.Count,
                "待结算表已空 —— 语义不变（它确实已出栈，只是展示上还在）");

            // 客户端投影：进展示槽位、**不进**待结算表（两端 `Entries` 必须逐条相等）
            var client = new global::StackManager();
            client.SetCardManager(game.CardManager);
            client.ApplySnapshot(during);
            Assert.AreEqual(0, client.Entries.Count, "客户端待结算表＝0（与服务端一致）");
            Assert.IsNotNull(client.Resolving, "★客户端把它落在展示槽位 ⇒ UI 继续显示，不淡出");

            gw.AnswerAt(0, dream.UID);   // 玩家选牌 ⇒ 整条链跑完

            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "链结束后事务卡进墓");
            Assert.AreEqual(0, game.StackManager.ToSnapshot().Count,
                "★收尾之后才从堆叠展示中消失（此刻才该淡出）");
            client.ApplySnapshot(game.StackManager.ToSnapshot());
            Assert.IsNull(client.Resolving, "客户端投影同步清空");
            client.Free();
        }

        /// <summary>
        /// 负例/对照：**没有**挂起时（同步结算）收尾后快照必须立刻为空 —— 防止把"结算中"槽位做成
        /// 永久残留（那会让堆叠区永远挂着一张已经进墓的卡）。
        /// </summary>
        [Scenario("SCN-XQ044-ADMISSION-EE605AAFB8")]
        public void TestXQ044_同步结算收尾后堆叠快照为空()
        {
            var game = NewGame();
            PlayableFor(game, 1, CardColor.Purple, 5);
            TestGateway.Install(game);   // 自动应答 ⇒ 不真挂起
            var target = OnField(game, Probe("T_xq044_sync_target"), 2, Area(game, 0));
            var dream = game.CardManager.CreateCardInstance(Probe("T_xq044_sync_dream", subs: "梦境"), 1);
            game.ZoneManager.MoveToDeckBottom(dream, 1);

            var card = CardInHand(game, "XQ044_suifengrumeng", 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, null, target.UID), "前置：打出");

            for (int i = 0; i < 4 && !game.StackManager.IsEmpty; i++)
            {
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
                var snaps = game.StackManager.ToSnapshot();
                for (int k = 0; k < snaps.Count; k++)
                    Assert.IsTrue(snaps[k].Resolving || game.StackManager.Entries.Count > 0,
                        "『结算中』标记只可能出现在展示槽位，不会凭空出现在待结算条目上");
            }

            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "同步事务按契约进墓");
            Assert.AreEqual(0, game.StackManager.ToSnapshot().Count, "★收尾后快照为空（无残留展示条目）");
            Assert.IsNull(game.StackManager.Resolving, "展示槽位已清");
        }
    }
}
