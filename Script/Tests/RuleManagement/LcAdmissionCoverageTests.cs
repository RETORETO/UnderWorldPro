using System;
using System.Linq;
using System.Reflection;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Data.Effects.Contracts;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;
using Script.UI;

namespace Script.Tests
{
    /// <summary>LC真实资源接入；不修改生产实现。按2026-11-19用户反馈检查入口和挂起边界。</summary>
    public sealed class LcAdmissionCoverageTests : TestRunner
    {
        private RuleManagementArtifacts.RealAbilityIndex _abilityIndex;
        private RuleManagementArtifacts.RealAbilityIndex AbilityIndex
            => _abilityIndex ??= new RuleManagementArtifacts.RealAbilityIndex(AbilityNodeExporter.ExportAll());

        // 用户提供的牌面独有身份，独立于资源和导出节点，保证删掉字段时仍会失败。
        private static readonly (string Id, string Identity, bool DeckUnique)[] UniqueCards =
        {
            ("LC001", "西比尔", false),
            ("LC002", "程安国", false),
            ("LC003", "希妲·克伦泽", false),
            ("LC004", "卡德兰", false),
            ("LC006", "瓦尔德", false),
            ("LC014", "米达伦", true),
            ("LC015", "莲月合一", true),
            ("LC016", "江月", false),
            ("LC017", "江莲", false),
            ("LC018", "九", true),
            ("LC023", "安格鲁", false),
        };

        private static PlayerCardData Load(string id)
        { var t = ChoiceSpecTextSource.LoadByCardId(id); Assert.IsNotNull(t, id); return t; }
        private static CardInstance Hand(GameInitializer g, string id)
        { var c = g.CardManager.CreateCardInstance(Load(id), 1); g.ZoneManager.MoveToHand(c, 1); return c; }
        private static EffectData Effect(CardInstance c, string id)
            => c.PlayerTemplate.EffectDataList.First(x => x.EffectId == id);
        private static void Tick(GameInitializer g)
        { for (int i = 0; i < 6; i++) JzWmFixture.Invoke(g, "ResolveStackTop"); }
        private static void ResolveTop(GameInitializer g) => JzWmFixture.Invoke(g, "ResolveStackTop");

        private static CardInstance PlaceUniqueCard(GameInitializer g, PlayerCardData template, int controller)
        {
            if (template.CategoryFlag == CardCategory.Attachment)
            {
                var attachment = g.CardManager.CreateCardInstance(template, controller);
                var council = g.ZoneManager.GetZoneCards(CardZone.CouncilZone, controller)[0];
                g.ZoneManager.AttachAndRegister(attachment, council);
                return attachment;
            }
            return JzWmFixture.Field(g, template, controller);
        }

        [Scenario("SCN-LC-UNIQUE-IDENTITY")]
        public void TestLC_独有身份按用户牌名查询并独立于构筑唯一()
        {
            var g = JzWmFixture.Game();
            foreach (var (id, identity, deckUnique) in UniqueCards)
            {
                var template = Load(id);
                Assert.AreEqual(identity, template.UniqueField, id);
                var card = g.CardManager.CreateCardInstance(template, 1);
                Assert.AreEqual(identity, UniqueRule.UniqueIdentity(card), id);
                Assert.IsTrue(DeckSearchFilter.Matches("独有", card), id);
                Assert.AreEqual(deckUnique, DeckCopyLimit.HasViolation(new[] { template, template }), id);
                Assert.IsTrue(AbilityIndex.NodesOf(id).Any(node => node.Path == "Cards/UniqueField"), id);
            }
        }

        [Scenario("SCN-LC-UNIQUE-FIELD-COPIES")]
        public void TestLC_真实独有双方各一张合法且同控制者复数收敛()
        {
            foreach (var (id, identity, _) in UniqueCards)
            {
                var g = JzWmFixture.Game();
                g.TurnManager.SetRandomSource(new FixedRng(0));
                var template = Load(id);
                var fieldZone = template.CategoryFlag == CardCategory.Attachment
                    ? CardZone.AttachedZone : CardZone.AreaZone;
                var first = PlaceUniqueCard(g, template, 1);
                var opponent = PlaceUniqueCard(g, template, 2);
                Assert.AreEqual(fieldZone, first.CurrentZone, id);
                Assert.AreEqual(fieldZone, opponent.CurrentZone, id);

                // LC004 的领袖裁决早于独有裁决，压制已在场的领袖以单独验证独有身份。
                if (id == "LC004") first.SuppressKeyword("领袖", true);
                first.SetTapped(true);
                var deaths = new System.Collections.Generic.List<CardInstance>();
                g.CardManager.OnCardDied += deaths.Add;
                var duplicate = PlaceUniqueCard(g, template, 1);
                Assert.AreEqual(CardZone.Graveyard, duplicate.CurrentZone, id);
                Assert.IsTrue(deaths.SequenceEqual(new[] { duplicate }), id + "只广播一次规则牺牲死亡");
                Assert.IsTrue(UniqueRule.SameIdentityOnField(g.CardManager, 1, identity).SequenceEqual(new[] { first }), id);
                Assert.IsTrue(UniqueRule.SameIdentityOnField(g.CardManager, 2, identity).SequenceEqual(new[] { opponent }), id);
            }
        }

