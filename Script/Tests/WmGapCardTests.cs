using System.Linq;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【WM 收尾批·2026-11-30】7 条"卡面有触发、脚本无声明"的补齐：
    /// WM027-2／WM055-2／WM079-1·2·3／WM094-1·2·3／WM098-2·3／MSWM03-2。
    ///
    /// 本文件按卡分组，每组至少一条真实流程用例（不是结构断言）：
    ///  · 触发**必须真的被收集并结算**（`Settle`/真实入口），只验"字段写对了"抓不到收集期漏配；
    ///  · 反面（不该触发/付不起费/找不到牌）也要有断言，否则 fail-open 会静默通过。
    /// </summary>
    public sealed class WmGapCardTests : TestRunner
    {
        private static void Top(GameInitializer game) => JzWmFixture.Invoke(game, "ResolveStackTop");

        private static Script.Data.Cards.PlayerCardData Load(string id)
        {
            var card = ChoiceSpecTextSource.LoadByCardId(id);
            Assert.IsNotNull(card, id);
            return card;
        }

        // ==================== WM027 阴影之道：赢隐秘对抗 → 敌方牌库顶十张封印到其秘社 ====================

        private static CardInstance AttachPathToCouncil(GameInitializer game, string uid, int owner = 1)
        {
            var council = CouncilMarks.GetCouncil(game.ZoneManager, owner);
            var path = game.CardManager.CreateCardInstance(Load(uid), owner);
            game.ZoneManager.AttachAndRegister(path, council);
            return path;
        }

        [Scenario("SCN-WM027-WIN-DUEL-SEAL-ENEMY-TOP")]
        public void TestWM027_赢得隐秘对抗从敌方牌库顶十张封印到其拥有者秘社()
        {
            var game = BtFixture.Game();
            AttachPathToCouncil(game, "WM027");
            JzWmFixture.Field(game, Load("WM021"));            // 本方吸血鬼角色 ⇒ 条件成立
            var foeCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 2);

            var loot = game.CardManager.CreateCardInstance(Load("XQ052"), 2);
            game.ZoneManager.MoveToDeckTop(loot, 2);
            TestGateway.Install(game);

            game.TurnManager.EmitPoints.SecretDuelWon(1);       // 本方赢得隐秘对抗
            JzWmFixture.Settle(game);

            Assert.AreEqual(CardZone.SealedZone, loot.CurrentZone, "所选牌应被封印（不是进墓地/手牌）");
            Assert.AreEqual(foeCouncil.UID, loot.SealedBy?.UID,
                "封印宿主＝**那张牌自己的拥有者**的秘社（对手秘社），不是发动者的秘社");
            Assert.IsTrue(foeCouncil.SealedCards.Contains(loot), "对手秘社的封印名单里应有这张牌");
        }

        [Scenario("SCN-WM027-NO-CONDITION-NO-SEAL")]
        public void TestWM027_没有吸血鬼也没有隐秘时不检索()
        {
            var game = BtFixture.Game();
            AttachPathToCouncil(game, "WM027");
            var loot = game.CardManager.CreateCardInstance(Load("XQ052"), 2);
            game.ZoneManager.MoveToDeckTop(loot, 2);
            var gw = TestGateway.Install(game);

            game.TurnManager.EmitPoints.SecretDuelWon(1);
            JzWmFixture.Settle(game);

            Assert.AreEqual(CardZone.Deck, loot.CurrentZone, "条件不满足 ⇒ 一张牌都不动");
            Assert.AreEqual(0, gw.CountOf(Script.Net.ChoiceRequest.Kind.SelectDeckCard),
                "条件不满足 ⇒ 连检索窗都不该开");
        }

        [Scenario("SCN-R187-VAMPIRE")]
        public void TestWM027_秘密派遣的吸血鬼现身前不计入操控条件()
        {
            foreach (bool reveal in new[] { false, true })
            {
                var g = BtFixture.Game();
                AttachPathToCouncil(g, "WM027");
                var vampire = BtFixture.Hand(g, Load("JC031").UID);
                Assert.IsTrue(g.TurnManager.DeployCovert(1, vampire.UID, JzWmFixture.Area(g)));
                JzWmFixture.Settle(g);
                if (reveal) Assert.IsTrue(g.CardManager.RevealCard(vampire));
                JzWmFixture.Settle(g);
                Assert.AreEqual(!reveal, vampire.IsCovert);
                Assert.AreEqual(0, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret));
                var loot = g.CardManager.CreateCardInstance(Load("XQ052"), 2);
                g.ZoneManager.MoveToDeckTop(loot, 2);
                var gateway = TestGateway.Install(g);
                g.TurnManager.EmitPoints.SecretDuelWon(1);
                JzWmFixture.Settle(g);
                Assert.AreEqual(reveal ? 1 : 0, gateway.CountOf(ChoiceRequest.Kind.SelectDeckCard));
                Assert.AreEqual(reveal ? CardZone.SealedZone : CardZone.Deck, loot.CurrentZone);
            }
        }

        [Scenario("SCN-WM027-PATH-UNIQUE-AND-PREFIX")]
        public void TestWM027_结附本方秘社与道途至多一个()
        {
            var tmpl = Load("WM027");
            Assert.AreEqual(1, tmpl.TargetRules?.Count ?? 0, "必须有『结附于本方秘社』的目标规则");
            Assert.AreEqual(TargetKind.Council, tmpl.TargetRules[0].Kind);
            Assert.IsTrue(tmpl.EffectDataList.Any(e => e.StaticEffects != null
                && e.StaticEffects.Any(s => s.Kind == Script.Data.Effects.StaticKind.UniquePathAtMostOne)),
                "『你只能操控至多一个道途』＝UniquePathAtMostOne 静止标记");
        }

        // ==================== D02·WM027 条件分支与收尾（2026-12-01） ====================

        /// <summary>装好「WM027 结附本方秘社 + 敌方牌库顶一张待检索牌」的公共布景。</summary>
        private static CardInstance SetupWm027(GameInitializer game, out CardInstance loot)
        {
            AttachPathToCouncil(game, "WM027");
            loot = game.CardManager.CreateCardInstance(Load("XQ052"), 2);
            game.ZoneManager.MoveToDeckTop(loot, 2);
            return loot;
        }

        /// <summary>
        /// 条件是两个分支各自成立（`赢 & 吸血鬼 || 赢 & 隐秘`）：**只有吸血鬼**、秘社上没有【隐秘】也要触发。
        /// 用"两支分别只满足一条"的对照证明没有把 `&` 与 `||` 写反成"两者都要"。
        /// </summary>
        [Scenario("SCN-WM027-ONLY-VAMPIRE")]
        public void TestWM027_只有吸血鬼没有隐秘也触发()
        {
            var game = BtFixture.Game();
            var loot = SetupWm027(game, out _);
            var gw = TestGateway.Install(game);
            JzWmFixture.Field(game, Load("WM021"));      // 本方吸血鬼角色 ⇒ 第一支成立
            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret),
                "前置：本方秘社上没有【隐秘】⇒ 第二支不成立");

            game.TurnManager.EmitPoints.SecretDuelWon(1);
            JzWmFixture.Settle(game);

            Assert.AreEqual(1, gw.CountOf(Script.Net.ChoiceRequest.Kind.SelectDeckCard),
                "★仅「操控吸血鬼角色」这一支就足够触发检索");
            Assert.AreEqual(CardZone.SealedZone, loot.CurrentZone, "检索后封印");
        }

        /// <summary>另一支：秘社上有【隐秘】但没有吸血鬼角色，同样触发。</summary>
        [Scenario("SCN-WM027-ONLY-COUNCIL-SECRET")]
        public void TestWM027_只有秘社隐秘没有吸血鬼也触发()
        {
            var game = BtFixture.Game();
            var loot = SetupWm027(game, out _);
            var gw = TestGateway.Install(game);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.AreEqual(0, JzWmFixture.Count(game, loot,
                "计数:区域:争夺区:角色:自己:吸血鬼"), "前置：本方场上没有吸血鬼角色");

            game.TurnManager.EmitPoints.SecretDuelWon(1);
            JzWmFixture.Settle(game);

            Assert.AreEqual(1, gw.CountOf(Script.Net.ChoiceRequest.Kind.SelectDeckCard),
                "★仅「本方秘社上有【隐秘】」这一支就足够触发检索");
            Assert.AreEqual(CardZone.SealedZone, loot.CurrentZone, "检索后封印");
        }

        /// <summary>输掉或平手都不广播「赢得隐秘对抗」⇒ 一次检索都不该开（不是"开了窗再取不到牌"）。</summary>
        [Scenario("SCN-WM027-LOSE-OR-DRAW-NO-TRIGGER")]
        public void TestWM027_对手获胜与平手都不触发()
        {
            var game = BtFixture.Game();
            var loot = SetupWm027(game, out _);
            var gw = TestGateway.Install(game);
            JzWmFixture.Field(game, Load("WM021"));      // 条件本身成立，唯一变量是"谁赢"

            game.TurnManager.EmitPoints.SecretDuelWon(2);   // 对手赢
            JzWmFixture.Settle(game);
            game.TurnManager.EmitPoints.SecretDuelEnded(0); // 平手（本卡听的是"赢得"，不是"结束"）
            JzWmFixture.Settle(game);

            Assert.AreEqual(0, gw.CountOf(Script.Net.ChoiceRequest.Kind.SelectDeckCard),
                "★输/平 ⇒ 不触发");
            Assert.AreEqual(CardZone.Deck, loot.CurrentZone, "牌留在对手牌库");
        }

        /// <summary>
        /// 「你可以」⇒ 检索窗可取消：取消后**不封印**，牌仍回对手牌库（洗回由检索通道收尾负责）。
        /// 顺带核对"候选只下发给发动者"——对手那一侧不应收到同一份检索请求。
        /// </summary>
        [Scenario("SCN-WM027-CANCEL-NO-SEAL")]
        [Scenario("SCN-WM027-SEARCH-ANSWERER-LOCKED")]
        public void TestWM027_取消检索不封印且候选只发给发动者()
        {
            var game = BtFixture.Game();
            var loot = SetupWm027(game, out _);
            var gw = TestGateway.InstallAny(game, new Wm027CancelSearchGateway());
            JzWmFixture.Field(game, Load("WM021"));

            game.TurnManager.EmitPoints.SecretDuelWon(1);
            JzWmFixture.Settle(game);

            var req = gw.LastOf(Script.Net.ChoiceRequest.Kind.SelectDeckCard);
            Assert.IsNotNull(req, "条件成立 ⇒ 应真的开检索窗");
            Assert.AreEqual(1, req.PlayerId, "检索由赢得对抗的一方作答（私密投影的座位口径）");
            Assert.IsTrue(gw.Requests.TrueForAll(r => r.PlayerId != 2),
                "★对手不应收到任何请求（牌库顶十张是私密信息）");
            Assert.AreEqual(CardZone.Deck, loot.CurrentZone, "取消 ⇒ 不封印，牌回牌库");
        }

        [Scenario("SCN-WM027-INVALID-OR-STALE-SEARCH-REPLY")]
        public void TestWM027_检索回复不是本次候选或候选离开牌库时不封印()
        {
            foreach (bool becomesStale in new[] { false, true })
            {
                var game = BtFixture.Game();
                var loot = SetupWm027(game, out _);
                var extra = game.CardManager.CreateCardInstance(Load("XQ052"), 2);
                game.ZoneManager.MoveToDeckTop(extra, 2);
                var nonCandidate = game.CardManager.CreateCardInstance(Load("XQ052"), 2);
                game.ZoneManager.MoveToHand(nonCandidate, 2);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                JzWmFixture.Field(game, Load("WM021"));
                game.TurnManager.EmitPoints.SecretDuelWon(1);
                Top(game);
                Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, gateway.PendingRequestAt(0)?.RequestKind);
                Assert.IsTrue(gateway.PendingRequestAt(0).OptionUids.Contains(loot.UID));
                if (becomesStale)
                {
                    game.TurnManager.RemoveCardFromDeckOf(2, loot);
                    game.ZoneManager.MoveToHand(loot, 2);
                }
                gateway.AnswerAt(0, becomesStale ? loot.UID : nonCandidate.UID);
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.Hand, nonCandidate.CurrentZone);
                Assert.AreEqual(becomesStale ? CardZone.Hand : CardZone.Deck, loot.CurrentZone);
                Assert.AreEqual(CardZone.Deck, extra.CurrentZone, "非法或过期答复不能替玩家选另一张牌");
                Assert.AreEqual(0, gateway.PendingCount);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        // ==================== WM094 临时指挥部：行动X放锁定标志／现身税 ====================


        /// <summary>费用 0 的角色探针（`PlayerCardData.Cost` 缺省是 -1＝不可正常打出，现身会被拒）。</summary>
        private static Script.Data.Cards.PlayerCardData Cheap(string id, int cost = 0)
        {
            var t = JzWmFixture.Probe(id, "角色");
            t.Cost = cost;
            return t;
        }

        private static CardInstance InstallHeadquarters(GameInitializer game, int owner = 1)
        {
            var council = CouncilMarks.GetCouncil(game.ZoneManager, owner);
            var hq = game.CardManager.CreateCardInstance(Load("WM094"), owner);
            game.ZoneManager.AttachAndRegister(hq, council);
            return hq;
        }

        [Scenario("SCN-WM094-ACTIVATE-LOCK-X")]
        public void TestWM094_行动X横置在目标暗藏者上放X个锁定标志()
        {
            var game = BtFixture.Game();
            var hq = InstallHeadquarters(game);
            var covert = game.CardManager.CreateCardInstance(Cheap("lock-target"), 1);
            game.ZoneManager.MoveToHand(covert, 1);
            Assert.IsTrue(game.PlayerActionService.DeployCovert(1, covert.UID, JzWmFixture.Area(game, 0)),
                "前置：应先能以暗藏者状态派遣上场");
            game.PlayerManager.GrantTemporaryMana(1, 6);
            int manaBefore = game.PlayerManager.GetAvailableMana(1);

            var gw = TestGateway.Install(game);
            gw.NumberAnswer = 2;   // X＝2（`VariableManaCost` 走 NumberInput）
            Assert.IsTrue(game.PlayerActionService.TryBeginActivationChoiceOnline(
                1, hq.UID, "WM094_1_LockCovertX", null, -1), "行动X 应能发动");
            JzWmFixture.Settle(game);

            Assert.AreEqual(2, covert.Counters.TryGetValue("锁定标志", out int n) ? n : 0,
                "X＝2 ⇒ 暗藏者身上应有 2 个锁定标志");
            Assert.AreEqual(manaBefore - 2, game.PlayerManager.GetAvailableMana(1),
                "行动X 的费用＝所选 X（2 点）");
            var effect = Load("WM094").EffectDataList.First(e => e.EffectId == "WM094_1_LockCovertX");
            Assert.IsTrue(effect.CannotBeRespondedTo, "卡文『该能力不能被响应』");
        }

        [Scenario("SCN-WM094-REVEAL-TAX-OR-TERMINATE")]
        public void TestWM094_现身须为每个锁定标志付1否则终止()
        {
            var game = BtFixture.Game();
            InstallHeadquarters(game);
            // 本用例要摆三张暗藏者，而每个回合的「派遣暗藏」基本行动只有 1 次（`PlayerManager` 字段默认 1）。
            game.PlayerManager.GetPlayer(1).DeployCovertCount = 3;
            // ① 付得起 ⇒ 现身成功，并实扣「标志数」点税
            var paid = game.CardManager.CreateCardInstance(Cheap("tax-paid"), 1);
            game.ZoneManager.MoveToHand(paid, 1);
            Assert.IsTrue(game.PlayerActionService.DeployCovert(1, paid.UID, JzWmFixture.Area(game, 0)));
            game.CardManager.AddCounter(paid, "锁定标志", 2);
            game.PlayerManager.GrantTemporaryMana(1, 4);
            int before = game.PlayerManager.GetAvailableMana(1);
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.TurnManager.RevealCovert(1, paid.UID), "付得起税 ⇒ 现身成功");
            Assert.AreEqual(before - 2, game.PlayerManager.GetAvailableMana(1), "应实扣『标志数』点税");
            JzWmFixture.Settle(game);
            Assert.IsFalse(paid.IsCovert, "结算后已是正面角色");

            // ② 基础费（0）付得起、只差锁定税 ⇒ 【R03·FAQ】该角色**直接置入墓地**，且一分钱都不扣
            var doomed = game.CardManager.CreateCardInstance(Cheap("tax-doomed"), 1);
            game.ZoneManager.MoveToHand(doomed, 1);
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.PlayerActionService.DeployCovert(1, doomed.UID, JzWmFixture.Area(game, 0)),
                "前置：第二张暗藏者应能派遣到同一地区（同地区可有多张暗藏者）");
            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            game.CardManager.AddCounter(doomed, "锁定标志", manaBefore + 1);   // 税＝可用法力 + 1
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsFalse(game.TurnManager.RevealCovert(1, doomed.UID),
                "锁定税付不起 ⇒ 现身被终止");
            Assert.AreEqual(CardZone.Graveyard, doomed.CurrentZone,
                "【WM094 FAQ】无法为锁定标志支付费用 ⇒ 该角色直接置入墓地");
            Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1),
                "禁止半支付：终止时不应扣任何法力");

            // ③ 基础费本身就凑不齐 ⇒ 这**不是** FAQ 那条（锁定费付不起）⇒ 原样拒绝、卡留在原处
            var tooExpensive = game.CardManager.CreateCardInstance(Cheap("tax-unaffordable", 5), 1);
            game.ZoneManager.MoveToHand(tooExpensive, 1);
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.PlayerActionService.DeployCovert(1, tooExpensive.UID, JzWmFixture.Area(game, 0)),
                "前置：第三张暗藏者应能派遣");
            game.CardManager.AddCounter(tooExpensive, "锁定标志", 1);
            game.PlayerManager.SpendMana(1, game.PlayerManager.GetAvailableMana(1));   // 清空法力
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsFalse(game.TurnManager.RevealCovert(1, tooExpensive.UID),
                "基础费都不够 ⇒ 拒绝现身");
            Assert.AreEqual(CardZone.AreaZone, tooExpensive.CurrentZone,
                "基础费不足不是『锁定费付不起』⇒ 卡留在原处（不进墓地）");
        }

        [Scenario("SCN-WM094-EFFECT-REVEAL-TAX")]
        public void TestWM094_效果现身也要缴锁定税()
        {
            var game = BtFixture.Game();
            InstallHeadquarters(game);
            var paid = JzWmFixture.Field(game, Cheap("effect-tax-paid"), 1, 0);
            var doomed = JzWmFixture.Field(game, Cheap("effect-tax-doomed"), 1, 0);
            paid.SetCovert(true);
            doomed.SetCovert(true);
            game.CardManager.AddCounter(paid, "锁定标志", 1);
            game.PlayerManager.GrantTemporaryMana(1, 1);
            int before = game.PlayerManager.GetAvailableMana(1);
            game.CardManager.AddCounter(doomed, "锁定标志", before + 1);

            game.CardManager.RevealCard(doomed);
            Assert.AreEqual(CardZone.Graveyard, doomed.CurrentZone);
            Assert.AreEqual(before, game.PlayerManager.GetAvailableMana(1));
            game.CardManager.RevealCard(paid);
            Assert.IsFalse(paid.IsCovert);
            Assert.AreEqual(before - 1, game.PlayerManager.GetAvailableMana(1));
        }

        [Scenario("SCN-WM094-NO-HEADQUARTERS-NO-TAX")]
        public void TestWM094_没有指挥部时不收现身税()
        {
            var game = BtFixture.Game();
            var covert = game.CardManager.CreateCardInstance(Cheap("free-target"), 1);
            game.ZoneManager.MoveToHand(covert, 1);
            Assert.IsTrue(game.PlayerActionService.DeployCovert(1, covert.UID, JzWmFixture.Area(game, 0)));
            game.CardManager.AddCounter(covert, "锁定标志", 2);
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.TurnManager.RevealCovert(1, covert.UID),
                "没有『临时指挥部』在场 ⇒ 锁定标志本身不阻止现身（旧口径 JC122 的静止规则另有来源）");
        }



        [Scenario("SCN-WM079-PREPARE-SEARCH-TO-TARGET-AREA")]
        public void TestWM079_准备步骤检索无知路人并放进目标地区()
        {
            var game = BtFixture.Game();
            var zhangjiao = JzWmFixture.Field(game, Load("WM079"), 1, 0);
            Assert.IsNotNull(zhangjiao, "前置：张角应在场");

            var passerby = game.CardManager.CreateCardInstance(Load("XQ052"), 1);
            game.ZoneManager.MoveToDeckTop(passerby, 1);
            var gw = TestGateway.Install(game);

            game.TurnManager.EmitPoints.OnTurnStarted();
            JzWmFixture.Settle(game);

            Assert.AreEqual(CardZone.AreaZone, passerby.CurrentZone,
                "准备步骤触发应把牌库里的『无知路人』放进地区（而不是留在牌库/手牌）");
            // AutoAnswerGateway 对地区窗口取第一个候选 ⇒ 落点＝顺序第一的地区
            Assert.AreEqual(JzWmFixture.Area(game, 0), passerby.ZoneDetailId,
                "落点＝结算时选择的『目标地区』");
            Assert.IsTrue(gw.Requests.Any(r => r.RequestKind == Script.Net.ChoiceRequest.Kind.SelectDeckCard),
                "检索应真的开过牌库选择窗（证明走的是 Search 而不是别的通道）");
        }

        [Scenario("SCN-WM079-CROSS-AREA-POWER")]
        public void TestWM079_异地区有无知路人时参与该地区势力对抗()
        {
            var game = BtFixture.Game();
            var zhangjiao = JzWmFixture.Field(game, Load("WM079"), 1, 0);   // 张角有「混乱」⇒ 实际落点可能被随机改
            string areaZ = zhangjiao.ZoneDetailId;
            string areaP = new[] { JzWmFixture.Area(game, 0), JzWmFixture.Area(game, 1) }
                .First(a => a != areaZ);                                    // 无知路人放到**另一个**地区
            var passerby = game.CardManager.CreateCardInstance(Load("XQ052"), 1);
            game.ZoneManager.MoveToArea(passerby, areaP, 1);
            Assert.AreEqual(areaZ, zhangjiao.ZoneDetailId, "前置：张角仍在自己的地区");
            Assert.AreEqual(areaP, passerby.ZoneDetailId, "前置：无知路人在另一个地区");

            var pm = game.PlayerManager;
            int powA = AreaStatsCalculator.SumPlayerValue(game.ZoneManager, pm, areaZ, 1,
                CombatManager.CombatType.Power);
            int powB = AreaStatsCalculator.SumPlayerValue(game.ZoneManager, pm, areaP, 1,
                CombatManager.CombatType.Power);
            int zjPower = AreaStatsCalculator.ValueOf(zhangjiao, CombatManager.CombatType.Power, pm);
            int passerbyPower = AreaStatsCalculator.ValueOf(passerby, CombatManager.CombatType.Power, pm);

            Assert.AreEqual(passerbyPower + zjPower, powB,
                "锚点地区：无知路人的势力 + 张角跨地区参与的势力");
            Assert.AreEqual(zjPower, powA,
                "张角所在地区：已在本地计入一次，跨地区钩子**不得**重复加（否则双计）");

            // 口径：锚点被横置 ⇒ 它**自己**不再提供势力值，但卡文「**有**名为无知路人的本方角色」
            // 是**存在性**条件 ⇒ 张角照常参与该地区的势力对抗（不是"未横置才算"）。
            passerby.IsTapped = true;
            Assert.AreEqual(zjPower, AreaStatsCalculator.SumPlayerValue(game.ZoneManager, pm, areaP, 1,
                CombatManager.CombatType.Power), "锚点横置不解除张角的参与（存在性条件）");
            passerby.IsTapped = false;

            // 反面：无知路人变成暗藏者 ⇒ 卡文"有…角色"指正面在场，暗藏者不算
            passerby.SetCovert(true);
            Assert.AreEqual(1, AreaStatsCalculator.SumPlayerValue(game.ZoneManager, pm, areaP, 1,
                CombatManager.CombatType.Power), "只剩暗藏者的 1 点势力，不含张角");
        }

        [Scenario("SCN-WM079-KEYWORD-AND-MODALITY")]
        public void TestWM079_混乱关键词与三条声明都在()
        {
            var tmpl = Load("WM079");
            var ids = tmpl.EffectDataList.Where(e => e != null).Select(e => e.EffectId).ToList();
            Assert.IsTrue(ids.Contains("WM079_1_Confusion"), "「混乱」必须落地为关键词效果");
            Assert.IsTrue(ids.Contains("WM079_2_PrepareSearchUnknownPasserby"), "准备步骤触发要有声明");
            Assert.IsTrue(ids.Contains("WM079_3_JoinPowerContestWherePasserby"), "跨地区参与势力对抗要有声明");
            var trigger = tmpl.EffectDataList.First(e => e.EffectId == "WM079_2_PrepareSearchUnknownPasserby");
            Assert.AreEqual(Script.Data.Effects.EffectTiming.OnTurnStarted, trigger.Timing, "准备步骤＝OnTurnStarted");
            Assert.IsFalse(trigger.Forced, "卡文无「强制」⇒ 可放弃");
        }

        // ==================== MSWM03 冷山帮：起始手牌前检索黑市 ====================

        [Scenario("SCN-MSWM03-BEFORE-HAND-SEARCH-BLACK-MARKET")]
        public void TestMSWM03_起手前从牌库检索黑市并展示入手()
        {
            const string councilPath = "res://Cards/Data/CouncilCards/WM/MSWM03_lengshanbang.tres";
            const string blackMarket = "res://Cards/Data/PlayerCards/WM/WM063_heishi.tres";
            const string filler = "res://Cards/Data/PlayerCards/JZ/JZ058_emengcanxiang.tres";

            var deck = new Script.IO.DeckList();
            deck.Councils.Add(new Script.IO.DeckList.DeckEntry { TemplatePath = councilPath });
            deck.Cards.Add(new Script.IO.DeckList.DeckEntry { TemplatePath = blackMarket, Copies = 2 });
            deck.Cards.Add(new Script.IO.DeckList.DeckEntry { TemplatePath = filler, Copies = 12 });

            var game = new GameInitializer { DebugSeed = 20261130, P1DeckOverride = deck };
            game.InitializeAll();
            game.PlayerActionService.SetupInitialAreas(2);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());

            // 前置：秘社确实通过 `BeforeOpeningHandSearch` 声明了这条能力（否则下面的窗口根本不会开）
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            Assert.IsNotNull(council?.CouncilTemplate?.BeforeOpeningHandSearch,
                "MSWM03 必须在秘社模板上声明 BeforeOpeningHandSearch");

            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var deal = game.DealOpeningHandsAsync();
            Assert.IsFalse(deal.IsCompleted, "检索窗口必须先于发牌（发牌被阻塞）");
            Assert.AreEqual(0, game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "检索期间还没发牌");

            var request = gateway.PendingRequestAt(0);
            Assert.IsTrue(request.BeforeOpeningHand, "请求应标记为『起始手牌前』");
            Assert.AreEqual(2, request.OptionUids.Count,
                "牌库里有 2 张同名黑市，本卡不做『不同名』去重 ⇒ 两张都应可选（MSJZ04 才要求去重）");
            var picked = game.CardManager.GetInstance(request.OptionUids[0]);
            Assert.AreEqual("黑市", picked.PlayerTemplate.CardName, "候选只能是名为黑市的附属牌");
            Assert.IsTrue((picked.PlayerTemplate.CategoryFlag & Script.Enums.CardCategory.Attachment) != 0,
                "候选必须是附属牌");

            gateway.AnswerAt(0, picked.UID);
            Assert.IsTrue(deal.IsCompletedSuccessfully, "答完即发牌");
            Assert.AreEqual(CardZone.Hand, picked.CurrentZone, "展示后置于手中");
            // 起始手牌 5 张 + 检索到手的 1 张
            Assert.AreEqual(6, game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count,
                "MSWM03 起始手牌 5 张，再加检索来的 1 张");
        }

        // ==================== WM055 瓦伦丁的储存卡 ====================

        private static CardInstance InstallStorage(GameInitializer game, int owner = 1)
        {
            var council = CouncilMarks.GetCouncil(game.ZoneManager, owner);
            var st = game.CardManager.CreateCardInstance(Load("WM055"), owner);
            game.ZoneManager.AttachAndRegister(st, council);
            return st;
        }

        /// <summary>最小事务/法术探针（无目标、无动作 ⇒ 打出后可立刻结算完毕）。</summary>
        private static Script.Data.Cards.PlayerCardData SorceryProbe(string id)
        {
            var t = JzWmFixture.Probe(id, "法术");
            t.CategoryFlag = CardCategory.Sorcery;
            t.Cost = 1;
            t.EffectDataList.Add(new Script.Data.Effects.EffectData
            {
                EffectId = id + "_cast",
                Timing = Script.Data.Effects.EffectTiming.OnSorceryCast,
                Target = new Script.Data.Effects.TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Godot.Collections.Array<Script.Data.Effects.EffectAction>(),
            });
            return t;
        }

        [Scenario("SCN-WM055-SORCERY-SEALED-ON-RESOLVE")]
        public void TestWM055_选择入栈后法术牌封印在储存卡上()
        {
            var game = BtFixture.Game();
            var storage = InstallStorage(game);
            game.PlayerManager.GrantTemporaryMana(1, 3);

            var spell = game.CardManager.CreateCardInstance(SorceryProbe("TS_wm055_spell"), 1);
            game.ZoneManager.MoveToHand(spell, 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID, null, null), "前置：法术牌应能打出");
            JzWmFixture.Settle(game);

            Assert.AreEqual(CardZone.SealedZone, spell.CurrentZone, "触发结算后应封印在储存卡上");
            Assert.AreEqual(storage.UID, spell.SealedBy?.UID, "封印宿主＝瓦伦丁的储存卡");
            Assert.IsFalse(game.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Contains(spell));
        }

        [Scenario("SCN-WM055-OPTIONAL-TRIGGER-ORDER")]
        [Scenario("SCN-WM055-UNMOVED-GRAVE-CARD-AND-STORAGE")]
        public void TestWM055_排序时可以放弃且入栈后锁定双方版本()
        {
            foreach (string branch in new[] { "decline", "seal", "moveSpell", "moveStorage" })
            {
                var game = BtFixture.Game();
                var storage = InstallStorage(game);
                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });
                var spell = game.CardManager.CreateCardInstance(SorceryProbe("TS_wm055_order"), 1);
                game.ZoneManager.MoveToHand(spell, 1);
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID, null, null));
                Top(game);

                var order = gateway.PendingRequestAt(0);
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, branch);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, order?.RequestKind, branch);
                Assert.AreEqual(storage.UID, order.OptionUids.Single(), branch);
                Assert.IsFalse(order.OptionForced.Single(), branch);
                Assert.IsFalse(order.ForceChoice, branch);
                if (branch == "decline") gateway.CancelAt(0);
                else gateway.AnswerOrderAt(0, 0);

                Assert.AreEqual(branch == "decline" ? 0 : 1, game.StackManager.Entries.Count, branch);
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, branch);
                if (branch == "moveSpell")
                {
                    game.ZoneManager.MoveToHand(spell, 1);
                    game.ZoneManager.MoveToGraveyard(spell, 1);
                }
                if (branch == "moveStorage")
                {
                    game.ZoneManager.MoveToGraveyard(storage, 1);
                    game.ZoneManager.AttachAndRegister(storage, CouncilMarks.GetCouncil(game.ZoneManager, 1));
                }
                JzWmFixture.Settle(game);
                Assert.AreEqual(branch == "seal" ? CardZone.SealedZone : CardZone.Graveyard, spell.CurrentZone, branch);
                if (branch == "seal") Assert.AreEqual(storage.UID, spell.SealedBy?.UID);
                Assert.AreEqual(1, gateway.CountOf(ChoiceRequest.Kind.SelectTriggerOrder), branch);
            }
        }

        [Scenario("SCN-WM055-ASYNC-SORCERY-CLEANUP-TRIGGER")]
        public void TestWM055_续算结束后入墓并单独开启排序窗口()
        {
            var game = BtFixture.Game();
            var storage = InstallStorage(game);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });
            var template = SorceryProbe("TS_wm055_async");
            template.EffectDataList[0].Actions.Add(new Script.Data.Effects.EffectAction
            {
                Verb = Script.Data.Effects.ActionVerb.Search,
                Args = new Godot.Collections.Array<string> { "类别:角色", "手牌", "", "牌库" },
            });
            var spell = game.CardManager.CreateCardInstance(template, 1);
            var pick = game.CardManager.CreateCardInstance(JzWmFixture.Probe("TS_wm055_pick"), 1);
            game.TurnManager.ReturnCardToDeck(pick, 1, toTop: true);
            game.ZoneManager.MoveToHand(spell, 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID, null, null));
            Top(game);
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, gateway.PendingRequestAt(0)?.RequestKind);
            Assert.AreEqual(CardZone.Stack, spell.CurrentZone);
            gateway.AnswerAt(0, pick.UID);
            Assert.AreEqual(CardZone.Hand, pick.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerOrderAt(0, 0);
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
            Top(game);
            Assert.AreEqual(storage.UID, spell.SealedBy?.UID);
        }

        /// <summary>
        /// 【R36·2026-12-01 用户裁定】WM055 是**常规触发**，不是替代式效应：
        /// 「触发效果推送的时候在原子锁内，实际结算的时候在原子锁释放后这张卡在墓地。
        ///   所以这张卡描述是有一些问题的，并不是替代式效应。按常规触发效果处理。」
        ///
        /// 旧实现把"送墓"直接改道成"封印"（牌**从不进墓地**，墓地进场触发也就永远不会派发）。
        /// 现在先照常送墓、再由触发效果把它从墓地搬到储存卡上。
        ///
        /// 判别力：把 `TurnManager` 两处收尾改回"先判封印、不送墓"，本用例的 `graveVisits` 立刻变 0。
        /// 只断言最终态（`SealedZone`＋不在墓地）是**看不出**这个差别的——上一版三条绿例就是这样漏掉的。
        /// </summary>
        [Scenario("SCN-WM055-SORCERY-ENTERS-GRAVEYARD-THEN-SEALED")]
        public void TestWM055_法术牌确实先进墓地再由触发效果封入储存卡()
        {
            var game = BtFixture.Game();
            var storage = InstallStorage(game);
            game.PlayerManager.GrantTemporaryMana(1, 3);

            var spell = game.CardManager.CreateCardInstance(SorceryProbe("TS_wm055_r36"), 1);
            game.ZoneManager.MoveToHand(spell, 1);

            // 记这张牌每一次"进墓地"——这是"主体事件真的发生了"的唯一直接证据。
            int graveVisits = 0;
            game.ZoneManager.OnCardMoved += (card, zone, owner, detail) =>
            {
                if (card != null && card.UID == spell.UID && zone == CardZone.Graveyard) graveVisits++;
            };

            Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID, null, null), "前置：法术牌应能打出");
            JzWmFixture.Settle(game);

            Assert.AreEqual(1, graveVisits, "★R36：主体事件照常——法术牌必须先真的进入墓地");
            Assert.AreEqual(CardZone.SealedZone, spell.CurrentZone, "再由触发效果从墓地封入储存卡");
            Assert.AreEqual(storage.UID, spell.SealedBy?.UID, "封印宿主＝瓦伦丁的储存卡");
            Assert.IsFalse(game.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Contains(spell),
                "最终态在封印区（搬运完成，不留在墓地）");
        }

        [Scenario("SCN-WM055-NO-STORAGE-GOES-TO-GRAVEYARD")]
        public void TestWM055_没有储存卡时法术牌照常进墓地()
        {
            var game = BtFixture.Game();
            game.PlayerManager.GrantTemporaryMana(1, 3);

            var spell = game.CardManager.CreateCardInstance(SorceryProbe("TS_wm055_plain"), 1);
            game.ZoneManager.MoveToHand(spell, 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID, null, null));
            JzWmFixture.Settle(game);

            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "没有储存卡 ⇒ 结算后照常进墓地（不得 fail-open）");
        }

        /// <summary>
        /// 触发资格取决于法术结算入墓时储存卡是否生效。
        /// 三条边界一起验，因为它们共用同一个判定点、任何一条 fail-open 都会把法术牌"吃掉"或漏吃：
        ///  ① 法术已入栈后储存卡才进场（响应窗口里响应自己的牌）⇒ 结算时它在场 ⇒ **封印**；
        ///  ② 响应期间储存卡离场 ⇒ 结算时不在场 ⇒ **不封印**，照常进墓地；
        ///  ③ 离场又回场 ⇒ 重新生效 ⇒ **封印**（同一实例回场，卡文没有"一次性"限制）。
        /// </summary>
        [Scenario("SCN-WM055-STORAGE-ENTERED-AFTER-STACK")]
        [Scenario("SCN-WM055-STORAGE-LEFT-DURING-RESPONSE")]
        [Scenario("SCN-WM055-STORAGE-REENTERED-DURING-RESPONSE")]
        public void TestWM055_储存卡在法术入栈后进场或响应期间进出场()
        {
            // ① 先入栈、储存卡随后进场
            var g1 = BtFixture.Game();
            g1.PlayerManager.GrantTemporaryMana(1, 3);
            var late = g1.CardManager.CreateCardInstance(SorceryProbe("TS_wm055_late"), 1);
            g1.ZoneManager.MoveToHand(late, 1);
            Assert.IsTrue(g1.PlayerActionService.PlayCard(1, late.UID, null, null));
            Assert.AreEqual(CardZone.Stack, late.CurrentZone, "前置：法术应停在栈上等结算");
            var storageLate = InstallStorage(g1);          // ← 入栈之后才进场
            JzWmFixture.Settle(g1);
            Assert.AreEqual(CardZone.SealedZone, late.CurrentZone,
                "结算那一刻储存卡在场 ⇒ 照常改封印（判定点是结算收尾，不是打出瞬间）");
            Assert.AreEqual(storageLate.UID, late.SealedBy?.UID, "封印宿主＝后进场的那张储存卡");

            // ② 响应期间离场 ⇒ 不封印
            var g2 = BtFixture.Game();
            var storageLeft = InstallStorage(g2);
            g2.PlayerManager.GrantTemporaryMana(1, 3);
            var left = g2.CardManager.CreateCardInstance(SorceryProbe("TS_wm055_left"), 1);
            g2.ZoneManager.MoveToHand(left, 1);
            Assert.IsTrue(g2.PlayerActionService.PlayCard(1, left.UID, null, null));
            g2.ZoneManager.MoveToGraveyard(storageLeft, 1);
            Assert.AreEqual(CardZone.Graveyard, storageLeft.CurrentZone, "前置：储存卡已离场");
            JzWmFixture.Settle(g2);
            Assert.AreEqual(CardZone.Graveyard, left.CurrentZone,
                "结算时储存卡不在场 ⇒ 不封印，照常进墓地（不得按\"曾经在场\"fail-open）");
            Assert.IsNull(left.SealedBy, "不得挂到已离场的储存卡上");

            // ③ 响应期间离场又回场 ⇒ 重新生效、照常封印
            var g3 = BtFixture.Game();
            var council = CouncilMarks.GetCouncil(g3.ZoneManager, 1);
            var storageBack = InstallStorage(g3);
            g3.PlayerManager.GrantTemporaryMana(1, 3);
            var back = g3.CardManager.CreateCardInstance(SorceryProbe("TS_wm055_back"), 1);
            g3.ZoneManager.MoveToHand(back, 1);
            Assert.IsTrue(g3.PlayerActionService.PlayCard(1, back.UID, null, null));
            g3.ZoneManager.MoveToGraveyard(storageBack, 1);
            g3.ZoneManager.AttachAndRegister(storageBack, council);
            Assert.AreEqual(CardZone.AttachedZone, storageBack.CurrentZone, "前置：储存卡已回场并重新结附");
            JzWmFixture.Settle(g3);
            Assert.AreEqual(CardZone.SealedZone, back.CurrentZone, "回场后重新生效 ⇒ 结算时照常封印");
            Assert.AreEqual(storageBack.UID, back.SealedBy?.UID);
        }

        // ==================== WM098 枯井 ====================

        /// <summary>把枯井结附到指定地区（`host=null` ＝「结附于地区」的生产落点）。</summary>
        private static CardInstance InstallWell(GameInitializer game, int owner = 1, int areaIndex = 0)
        {
            var well = game.CardManager.CreateCardInstance(Load("WM098"), owner);
            game.ZoneManager.AttachAndRegister(well, null, JzWmFixture.Area(game, areaIndex));
            return well;
        }

        [Scenario("SCN-WM098-ENEMY-FAMOUS-MILL-FORCED-SEAL")]
        public void TestWM098_敌方传闻牌磨入墓地后必须排序并响应封印触发()
        {
            var game = BtFixture.Game();
            var well = InstallWell(game, 1);
            Assert.AreEqual(CardZone.AttachedZone, well.CurrentZone, "前置：枯井应结附于地区");

            var legend = game.CardManager.CreateCardInstance(Load("CQ032"), 2);
            game.TurnManager.ReturnCardToDeck(legend, 2, toTop: true);
            var source = JzWmFixture.Field(game, JzWmFixture.Probe("TS_wm098_mill"));
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });
            game.EffectEngine.ResolveEffect(new Script.Data.Effects.EffectData
            {
                Actions = new Godot.Collections.Array<Script.Data.Effects.EffectAction>
                {
                    new() { Verb = Script.Data.Effects.ActionVerb.MillTopToGraveyard,
                        Args = new Godot.Collections.Array<string> { "1", "对手" } },
                },
            }, source, null);

            Assert.AreEqual(CardZone.Graveyard, legend.CurrentZone);
            var order = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, order?.RequestKind);
            Assert.AreEqual(well.UID, order.OptionUids.Single());
            Assert.IsTrue(order.OptionForced.Single());
            Assert.IsTrue(order.ForceChoice);
            gateway.CancelAt(0);
            Assert.AreEqual(well.UID, gateway.PendingRequestAt(0)?.OptionUids.Single());
            gateway.AnswerOrderAt(0, 0);
            Assert.AreEqual(CardZone.Graveyard, legend.CurrentZone, "入栈后仍可以响应封印触发");
            Assert.AreEqual("WM098_3_SealEnemyFamousFromGraveyard", game.StackManager.Entries.Single().EffectDataEffect?.EffectId);
            Top(game);

            Assert.AreEqual(CardZone.SealedZone, legend.CurrentZone);
            Assert.AreEqual(well.UID, legend.SealedBy?.UID, "封印宿主＝枯井");
            Assert.IsTrue(well.SealedCards.Contains(legend), "枯井的封印名单里应有这张牌");
            Assert.IsFalse(game.ZoneManager.GetZoneCards(CardZone.Graveyard, 2).Contains(legend));
        }

        [Scenario("SCN-WM098-BLOCK-ENEMY-FAMOUS-ABILITIES")]
        public void TestWM098_阻止敌方传闻发动并保留本方传闻()
        {
            var game = BtFixture.Game();
            var well = InstallWell(game, 1);
            var target = JzWmFixture.Field(game, JzWmFixture.Probe("TS_wm098_famous_target"));
            var gateway = TestGateway.Install(game, new AutoAnswerGateway { PreferUid = target.UID });
            var radio = game.CardManager.CreateCardInstance(Load("WM095"), 2);
            game.ZoneManager.AttachAndRegister(radio, CouncilMarks.GetCouncil(game.ZoneManager, 2));
            var enemyInherent = game.CardManager.CreateCardInstance(Load("CQ032"), 2);
            var enemyGranted = game.CardManager.CreateCardInstance(Load("JC077"), 2);
            var enemyExplicit = game.CardManager.CreateCardInstance(Load("XG022"), 2);
            var ownInherent = game.CardManager.CreateCardInstance(Load("CQ032"), 1);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Secret, 1);

            void PutHandCardInGraveyardByEffect(CardInstance card)
            {
                game.ZoneManager.MoveToHand(card, card.OwnerId);
                Assert.IsTrue(FamousKeywordRule.WasFamousAtGraveyardOrigin(card));
                game.ZoneManager.MoveToGraveyard(card, card.OwnerId, GraveyardEntryCause.Effect, byEffect: true);
            }

            PutHandCardInGraveyardByEffect(enemyInherent);
            PutHandCardInGraveyardByEffect(enemyGranted);
            PutHandCardInGraveyardByEffect(enemyExplicit);
            Assert.IsTrue(game.StackManager.IsEmpty);
            Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.SelectTriggerOrder));
            game.ZoneManager.MoveToHand(enemyExplicit, 2);

            PutHandCardInGraveyardByEffect(ownInherent);
            Assert.AreEqual("Keyword_传闻", game.StackManager.Entries.Single().EffectDataEffect?.EffectId);
            Top(game);
            Assert.AreEqual(target.UID, ownInherent.SealedBy?.UID);

            game.ZoneManager.MoveToGraveyard(well, 1);
            foreach (var enemy in new[] { enemyInherent, enemyGranted })
            {
                PutHandCardInGraveyardByEffect(enemy);
                Assert.AreEqual("Keyword_传闻", game.StackManager.Entries.Single().EffectDataEffect?.EffectId);
                Top(game);
                Assert.AreEqual(target.UID, enemy.SealedBy?.UID);
            }
            PutHandCardInGraveyardByEffect(enemyExplicit);
            Assert.AreEqual("XG022_3_Famous", game.StackManager.Entries.Single().EffectDataEffect?.EffectId);
            Top(game);
            Assert.AreEqual(target.UID, enemyExplicit.SealedBy?.UID);
        }

        [Scenario("SCN-WM098-NOT-LEGEND-OR-NOT-ENEMY-GOES-TO-GRAVEYARD")]
        public void TestWM098_非传闻或本方牌照常进墓地()
        {
            var game = BtFixture.Game();
            InstallWell(game, 1);
            TestGateway.Install(game);

            var plain = game.CardManager.CreateCardInstance(Load("XQ052"), 2);   // 敌方，但**不带**传闻
            game.ZoneManager.MoveToDeckTop(plain, 2);
            game.ZoneManager.MoveToGraveyard(plain, 2);
            Assert.AreEqual(CardZone.Graveyard, plain.CurrentZone, "卡文只认『传闻卡牌』⇒ 非传闻照常进墓地");

            var ownLegend = game.CardManager.CreateCardInstance(Load("CQ032"), 1);   // 传闻牌，但属于本方
            game.ZoneManager.MoveToDeckTop(ownLegend, 1);
            game.ZoneManager.MoveToGraveyard(ownLegend, 1);
            Assert.AreEqual(CardZone.Graveyard, ownLegend.CurrentZone, "卡文只认『**敌方**』牌 ⇒ 本方传闻牌照常进墓地");
        }

        [Scenario("SCN-WM098-SEALS-RETURN-TO-OWNER-HAND-ON-LEAVE")]
        public void TestWM098_离场时封印牌回各自拥有者手牌()
        {
            var game = BtFixture.Game();
            var well = InstallWell(game, 1);
            TestGateway.Install(game);

            var foe = game.CardManager.CreateCardInstance(Load("XQ052"), 2);
            game.ZoneManager.MoveToDeckTop(foe, 2);
            Assert.IsTrue(game.TurnManager.SealCard(foe, well), "前置：把敌方牌封印在枯井上");
            var mine = game.CardManager.CreateCardInstance(Load("XQ052"), 1);
            game.ZoneManager.MoveToHand(mine, 1);
            Assert.IsTrue(game.TurnManager.SealCard(mine, well), "前置：把本方牌也封印在枯井上");
            JzWmFixture.Settle(game);
            Assert.AreEqual(2, well.SealedCards.Count, "前置：枯井上封着两张牌");

            game.ZoneManager.MoveToGraveyard(well, 1);
            JzWmFixture.Settle(game);

            Assert.AreEqual(CardZone.Hand, foe.CurrentZone);
            Assert.AreEqual(2, foe.OwnerId);
            Assert.IsTrue(game.TurnManager.GetHandOf(2).Contains(foe));
            Assert.AreEqual(CardZone.Hand, mine.CurrentZone, "**本方**封印牌仍按缺省规则回拥有者手牌");
            Assert.AreEqual(0, well.SealedCards.Count, "离开后枯井上不该再残留封印关系");
        }

        // ==================== R01–R06（2026-11-30 十问复核工单） ====================

        /// <summary>
        /// 【R02】「该能力不能被响应」写在 WM094 的**附属激活能力**上：
        ///  · 发动它 ⇒ 入栈的是**效果型**条目（`IsCard=false`、`FromActivation=true`）⇒ 必须真的锁住响应；
        ///  · 打出 WM094 **本体** ⇒ 卡片型条目只认"打出这张卡"的声明，那条激活能力不得波及本体。
        /// 旧实现两头都错：跳过非卡牌条目（漏），又扫整卡全部效果（误伤本体）。
        /// </summary>
        [Scenario("SCN-WM094-NONRESPONSIVE-SCOPE")]
        public void TestWM094_不能被响应只约束该能力不波及本体()
        {
            var game = BtFixture.Game();
            var hq = InstallHeadquarters(game);

            // ② 先验"本体不受波及"（此段用手工条目压在堆叠上，等价于打出入栈那一刻；
            //    真实 `PlayCard` 需要目标＋忠诚，跑完会立刻结算，拿不到"在堆叠上"这一瞬）。
            var body = game.CardManager.CreateCardInstance(Load("WM094"), 1);
            Assert.IsTrue(game.StackManager.Push(new StackEntry(1, body) { Kind = ResolveKind.PlayToArea }),
                "前置：把 WM094 本体压入堆叠");
            Assert.IsFalse(game.TurnManager.IsStackLockedByNonResponsivePlay(),
                "★打出的 WM094 本体可被正常响应（旧实现扫整卡效果 ⇒ 读到激活能力上的字段 ⇒ 误锁）");
            game.StackManager.Clear();
            Assert.IsFalse(game.TurnManager.IsStackLockedByNonResponsivePlay(), "清空堆叠后自然是放行的");

            // 对照：真正"打出即不能被响应"的卡（JZ042 走 `OnSorceryCast`，是出牌级声明）仍要锁
            var sorcery = game.CardManager.CreateCardInstance(Load("JZ042"), 1);
            Assert.IsTrue(game.StackManager.Push(new StackEntry(1, sorcery)
                { Kind = ResolveKind.EventToGraveyard }), "前置：压入一张『不能被响应』的事务卡");
            Assert.IsTrue(game.TurnManager.IsStackLockedByNonResponsivePlay(),
                "出牌级声明（OnSorceryCast ＋ CannotBeRespondedTo）仍必须锁住响应（旧用户不得被放宽）");
            game.StackManager.Clear();

            // ① 真实发动 WM094 的行动能力 ⇒ 能力条目在堆叠上 ⇒ 必须锁住响应
            var covert = game.CardManager.CreateCardInstance(Cheap("nr-target"), 1);
            game.ZoneManager.MoveToHand(covert, 1);
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.PlayerActionService.DeployCovert(1, covert.UID, JzWmFixture.Area(game, 0)));
            var gw = TestGateway.Install(game);
            gw.NumberAnswer = 1;
            Assert.IsTrue(game.PlayerActionService.TryBeginActivationChoiceOnline(
                1, hq.UID, "WM094_1_LockCovertX", covert.UID, covert.VersionId), "前置：行动X 应能发动");
            Assert.AreEqual(1, game.StackManager.Entries.Count, "前置：能力条目已入栈、尚未结算");
            Assert.IsTrue(game.TurnManager.IsStackLockedByNonResponsivePlay(),
                "★真实发动后『该能力不能被响应』必须挡住在栈上的响应（旧实现跳过效果型条目 ⇒ 漏）");

            JzWmFixture.Settle(game);
            Assert.IsFalse(game.TurnManager.IsStackLockedByNonResponsivePlay(),
                "结算清理后必须恢复（否则一次发动把整局都锁死）");
        }

        /// <summary>
        /// 【R04】卡文是「当你**从手中打出**一张法术牌时，在其**结算后**将该牌封印在储存卡上」。
        /// 结算收尾那一刻 `CurrentZone` 恒为 `Stack`，手牌/墓地/资产区打完完全同形 ⇒
        /// 手牌打出的法术在打出条目上记录堆叠版本，墓地打出的法术也照常结算入墓。
        /// </summary>
        [Scenario("SCN-WM055-ONLY-FROM-HAND")]
        public void TestWM055_从墓地打出的法术不封印照常进墓地()
        {
            var game = BtFixture.Game();
            var storage = InstallStorage(game);
            game.PlayerManager.GrantTemporaryMana(1, 6);

            // ① 手上打出 ⇒ 封印（与既有用例同口径，这里再确认一次作为对照）
            var handSpell = game.CardManager.CreateCardInstance(SorceryProbe("TS_wm055_hand2"), 1);
            game.ZoneManager.MoveToHand(handSpell, 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, handSpell.UID, null, null));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.SealedZone, handSpell.CurrentZone, "对照：手牌打出 ⇒ 改为封印");

            // ② 墓地打出（`PlayableFromGraveyard` 是合法来源区）⇒ **不**封印，照常留在墓地
            var graveSpell = game.CardManager.CreateCardInstance(SorceryProbe("TS_wm055_grave2"), 1);
            graveSpell.PlayerTemplate.PlayableFromGraveyard = true;
            game.ZoneManager.MoveToGraveyard(graveSpell, 1);
            Assert.AreEqual(CardZone.Graveyard, graveSpell.CurrentZone, "前置：这张法术在墓地");
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, graveSpell.UID, null, null),
                "前置：『可从墓地打出』的法术应从墓地打得出");
            JzWmFixture.Settle(game);

            Assert.AreEqual(CardZone.Graveyard, graveSpell.CurrentZone,
                "★不是从**手中**打出 ⇒ 不走 WM055 封印，结算后仍在墓地");
            Assert.IsNull(graveSpell.SealedBy, "不得被挂到储存卡上（旧实现会误封印）");
        }

        /// <summary>
        /// 【R05】"文本空白＝印刷文本失活（失去效果）"必须参与跨地区势力门禁。
        /// `IsTextBlank` 由引擎单独维护（`_textBlankedCards`），**不会**把声明从 `EffectiveEffects` 里摘掉 ⇒
        /// 旧实现只看列表，被 JC101 清空文本的张角照样跨区计分。
        /// </summary>
        [Scenario("SCN-WM079-TEXT-BLANK-EXCLUDED")]
        public void TestWM079_文本空白后不再跨区参与势力对抗()
        {
            var game = BtFixture.Game();
            var zhangjiao = JzWmFixture.Field(game, Load("WM079"), 1, 0);
            string areaZ = zhangjiao.ZoneDetailId;
            string areaP = new[] { JzWmFixture.Area(game, 0), JzWmFixture.Area(game, 1) }
                .First(a => a != areaZ);
            var passerby = game.CardManager.CreateCardInstance(Load("XQ052"), 1);
            game.ZoneManager.MoveToArea(passerby, areaP, 1);

            Assert.IsTrue(game.EffectEngine.CrossAreaPowerContribution(areaP, 1) > 0,
                "前置：文本正常时张角会跨区参与");

            // JC101 结附到张角 ⇒ 宿主印刷文本视作空白（真实清空通道，不是直接改字段）
            var blanker = game.CardManager.CreateCardInstance(Load("JC101"), 2);
            game.ZoneManager.AttachAndRegister(blanker, zhangjiao);
            Assert.IsTrue(game.EffectEngine.IsTextBlank(zhangjiao),
                "前置：JC101 结附后张角的印刷文本应被视作空白");

            Assert.AreEqual(0, game.EffectEngine.CrossAreaPowerContribution(areaP, 1),
                "★文本空白 ⇒ 失去效果 ⇒ 不再参与异地区势力对抗");
            int pm = AreaStatsCalculator.SumPlayerValue(game.ZoneManager, game.PlayerManager, areaP, 1,
                CombatManager.CombatType.Power);
            Assert.AreEqual(AreaStatsCalculator.ValueOf(passerby, CombatManager.CombatType.Power, game.PlayerManager), pm,
                "锚点自己仍在，但不再有张角那一笔（未清空时会多出 zjPower）");
        }

        /// <summary>
        /// 【R06】卡文是两个来源：「敌方玩家**从手中弃掉**一张传闻卡牌，**或**有传闻卡牌**从敌方牌库置入墓地**」。
        /// 手牌进墓地的路径很多（弃牌 / 效果直接送墓 / 支付弃牌代价…），
        /// `MoveToGraveyard` 那一层分不出"是不是弃掉" ⇒ 必须带致因（`GraveyardEntryCause`）。
        /// </summary>
        [Scenario("SCN-WM098-HAND-ONLY-WHEN-DISCARDED")]
        public void TestWM098_手牌须真的被弃掉才触发封印()
        {
            var game = BtFixture.Game();
            var well = InstallWell(game, 1);
            TestGateway.Install(game);

            // ① 真实规则弃牌仍触发枯井。
            var discarded = game.CardManager.CreateCardInstance(Load("CQ032"), 2);   // 卡面印刷「传闻」
            game.ZoneManager.MoveToHand(discarded, 2);
            Assert.IsTrue(game.TurnManager.DiscardCards(2, new[] { discarded }) > 0, "前置：应真的弃出一张");
            Assert.AreEqual(CardZone.Graveyard, discarded.CurrentZone);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.SealedZone, discarded.CurrentZone,
                "从手中弃掉的敌方传闻牌触发枯井");
            Assert.AreEqual(well.UID, discarded.SealedBy?.UID, "封印宿主＝枯井");

            // ② 手牌被**效果直接送进墓地**（不是弃掉）⇒ 照常进墓地
            var dumped = game.CardManager.CreateCardInstance(Load("CQ032"), 2);
            game.ZoneManager.MoveToHand(dumped, 2);
            game.ZoneManager.MoveToGraveyard(dumped, 2, GraveyardEntryCause.Effect, byEffect: true);
            Assert.AreEqual(CardZone.Graveyard, dumped.CurrentZone,
                "★不是『弃掉』（效果直接把牌从手牌送去墓地）⇒ 卡文未许可封印，照常进墓地");
            Assert.IsNull(dumped.SealedBy, "不得被挂到枯井上");

            // ③ 从牌库置入墓地不区分致因（卡文就是「从敌方牌库置入墓地」）⇒ 仍封印
            var milled = game.CardManager.CreateCardInstance(Load("CQ032"), 2);
            game.ZoneManager.MoveToDeckTop(milled, 2);
            game.ZoneManager.MoveToGraveyard(milled, 2);
            Assert.AreEqual(CardZone.Graveyard, milled.CurrentZone);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.SealedZone, milled.CurrentZone, "牌库入墓不区分致因");
        }

        // ==================== WM095 午夜电台：跨卡授予【传闻】 ====================

        [Scenario("SCN-WM095-GRANT-FAMOUS-TO-OWNED")]
        public void TestWM095_本方拥有的梦境梦魇幽灵牌获得传闻()
        {
            var game = BtFixture.Game();
            var radio = game.CardManager.CreateCardInstance(Load("WM095"), 1);
            game.ZoneManager.AttachAndRegister(radio, CouncilMarks.GetCouncil(game.ZoneManager, 1));

            var ghost = game.CardManager.CreateCardInstance(Load("JC077"), 1);   // 子类别「幽灵」
            game.ZoneManager.MoveToHand(ghost, 1);
            Assert.IsFalse(ghost.HasActiveKeyword(FamousKeywordRule.Keyword),
                "前置：这张牌自己不是传闻牌");
            Assert.IsTrue(FamousKeywordRule.HasEffectiveFamous(ghost),
                "★午夜电台在场 ⇒ 本方拥有的幽灵牌获得【传闻】（跨区：它还在手牌里）");
            Assert.IsTrue(game.EffectEngine.HasGrantedLegend(ghost), "授予的唯一查询也要为真");

            // 「你**拥有**的牌」：敌方拥有的同类牌不授予
            var enemyGhost = game.CardManager.CreateCardInstance(Load("JC077"), 2);
            game.ZoneManager.MoveToHand(enemyGhost, 2);
            Assert.IsFalse(FamousKeywordRule.HasEffectiveFamous(enemyGhost),
                "敌方拥有的幽灵牌不受本方午夜电台影响（卡文写『你拥有的』）");

            // 不属于三类子类别 ⇒ 不授予
            var plain = game.CardManager.CreateCardInstance(Load("XQ052"), 1);   // 人类/罪犯
            game.ZoneManager.MoveToHand(plain, 1);
            Assert.IsFalse(FamousKeywordRule.HasEffectiveFamous(plain),
                "梦境/梦魇/幽灵以外的牌不获得传闻");

            // 离场即撤销（持续声明的生命周期）
            game.ZoneManager.MoveToGraveyard(radio, 1);
            Assert.IsFalse(FamousKeywordRule.HasEffectiveFamous(ghost),
                "★午夜电台离场 ⇒ 授予立刻撤销（不需要额外注销通道）");
        }

        [Scenario("SCN-WM095-GRANTED-FAMOUS-SEALED-BY-WELL")]
        public void TestWM095_被授予传闻的牌同样被枯井命中()
        {
            var game = BtFixture.Game();
            InstallWell(game, 1);                                              // 本方枯井（只封**敌方**牌）
            var enemyRadio = game.CardManager.CreateCardInstance(Load("WM095"), 2);
            game.ZoneManager.AttachAndRegister(enemyRadio, CouncilMarks.GetCouncil(game.ZoneManager, 2));
            TestGateway.Install(game);

            var ghost = game.CardManager.CreateCardInstance(Load("JC077"), 2);  // 敌方的幽灵牌
            game.ZoneManager.MoveToHand(ghost, 2);
            Assert.IsTrue(FamousKeywordRule.HasEffectiveFamous(ghost),
                "前置：它通过敌方午夜电台获得了传闻（印刷面并没有）");

            Assert.IsTrue(game.TurnManager.DiscardCards(2, new[] { ghost }) > 0, "前置：真的弃出一张");
            Assert.AreEqual(CardZone.Graveyard, ghost.CurrentZone);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.SealedZone, ghost.CurrentZone,
                "★枯井与午夜电台共用同一个『有效传闻』查询 ⇒ 被授予的传闻一样会被封印（"
                + "旧实现只查模板印刷关键词 ⇒ 这张牌照常进墓地）");
        }

        // ==================== WM018 镇魂曲：结附本方秘社 + 墓地全局封锁 ====================

        /// <summary>构造一份「墓地行动」声明（只为触发权威门禁，不关心效果本体）。</summary>
        private static Script.Data.Effects.EffectData GraveActionProbe() => new()
        {
            EffectId = "TEST_GraveyardActionProbe",
            Timing = Script.Data.Effects.EffectTiming.CharacterActivated,
            Scope = Script.Data.Effects.ZoneScope.Graveyard,
            ActivateWindow = "行动",
        };

        [Scenario("SCN-WM018-GRAVEYARD-LOCK")]
        public void TestWM018_墓地封锁的四处门禁()
        {
            var game = BtFixture.Game();
            var cursed = AttachPathToCouncil(game, "WM018");         // 结附于本方秘社
            Assert.IsTrue(game.EffectEngine.IsGraveyardLocked(), "前置：结附在场 ⇒ 墓地处于封锁");

            var dead = game.CardManager.CreateCardInstance(Load("XQ052"), 1);
            game.ZoneManager.MoveToGraveyard(dead, 1);
            Assert.AreEqual(CardZone.Graveyard, dead.CurrentZone, "前置：这张牌在墓地");
            var headquarters = new Script.Game.Entities.CardInstance(dead.PlayerTemplate)
                { CurrentZone = CardZone.HeadquartersZone, ControllerId = 2 };
            using (game.EffectEngine.BeginLegalityProjection())
            {
                Assert.IsTrue(game.EffectEngine.IsGraveyardLocked(dead));
                Assert.IsFalse(game.EffectEngine.IsGraveyardLocked(headquarters), "对方总部不沿用普通墓地的封锁");
                Assert.IsTrue(game.EffectEngine.IsGraveyardLocked(), "总部检查不污染普通墓地");
            }

            // ① 目标资格：墓地里的牌连候选都出不来（取目标阶段与结算复检走同一个 Evaluate）
            var graveSpec = new Script.Data.Effects.TargetSpec { Kind = TargetKind.Graveyard };
            Assert.AreEqual(0, TargetZonePool.Collect(graveSpec, 1, game.ZoneManager).Count,
                "★封锁期间墓地目标候选必须为空");
            var judge = TargetValidity.Evaluate(graveSpec, dead,
                TargetEvaluationContext.Selection(null, game.PlayerManager, 1));
            Assert.IsFalse(judge.valid, "★结算复检同样判非法（不会出现『能选不能用』）");

            // ② 墓地行动
            Assert.IsFalse(game.EffectEngine.ActivateAbility(dead, GraveActionProbe(), null),
                "★封锁期间不能在墓地中发动行动");

            // ③ 从墓地进场（角色/附属）
            game.ZoneManager.MoveToArea(dead, JzWmFixture.Area(game, 0), 1);
            Assert.AreEqual(CardZone.Graveyard, dead.CurrentZone, "★封锁期间角色不能从墓地进场");

            // ④ 解除：封锁卡离场后四处全部恢复
            game.ZoneManager.MoveToGraveyard(cursed, 1);
            Assert.IsFalse(game.EffectEngine.IsGraveyardLocked(), "封锁卡离场 ⇒ 立即解除");
            Assert.IsTrue(TargetZonePool.Collect(graveSpec, 1, game.ZoneManager).Count > 0,
                "解除后墓地目标候选恢复");
            game.ZoneManager.MoveToArea(dead, JzWmFixture.Area(game, 0), 1);
            Assert.AreEqual(CardZone.AreaZone, dead.CurrentZone, "解除后可以正常从墓地进场");
        }

        // ==================== WM067 尖鸣突变体：隐秘能力框空白 + 快速行动封印 ====================

        [Scenario("SCN-WM067-BLANK-SECRET-BOX")]
        public void TestWM067_未横置时隐秘能力框视作空白()
        {
            var game = BtFixture.Game();
            var mutant = JzWmFixture.Field(game, Load("WM067"), 1, 0);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            game.EffectEngine.ReevaluatePrereqs(1);

            Assert.IsTrue(game.EffectEngine.IsSecretBoxBlanked(), "未横置 ⇒ 双方隐秘能力框空白");
            Assert.AreEqual(0, mutant.GetAttribute("创伤"),
                "★空白期间连本卡自己的「【隐秘】创伤1」也不成立（用户裁定＝两者都封）");

            // 计分侧：隐秘值按 0 计，印刷费用照算（WM018 印刷费 1 ＋ 隐秘 +4）
            var probe = game.CardManager.CreateCardInstance(Load("WM018"), 1);
            Assert.AreEqual(5, Script.Manager.SecretDuelRule.Score(probe), "前置：不空白时＝1+4");
            Assert.AreEqual(1, Script.Manager.SecretDuelRule.Score(probe, blankSecretBox: true),
                "★空白时隐秘值不计，只留印刷费用");

            // 横置 ⇒ 恢复正常（换一局：场上没有未横置的同类卡时全局空白才解除）
            var tappedGame = BtFixture.Game();
            var tapped = JzWmFixture.Field(tappedGame, Load("WM067"), 1, 0);
            tapped.IsTapped = true;
            CouncilMarks.Add(tappedGame.ZoneManager, tappedGame.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsFalse(tappedGame.EffectEngine.IsSecretBoxBlanked(), "已横置 ⇒ 不封锁隐秘框");
            Assert.AreEqual(1, tapped.GetAttribute("创伤"), "恢复后「【隐秘】创伤1」成立");
        }

        [Scenario("SCN-WM067-QUICK-SEAL-ONTO-ICON")]
        public void TestWM067_快速行动横置封印到有黑眼或白眼的角色()
        {
            var game = BtFixture.Game();
            var mutant = JzWmFixture.Field(game, Load("WM067"), 1, 0);

            // 目标：敌方、调查 1（＝具有［黑眼］图标）
            var iconTarget = Cheap("icon-target");
            iconTarget.Investigation = 1;
            var victim = JzWmFixture.Field(game, iconTarget, 2, 0);

            var eff = mutant.PlayerTemplate.EffectDataList
                .First(e => e.EffectId == "WM067_3_QuickSealOntoIconCharacter");
            Assert.IsTrue(game.EffectEngine.ActivateAbility(mutant, eff, victim), "有合法目标 ⇒ 可以发动");
            // 「横置」是**发动代价**，入堆叠前就付 ⇒ 此刻还没结算，姿态必须是横置。
            Assert.IsTrue(mutant.IsTapped, "「横置」是发动代价（入堆叠前支付）");
            JzWmFixture.Settle(game);

            // 【WM066 裁定·2026-12-08】"版本号更新时应清除横置、临时状态和指示物"。
            // 本卡是**把自己**封印到目标角色上 ⇒ 进封印区即升版，发动代价付掉的那次横置
            // 随版本更新被清掉。旧断言要求"封印后仍横置"，与新裁定直接冲突，已按新判据反转；
            // 代价确实付过这一事实由上一条（结算前）断言守住，不靠封印后的姿态倒推。
            Assert.IsFalse(mutant.IsTapped, "进封印区升版 ⇒ 清除横置（WM066 裁定）");
            Assert.AreEqual(CardZone.SealedZone, mutant.CurrentZone, "★应被封印而不是留在争夺区");
            Assert.AreEqual(victim.UID, mutant.SealedBy?.UID, "★封印宿主＝目标角色");

            // 后续两条动作的条件与可选性（结构口径：秘社无【隐秘】时根本不问）
            Assert.IsTrue(eff.Actions[1].Optional && eff.Actions[1].RequirePredicate == "CouncilMarkAtLeast"
                          && eff.Actions[1].RequireParam == "隐秘,1",
                "「你可以横置该角色」＝动作级可选 ＋ 【隐秘】条件");
            Assert.IsTrue(eff.Actions[2].ThenDependent
                          && eff.Actions[2].RequirePredicate == "CouncilMarkAtLeast",
                "「然后抓一张牌」＝从属段（横置那步没做就不抓）");
        }

        // ==================== WM081 井中厉鬼：灵体/不能移动/墓地行动/创伤X ====================

        [Scenario("SCN-WM081-SPIRIT-CANNOT-MOVE")]
        public void TestWM081_灵体与不能移动()
        {
            var game = BtFixture.Game();
            var ghost = JzWmFixture.Field(game, Load("WM081"), 1, 0);
            Assert.IsTrue(ghost.HasActiveKeyword("灵体"), "① 灵体是持续授予的关键词");
            Assert.IsFalse(FamousKeywordRule.HasEffectiveFamous(ghost), "（顺带确认不是靠传闻冒充）");

            // 不能移动：机动/效果移动/置换的唯一收口是 `CardManager.MoveCardToArea`
            var other = JzWmFixture.Area(game, 1);
            Assert.IsFalse(game.CardManager.MoveCardToArea(ghost, other), "★不能移动：移动被拒");
            Assert.AreEqual(JzWmFixture.Area(game, 0), ghost.ZoneDetailId, "原地不动");
        }

        [Scenario("SCN-WM081-GRAVEYARD-ACTION-BY-WELL")]
        public void TestWM081_墓地行动2横置枯井从墓地进场到枯井所在地区()
        {
            var game = BtFixture.Game();
            var well = InstallWell(game, 1, areaIndex: 1);              // 枯井在「地区二」
            var buried = game.CardManager.CreateCardInstance(Load("WM081"), 1);
            game.ZoneManager.MoveToGraveyard(buried, 1);
            game.PlayerManager.GrantTemporaryMana(1, 2);

            var eff = buried.PlayerTemplate.EffectDataList
                .First(e => e.EffectId == "WM081_2_GraveyardActionUnsealByWell");
            Assert.IsTrue(game.EffectEngine.ActivateAbility(buried, eff, null), "付得出 2 费 ＋ 横置枯井 ⇒ 可以发动");
            // 响应发动入口不能污染已入栈的代价事实，即使该次发动最终被拒绝。
            Assert.IsFalse(game.EffectEngine.ActivateAbility(buried, eff, null), "第二次没有可横置的枯井");
            JzWmFixture.Settle(game);

            Assert.IsTrue(well.IsTapped, "★枯井被横置（代价在入堆叠前支付）");
            Assert.AreEqual(CardZone.AreaZone, buried.CurrentZone, "★从墓地放置进场");
            Assert.AreEqual(well.ZoneDetailId, buried.ZoneDetailId, "★落点＝那张枯井所在的地区（不是别的地区）");
        }

        [Scenario("SCN-WM081-GRAVE-MOVES-ONLY-LOCKED-SOURCE")]
        public void TestWM081_墓地行动只让发动实例进场且不给同名选择窗()
        {
            foreach (bool respond in new[] { false, true })
            {
                var game = BtFixture.Game();
                var well = InstallWell(game, 1, areaIndex: 1);
                var other = BtFixture.Grave(game, Load("WM081"));
                var source = BtFixture.Grave(game, Load("WM081"));
                var gateway = TestGateway.InstallAny(game, new AutoAnswerGateway { PreferUid = other.UID });
                var effect = BtFixture.Effect(source, "WM081_2_GraveyardActionUnsealByWell");
                Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, effect, null));
                BtFixture.AssertStacked(game, source);
                Assert.IsTrue(well.IsTapped);
                Assert.AreEqual(CardZone.Graveyard, source.CurrentZone);

                if (respond) BtFixture.Response(game, "XQ049_zangli", source);
                JzWmFixture.Settle(game);
                Assert.AreEqual(respond ? CardZone.Deck : CardZone.AreaZone, source.CurrentZone,
                    "结算只处理发动时墓地中的来源实例");
                Assert.AreEqual(CardZone.Graveyard, other.CurrentZone, "从不改选同名牌");
                if (!respond) Assert.AreEqual(well.ZoneDetailId, source.ZoneDetailId);
                Assert.AreEqual(0, gateway.CountOf(Script.Net.ChoiceRequest.Kind.SelectZoneCard),
                    "卡文已经指定实例，不需第二次选牌");
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-WM081-TRAUMA-BY-WELL-SEALS")]
        [Scenario("SCN-BQ008-DOUBLE-ANCHORS-LEAVES-WELL-COUNT-PHYSICAL")]
        public void TestWM081_行动横置按枯井封印数造成创伤()
        {
            var game = BtFixture.Game();
            var well = InstallWell(game, 1, areaIndex: 0);
            var ghost = JzWmFixture.Field(game, Load("WM081"), 1, 0);
            var victim = JzWmFixture.Field(game, Cheap("trauma-target"), 2, 0);

            JzWmFixture.Field(game, JzWmFixture.Load("BQ", "BQ008_feinandierhaliman"));
            var wellAnchor = BtFixture.Hand(game, "BQ009_jingshenmaodian");
            var councilAnchor = BtFixture.Hand(game, "BQ009_jingshenmaodian");
            Assert.IsTrue(game.TurnManager.SealCard(wellAnchor, well));
            var otherSeal = game.CardManager.CreateCardInstance(Load("XQ052"), 2);
            game.ZoneManager.MoveToHand(otherSeal, 2);
            Assert.IsTrue(game.TurnManager.SealCard(otherSeal, well));
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            Assert.IsTrue(game.TurnManager.SealCard(councilAnchor, council));
            JzWmFixture.Settle(game);
            Assert.AreEqual(2, JzWmFixture.Count(game, ghost, "计数:秘社封印牌:自己"));
            Assert.AreEqual(2, well.SealedCards.Count, "前置：枯井上有 2 张封印牌");

            var eff = ghost.PlayerTemplate.EffectDataList
                .First(e => e.EffectId == "WM081_3_ActionTraumaByWellSeals");
            Assert.IsTrue(game.EffectEngine.ActivateAbility(ghost, eff, victim), "有合法本地区目标 ⇒ 可以发动");
            JzWmFixture.Settle(game);

            Assert.IsTrue(ghost.IsTapped, "「横置」是发动代价");
            Assert.AreEqual(2, victim.Trauma, "★造成 X＝2 点**创伤**（落成「创伤标志」，不是普通伤害）");
            Assert.AreEqual(0, victim.Damage, "创伤不记在普通伤害上");
        }

        [Scenario("SCN-WM081-TRAUMA-CAN-TARGET-SELF")]
        public void TestWM081_创伤行动可选本地区的自身()
        {
            var game = BtFixture.Game();
            var well = InstallWell(game, 1, areaIndex: 0);
            var ghost = JzWmFixture.Field(game, Load("WM081"), 1, 0);
            Assert.IsTrue(game.TurnManager.SealCard(BtFixture.Hand(game, "WM005_jiangongshijie", 2), well));
            BtFixture.Action(game);
            var effect = BtFixture.Effect(ghost, "WM081_3_ActionTraumaByWellSeals");
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(ghost, effect, ghost), "卡文未排除本地区的自身");
            Assert.IsTrue(ghost.IsTapped);
            Assert.AreEqual(ghost.UID, game.StackManager.Top?.TargetCardUid);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, ghost.CurrentZone, "1 点创伤使防御为 1 的来源死亡");
        }

        [Scenario("SCN-WM081-TRAUMA-COUNTS-SEALED-AT-LOCKED-AREA")]
        public void TestWM081_来源被响应消灭后仍按发动地区实时计数()
        {
            var game = BtFixture.Game();
            var well = InstallWell(game, 1, areaIndex: 0);
            var ghost = JzWmFixture.Field(game, Load("WM081"), 1, 0);
            var victim = JzWmFixture.Field(game, Cheap("wm081-live-target"), 2, 0);
            Assert.IsTrue(game.TurnManager.SealCard(BtFixture.Hand(game, "WM005_jiangongshijie", 2), well));
            BtFixture.Action(game);
            var effect = BtFixture.Effect(ghost, "WM081_3_ActionTraumaByWellSeals");
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(ghost, effect, victim));
            BtFixture.AssertStacked(game, ghost);
            Assert.IsTrue(game.TurnManager.SealCard(BtFixture.Hand(game, "WM005_jiangongshijie", 2), well));
            BtFixture.Response(game, "XQ008_yindanbaotou", ghost);
            Top(game);
            Assert.AreEqual(CardZone.Graveyard, ghost.CurrentZone, "确认实际响应已让来源离场");
            Assert.AreEqual(2, well.SealedCards.Count);
            JzWmFixture.Settle(game);
            Assert.AreEqual(2, victim.Trauma, "按已锁定的本方和地区，读取结算时的封印数");
            Assert.AreEqual(0, victim.Damage);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
        }

        // ==================== WM014 执行部特遣组：秘社为执行部 **或** 分数落后 ====================

        [Scenario("SCN-WM014-BUFF-IF-BEHIND-ON-SCORE")]
        public void TestWM014_分数落后时获得防御杀伤与撤回()
        {
            var game = BtFixture.Game();
            var squad = JzWmFixture.Field(game, Load("WM014"), 1, 0);
            int baseDefense = squad.GetAttribute("防御");
            Assert.AreEqual(0, squad.GetAttribute("杀伤"), "前置：分数不落后、秘社也不是执行部 ⇒ 无加成");
            Assert.IsFalse(squad.HasActiveKeyword("撤回"), "前置：撤回也未授予");

            // 对手先得 2 分 ⇒ 本方分数落后（分值来自 `PlayerCardData.Score`，与胜负检查同一份求和）
            var scored = game.CardManager.CreateCardInstance(Load("CQ039"), 2);
            game.ZoneManager.MoveToScore(scored, 2);
            game.EffectEngine.ReevaluatePrereqs(1);

            Assert.AreEqual(baseDefense + 1, squad.GetAttribute("防御"), "+1 防御力");
            Assert.AreEqual(1, squad.GetAttribute("杀伤"), "杀伤 1（战斗获胜时可分配伤害 +1）");
            Assert.IsTrue(squad.HasActiveKeyword("撤回"), "撤回（地区被赢取时回手）");

            // 追平/反超 ⇒ 三条授予立刻撤销（实时求值，不残留）
            var mine = game.CardManager.CreateCardInstance(Load("CQ039"), 1);
            game.ZoneManager.MoveToScore(mine, 1);
            var mine2 = game.CardManager.CreateCardInstance(Load("CQ039"), 1);
            game.ZoneManager.MoveToScore(mine2, 1);
            game.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(baseDefense, squad.GetAttribute("防御"), "分数反超 ⇒ 防御力回到基线");
            Assert.AreEqual(0, squad.GetAttribute("杀伤"), "分数反超 ⇒ 杀伤撤销");
            Assert.IsFalse(squad.HasActiveKeyword("撤回"), "分数反超 ⇒ 撤回撤销");
        }

        // ==================== WM014 ② 替代战斗伤害（伤害分配前的可选替代窗） ====================

        /// <summary>
        /// 【WM014②用例专用网关】三个窗口各自要有**正确的回包形状**：
        ///  · `ForceChoice`（是否替代）→ 按 <see cref="AnswerYes"/> 回哨兵 UID；
        ///  · `SelectTarget`（多暗藏者时选一个）→ 首个候选；
        ///  · `CombatStrength`（照常分配伤害）→ 把 `Amount` 全部压给第一个合法承伤目标。
        /// 其余 Kind 一律取消（本套件不涉及，取消＝不开那些窗口，避免假绿）。
        /// </summary>
        private sealed class CombatAnswerGateway : IInputGateway
        {
            public bool AnswerYes = true;
            public readonly System.Collections.Generic.List<ChoiceRequest> Requests = new();

            public int CountOf(ChoiceRequest.Kind kind)
            {
                int n = 0;
                foreach (var q in Requests) if (q != null && q.RequestKind == kind) n++;
                return n;
            }

            public System.Threading.Tasks.Task<ChoiceResult> RequestChoice(int playerId, ChoiceRequest req)
            {
                Requests.Add(req);
                var r = new ChoiceResult { RequestId = req?.RequestId, Cancelled = false };
                switch (req?.RequestKind)
                {
                    case ChoiceRequest.Kind.ForceChoice:
                        r.SelectedUid = AnswerYes ? EffectEngine.DirectAskYesUid : EffectEngine.DirectAskNoUid;
                        break;
                    case ChoiceRequest.Kind.SelectTarget:
                        r.SelectedUid = req.OptionUids != null && req.OptionUids.Count > 0 ? req.OptionUids[0] : null;
                        break;
                    case ChoiceRequest.Kind.CombatStrength:
                        if (req.OptionUids != null && req.OptionUids.Count > 0)
                        {
                            r.SelectedUids.Add(req.OptionUids[0]);
                            r.SelectedAmounts.Add(req.Amount);
                        }
                        break;
                    default:
                        r.Cancelled = true;
                        break;
                }
                return System.Threading.Tasks.Task.FromResult(r);
            }
        }

        /// <summary>装好"引擎网关 ＋ 战斗窗网关"（两条通道是**独立字段**，只装一条会走进兜底分支）。</summary>
        private static CombatAnswerGateway InstallCombatGateway(GameInitializer game, bool answerYes = true)
        {
            var gw = new CombatAnswerGateway { AnswerYes = answerYes };
            game.SetInputGateway(gw);
            game.CombatManager.InputGateway = gw;
            return gw;
        }

        private static CardInstance Covert(GameInitializer game, int pid, int area)
        {
            var c = JzWmFixture.Field(game, JzWmFixture.Probe("covert_" + pid + "_" + area), pid, area);
            c.SetCovert(true);
            return c;
        }

        [Scenario("SCN-WM014-REPLACE-COMBAT-DAMAGE-WITH-DESTROY-COVERT")]
        public void TestWM014_选择替代时伤害不落地改为消灭暗藏者()
        {
            var game = JzWmFixture.Game();
            string area = JzWmFixture.Area(game, 0);
            var squad = JzWmFixture.Field(game, Load("WM014"), 1, 0);       // 胜方参战角色（未横置）
            var loserChar = JzWmFixture.Field(game, JzWmFixture.Probe("loser_char"), 2, 0);  // 败方可承伤角色
            var covert = Covert(game, 2, 0);                                 // 本地区目标暗藏者

            var gw = InstallCombatGateway(game);
            try
            {
                // 结构前置：声明必须绑在"分配伤害之前"这个触点，且「你可以」⇒ 非强制
                var eff = squad.EffectiveEffects.First(e => e.EffectId == "WM014_2_ReplaceCombatDamageWithDestroyCovert");
                Assert.AreEqual(Script.Data.Effects.ContinuousDirectKind.CombatWonBeforeDamage, eff.DirectKind,
                    "★绑定『战斗对抗判定胜者 → 分配伤害之前』触点");
                Assert.IsFalse(eff.Forced, "卡文是「你可以」⇒ 不是强制触发");

                game.CombatManager.ResolveStrengthDamageAsync(area, 1, 1, 3).GetAwaiter().GetResult();
            }
            finally
            {
                game.CombatManager.InputGateway = null;
                TestGateway.Clear(game);
            }

            Assert.AreEqual(CardZone.Graveyard, covert.CurrentZone, "★选「替代」⇒ 目标暗藏者被消灭（走死亡统一出口）");
            Assert.AreEqual(0, loserChar.Damage, "★本次战斗伤害**一点都没有落地**（不是同时造成伤害和消灭）");
            Assert.AreEqual(CardZone.AreaZone, loserChar.CurrentZone, "败方角色仍在场上");
            Assert.AreEqual(0, gw.CountOf(ChoiceRequest.Kind.CombatStrength),
                "★替代成立时**不开**伤害分配窗口（创伤/护卫一并跳过）");
            Assert.AreEqual(1, gw.CountOf(ChoiceRequest.Kind.ForceChoice), "只问了一次「是否发动」");
        }

        [Scenario("SCN-R187-REPLACEMENT")]
        public void TestWM014_战斗伤害可替代消灭潜伏的地区附属()
        {
            var g = JzWmFixture.Game();
            var area = JzWmFixture.Area(g);
            JzWmFixture.Field(g, Load("WM014"));
            var loser = JzWmFixture.Field(g, Load("JC125"), 2);
            var hidden = g.CardManager.CreateCardInstance(Load("JZ072"), 2);
            g.ZoneManager.AttachAndRegister(hidden, null, area);
            hidden.SetCovert(true);
            var gateway = InstallCombatGateway(g);
            try
            {
                g.CombatManager.ResolveStrengthDamageAsync(area, 1, 1, 3).GetAwaiter().GetResult();
                Assert.AreEqual(1, gateway.CountOf(ChoiceRequest.Kind.ForceChoice));
                Assert.AreEqual(CardZone.Graveyard, hidden.CurrentZone);
                Assert.AreEqual(CardZone.AreaZone, loser.CurrentZone);
                Assert.AreEqual(0, loser.Damage);
            }
            finally
            {
                g.CombatManager.InputGateway = null;
                TestGateway.Clear(g);
            }
        }

        [Scenario("SCN-WM014-DECLINE-REPLACEMENT-KEEPS-DAMAGE")]
        public void TestWM014_放弃替代则照常分配伤害()
        {
            var game = JzWmFixture.Game();
            string area = JzWmFixture.Area(game, 0);
            JzWmFixture.Field(game, Load("WM014"), 1, 0);
            var loserChar = JzWmFixture.Field(game, JzWmFixture.Probe("loser_char"), 2, 0);
            var covert = Covert(game, 2, 0);

            var gw = InstallCombatGateway(game, answerYes: false);   // 回「否」
            try
            {
                game.CombatManager.ResolveStrengthDamageAsync(area, 1, 1, 3).GetAwaiter().GetResult();
            }
            finally
            {
                game.CombatManager.InputGateway = null;
                TestGateway.Clear(game);
            }

            Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone, "放弃替代 ⇒ 暗藏者不受影响");
            Assert.AreEqual(3, loserChar.Damage, "★放弃替代 ⇒ 照常分配 3 点伤害");
            Assert.AreEqual(1, gw.CountOf(ChoiceRequest.Kind.CombatStrength), "照常打开伤害分配窗口");
        }

        [Scenario("SCN-WM014-NO-COVERT-NO-ASK")]
        public void TestWM014_本地区没有暗藏者时不询问照常分配()
        {
            var game = JzWmFixture.Game();
            string area = JzWmFixture.Area(game, 0);
            JzWmFixture.Field(game, Load("WM014"), 1, 0);
            var loserChar = JzWmFixture.Field(game, JzWmFixture.Probe("loser_char"), 2, 0);

            var gw = InstallCombatGateway(game);   // 默认应答"是"：若误询问就会把伤害吞掉，本用例即转红
            try
            {
                game.CombatManager.ResolveStrengthDamageAsync(area, 1, 1, 3).GetAwaiter().GetResult();
            }
            finally
            {
                game.CombatManager.InputGateway = null;
                TestGateway.Clear(game);
            }

            Assert.AreEqual(0, gw.CountOf(ChoiceRequest.Kind.ForceChoice),
                "★没有合法替代目标 ⇒ **不问**（打空转的『是』会白丢一整次战斗伤害）");
            Assert.AreEqual(3, loserChar.Damage, "照常分配伤害");
        }

        [Scenario("SCN-WM014-TAPPED-NOT-PARTICIPATING")]
        public void TestWM014_横置的本卡不算参与对抗()
        {
            var game = JzWmFixture.Game();
            string area = JzWmFixture.Area(game, 0);
            var squad = JzWmFixture.Field(game, Load("WM014"), 1, 0);
            squad.IsTapped = true;                       // 横置＝没出战力 ⇒ 没参与这次对抗
            var loserChar = JzWmFixture.Field(game, JzWmFixture.Probe("loser_char"), 2, 0);
            var covert = Covert(game, 2, 0);

            var gw = InstallCombatGateway(game);
            try
            {
                game.CombatManager.ResolveStrengthDamageAsync(area, 1, 1, 3).GetAwaiter().GetResult();
            }
            finally
            {
                game.CombatManager.InputGateway = null;
                TestGateway.Clear(game);
            }

            Assert.AreEqual(0, gw.CountOf(ChoiceRequest.Kind.ForceChoice), "未参与对抗 ⇒ 不询问");
            Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone, "暗藏者不受影响");
            Assert.AreEqual(3, loserChar.Damage, "照常分配伤害");
        }

        // ==================== WM084 命运无常：每位玩家各选一项或多项 ====================

        /// <summary>造一个"本方附属"并结附到指定宿主（宿主可为角色或秘社）。</summary>
        private static CardInstance AttachProbe(GameInitializer game, int pid, CardInstance host, string name)
        {
            var t = new Script.Data.Cards.PlayerCardData
            {
                UID = $"wm084-att-{pid}-{name}",
                CardName = name,
                Defense = 1,
                CategoryFlag = CardCategory.Attachment,
                _effectsInjected = true,
            };
            var c = game.CardManager.CreateCardInstance(t, pid);
            game.ZoneManager.AttachAndRegister(c, host);
            return c;
        }

        private static int HandCount(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.Hand, pid)?.Count ?? 0;

        private static void FillDeck(GameInitializer game, int pid, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var c = game.CardManager.CreateCardInstance(JzWmFixture.Probe($"wm084-deck-{pid}-{i}"), pid);
                game.ZoneManager.MoveToDeckTop(c, pid);
            }
        }

        private static Script.Data.Effects.EffectData Wm084Effect(CardInstance src)
            => src.PlayerTemplate.EffectDataList.First(e => e.EffectId == "WM084_1_EachPlayerPickOneOrMore");

        [Scenario("SCN-WM084-EACH-PLAYER-PICKS-OWN-SACRIFICE")]
        public void TestWM084_每位玩家各自选择并执行_各牺牲自己的附属并各抓一张()
        {
            var game = BtFixture.Game();
            var p1Char = JzWmFixture.Field(game, Load("WM057"), 1, 0);
            var p2Char = JzWmFixture.Field(game, Load("WM057"), 2, 1);
            var att1 = AttachProbe(game, 1, p1Char, "甲之附属");
            var att2 = AttachProbe(game, 2, p2Char, "乙之附属");
            FillDeck(game, 1, 3);
            FillDeck(game, 2, 3);
            int h1 = HandCount(game, 1), h2 = HandCount(game, 2);

            // 只对"牺牲一个附属"答"执行"；其余项（横置角色）答"不执行"
            var gw = TestGateway.InstallAny(game, new Wm084Gateway
            {
                PickLabel = label => label.Contains("牺牲一个附属"),
            });

            var src = game.CardManager.CreateCardInstance(Load("WM084"), 1);
            game.EffectEngine.ResolveEffectAsync(Wm084Effect(src), src, null, "").GetAwaiter().GetResult();

            Assert.AreEqual(CardZone.Graveyard, att1.CurrentZone, "★玩家1 牺牲的是**自己的**附属");
            Assert.AreEqual(CardZone.Graveyard, att2.CurrentZone, "★玩家2 同样牺牲自己的附属");
            Assert.AreEqual(h1 + 1, HandCount(game, 1), "玩家1 牺牲后抓一张");
            Assert.AreEqual(h2 + 1, HandCount(game, 2), "玩家2 牺牲后抓一张");

            // 每位玩家各被问了"①牺牲 ②横置角色"两项（③无势力标志/无墓地角色 ⇒ 不问）
            Assert.AreEqual(2, gw.Requests.Count(r => r.PlayerId == 1
                && r.RequestKind == ChoiceRequest.Kind.ForceChoice), "玩家1 应被问 2 项（①牺牲 ②横置角色）");
            Assert.AreEqual(2, gw.Requests.Count(r => r.PlayerId == 2
                && r.RequestKind == ChoiceRequest.Kind.ForceChoice), "玩家2 应被问 2 项");
            Assert.IsFalse(gw.Requests.Any(r => r.Prompt != null && r.Prompt.Contains("移除两个本方势力标志")),
                "★做不成的项（本方无势力标志）不得提问");
        }

        [Scenario("SCN-WM084-ITEM3-TAKES-GRAVEYARD-TARGET")]
        public void TestWM084_第三项移除两个势力标志后取本方墓地角色回手()
        {
            var game = BtFixture.Game();
            string area = JzWmFixture.Area(game, 0);
            game.AreaManager.AddPowerMark(area, 1, 3);
            var dead = game.CardManager.CreateCardInstance(Load("WM057"), 1);
            game.ZoneManager.MoveToGraveyard(dead, 1);
            // 玩家2 场上什么都没有 ⇒ 三项全不可做 ⇒ 不应收到任何询问
            var gw = TestGateway.InstallAny(game, new Wm084Gateway
            {
                PickLabel = label => label.Contains("移除两个本方势力标志"),
                PreferUid = dead.UID,
            });

            var src = game.CardManager.CreateCardInstance(Load("WM084"), 1);
            game.EffectEngine.ResolveEffectAsync(Wm084Effect(src), src, null, "").GetAwaiter().GetResult();

            Assert.AreEqual(1, game.AreaManager.GetPowerMark(area, 1), "★移除两个本方势力标志");
            Assert.AreEqual(CardZone.Hand, dead.CurrentZone, "★本方墓地中的角色回到手中");
            Assert.AreEqual(1, dead.ControllerId, "回到**自己的**手中");
            var pick = gw.Requests.FirstOrDefault(r => r.RequestKind == ChoiceRequest.Kind.SelectZoneCard);
            Assert.IsNotNull(pick, "第三项必须真的取目标");
            Assert.AreEqual(1, pick.PlayerId, "取目标的是正在执行该项的玩家");
            Assert.IsTrue(pick.OptionUids.Contains(dead.UID), "候选＝本方墓地中的角色");
            Assert.AreEqual(0, gw.Requests.Count(r => r.PlayerId == 2), "★玩家2 无任何可做项 ⇒ 一项都不问");
        }

        [Scenario("SCN-WM084-AT-LEAST-ONE-ITEM")]
        public void TestWM084_强制选择无完成键且取消不代替玩家牺牲()
        {
            var game = BtFixture.Game();
            var host = JzWmFixture.Field(game, Load("WM057"), 1, 0);
            var att = AttachProbe(game, 1, host, "甲之附属");
            FillDeck(game, 1, 3);

            var gw = TestGateway.InstallAny(game, new Wm084Gateway());

            var src = game.CardManager.CreateCardInstance(Load("WM084"), 1);
            game.EffectEngine.ResolveEffectAsync(Wm084Effect(src), src, null, "").GetAwaiter().GetResult();

            Assert.AreEqual(CardZone.AttachedZone, att.CurrentZone, "没有合法选择回包，系统不得替玩家牺牲");
            var request = gw.Requests.Last(r => r.PlayerId == 1 && r.RequestKind == ChoiceRequest.Kind.ForceChoice);
            Assert.IsTrue(request.ForceChoice);
            Assert.AreEqual("请至少选择一项", request.Prompt);
            Assert.IsFalse(request.OptionLabels.Contains("完成选择"), "还没有执行任何项时不能主动结束");
        }

        [Scenario("SCN-WM084-NO-GATEWAY-NO-ACTION")]
        public void TestWM084_没有决策通道时不替玩家决定()
        {
            var game = BtFixture.Game();
            var host = JzWmFixture.Field(game, Load("WM057"), 1, 0);
            var att = AttachProbe(game, 1, host, "甲之附属");
            TestGateway.Clear(game);

            var src = game.CardManager.CreateCardInstance(Load("WM084"), 1);
            game.EffectEngine.ResolveEffectAsync(Wm084Effect(src), src, null, "").GetAwaiter().GetResult();

            Assert.AreEqual(CardZone.AttachedZone, att.CurrentZone, "★没有网关 ⇒ 一项都不执行（绝不替玩家选）");
        }

        [Scenario("SCN-WM084-ITEM3-INCOMPLETE-PAYMENT-NO-RETURN")]
        public void TestWM084_取消势力分配不扣标志也不移回墓地角色()
        {
            var game = BtFixture.Game();
            string area = JzWmFixture.Area(game, 0);
            game.AreaManager.AddPowerMark(area, 1, 3);
            var dead = game.CardManager.CreateCardInstance(Load("WM057"), 1);
            game.ZoneManager.MoveToGraveyard(dead, 1);
            var gateway = TestGateway.InstallAny(game, new Wm084Gateway
            {
                PickLabel = label => label.Contains("移除两个本方势力标志"),
                PreferUid = dead.UID,
                CancelCurb = true,
            });
            var source = game.CardManager.CreateCardInstance(Load("WM084"), 1);
            game.EffectEngine.ResolveEffectAsync(Wm084Effect(source), source, null, "").GetAwaiter().GetResult();
            Assert.AreEqual(1, gateway.Requests.Count(r => r.RequestKind == ChoiceRequest.Kind.CurbMarks));
            Assert.AreEqual(3, game.AreaManager.GetPowerMark(area, 1));
            Assert.AreEqual(CardZone.Graveyard, dead.CurrentZone);
        }

        [Scenario("SCN-WM084-REAL-STACK-ITEM-CHOICE")]
        public void TestWM084_真实打出等待选择时仍在堆叠且取消不代选()
        {
            var game = BtFixture.Game();
            var host = JzWmFixture.Field(game, Load("WM057"), 1, 0);
            var attachment = AttachProbe(game, 1, host, "等待时保持的附属");
            var source = game.CardManager.CreateCardInstance(Load("WM084"), 1);
            game.ZoneManager.MoveToHand(source, 1);
            game.PlayerManager.GrantTemporaryMana(1, 1);
            var gateway = TestGateway.InstallAny(game, new Wm084Gateway
            {
                Held = new System.Threading.Tasks.TaskCompletionSource<ChoiceResult>(),
            });

            Assert.IsTrue(game.TurnManager.PlayCard(1, source.UID));
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.AreEqual(source.UID, game.StackManager.Resolving?.SourceCardUid);
            Assert.IsTrue(game.TurnManager.IsAtomicLocked);
            Assert.AreEqual(CardZone.Stack, source.CurrentZone);
            Assert.AreEqual(CardZone.AttachedZone, attachment.CurrentZone);

            gateway.Held.SetResult(new ChoiceResult { Cancelled = true });
            Assert.AreEqual(CardZone.AttachedZone, attachment.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, source.CurrentZone);
            Assert.IsNull(game.StackManager.Resolving);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
        }

        [Scenario("SCN-WM014-NO-DAMAGE-TARGET-NO-FREE-KILL")]
        public void TestWM014_败方没有可承伤目标时不能白杀暗藏者()
        {
            var game = JzWmFixture.Game();
            string area = JzWmFixture.Area(game, 0);
            JzWmFixture.Field(game, Load("WM014"), 1, 0);
            // 败方本地区只有暗藏者：暗藏者**不是**合法承伤目标 ⇒ 本次伤害无处可落
            var covert = Covert(game, 2, 0);

            var gw = InstallCombatGateway(game);   // 默认应答"是"
            try
            {
                game.CombatManager.ResolveStrengthDamageAsync(area, 1, 1, 3).GetAwaiter().GetResult();
            }
            finally
            {
                game.CombatManager.InputGateway = null;
                TestGateway.Clear(game);
            }

            Assert.AreEqual(0, gw.CountOf(ChoiceRequest.Kind.ForceChoice),
                "★没有可落的伤害就没有『不造成伤害』可言 ⇒ 不询问");
            Assert.AreEqual(0, gw.CountOf(ChoiceRequest.Kind.CombatStrength), "没有承伤目标时本就不开分配窗");
            Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone, "★暗藏者不能被白杀");
        }

        [Scenario("SCN-WM014-MULTI-COVERT-PICK-ONE")]
        public void TestWM014_本地区多个暗藏者时只消灭所选的那一张()
        {
            var game = JzWmFixture.Game();
            string area = JzWmFixture.Area(game, 0);
            JzWmFixture.Field(game, Load("WM014"), 1, 0);
            JzWmFixture.Field(game, JzWmFixture.Probe("loser_char"), 2, 0);
            var first = Covert(game, 2, 0);
            var second = Covert(game, 1, 0);     // 暗藏者不限敌我（卡文没写「敌方」）

            var gw = InstallCombatGateway(game);
            try
            {
                game.CombatManager.ResolveStrengthDamageAsync(area, 1, 1, 3).GetAwaiter().GetResult();
            }
            finally
            {
                game.CombatManager.InputGateway = null;
                TestGateway.Clear(game);
            }

            var pick = gw.Requests.Find(q => q.RequestKind == ChoiceRequest.Kind.SelectTarget);
            Assert.IsNotNull(pick, "多个合法暗藏者 ⇒ 开一次目标选择窗");
            Assert.AreEqual(2, pick.OptionUids.Count, "候选＝两张暗藏者");
            Assert.AreEqual(CardZone.Graveyard, first.CurrentZone, "所选（首个候选）被消灭");
            Assert.AreEqual(CardZone.AreaZone, second.CurrentZone, "未选中的那张不动");
        }

        // ==================== WM096 琥珀囚笼：受结附者的四条禁止 ====================

        /// <summary>把琥珀囚笼结附到 host 上（走真实的「结附并登记」入口）。</summary>
        private static CardInstance AttachCage(GameInitializer game, CardInstance host, int owner = 1)
        {
            var cage = game.CardManager.CreateCardInstance(Load("WM096"), owner);
            game.ZoneManager.AttachAndRegister(cage, host);
            return cage;
        }

        [Scenario("SCN-WM096-HOST-EXCLUDED-FROM-AREA-STATS")]
        public void TestWM096_受结附的角色不参与三项对抗()
        {
            var game = JzWmFixture.Game();
            string area = JzWmFixture.Area(game, 0);
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("host"), 1, 0);
            int str = host.CurrentStrength;

            var before = AreaStatsCalculator.GetAreaStats(game.ZoneManager, game.PlayerManager, area, 1);
            Assert.IsTrue(before.bat >= str, "前置：未结附时该角色贡献战斗值");

            AttachCage(game, host);

            var after = AreaStatsCalculator.GetAreaStats(game.ZoneManager, game.PlayerManager, area, 1);
            Assert.AreEqual(before.bat - str, after.bat, "★战斗对抗贡献归零");
            Assert.AreEqual(before.inv - host.CurrentInvestigation, after.inv, "★调查对抗贡献归零");
            Assert.AreEqual(before.pow - host.CurrentPower, after.pow, "★势力对抗贡献归零");
            Assert.IsFalse(CombatManager.ParticipatedInCombat(host, 1, area),
                "★「不能参与」⇒ 不算参战（杀伤/创伤/『参与对抗』类条件随之不成立）");
        }

        [Scenario("SCN-WM096-HOST-CANNOT-MOVE")]
        public void TestWM096_受结附的角色不能移动()
        {
            var game = JzWmFixture.Game();
            string area0 = JzWmFixture.Area(game, 0);
            string area1 = JzWmFixture.Area(game, 1);
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("host"), 1, 0);

            Assert.IsTrue(game.CardManager.MoveCardToArea(host, area1), "前置：未结附时可移动");
            Assert.IsTrue(game.CardManager.MoveCardToArea(host, area0), "前置：移回本地区");
            AttachCage(game, host);

            Assert.IsFalse(game.CardManager.MoveCardToArea(host, area1), "★「不能移动」⇒ 移动被拒");
            Assert.AreEqual(area0, host.ZoneDetailId, "仍在原地区（没有半移动）");
        }

        [Scenario("SCN-WM096-HOST-CANNOT-ACTIVATE")]
        public void TestWM096_受结附的角色行动能力不能发动()
        {
            var game = JzWmFixture.Game();
            // 自造一条最简"快速"能力（无费用/无目标/不受行动窗口限制）⇒ 门禁里只剩"能不能发动"这一个变量。
            // 「行动」窗口的能力在 headless 里本来就会被"不在行动步骤"拦住，用它分不清是本条锁还是窗口锁。
            var tmpl = JzWmFixture.Probe("host_act");
            tmpl.EffectDataList.Add(new Script.Data.Effects.EffectData
            {
                EffectId = "HOST_ACT_1",
                Timing = Script.Data.Effects.EffectTiming.CharacterActivated,
                ActivateWindow = "快速",
                Cost = 0,
                Target = new Script.Data.Effects.TargetSpec
                {
                    Kind = TargetKind.None, NeedsSelection = false,
                },
                Actions = new Godot.Collections.Array<Script.Data.Effects.EffectAction>(),
            });
            var host = JzWmFixture.Field(game, tmpl, 1, 0);
            var ability = host.EffectiveEffects.First(e => e.EffectId == "HOST_ACT_1");
            game.TurnManager.PriorityPlayerId = 1;

            ActivateEligibility.CheckActivateEffect(host, ability, game.TurnManager,
                game.PlayerManager, game.CardManager, out string preReason, activatorId: 1);
            Assert.IsTrue(preReason == null, $"前置：未结附时可发动（实际被拦：{preReason}）");

            AttachCage(game, host);

            ActivateEligibility.CheckActivateEffect(host, ability, game.TurnManager,
                game.PlayerManager, game.CardManager, out string reason, activatorId: 1);
            Assert.IsFalse(ActivateEligibility.CanActivateEffect(host, ability, game.TurnManager,
                game.PlayerManager, game.CardManager, activatorId: 1), "★「行动能力不能发动」");
            Assert.IsTrue(reason != null && reason.Contains("受结附"), $"理由应指向结附锁，实际：{reason}");
        }

        [Scenario("SCN-WM096-UNLOCK-ON-LEAVE")]
        public void TestWM096_附属离场后四条禁止同时解除()
        {
            var game = JzWmFixture.Game();
            string area0 = JzWmFixture.Area(game, 0);
            string area1 = JzWmFixture.Area(game, 1);
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("host"), 1, 0);
            var cage = AttachCage(game, host);
            Assert.IsTrue(game.EffectEngine.IsHostLocked(host), "前置：结附期间被锁");

            game.ZoneManager.MoveToGraveyard(cage, 1);

            Assert.IsFalse(game.EffectEngine.IsHostLocked(host), "★附属离场 ⇒ 解除");
            Assert.IsTrue(CombatManager.ParticipatedInCombat(host, 1, area0), "重新算参战");
            Assert.IsTrue(game.CardManager.MoveCardToArea(host, area1), "重新可移动");
        }

        [Scenario("SCN-WM096-BLANK-ATTACHMENT-NO-LOCK")]
        public void TestWM096_附属文本空白时不锁()
        {
            var game = JzWmFixture.Game();
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("host"), 1, 0);
            var cage = AttachCage(game, host);
            Assert.IsTrue(game.EffectEngine.IsHostLocked(host), "前置：正常结附时被锁");

            cage.SetCovert(true);   // 附属翻面 ⇒ 不提供持续规则
            Assert.IsFalse(game.EffectEngine.IsHostLocked(host), "★翻面的附属不提供持续规则");
        }

        [Scenario("SCN-WM018-NO-LOCK-WITHOUT-ATTACH")]
        public void TestWM018_未结附时不封锁()
        {
            var game = BtFixture.Game();
            Assert.IsFalse(game.EffectEngine.IsGraveyardLocked(), "没有镇魂曲在场 ⇒ 不封锁");

            var dead = game.CardManager.CreateCardInstance(Load("XQ052"), 1);
            game.ZoneManager.MoveToGraveyard(dead, 1);
            var graveSpec = new Script.Data.Effects.TargetSpec { Kind = TargetKind.Graveyard };
            Assert.AreEqual(1, TargetZonePool.Collect(graveSpec, 1, game.ZoneManager).Count,
                "墓地目标照常可选（不误拦）");
            game.ZoneManager.MoveToArea(dead, JzWmFixture.Area(game, 0), 1);
            Assert.AreEqual(CardZone.AreaZone, dead.CurrentZone, "从墓地进场照常放行");
        }

        // ==================== D01·专项接入（2026-12-01）：每回合次数 / 资产区打出 ====================

        /// <summary>
        /// 把玩家摆到"自己的行动步骤 ＋ 持有优先权"——`ActivateWindow="行动"` 的能力的**前提**。
        /// 不摆这一步，headless 里任何「行动」能力都会被"不在行动步骤"拦住，
        /// 测出来的红不是次数门禁（见 `ActivateEligibility.CheckActivateCore` 的窗口判定顺序）。
        /// </summary>
        private static void ActionStep(GameInitializer game, int pid = 1)
        {
            game.TurnManager.FirstPlayerId = pid;
            game.TurnManager.CurrentPhase = pid == 1
                ? TurnManager.TurnPhase.ActionFirst
                : TurnManager.TurnPhase.ActionSecond;
            game.TurnManager.PriorityPlayerId = pid;
        }

        /// <summary>同回合的合法变版：翻面再翻正（两次真实 `BumpVersion`，回到正面身份）。</summary>
        private static void FlipTwice(CardInstance card)
        {
            card.SetCovert(true);
            card.SetCovert(false);
        }

        /// <summary>
        /// 【TURN_INSTANCE_LIMIT·WM039】卡文「该能力每回合只能发动一次」：
        /// 首次成功 → **同一版本**第二次被拒且不扣标志 → 同回合合法变版后按既有口径刷新。
        /// </summary>
        [Scenario("SCN-WM039-TURN-INSTANCE-LIMIT", "TURN_INSTANCE_LIMIT")]
        public void TestWM039_每回合一次_同实例第二次被拒且换版后恢复()
        {
            var game = BtFixture.Game();
            var card = JzWmFixture.Field(game, Load("WM039"), 1, 0);
            game.PlayerManager.GrantTemporaryMana(1, 8);
            ActionStep(game);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 3);

            var eff = card.EffectiveEffects.First(e => e.EffectId == "WM039_2_RemoveExposedGainBlackEye");
            Assert.IsTrue(game.EffectEngine.ActivateAbility(card, eff, null), "第一次应能发动");
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, card.GetAbilityUsesThisTurn(eff.EffectId), "计次＝1");

            int marks = CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed);
            Assert.AreEqual(2, marks, "第一笔已移除一个【暴露】");
            Assert.IsFalse(game.EffectEngine.ActivateAbility(card, eff, null),
                "★同一版本第二次应被拒（每回合只能发动一次）");
            Assert.AreEqual(marks, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed),
                "被拒的发动不得扣标志（不半支付）");

            FlipTwice(card);   // 同回合合法变版 ⇒ 次数按 K23 口径刷新
            Assert.IsTrue(game.EffectEngine.ActivateAbility(card, eff, null),
                "★换版后同回合可再发动一次（计次随版本号重置）");
        }

        /// <summary>
        /// 【TURN_INSTANCE_LIMIT·WM056】同一条卡文口径的第二张实卡：首次把相邻地区标志搬回本地区，
        /// 同版本第二次被拒，变版后恢复。
        /// </summary>
        [Scenario("SCN-WM056-TURN-INSTANCE-LIMIT", "TURN_INSTANCE_LIMIT")]
        public void TestWM056_每回合一次_同实例第二次被拒且换版后恢复()
        {
            var game = BtFixture.Game();
            string home = JzWmFixture.Area(game, 0);
            string adjacent = JzWmFixture.Area(game, 1);
            var card = JzWmFixture.Field(game, Load("WM056"), 1, 0);
            game.PlayerManager.GrantTemporaryMana(1, 10);
            ActionStep(game);
            game.AreaManager.AddPowerMark(adjacent, 1, 2);

            var eff = card.EffectiveEffects.First(e => e.EffectId == "WM056_1_MoveAdjacentPowerMark");
            Assert.IsTrue(game.EffectEngine.ActivateAbility(card, eff, null, -1, null, adjacent),
                "第一次应能发动");
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(home, 1), "标志已搬到本地区");
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(adjacent, 1), "相邻地区剩一个");
            Assert.AreEqual(1, card.GetAbilityUsesThisTurn(eff.EffectId), "计次＝1");

            Assert.IsFalse(game.EffectEngine.ActivateAbility(card, eff, null, -1, null, adjacent),
                "★同一版本第二次应被拒");
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(adjacent, 1),
                "被拒的发动不得搬走第二个标志（不半支付）");

            FlipTwice(card);
            Assert.IsTrue(game.EffectEngine.ActivateAbility(card, eff, null, -1, null, adjacent),
                "★换版后同回合可再发动一次");
        }

        /// <summary>
        /// 【SOURCE_ZONE_PLAY·WM086】「持续：若你操控超能力者，你可以从本方资产区中打出隔空御物」：
        /// 走**真实打出入口**验资格（无超能力者被拒且不迁区）、实际扣费、结算后入墓。
        /// 只查 `HasPlaySourcePermission` 布尔值不足以证明这张牌真的能打出去。
        /// </summary>
        [Scenario("SCN-WM086-ASSET-ZONE-PLAY", "SOURCE_ZONE_PLAY")]
        public void TestWM086_从资产区真实打出_扣费与结算后入墓()
        {
            var game = BtFixture.Game();
            var spell = game.CardManager.CreateCardInstance(Load("WM086"), 1);
            game.ZoneManager.MoveToAsset(spell, 1);
            ActionStep(game);

            Assert.IsFalse(game.TurnManager.PlayCard(1, spell.UID),
                "★没有操控超能力者 ⇒ 资产区的本卡不能打出");
            Assert.AreEqual(CardZone.AssetZone, spell.CurrentZone, "被拒后仍在资产区（不半支付、不迁区）");

            JzWmFixture.Field(game, JzWmFixture.Probe("TS_wm086_psychic", "超能力者"), 1, 0);
            Assert.IsTrue(game.EffectEngine.HasPlaySourcePermission(spell, 1), "前置：许可随超能力者进场生效");
            // 忠诚来自资产区的颜色／领域：给一张【心灵】资产补足「需要 1」，
            // 否则测到的是忠诚门禁而不是来源区许可（`CanPayLoyalty` 在来源区门禁**之后**）。
            JzWmFixture.Asset(game, 1, CardColor.Green, MagicDomain.Mind);

            // 「将你墓地中的目标装备附属牌移回场上」⇒ 打出时必须带一个合法目标，否则被 Target 门禁拒掉
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("TS_wm086_host"), 1, 0);
            var gearTmpl = JzWmFixture.Probe("TS_wm086_gear");
            gearTmpl.CategoryFlag = CardCategory.Attachment;
            gearTmpl.SubCategories.Add("装备");
            var gear = game.CardManager.CreateCardInstance(gearTmpl, 1);
            game.ZoneManager.MoveToGraveyard(gear, 1);
            Assert.IsNotNull(host, "前置：需要一个可结附的宿主");

            game.PlayerManager.GrantTemporaryMana(1, 8);
            // 【口袋陷阱】`GetAvailableMana` ＝ 临时费用 ＋ **资产区里未横置的每一张**各 1 点。
            // 本卡此刻**就躺在资产区且未横置** ⇒ 它也计进 `manaBefore`；打出后它离开资产区，
            // 可用费用会因此**额外少 1**（不是多收了费）。故把"实付多少"的判据落在临时费用上，
            // 可用费用那条按 `manaBefore - 3 - 1` 断言并写明原因。
            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            int tempBefore = game.PlayerManager.GetTemporaryMana(1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, null, gear.UID),
                "★操控超能力者 ⇒ 可从本方资产区真实打出");
            Assert.AreEqual(tempBefore - 3, game.PlayerManager.GetTemporaryMana(1),
                "按印刷费用 3 实扣（先花临时费用；来源区不改变费用）");
            Assert.AreEqual(manaBefore - 3 - 1, game.PlayerManager.GetAvailableMana(1),
                "可用费用＝原值 −3（费用）−1（本卡自己离开资产区，不再计入未横置资产）");

            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "事务结算完毕进墓地");
        }
    }

    /// <summary>
    /// 【WM084】"每位玩家各选一项或多项"的应答网关：只对 `ForceChoice`（是否执行某项）按 `Decide` 回答，
    /// 其余（取目标）按 `PreferUid` → 否则第一个候选回答。用于逐项、逐玩家的精细编排。
    /// </summary>
    internal sealed class Wm084Gateway : Script.Net.IInputGateway
    {
        public System.Threading.Tasks.TaskCompletionSource<Script.Net.ChoiceResult> Held;
        public readonly System.Collections.Generic.List<Script.Net.ChoiceRequest> Requests
            = new System.Collections.Generic.List<Script.Net.ChoiceRequest>();

        /// <summary>返回 true＝回答"执行"；false＝"不执行"。缺省一律"不执行"。</summary>
        public System.Func<string, bool> PickLabel;
        public bool CancelCurb;

        /// <summary>取目标时优先选的卡 UID（空＝第一个候选）。</summary>
        public string PreferUid;

        public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(int playerId,
            Script.Net.ChoiceRequest req)
        {
            Requests.Add(req);
            var r = new Script.Net.ChoiceResult { RequestId = req?.RequestId };
            if (req == null) return System.Threading.Tasks.Task.FromResult(r);
            if (req.RequestKind == Script.Net.ChoiceRequest.Kind.ForceChoice)
            {
                if (Held != null && !Held.Task.IsCompleted) return Held.Task;
                int choice = req.OptionUids.Contains(EffectEngine.DirectAskYesUid)
                    ? (PickLabel?.Invoke(req.Prompt) == true ? 0 : 1)
                    : req.OptionLabels.FindIndex(label => PickLabel?.Invoke(label) == true);
                if (choice >= 0) r.SelectedUid = req.OptionUids[choice];
                else r.Cancelled = true;
            }
            else if (req.RequestKind == Script.Net.ChoiceRequest.Kind.CurbMarks)
            {
                r.Cancelled = CancelCurb;
                if (!CancelCurb)
                {
                    r.SelectedUids.Add(req.OptionUids[0]);
                    r.SelectedAmounts.Add(req.Amount);
                }
            }
            else if (!string.IsNullOrEmpty(PreferUid) && req.OptionUids != null
                     && req.OptionUids.Contains(PreferUid))
            {
                r.SelectedUid = PreferUid;
            }
            else if (req.OptionUids != null && req.OptionUids.Count > 0)
            {
                r.SelectedUid = req.OptionUids[0];
            }
            return System.Threading.Tasks.Task.FromResult(r);
        }
    }

    /// <summary>
    /// 【WM027·2026-12-01】只取消「牌库检索」、其余一律自动应答的网关。
    ///
    /// 为什么不能直接用 `AutoAnswerGateway.CancelAll`：WM027 的触发是「你可以」，取消全部会把**触发排序窗**
    /// 一起取消掉 ⇒ 根本到不了检索，用例测出来的是"没触发"而不是"取消了检索"。
    /// </summary>
    internal sealed class Wm027CancelSearchGateway : Script.Net.IInputGateway
    {
        private readonly AutoAnswerGateway _inner = new AutoAnswerGateway();
        public readonly System.Collections.Generic.List<Script.Net.ChoiceRequest> Requests =
            new System.Collections.Generic.List<Script.Net.ChoiceRequest>();

        public Script.Net.ChoiceRequest LastOf(Script.Net.ChoiceRequest.Kind kind)
        {
            for (int i = Requests.Count - 1; i >= 0; i--)
                if (Requests[i] != null && Requests[i].RequestKind == kind) return Requests[i];
            return null;
        }

        public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(int playerId,
            Script.Net.ChoiceRequest req)
        {
            Requests.Add(req);
            if (req != null && req.RequestKind == Script.Net.ChoiceRequest.Kind.SelectDeckCard)
                return System.Threading.Tasks.Task.FromResult(new Script.Net.ChoiceResult
                {
                    RequestId = req.RequestId,
                    Cancelled = true,
                });
            return _inner.RequestChoice(playerId, req);
        }
    }
}
