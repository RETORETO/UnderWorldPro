using System;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Data.Effects.Contracts;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>真实 XQ 资源的接入补缺；被作用对象可为探针，效果主体必须加载真实卡。</summary>
    public sealed class XqAdmissionCoverageTests : TestRunner
    {
        /// <summary>
        /// 【2026-11-19】本套件里 `TestXQ030_服务端快照与客户端投影同源一致` 会经
        /// `ClientMatchView` → `NetClientCardManager.EnsureTemplateIndex()` **一次装载 713 张模板**
        /// （与 `TimingEmitCoverageTests` 同类的"同批资源二次 Load"点）⇒ 属重对象套件，
        /// 按 `TestRunner.CollectBetweenCases` 的约定打开逐用例回收，把 RefCounted 终结钉在确定位置。
        /// </summary>
        protected override bool CollectBetweenCases => true;

        private static PlayerCardData Load(string id)
        {
            var card = ChoiceSpecTextSource.LoadByCardId(id);
            Assert.IsNotNull(card, id + " 真实资源必须存在"); return card;
        }

        public void TestXQ_全部覆盖单元接入且禁止打出规则不得漏索引()
        {
            var index = new RuleManagementArtifacts.RealAbilityIndex(AbilityNodeExporter.ExportAll());
            var scope = RuleManagementStore.LoadManagedScope(out _);
            var promises = RuleManagementStore.LoadExpectations(out _);
            var bindings = ScenarioBindingExporter.Export().Bindings;
            for (int i = 1; i <= 52; i++)
            {
                string id = "XQ" + i.ToString("000");
                Assert.IsTrue(scope.Cards.Any(c => c.CardUid == id && c.IsManaged), id + " 必须整卡受管");
                foreach (var node in index.NodesOf(id).Where(RuleManagementValidator.IsCoverageUnit))
                {
                    var r = RuleManagementValidator.EvaluateAdmission(node, index.NodesOf(id), promises, scope, bindings);
                    Assert.AreEqual(0, r.Errors.Count, r.NodeId + ":" + string.Join(";", r.Errors));
                }
            }
            foreach (string id in new[] { "XQ019", "XQ035" })
                Assert.IsTrue(index.NodesOf(id).Any(n => n.Path == "Cards/CannotBePlayedNormally"), id + " 禁止打出必须单列卡级规则");
        }

        [Scenario("SCN-XQ-ADMISSION-KW-RUNTIME")]
        [Scenario("SCN-XQ005-ADMISSION-CA798A3A7C")]
        [Scenario("SCN-XQ006-ADMISSION-CA798A3A7C")]
        [Scenario("SCN-XQ010-ADMISSION-CA798A3A7C")]
        [Scenario("SCN-XQ016-ADMISSION-CA798A3A7C")]
        [Scenario("SCN-XQ019-ADMISSION-CA798A3A7C")]
        [Scenario("SCN-XQ022-ADMISSION-CA798A3A7C")]
        [Scenario("SCN-XQ023-ADMISSION-CA798A3A7C")]
        [Scenario("SCN-XQ024-ADMISSION-CA798A3A7C")]
        [Scenario("SCN-XQ031-ADMISSION-CA798A3A7C")]
        [Scenario("SCN-XQ041-ADMISSION-CA798A3A7C")]
        [Scenario("SCN-XQ042-ADMISSION-CA798A3A7C")]
        [Scenario("SCN-XQ046-ADMISSION-CA798A3A7C")]
        [Scenario("SCN-XQ048-ADMISSION-CA798A3A7C")]
        [Scenario("SCN-XQ051-ADMISSION-CA798A3A7C")]
        public void TestXQ_卡面词条逐卡查询压制及恢复()
        {
            // 预期来自卡面，逐项断言，不能用 Any 掩盖兄弟能力。
            string[] expected = { "XQ005:领袖", "XQ006:领袖,灵体", "XQ010:撤回", "XQ016:公开",
                "XQ019:灵体", "XQ022:公开", "XQ023:公开,撤回", "XQ024:公开",
                "XQ031:领袖,公开,声望", "XQ041:灵体", "XQ042:撤回", "XQ046:公开",
                "XQ048:公开,声望", "XQ051:公开,声望" };
            var g = JzWmFixture.Game();
            foreach (string row in expected)
            {
                var parts = row.Split(':'); var card = g.CardManager.CreateCardInstance(Load(parts[0]), 1);
                foreach (string keyword in parts[1].Split(','))
                {
                    Assert.IsTrue(card.HasActiveKeyword(keyword), row + " 当前应有 " + keyword);
                    card.SuppressKeyword(keyword, true);
                    Assert.IsFalse(card.HasActiveKeyword(keyword), row + " 压制后不得回退印刷 " + keyword);
                    card.SuppressKeyword(keyword, false);
                    Assert.IsTrue(card.HasActiveKeyword(keyword), row + " 恢复后应有 " + keyword);
                }
            }
        }

        [Scenario("SCN-XQ031-ADMISSION-E5B8161CF0")]
        [Scenario("SCN-XQ048-ADMISSION-E5B8161CF0")]
        [Scenario("SCN-XQ051-ADMISSION-E5B8161CF0")]
        public void TestXQ_三张声望真实触发与横置反例()
        {
            foreach (string id in new[] { "XQ031", "XQ048", "XQ051" })
            foreach (bool tapped in new[] { false, true })
            {
                var g = JzWmFixture.Game(); TestGateway.Install(g, new AutoAnswerGateway());
                var card = JzWmFixture.Field(g, Load(id)); JzWmFixture.Settle(g); card.SetTapped(tapped);
                string area = JzWmFixture.Area(g); int before = g.AreaManager.GetPowerMark(area, 1);
                g.TurnManager.EmitPowerCombatEnded(area); JzWmFixture.Settle(g);
                Assert.AreEqual(before + (tapped ? 0 : 1), g.AreaManager.GetPowerMark(area, 1), id + " 声望真实触发，横置不贡献");
            }
        }

        [Scenario("SCN-XQ019-ADMISSION-5ED4DB69AE")]
        public void TestXQ019_杀伤三按参战状态进入真实伤害窗口()
        {
            foreach (bool tapped in new[] { false, true })
            {
                var g = JzWmFixture.Game(); var card = JzWmFixture.Field(g, Load("XQ019")); card.SetTapped(tapped);
                int actual = -1;
                void Window(CombatManager.CombatType type, int winner, int diff, int area, Action done)
                { actual = diff; done?.Invoke(); }
                g.CombatManager.OnCombatWindowRequired += Window;
                try { g.CombatManager.ResolveCombatFromDebug(CombatManager.CombatType.Strength, 1, 1, 3); }
                finally { g.CombatManager.OnCombatWindowRequired -= Window; }
                Assert.AreEqual(tapped ? 3 : 6, actual, "杀伤3走属性及战斗消费者；未参战不加伤害");
            }
        }

        [Scenario("SCN-XQ016-ADMISSION-681C5A29C7")]
        [Scenario("SCN-XQ022-ADMISSION-681C5A29C7")]
        [Scenario("SCN-XQ023-ADMISSION-681C5A29C7")]
        [Scenario("SCN-XQ024-ADMISSION-681C5A29C7")]
        [Scenario("SCN-XQ031-ADMISSION-681C5A29C7")]
        [Scenario("SCN-XQ046-ADMISSION-681C5A29C7")]
        [Scenario("SCN-XQ048-ADMISSION-681C5A29C7")]
        [Scenario("SCN-XQ051-ADMISSION-681C5A29C7")]
        public void TestXQ_公开逐卡阻止秘密派遣且普通角色不误拦()
        {
            var g = BtFixture.Game(); int mana = g.PlayerManager.GetAvailableMana(1);
            foreach (string id in new[] { "XQ016", "XQ022", "XQ023", "XQ024", "XQ031", "XQ046", "XQ048", "XQ051" })
            {
                var card = g.CardManager.CreateCardInstance(Load(id), 1); g.ZoneManager.MoveToHand(card, 1);
                Assert.IsFalse(g.PlayerActionService.DeployCovert(1, card.UID, JzWmFixture.Area(g)), id + " 公开不能秘密派遣");
                Assert.AreEqual(CardZone.Hand, card.CurrentZone, id + " 被拒仍在手牌");
            }
            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1), "拒绝均无支付");
            var ordinary = g.CardManager.CreateCardInstance(JzWmFixture.Probe("xq-admit-public-control"), 1);
            g.ZoneManager.MoveToHand(ordinary, 1);
            Assert.IsTrue(g.PlayerActionService.DeployCovert(1, ordinary.UID, JzWmFixture.Area(g)), "无公开的普通角色不能误拦");
        }

        [Scenario("SCN-XQ007-LEDGER-HOST")]
        [Scenario("SCN-XQ014-LEDGER-HOST")]
        [Scenario("SCN-XQ047-LEDGER-HOST")]
        public void TestXQ_角色结附按本方与吸血鬼分别限制()
        {
            var g = BtFixture.Game();
            var ally = JzWmFixture.Field(g, JzWmFixture.Probe("xq-host-ally", "人类"));
            var enemy = JzWmFixture.Field(g, JzWmFixture.Probe("xq-host-enemy", "吸血鬼"), 2);
            var council = g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
            foreach (string id in new[] { "XQ007", "XQ014", "XQ047" })
            {
                var card = g.CardManager.CreateCardInstance(Load(id), 1);
                g.ZoneManager.MoveToHand(card, 1);
                Assert.AreEqual(id != "XQ014", g.CardManager.IsLegalPlayTarget(card, ally), id + " 本方人类");
                Assert.AreEqual(id != "XQ007", g.CardManager.IsLegalPlayTarget(card, enemy), id + " 敌方吸血鬼");
                Assert.IsFalse(g.CardManager.IsLegalPlayTarget(card, council), id + " 不接受秘社");
            }
        }

        [Scenario("SCN-XQ013-LEDGER-HOST")]
        [Scenario("SCN-XQ015-LEDGER-HOST")]
        [Scenario("SCN-XQ026-LEDGER-HOST")]
        [Scenario("SCN-XQ030-LEDGER-HOST")]
        [Scenario("SCN-XQ032-LEDGER-HOST")]
        [Scenario("SCN-XQ039-LEDGER-HOST")]
        public void TestXQ_秘社附属只能选择本方秘社()
        {
            var g = BtFixture.Game();
            var ally = g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
            var enemy = g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 2)[0];
            var character = JzWmFixture.Field(g, JzWmFixture.Probe("xq-council-character"));
            foreach (string id in new[] { "XQ013", "XQ015", "XQ026", "XQ030", "XQ032", "XQ039" })
            {
                var card = g.CardManager.CreateCardInstance(Load(id), 1);
                g.ZoneManager.MoveToHand(card, 1);
                Assert.IsTrue(g.CardManager.IsLegalPlayTarget(card, ally), id + " 可选本方秘社");
                Assert.IsFalse(g.CardManager.IsLegalPlayTarget(card, enemy), id + " 拒绝敌方秘社");
                Assert.IsFalse(g.CardManager.IsLegalPlayTarget(card, character), id + " 拒绝本方角色");
                if (id == "XQ032") Assert.AreEqual(1, card.PlayerTemplate.Score, "面壁苦修印刷分值为一");
            }
        }

        [Scenario("SCN-XQ025-LEDGER-HOST")]
        [Scenario("SCN-XQ042-LEDGER-HOST")]
        [Scenario("SCN-XQ043-LEDGER-HOST")]
        public void TestXQ_地区附属指定地区打出且不接受角色宿主()
        {
            foreach (string id in new[] { "XQ025", "XQ042", "XQ043" })
            {
                var g = BtFixture.Game();
                var area = JzWmFixture.Area(g, 1);
                var character = JzWmFixture.Field(g, JzWmFixture.Probe("xq-area-character"));
                var card = g.CardManager.CreateCardInstance(Load(id), 1);
                g.ZoneManager.MoveToHand(card, 1);
                Assert.IsFalse(g.CardManager.IsLegalPlayTarget(card, character), id + " 拒绝角色宿主");
                Assert.IsTrue(g.PlayerActionService.PlayCard(1, card.UID, area, null), id + " 选择地区二");
                JzWmFixture.Settle(g);
                Assert.AreEqual(CardZone.AttachedZone, card.CurrentZone, id + " 结附落地");
                Assert.AreEqual(area, card.ZoneDetailId, id + " 指定地区");
                Assert.IsTrue(card.AttachedTo == null, id + " 无卡牌宿主");
            }
        }

        [Scenario("SCN-XQ008-LEDGER-PHASE")]
        public void TestXQ008_同一合法目标在抓牌阶段拒绝而在行动阶段可打出()
        {
            var g = BtFixture.Game();
            var target = JzWmFixture.Field(g, JzWmFixture.Probe("xq008-phase", "幽灵"), 2);
            var card = g.CardManager.CreateCardInstance(Load("XQ008"), 1);
            g.ZoneManager.MoveToHand(card, 1);
            var mana = g.PlayerManager.GetAvailableMana(1);
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.StartDraw;
            Assert.IsFalse(g.PlayerActionService.PlayCard(1, card.UID, null, target.UID), "行动阶段外拒绝");
            Assert.AreEqual(CardZone.Hand, card.CurrentZone, "拒绝仍在手牌");
            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1), "拒绝不扣费");
            BtFixture.Action(g);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, card.UID, null, target.UID), "行动阶段合法打出");
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, target.CurrentZone, "消灭非人类目标");
        }

        [Scenario("SCN-XQ025-LEDGER-PAY")]
        public void TestXQ025_向对方监控的地区秘密派遣按横置状态实付()
        {
            foreach (bool tapped in new[] { false, true })
            {
                var g = BtFixture.Game();
                var area = JzWmFixture.Area(g);
                var probe = AttachAreaCard(g, "XQ025", 2, area);
                probe.SetTapped(tapped);
                var role = g.CardManager.CreateCardInstance(JzWmFixture.Probe("xq025-pay"), 1);
                g.ZoneManager.MoveToHand(role, 1);
                int before = g.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(g.PlayerActionService.DeployCovert(1, role.UID, area), "向监控地区秘密派遣");
                Assert.AreEqual(before - (tapped ? 1 : 2), g.PlayerManager.GetAvailableMana(1), "未横置额外实付一费");
            }
        }

        [Scenario("SCN-XQ049-LEDGER-LOST")]
        public void TestXQ049_已入栈后墓地目标离开则不抓牌()
        {
            var g = BtFixture.Game();
            var target = g.CardManager.CreateCardInstance(Load("XQ003"), 2);
            g.ZoneManager.MoveToGraveyard(target, 2);
            var source = BtFixture.Hand(g, "XQ049_zangli");
            var deck = g.ZoneManager.GetZoneCards(CardZone.Deck, 1).Count;
            Assert.IsTrue(deck > 0, "牌库有牌可抓");
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, source.UID, null, target.UID), "合法选择对方墓地的非角色牌");
            BtFixture.AssertStacked(g, source);
            g.CardManager.ReturnCardToHand(target);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Hand, target.CurrentZone, "失效目标不回牌库");
            Assert.AreEqual(deck, g.ZoneManager.GetZoneCards(CardZone.Deck, 1).Count, "前段未完成不抓牌");
            Assert.AreEqual(CardZone.Graveyard, source.CurrentZone, "事务结算完毕");
        }

        [Scenario("SCN-XQ010-ADMISSION-8BB64E0776")]
        [Scenario("SCN-XQ023-ADMISSION-8BB64E0776")]
        [Scenario("SCN-XQ042-ADMISSION-8BB64E0776")]
        public void TestXQ_撤回逐卡在地区赢取时兑现并尊重压制()
        {
            foreach (string id in new[] { "XQ010", "XQ011", "XQ023", "XQ042" })
            foreach (bool suppressed in new[] { false, true })
            {
                var g = BtFixture.Game(); var card = g.CardManager.CreateCardInstance(Load(id), 1);
                string area = JzWmFixture.Area(g);
                if (id == "XQ042")
                {
                    g.ZoneManager.MoveToHand(card, 1);
                    Assert.IsTrue(g.PlayerActionService.PlayCard(1, card.UID, area, null), "地区附属走真实打出入口");
                    JzWmFixture.Settle(g);
                    Assert.AreEqual(CardZone.AttachedZone, card.CurrentZone, "前置：地区附属已落场");
                }
                else g.ZoneManager.MoveToArea(card, area, 1);
                Assert.AreEqual(area, card.ZoneDetailId, id + " 前置：确实位于被赢取的地区");
                Assert.IsTrue(card.HasActiveKeyword("撤回"), id + " 前置：真实来源当前具有撤回");
                card.SuppressKeyword("撤回", suppressed);
                g.AreaManager.ResolveAreaWon(area, 2);
                Assert.AreEqual(suppressed ? CardZone.Deck : CardZone.Hand, card.CurrentZone, id + " 按当前撤回回拥有者手牌或正常归牌库");
            }
        }

        [Scenario("SCN-XQ013-ADMISSION-21B244FE48")]
        [Scenario("SCN-XQ013-ADMISSION-PATH")]
        public void TestXQ013_真实道途超限由控制者选择牺牲()
        {
            var g = JzWmFixture.Game(); var council = g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
            var first = g.CardManager.CreateCardInstance(Load("XQ013"), 1); g.ZoneManager.AttachAndRegister(first, council);
            var gw = TestGateway.Install(g, new AutoAnswerGateway { PreferUid = first.UID });
            var other = JzWmFixture.Probe("xq-admit-other-path", "道途"); other.CategoryFlag = CardCategory.Attachment;
            var second = g.CardManager.CreateCardInstance(other, 1); g.ZoneManager.AttachAndRegister(second, council);
            Assert.AreEqual(1, gw.CountOf(Script.Net.ChoiceRequest.Kind.SelectTarget), "超限必须询问牺牲对象");
            Assert.AreEqual(CardZone.Graveyard, first.CurrentZone, "牺牲玩家所选旧道途");
            Assert.AreEqual(CardZone.AttachedZone, second.CurrentZone, "未选道途保留");
            Assert.AreEqual(1, PathRule.PathsOnField(g.CardManager, 1).Count, "收敛到一个道途");
        }

        [Scenario("SCN-XQ013-ADMISSION-5ED5ADA9C8")]
        [Scenario("SCN-XQ013-ADMISSION-ICON-LIFECYCLE")]
        public void TestXQ013_四种图标逐项改写且离场恢复()
        {
            var g = JzWmFixture.Game(); var t = JzWmFixture.Probe("xq-admit-icons", "吸血鬼");
            t.Investigation = t.Power = t.FirstStrikeInvestigation = t.FirstStrikePower = 1;
            var ally = JzWmFixture.Field(g, t); var source = g.CardManager.CreateCardInstance(Load("XQ013"), 1);
            g.ZoneManager.AttachAndRegister(source, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);
            foreach (string icon in new[] { "黑眼", "黑星", "白眼", "白星" }) Assert.IsTrue(ally.IsIconRewritten(icon), "逐项改写 " + icon);
            Assert.AreEqual(4, ally.CurrentStrength, "四个原图标均转为黑刀");
            g.ZoneManager.MoveToGraveyard(source, 1);
            foreach (string icon in new[] { "黑眼", "黑星", "白眼", "白星" }) Assert.IsFalse(ally.IsIconRewritten(icon), "离场恢复 " + icon);
            Assert.AreEqual(0, ally.CurrentStrength, "无残留黑刀");
        }

        [Scenario("SCN-XQ015-ADMISSION-6511511EDD")]
        [Scenario("SCN-XQ015-ADMISSION-SUBTYPE-LIFECYCLE")]
        public void TestXQ015_非人类分支角色限定与离场恢复()
        {
            var g = JzWmFixture.Game(); var ghost = JzWmFixture.Field(g, JzWmFixture.Probe("xq-admit-ghost", "幽灵"));
            var a = JzWmFixture.Probe("xq-admit-noncharacter", "幽灵"); a.CategoryFlag = CardCategory.Attachment;
            var attachment = g.CardManager.CreateCardInstance(a, 1); g.ZoneManager.MoveToHand(attachment, 1);
            var source = g.CardManager.CreateCardInstance(Load("XQ015"), 1);
            g.ZoneManager.AttachAndRegister(source, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);
            Assert.IsTrue(ghost.HasSubCategory("奴仆"), "非人类非吸血鬼角色增加奴仆");
            Assert.IsFalse(attachment.HasSubCategory("奴仆"), "非角色不被污染");
            g.ZoneManager.MoveToGraveyard(source, 1);
            Assert.IsFalse(ghost.HasSubCategory("奴仆"), "离场撤销改写");
        }

        [Scenario("SCN-XQ015-LEDGER-ELDER")]
        public void TestXQ015_血族长老检索顶六张只纳入本方庄园改写的人类()
            => CheckManorSearch(false);

        [Scenario("SCN-XQ015-LEDGER-LEGACY")]
        public void TestXQ015_家族传承检索整库只纳入本方庄园改写的人类()
            => CheckManorSearch(true);

        private static void CheckManorSearch(bool legacy)
        {
            // 三个独立局面，避免洗牌、次数上限和家族传承牺牲干扰候选对照。
            foreach (int seat in new[] { 0, 1, 2 })
            {
                var g = BtFixture.Game();
                var council = g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
                var source = g.CardManager.CreateCardInstance(Load(legacy ? "JC033" : "JC032"), 1);
                if (legacy) g.ZoneManager.AttachAndRegister(source, council);
                else g.ZoneManager.MoveToArea(source, JzWmFixture.Area(g), 1);
                var deck = new[] { "XQ001", "XQ012", "XQ013", "XQ003", "XQ003", "XQ003", "XQ005" }
                    .Select(id => g.CardManager.CreateCardInstance(Load(id), 1)).ToList();
                foreach (var card in deck) card.CurrentZone = CardZone.Deck;
                g.DeckManager.SetDeckPlayer1(deck);
                var top = deck[0]; var vampire = deck[1]; var seventh = deck[6];
                var opposing = g.CardManager.CreateCardInstance(Load("XQ001"), 2);
                g.ZoneManager.MoveToDeckTop(opposing, 2);
                Assert.IsFalse(top.HasSubCategory("吸血鬼"), "结附前人类不具有吸血鬼类别");
                if (seat != 0)
                    g.ZoneManager.AttachAndRegister(g.CardManager.CreateCardInstance(Load("XQ015"), seat),
                        g.ZoneManager.GetZoneCards(CardZone.CouncilZone, seat)[0]);
                Assert.AreEqual(seat == 1, top.HasSubCategory("吸血鬼"), "本方牌库按拥有者改写");
                Assert.AreEqual(seat == 2, opposing.HasSubCategory("吸血鬼"), "对方同名牌按对方拥有者改写");

                var picked = seat == 1 ? (legacy ? seventh : top) : vampire;
                var gw = TestGateway.Install(g, new AutoAnswerGateway { PreferUid = picked.UID });
                var ability = BtFixture.Effect(source, legacy ? "JC033_B_SacrificeSearchVampireToTargetArea"
                    : "JC032_1_SearchVampireCovert");
                var area = JzWmFixture.Area(g, legacy ? 1 : 0);
                Assert.IsTrue(g.EffectEngine.ActivateAbility(source, ability, null, -1, null, legacy ? area : null),
                    "发动真实检索 " + ability.EffectId);
                BtFixture.AssertStacked(g, source);
                Assert.AreEqual(0, gw.CountOf(Script.Net.ChoiceRequest.Kind.SelectDeckCard), "入栈时尚未检索");
                JzWmFixture.Settle(g);
                var request = gw.LastOf(Script.Net.ChoiceRequest.Kind.SelectDeckCard);
                Assert.IsNotNull(request, "结算时发出检索候选");
                Assert.AreEqual(1, request.PlayerId, "本方检索本方牌库");
                Assert.IsTrue(request.OptionUids.Contains(vampire.UID), "原生吸血鬼始终入选");
                Assert.AreEqual(seat == 1, request.OptionUids.Contains(top.UID), "顶牌须由本方庄园改写");
                Assert.AreEqual(seat == 1 && legacy, request.OptionUids.Contains(seventh.UID), "仅整库检索包含改写后的第七张");
                Assert.AreEqual(seat == 1 ? (legacy ? 3 : 2) : 1, request.OptionUids.Count, "不得混入吸血鬼附属或其他牌");
                Assert.IsTrue(picked.IsCovert, "选中的角色暗藏进场");
                Assert.AreEqual(area, picked.ZoneDetailId, "长老在本地区，家族传承在指定地区");
            }
        }

        [Scenario("SCN-XQ030-ADMISSION-010C006E02")]
        public void TestXQ030_黑白刀都移除且来源离场恢复()
        {
            var g = JzWmFixture.Game(); var ally = JzWmFixture.Field(g, JzWmFixture.Probe("xq-admit-blades"));
            var enemy = JzWmFixture.Field(g, JzWmFixture.Probe("xq-admit-enemy"), 2);
            foreach (var c in new[] { ally, enemy })
            foreach (string icon in new[] { "黑刀", "白刀" })
            {
                // 同生产 Gain 的两条通道：图标账本和对应能力值，不能造只有账本的探针。
                c.Grant("Icon", icon, 1);
                c.Grant("Attribute", EffectEngine.IconToAttribute(icon), 1);
                Assert.AreEqual(1, IconCountRule.CountOnCard(c, icon), "前置：实际具有 " + icon);
            }
            var source = g.CardManager.CreateCardInstance(Load("XQ030"), 1);
            g.ZoneManager.AttachAndRegister(source, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);
            foreach (string icon in new[] { "黑刀", "白刀" })
            {
                Assert.AreEqual(0, IconCountRule.CountOnCard(ally, icon), "本方失去当前有效 " + icon);
                Assert.AreEqual(1, IconCountRule.CountOnCard(enemy, icon), "敌方不失去 " + icon);
            }
            g.ZoneManager.MoveToGraveyard(source, 1);
            foreach (string icon in new[] { "黑刀", "白刀" }) Assert.AreEqual(1, IconCountRule.CountOnCard(ally, icon), "离场恢复 " + icon);
        }

        [Scenario("SCN-XQ030-ADMISSION-104D7F96F6")]
        [Scenario("SCN-XQ033-ADMISSION-104D7F96F6")]
        public void TestXQ030与033_失去图标后不再命中当前图标筛选()
        {
            var g = BtFixture.Game();
            var a = JzWmFixture.Probe("xq-admit-runtime-ally");
            var b = JzWmFixture.Probe("xq-admit-runtime-enemy");
            var ally = JzWmFixture.Field(g, a); var enemy = JzWmFixture.Field(g, b, 2);
            foreach (var card in new[] { ally, enemy })
            foreach (string icon in new[] { "黑刀", "白刀" })
            { card.Grant("Icon", icon, 1); card.Grant("Attribute", EffectEngine.IconToAttribute(icon), 1); }
            var mist = g.CardManager.CreateCardInstance(Load("XQ030"), 1);
            g.ZoneManager.AttachAndRegister(mist, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);
            Assert.AreEqual(0, IconCountRule.CountOnCard(ally, "黑刀,白刀"), "前置：本方已失去两个当前图标");
            Assert.AreEqual(2, IconCountRule.CountOnCard(enemy, "黑刀,白刀"), "前置：敌方仍有两个图标");
            var spell = g.CardManager.CreateCardInstance(Load("XQ033"), 1); g.ZoneManager.MoveToHand(spell, 1);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, spell.UID, JzWmFixture.Area(g), null), "真实慈悲指定该地区");
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Deck, enemy.CurrentZone, "有图标的敌方仍正常洗回，排除整条不生效的假绿");
            Assert.AreEqual(CardZone.AreaZone, ally.CurrentZone, "已失去所有当前图标的本方角色不得按旧图标账本洗走");
        }

        [Scenario("SCN-XQ030-ADMISSION-03150A7EB6")]
        public void TestXQ030_印刷黑白刀必须都失去()
        {
            var g = JzWmFixture.Game(); var t = JzWmFixture.Probe("xq-admit-printed-blades");
            t.Strength = t.FirstStrikeStrength = 1;
            var ally = JzWmFixture.Field(g, t);
            Assert.AreEqual(2, IconCountRule.CountOnCard(ally, "黑刀,白刀"), "前置：两个真实印刷图标");
            var mist = g.CardManager.CreateCardInstance(Load("XQ030"), 1);
            g.ZoneManager.AttachAndRegister(mist, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);
            Assert.AreEqual(0, IconCountRule.CountOnCard(ally, "黑刀,白刀"), "XQ030 必须同时抹去印刷黑刀和白刀的有效贡献");
        }

        [Scenario("SCN-XQ019-ADMISSION-37F13455FB")]
        [Scenario("SCN-XQ035-ADMISSION-37F13455FB")]
        public void TestXQ019与035_正面打出与付费现身均拒绝()
        {
            foreach (string id in new[] { "XQ019", "XQ035" })
            {
                var g = BtFixture.Game(); var card = g.CardManager.CreateCardInstance(Load(id), 1); g.ZoneManager.MoveToHand(card, 1);
                int mana = g.PlayerManager.GetAvailableMana(1);
                Assert.IsFalse(g.PlayerActionService.PlayCard(1, card.UID, JzWmFixture.Area(g), null), id + " 不可正面打出");
                Assert.AreEqual(CardZone.Hand, card.CurrentZone, "被拒不离手");
                card.SetCovert(true); g.ZoneManager.MoveToArea(card, JzWmFixture.Area(g), 1);
                Assert.IsFalse(g.TurnManager.RevealCovert(1, card.UID), id + " 不可付费现身");
                Assert.IsTrue(card.IsCovert, "被拒仍暗藏"); Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1), "拒绝不扣费");
            }
        }

        [Scenario("SCN-XQ034-ADMISSION-1E1955988A")]
        public void TestXQ034_快速行动真实打出抓一并清理()
        {
            var g = BtFixture.Game(); var source = g.CardManager.CreateCardInstance(Load("XQ034"), 1); g.ZoneManager.MoveToHand(source, 1);
            int deck = g.ZoneManager.GetZoneCards(CardZone.Deck, 1).Count;
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, source.UID, null, null), "真实打出灵感"); JzWmFixture.Settle(g);
            Assert.AreEqual(deck - 1, g.ZoneManager.GetZoneCards(CardZone.Deck, 1).Count, "抓一张");
            Assert.AreEqual(CardZone.Graveyard, source.CurrentZone, "事务正确清理"); Assert.IsTrue(g.StackManager.IsEmpty, "无挂起残留");
        }

        [Scenario("SCN-XQ029-ADMISSION-DC510A8139")]
        public void TestXQ029_空可选目标仍兑现黑眼声望前段()
        {
            var g = BtFixture.Game(); var source = JzWmFixture.Field(g, Load("XQ029"));
            int before = source.CurrentInvestigation;
            Assert.AreEqual(0, g.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Count
                + g.ZoneManager.GetZoneCards(CardZone.Graveyard, 2).Count, "前置：没有墓地目标");
            var effect = source.PlayerTemplate.EffectDataList.First(e => e.EffectId == "XQ029_1_GainDarkEyeRenownThenDeckBottom");
            Assert.IsTrue(g.EffectEngine.ActivateAbility(source, effect, null), "可选后段为空仍可发动");
            JzWmFixture.Settle(g);
            Assert.AreEqual(before + 1, source.CurrentInvestigation, "必须兑现黑眼，不能只测发动成功");
            Assert.IsTrue(source.HasActiveKeyword("声望"), "必须兑现声望");
        }

        // ==================== XQ029：可选目标的"合法空选择" vs "已选后丢失" ====================

        private const string Xq029EffectId = "XQ029_1_GainDarkEyeRenownThenDeckBottom";

        /// <summary>走**生产激活入口**（`ActivateAbilityWithChoicesAsync`）并从网关回包驱动取目标窗。</summary>
        private static (bool ok, JzWmChoiceGateway gw) ActivateXq029Online(
            GameInitializer g, CardInstance source, Func<Script.Net.ChoiceRequest, Script.Net.ChoiceResult> choose)
        {
            var gw = new JzWmChoiceGateway { Choose = choose };
            TestGateway.InstallAny(g, gw);
            bool ok = g.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID, Xq029EffectId, null, -1)
                .GetAwaiter().GetResult();
            return (ok, gw);
        }

        [Scenario("SCN-XQ029-ADMISSION-OPTIONAL-SKIP")]
        public void TestXQ029_有候选但跳过可选目标仍兑现前段()
        {
            var g = BtFixture.Game();
            var source = JzWmFixture.Field(g, Load("XQ029"));
            var body = JzWmFixture.Field(g, JzWmFixture.Probe("xq029_skip_body", "人类"));
            g.ZoneManager.MoveToGraveyard(body, 1);           // 合法候选（有候选 ≠ 必须选）
            int before = source.CurrentInvestigation;

            // 生产选择入口：**取消取目标窗** ＝ 玩家明确跳过这个可选目标。
            var (ok, gw) = ActivateXq029Online(g, source, req => new Script.Net.ChoiceResult
            {
                RequestId = req?.RequestId,
                Cancelled = req != null && req.RequestKind == Script.Net.ChoiceRequest.Kind.SelectTarget,
            });

            Assert.IsTrue(ok, "可选目标被玩家跳过 ⇒ 仍应发动（卡文『然后**你可以**』）");
            var ask = gw.Seen.FirstOrDefault(q => q.RequestKind == Script.Net.ChoiceRequest.Kind.SelectTarget);
            Assert.IsNotNull(ask, "有候选时必须问一次目标");
            Assert.IsFalse(ask.ForceChoice, "可选目标的询问窗**不得强制**（强制就无法跳过）");
            Assert.IsTrue(ask.OptionUids.Contains(body.UID), "候选里包含那张墓地角色");
            Assert.IsTrue(g.StackManager.Top?.OptionalTargetSkipped == true,
                "条目必须记录『合法未选择』——结算时不能靠 `Optional && target == null` 现推");

            JzWmFixture.Settle(g);
            Assert.AreEqual(before + 1, source.CurrentInvestigation, "跳过目标仍兑现黑眼");
            Assert.IsTrue(source.HasActiveKeyword("声望"), "跳过目标仍兑现声望");
            Assert.AreEqual(CardZone.Graveyard, body.CurrentZone, "被跳过的候选不得被移动");
            Assert.IsTrue(g.StackManager.IsEmpty, "无挂起残留");
        }

        [Scenario("SCN-XQ029-ADMISSION-OPTIONAL-PICK-LOST")]
        public void TestXQ029_已选墓地目标丢失仍获得黑眼声望()
        {
            var g = BtFixture.Game();
            var source = JzWmFixture.Field(g, Load("XQ029"));
            var body = JzWmFixture.Field(g, JzWmFixture.Probe("xq029_pick_body", "人类"));
            g.ZoneManager.MoveToGraveyard(body, 2);           // 对手墓地（"任一玩家墓地"）
            int before = source.CurrentInvestigation;

            var (ok, _) = ActivateXq029Online(g, source, req => new Script.Net.ChoiceResult
            {
                RequestId = req?.RequestId,
                SelectedUid = body.UID,                        // 明确选择了它
            });
            Assert.IsTrue(ok, "有合法目标时正常发动");
            var top = g.StackManager.Top;
            Assert.AreEqual(body.UID, top?.TargetCardUid, "入堆叠时锁定目标");
            Assert.IsFalse(top.OptionalTargetSkipped, "选了目标就不是『空选择』");
            Assert.IsTrue(top.TargetVersionId >= 0, "入堆叠必须登记目标版本号（D16 判据）");

            // 让它离场并变版（墓地 → 手牌）：这就是"已选择、后来丢失"，与"从未选择"不是一回事。
            g.ZoneManager.MoveToHand(body, 2);
            JzWmFixture.Settle(g);

            Assert.AreEqual(before + 1, source.CurrentInvestigation, "目标丢失只取消移动，不取消自身黑眼");
            Assert.IsTrue(source.HasActiveKeyword("声望"), "自身声望照常结算");
            Assert.AreEqual(CardZone.Hand, body.CurrentZone, "目标不得从新位置被取出");
        }

        [Scenario("SCN-XQ029-ADMISSION-ONCE-PER-TURN")]
        public void TestXQ029_空目标仍消费一次且下回合重置()
        {
            var g = BtFixture.Game();
            var source = JzWmFixture.Field(g, Load("XQ029"));
            var effect = source.PlayerTemplate.EffectDataList.First(e => e.EffectId == Xq029EffectId);

            Assert.IsTrue(g.EffectEngine.ActivateAbility(source, effect, null), "首次发动（空可选目标）");
            JzWmFixture.Settle(g);
            int manaAfterFirst = g.PlayerManager.GetAvailableMana(1);

            Assert.IsFalse(g.EffectEngine.ActivateAbility(source, effect, null),
                "『该能力每回合只能发动一次』⇒ 同回合第二次必须被拒");
            Assert.AreEqual(manaAfterFirst, g.PlayerManager.GetAvailableMana(1), "被拒不得重复扣费");
            Assert.IsTrue(g.StackManager.IsEmpty, "被拒不产生堆叠残留");

            g.TurnManager.NextTurn();
            g.TurnManager.FirstPlayerId = 1;
            g.TurnManager.PriorityPlayerId = 1;
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            Assert.IsFalse(source.IsAbilityLimitReached(Xq029EffectId, 1), "新回合按既有规则恢复发动资格");
        }

        // ==================== XQ030：失去层（印刷＋授予＋标志）与转换层 ====================

        /// <summary>真实的阿瓦隆岛的迷雾结附于本方秘社（持续效果按 `SetStaticRuleRegistrations` 登记）。</summary>
        private static CardInstance AttachMist(GameInitializer g, int pid = 1)
        {
            var mist = g.CardManager.CreateCardInstance(Load("XQ030"), pid);
            g.ZoneManager.AttachAndRegister(mist, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, pid)[0]);
            return mist;
        }

        private static PlayerCardData BladeProbe(string uid, int strength, int fsStrength, int power = 0)
        {
            var t = JzWmFixture.Probe(uid);
            t.Strength = strength; t.FirstStrikeStrength = fsStrength; t.Power = power;
            return t;
        }

        [Scenario("SCN-XQ030-ADMISSION-MIXED-SOURCES")]
        public void TestXQ030_混合来源失去且标志实体保留()
        {
            var g = JzWmFixture.Game();
            var ally = JzWmFixture.Field(g, BladeProbe("xq030_mixed", 1, 1));   // 印刷黑白刀各 1
            ally.Grant("Attribute", "战斗", 1);                                // 普通授予黑刀 +1
            ally.Grant("Attribute", "调查", 1);                                // 非刀图标（对照组）
            g.CardManager.AddCounter(ally, "黑刀", 1);                         // 真实「［黑刀］能力图标标志」
            g.CardManager.AddCounter(ally, "时间标志", 2);                     // 与该规则无关的标志

            Assert.AreEqual(3, ally.CurrentIconCount("战斗"), "前置：印刷1＋授予1＋标志1＝3");
            Assert.AreEqual(1, ally.CurrentIconCount("先手战斗"), "前置：印刷白刀 1");
            Assert.AreEqual(1, ally.CurrentIconCount("调查"), "前置：非刀图标 1");

            AttachMist(g);

            Assert.AreEqual(0, ally.CurrentIconCount("战斗"), "印刷＋授予＋标志**全部**正贡献都被失去层清掉");
            Assert.AreEqual(0, ally.CurrentIconCount("先手战斗"), "白刀同理");
            Assert.AreEqual(1, ally.CurrentIconCount("调查"), "失去只覆盖指定类型（黑刀/白刀），不波及黑眼");
            Assert.AreEqual(1, ally.Counters.TryGetValue("黑刀", out var blade) ? blade : 0,
                "R11：失去**不是**移除标志——实体数量必须原样保留");
            Assert.AreEqual(2, ally.Counters.TryGetValue("时间标志", out var time) ? time : 0,
                "无关标志完全不动");
            Assert.AreEqual(0, ally.CurrentStrength, "对抗属性同源：战斗＝0");
            Assert.AreEqual(0, AreaStatsCalculator.SumPlayerValue(g.ZoneManager, g.PlayerManager,
                JzWmFixture.Area(g), 1, CombatManager.CombatType.Strength), "地区合计（卡面读数）同样为 0");

            // 来源离场 → 按剩余输入精确恢复（印刷1＋授予1＋标志1）
            g.ZoneManager.MoveToGraveyard(g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0], 1);
            Assert.AreEqual(3, ally.CurrentIconCount("战斗"), "失去层撤销后按**仍有效**的输入恢复");
            Assert.AreEqual(1, ally.CurrentIconCount("先手战斗"), "白刀恢复");
        }

        [Scenario("SCN-XQ030-ADMISSION-LATE-GRANT-STILL-LOST")]
        public void TestXQ030_失去期间新增授予仍受抑制()
        {
            var g = JzWmFixture.Game();
            var ally = JzWmFixture.Field(g, BladeProbe("xq030_late", 1, 1));
            AttachMist(g);
            Assert.AreEqual(0, ally.CurrentIconCount("战斗"), "前置：印刷黑刀已被失去");

            ally.Grant("Attribute", "战斗", 2);          // 失去期间才到场的普通授予
            ally.Grant("Icon", "黑刀", 2);               // 图标账本通道
            g.CardManager.AddCounter(ally, "黑刀", 1);   // 失去期间才放的标志

            Assert.AreEqual(0, ally.CurrentIconCount("战斗"),
                "失去层是**派生**的：后到的授予每次读数都被清，不靠『失去那一刻的快照』或时间戳");
            Assert.AreEqual(0, ally.CurrentStrength, "对抗属性同样是 0");
        }

        [Scenario("SCN-XQ030-ADMISSION-CONVERSION-REPRODUCES")]
        public void TestXQ030_转换层可重新产生黑刀()
        {
            var g = BtFixture.Game();   // 需要网关（事务结算/选择）
            var ally = JzWmFixture.Field(g, BladeProbe("xq030_convert", 0, 0, power: 1));   // 只有印刷黑星
            AttachMist(g);
            Assert.AreEqual(0, ally.CurrentIconCount("战斗"), "前置：迷雾已让黑白刀类为 0（本来也没有）");
            Assert.AreEqual(1, ally.CurrentIconCount("势力"), "黑星不在 XQ030 的失去清单里");

            // 真实 JC106「酒神秘仪」：黑星/白星 → 黑刀（7e 转换）。
            var spell = g.CardManager.CreateCardInstance(Load("JC106"), 1);
            var effect = spell.PlayerTemplate.EffectDataList.First(e => e.EffectId == "JC106_1_ReplaceStarsToBladeAndGainSpirit");
            g.EffectEngine.ResolveEffect(effect, spell, ally, "", -1, -1, -1);

            Assert.AreEqual(0, ally.CurrentIconCount("势力"), "源图标（黑星）被转换走");
            Assert.AreEqual(1, ally.CurrentIconCount("战斗"),
                "R12：转换层在失去层**之后**——被失去的黑刀不阻止转换重新产出黑刀");
            Assert.AreEqual(1, ally.CurrentStrength, "对抗属性与查询同源");
            Assert.AreEqual(1, IconCountRule.CountOnCard(ally, "黑刀"),
                "后续筛选通道（`实际图标:`）读到同一个结果");
        }

        [Scenario("SCN-XQ030-ADMISSION-MULTI-SOURCE-NO-RESIDUE")]
        public void TestXQ030_多来源重算与移除无残账()
        {
            var g = JzWmFixture.Game();
            var ally = JzWmFixture.Field(g, BladeProbe("xq030_multi", 1, 1));
            var enemy = JzWmFixture.Field(g, BladeProbe("xq030_multi_enemy", 1, 1), 2);

            var m1 = AttachMist(g);
            // 另一独立来源提供相同的抑制，XQ030 的在场独有名额仍然生效。
            var secondSource = JzWmFixture.Probe("xq030_second_suppression");
            secondSource.CategoryFlag = CardCategory.Attachment;
            secondSource.TargetRules.Add(TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly));
            secondSource.EffectDataList.Add(m1.PlayerTemplate.EffectDataList.Single(e => e.IconSuppression != null));
            var m2 = g.CardManager.CreateCardInstance(secondSource, 1);
            g.ZoneManager.AttachAndRegister(m2, m1.AttachedTo);
            Assert.AreEqual(CardZone.AttachedZone, m1.CurrentZone);
            Assert.AreEqual(CardZone.AttachedZone, m2.CurrentZone);
            for (int i = 0; i < 3; i++) g.EffectEngine.ReapplyIconSuppressions();   // 反复重算必须幂等

            Assert.AreEqual(0, ally.CurrentIconCount("战斗"), "两份抑制 + 三次重算后仍然为 0");
            Assert.AreEqual(0, ally.CurrentIconCount("先手战斗"), "白刀同样");
            Assert.AreEqual(1, enemy.CurrentIconCount("战斗"), "敌方不受影响");
            Assert.AreEqual(1, enemy.CurrentIconCount("先手战斗"), "敌方白刀不受影响");

            g.ZoneManager.MoveToGraveyard(m1, 1);
            Assert.AreEqual(0, ally.CurrentIconCount("战斗"), "只移除一份 ⇒ 另一份仍然生效");

            g.ZoneManager.MoveToGraveyard(m2, 1);
            Assert.AreEqual(1, ally.CurrentIconCount("战斗"), "全部移除 ⇒ 精确恢复到印刷值 1（不留残账/不重复扣）");
            Assert.AreEqual(1, ally.CurrentIconCount("先手战斗"), "白刀精确恢复");
            Assert.AreEqual(0, ally.GetAttributeRaw("战斗"), "旧实现的『负授予』残账不得存在");
        }

        // ==================== XQ030：跨地区对照与投影一致性 ====================

        [Scenario("SCN-XQ030-ADMISSION-CROSS-AREA")]
        public void TestXQ030_跨地区本方失去敌方保留()
        {
            var g = JzWmFixture.Game();
            var ally0 = JzWmFixture.Field(g, BladeProbe("xq030_x_ally0", 1, 1));
            var ally1 = JzWmFixture.Field(g, BladeProbe("xq030_x_ally1", 1, 1), 1, 1);
            var foe0 = JzWmFixture.Field(g, BladeProbe("xq030_x_foe0", 1, 1), 2);
            var foe1 = JzWmFixture.Field(g, BladeProbe("xq030_x_foe1", 1, 1), 2, 1);
            int allyDef0 = ally0.CurrentDefense, allyDef1 = ally1.CurrentDefense;
            int foeDef0 = foe0.CurrentDefense, foeDef1 = foe1.CurrentDefense;

            AttachMist(g);

            foreach (var ally in new[] { ally0, ally1 })
            {
                Assert.AreEqual(0, ally.CurrentIconCount("战斗"), "本方角色（**每个地区**）都失去黑刀");
                Assert.AreEqual(0, ally.CurrentIconCount("先手战斗"), "白刀同理，不按地区漏算");
                Assert.AreEqual(0, ally.CurrentStrength, "卡面/对抗读数同源");
            }
            Assert.AreEqual(allyDef0 + 1, ally0.CurrentDefense, "＋1 防御是**普通授予**且不限本地区（卡文『本方角色』）");
            Assert.AreEqual(allyDef1 + 1, ally1.CurrentDefense, "另一地区同样 +1（光环不是『本地区』）");

            foreach (var foe in new[] { foe0, foe1 })
            {
                Assert.AreEqual(1, foe.CurrentIconCount("战斗"), "敌方（含另一地区）保留黑刀 ⇒ AllyOnly 生效");
                Assert.AreEqual(1, foe.CurrentIconCount("先手战斗"), "敌方白刀保留");
            }
            Assert.AreEqual(foeDef0, foe0.CurrentDefense, "敌方不加防御");
            Assert.AreEqual(foeDef1, foe1.CurrentDefense, "另一地区的敌方也不加防御");
        }

        [Scenario("SCN-XQ030-ADMISSION-SNAPSHOT-CONSISTENCY")]
        public void TestXQ030_服务端快照与客户端投影同源一致()
        {
            var g = JzWmFixture.Game();
            // 真实卡（印刷黑刀 2 / 防御 1）+ 探针白刀：客户端要能从 `TemplateUid` 反查到模板，
            // 探针模板不在客户端模板库里（`NetClientCardManager` 扫的是 res://Cards/Data），故主角用真卡。
            var blade = JzWmFixture.Field(g, JzWmFixture.Load("JC", "JC014_gongluqishi"));
            var white = JzWmFixture.Field(g, BladeProbe("xq030_snap_white", 0, 2));
            string area = JzWmFixture.Area(g);

            var view = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 1, ownsCardManager: true);
            try
            {
                view.ApplySnapshot(g.BuildSnapshotFor(1));
                Assert.AreEqual(2, IconCountRule.CountOnCard(blade, "黑刀"), "前置：本方印刷黑刀 2");

                // 【先手资格】只影响对抗用的先手加成，**不改变**"具有/数量"查询（R13：查的是图标个数）
                int q1 = IconCountRule.CountOnCard(white, "白刀");
                g.TurnManager.FirstPlayerId = 2;
                int q2 = IconCountRule.CountOnCard(white, "白刀");
                g.TurnManager.FirstPlayerId = 1;
                Assert.AreEqual(2, q1, "印刷白刀 2");
                Assert.AreEqual(q1, q2, "先手资格不改变白刀『具有/数量』查询");

                int strengthBefore = AreaStatsCalculator.SumPlayerValue(g.ZoneManager, g.PlayerManager,
                    area, 1, CombatManager.CombatType.Strength);
                Assert.AreEqual(4, strengthBefore, "前置：黑刀 2 ＋ 白刀 2（此刻本方是先手，先手值同时计入）");

                AttachMist(g);

                // 服务端最终数
                Assert.AreEqual(0, IconCountRule.CountOnCard(blade, "黑刀"), "服务端当前最终值 0");
                Assert.AreEqual(0, blade.CurrentStrength, "卡面读数 0");
                Assert.AreEqual(0, AreaStatsCalculator.SumPlayerValue(g.ZoneManager, g.PlayerManager,
                    area, 1, CombatManager.CombatType.Strength),
                    "地区合计同步归零（卡面读数与对抗/合计同源，不是只改查询工具）");

                // 中间层卫生：反复重算既不留残账也不产生负账本（"无中间层闪烁"的判据）
                for (int i = 0; i < 3; i++)
                {
                    g.EffectEngine.ReapplyIconSuppressions();
                    Assert.AreEqual(0, blade.CurrentIconCount("战斗"), "第 " + (i + 1) + " 次重算仍为 0（幂等）");
                    Assert.AreEqual(0, blade.GetAttributeRaw("战斗"), "失去层不得以负授予冒充（账本里不出现负数）");
                }

                // 客户端投影：同一份快照下行后，客户端算出的"具有/数量"与服务端一致
                view.ApplySnapshot(g.BuildSnapshotFor(1));
                var clientBlade = view.ClientCardManager.GetInstance(blade.UID);
                Assert.IsNotNull(clientBlade, "客户端应能从 TemplateUid 重建该角色");
                Assert.AreEqual(0, clientBlade.CurrentIconCount("战斗"),
                    "★失去层必须随快照下行（否则客户端仍算『有黑刀』）");
                Assert.AreEqual(blade.CurrentStrength, clientBlade.CurrentStrength, "卡面数值两端同值");
                Assert.AreEqual(blade.CurrentDefense, clientBlade.CurrentDefense, "防御同样两端同值");
                Assert.AreEqual(IconCountRule.CountOnCard(blade, "黑刀,白刀"),
                    IconCountRule.CountOnCard(clientBlade, "黑刀,白刀"), "图标计数两端同解");

                // 来源离场 → 两端同时恢复
                g.ZoneManager.MoveToGraveyard(g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0], 1);
                view.ApplySnapshot(g.BuildSnapshotFor(1));
                Assert.AreEqual(2, blade.CurrentIconCount("战斗"), "服务端恢复 2");
                Assert.AreEqual(2, view.ClientCardManager.GetInstance(blade.UID).CurrentIconCount("战斗"),
                    "客户端随快照恢复 2（无残留失去层）");
            }
            finally { view.Dispose(); }
        }

        private static CardInstance AttachAreaCard(GameInitializer game, string id, int player, string area)
        {
            var card = game.CardManager.CreateCardInstance(Load(id), player);
            game.ZoneManager.AttachAndRegister(card, null, area);
            return card;
        }

        [Scenario("SCN-XQ001-ATTACHED-LOCK")]
        public void TestXQ001_角色附属行动及合成触发同受地区封锁()
        {
            var g = BtFixture.Game();
            var area = JzWmFixture.Area(g);
            g.AreaManager.AddPowerMark(area, 1, 1);
            var resident = AttachAreaCard(g, "JZ073", 1, area);
            var attachment = AttachAreaCard(g, "XQ025", 1, area);
            var source = JzWmFixture.Field(g, Load("XQ001"), 2);
            var action = BtFixture.Effect(resident, "JZ073_3_DenyBarrier");
            BtFixture.Action(g);
            Assert.IsFalse(ActivateEligibility.CanActivateEffect(resident, action, g.TurnManager, g.PlayerManager, g.CardManager),
                "同区道祖神行动不进候选");
            Assert.IsFalse(g.EffectEngine.IsAbilityLocked(attachment, "触发"), "纯附属无角色资格");
            var striker = JzWmFixture.Field(g, JzWmFixture.Probe("xq001_granted_strike"));
            striker.Grant("Attribute", "袭击", 1);
            resident.Grant("Keyword", "声望", 1);
            g.TurnManager.EmitPoints.UncoverTrigger(striker, 1, area);
            g.TurnManager.EmitPowerCombatEnded(area);
            Assert.IsTrue(g.StackManager.IsEmpty, "未横置时，合成袭击和声望都被封锁");
            source.SetTapped(true);
            BtFixture.Action(g);
            Assert.IsTrue(ActivateEligibility.CanActivateEffect(resident, action, g.TurnManager, g.PlayerManager, g.CardManager),
                "横置禁音使后，道祖神恢复行动");
            g.TurnManager.EmitPoints.UncoverTrigger(striker, 1, area);
            Assert.AreEqual(striker.UID, g.StackManager.Top?.SourceCardUid, "恢复合成袭击");
            JzWmFixture.Settle(g);
        }

        [Scenario("SCN-XQ030-ATTACHED-DEFENSE-LOSS")]
        public void TestXQ030_附属区正面角色加防且失去黑白刀()
        {
            var g = BtFixture.Game();
            var area = JzWmFixture.Area(g);
            var resident = AttachAreaCard(g, "JZ072", 1, area);
            var enemy = AttachAreaCard(g, "JZ072", 2, area);
            var plain = AttachAreaCard(g, "XQ025", 1, area);
            foreach (var card in new[] { resident, enemy, plain })
                foreach (var icon in new[] { "黑刀", "白刀" })
                    g.CardManager.AddCounter(card, icon, 1);
            var mist = AttachMist(g);
            Assert.AreEqual(2, resident.CurrentDefense, "童子获得防御加一");
            Assert.AreEqual(1, enemy.CurrentDefense, "敌方童子原防御");
            foreach (var icon in new[] { "黑刀", "白刀" })
            {
                Assert.AreEqual(0, IconCountRule.CountOnCard(resident, icon), "本方失去 " + icon);
                Assert.AreEqual(1, IconCountRule.CountOnCard(enemy, icon), "敌方保留 " + icon);
                Assert.AreEqual(1, IconCountRule.CountOnCard(plain, icon), "纯附属保留 " + icon);
            }
            g.ZoneManager.MoveToGraveyard(mist, 1);
            Assert.AreEqual(1, resident.CurrentDefense, "迷雾离场撤销防御");
            Assert.AreEqual(1, IconCountRule.CountOnCard(resident, "白刀"), "失去层撤销后恢复白刀");
        }

        [Scenario("SCN-XQ031-ATTACHED-RENOWN")]
        public void TestXQ031_头版头条授予地区角色声望并触发与回收两份光环()
        {
            var g = BtFixture.Game();
            var gateway = TestGateway.InstallAny(g, new PendingGateway { SuspendEffectMode = true });
            var area = JzWmFixture.Area(g);
            var resident = AttachAreaCard(g, "JZ072", 1, area);
            var plain = AttachAreaCard(g, "XQ025", 1, area);
            plain.Grant("Keyword", "声望", 1);
            JzWmFixture.Field(g, Load("XQ031"), 1, 1);
            JzWmFixture.Field(g, Load("XG017"), 1, 1);
            var paper = g.CardManager.CreateCardInstance(Load("XG045"), 1);
            g.ZoneManager.AttachAndRegister(paper, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);
            JzWmFixture.Settle(g);
            void ChangeRenown(int mode)
            {
                paper.SetTapped(false);
                BtFixture.Action(g);
                _ = g.TurnManager.ActivateAbilityWithChoicesAsync(1, paper.UID, "XG045_2_ChangeRenown", resident.UID, -1);
                Assert.AreEqual(1, gateway.PendingCount, "先选获得或失去声望");
                gateway.AnswerModeAt(0, mode);
                JzWmFixture.Settle(g);
            }
            ChangeRenown(0);
            Assert.IsTrue(resident.HasActiveKeyword("声望"), "头版头条可授予声望");
            Assert.AreEqual(3, resident.CurrentDefense, "大主教与研讨会各加一");
            Assert.IsTrue(resident.HasActiveKeyword("屏障"), "大主教授予屏障");
            Assert.IsFalse(plain.HasActiveKeyword("屏障"), "纯附属不受光环");
            resident.SetTapped(true);
            Assert.AreEqual(0, RenownRule.CountRenownCharacters(g.ZoneManager, area, 1), "横置不计，纯附属不计");
            g.TurnManager.EmitPowerCombatEnded(area);
            Assert.IsTrue(g.StackManager.IsEmpty, "横置不触发");
            resident.SetTapped(false);
            Assert.AreEqual(1, RenownRule.CountRenownCharacters(g.ZoneManager, area, 1), "只统计同区正面声望角色");
            g.TurnManager.EmitPowerCombatEnded(area);
            Assert.AreEqual(resident.UID, g.StackManager.Top?.SourceCardUid, "仅童子产生声望触发");
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, g.AreaManager.GetPowerMark(area, 1), "本区获得一个势力标志");
            ChangeRenown(1);
            Assert.IsFalse(resident.HasActiveKeyword("声望"), "失去声望");
            Assert.IsFalse(resident.HasActiveKeyword("屏障"), "一并撤销屏障");
            Assert.AreEqual(1, resident.CurrentDefense, "两份防御均撤销");
        }

        [Scenario("SCN-XQ043-ATTACHED-SPIRIT")]
        public void TestXQ043_空鸣御守结附角色后仍按同区灵体转换()
        {
            var g = BtFixture.Game();
            var area = JzWmFixture.Area(g);
            var host = JzWmFixture.Field(g, JzWmFixture.Probe("xq043_host"), 2);
            var spirit = g.CardManager.CreateCardInstance(Load("JC121"), 2);
            g.ZoneManager.AttachAndRegister(spirit, host);
            var plain = AttachAreaCard(g, "XQ025", 1, area);
            plain.Grant("Keyword", "灵体", 1);
            Assert.AreEqual(2, IconCountRule.CountOnCard(spirit, "白刀"), "前置：附身后两枚白刀");
            var source = AttachAreaCard(g, "XQ043", 1, area);
            Assert.AreEqual(2, IconCountRule.CountOnCard(spirit, "黑刀"), "异方附属区角色也转换");
            Assert.AreEqual(0, IconCountRule.CountOnCard(spirit, "白刀"), "原白刀不再贡献");
            Assert.AreEqual(1, IconCountRule.CountOnCard(plain, "白眼"), "纯附属不转换");
            g.ZoneManager.MoveToGraveyard(source, 1);
            Assert.AreEqual(2, IconCountRule.CountOnCard(spirit, "白刀"), "具现化离场还原");
        }

        // ==================== XQ033：按当前最终结果筛选 ====================

        [Scenario("SCN-XQ033-ATTACHED-AREA-CHARACTER")]
        public void TestXQ033_同区持刀的地区附属角色也洗回牌库()
        {
            var g = BtFixture.Game();
            string area = JzWmFixture.Area(g);
            var resident = g.CardManager.CreateCardInstance(Load("JZ072"), 2);
            var attachment = g.CardManager.CreateCardInstance(Load("XQ025"), 2);
            g.ZoneManager.AttachAndRegister(resident, null, area);
            g.ZoneManager.AttachAndRegister(attachment, null, area);
            g.CardManager.AddCounter(resident, "黑刀", 1);
            g.CardManager.AddCounter(attachment, "黑刀", 1);
            Assert.AreEqual(1, resident.CurrentIconCount("战斗"), "同区角色附属有黑刀");
            Assert.AreEqual(1, attachment.CurrentIconCount("战斗"), "同区纯附属也有黑刀");
            var elsewhere = JzWmFixture.Field(g, BladeProbe("xq033_elsewhere", 1, 0), 2, 1);

            var spell = g.CardManager.CreateCardInstance(Load("XQ033"), 1);
            g.ZoneManager.MoveToHand(spell, 1);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, spell.UID, area, null), "慈悲选择目标地区");
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.Deck, resident.CurrentZone, "附属区保留正面角色身份的童子洗回牌库");
            Assert.AreEqual(CardZone.AttachedZone, attachment.CurrentZone, "同区纯附属留场");
            Assert.AreEqual(CardZone.AreaZone, elsewhere.CurrentZone, "其他地区的持刀角色留场");
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "事务结算后入墓");
        }

        [Scenario("SCN-XQ033-ADMISSION-PRINTED-LOST")]
        public void TestXQ033_印刷刀被失去后不命中()
        {
            var g = BtFixture.Game();
            var mine = JzWmFixture.Field(g, BladeProbe("xq033_printed_ally", 1, 1));
            var foe = JzWmFixture.Field(g, BladeProbe("xq033_printed_enemy", 1, 1), 2);
            AttachMist(g);   // 迷雾只作用于本方
            Assert.AreEqual(0, mine.CurrentIconCount("战斗"), "前置：本方印刷黑刀已被失去");

            var spell = g.CardManager.CreateCardInstance(Load("XQ033"), 1);
            g.ZoneManager.MoveToHand(spell, 1);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, spell.UID, JzWmFixture.Area(g), null), "真实慈悲指定该地区");
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.AreaZone, mine.CurrentZone, "印刷刀被失去的本方角色不命中（旧通道会误洗）");
            Assert.AreEqual(CardZone.Deck, foe.CurrentZone, "敌方仍有刀 ⇒ 照常洗回（排除整条不生效的假绿）");
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "事务正确清理");
        }

        [Scenario("SCN-XQ033-ADMISSION-CONVERTED-HIT")]
        public void TestXQ033_转换后重新有刀仍命中()
        {
            var g = BtFixture.Game();
            var mine = JzWmFixture.Field(g, BladeProbe("xq033_conv_ally", 0, 0, power: 1));
            AttachMist(g);
            Assert.AreEqual(0, mine.CurrentIconCount("战斗"), "前置：本来没有黑刀");

            var jc106 = g.CardManager.CreateCardInstance(Load("JC106"), 1);
            var conv = jc106.PlayerTemplate.EffectDataList.First(e => e.EffectId == "JC106_1_ReplaceStarsToBladeAndGainSpirit");
            g.EffectEngine.ResolveEffect(conv, jc106, mine, "", -1, -1, -1);
            Assert.AreEqual(1, mine.CurrentIconCount("战斗"), "前置：转换产出黑刀 1");

            var spell = g.CardManager.CreateCardInstance(Load("XQ033"), 1);
            g.ZoneManager.MoveToHand(spell, 1);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, spell.UID, JzWmFixture.Area(g), null), "真实慈悲");
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.Deck, mine.CurrentZone,
                "转换**之后**才具有的黑刀必须命中——不得靠『有抑制就一律排除』的特判");
        }

        [Scenario("SCN-XQ033-ADMISSION-GRANT-AND-NEGATIVE")]
        public void TestXQ033_纯属性授予与负修正按最终值判断()
        {
            var g = BtFixture.Game();
            var granted = JzWmFixture.Field(g, BladeProbe("xq033_grant_ally", 0, 0));
            granted.Grant("Attribute", "战斗", 2);                       // 无印刷，纯授予
            var wiped = JzWmFixture.Field(g, BladeProbe("xq033_neg_ally", 0, 0), 1, 1);
            wiped.Grant("Attribute", "战斗", 1);
            wiped.Grant("Attribute", "战斗", -2);                        // 净 −1 ⇒ 当前应视为 0

            Assert.AreEqual(2, granted.CurrentIconCount("战斗"), "前置：授予有效");
            Assert.AreEqual(0, wiped.CurrentIconCount("战斗"), "前置：负修正把该类压到 0（R14 逐类下限）");

            var spell = g.CardManager.CreateCardInstance(Load("XQ033"), 1);
            g.ZoneManager.MoveToHand(spell, 1);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, spell.UID, JzWmFixture.Area(g), null), "真实慈悲");
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.Deck, granted.CurrentZone, "有效战斗授予 > 0 ⇒ 命中（与卡文『具有』同义）");
            Assert.AreEqual(CardZone.AreaZone, wiped.CurrentZone, "最终值 ≤ 0 ⇒ 不命中");
        }
    }
}