        [Scenario("SCN-LC-UNIQUE-CONTROL")]
        public void TestLC_真实独有夺控按独立于拥有者的名额收敛()
        {
            foreach (var (id, identity, _) in UniqueCards)
            {
                var g = JzWmFixture.Game();
                g.TurnManager.SetRandomSource(new FixedRng(0));
                var template = Load(id);
                var first = PlaceUniqueCard(g, template, 1);
                var captured = PlaceUniqueCard(g, template, 2);
                Assert.AreEqual(captured, UniqueRule.SameIdentityOnField(g.CardManager, 2, identity).Single(), id);
                g.ZoneManager.ChangeController(captured, 1);
                Assert.AreEqual(CardZone.Graveyard, captured.CurrentZone, id);
                Assert.IsTrue(UniqueRule.SameIdentityOnField(g.CardManager, 1, identity).SequenceEqual(new[] { first }), id);
                Assert.IsTrue(g.ZoneManager.GetZoneCards(CardZone.Graveyard, 2).Contains(captured), id);
            }
        }

        [Scenario("SCN-LC015-ETERNAL-ABILITY-VS-RULE")]
        public void TestLC015_永恒阻止能力移墓与死亡但保留规则性牺牲()
        {
            var g = JzWmFixture.Game();
            var template = Load("LC015");
            var card = PlaceUniqueCard(g, template, 1);
            var deaths = new System.Collections.Generic.List<CardInstance>();
            g.CardManager.OnCardDied += deaths.Add;

            g.CardManager.MoveCardToGraveyard(card);
            Assert.IsFalse(g.CardManager.ResolveDeath(card, CardManager.DeathCause.Sacrifice),
                "能力造成的牺牲被永恒阻止");
            Assert.AreEqual(CardZone.AttachedZone, card.CurrentZone);
            Assert.AreEqual(0, deaths.Count, "被永恒阻止时没有死亡事件");

            var second = PlaceUniqueCard(g, template, 1);
            Assert.AreEqual(CardZone.Graveyard, second.CurrentZone);
            Assert.AreEqual(CardZone.AttachedZone, card.CurrentZone);
            Assert.IsTrue(deaths.SequenceEqual(new[] { second }), "规则性牺牲只广播一次死亡");
        }

        [Scenario("SCN-LC-UNIQUE-REVEAL")]
        public void TestLC_真实独有角色暗藏时共存且翻正后收敛()
        {
            foreach (var (id, identity, _) in UniqueCards)
            {
                var template = Load(id);
                if (template.CategoryFlag != CardCategory.Character) continue;
                var g = JzWmFixture.Game();
                g.TurnManager.SetRandomSource(new FixedRng(0));
                var first = PlaceUniqueCard(g, template, 1);
                if (id == "LC004") first.SuppressKeyword("领袖", true);
                var covert = g.CardManager.CreateCardInstance(template, 1);
                covert.SetCovert(true);
                g.ZoneManager.MoveToArea(covert, JzWmFixture.Area(g), 1);
                Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone, id);
                Assert.AreEqual(first, UniqueRule.SameIdentityOnField(g.CardManager, 1, identity).Single(), id);

                g.CardManager.RevealCard(covert);
                Assert.AreEqual(CardZone.Graveyard, covert.CurrentZone, id);
                Assert.AreEqual(first, UniqueRule.SameIdentityOnField(g.CardManager, 1, identity).Single(), id);
            }
        }

        private sealed class FixedRng : Script.Game.IRandomSource
        {
            private readonly int index;
            public FixedRng(int n) { index = n; }
            public int Next(int max) => max <= 0 ? 0 : Math.Min(index, max - 1);
            public int Next(int min, int max) => min + Next(max - min);
            public void Shuffle<T>(System.Collections.Generic.IList<T> list) { }
        }

        public void TestLC_三十张真实卡全部覆盖单元必须接入()
        {
            var index = AbilityIndex;
            var scope = RuleManagementStore.LoadManagedScope(out _);
            var promises = RuleManagementStore.LoadExpectations(out _);
            var bindings = ScenarioBindingExporter.Export().Bindings;
            for (int i = 1; i <= 30; i++)
            {
                string id = "LC" + i.ToString("000");
                Assert.IsTrue(scope.Cards.Any(x => x.CardUid == id && x.IsManaged), id + "整卡受管");
                foreach (var n in index.NodesOf(id).Where(RuleManagementValidator.IsCoverageUnit))
                {
                    var result = RuleManagementValidator.EvaluateAdmission(n, index.NodesOf(id), promises, scope, bindings);
                    Assert.AreEqual(0, result.Errors.Count, result.NodeId + ":" + string.Join(";", result.Errors));
                }
            }
            for (int i = 1; i <= 6; i++)
            {
                string id = "MSLC" + i.ToString("00");
                Assert.IsTrue(scope.Cards.Any(x => x.CardUid == id && x.IsManaged), id + "秘社整卡受管");
                foreach (var n in index.NodesOf(id).Where(RuleManagementValidator.IsCoverageUnit))
                {
                    var result = RuleManagementValidator.EvaluateAdmission(n, index.NodesOf(id), promises, scope, bindings);
                    Assert.AreEqual(0, result.Errors.Count, result.NodeId + ":" + string.Join(";", result.Errors));
                }
            }
        }

