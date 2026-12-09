using System.Collections.Generic;
using Godot;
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
    /// 【隐秘对抗 + 隐秘能力值 + 跨动作取值】用户 2026-10-31 口径的落地验证。
    ///
    /// 覆盖四类：
    ///  ① **隐秘/暴露标志**：互斥等量抵消、手牌上限 ±1（下限 0）；
    ///  ② **隐秘能力值**：`Score` 口径（印刷费用＋隐秘值）、卡库数据与卡文一致（防回填腐化）；
    ///  ③ **隐秘对抗四步**：牌库顶置入手牌（不算抓牌）、经①后无手牌则不发生、平手不放标志、
    ///     胜者二选一、展示牌回牌库底；
    ///  ④ **跨动作取值**：`上一条动作数量` / `上一条动作卡:印刷费用`；
    ///  ⑤ **【隐秘】条件关键词**：秘社无标志时不生效、有标志时生效（PrereqKind.CouncilMark）。
    ///
    /// 命名含卡号/机制名，便于台账机械对账（《测试规范》§五）。
    /// </summary>
    public class SecretDuelTests : TestRunner
    {
        private const string CouncilDir = "res://Cards/Data/CouncilCards/JC/";

        private static CouncilCardData LoadCouncil(string file)
            => ResourceLoader.Load<CouncilCardData>(CouncilDir + file + ".tres");

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261031 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static PlayerCardData Probe(string uid, int cost = 1, int secret = 0,
            CardCategory cat = CardCategory.Character, CardColor color = CardColor.Brown,
            int secretCond = 0, string secretCondExpr = null)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost, CategoryFlag = cat,
                Strength = 0, Defense = 1, SecretValue = secret,
                Colors = new Godot.Collections.Array<CardColor> { color },
                SecretValueConditional = secretCond, SecretValueCondition = secretCondExpr ?? "",
            };
            t._effectsInjected = true;
            return t;
        }

        /// <summary>给双方各放一张秘社（隐秘/暴露只存在于秘社卡上）。
        /// ⚠ `StartMatch` 会按卡组自带秘社先放一张 ⇒ 必须先 `ClearCouncilZone` 再放，
        /// 否则 `CouncilMarks.GetCouncil` 取到的是**原来那张**，断言会打在另一张实例上（假失败/假绿）。</summary>
        private static (CardInstance P1, CardInstance P2) PutCouncils(GameInitializer game)
        {
            for (int pid = 1; pid <= 2; pid++) game.ZoneManager.ClearCouncilZone(pid);
            var c1 = game.CardManager.CreateCardInstance(LoadCouncil("MSJC015_yinshi"), 1);
            game.ZoneManager.MoveToCouncil(c1, 1);
            var c2 = game.CardManager.CreateCardInstance(LoadCouncil("MSJC015_yinshi"), 2);
            game.ZoneManager.MoveToCouncil(c2, 2);
            return (c1, c2);
        }

        /// <summary>清空双方手牌与牌库，让"步骤①取牌库顶"的输入完全可控。</summary>
        private static void ClearHandsAndDecks(GameInitializer game)
        {
            for (int pid = 1; pid <= 2; pid++)
            {
                foreach (var c in new List<CardInstance>(game.CardManager.GetHandCardsByOwner(pid)))
                    game.ZoneManager.MoveToGraveyard(c, pid);
                foreach (var c in new List<CardInstance>(game.TurnManager.GetDeckOf(pid)))
                {
                    game.TurnManager.RemoveCardFromDeckOf(pid, c);
                    game.ZoneManager.MoveToGraveyard(c, pid);
                }
            }
        }

        /// <summary>把一张牌放到某人牌库顶（索引 0）。必须走 `MoveToDeckTop`——直接往列表里 Insert
        /// 不会更新 `CurrentZone`，后续"牌库顶→手牌"会被区域校验挡住（表现为步骤①什么都没发生）。</summary>
        private static CardInstance PutOnDeckTop(GameInitializer game, string uid, int pid, int cost, int secret = 0)
        {
            var c = game.CardManager.CreateCardInstance(Probe(uid, cost, secret), pid);
            game.ZoneManager.MoveToDeckTop(c, pid, toTop: true);
            return c;
        }

        private static CardInstance PutInHand(GameInitializer game, string uid, int pid, int cost, int secret = 0)
        {
            var c = game.CardManager.CreateCardInstance(Probe(uid, cost, secret), pid);
            game.ZoneManager.MoveToHand(c, pid);
            return c;
        }

        /// <summary>放一张指定派系的牌到牌库顶（展示加成按派系筛选时用）。</summary>
        private static CardInstance PutColoredOnDeckTop(GameInitializer game, string uid, int pid,
            int cost, CardColor color, int secret = 0)
        {
            var c = game.CardManager.CreateCardInstance(Probe(uid, cost, secret, color: color), pid);
            game.ZoneManager.MoveToDeckTop(c, pid, toTop: true);
            return c;
        }

        private static EffectData DuelEffect()
            => new EffectData
            {
                EffectId = "T_SecretDuel",
                Timing = EffectTiming.OnSorceryCast,
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.SecretDuel },
                },
                Duration = "瞬时",
            };

        /// <summary>带**展示加成**参数的隐秘对抗（`加成|归属|筛选|数值`）。</summary>
        private static EffectData DuelEffectWith(params string[] args)
        {
            var act = new EffectAction { Verb = ActionVerb.SecretDuel };
            foreach (var a in args) act.Args.Add(a);
            return new EffectData
            {
                EffectId = "T_SecretDuelWithBonus",
                Timing = EffectTiming.OnSorceryCast,
                Actions = new Array<EffectAction> { act },
                Duration = "瞬时",
            };
        }

        private static int CouncilsMark(GameInitializer game, int pid, string mark)
            => CouncilMarks.CountFor(game.ZoneManager, pid, mark);

        [Scenario("SCN-CQ034-DUEL-BONUS-EXPIRES-WHEN-DUEL-SKIPPED")]
        public void TestCQ034_隐秘对抗未计分时加成随该次对抗流失()
        {
            foreach (string failure in new[] { "无手牌", "取消或超时", "无效展示牌" })
            {
                var game = NewGame();
                PutCouncils(game);
                ClearHandsAndDecks(game);
                var sourceTemplate = JzWmFixture.Load("CQ", "CQ034_lingnenghaitunjisen");
                var source = game.CardManager.CreateCardInstance(sourceTemplate, 1);
                var duel = BtFixture.Effect(source, "CQ034_3_SecretDuelWithBonus2");
                var shown1 = PutInHand(game, "T_CQ034_shown_1", 1, cost: 1);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                if (failure != "无手牌")
                {
                    PutOnDeckTop(game, "T_CQ034_own_extra", 1, cost: 1);
                    PutInHand(game, "T_CQ034_cancel_2", 2, cost: 2);
                }

                var interruptedDuel = game.EffectEngine.ResolveEffectAsync(duel, source, null);
                if (failure != "无手牌")
                {
                    Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, gateway.PendingRequestAt(0)?.RequestKind);
                    if (failure == "取消或超时") gateway.CancelAt(0);
                    else gateway.AnswerAt(0, "T_CQ034_not_in_hand");
                }
                Assert.IsTrue(interruptedDuel.IsCompleted, failure);
                interruptedDuel.GetAwaiter().GetResult();
                Assert.AreEqual(0, CouncilsMark(game, 1, CouncilMarks.Secret), failure);
                Assert.AreEqual(0, CouncilsMark(game, 2, CouncilMarks.Secret), failure);

                if (failure == "无手牌") PutInHand(game, "T_CQ034_retry_2", 2, cost: 2);
                var laterDuel = game.EffectEngine.ResolveEffectAsync(DuelEffect(), source, null);
                if (gateway.PendingRequestAt(0)?.RequestKind == ChoiceRequest.Kind.SelectHandCard)
                    gateway.AnswerAt(0, shown1.UID);
                Assert.AreEqual(2, gateway.PendingRequestAt(0)?.PlayerId, "后一场应由 2 点对 1 点的 P2 获胜");
                gateway.AnswerAt(0, SecretDuelRule.OwnSecretOption);
                Assert.IsTrue(laterDuel.IsCompleted, failure);
                laterDuel.GetAwaiter().GetResult();
                Assert.AreEqual(0, CouncilsMark(game, 1, CouncilMarks.Secret), failure);
                Assert.AreEqual(1, CouncilsMark(game, 2, CouncilMarks.Secret), failure);
            }
        }

        // ==================== ① 秘社隐秘/暴露标志 ====================

        /// <summary>隐秘与暴露**同一秘社不能共存**：放 1 隐秘抵掉 1 暴露（等量抵消）。</summary>
        public void TestCouncilMarks_隐秘与暴露等量抵消()
        {
            var game = NewGame();
            var (p1, _) = PutCouncils(game);

            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 2);
            Assert.AreEqual(2, CouncilMarks.CountOn(p1, CouncilMarks.Exposed), "前置：先有 2 个暴露");

            int net = CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.AreEqual(0, net, "净放置应为 0（被 1 个暴露全额抵消）");
            Assert.AreEqual(1, CouncilMarks.CountOn(p1, CouncilMarks.Exposed), "暴露应剩 1 个");
            Assert.AreEqual(0, CouncilMarks.CountOn(p1, CouncilMarks.Secret), "**不得出现隐秘与暴露并存**");

            net = CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 3);
            Assert.AreEqual(2, net, "再放 3 个：抵掉最后 1 个暴露，净 +2");
            Assert.AreEqual(0, CouncilMarks.CountOn(p1, CouncilMarks.Exposed), "暴露应清零");
            Assert.AreEqual(2, CouncilMarks.CountOn(p1, CouncilMarks.Secret), "隐秘应为 2");
        }

        /// <summary>手牌上限：每隐秘 +1、每暴露 −1，**下限 0**。</summary>
        public void TestHandLimit_隐秘加暴露减且最低为零()
        {
            var game = NewGame();
            PutCouncils(game);
            var tm = game.TurnManager;
            int baseLimit = tm.HandLimit;

            Assert.AreEqual(baseLimit, tm.GetHandLimit(1), "无标志 ⇒ 等于基础上限");

            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 2);
            Assert.AreEqual(baseLimit + 2, tm.GetHandLimit(1), "2 个隐秘 ⇒ +2");
            Assert.AreEqual(baseLimit, tm.GetHandLimit(2), "**只影响本方**（P2 不变）");

            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 1);
            // 1 暴露先抵掉 1 隐秘 ⇒ 剩 1 隐秘、0 暴露
            Assert.AreEqual(baseLimit + 1, tm.GetHandLimit(1), "抵消后 1 隐秘 ⇒ +1");

            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 30);
            Assert.AreEqual(0, tm.GetHandLimit(1), "**上限下限为 0**（不能负）");
        }

        // ==================== ② 隐秘能力值 ====================

        /// <summary>比较点数 = **印刷费用** + 隐秘能力值（不是能力值、不是当前费用）。</summary>
        public void TestSecretValue_点数等于印刷费用加隐秘值()
        {
            var game = NewGame();
            var a = game.CardManager.CreateCardInstance(Probe("T_sv_a", cost: 3, secret: 4), 1);
            var b = game.CardManager.CreateCardInstance(Probe("T_sv_b", cost: 5), 1);
            Assert.AreEqual(7, SecretDuelRule.Score(a), "3 费 + 隐秘 4 ⇒ 7");
            Assert.AreEqual(5, SecretDuelRule.Score(b), "5 费无隐秘 ⇒ 5");
            Assert.AreEqual(1, SecretDuelRule.WinnerOf(7, 5), "7 > 5 ⇒ 1 号位胜");
            Assert.AreEqual(2, SecretDuelRule.WinnerOf(5, 7), "5 < 7 ⇒ 2 号位胜");
            Assert.AreEqual(-1, SecretDuelRule.WinnerOf(5, 5), "**相等 ⇒ 无人获胜**（不用先手破平）");
        }

        /// <summary>
        /// 卡库数据门禁：卡文「隐秘：+N」（**无条件**形态）必须回填 `SecretValue = N`。
        /// 防的是"回填脚本跑漏/新增卡忘记回填"⇒ 隐秘对抗点数静默算低。
        /// </summary>
        public void TestSecretValue_卡库回填与卡文一致()
        {
            var problems = new List<string>();
            int checkedCards = 0;
            foreach (var pack in System.IO.Directory.GetDirectories(ProjectSettings.GlobalizePath("res://Cards/Data/PlayerCards")))
            {
                foreach (var file in System.IO.Directory.GetFiles(pack, "*.tres"))
                {
                    string text = System.IO.File.ReadAllText(file);
                    var m = System.Text.RegularExpressions.Regex.Match(text, @"隐秘\s*[:：]\s*([^+＋\-−，,]{0,40}?)\s*[+＋]\s*(\d+)");
                    if (!m.Success) continue;   // 有条件形态（数字前有逗号）不在此判据内
                    int expect = int.Parse(m.Groups[2].Value);
                    var data = ResourceLoader.Load<PlayerCardData>("res://" + System.IO.Path.GetRelativePath(
                        ProjectSettings.GlobalizePath("res://"), file).Replace('\\', '/'));
                    if (data == null) { problems.Add(System.IO.Path.GetFileName(file) + "：加载失败"); continue; }
                    checkedCards++;
                    if (data.SecretValue != expect)
                        problems.Add($"{data.UID}：卡文隐秘 +{expect}，字段为 {data.SecretValue}");
                }
            }
            Assert.IsTrue(checkedCards >= 30, $"应扫到 ≥30 张带隐秘值卡（实扫 {checkedCards}）——太少说明正则或路径错了");
            Assert.IsTrue(problems.Count == 0, "隐秘能力值回填与卡文不一致：" + string.Join(" / ", problems));
        }

        // ==================== ③ 隐秘对抗四步 ====================

        /// <summary>步骤①：双方各把牌库顶一张置入手牌，随后（奖励完）回牌库底。
        /// 观测口径＝**牌库顺序翻转**（[顶,底] → [底,顶]）——这同时证明"顶张确实被取进过手牌"，
        /// 因为若步骤①没跑，顺序不会变。</summary>
        public void TestSecretDuel_步骤1双方牌库顶置入手牌()
        {
            var game = NewGame();
            PutCouncils(game);
            ClearHandsAndDecks(game);
            var under1 = PutOnDeckTop(game, "T_sd_top1_low", 1, cost: 1);
            var top1 = PutOnDeckTop(game, "T_sd_top1", 1, cost: 2);
            var under2 = PutOnDeckTop(game, "T_sd_top2_low", 2, cost: 1);
            var top2 = PutOnDeckTop(game, "T_sd_top2", 2, cost: 1);

            game.EffectEngine.ResolveEffect(DuelEffect(), top1, null);

            var deck1 = game.TurnManager.GetDeckOf(1);
            var deck2 = game.TurnManager.GetDeckOf(2);
            Assert.IsTrue(ReferenceEquals(under1, deck1[0]) && ReferenceEquals(top1, deck1[1]),
                "P1：牌库顶那张被取进手牌后又回到底（顺序翻转）");
            Assert.IsTrue(ReferenceEquals(under2, deck2[0]) && ReferenceEquals(top2, deck2[1]),
                "**P2 的牌库顶同样被取走**（双方各一张，不是只有发动方）");
            Assert.AreEqual(0, game.TurnManager.GetHandOf(1).Count, "P1 手牌已清空（展示牌回底）");
            Assert.AreEqual(0, game.TurnManager.GetHandOf(2).Count, "P2 手牌已清空（展示牌回底）");
        }

        /// <summary>
        /// 步骤②的"不发生"：**经过步骤①后**至少一方仍完全无手牌 ⇒ 整场对抗跳过、不结算。
        /// 本例：P1 牌库与手牌都空；P2 牌库有一张 5 费牌（步骤①会给它 +1 手牌）。
        /// 判别力：若少了这道守卫，实现会拿 P1 的空展示牌当 0 点、P2 的 5 点获胜 ⇒ P2 秘社被放【暴露】。
        /// </summary>
        public void TestSecretDuel_经步骤1后无手牌则不结算()
        {
            var game = NewGame();
            PutCouncils(game);
            ClearHandsAndDecks(game);
            var src = game.CardManager.CreateCardInstance(Probe("T_sd_src_empty", cost: 1), 1);
            game.ZoneManager.MoveToGraveyard(src, 1);            // 来源卡不在手/牌库，避免污染输入
            PutOnDeckTop(game, "T_sd_p2_only", 2, cost: 5);

            game.EffectEngine.ResolveEffect(DuelEffect(), src, null);

            Assert.AreEqual(1, game.TurnManager.GetHandOf(2).Count, "步骤①照常给 P2 置入一张（它不是抓牌，也不因 P1 无牌而跳过）");
            Assert.AreEqual(0, CouncilsMark(game, 1, CouncilMarks.Secret), "P1 无手牌 ⇒ 对抗不发生，不放【隐秘】");
            Assert.AreEqual(0, CouncilsMark(game, 2, CouncilMarks.Exposed), "也不放【暴露】");
            Assert.AreEqual(0, CouncilsMark(game, 1, CouncilMarks.Exposed), "P1 秘社不得被放【暴露】");
            Assert.AreEqual(CardZone.Hand, game.TurnManager.GetHandOf(2)[0].CurrentZone, "P2 那张仍留在手牌（未参与对抗）");
        }

        /// <summary>
        /// **牌库空但有手牌** ⇒ 照常参与（只有"经①后仍无手牌"才跳过）。
        /// </summary>
        public void TestSecretDuel_牌库空但有手牌照常参与()
        {
            var game = NewGame();
            PutCouncils(game);
            ClearHandsAndDecks(game);
            // P1 只有手牌（牌库空）：src 同时是它的展示牌，费用 9 ⇒ P1 胜
            var src = PutInHand(game, "T_sd_src2", 1, cost: 9);
            PutInHand(game, "T_sd_h2", 2, cost: 1);

            game.EffectEngine.ResolveEffect(DuelEffect(), src, null);

            Assert.AreEqual(1, CouncilsMark(game, 1, CouncilMarks.Secret), "P1 手牌仍 ≥1 ⇒ 照常结算并获胜");
        }

        /// <summary>平手：无人获胜 ⇒ **不放任何标志**。
        /// ⚠ 必须同时断言"对抗确实跑过"，否则"对抗根本没发生"也会让 0 标志的断言变绿（假绿）：
        /// 做法＝每家牌库放 2 张，步骤①取顶张进手、奖励后回**牌库底** ⇒ 牌库顺序被翻转（[A,B] → [B,A]）。</summary>
        public void TestSecretDuel_平手不放标志()
        {
            var game = NewGame();
            PutCouncils(game);
            ClearHandsAndDecks(game);
            var under1 = PutOnDeckTop(game, "T_sd_tie1_low", 1, cost: 1);
            var top1 = PutOnDeckTop(game, "T_sd_tie1_top", 1, cost: 3);     // 二者同为 3 费 ⇒ 平手
            var under2 = PutOnDeckTop(game, "T_sd_tie2_low", 2, cost: 1);
            var top2 = PutOnDeckTop(game, "T_sd_tie2_top", 2, cost: 3);

            game.EffectEngine.ResolveEffect(DuelEffect(), top1, null);

            Assert.AreEqual(0, CouncilsMark(game, 1, CouncilMarks.Secret), "平手 ⇒ P1 无隐秘");
            Assert.AreEqual(0, CouncilsMark(game, 2, CouncilMarks.Exposed), "平手 ⇒ P2 无暴露");
            Assert.AreEqual(0, CouncilsMark(game, 1, CouncilMarks.Exposed), "平手 ⇒ P1 无暴露");
            // 前置：对抗**确实发生过**（顶张被取走又回底 ⇒ 顺序翻转）
            var deck1 = game.TurnManager.GetDeckOf(1);
            var deck2 = game.TurnManager.GetDeckOf(2);
            Assert.IsTrue(ReferenceEquals(under1, deck1[0]) && ReferenceEquals(top1, deck1[1]),
                "P1 牌库顺序应翻转（顶张已回底）——否则说明对抗根本没跑，本用例的『无标志』是假绿");
            Assert.IsTrue(ReferenceEquals(under2, deck2[0]) && ReferenceEquals(top2, deck2[1]),
                "P2 牌库顺序应翻转（顶张已回底）");
        }

        /// <summary>胜者奖励：无 UI 兜底取第一项 ⇒ **己方秘社 +【隐秘】**（P2 秘社不受影响）。</summary>
        public void TestSecretDuel_胜者放隐秘到己方秘社()
        {
            var game = NewGame();
            PutCouncils(game);
            ClearHandsAndDecks(game);
            var src = PutOnDeckTop(game, "T_sd_w1", 1, cost: 6);
            PutOnDeckTop(game, "T_sd_w2", 2, cost: 1);

            game.EffectEngine.ResolveEffect(DuelEffect(), src, null);

            Assert.AreEqual(1, CouncilsMark(game, 1, CouncilMarks.Secret), "胜者 P1 己方秘社 +1 隐秘");
            Assert.AreEqual(0, CouncilsMark(game, 2, CouncilMarks.Exposed), "另一选项（对手 +暴露）不应同时发生");
        }

        /// <summary>胜利点数含**隐秘能力值**：1 费 + 隐秘 4 ＝ 5，胜过 3 费无隐秘。</summary>
        public void TestSecretDuel_隐秘能力值参与比较()
        {
            var game = NewGame();
            PutCouncils(game);
            ClearHandsAndDecks(game);
            var src = PutOnDeckTop(game, "T_sd_sv1", 1, cost: 1, secret: 4);
            PutOnDeckTop(game, "T_sd_sv2", 2, cost: 3);

            game.EffectEngine.ResolveEffect(DuelEffect(), src, null);

            Assert.AreEqual(1, CouncilsMark(game, 1, CouncilMarks.Secret),
                "1 费 + 隐秘 4 ⇒ 5 > 3 ⇒ P1 胜（若比错成'只比印刷费用'则 P2 胜）");
        }

        /// <summary>展示牌在奖励处理完后**回各自牌库底**（规则书 12.4）。用"两家各 2 张 ⇒ 顺序翻转"来证明
        /// 它确实经历了"手牌 → 牌库底"，而不是一直躺在牌库顶（那也会 `Contains` 为真，是假绿）。</summary>
        public void TestSecretDuel_展示牌回牌库底()
        {
            var game = NewGame();
            PutCouncils(game);
            ClearHandsAndDecks(game);
            var under1 = PutOnDeckTop(game, "T_sd_r1_low", 1, cost: 1);
            var src = PutOnDeckTop(game, "T_sd_r1", 1, cost: 5);
            var under2 = PutOnDeckTop(game, "T_sd_r2_low", 2, cost: 1);
            var other = PutOnDeckTop(game, "T_sd_r2", 2, cost: 1);

            game.EffectEngine.ResolveEffect(DuelEffect(), src, null);

            var deck1 = game.TurnManager.GetDeckOf(1);
            var deck2 = game.TurnManager.GetDeckOf(2);
            Assert.IsTrue(ReferenceEquals(under1, deck1[0]) && ReferenceEquals(src, deck1[1]),
                "P1 展示牌应回到**牌库底**（顺序翻转）");
            Assert.IsTrue(ReferenceEquals(under2, deck2[0]) && ReferenceEquals(other, deck2[1]),
                "P2 展示牌应回到**牌库底**（顺序翻转）");
            Assert.AreEqual(0, game.TurnManager.GetHandOf(1).Count, "P1 手牌清空（展示牌已回底）");
            Assert.AreEqual(0, game.TurnManager.GetHandOf(2).Count, "P2 手牌清空");
        }

        // ==================== ④ 跨动作取值 ====================

        /// <summary>`上一条动作数量`：第二条动作的 `$X` ＝ 第一条动作实际放置的数量。</summary>
        public void TestCrossActionValue_上一条动作数量()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var src = game.CardManager.CreateCardInstance(Probe("T_xa_cnt"), 1);
            game.ZoneManager.MoveToArea(src, area, 1);

            var e = new EffectData
            {
                EffectId = "T_CrossActionCount",
                Timing = EffectTiming.OnSorceryCast,
                ValueExpr = "上一条动作数量",
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "时间标志", "3", "自身" } },
                    new EffectAction { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "时间标志二号", "$X", "自身" } },
                },
                Duration = "瞬时",
            };
            game.EffectEngine.ResolveEffect(e, src, null);

            Assert.IsTrue(src.Counters.TryGetValue("时间标志", out int first), "前置：第一条动作放下时间标志");
            Assert.AreEqual(3, first, "时间标志应为 3");
            Assert.IsTrue(src.Counters.TryGetValue("时间标志二号", out int second),
                "**第二条动作应拿到 $X=3**（跨动作取值生效）；拿不到会是 0 或整条跳过");
            Assert.AreEqual(3, second, "第二条动作的 $X 应等于上一条动作的实际数量 3");
        }

        /// <summary>`上一条动作卡:印刷费用`（XQ050 口径）：X ＝ 上一条动作**消灭的那张卡**的印刷费用。</summary>
        public void TestCrossActionValue_上一条动作卡印刷费用()
        {
            var game = NewGame();
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var src = game.CardManager.CreateCardInstance(Probe("T_xa_cost"), 1);
            game.ZoneManager.MoveToArea(src, area, 1);
            var victim = game.CardManager.CreateCardInstance(Probe("T_xa_victim", cost: 4), 2);
            game.ZoneManager.MoveToArea(victim, area, 2);

            var e = new EffectData
            {
                EffectId = "T_CrossActionCardCost",
                Timing = EffectTiming.OnSorceryCast,
                ValueExpr = "上一条动作卡:印刷费用",
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Destroy },
                    new EffectAction { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "沙漏", "$X", "自身" } },
                },
                Duration = "瞬时",
            };
            game.EffectEngine.ResolveEffect(e, src, victim);

            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone, "前置：第一条动作已消灭目标");
            Assert.IsTrue(src.Counters.TryGetValue("沙漏", out int n), "第二条动作应执行");
            Assert.AreEqual(4, n, "**X 应等于被消灭那张卡的印刷费用 4**（XQ050「X 为你所牺牲的资产的印刷费用」同型）");
        }

        // ==================== ⑤ 【隐秘】条件关键词 ====================

        /// <summary>
        /// `PrereqKind.CouncilMark`：卡文前缀 `【隐秘】屏障` ＝ **只有本方秘社上有【隐秘】标志时**屏障才有效。
        /// 负例价值：若把条件写成恒真，第一条断言会红。
        /// </summary>
        public void TestCouncilMarkPrereq_无标志不生效有标志才生效()
        {
            var game = NewGame();
            PutCouncils(game);
            var area = game.AreaManager.GetOrderedAreaUids()[0];

            var tmpl = Probe("T_cm_barrier");
            var eff = new EffectData
            {
                EffectId = "T_CouncilMarkBarrier",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "【隐秘】屏障",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
            };
            eff.ContinuousGrants.Add(new EffectGrant { Kind = "Keyword", Value = "屏障", Amount = 1 });
            tmpl.EffectDataList.Add(eff);
            var card = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToArea(card, area, 1);

            Assert.IsFalse(card.HasKeyword("屏障"), "**秘社无【隐秘】⇒ 屏障不生效**");

            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsTrue(card.HasKeyword("屏障"), "秘社有 1 个【隐秘】⇒ 屏障生效（AddCounter 会触发前提重判）");

            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 1);
            Assert.IsFalse(card.HasKeyword("屏障"), "隐秘被暴露抵消后 ⇒ 屏障应重新失效");
        }

        /// <summary>`【暴露】` 同理：只认本方秘社的该标志，且不串到对手身上。</summary>
        public void TestCouncilMarkPrereq_暴露条件不受对手标志影响()
        {
            var game = NewGame();
            PutCouncils(game);
            var area = game.AreaManager.GetOrderedAreaUids()[0];

            var tmpl = Probe("T_cm_barrier_exposed");
            var eff = new EffectData
            {
                EffectId = "T_CouncilMarkExposedKeyword",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "【暴露】公开",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Exposed,
                    Amount = 1,
                },
            };
            eff.ContinuousGrants.Add(new EffectGrant { Kind = "Keyword", Value = "公开", Amount = 1 });
            tmpl.EffectDataList.Add(eff);
            var card = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToArea(card, area, 1);

            CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Exposed, 1);
            Assert.IsFalse(card.HasKeyword("公开"), "**对手秘社的【暴露】不该让本方卡生效**");

            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 1);
            Assert.IsTrue(card.HasKeyword("公开"), "本方秘社有【暴露】⇒ 生效");
        }

        // ==================== ⑥ 隐秘等级（8 张卡的条件式） ====================

        /// <summary>
        /// **隐秘等级 ＝ 隐秘标志数 − 暴露标志数**，用户 2026-10-31 口径：**可以是负数**。
        /// 负例价值：若把等级写成"只数隐秘"（忽略暴露），P1 被放 3 个暴露后仍是 2 而不是 −1，第二条断言会红。
        /// </summary>
        public void TestSecretLevel_等于隐秘减暴露且可负()
        {
            var game = NewGame();
            PutCouncils(game);

            Assert.AreEqual(0, CouncilMarks.SecretLevel(game.ZoneManager, 1), "无标志 ⇒ 0");

            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 2);
            Assert.AreEqual(2, CouncilMarks.SecretLevel(game.ZoneManager, 1), "2 隐秘 ⇒ 等级 2");

            // 再放 3 个暴露：先等量抵消 2 个隐秘，余 1 个暴露 ⇒ 等级 0 − 1 = −1
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 3);
            Assert.AreEqual(-1, CouncilMarks.SecretLevel(game.ZoneManager, 1),
                "**等级可为负**（2 隐秘被 3 暴露抵成 1 暴露 ⇒ −1）");
        }

        /// <summary>
        /// 「你的隐秘等级**高于**敌方玩家」是**严格高于**：相等、更低都不满足（8 张卡共用该判定）。
        /// 负例价值：若实现写成 `>=`，第二条"相等 ⇒ 不满足"会红。
        /// </summary>
        public void TestSecretLevelHigher_相等或更低都不满足()
        {
            var game = NewGame();
            PutCouncils(game);
            var zm = game.ZoneManager;

            Assert.IsFalse(CouncilMarks.SecretLevelHigher(zm, 1), "双方都是 0 ⇒ 不高于");

            CouncilMarks.Add(zm, game.CardManager, 1, CouncilMarks.Secret, 1);
            CouncilMarks.Add(zm, game.CardManager, 2, CouncilMarks.Secret, 1);
            Assert.IsFalse(CouncilMarks.SecretLevelHigher(zm, 1), "**相等 ⇒ 不满足**（卡文写的是「高于」）");

            CouncilMarks.Add(zm, game.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsTrue(CouncilMarks.SecretLevelHigher(zm, 1), "P1 等级 2 > P2 等级 1 ⇒ 满足");
            Assert.IsFalse(CouncilMarks.SecretLevelHigher(zm, 2), "反向不满足（不是「双方都算」）");
        }

        /// <summary>`EvaluateCondition("隐秘等级高于对手", …)` 是 8 张卡的实际判定入口（CQ002/CQ033/XG040 等）。</summary>
        public void TestSecretLevelHigher_条件谓词接线()
        {
            var game = NewGame();
            PutCouncils(game);
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var src = game.CardManager.CreateCardInstance(Probe("T_sl_pred"), 1);
            game.ZoneManager.MoveToArea(src, area, 1);

            Assert.IsFalse(game.EffectEngine.EvaluateCondition("隐秘等级高于对手", src, null),
                "无标志 ⇒ 谓词不满足");

            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsTrue(game.EffectEngine.EvaluateCondition("隐秘等级高于对手", src, null),
                "本方 1 隐秘、对手 0 ⇒ 满足");
        }

        // ==================== ⑦ 展示加成：本次型（动作参数） ====================

        /// <summary>筛选器新增 `派系:`（卡文 `【红】`/`【黑】`）——展示加成按派系筛牌的基础。</summary>
        public void TestDeckSearchFilter_派系筛选()
        {
            var game = NewGame();
            var red = game.CardManager.CreateCardInstance(Probe("T_df_red", color: CardColor.Red), 1);
            var black = game.CardManager.CreateCardInstance(Probe("T_df_black", color: CardColor.Black), 1);

            Assert.IsTrue(DeckSearchFilter.Matches("派系:红", red), "红牌应命中 派系:红");
            Assert.IsFalse(DeckSearchFilter.Matches("派系:红", black), "黑牌不应命中 派系:红");
            Assert.IsTrue(DeckSearchFilter.Matches("颜色:黑", black), "别名 `颜色:` 同样可用");
            Assert.IsFalse(DeckSearchFilter.Matches("派系:彩虹", red), "**未登记派系名 ⇒ 不通过**（fail-closed，不静默全匹配）");
        }

        /// <summary>
        /// 「本次隐秘对抗中你所展示的【红】牌获得 +3」（BH024 型，15 张）：
        /// 加成只加在**筛选命中的那张展示牌**上，且只对**本次**对抗生效。
        /// 判别力：1+3=4 > 3 ⇒ P1 胜；去掉加成则 1 &lt; 3 ⇒ P2 胜（下面的对照组就是负例）。
        /// </summary>
        public void TestSecretDuelBonus_本次型按派系筛选加分()
        {
            var game = NewGame();
            PutCouncils(game);
            ClearHandsAndDecks(game);
            var src = PutColoredOnDeckTop(game, "T_sb_red", 1, cost: 1, color: CardColor.Red);
            PutColoredOnDeckTop(game, "T_sb_p2", 2, cost: 3, color: CardColor.Brown);

            game.EffectEngine.ResolveEffect(DuelEffectWith("加成|自己|派系:红|+3"), src, null);

            Assert.AreEqual(1, CouncilsMark(game, 1, CouncilMarks.Secret),
                "1 费红牌 +3 ⇒ 4 > 3 ⇒ P1 胜（若加成没生效则 1 < 3，P2 胜）");
            Assert.AreEqual(0, CouncilsMark(game, 2, CouncilMarks.Secret), "P2 不应获胜");
        }

        /// <summary>本次型加成的**筛选真在起作用**：同样 +3，但筛选写成 `派系:黑`（展示的是红牌不命中）⇒ 不加。</summary>
        public void TestSecretDuelBonus_本次型筛选不命中则不加()
        {
            var game = NewGame();
            PutCouncils(game);
            ClearHandsAndDecks(game);
            var src = PutColoredOnDeckTop(game, "T_sb_red2", 1, cost: 1, color: CardColor.Red);
            PutColoredOnDeckTop(game, "T_sb_p2b", 2, cost: 3, color: CardColor.Brown);

            game.EffectEngine.ResolveEffect(DuelEffectWith("加成|自己|派系:黑|+3"), src, null);

            Assert.AreEqual(0, CouncilsMark(game, 1, CouncilMarks.Secret), "筛选不命中 ⇒ 不加成 ⇒ P1 不胜");
            Assert.AreEqual(1, CouncilsMark(game, 2, CouncilMarks.Secret), "3 > 1 ⇒ P2 胜并放【隐秘】");
        }

        /// <summary>`加成|对手|…` 加的是**对手**的展示牌（避免只能给发动方加）。</summary>
        public void TestSecretDuelBonus_本次型可指定对手()
        {
            var game = NewGame();
            PutCouncils(game);
            ClearHandsAndDecks(game);
            var src = PutColoredOnDeckTop(game, "T_sb_own", 1, cost: 5, color: CardColor.Brown);
            PutColoredOnDeckTop(game, "T_sb_opp", 2, cost: 1, color: CardColor.Blue);

            game.EffectEngine.ResolveEffect(DuelEffectWith("加成|对手|派系:蓝|+9"), src, null);

            Assert.AreEqual(0, CouncilsMark(game, 1, CouncilMarks.Secret), "对手 1+9=10 > 5 ⇒ P1 不胜");
            Assert.AreEqual(1, CouncilsMark(game, 2, CouncilMarks.Secret), "P2 获胜");
        }

        // ==================== ⑧ 展示加成：持续型（EffectData 字段） ====================

        /// <summary>
        /// 「持续：在进行隐秘对抗时，你所展示的牌获得 +3」（BQ001/BQ038/WM021 等 8 张）：
        /// 只要该持续效果**生效**就每次加；卡离场（不再生效）后**不再加**。
        /// 负例价值：把"离场后不加"写错成"永久加"，第二条断言会红。
        /// </summary>
        public void TestSecretDuelBonus_持续型生效时加分离场后不加()
        {
            var game = NewGame();
            PutCouncils(game);
            var area = game.AreaManager.GetOrderedAreaUids()[0];

            var tmpl = Probe("T_sb_cont");
            var eff = new EffectData
            {
                EffectId = "T_SecretDuelBonusContinuous",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "持续：在进行隐秘对抗时，你所展示的牌获得+3",
                SecretDuelShownBonus = 3,
            };
            tmpl.EffectDataList.Add(eff);
            var booster = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToArea(booster, area, 1);

            // 第一次：1 费 +3 = 4 > 3 ⇒ P1 胜
            ClearHandsAndDecks(game);
            var src1 = PutOnDeckTop(game, "T_sb_c1", 1, cost: 1);
            PutOnDeckTop(game, "T_sb_c1o", 2, cost: 3);
            game.EffectEngine.ResolveEffect(DuelEffect(), src1, null);
            Assert.AreEqual(1, CouncilsMark(game, 1, CouncilMarks.Secret),
                "**持续型加成生效**：1+3 > 3 ⇒ P1 胜（没生效则 1 < 3，P2 胜）");

            // 加成卡离场 ⇒ 不再提供加成
            game.ZoneManager.MoveToGraveyard(booster, 1);
            int before = CouncilsMark(game, 1, CouncilMarks.Secret);   // 上一场赢来的 1 个
            ClearHandsAndDecks(game);
            var src2 = PutOnDeckTop(game, "T_sb_c2", 1, cost: 1);
            PutOnDeckTop(game, "T_sb_c2o", 2, cost: 3);
            game.EffectEngine.ResolveEffect(DuelEffect(), src2, null);
            Assert.AreEqual(before, CouncilsMark(game, 1, CouncilMarks.Secret),
                "**加成卡已离场 ⇒ 不再加**（1 < 3 ⇒ P1 不胜；若还在加则是 1+3=4 ⇒ 会变成 before+1）");
            Assert.AreEqual(1, CouncilsMark(game, 2, CouncilMarks.Secret), "P2 胜并放【隐秘】");
        }

        /// <summary>持续型加成的动态值形态：`SecretDuelShownBonusExpr` 优先于常量（BQ001「获得 +X」）。</summary>
        public void TestSecretDuelBonus_持续型可取动态值()
        {
            var game = NewGame();
            PutCouncils(game);
            var area = game.AreaManager.GetOrderedAreaUids()[0];

            // X = 本方秘社上【隐秘】标志数（用现成取值表达式，不新造语法）
            var tmpl = Probe("T_sb_cont_expr");
            var eff = new EffectData
            {
                EffectId = "T_SecretDuelBonusExpr",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "持续：你所展示的牌获得+X",
                SecretDuelShownBonus = 99,                       // 常量故意写大：被 Expr 覆盖才可能不加到 99
                SecretDuelShownBonusExpr = "计数:秘社标志:隐秘:自己",
            };
            tmpl.EffectDataList.Add(eff);
            var booster = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToArea(booster, area, 1);

            // 秘社上 0 个隐秘 ⇒ X=0 ⇒ 1 费不加成，输给 3 费
            ClearHandsAndDecks(game);
            var src = PutOnDeckTop(game, "T_sb_e1", 1, cost: 1);
            PutOnDeckTop(game, "T_sb_e1o", 2, cost: 3);
            game.EffectEngine.ResolveEffect(DuelEffect(), src, null);
            Assert.AreEqual(0, CouncilsMark(game, 1, CouncilMarks.Secret),
                "**X=0 ⇒ 不加成**（若常量 99 生效则会赢，说明 Expr 没被使用）");
            Assert.AreEqual(1, CouncilsMark(game, 2, CouncilMarks.Secret), "3 > 1 ⇒ P2 胜（证明对抗确实跑过）");

            // 给本家秘社 2 个隐秘 ⇒ X=2 ⇒ 1+2 = 3 > 2 ⇒ P1 胜（不加成则 1 < 2 会输）
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 2);
            ClearHandsAndDecks(game);
            var src2 = PutOnDeckTop(game, "T_sb_e2", 1, cost: 1);
            PutOnDeckTop(game, "T_sb_e2o", 2, cost: 2);
            game.EffectEngine.ResolveEffect(DuelEffect(), src2, null);
            Assert.AreEqual(3, CouncilsMark(game, 1, CouncilMarks.Secret),
                "**X=2（秘社隐秘数）**：1+2 = 3 > 2 ⇒ P1 胜并放标志（3 = 原有 2 + 1）");
        }

        // ==================== ⑨ 有条件隐秘值（「隐秘：若…，+N」） ====================

        /// <summary>
        /// `隐秘：若你的手牌数量等于或大于四张，+3`（BH037/WM053/WM054）：
        /// 条件满足才叠加到点数上。判别力：1+3=4 > 3 ⇒ P1 胜；不满足则 1 < 3 ⇒ P2 胜。
        /// ⚠ 手牌数在**步骤①之后**数（步骤①会给双方各置入一张），本例已把这一点算进去。
        /// </summary>
        public void TestSecretValueConditional_手牌条件满足才加分()
        {
            var game = NewGame();
            PutCouncils(game);
            ClearHandsAndDecks(game);

            // ⚠ 无 UI 兜底取 `hand[0]` 作展示牌 ⇒ 展示牌必须**先进手牌**（否则手牌第一张会是填充牌）
            var src = game.CardManager.CreateCardInstance(
                Probe("T_svc_show", cost: 1, secretCond: 3, secretCondExpr: "HandAtLeast=4"), 1);
            game.ZoneManager.MoveToHand(src, 1);                     // 手牌 1
            for (int i = 0; i < 2; i++) PutInHand(game, $"T_svc_h{i}", 1, cost: 0);   // 手牌 3
            PutOnDeckTop(game, "T_svc_extra", 1, cost: 0);           // 步骤① → 手牌 4
            PutOnDeckTop(game, "T_svc_p2", 2, cost: 3);

            game.EffectEngine.ResolveEffect(DuelEffect(), src, null);

            Assert.AreEqual(1, CouncilsMark(game, 1, CouncilMarks.Secret),
                "手牌 4 张 ⇒ 有条件隐秘值 +3 生效：1+3 > 3 ⇒ P1 胜");
        }

        /// <summary>同上一张卡，但手牌只有 3 张（步骤①后 3 &lt; 4）⇒ 条件不满足 ⇒ 只有 1 点，输给 3 点。</summary>
        public void TestSecretValueConditional_条件不满足不加分()
        {
            var game = NewGame();
            PutCouncils(game);
            ClearHandsAndDecks(game);

            var src = game.CardManager.CreateCardInstance(
                Probe("T_svc2_show", cost: 1, secretCond: 3, secretCondExpr: "HandAtLeast=4"), 1);
            game.ZoneManager.MoveToHand(src, 1);                     // 手牌 1
            PutInHand(game, "T_svc2_h0", 1, cost: 0);                // 手牌 2
            PutOnDeckTop(game, "T_svc2_extra", 1, cost: 0);          // 步骤① → 手牌 3（< 4）
            PutOnDeckTop(game, "T_svc2_p2", 2, cost: 3);

            game.EffectEngine.ResolveEffect(DuelEffect(), src, null);

            Assert.AreEqual(0, CouncilsMark(game, 1, CouncilMarks.Secret),
                "手牌 3 张 ⇒ 条件不满足 ⇒ 1 < 3 ⇒ P1 不胜");
            Assert.AreEqual(1, CouncilsMark(game, 2, CouncilMarks.Secret), "P2 胜（证明对抗确实跑过）");
        }

        /// <summary>`秘社是=隐士`（WM052）：比的是**秘社卡名**。正例命中 ⇒ 加分；改成别的秘社名 ⇒ 不加。</summary>
        public void TestSecretValueConditional_秘社条件按卡名判定()
        {
            var game = NewGame();
            PutCouncils(game);                       // MSJC015 卡名＝「隐士」
            ClearHandsAndDecks(game);
            var src = game.CardManager.CreateCardInstance(
                Probe("T_svc3_show", cost: 1, secretCond: 5, secretCondExpr: "秘社是=隐士"), 1);
            game.ZoneManager.MoveToDeckTop(src, 1, toTop: true);
            PutOnDeckTop(game, "T_svc3_p2", 2, cost: 3);
            game.EffectEngine.ResolveEffect(DuelEffect(), src, null);
            Assert.AreEqual(1, CouncilsMark(game, 1, CouncilMarks.Secret), "秘社是隐士 ⇒ +5 ⇒ 1+5 > 3 ⇒ P1 胜");

            // 负例：条件写成别的秘社名 ⇒ 不加分
            ClearHandsAndDecks(game);
            var src2 = game.CardManager.CreateCardInstance(
                Probe("T_svc3_show2", cost: 1, secretCond: 5, secretCondExpr: "秘社是=计时者"), 1);
            game.ZoneManager.MoveToDeckTop(src2, 1, toTop: true);
            PutOnDeckTop(game, "T_svc3_p2b", 2, cost: 3);
            game.EffectEngine.ResolveEffect(DuelEffect(), src2, null);
            Assert.AreEqual(1, CouncilsMark(game, 1, CouncilMarks.Secret),
                "秘社不是计时者 ⇒ 不加分 ⇒ P1 停在 1（若条件被忽略会变成 2）");
        }

        /// <summary>
        /// 数据门禁：卡文 `隐秘：若…，+N` 必须回填 `SecretValueConditional = N` **且**条件非空。
        /// 防"回填脚本只认无条件形态 ⇒ 有条件型静默按 0 计"。
        /// 例外表已清空：WM032 的"场上有已毁灭的地区，**或**计分区有毁灭标志"在 2026-11-17 批K 解除
        /// （毁灭地区机制早已落地，`||` 或组合与两个原子谓词同时补齐；该卡的条件串有两个逗号，
        /// 本正则不覆盖它，改由 `WMCardBatchKTests` 直接断言字段与条件串）。
        /// </summary>
        public void TestSecretValueConditional_卡库回填与卡文一致()
        {
            var blocked = new HashSet<string>();   // 已无阻塞卡（原 WM032 已解除）
            var problems = new List<string>();
            int checkedCards = 0;
            foreach (var pack in System.IO.Directory.GetDirectories(ProjectSettings.GlobalizePath("res://Cards/Data/PlayerCards")))
            {
                foreach (var file in System.IO.Directory.GetFiles(pack, "*.tres"))
                {
                    string text = System.IO.File.ReadAllText(file);
                    var m = System.Text.RegularExpressions.Regex.Match(text, @"隐秘\s*[:：]\s*若[^，,]{0,60}[，,]\s*[+＋]\s*(\d+)");
                    if (!m.Success) continue;
                    int expect = int.Parse(m.Groups[1].Value);
                    var data = ResourceLoader.Load<PlayerCardData>("res://" + System.IO.Path.GetRelativePath(
                        ProjectSettings.GlobalizePath("res://"), file).Replace('\\', '/'));
                    if (data == null) { problems.Add(System.IO.Path.GetFileName(file) + "：加载失败"); continue; }
                    if (blocked.Contains(data.UID)) continue;
                    checkedCards++;
                    if (data.SecretValueConditional != expect)
                        problems.Add($"{data.UID}：卡文有条件隐秘 +{expect}，字段为 {data.SecretValueConditional}");
                    if (string.IsNullOrWhiteSpace(data.SecretValueCondition))
                        problems.Add($"{data.UID}：有条件隐秘值未写条件（会永远按 0 计）");
                }
            }
            Assert.IsTrue(checkedCards >= 4, $"应扫到 ≥4 张有条件隐秘值卡（实扫 {checkedCards}）——太少说明正则或例外表过期了");
            Assert.IsTrue(problems.Count == 0, "有条件隐秘值回填与卡文不一致：" + string.Join(" / ", problems));
        }
    }
}
