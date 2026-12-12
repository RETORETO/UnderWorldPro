using System.Collections.Generic;
using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Cards.Script.CouncilCards.LC;

namespace Script.Tests
{
    /// <summary>
    /// 【LC 秘社批次 1】洛城（LC）秘社卡 MSLC01 / MSLC02 / MSLC04 的落地校验。
    ///
    /// 三张卡各自的"新东西"：
    ///  · **MSLC01 联席会议观察员**：条件谓词 `敌方角色多于本方`；
    ///    检索去向的新落点选择器 `敌方角色最多地区`（`Search` 的 `Args[2]`）；
    ///  · **MSLC02 加利福尼亚猎团**：**没有任何行动能力**的秘社（`ActivationOptions` 为空），
    ///    触发挂在 `StaticEffectList` 且时机＝`OnAreaWon` —— 走 `TriggerRegistry.CollectCouncilEventTriggers`
    ///    这条新通道（旧的 `TurnStartEffectList` 带"第一个回合"一次性门禁，装不下每回合都可能发生的触发）；
    ///  · **MSLC04 圣公会**：条件谓词 `地区无势力标志`，且它是**动作级** `RequirePredicate`
    ///    （"横置…，然后若…则…" ⇒ 横置必做、放标志才受条件约束）。
    ///
    /// 战役专用能力（官方 FAQ 明写"对战中无法生效"）按 LC029 先例**省略**，
    /// 并在 `CouncilEffectAuditTests.CampaignOnlyRows` 登记（MSLC04 第 1 行"威胁进度-1"）。
    /// </summary>
    public class CouncilLcBatch1Tests : TestRunner
    {
        private const string LcDir = "res://Cards/Data/CouncilCards/LC/";

        private static CouncilCardData Load(string file)
            => ResourceLoader.Load<CouncilCardData>(LcDir + file + ".tres");

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261108 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static EffectData Opt(CouncilCardData c, int optIndex, int effectIndex = 0)
            => c.ActivationOptions[optIndex].EffectDataList[effectIndex];

        /// <summary>把一个秘社放到指定玩家的秘社区（先清空：`StartMatch` 已按卡组实例化过一张）。</summary>
        private static CardInstance PutCouncil(GameInitializer game, CouncilCardData tmpl, int pid = 1)
        {
            game.ZoneManager.ClearCouncilZone(pid);
            var c = game.CardManager.CreateCardInstance(tmpl, pid);
            game.ZoneManager.MoveToCouncil(c, pid);
            return c;
        }

        private static PlayerCardData Probe(string uid, string cardName = null,
            CardCategory cat = CardCategory.Character, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = cardName ?? ("探针_" + uid),
                Cost = 1,
                CategoryFlag = cat,
                Defense = cat == CardCategory.Character ? 2 : -1,
            };
            foreach (var s in subs) t.SubCategories.Add(s);
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance InArea(GameInitializer game, PlayerCardData tmpl, int pid, string areaUid)
        {
            var c = game.CardManager.CreateCardInstance(tmpl, pid);
            game.ZoneManager.MoveToArea(c, areaUid, pid);
            return c;
        }

        private static void GiveAssets(GameInitializer game, int playerId, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var asset = game.CardManager.CreateCardInstance(
                    Probe($"TS_lc_ms1_asset_{playerId}_{i}", cat: CardCategory.Attachment), playerId);
                game.ZoneManager.MoveToAsset(asset, playerId);
            }
        }

        private static void EnterActionStep(GameInitializer game, int playerId = 1)
        {
            game.TurnManager.FirstPlayerId = playerId;
            game.TurnManager.PriorityPlayerId = playerId;
            game.TurnManager.EnterPhase(playerId == 1 ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond);
        }