        public void TestLC接入_秘社真实路径必须可通过格式与存在性校验()
        {
            var all = RuleManagementStore.LoadExpectations(out _);
            var doc = new ExpectationDocument { SchemaVersion = 1, Expectations = all.Expectations.Where(x => x.CardUid.StartsWith("MSLC", StringComparison.Ordinal)).ToList() };
            var index = AbilityIndex;
            Assert.IsTrue(index.AbilityKeysOf("MSLC01").Contains("Option"), "秘社无EffectId的选项键也属于真实覆盖单元");
            Assert.AreEqual(0, RuleManagementValidator.ValidateExpectations(doc).Count, "真实秘社路径格式应支持，未提供索引只验格式");
            Assert.AreEqual(0, RuleManagementValidator.ValidateExpectations(doc, index).Count, "真实导出节点存在且归属一致");
        }

        public void TestLC接入_不存在的秘社路径和跨能力归属仍应拒绝()
        {
            var doc = RuleManagementStore.LoadExpectations(out _);
            var row = doc.Expectations.First(x => x.CardUid == "MSLC01" && x.EffectId == "MSLC01_1_PredictOne");
            doc.Expectations = new System.Collections.Generic.List<CardExpectationRecord> { row };
            var index = AbilityIndex;
            row.NodePath = "Options/999/Effects/MSLC01_1_PredictOne";
            Assert.IsTrue(RuleManagementValidator.ValidateExpectations(doc, index).Any(x => x.Field == "nodePath"), "不存在的选项不能靠新前缀放行");
            row.NodePath = "Options/1/Effects/MSLC01_2_SearchRiotGolem";
            Assert.IsTrue(RuleManagementValidator.ValidateExpectations(doc, index).Any(x => x.Field == "nodePath"), "真实路径仍不得跨能力归属");
            row.CardUid = "LC001";
            Assert.IsTrue(RuleManagementValidator.ValidateExpectations(doc).Any(x => x.Field == "nodePath"), "玩家卡不接受秘社专有根路径");
        }

        [Scenario("SCN-LC-ADMISSION-KEYWORD-QUERY")]
        [Scenario("SCN-LC002-ADMISSION-9FF875B7AA") ]
        [Scenario("SCN-LC003-ADMISSION-9FF875B7AA") ]
        [Scenario("SCN-LC004-ADMISSION-9FF875B7AA") ]
        [Scenario("SCN-LC007-ADMISSION-9FF875B7AA") ]
        [Scenario("SCN-LC014-ADMISSION-9FF875B7AA") ]
        [Scenario("SCN-LC015-ADMISSION-9FF875B7AA") ]
        [Scenario("SCN-LC017-ADMISSION-9FF875B7AA") ]
        public void TestLC_真实关键词逐项查询及压制恢复()
        {
            string[] expected = { "LC002:隐匿", "LC003:撤回", "LC004:领袖,混乱", "LC007:灵体",
                "LC014:灵体,屏障", "LC015:屏障", "LC017:屏障", "LC019:公开", "LC021:公开", "LC022:公开" };
            var g = BtFixture.Game();
            foreach (string row in expected)
            {
                var pieces = row.Split(':'); var c = g.CardManager.CreateCardInstance(Load(pieces[0]), 1);
                foreach (string keyword in pieces[1].Split(','))
                {
                    Assert.IsTrue(c.HasActiveKeyword(keyword), row);
                    c.SuppressKeyword(keyword, true); Assert.IsFalse(c.HasActiveKeyword(keyword), row + "压制");
                    c.SuppressKeyword(keyword, false); Assert.IsTrue(c.HasActiveKeyword(keyword), row + "恢复");
                }
            }
        }

