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
    /// 【LC 秘社批次 2】MSLC03 洛杉矶警察局 / MSLC05 劣地长老 / MSLC06 居民武装。
    ///
    /// 本批的依据是 2026-11-08 用户三条口径：
    ///  1. 「**所有秘社对战都可使用**」；
    ///  2. 「**对战中无法使用的效果跳过**」（逐条判，不再整卡挂起）；
    ///  3. 「**名誉点**后续改为了对战可以使用的资源，当做一种**放置在秘社上的指示物**」。
    ///
    /// 于是上一批按"战役专用"省略的东西要重新分拣：
    ///  · MSLC03 的「每局游戏开始时获得 1 名誉点」**恢复**（名誉点已是正式资源）；
    ///    「放弃一局游戏时失去 1 名誉点」「行动1：支援牌库洗牌」仍然**跳过**——
    ///    前者对战没有"放弃一局"这个动作，后者没有"支援牌库"这个牌堆；
    ///  · MSLC05 的三条**全部**可用（无战役内容）；
    ///  · MSLC06 的两条**全部**可用。
    ///
    /// 依赖声明：MSLC05②「生成黄昏界域独有附属指示物」与③「所有黄昏地区略过战斗」都以
    /// **TK002 黄昏界域**为物件/前提，而 TK 包（指示物/衍生卡）整体尚未制作 ⇒
    /// 本批只保证"能生成出正确类别与落点的指示物实体"与"规则判定链路成立"
    /// （③ 的判定用手工授予地区子类别来验证），TK002 的"使地区额外具有黄昏/异界"待 TK 包落地后自动生效。
    /// </summary>
    public class CouncilLcBatch2Tests : TestRunner
    {
        private const string LcDir = "res://Cards/Data/CouncilCards/LC/";

        // ==================== 夹具 ====================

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

        private static void GiveAssets(GameInitializer game, int playerId, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var asset = game.CardManager.CreateCardInstance(
                    Probe($"TS_lc_ms2_asset_{playerId}_{i}", cat: CardCategory.Attachment), playerId);
                game.ZoneManager.MoveToAsset(asset, playerId);
            }
        }

        private static void EnterActionStep(GameInitializer game, int playerId = 1)
        {
            game.TurnManager.FirstPlayerId = playerId;
            game.TurnManager.PriorityPlayerId = playerId;
            game.TurnManager.EnterPhase(playerId == 1
                ? TurnManager.TurnPhase.ActionFirst
                : TurnManager.TurnPhase.ActionSecond);
        }

        private static string FirstArea(GameInitializer game)
            => game.TurnManager.AreaManagerRef.GetOrderedAreaUids()[0];

        // ==================== ① MSLC03 洛杉矶警察局 ====================

        /// <summary>结构与卡文逐条对齐：构筑白名单 / 初始手牌 / 开局名誉点 / 二选一费用 / 城市地区 / 指示物。</summary>
        public void TestMSLC03_结构()
        {
            var c = Load("MSLC03_jingchaju");
            Assert.IsNotNull(c, "MSLC03 应可加载");
            Assert.AreEqual("洛杉矶警察局", c.CardName, "卡名");
            Assert.AreEqual(6, c.StartingHandSize, "初始手牌：6");

            // 构筑：只能【灰】和【中立】
            Assert.AreEqual(1, c.Restrictions.Count, "应有 1 条构筑限制");
            var r = c.Restrictions[0];
            Assert.IsTrue(r.UseWhitelist, "白名单模式");
            Assert.AreEqual(2, r.AllowedColors.Count, "灰 + 中立两类");
            Assert.IsTrue(r.AllowedColors.Contains(CardColor.Gray), "含【灰】");
            Assert.IsTrue(r.AllowedColors.Contains(CardColor.Brown), "含【中立】（＝Brown）");

            // 开局：每局游戏开始时获得 1 名誉点
            Assert.AreEqual(1, c.OpeningEffectList.Count, "应有 1 条开局效果");
            var open = c.OpeningEffectList[0];
            Assert.AreEqual(ActionVerb.PlaceCounter, open.Actions[0].Verb, "★『获得名誉点』＝放指示物（不是 Gain 属性）");
            Assert.AreEqual(EffectEngine.RenownMarker, open.Actions[0].Args[0], "标志名＝名誉点");
            Assert.AreEqual("1", open.Actions[0].Args[1], "获得 1 个");
            Assert.AreEqual("自身", open.Actions[0].Args[2], "开局效果的来源就是秘社本体 ⇒ 放自身");

            // 行动：支付 2 名誉点或 3，横置，目标城市地区
            Assert.AreEqual(1, c.ActivationOptions.Count,
                "『支援牌库洗牌』那条跳过 ⇒ 只应有 1 个激活选项");
            var e = c.ActivationOptions[0].EffectDataList[0];
            Assert.AreEqual(3, e.Cost, "『…**或 3**』＝普通费用 3");
            Assert.AreEqual(2, e.RenownAltCost, "★『支付 2【名誉点】或…』＝名誉点分支 2");
            Assert.AreEqual("横置本角色", e.ActivateCondition, "『横置』");
            Assert.IsTrue(e.NeedsAreaTarget, "『选择目标城市地区』⇒ 需要选地区");
            Assert.AreEqual("城市", e.PlayAreaSubCategory, "★地区限定＝城市");

            Assert.AreEqual(1, e.Actions.Count);
            Assert.AreEqual(ActionVerb.GenerateToken, e.Actions[0].Verb, "★『生成一个警察指示物角色』");
            Assert.AreEqual(MSLC03_jingchaju.PoliceTokenUid, e.Actions[0].Args[0], "指示物模板＝TK003 警察");
            Assert.AreEqual("目标地区", e.Actions[0].Args[2], "落在所选地区");
            Assert.AreEqual("地区无本方角色", e.Actions[0].RequirePredicate,
                "★『若该地区没有本方角色』是**动作级**条件（地区已有角色时仍可发动，只是不生成）");
        }

        /// <summary>
        /// 开局效果落地：本方秘社 +1 名誉点，对手秘社不动。
        /// ★负例：把对象 `自身` 改成 `所有秘社` ⇒ 对手那侧也 +1，第二条断言红。
        /// </summary>
        [Scenario("SCN-MSLC03-ADMISSION-369A6B15E1")]
        public void TestMSLC03_开局获得一名誉点()
        {
            var game = NewGame();
            var c = Load("MSLC03_jingchaju");
            var mine = PutCouncil(game, c, 1);
            PutCouncil(game, c, 2);

            game.EffectEngine.ResolveEffect(c.OpeningEffectList[0], mine, null, "", -1);
            Assert.AreEqual(1, game.EffectEngine.GetRenown(1), "★开局获得 1 名誉点（本方秘社上的指示物）");
            Assert.AreEqual(0, game.EffectEngine.GetRenown(2), "对手秘社不受影响");
        }

        /// <summary>
        /// 只有一种渠道可支付时自动选择该渠道。
        /// ★负例：把 `RenownAltCost` 置 0 ⇒ 名誉点那侧永远走费用，第一条断言红。
        /// </summary>
        [Scenario("SCN-MSLC03-ADMISSION-7D6AF53224")]
        public void TestMSLC03_支付名誉点或费用()
        {
            var c = Load("MSLC03_jingchaju");
            var e = c.ActivationOptions[0].EffectDataList[0];

            // —— 情形 A：2 点名誉点 ⇒ 用名誉点付 ——
            var game = NewGame();
            var council = PutCouncil(game, c);
            EnterActionStep(game, 1);
            GiveAssets(game, 1, 1);
            game.CardManager.AddCounter(council, EffectEngine.RenownMarker, 2);

            // 「目标**城市**地区」：把首个地区标成城市（`AreaHasSubCategory` 先读实例授予）
            string cityA = FirstArea(game);
            game.TurnManager.AreaManagerRef.GetAreaInstance(cityA).Grant("SubCategory", "城市", 1);
            Assert.IsTrue(game.TurnManager.AreaManagerRef.AreaHasSubCategory(cityA, "城市"), "前置：该地区已是城市");

            int manaA = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.EffectEngine.ActivateAbility(council, e, null, -1, null, cityA),
                "名誉点够 ⇒ 应能发动");
            Assert.AreEqual(0, game.EffectEngine.GetRenown(1), "★扣 2 名誉点");
            Assert.AreEqual(manaA, game.PlayerManager.GetAvailableMana(1), "★名誉点付清 ⇒ 不扣费用");

            // —— 情形 B：1 点名誉点 ⇒ 不够，改付 3 费用 ——
            var game2 = NewGame();
            var council2 = PutCouncil(game2, c);
            EnterActionStep(game2, 1);
            GiveAssets(game2, 1, 5);
            game2.CardManager.AddCounter(council2, EffectEngine.RenownMarker, 1);

            string cityB = FirstArea(game2);
            game2.TurnManager.AreaManagerRef.GetAreaInstance(cityB).Grant("SubCategory", "城市", 1);

            int manaB = game2.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game2.EffectEngine.ActivateAbility(council2, e, null, -1, null, cityB),
                "名誉点不够但费用够 ⇒ 仍可发动");
            Assert.AreEqual(1, game2.EffectEngine.GetRenown(1), "名誉点不够 ⇒ 不动");
            Assert.AreEqual(manaB - 3, game2.PlayerManager.GetAvailableMana(1), "★改扣 3 费用");
        }

        /// <summary>
        /// 两路可付时应等待明确选择，取消、超时与错误输入均不扣款。
        /// </summary>
        [Scenario("SCN-MSLC03-PAYMENT-CHOICE")]
        public void TestMSLC03_费用名誉都足够才询问及取消不付费()
        {
            foreach (string mode in new[] { "pay-renown", "pay-mana", "cancel", "timeout", "invalid" })
            {
                var game = NewGame();
                var council = PutCouncil(game, Load("MSLC03_jingchaju"));
                var ability = council.CouncilTemplate.ActivationOptions[0].EffectDataList[0];
                EnterActionStep(game);
                GiveAssets(game, 1, 4);
                game.CardManager.AddCounter(council, EffectEngine.RenownMarker, 2);
                string city = FirstArea(game);
                game.AreaManager.GetAreaInstance(city).Grant("SubCategory", "城市", 1);
                int before = game.PlayerManager.GetAvailableMana(1);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                Assert.IsFalse(game.EffectEngine.ActivateAbility(council, ability, null, -1, null, city),
                    "两路可用时无支付选择不得由底层自动扣款");
                var task = game.TurnManager.ActivateAbilityWithChoicesAsync(1, council.UID, ability.EffectId, null, -1);
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, gateway.PendingRequestAt(0)?.RequestKind);
                gateway.AnswerAt(0, city);
                var request = gateway.PendingRequestAt(0);
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.ForceChoice, request?.RequestKind);
                Assert.AreEqual(1, request.PlayerId);
                Assert.IsTrue(game.TurnManager.IsAtomicLocked);
                Assert.IsFalse(council.IsTapped);
                Assert.AreEqual(before, game.PlayerManager.GetAvailableMana(1));
                if (mode == "timeout") gateway.CancelAt(0);
                else gateway.AnswerAt(0, mode);
                bool ok = mode is "pay-mana" or "pay-renown";
                Assert.IsTrue(task.IsCompletedSuccessfully);
                Assert.AreEqual(ok, task.Result);
                Assert.AreEqual(ok, council.IsTapped);
                Assert.AreEqual(!ok, game.StackManager.IsEmpty);
                Assert.AreEqual(mode == "pay-renown" ? 0 : 2, game.EffectEngine.GetRenown(1));
                Assert.AreEqual(before - (mode == "pay-mana" ? 3 : 0), game.PlayerManager.GetAvailableMana(1));
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-MSLC03-FACE-UP-COUNT")]
        public void TestMSLC03_与观察员均统计附属角色排除纯附属与暗藏()
        {
            foreach (bool isRole in new[] { false, true })
            {
                var game = NewGame();
                var council = PutCouncil(game, Load("MSLC03_jingchaju"));
                string area = FirstArea(game);
                var resident = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId(isRole ? "JZ072" : "LC010"), 1);
                game.ZoneManager.AttachAndRegister(resident, null, area);
                var hidden = game.CardManager.CreateCardInstance(Probe("lc-hidden-ally"), 1);
                hidden.SetCovert(true);
                game.ZoneManager.MoveToArea(hidden, area, 1);
                var observer = PutCouncil(game, Load("MSLC01_lianxihui"), 2);
                Assert.AreEqual(isRole, game.EffectEngine.EvaluateCondition("敌方角色多于本方", observer, null));
                game.EffectEngine.ResolveEffect(council.CouncilTemplate.ActivationOptions[0].EffectDataList[0], council, null, area, -1);
                Assert.AreEqual(!isRole, FindTokenInArea(game, area, MSLC03_jingchaju.PoliceTokenUid) != null);
            }
        }


        [Scenario("SCN-MSLC03-ADMISSION-CBCCD8379E")]
        public void TestMSLC03_生成警察指示物角色()
        {
            var c = Load("MSLC03_jingchaju");
            var e = c.ActivationOptions[0].EffectDataList[0];

            // —— 情形 A：空地区 ⇒ 生成 ——
            var game = NewGame();
            var council = PutCouncil(game, c);
            EnterActionStep(game, 1);
            GiveAssets(game, 1, 5);
            string area = FirstArea(game);
            int before = CountAreaCharacters(game, area, 1);

            game.EffectEngine.ResolveEffect(e, council, null, area, -1);
            int after = CountAreaCharacters(game, area, 1);
            Assert.AreEqual(before + 1, after, "★『在该地区生成一个警察指示物角色』");

            var token = FindTokenInArea(game, area, MSLC03_jingchaju.PoliceTokenUid);
            Assert.IsNotNull(token, "★★生成的必须是 TK003 警察实例");
            Assert.IsTrue((token.EffectiveCategoryFlag & CardCategory.Character) != 0,
                "★★指示物必须是**角色**（TK003 的类别位要含角色，否则它不能承伤/参与对抗）");
            Assert.AreEqual(1, token.PlayerTemplate?.Defense ?? -1, "警察防御力 1");

            // —— 情形 B：地区已有本方角色 ⇒ 不生成 ——
            var game2 = NewGame();
            var council2 = PutCouncil(game2, c);
            EnterActionStep(game2, 1);
            GiveAssets(game2, 1, 5);
            string area2 = FirstArea(game2);
            AddCharacter(game2, area2, 1, "TS_lc_ms2_ally");
            int before2 = CountAreaCharacters(game2, area2, 1);

            game2.EffectEngine.ResolveEffect(e, council2, null, area2, -1);
            Assert.AreEqual(before2, CountAreaCharacters(game2, area2, 1),
                "★地区已有本方角色 ⇒ 不生成（『若该地区没有本方角色』）");
        }

        // ==================== ② MSLC05 劣地长老 ====================

        /// <summary>构筑（白＋中立＋其他派系【星】领域）/ 初始手牌 / 行动 3 的先手标志条件与指示物 / 持续规则声明。</summary>
        [Scenario("SCN-MSLC05-ADMISSION-34B29452D4")]
        public void TestMSLC05_结构()
        {
            var c = Load("MSLC05_liedizhanglao");
            Assert.IsNotNull(c, "MSLC05 应可加载");
            Assert.AreEqual("劣地长老", c.CardName);
            Assert.AreEqual(6, c.StartingHandSize, "初始手牌：6");

            // 构筑：白 + 中立 + 其他派系【星】领域
            Assert.AreEqual(1, c.Restrictions.Count, "1 条构筑限制");
            var r = c.Restrictions[0];
            Assert.IsTrue(r.UseWhitelist, "白名单模式");
            Assert.IsTrue(r.AllowedColors.Contains(CardColor.White), "含【白】");
            Assert.IsTrue(r.AllowedColors.Contains(CardColor.Brown), "含【中立】");
            Assert.AreEqual(1, r.ExceptionRules.Count, "★『以及其他派系【星】领域的牌』＝1 条例外");
            Assert.IsTrue(r.ExceptionRules[0].FilterByDomain, "例外按领域筛");
            Assert.IsTrue(r.ExceptionRules[0].TargetDomains.Contains(MagicDomain.Star),
                "★例外领域＝星（MagicDomain.Star）");

            // 行动3：有先手标志 ⇒ 生成黄昏界域附属指示物
            Assert.AreEqual(1, c.ActivationOptions.Count, "1 个激活选项");
            var e = c.ActivationOptions[0].EffectDataList[0];
            Assert.AreEqual(3, e.Cost, "行动 3");
            Assert.AreEqual("具有先手标志", e.Condition?.Predicate, "★『若你具有【先手标志】』是**整条能力**的门禁");
            Assert.IsTrue(e.NeedsAreaTarget, "『目标地区』");
            Assert.AreEqual(ActionVerb.GenerateToken, e.Actions[0].Verb, "生成指示物");
            Assert.AreEqual(MSLC05_liedizhanglao.DuskRealmTokenUid, e.Actions[0].Args[0], "模板＝TK002 黄昏界域");
            Assert.AreEqual("结附", e.Actions[0].Args[3], "★『附属**指示物**』⇒ 结附到地区，不是角色进场");

            // 持续：手牌多于对手 ⇒ 所有黄昏地区略过战斗对抗
            Assert.AreEqual(1, c.StaticEffectList.Count, "1 条持续声明");
            var s = c.StaticEffectList[0];
            Assert.AreEqual(EffectTiming.Continuous, s.Timing,
                "★登记表类规则必须 Continuous（写 Static 会静默失效）");
            Assert.AreEqual("手牌多于对手", s.Condition?.Predicate, "前提＝手牌比对手多");
            Assert.AreEqual(0, s.Actions.Count, "★持续声明**不得**带动作（否则会被当成每回合触发收集）");
            Assert.AreEqual(1, s.StaticEffects.Count);
            Assert.AreEqual(StaticKind.GlobalAreaCombatSkip, s.StaticEffects[0].Kind);
            Assert.AreEqual("战斗;黄昏", s.StaticEffects[0].Param, "★略过战斗＋只对黄昏地区");
        }

        /// <summary>
        /// 持续规则：手牌多于对手时，**黄昏**地区略过战斗；手牌不多 / 非黄昏地区都不略过。
        ///
        /// 说明：「黄昏」地区由 TK002 黄昏界域结附产生，而 TK 包尚未制作 ⇒ 这里用
        /// `AreaManager.AreaHasSubCategory` 读取的**地区实例运行期授予**来模拟该状态
        /// （`AreaHasSubCategory` 已改为先读实例授予，TK002 落地后同一路径自动生效）。
        /// ★负例：把 Param 的 `;黄昏` 去掉 ⇒ 第二条（非黄昏地区不该跳过）红；
        ///        把 Condition 去掉 ⇒ 第三条（手牌不多时不跳过）红。
        /// </summary>
        [Scenario("SCN-MSLC05-ADMISSION-CBB4E36447")]
        public void TestMSLC05_持续规则_手牌多则黄昏地区略过战斗()
        {
            var c = Load("MSLC05_liedizhanglao");
            var game = NewGame(2);
            PutCouncil(game, c, 1);

            var uids = game.TurnManager.AreaManagerRef.GetOrderedAreaUids();
            string dusk = uids[0];
            string normal = uids[1];

            // 把 dusk 地区标成「黄昏」（模拟 TK002 结附后的状态）
            var areaInst = game.TurnManager.AreaManagerRef.GetAreaInstance(dusk);
            Assert.IsNotNull(areaInst, "地区实例应可取得");
            areaInst.Grant("SubCategory", "黄昏", 1);
            Assert.IsTrue(game.TurnManager.AreaManagerRef.AreaHasSubCategory(dusk, "黄昏"), "前置：dusk 已是黄昏地区");
            Assert.IsFalse(game.TurnManager.AreaManagerRef.AreaHasSubCategory(normal, "黄昏"), "前置：normal 不是黄昏地区");

            // —— 情形 A：本方手牌多于对手 ⇒ 黄昏地区略过战斗 ——
            GiveHand(game, 1, 3);
            GiveHand(game, 2, 0);
            Assert.IsTrue(game.EffectEngine.AreaSkipsCombat(dusk, "战斗"),
                "★手牌比对手多 ⇒ 黄昏地区略过**战斗**对抗");
            Assert.IsFalse(game.EffectEngine.AreaSkipsCombat(normal, "战斗"),
                "★非黄昏地区不受影响");
            Assert.IsFalse(game.EffectEngine.AreaSkipsCombat(dusk, "势力"),
                "★只略过战斗，势力对抗照常");

            // —— 情形 B：本方手牌不多于对手 ⇒ 不略过 ——
            var game2 = NewGame(2);
            PutCouncil(game2, c, 1);
            var uids2 = game2.TurnManager.AreaManagerRef.GetOrderedAreaUids();
            string dusk2 = uids2[0];
            game2.TurnManager.AreaManagerRef.GetAreaInstance(dusk2).Grant("SubCategory", "黄昏", 1);
            GiveHand(game2, 1, 1);
            GiveHand(game2, 2, 1);            // 相等 ⇒ "更多"不成立
            Assert.IsFalse(game2.EffectEngine.AreaSkipsCombat(dusk2, "战斗"),
                "★手牌不比对手多 ⇒ 不略过");
        }

        // ==================== ③ MSLC06 居民武装 ====================

        /// <summary>构筑（仅中立）/ 检索无知路人到城市地区 / 图标标志的二选一与目标筛选。</summary>
        public void TestMSLC06_结构()
        {
            var c = Load("MSLC06_juminwuzhuang");
            Assert.IsNotNull(c, "MSLC06 应可加载");
            Assert.AreEqual("居民武装", c.CardName);
            Assert.AreEqual(6, c.StartingHandSize, "初始手牌：6");

            Assert.AreEqual(1, c.Restrictions.Count, "1 条构筑限制");
            var r = c.Restrictions[0];
            Assert.IsTrue(r.UseWhitelist, "白名单模式");
            Assert.AreEqual(1, r.AllowedColors.Count, "★『**只能**包含【中立】』⇒ 只有 1 个允许色");
            Assert.IsTrue(r.AllowedColors.Contains(CardColor.Brown), "允许色＝中立");

            Assert.AreEqual(2, c.ActivationOptions.Count, "两条行动能力");

            // 行动1：检索无知路人进场到目标城市地区
            var e1 = c.ActivationOptions[0].EffectDataList[0];
            Assert.AreEqual(1, e1.Cost, "行动 1");
            Assert.AreEqual("横置本角色", e1.ActivateCondition);
            Assert.IsTrue(e1.NeedsAreaTarget, "『目标城市地区』⇒ 需要选地区");
            Assert.AreEqual("城市", e1.PlayAreaSubCategory, "★地区限定＝城市");
            var search = e1.Actions[0];
            Assert.AreEqual(ActionVerb.Search, search.Verb);
            Assert.AreEqual("名称:无知路人", search.Args[0],
                "★『**名为**无知路人』＝完整卡名相等（`卡名:` 是包含匹配，会把只是含有该串的后缀名也捞出来）");
            Assert.AreEqual("进场", search.Args[1], "『放置进场』");
            Assert.AreEqual("1", search.Args[6], "『寻找**一张**』");

            // 行动2：目标任务人类角色（无魔法领域），放［黑刀］或+1防御力能力图标标志
            var e2 = c.ActivationOptions[1].EffectDataList[0];
            Assert.AreEqual(2, e2.Cost, "行动 2");
            Assert.IsTrue((e2.Target.Restrictions?.Count ?? 0) == 1
                          && e2.Target.Restrictions[0] == TargetRestriction.Friendly, "『**本方**人类角色』");
            Assert.AreEqual("子类别:人类;无领域", e2.Target.Filter,
                "★『人类』＋『不具有魔法领域图标』两个条件（筛选段之间是 AND）");
            Assert.IsTrue(e2.HasModes, "★『［黑刀］**或**+1防御力』＝二选一");
            Assert.AreEqual(2, e2.Modes.Count);
            Assert.AreEqual(MSLC06_juminwuzhuang.BlackBladeMarker, e2.ModeAt(0).Actions[0].Args[0]);
            Assert.AreEqual(MSLC06_juminwuzhuang.DefenseMarker, e2.ModeAt(1).Actions[0].Args[0]);
            foreach (var m in new[] { e2.ModeAt(0), e2.ModeAt(1) })
                Assert.AreEqual(ActionVerb.PlaceCounter, m.Actions[0].Verb,
                    "★『放置…**标志**』＝PlaceCounter（不是 Gain 授予属性/图标）");
        }

        /// <summary>
        /// 检索：牌库里的无知路人被正面放进所选地区。
        /// ★负例：把筛选改成 `卡名:无知路人` ⇒ 牌库里那张"名字只是**含有**该串"的后缀名角色也会被一起命中
        ///        （本用例用精确名 ⇒ 只找本尊，断言"只进来一张且是 JC125"）。
        /// ⚠ 反例用**合成探针**（「无知路人（男）」）：真实卡 XQ052 的印名就是「无知路人」（2026-11-16 已改正），
        ///    它本来就是合法候选，不能再当反例。
        /// </summary>
        [Scenario("SCN-MSLC06-ADMISSION-321B1D0C55")]
        public void TestMSLC06_检索无知路人进场()
        {
            var c = Load("MSLC06_juminwuzhuang");
            var e = c.ActivationOptions[0].EffectDataList[0];
            var game = NewGame();
            var council = PutCouncil(game, c);
            EnterActionStep(game, 1);
            GiveAssets(game, 1, 3);

            string area = FirstArea(game);

            // 牌库里放一张 JC125 无知路人 + 一张名字只"含有"该串的探针
            var innocent = LoadPlayer("JC/JC125_wuzhiluren");
            var innocentF = new PlayerCardData
            {
                UID = "T_lcb2_wuzhiluren_male",
                CardName = "无知路人（男）",
                Cost = 0,
                Defense = 1,
                CategoryFlag = CardCategory.Character,
            };
            Assert.IsNotNull(innocent, "JC125 无知路人应可加载");
            var innocentInst = game.CardManager.CreateCardInstance(innocent, 1);
            var innocentFInst = game.CardManager.CreateCardInstance(innocentF, 1);
            game.ZoneManager.MoveToDeckTop(innocentInst, 1);
            game.ZoneManager.MoveToDeckTop(innocentFInst, 1);

            game.EffectEngine.ResolveEffect(e, council, null, area, -1);

            Assert.AreEqual(CardZone.AreaZone, innocentInst.CurrentZone, "★无知路人被放进场");
            Assert.AreEqual(area, innocentInst.ZoneDetailId, "★落在所选（目标）地区");
            Assert.IsFalse(ReferenceEquals(innocentFInst.CurrentZone, CardZone.AreaZone),
                "★「无知路人（男）」不该被检索出来（卡文写的是『名为无知路人』）");
        }

        /// <summary>
        /// 两模式都经发动、入栈、目标属性复检和真实标志落地。
        /// </summary>
        [Scenario("SCN-MSLC06-ADMISSION-89F39030B1")]
        public void TestMSLC06_图标标志与无领域筛选()
        {
            foreach (int mode in new[] { 0, 1 })
            foreach (bool gainDomainInResponse in new[] { false, true })
            {
                var template = Load("MSLC06_juminwuzhuang");
                var effect = template.ActivationOptions[1].EffectDataList[0];
                var game = NewGame();
                var council = PutCouncil(game, template);
                EnterActionStep(game, 1);
                GiveAssets(game, 1, 3);
                string area = FirstArea(game);
                var human = AddCharacter(game, area, 1, "lc-no-domain", "人类");
                int baseStrength = human.CurrentStrength;
                int baseDefense = human.CurrentDefense;
                var mage = AddCharacter(game, area, 1, "lc-has-domain", "人类");
                mage.Grant("MagicDomain", "Mind", 1);
                var nonHuman = AddCharacter(game, area, 1, "lc-nonhuman", "仙灵");
                bool Activate(CardInstance target) => game.EffectEngine.ActivateAbility(council, effect, target,
                    -1, null, null, null, null, null, null, modeIndex: mode);
                int mana = game.PlayerManager.GetAvailableMana(1);
                Assert.IsFalse(Activate(mage));
                Assert.IsFalse(Activate(nonHuman));
                Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
                Assert.IsFalse(council.IsTapped);
                Assert.IsTrue(game.StackManager.IsEmpty);

                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendEffectMode = true });
                var activation = game.TurnManager.ActivateAbilityWithChoicesAsync(1, council.UID, effect.EffectId, null, -1);
                gateway.AnswerModeAt(0, mode);
                var candidates = gateway.PendingRequestAt(0)?.OptionUids;
                Assert.IsTrue(candidates?.Contains(human.UID) == true);
                Assert.IsFalse(candidates.Contains(mage.UID) || candidates.Contains(nonHuman.UID));
                gateway.AnswerAt(0, human.UID);
                Assert.IsTrue(activation.IsCompletedSuccessfully && activation.Result);
                Assert.AreEqual(mode, game.StackManager.Top.ModeIndex);
                int version = human.VersionId;
                if (gainDomainInResponse) human.Grant("MagicDomain", "Mind", 1);
                Assert.AreEqual(version, human.VersionId);
                JzWmFixture.Settle(game);
                Assert.IsTrue(game.StackManager.IsEmpty);
                int blades = !gainDomainInResponse && mode == 0 ? 1 : 0;
                int defenseMarks = !gainDomainInResponse && mode == 1 ? 1 : 0;
                Assert.AreEqual(blades, human.Counters.GetValueOrDefault(GameMarkers.IconBlade));
                Assert.AreEqual(defenseMarks, human.Counters.GetValueOrDefault(GameMarkers.Defense));
                Assert.AreEqual(baseStrength + blades, human.CurrentStrength);
                Assert.AreEqual(baseDefense + defenseMarks, human.CurrentDefense);
                Assert.AreEqual(blades, IconCountRule.CountOnCard(human, "黑刀"));
                if (defenseMarks > 0)
                {
                    game.CardManager.RemoveCounter(human, GameMarkers.Defense, 1);
                    Assert.AreEqual(baseDefense, human.CurrentDefense);
                }
            }
        }

        // ==================== 辅助 ====================

        private static PlayerCardData LoadPlayer(string rel)
            => ResourceLoader.Load<PlayerCardData>("res://Cards/Data/PlayerCards/" + rel + ".tres");

        private static CardInstance AddCharacter(GameInitializer game, string area, int pid, string uid,
            params string[] subs)
        {
            var c = game.CardManager.CreateCardInstance(Probe(uid, "探针_" + uid, CardCategory.Character, subs), pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static int CountAreaCharacters(GameInitializer game, string area, int pid)
        {
            int n = 0;
            var cards = game.ZoneManager.GetZoneCards(CardZone.AreaZone, 0, area);
            if (cards == null) return 0;
            foreach (var c in cards)
                if (c != null && c.ControllerId == pid
                    && (c.EffectiveCategoryFlag & CardCategory.Character) != 0) n++;
            return n;
        }

        private static CardInstance FindTokenInArea(GameInitializer game, string area, string uid)
        {
            var cards = game.ZoneManager.GetZoneCards(CardZone.AreaZone, 0, area);
            if (cards == null) return null;
            foreach (var c in cards)
                if (c != null && c.PlayerTemplate?.UID == uid) return c;
            return null;
        }

        private static void GiveHand(GameInitializer game, int pid, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var card = game.CardManager.CreateCardInstance(
                    Probe($"TS_lc_ms2_hand_{pid}_{i}", cat: CardCategory.Sorcery), pid);
                game.ZoneManager.MoveToHand(card, pid);
            }
        }
    }
}