        private static void ResolveAll(GameInitializer game)
        {
            for (int i = 0; i < 60 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        // ==================== ① MSLC01 联席会议观察员 ====================

        /// <summary>结构与卡文逐条对齐：构筑白名单 / 初始手牌 / 两个行动能力的费用与动词。</summary>
        public void TestMSLC01_结构()
        {
            var c = Load("MSLC01_lianxihui");
            Assert.IsNotNull(c, "MSLC01 应可加载");
            Assert.AreEqual("联席会议观察员", c.CardName, "卡名");
            Assert.AreEqual(6, c.StartingHandSize, "初始手牌：6");
            Assert.AreEqual(2, c.ActivationOptions.Count, "两个行动能力");

            var r = c.Restrictions.Count > 0 ? c.Restrictions[0] : null;
            Assert.IsNotNull(r, "应有构筑限制");
            Assert.IsTrue(r.UseWhitelist, "『只能包含』＝白名单模式");
            Assert.IsTrue(r.AllowedColors.Contains(CardColor.Yellow), "允许【黄】");
            Assert.IsTrue(r.AllowedColors.Contains(CardColor.Brown), "允许【中立】");

            var o1 = Opt(c, 0);
            Assert.AreEqual(2, o1.Cost, "①行动2");
            Assert.AreEqual(ActionVerb.Predict, o1.Actions[0].Verb, "①＝预测");
            Assert.AreEqual("1", o1.Actions[0].Args[0], "①预测1");
            Assert.IsNull(o1.Target, "①无目标（A57 防呆）");

            var o2 = Opt(c, 1);
            Assert.AreEqual(6, o2.Cost, "②行动6");
            Assert.AreEqual("敌方角色多于本方", o2.Condition?.Predicate, "②前置条件＝敌方角色多于本方");
            var search = o2.Actions[0];
            Assert.AreEqual(ActionVerb.Search, search.Verb, "②＝检索");
            Assert.IsTrue(search.Args[0].Contains("防暴构装体"), "筛选按卡名『防暴构装体』");
            Assert.AreEqual("进场", search.Args[1], "去向＝正面进场");
            Assert.AreEqual("敌方角色最多地区", search.Args[2], "落点＝敌方角色最多的地区，并列时才选");
            Assert.IsFalse(o2.NeedsAreaTarget, "卡文没让玩家选地区 ⇒ 不得声明 NeedsAreaTarget");
        }

        /// <summary>①「行动2，横置：预测1」：能发动、入堆叠、结算后牌库张数不变（预测只是重排）。</summary>
        [Scenario("SCN-MSLC01-ADMISSION-74830B8A9E")]
        public void TestMSLC01_预测1可发动且不改牌库张数()
        {
            var game = NewGame();
            var council = PutCouncil(game, Load("MSLC01_lianxihui"));
            GiveAssets(game, 1, 2);
            EnterActionStep(game);

            int deckBefore = game.TurnManager.GetDeckOf(1)?.Count ?? 0;
            bool ok = game.EffectEngine.ActivateAbility(council, Opt(Load("MSLC01_lianxihui"), 0), null);
            Assert.IsTrue(ok, "费用/时机满足 ⇒ 必须返回 true");
            Assert.IsTrue(game.StackManager.Entries.Count >= 1, "发动成功 ⇒ 入堆叠");

            ResolveAll(game);
            Assert.AreEqual(deckBefore, game.TurnManager.GetDeckOf(1)?.Count ?? 0,
                "预测只是置顶/置底重排，牌库张数不变");
        }

        /// <summary>
        /// ② 的前置条件必须**真的**拦人：敌方角色不多于本方时 `ActivateAbility` 返回 false（不入堆叠）。
        /// </summary>
        public void TestMSLC01_敌方角色不多于本方时不可发动()
        {
            var game = NewGame();
            var council = PutCouncil(game, Load("MSLC01_lianxihui"));
            GiveAssets(game, 1, 6);
            EnterActionStep(game);

            var areas = game.AreaManager.GetOrderedAreaUids();
            string area = areas[0];
            // 本方 2 个、敌方 0 个 ⇒ 条件不成立
            InArea(game, Probe("TS_lc_ms1_own_a"), 1, area);
            InArea(game, Probe("TS_lc_ms1_own_b"), 1, area);

            bool ok = game.EffectEngine.ActivateAbility(council, Opt(Load("MSLC01_lianxihui"), 1), null);
            Assert.IsFalse(ok, "『若敌方角色数量大于本方角色』不满足 ⇒ 不得发动");
            Assert.AreEqual(0, game.StackManager.Entries.Count, "条件不满足不得入堆叠");
        }

        /// <summary>
        /// ② 的落点必须是**敌方角色最多的地区**（不是玩家选、也不是来源地区）。
        /// 我方 1 个（A 区）／敌方 3 个（B 区）⇒ 检索到的防暴构装体应进 B 区。
        /// </summary>
        [Scenario("SCN-MSLC01-ADMISSION-46DD7EADEF")]
        public void TestMSLC01_检索落点为敌方角色最多的地区()
        {
            var game = NewGame();
            var council = PutCouncil(game, Load("MSLC01_lianxihui"));
            GiveAssets(game, 1, 6);
            EnterActionStep(game);

            var areas = game.AreaManager.GetOrderedAreaUids();
            Assert.IsTrue(areas.Count >= 2, "需要至少两个地区才能区分『最多』");
            string areaA = areas[0];
            string areaB = areas[1];

            InArea(game, Probe("TS_lc_ms1_own_1"), 1, areaA);
            InArea(game, Probe("TS_lc_ms1_foe_1"), 2, areaA);
            InArea(game, Probe("TS_lc_ms1_foe_2"), 2, areaB);
            InArea(game, Probe("TS_lc_ms1_foe_3"), 2, areaB);

            // 牌库里放一张"防暴构装体，八"（卡池里的真实卡名带"八/九"后缀，故筛选用『卡名包含』）
            var golem = game.CardManager.CreateCardInstance(
                Probe("TS_lc_ms1_golem", "防暴构装体，八"), 1);
            game.ZoneManager.MoveToDeckTop(golem, 1, toTop: true);

            bool ok = game.EffectEngine.ActivateAbility(council, Opt(Load("MSLC01_lianxihui"), 1), null);
            Assert.IsTrue(ok, "敌方 3 > 本方 1 ⇒ 条件成立，应可发动");
            ResolveAll(game);

            Assert.AreEqual(CardZone.AreaZone, golem.CurrentZone, "检索到的角色应正面进场");
            Assert.AreEqual(areaB, golem.ZoneDetailId, "落点＝敌方角色最多的地区（B 区），不是 A 区/来源地区");
        }

        [Scenario("SCN-MSLC01-TIED-AREAS")]
        public void TestMSLC01_检索八九后只在并列最多地区选落点()
        {
            var game = NewGame(3);
            var council = PutCouncil(game, Load("MSLC01_lianxihui"));
            GiveAssets(game, 1, 6);
            EnterActionStep(game);
            var areas = game.AreaManager.GetOrderedAreaUids();
            InArea(game, Probe("lc-council-enemy-1"), 2, areas[0]);
            InArea(game, Probe("lc-council-enemy-2"), 2, areas[1]);
            InArea(game, Probe("lc-council-hidden"), 2, areas[2]).SetCovert(true);
            InArea(game, Probe("lc-council-hidden-2"), 1, areas[0]).SetCovert(true);
            InArea(game, Probe("lc-council-hidden-3"), 1, areas[1]).SetCovert(true);
            var eight = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("CQ036"), 1);
            var nine = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("LC018"), 1);
            game.ZoneManager.MoveToDeckTop(eight, 1, toTop: true);
            game.ZoneManager.MoveToDeckTop(nine, 1, toTop: true);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(council, Opt(council.CouncilTemplate, 1), null));
            Assert.AreEqual(0, gateway.PendingCount);
            JzWmFixture.Invoke(game, "ResolveStackTop");
            var search = gateway.PendingRequestAt(0);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectDeckCard, search?.RequestKind);
            Assert.IsTrue(search.OptionUids.Contains(eight.UID) && search.OptionUids.Contains(nine.UID));
            gateway.AnswerAt(0, nine.UID);
            var landing = gateway.PendingRequestAt(0);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, landing?.RequestKind);
            Assert.AreEqual(1, landing.PlayerId);
            Assert.AreEqual(2, landing.OptionUids.Count);
            Assert.IsFalse(landing.OptionUids.Contains(areas[2]));
            Assert.AreEqual(CardZone.Deck, nine.CurrentZone);
            Assert.IsTrue(game.TurnManager.IsAtomicLocked);
            gateway.AnswerAt(0, areas[1]);
            ResolveAll(game);
            Assert.AreEqual(CardZone.AreaZone, nine.CurrentZone);
            Assert.AreEqual(areas[1], nine.ZoneDetailId);
            Assert.AreEqual(CardZone.Deck, eight.CurrentZone);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked || game.EffectEngine.HasPendingInput);
        }

        // ==================== ② MSLC02 加利福尼亚猎团 ====================

        /// <summary>纯持续/触发型秘社：没有行动能力（0 选项），触发挂在 StaticEffectList 且时机＝OnAreaWon。</summary>
        public void TestMSLC02_结构()
        {
            var c = Load("MSLC02_jialifuniyalie");
            Assert.IsNotNull(c, "MSLC02 应可加载");
            Assert.AreEqual(6, c.StartingHandSize, "初始手牌：6");
            Assert.AreEqual(0, c.ActivationOptions.Count, "卡文没有『行动N』⇒ 不应有激活选项");

            var r = c.Restrictions.Count > 0 ? c.Restrictions[0] : null;
            Assert.IsNotNull(r, "应有构筑限制");
            Assert.IsTrue(r.AllowedColors.Contains(CardColor.Green), "允许【绿】");
            Assert.IsTrue(r.AllowedColors.Contains(CardColor.Brown), "允许【中立】");

            Assert.AreEqual(1, c.StaticEffectList.Count, "应有 1 条触发");
            var e = c.StaticEffectList[0];
            Assert.AreEqual(EffectTiming.OnAreaWon, e.Timing, "『当你…赢取一个地区时』＝OnAreaWon");
            Assert.AreEqual("WinnerIsSelf", e.Condition?.Predicate, "只有赢取方自己才触发");
            Assert.IsTrue(e.Forced == false, "卡文『你可以』⇒ 非强制（排序窗可放弃）");

            // "你可以支付1，**若你如此做**，则抓一张牌"＝入堆叠前的可选固定费用（JC061 同一通道）。
            // 不能写成"动作级 Optional 的 Pay + ThenDependent 的 Draw"：引擎口径里放弃可选动作**不算动作失败**，
            // `ThenDependent` 拦不住 ⇒ 会变成"不付钱也抓一张"。
            Assert.AreEqual(1, e.OptionalPayCost, "费用＝入堆叠前的可选固定 1（是/否两按钮）");
            Assert.AreEqual(1, e.Actions.Count, "结算动作只有『抓一张牌』（付费不在动作序列里）");
            Assert.AreEqual(ActionVerb.Draw, e.Actions[0].Verb, "②抓一张牌");
            Assert.AreEqual("1", e.Actions[0].Args[0], "抓 1 张");
        }

        /// <summary>赢取方不是自己时不该触发（守方同样收得到 OnAreaWon 广播）。</summary>
        [Scenario("SCN-MSLC02-ADMISSION-FD289F8CE8")]
        public void TestMSLC02_对手赢取时不抓牌()
        {
            var c = Load("MSLC02_jialifuniyalie");
            var game = NewGame();
            var council = PutCouncil(game, c);            // P1 的秘社
            GiveAssets(game, 1, 3);

            int handBefore = game.ZoneManager.GetZoneCards(CardZone.Hand, 1)?.Count ?? 0;
            // winnerId=2 ⇒ 条件 WinnerIsSelf 不成立
            game.EffectEngine.ResolveEffect(c.StaticEffectList[0], council, null, null, 2);
            Assert.AreEqual(handBefore, game.ZoneManager.GetZoneCards(CardZone.Hand, 1)?.Count ?? 0,
                "赢取方是 P2 ⇒ P1 的秘社触发不应抓牌");
        }

        /// <summary>
        /// **端到端**：真正赢取一个地区 ⇒ `OnAreaWon` 广播 ⇒ `TriggerRegistry.CollectCouncilEventTriggers`
        /// 收集到秘社触发 ⇒ 入堆叠前问"是否支付1"（`OptionalPayCost`）⇒ 结算抓一张牌。
        ///
        /// 这条用例专门守**收集器**本身：只测 `ResolveEffect` 的话，"触发根本没被收集"这种断链
        /// （`TurnStartEffectList` 一次性门禁把每回合触发挡掉，就是这一类）不会被发现。
        /// </summary>
        [Scenario("SCN-MSLC02-ADMISSION-5352EA42AC")]
        public void TestMSLC02_赢取地区会收集秘社触发并抓牌()
        {
            var c = Load("MSLC02_jialifuniyalie");
            var game = NewGame();
            var council = PutCouncil(game, c);
            GiveAssets(game, 1, 3);
            var gw = TestGateway.Install(game);           // 支付询问需要网关（无网关＝按"不支付"）

            string area = game.AreaManager.GetOrderedAreaUids()[0];
            int handBefore = game.ZoneManager.GetZoneCards(CardZone.Hand, 1)?.Count ?? 0;
            int manaBefore = game.PlayerManager.GetAvailableMana(1);

            game.AreaManager.AddPowerMark(area, 1, 30);   // 达标 ⇒ 可赢取
            game.AreaManager.TryStartAreaWin(game.StackManager);
            ResolveAll(game);

            Assert.IsTrue(gw.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice) >= 1,
                "应下发『是否支付1』（`OptionalPayCost`）——没有这一问说明秘社触发根本没进收集/入堆叠链路");
            Assert.AreEqual(manaBefore - 1, game.PlayerManager.GetAvailableMana(1), "支付 1 点费用");
            // 只判"至少多 1 张"：被赢取的那张**地区卡自己的赢取触发**也可能抓牌（真实卡），
            // 精确相等会把别的卡的效果算到本触发头上。
            Assert.IsTrue((game.ZoneManager.GetZoneCards(CardZone.Hand, 1)?.Count ?? 0) >= handBefore + 1,
                "支付后应抓至少一张牌（探针卡没有效果，本体只可能来自本触发）");
        }

        // ==================== ③ MSLC04 圣公会 ====================

        /// <summary>结构与卡文对齐：只有 1 个选项（"威胁进度-1"是战役专用、已登记不实现）。</summary>
        [Scenario("SCN-MSLC04-ADMISSION-927EE72FDB")]
        public void TestMSLC04_结构()
        {
            var c = Load("MSLC04_shenggonghui");
            Assert.IsNotNull(c, "MSLC04 应可加载");
            Assert.AreEqual(7, c.StartingHandSize, "初始手牌：7");
            Assert.AreEqual(1, c.ActivationOptions.Count,
                "只有『行动3』做成选项——『行动2：威胁进度-1』为战役专用（FAQ 明写对战中无法生效）");

            var r = c.Restrictions.Count > 0 ? c.Restrictions[0] : null;
            Assert.IsNotNull(r, "应有构筑限制");
            Assert.IsTrue(r.AllowedColors.Contains(CardColor.White), "允许【白】");
            Assert.IsTrue(r.AllowedColors.Contains(CardColor.Brown), "允许【中立】");

            var e = Opt(c, 0);
            Assert.AreEqual(3, e.Cost, "行动3");
            Assert.IsNull(e.Target, "宣告时没有目标");
            Assert.AreEqual("子类别:僧侣", e.ResolveFriendlyAreaCardFilter);


            Assert.AreEqual(ActionVerb.Tap, e.Actions[0].Verb, "①先横置该僧侣");
            Assert.AreEqual("", e.Actions[0].RequirePredicate, "横置这一步**无条件**");
            Assert.AreEqual(ActionVerb.PlaceToken, e.Actions[1].Verb, "②再放本方势力标志");
            Assert.AreEqual("地区无势力标志", e.Actions[1].RequirePredicate,
                "条件挂在动作级（横置必做，只有放标志受条件约束）");
            Assert.AreEqual("目标", e.Actions[1].Args[3], "落点＝该僧侣所在地区（秘社自己没有 ZoneDetailId）");
            // 整条效果**不能**有前置条件：卡文是"横置…，然后若…则…"，横置必须照做。
            // （`EffectData.Condition` 缺省是 `Predicate="Always"` 的空壳，故判"谓词"而不是判 null。）
            Assert.IsTrue(e.Condition == null || string.IsNullOrEmpty(e.Condition.Predicate)
                          || e.Condition.Predicate == "Always",
                "整条效果不得有前置条件（否则地区已有标志时根本无法发动）");
        }

        /// <summary>空地区：横置僧侣 + 放一个本方势力标志。</summary>
        [Scenario("SCN-MSLC04-ADMISSION-63F32755D9")]
        public void TestMSLC04_横置僧侣并在无标志地区放标志()
        {
            var game = NewGame();
            var council = PutCouncil(game, Load("MSLC04_shenggonghui"));
            GiveAssets(game, 1, 3);
            EnterActionStep(game);

            var areas = game.AreaManager.GetOrderedAreaUids();
            string area = areas[0];
            var monk = InArea(game, Probe("TS_lc_ms1_monk", subs: "僧侣"), 1, area);

            bool ok = game.EffectEngine.ActivateAbility(council, Opt(Load("MSLC04_shenggonghui"), 0), null);
            Assert.IsTrue(ok, "有合法本方僧侣 ⇒ 应可发动");
            ResolveAll(game);

            Assert.IsTrue(monk.IsTapped, "该僧侣应被横置");
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(area, 1),
                "该地区原本没有势力标志 ⇒ 放上 1 个本方标志");
        }

        [Scenario("SCN-MSLC04-LIVE-MONK-FILTER")]
        [Scenario("SCN-MSLC04-RESOLUTION-MONK")]
        public void TestMSLC04_结算时才选择正面僧侣含纯附属并处理已横置()
        {
            var game = NewGame();
            var council = PutCouncil(game, Load("MSLC04_shenggonghui"));
            GiveAssets(game, 1, 3);
            EnterActionStep(game);
            var effect = Opt(council.CouncilTemplate, 0);
            string area = game.AreaManager.GetOrderedAreaUids()[0];
            var notMonk = InArea(game, Probe("lc-filter-not-monk"), 1, area);
            var hidden = InArea(game, Probe("lc-hidden-monk", subs: "僧侣"), 1, area);
            hidden.SetCovert(true);
            var enemy = InArea(game, Probe("lc-enemy-monk", subs: "僧侣"), 2, area);
            int before = game.PlayerManager.GetAvailableMana(1);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            Assert.IsFalse(game.PlayerActionService.ActivateAbility(council, effect, notMonk));
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(council, effect, null));
            Assert.AreEqual(before - 3, game.PlayerManager.GetAvailableMana(1));
            Assert.IsTrue(council.IsTapped);
            Assert.AreEqual(0, gateway.PendingCount, "无宣告对象");
            var church = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("LC010"), 1);
            game.ZoneManager.AttachAndRegister(church, null, area);
            church.SetTapped(true);
            JzWmFixture.Invoke(game, "ResolveStackTop");
            var request = gateway.PendingRequestAt(0);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, request?.RequestKind);
            Assert.AreEqual(1, request.OptionUids.Count);
            Assert.IsTrue(request.OptionUids.Contains(church.UID));
            Assert.IsTrue(game.TurnManager.IsAtomicLocked);
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(area, 1));
            gateway.AnswerAt(0, church.UID);
            ResolveAll(game);
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(area, 1), "已横置仍算完成横置");
            Assert.IsFalse(enemy.IsTapped || hidden.IsTapped || notMonk.IsTapped);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked || game.EffectEngine.HasPendingInput);
        }

        public void TestMSLC04_结算时没有僧侣不弹窗且闭锁结束()
        {
            var game = NewGame();
            var council = PutCouncil(game, Load("MSLC04_shenggonghui"));
            GiveAssets(game, 1, 3);
            EnterActionStep(game);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(council, Opt(council.CouncilTemplate, 0), null));
            ResolveAll(game);
            Assert.AreEqual(0, gateway.PendingCount);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked || game.EffectEngine.HasPendingInput);
        }


        /// <summary>地区已有标志（哪怕是对手的）：僧侣仍被横置，但**不放**标志。</summary>
        [Scenario("SCN-MSLC04-ADMISSION-1886AC889E")]
        public void TestMSLC04_地区已有标志时只横置不放标志()
        {
            var game = NewGame();
            var council = PutCouncil(game, Load("MSLC04_shenggonghui"));
            GiveAssets(game, 1, 3);
            EnterActionStep(game);

            var areas = game.AreaManager.GetOrderedAreaUids();
            string area = areas[0];
            game.AreaManager.AddPowerMark(area, 2, 1);        // 敌方已占（"没有势力标志"含双方）
            var monk = InArea(game, Probe("TS_lc_ms1_monk2", subs: "僧侣"), 1, area);

            bool ok = game.EffectEngine.ActivateAbility(council, Opt(Load("MSLC04_shenggonghui"), 0), null);
            Assert.IsTrue(ok, "地区已有标志不影响发动（只是不放标志）");
            ResolveAll(game);

            Assert.IsTrue(monk.IsTapped, "『横置一个本方僧侣』是必做的一步");
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(area, 1),
                "该地区已有势力标志（敌方）⇒ 不再放本方标志");
        }
    }
}