        [Scenario("SCN-LC-ADMISSION-PUBLIC-DEPLOY")]
        [Scenario("SCN-LC019-ADMISSION-C416FF9E23") ]
        [Scenario("SCN-LC021-ADMISSION-C416FF9E23") ]
        [Scenario("SCN-LC022-ADMISSION-C416FF9E23") ]
        public void TestLC_三张公开真实派遣被拒且不消耗费用()
        {
            foreach (string id in new[] { "LC019", "LC021", "LC022" })
            {
                var g = BtFixture.Game(); var c = Hand(g, id); int mana = g.PlayerManager.GetAvailableMana(1);
                Assert.IsFalse(g.PlayerActionService.DeployCovert(1, c.UID, JzWmFixture.Area(g)), id + "公开不可派遣");
                Assert.AreEqual(CardZone.Hand, c.CurrentZone, "仍在手牌");
                Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1), "不扣费");
                var ordinary = Hand(g, "LC012");
                Assert.IsTrue(g.PlayerActionService.DeployCovert(1, ordinary.UID, JzWmFixture.Area(g)), "拒绝公开未消耗派遣次数，不误拦普通角色");
            }
        }

        [Scenario("SCN-LC-ADMISSION-GUARD-TRAUMA-ATTR")]
        [Scenario("SCN-LC007-ADMISSION-8CE7FA90FC") ]
        [Scenario("SCN-LC016-ADMISSION-8CE7FA90FC") ]
        [Scenario("SCN-LC021-ADMISSION-8CE7FA90FC") ]
        [Scenario("SCN-LC022-ADMISSION-8CE7FA90FC") ]
        [Scenario("SCN-LC030-ADMISSION-8CE7FA90FC") ]
        public void TestLC_真实护卫与创伤数值生效且离场撤销()
        {
            foreach (var row in new[] { "LC007:护卫:1", "LC021:护卫:1", "LC022:护卫:1", "LC030:护卫:2", "LC016:创伤:2" })
            {
                var bits = row.Split(':'); var g = BtFixture.Game(); var c = JzWmFixture.Field(g, Load(bits[0]));
                Assert.AreEqual(int.Parse(bits[2]), c.GetAttribute(bits[1]), row + "真实词条消费者");
                g.ZoneManager.MoveToHand(c, 1); Assert.AreEqual(0, c.GetAttribute(bits[1]), row + "离场撤销");
            }
        }

        [Scenario("SCN-LC007-ADMISSION-REAL-DIED-REFLECT")]
        [Scenario("SCN-LC007-ADMISSION-482BC57744") ]
        public void TestLC007_真实一防灵体受不可防止伤害死亡仍反弹创伤()
        {
            var g = BtFixture.Game(); var target = JzWmFixture.Field(g, JzWmFixture.Probe("lc7-reflect-target"), 2);
            var c = JzWmFixture.Field(g, Load("LC007"));
            g.CardManager.DealDamageToInstance(c, 1, false, true, true); JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, c.CurrentZone, "真实印刷防御1，不嫁接到高防探针");
            Assert.AreEqual(1, target.Trauma, "按该次伤害反弹1点创伤");
        }

        [Scenario("SCN-LC004-ADMISSION-COVERT-ENTRY")]
        [Scenario("SCN-LC004-ADMISSION-EDAA498097") ]
        public void TestLC004_真实手牌暗藏派遣到空地区仍存活且不触发混乱()
        {
            var g = BtFixture.Game(); var areas = g.AreaManager.GetOrderedAreaUids();
            var c = Hand(g, "LC004"); int hand = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            g.TurnManager.SetRandomSource(new FixedRng(1));
            Assert.IsTrue(g.PlayerActionService.DeployCovert(1, c.UID, areas[0]), "真实派遣成功");
            Assert.AreEqual(CardZone.AreaZone, c.CurrentZone, "暗藏派遣不判混乱（且混乱不再附带任何消灭）");
            Assert.AreEqual(areas[0], c.ZoneDetailId, "暗藏派遣应保留玩家选定的地区");
            Assert.IsTrue(c.IsCovert, "仍为暗藏者");
            Assert.AreEqual(hand - 1, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "只派遣本卡，没有弃牌");
            Assert.IsTrue(g.StackManager.IsEmpty, "暗藏派遣不触发正面进场强制触发");
        }

        [Scenario("SCN-LC004-ADMISSION-REAL-SELF-SACRIFICE")]
        public void TestLC004_真实正面打出仅有本卡可牺牲时会依法自死()
        {
            var g = BtFixture.Game();
            for (int i = 0; i < 3; i++) JzWmFixture.Asset(g, 1, CardColor.White, Enum.GetValues<MagicDomain>());
            for (int i = 0; i < g.AreaManager.GetOrderedAreaUids().Count; i++)
                JzWmFixture.Field(g, JzWmFixture.Probe("lc4-enemy-neighbour-" + i), 2, i);
            var c = Hand(g, "LC004"); g.TurnManager.SetRandomSource(new FixedRng(0));
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, c.UID, JzWmFixture.Area(g), null), "真实正面打出");
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, c.CurrentZone, "自己是唯一可牺牲角色，强制进场段会牺牲自己；不能把所有自死都判为BUG");
        }

        /// <summary>
        /// 【2026-11-22 用户口径】LC004「每位玩家各弃一张手牌，**然后**各牺牲…」：
        /// 弃牌段是『然后』的**前置条件**，任一玩家没能弃出牌 ⇒ 四个牺牲动作整段跳过。
        /// 旧实现里弃牌失败只打日志、不置 `_priorSegmentFailed` ⇒ 弃牌"恒成立"。
        /// ★负例：摘掉 `CollectDiscardPicks` 的 `MarkActionIneffective` ⇒ ①红。
        /// </summary>
        public void TestLC004_玩家无牌可弃则四个牺牲整段跳过()
        {
            // —— ① 玩家2 手牌为空（同步兜底路径）⇒ 弃牌段未完成 ⇒ 不牺牲 ——
            {
                var g = BtFixture.Game();
                for (int i = 0; i < 3; i++) JzWmFixture.Asset(g, 1, CardColor.White, Enum.GetValues<MagicDomain>());
                foreach (var h in g.ZoneManager.GetZoneCards(CardZone.Hand, 2).ToList())
                    g.ZoneManager.MoveToGraveyard(h, 2);
                Assert.AreEqual(0, g.ZoneManager.GetZoneCards(CardZone.Hand, 2).Count, "前置：玩家2 已无手牌");
                var c = Hand(g, "LC004");
                g.TurnManager.SetRandomSource(new FixedRng(0));
                Assert.IsTrue(g.PlayerActionService.PlayCard(1, c.UID, JzWmFixture.Area(g), null), "前置：真实打出");
                JzWmFixture.Settle(g);
                Assert.AreEqual(CardZone.AreaZone, c.CurrentZone,
                    "★玩家2 无牌可弃 ⇒ 弃牌段未完整执行 ⇒ 四个牺牲整段跳过（LC004 仍在场）");
            }

            // —— ② 正例对照：双方都有手牌 ⇒ 弃牌完成 ⇒ 牺牲段执行（唯一角色＝自己）——
            {
                var g = BtFixture.Game();
                for (int i = 0; i < 3; i++) JzWmFixture.Asset(g, 1, CardColor.White, Enum.GetValues<MagicDomain>());
                Assert.IsTrue(g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count > 0
                              && g.ZoneManager.GetZoneCards(CardZone.Hand, 2).Count > 0, "前置：双方都有手牌");
                var c = Hand(g, "LC004");
                g.TurnManager.SetRandomSource(new FixedRng(0));
                Assert.IsTrue(g.PlayerActionService.PlayCard(1, c.UID, JzWmFixture.Area(g), null), "前置：真实打出");
                JzWmFixture.Settle(g);
                Assert.AreEqual(CardZone.Graveyard, c.CurrentZone,
                    "★弃牌段完成 ⇒ 牺牲段照常执行（场上只有它一个角色 ⇒ 依法自死）");
            }
        }

        /// <summary>
        /// 【2026-11-22 用户口径】取消弃牌（联机网关路径）= 该玩家没有弃牌 ⇒ 『然后』段整段跳过。
        /// ★负例：摘掉 `DiscardViaGatewayAsync` 取消分支的 `MarkActionIneffective` ⇒ 本条红。
        /// </summary>
        public void TestLC004_取消弃牌则四个牺牲整段跳过()
        {
            var g = BtFixture.Game();
            for (int i = 0; i < 3; i++) JzWmFixture.Asset(g, 1, CardColor.White, Enum.GetValues<MagicDomain>());
            TestGateway.InstallAny(g, new AutoAnswerGateway { CancelAll = true });
            var c = Hand(g, "LC004");
            g.TurnManager.SetRandomSource(new FixedRng(0));
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, c.UID, JzWmFixture.Area(g), null), "前置：真实打出");
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AreaZone, c.CurrentZone,
                "★取消弃牌 ⇒ 弃牌段未完整执行 ⇒ 牺牲段整段跳过");
        }

        [Scenario("SCN-LC008-ADMISSION-ANGEL-REJECT")]
        public void TestLC008_真实打出拒绝天使独立反例()
        {
            var g = BtFixture.Game(); var target = JzWmFixture.Field(g, JzWmFixture.Probe("lc8-angel", "天使"), 2);
            var c = Hand(g, "LC008"); int mana = g.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(g.PlayerActionService.PlayCard(1, c.UID, null, target.UID), "天使也必须被权威入口拒绝");
            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1), "拒绝不扣费");
        }

        [Scenario("SCN-LC014-ADMISSION-NON-SAGE-REJECT")]
        public void TestLC014_真实先兆不得保护非圣贤角色()
        {
            var g = BtFixture.Game(); g.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.StartPrepare;
            var target = JzWmFixture.Field(g, JzWmFixture.Probe("lc14-plain")); var c = Hand(g, "LC014");
            int mana = g.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(g.EffectEngine.ActivateAbility(c, Effect(c, "LC014_3_4_OmenPreventDamage"), target), "候选过滤正确不代表真实发动过滤正确");
            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1), "非法发动不扣费");
        }

        [Scenario("SCN-LC008-ADMISSION-REAL-REJECT")]
        [Scenario("SCN-LC008-ADMISSION-FB4CC2E0A4") ]
        public void TestLC008_真实打出拒绝人类与天使且不扣费()
        {
            foreach (string sub in new[] { "人类", "天使" })
            {
                var g = BtFixture.Game(); var victim = JzWmFixture.Field(g, JzWmFixture.Probe("lc8-" + sub, sub), 2);
                var c = Hand(g, "LC008"); int mana = g.PlayerManager.GetAvailableMana(1);
                Assert.IsFalse(g.PlayerActionService.PlayCard(1, c.UID, null, victim.UID), "禁止消灭" + sub);
                Assert.AreEqual(CardZone.Hand, c.CurrentZone, "拒绝不离手");
                Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1), "拒绝不扣费");
            }
        }

        [Scenario("SCN-LC008-ADMISSION-REAL-SUCCESS")]
        [Scenario("SCN-LC008-ADMISSION-DDBE4EB50E") ]
        public void TestLC008_真实打出消灭非人类非天使()
        {
            var g = BtFixture.Game(); var target = JzWmFixture.Field(g, JzWmFixture.Probe("lc8-monster", "怪物"), 2);
            var c = Hand(g, "LC008");
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, c.UID, null, target.UID), "合法怪物能打出");
            JzWmFixture.Settle(g); Assert.AreEqual(CardZone.Graveyard, target.CurrentZone, "真实消灭");
            Assert.AreEqual(CardZone.Graveyard, c.CurrentZone, "事务清理");
        }

        [Scenario("SCN-LC008-ADMISSION-EXTRA-CAT1")]
        [Scenario("SCN-LC008-ADMISSION-A6A6297F80") ]
        public void TestLC008_真实额外费用请求应适用CAT1且挂起不支付()
        {
            var g = BtFixture.Game(); var monk = JzWmFixture.Field(g, JzWmFixture.Probe("lc8-monk", "僧侣"));
            var target = JzWmFixture.Field(g, JzWmFixture.Probe("lc8-victim", "怪物"), 2);
            var c = Hand(g, "LC008"); var gw = TestGateway.InstallAny(g, new PendingGateway());
            int mana = g.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(g.PlayerActionService.TryBeginExtraCostPlayOnline(1, c.UID, null, target.UID), "服务端接管");
            Assert.AreEqual(1, gw.PendingCount, "额外费用真正挂起");
            var q = gw.PendingRequestAt(0); Assert.IsTrue(q.OptionUids.Contains(monk.UID), "候选包含本方僧侣");
            var candidates = q.OptionUids.Select(uid => g.CardManager.GetInstance(uid)).ToList();
            Assert.AreEqual(PickPresentation.FieldMultiConfirm, CardPickChannel.Decide(candidates, 1, true), "呈现规则要求CAT1多选");
            Assert.AreEqual(CardZone.Hand, c.CurrentZone, "未确认不得离手");
            Assert.IsFalse(monk.IsTapped, "未确认不得横置"); Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1), "不预扣");
            gw.AnswerManyAt(0, monk.UID);
            Assert.IsTrue(monk.IsTapped, "确认后才付横置费用");
        }

        [Scenario("SCN-LC009-ADMISSION-ERRATA-PROMPT")]
        [Scenario("SCN-LC009-ADMISSION-3CA7B49DFC") ]
        public void TestLC009_真实死亡提示应为回场而非再次牺牲()
        {
            var g = BtFixture.Game(); var host = JzWmFixture.Field(g, JzWmFixture.Probe("lc9-host"));
            g.ZoneManager.ChangeController(host, 2);
            var cross = g.CardManager.CreateCardInstance(Load("LC009"), 1); g.ZoneManager.AttachAndRegister(cross, host);
            var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendNumberInput = true, SuspendEffectMode = true });
            g.CardManager.ResolveDeath(host, CardManager.DeathCause.Destroy); Tick(g);
            Assert.IsTrue(gw.PendingCount > 0, "宿主死亡仍有回场选择");
            var q = gw.PendingRequestAt(0);
            Assert.IsFalse((q.Prompt ?? "").Contains("牺牲"), "用户已修正卡文，不得提示牺牲已离场十字架");
            Assert.IsTrue((q.Prompt ?? "").Contains("移回") || (q.Prompt ?? "").Contains("回场"), "明确提示回场");
        }

        [Scenario("SCN-LC009-ADMISSION-HISTORICAL-CONTROLLER")]
        [Scenario("SCN-LC009-ADMISSION-D1EE5988CA") ]
        public void TestLC009_被夺控宿主死亡后回死亡前控制者场上()
        {
            var g = BtFixture.Game(); var host = JzWmFixture.Field(g, JzWmFixture.Probe("lc9-stolen"));
            g.ZoneManager.ChangeController(host, 2); string area = host.ZoneDetailId;
            var cross = g.CardManager.CreateCardInstance(Load("LC009"), 1); g.ZoneManager.AttachAndRegister(cross, host);
            var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendNumberInput = true, SuspendEffectMode = true });
            g.CardManager.ResolveDeath(host, CardManager.DeathCause.Destroy); Tick(g);
            Assert.IsTrue(gw.PendingCount > 0, "真实死亡产生选择");
            Assert.AreEqual(1, gw.PendingRequestAt(0).PlayerId, "回场询问附属的触发选择者");
            Assert.AreEqual(ChoiceRequest.Kind.SelectEffectMode, gw.PendingRequestAt(0).RequestKind);
            gw.AnswerModeAt(0, 0); Tick(g);
            Assert.AreEqual(CardZone.AreaZone, host.CurrentZone, "选择回场必须兑现");
            Assert.AreEqual(2, host.ControllerId, "回场保持死亡前控制者，对手场上");
            Assert.AreEqual(area, host.ZoneDetailId, "原地区"); Assert.IsTrue(host.IsTapped, "横置回场");
        }

        [Scenario("SCN-LC010-ADMISSION-LOST-TARGET-PREDICT")]
        [Scenario("SCN-LC010-ADMISSION-C948871172") ]
        public void TestLC010_真实入栈后目标丢失仍须预测一()
        {
            var g = BtFixture.Game(); var host = g.AreaManager.GetAreaInstance(JzWmFixture.Area(g));
            var church = g.CardManager.CreateCardInstance(Load("LC010"), 1); g.ZoneManager.AttachAndRegister(church, null, JzWmFixture.Area(g));
            var monk = JzWmFixture.Field(g, JzWmFixture.Probe("lc10-cost", "僧侣"));
            var target = JzWmFixture.Field(g, JzWmFixture.Probe("lc10-target")); target.AddCounter("创伤标志", 1);
            var e = Effect(church, "LC010_3_TapMonkRemoveTraumaPredict");
            Assert.IsTrue(g.EffectEngine.ActivateAbility(church, e, target, -1, null, null, null, null, new System.Collections.Generic.List<string> { monk.UID }), "真实发动");
            Assert.IsFalse(g.StackManager.IsEmpty, "确已入栈");
            g.ZoneManager.MoveToHand(target, 1);
            var gw = TestGateway.InstallAny(g, new PendingGateway()); ResolveTop(g);
            Assert.IsTrue(gw.Requests.Any(q => q.RequestKind == ChoiceRequest.Kind.Prediction), "目标丢失不能吞掉独立预测1");
        }

        [Scenario("SCN-LC013-ADMISSION-NO-AREA")]
        [Scenario("SCN-LC013-ADMISSION-210655A5FE") ]
        public void TestLC013_无合法黄昏地区也可无目标打出()
        {
            var g = BtFixture.Game();
            foreach (string area in g.AreaManager.GetOrderedAreaUids())
                Assert.IsFalse(g.AreaManager.GetAreaInstance(area).AreaTemplate.SubCategories.Contains("黄昏"), "前置无黄昏");
            var c = Hand(g, "LC013"); var gw = TestGateway.InstallAny(g, new PendingGateway());
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, c.UID, null, null), "没有可选地区不应拦打出");
            Assert.AreEqual(CardZone.Stack, c.CurrentZone, "事务入栈"); ResolveTop(g);
            Assert.IsTrue(gw.Requests.Any(q => q.RequestKind == ChoiceRequest.Kind.Prediction), "正常开始预测");
            Assert.AreEqual(CardZone.Stack, c.CurrentZone, "预测窗口开着不得提前入墓");
        }

        private static (GameInitializer G, CardInstance Omen, CardInstance Target) Shield()
        {
            var g = BtFixture.Game(); g.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.StartPrepare;
            var tpl = JzWmFixture.Probe("lc14-sage"); tpl.Organization = "圣贤";
            var target = JzWmFixture.Field(g, tpl); var c = Hand(g, "LC014");
            var e = Effect(c, "LC014_3_4_OmenPreventDamage");
            Assert.IsTrue(g.EffectEngine.ActivateAbility(c, e, target), "真实手牌先兆发动"); JzWmFixture.Settle(g);
            Assert.IsTrue(g.EffectEngine.HasDamageShield(target), "前置护盾生效"); return (g, c, target);
        }

        [Scenario("SCN-LC014-ADMISSION-VERSION")]
        [Scenario("SCN-LC014-ADMISSION-36E967E15C") ]
        public void TestLC014_目标变版后不得沿用旧防伤状态()
        {
            var (g, _, target) = Shield(); target.BumpVersion();
            Assert.IsFalse(g.EffectEngine.HasDamageShield(target), "版本已变不得残留旧护盾");
            g.CardManager.DealDamageToInstance(target, 1);
            Assert.AreEqual(1, target.Damage, "新身份普通伤害正常落地");
        }

        [Scenario("SCN-LC014-ADMISSION-TRAUMA")]
        [Scenario("SCN-LC014-ADMISSION-E5FECBC9E2") ]
        public void TestLC014_真实护盾防普通伤害但不防创伤()
        {
            var (g, _, target) = Shield(); g.CardManager.DealDamageToInstance(target, 2);
            Assert.AreEqual(0, target.Damage, "普通伤害被防止");
            g.CardManager.DealDamageToInstance(target, 1, isTrauma: true);
            Assert.AreEqual(1, target.Trauma, "创伤不是伤害，必须落地");
        }

        [Scenario("SCN-LC015-ADMISSION-ONE-FORCED-SCAN")]
        [Scenario("SCN-LC015-ADMISSION-531F799DB5") ]
        public void TestLC015_真实进场只收集一条强制非目标封印能力()
        {
            var g = BtFixture.Game();
            JzWmFixture.Asset(g, 1, CardColor.White, Enum.GetValues<MagicDomain>());
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            var lian = JzWmFixture.Field(g, Load("LC017")); var yue = JzWmFixture.Field(g, Load("LC016"));
            var c = Hand(g, "LC015"); var council = g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, c.UID, null, council.UID), "真实结附本方秘社");
            ResolveTop(g);
            var enter = c.PlayerTemplate.EffectDataList.Where(e => e.Timing == EffectTiming.EnterTrigger).ToList();
            Assert.AreEqual(1, enter.Count, "一段进场强制触发不能拆两条触发");
            Assert.IsTrue(enter[0].Forced, "强制");
            Assert.IsTrue(enter[0].Target == null || !enter[0].Target.NeedsSelection, "群体扫描不取目标");
            Tick(g);
            Assert.IsFalse(gw.Requests.Any(q => q.RequestKind == ChoiceRequest.Kind.SelectTarget || q.RequestKind == ChoiceRequest.Kind.NumberInput || q.RequestKind == ChoiceRequest.Kind.ForceChoice), "不询问是否封印或指定目标");
            Assert.IsTrue(c.SealedCards.Contains(lian) && c.SealedCards.Contains(yue), "直接扫描封印两名本方角色");
        }

        [Scenario("SCN-LC015-ADMISSION-NO-TARGET-OR-OPTIONAL")]
        [Scenario("SCN-LC015-LIVE-EXACT-NAMES")]
        public void TestLC015_真实进场应直接封印且不弹目标或可选窗()
        {
            var g = BtFixture.Game(); JzWmFixture.Asset(g, 1, CardColor.White, Enum.GetValues<MagicDomain>());
            var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendNumberInput = true });
            var lian = JzWmFixture.Field(g, Load("LC017")); var yue = JzWmFixture.Field(g, Load("LC016"));
            var suffix = JzWmFixture.Probe("lc-name-suffix");
            suffix.CardName = "江莲（别名）";
            var different = JzWmFixture.Field(g, suffix);
            var c = Hand(g, "LC015"); var council = g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, c.UID, null, council.UID), "真实打出");
            ResolveTop(g); Tick(g);
            Assert.IsFalse(gw.Requests.Any(q => q.RequestKind == ChoiceRequest.Kind.SelectTarget || q.RequestKind == ChoiceRequest.Kind.NumberInput || q.RequestKind == ChoiceRequest.Kind.ForceChoice), "强制群体扫描不得问目标或是否封印");
            Assert.IsTrue(c.SealedCards.Contains(lian) && c.SealedCards.Contains(yue), "两人都被真实封印");
            Assert.AreEqual(CardZone.AreaZone, different.CurrentZone, "含有江莲的不同卡名照常留场");
        }

        [Scenario("SCN-LC018-ADMISSION-COUNCIL-DECK-LIMIT")]
        public void TestLC018_真实构筑校验不得允许非帷幕守望秘社携带()
        {
            var filler = Load("JC125"); var restricted = Load("LC018");
            string Deck(bool withRestricted) => System.Text.Json.JsonSerializer.Serialize(new
            {
                deckName = "LC018限定回归",
                cards = withRestricted
                    ? new[] { new { templatePath = filler.ResourcePath, copies = 49 }, new { templatePath = restricted.ResourcePath, copies = 1 } }
                    : new[] { new { templatePath = filler.ResourcePath, copies = 50 } },
                councils = new[] { new { templatePath = "res://Cards/Data/CouncilCards/JC/MSJC009_mishe.tres", copies = 1 } }
            });
            var validator = new Script.Net.Godot.GameDeckValidator();
            Assert.IsTrue(validator.Validate(Deck(false), null, out _, out _, out _, out var reason), "前置合法50张无知路人卡组：" + reason);
            Assert.IsFalse(validator.Validate(Deck(true), null, out _, out _, out _, out _), "LC018明确帷幕守望秘社限定，不能因未做成EffectData就漏构筑消费者");
        }

        [Scenario("SCN-LC024-ADMISSION-PREDICTION-SUSPEND")]
        [Scenario("SCN-LC024-ADMISSION-36150A2EFC") ]
        public void TestLC024_真实进场预测窗口挂起期间不得抓牌()
        {
            var g = BtFixture.Game(); var gw = TestGateway.InstallAny(g, new PendingGateway());
            int hand = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            var c = JzWmFixture.Field(g, Load("LC024")); ResolveTop(g);
            Assert.IsTrue(gw.Requests.Any(q => q.RequestKind == ChoiceRequest.Kind.Prediction), "真实进场产生预测2窗口");
            Assert.IsTrue(gw.PendingCount > 0, "预测真正挂起");
            Assert.AreEqual(hand, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "未完成预测不得提前抓牌");
            gw.AnswerManyAt(0, gw.PendingRequestAt(0).OptionUids.ToArray()); Tick(g);
            Assert.AreEqual(hand + 1, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "确认后才抓1张");
            Assert.AreEqual(0, gw.PendingCount, "窗口清理");
        }

        [Scenario("SCN-LC006-ADMISSION-REAL-TRAUMA")]
        [Scenario("SCN-LC006-ADMISSION-8CC9FFA71B") ]
        public void TestLC006_真实瓦尔德受到创伤后抓两张()
        {
            var g = BtFixture.Game(); var c = JzWmFixture.Field(g, Load("LC006"));
            int hand = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            g.CardManager.DealDamageToInstance(c, 1, isTrauma: true); JzWmFixture.Settle(g);
            Assert.AreEqual(hand + 2, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "真实资源触发抓2，不能嫁接高防探针代替");
        }

        [Scenario("SCN-LC-GLOBAL-COMBAT-NO-TIMEOUT")]
        public void TestLC关联_战斗伤害分配不得设置在线超时()
        {
            Assert.AreEqual(NetworkInputGateway.NoTimeoutSeconds,
                NetworkInputGateway.TimeoutSecondsFor(ChoiceRequest.Kind.CombatStrength), "用户明确取消战斗分配伤害超时");
        }
    }
}
