using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cards.Effects.PlayerCards.BH;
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
    /// 【BH 第二批·T-IMPL-BH-B1】覆盖共享引擎扩展、历史工程修复与本批 6 张卡的全部正反行为用例：
    ///  · 智谋引擎模板与广播窗口去重（PlacementDedupTags.ZhiMou / KeywordEffects.ZhiMou / RuntimeTriggerTemplates / 横置不触发 / 异区与敌方获胜不触发）；
    ///  · C-S5 历史威名卡（JC018 / JC023 / LC002）：补齐无条件固有 `Continuous{Keyword="威名"}`，查询命中且战斗获胜仅单触发不双触；
    ///  · C-S6 换先手重算：`TurnManager.NextTurn()` 切换先手后立即重算双方 `PrereqKind.FirstPlayerMark`；
    ///  · DeckSearchFilter 顶层 `|` 跨字段 OR 与向后兼容；
    ///  · BH001 虚拟浪游者（固有智谋单触发＋进场生成网站指示物附属结附本地区）；
    ///  · BH002 天才玛格丽特（固有智谋＋快速行动3弃牌终止印刷费用<=所弃牌之堆叠卡牌；费用过高不终止；无手牌/无堆叠卡不可发动）；
    ///  · BH006 水晶球（限结附本方角色；进场抓1弃1；持续授予宿主智谋并在离场/解附后收回）；
    ///  · BH008 追踪高手（【先手】机动随 NextTurn 切换；敌方角色与暗藏者跨地区移动触发放锁定标志+获得［黑眼］至回合结束；本方移动与敌方进场不触发）；
    ///  · BH009 弦琴诗人（非资产拦建立资产；无威名顶4寻1余牌置墓不洗库；有本方威名顶4寻至多2余牌置墓；0匹配全4张置墓；联机多选非首个候选＋余牌置墓）；
    ///  · MSBQ04 天闻山庄（先手隐秘对抗展示牌+1且非先手/换先手后为0；行动2横置三子项分别检视目标玩家手牌/暗藏者/背面秘密计划，拒绝非秘密计划附属）。
    /// </summary>
    public class BhSecondBatchTests : TestRunner
    {
        private static GameInitializer NewGame(int areas = 2)
        {
            var g = new GameInitializer { DebugSeed = 20261206 };
            g.InitializeAll();
            g.StartMatch();
            g.PlayerActionService.SetupInitialAreas(areas);
            g.TurnManager.SetTriggerView(new EnterAllTriggerView());
            for (int pid = 1; pid <= 2; pid++)
            {
                for (int i = 0; i < 8; i++)
                {
                    var t = JzWmFixture.Probe($"bh2-asset-{pid}-{i}");
                    foreach (CardColor c in System.Enum.GetValues(typeof(CardColor)))
                        t.Colors.Add(c);
                    var inst = g.CardManager.CreateCardInstance(t, pid);
                    g.ZoneManager.MoveToAsset(inst, pid);
                }
            }
            g.TurnManager.FirstPlayerId = 1;
            g.PlayerManager.SetFirstPlayer(1);
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            g.TurnManager.PriorityPlayerId = 1;
            return g;
        }

        private static PlayerCardData LoadCard(string pack, string uid)
        {
            Cards.Effects.AllEffects.RegisterAll();
            Cards.Effects.PlayerCards.BH.BHEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>($"res://Cards/Data/PlayerCards/{pack}/{uid}.tres");
            Assert.IsNotNull(tmpl, $"应加载玩家卡资源：{pack}/{uid}");
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static CouncilCardData LoadCouncil(string pack, string uid)
        {
            var tmpl = ResourceLoader.Load<CouncilCardData>($"res://Cards/Data/CouncilCards/{pack}/{uid}.tres");
            Assert.IsNotNull(tmpl, $"应加载秘社卡资源：{pack}/{uid}");
            return tmpl;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            Assert.IsNotNull(tmpl, "卡模板不能为空");
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            Assert.IsTrue(false, $"缺少预期效果：{effectId}");
            return null;
        }

        private static CardInstance PutOnDeckTop(GameInitializer g, int pid, PlayerCardData tmpl)
        {
            var c = g.CardManager.CreateCardInstance(tmpl, pid);
            g.ZoneManager.MoveToDeckTop(c, pid, toTop: true);
            return c;
        }

        private static void ClearDeck(GameInitializer g, int pid)
        {
            foreach (var c in new List<CardInstance>(g.TurnManager.GetDeckOf(pid)))
                g.TurnManager.RemoveCardFromDeckOf(pid, c);
        }

        private static void ClearHand(GameInitializer g, int pid)
        {
            foreach (var c in new List<CardInstance>(g.CardManager.GetHandCardsByOwner(pid)))
                g.ZoneManager.MoveToGraveyard(c, pid);
        }

        private static PlayerCardData CharacterProbe(string uid, int cost = 1, int inv = 1, int str = 1, int def = 2,
            params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = uid,
                Cost = cost,
                Investigation = inv,
                Strength = str,
                Defense = def,
                CategoryFlag = CardCategory.Character,
                Colors = new Array<CardColor> { CardColor.Brown },
                _effectsInjected = true,
            };
            foreach (var s in subs) t.SubCategories.Add(s);
            return t;
        }

        private static PlayerCardData AttachmentProbe(string uid, int cost = 1, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = uid,
                Cost = cost,
                Defense = -1,
                CategoryFlag = CardCategory.Attachment,
                Colors = new Array<CardColor> { CardColor.Brown },
                _effectsInjected = true,
            };
            foreach (var s in subs) t.SubCategories.Add(s);
            t.TargetRules.Add(TargetRule.Make(TargetKind.Character));
            return t;
        }

        private static PlayerCardData SorceryProbe(string uid, int cost = 1)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = uid,
                Cost = cost,
                Defense = -1,
                CategoryFlag = CardCategory.Sorcery,
                Colors = new Array<CardColor> { CardColor.Brown },
                _effectsInjected = true,
            };
            t.SubCategories.Add("法术");
            t.EffectDataList.Add(new EffectData
            {
                EffectId = uid + "_Noop",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>(),
                Duration = "瞬时",
            });
            return t;
        }

        private static List<StackEffectInstance> CollectTriggers(
            GameInitializer g, GameEvent evt, TriggerContext ctx, params CardInstance[] listeners)
        {
            var bus = new GameEventBus();
            var found = new List<StackEffectInstance>();
            var registry = new TriggerRegistry(bus)
            {
                EffectEngineRef = g.EffectEngine,
                GetAllInstances = () => listeners.ToList(),
                RunTriggerPhase = list => found.AddRange(list),
            };
            bus.Emit(evt, ctx);
            return found;
        }

        private static int ShownBonus(GameInitializer g, CardInstance shown, int playerId)
            => (int)typeof(EffectEngine)
                .GetMethod("PersistentDuelBonus", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(g.EffectEngine, new object[] { shown, playerId, false, null });

        private static CardInstance PutCouncil(GameInitializer g, CouncilCardData tmpl, int pid)
        {
            g.ZoneManager.ClearCouncilZone(pid);
            var c = g.CardManager.CreateCardInstance(tmpl, pid);
            g.ZoneManager.MoveToCouncil(c, pid);
            return c;
        }

        // ==================== 1. 智谋引擎模板与广播去重 ====================

        public void TestZhiMou_单次调查获胜去重与横置不触发与再次获胜重置()
        {
            var g = NewGame();
            string a0 = JzWmFixture.Area(g, 0);
            string a1 = JzWmFixture.Area(g, 1);

            Assert.AreEqual("智谋", PlacementDedupTags.ZhiMou, "去重标签应为 智谋");
            Assert.IsTrue(KeywordEffects.RuntimeTriggerTemplates().ContainsKey("智谋"),
                "RuntimeTriggerTemplates 应登记 智谋");
            var tpl = KeywordEffects.ZhiMou();
            Assert.AreEqual(EffectTiming.OnInvestigationWon, tpl.Timing, "智谋时机应为 OnInvestigationWon");
            Assert.IsTrue(tpl.RequireSourceUntapped, "智谋必须要求未横置");
            Assert.IsFalse(tpl.Forced, "智谋应为非强制触发");
            Assert.AreEqual(PlacementDedupTags.ZhiMou, tpl.Actions[0].Args[2], "智谋去重标签应绑定 PlacementDedupTags.ZhiMou");

            var bh001Tmpl = LoadCard("BH", "BH001_xunilangyouzhe");
            var c1 = JzWmFixture.Field(g, bh001Tmpl, 1, 0);
            var c2 = JzWmFixture.Field(g, bh001Tmpl, 1, 0);
            var cOtherArea = JzWmFixture.Field(g, bh001Tmpl, 1, 1);
            g.EffectEngine.RegisterPersistent(c1);
            g.EffectEngine.RegisterPersistent(c2);
            g.EffectEngine.RegisterPersistent(cOtherArea);

            int before = g.AreaManager.GetPowerMark(a0, 1);
            g.TurnManager.EmitPoints.OnInvestigationWon(1, a0);
            JzWmFixture.Settle(g);
            Assert.AreEqual(before + 1, g.AreaManager.GetPowerMark(a0, 1),
                "同地区 2 张智谋在单次调查对抗获胜内只能放置 1 枚势力标志（去重）");
            Assert.AreEqual(0, g.AreaManager.GetPowerMark(a1, 1), "异区智谋角色不得在本地区触发");

            // 再次广播调查获胜：去重窗口刷新，可再放 1 枚
            g.TurnManager.EmitPoints.OnInvestigationWon(1, a0);
            JzWmFixture.Settle(g);
            Assert.AreEqual(before + 2, g.AreaManager.GetPowerMark(a0, 1),
                "新一次调查对抗获胜应刷新智谋去重窗口并再放置 1 枚");

            // 反例：横置不触发；敌方获胜不触发
            c1.SetTapped(true);
            c2.SetTapped(true);
            var tapped = CollectTriggers(g, GameEvent.OnInvestigationWon,
                new TriggerContext { TriggeringPlayerId = 1, TargetAreaId = a0 }, c1, c2);
            Assert.AreEqual(0, tapped.Count, "横置智谋角色不得触发");

            c1.SetTapped(false);
            var enemyWon = CollectTriggers(g, GameEvent.OnInvestigationWon,
                new TriggerContext { TriggeringPlayerId = 2, TargetAreaId = a0 }, c1);
            Assert.AreEqual(0, enemyWon.Count, "敌方赢得调查对抗时本方智谋不得触发");
        }

        // ==================== 2. C-S5 历史威名卡固有声明与防双触 ====================

        public void TestCS5_历史威名卡固有查询成立且战斗获胜仅单触发()
        {
            var g = NewGame();
            string a0 = JzWmFixture.Area(g, 0);
            var cards = new[]
            {
                ("JC", "JC018_morenchuanren", "JC018_B_WeiMing"),
                ("JC", "JC023_fanmierdun", "JC023_B_WeiMing"),
                ("LC", "LC002_chenganguohuangque", "LC002_1_WeiMing"),
            };

            foreach (var (pack, uid, expectedTriggerId) in cards)
            {
                var tmpl = LoadCard(pack, uid);
                Assert.IsTrue(tmpl.HasUnconditionalInherentKeyword("威名"),
                    $"{uid} 应声明无条件固有威名");

                var inst = JzWmFixture.Field(g, tmpl, 1, 0);
                g.EffectEngine.RegisterPersistent(inst);
                Assert.IsTrue(inst.HasActiveKeyword("威名"), $"{uid} 在场正面应具有威名");
                Assert.IsTrue(DeckSearchFilter.Matches("关键字:威名", inst), $"{uid} 应命中关键字:威名筛选");

                var won = CollectTriggers(g, GameEvent.OnCombatWon,
                    new TriggerContext { TriggeringPlayerId = 1, TargetAreaId = a0 }, inst);
                Assert.AreEqual(1, won.Count, $"{uid} 战斗获胜只应收集 1 条威名触发（防双触）");
                Assert.AreEqual(expectedTriggerId, won[0].EffectDataRef.EffectId,
                    $"{uid} 应由既有触发本体承载");

                g.ZoneManager.MoveToGraveyard(inst, 1);
            }
        }

        // ==================== 3. DeckSearchFilter 顶层 | 跨字段 OR ====================

        public void TestDeckSearchFilter_顶层竖线跨字段OR与向后兼容()
        {
            var g = NewGame();
            var ch = g.CardManager.CreateCardInstance(CharacterProbe("dsf-char", cost: 2), 1);
            var equip = g.CardManager.CreateCardInstance(AttachmentProbe("dsf-equip", cost: 1, "装备"), 1);
            var stateAtt = g.CardManager.CreateCardInstance(AttachmentProbe("dsf-state", cost: 1, "状态"), 1);
            var spell = g.CardManager.CreateCardInstance(SorceryProbe("dsf-spell", cost: 1), 1);

            const string filter = "类别:角色|子类别:装备";
            Assert.IsTrue(DeckSearchFilter.Matches(filter, ch), "角色牌应命中 类别:角色|子类别:装备");
            Assert.IsTrue(DeckSearchFilter.Matches(filter, equip), "装备附属应命中 类别:角色|子类别:装备");
            Assert.IsFalse(DeckSearchFilter.Matches(filter, stateAtt), "非装备附属不应命中");
            Assert.IsFalse(DeckSearchFilter.Matches(filter, spell), "事务牌不应命中");

            // 优先级：; (AND) 高于 | (OR)
            const string compound = "类别:角色;费用<=1|子类别:装备;费用<=1";
            Assert.IsFalse(DeckSearchFilter.Matches(compound, ch), "2费角色不应命中 类别:角色;费用<=1");
            Assert.IsTrue(DeckSearchFilter.Matches(compound, equip), "1费装备应命中第二分支");

            // 纯 | 空分支必须 fail-closed
            Assert.IsFalse(DeckSearchFilter.Matches("|", ch), "纯竖线空筛选必须 fail-closed");

            // 向后兼容：无 | 时行为不变
            Assert.IsTrue(DeckSearchFilter.Matches("类别:角色;费用<=2", ch), "原有 AND 语法应保持兼容");
        }

        // ==================== 4. BH001 虚拟浪游者 ====================

        [Scenario("SCN-BH001-WEBSITE-ENTRY-AND-SINGLE-WIT")]
        public void TestBH001_固有智谋单触发且进场在本地区生成网站指示物附属()
        {
            var g = NewGame();
            string a0 = JzWmFixture.Area(g, 0);
            var tmpl = LoadCard("BH", "BH001_xunilangyouzhe");
            Assert.IsTrue(tmpl.HasUnconditionalInherentKeyword("智谋"), "BH001 应有无条件固有智谋");

            var bh001 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(bh001, 1);

            Assert.IsTrue(g.TurnManager.PlayCard(1, bh001.UID, targetUid: a0), "打出 BH001 应成功");
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.AreaZone, bh001.CurrentZone, "BH001 应在争夺区");
            Assert.IsTrue(bh001.HasActiveKeyword("智谋"), "BH001 在场应具有智谋");

            var websites = g.ZoneManager.GetZoneCards(CardZone.AttachedZone, 1)
                .Where(c => c != null && c.PlayerTemplate?.UID == BH001_xunilangyouzhe_Effects.WebsiteTokenUid)
                .ToList();
            Assert.AreEqual(1, websites.Count, "进场触发应生成 1 个网站指示物附属");
            Assert.AreEqual(a0, websites[0].ZoneDetailId, "网站应结附于 BH001 所在地区");
            Assert.IsNull(websites[0].AttachedTo, "地区附属不应绑定角色宿主");

            var won = CollectTriggers(g, GameEvent.OnInvestigationWon,
                new TriggerContext { TriggeringPlayerId = 1, TargetAreaId = a0 }, bh001);
            Assert.AreEqual(1, won.Count, "BH001 调查获胜仅应收集 1 条智谋触发（防双触）");
            Assert.AreEqual("BH001_1b_ZhiMou", won[0].EffectDataRef.EffectId);
            int marks = g.AreaManager.GetPowerMark(a0, 1);
            g.TurnManager.EmitPoints.OnInvestigationWon(1, a0);
            JzWmFixture.Settle(g);
            Assert.AreEqual(marks + 1, g.AreaManager.GetPowerMark(a0, 1));
        }

        // ==================== 5. BH002 天才玛格丽特 ====================

        [Scenario("SCN-BH002-COUNTER-PRINTED-COST")]
        public void TestBH002_快速行动弃牌按印刷费用终止堆叠卡牌_正反边界()
        {
            var g = NewGame();
            var tmpl = LoadCard("BH", "BH002_tiancaimagelite");
            Assert.IsTrue(tmpl.HasUnconditionalInherentKeyword("智谋"), "BH002 应有无条件固有智谋");
            var quick = FindEffect(tmpl, "BH002_2_QuickDiscardCounterByCost");
            Assert.AreEqual("快速", quick.ActivateWindow, "应为快速行动");
            Assert.AreEqual(3, quick.Cost, "费用应为 3");

            var bh002 = JzWmFixture.Field(g, tmpl, 1, 0);
            string area = JzWmFixture.Area(g, 0);
            Assert.IsTrue(bh002.HasActiveKeyword("智谋"));
            int marks = g.AreaManager.GetPowerMark(area, 1);
            g.TurnManager.EmitPoints.OnInvestigationWon(1, area);
            JzWmFixture.Settle(g);
            Assert.AreEqual(marks + 1, g.AreaManager.GetPowerMark(area, 1));
            int mana = g.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(g.EffectEngine.ActivateAbility(bh002, quick, null), "堆叠中没有卡牌时不可发动");
            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1));

            // 反例 1：无手牌时不可发动（弃一张牌是发动代价）
            ClearHand(g, 1);
            var spell = BtFixture.Hand(g, "WM053_xueshujiaoliuhuiyi", 2);
            g.PlayerManager.GrantTemporaryMana(2, 2);
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
            g.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(g.TurnManager.PlayCard(2, spell.UID), g.TurnManager.LastPlayDenyReason);
            g.TurnManager.PriorityPlayerId = 1;
            Assert.IsFalse(g.EffectEngine.ActivateAbility(bh002, quick, spell),
                "手牌为空无法支付弃牌代价，必须拒绝发动");
            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(spell.UID, g.StackManager.Top?.SourceCardUid);
            JzWmFixture.Settle(g);

            // 正例：两张星野的决意均印刷 2 费，恰等于时应终止。
            var discard2 = BtFixture.Hand(g, "BH013_xingyedejueyi");
            var attachment = BtFixture.Hand(g, "BH013_xingyedejueyi", 2);
            var host = JzWmFixture.Field(g, CharacterProbe("bh002-host"), 2, 0);
            g.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(g.TurnManager.PlayCard(2, attachment.UID, targetCardUid: host.UID), g.TurnManager.LastPlayDenyReason);
            g.TurnManager.PriorityPlayerId = 1;
            TestGateway.Install(g, new AutoAnswerGateway { DeclineTriggerOrder = true });
            Assert.IsTrue(g.EffectEngine.ActivateAbility(bh002, quick, attachment, -1, null, null, null, null,
                new List<string> { discard2.UID }), "支付 3 费并弃 2 费手牌发动应成功");
            Assert.AreEqual(mana - 3, g.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(CardZone.Graveyard, discard2.CurrentZone, "弃牌代价应在入栈前立刻进入墓地");
            Assert.AreEqual(attachment.UID, g.StackManager.Top?.TargetCardUid);

            JzWmFixture.Invoke(g, "ResolveStackTop");
            Assert.AreEqual(CardZone.Graveyard, attachment.CurrentZone, "2 = 2：目标牌应被终止并置入拥有者墓地");
            Assert.IsNull(attachment.AttachedTo);
            Assert.AreEqual(0, g.StackManager.Entries.Count, "被终止的卡牌条目应从堆叠摘除");

            // 反例 2：弃置 1 费手牌，目标为 4 费牌（4 > 1）→ 发动可入栈但结算不终止
            var discard1 = BtFixture.Hand(g, "BH007_quanjishou");
            var char4 = BtFixture.Hand(g, "BH011_kuimilingnengzhe", 2);
            g.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(g.TurnManager.PlayCard(2, char4.UID, targetUid: area), g.TurnManager.LastPlayDenyReason);
            g.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(g.EffectEngine.ActivateAbility(bh002, quick, char4, -1, null, null, null, null,
                new List<string> { discard1.UID }), "发动本身可指定任意堆叠中卡牌");
            Assert.AreEqual(CardZone.Graveyard, discard1.CurrentZone, "弃 1 费手牌代价已付");

            JzWmFixture.Invoke(g, "ResolveStackTop");
            Assert.AreEqual(CardZone.Stack, char4.CurrentZone, "4 > 1：目标卡牌不应被终止，仍留在堆叠");
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AreaZone, char4.CurrentZone, "未被终止的 4 费角色应正常结算进场");
            Assert.IsFalse(g.TurnManager.IsAtomicLocked);
        }

        // ==================== 6. BH006 水晶球 ====================

        [Scenario("SCN-BH006-PLAY-ATTACH-DRAW-DISCARD-AND-WIT")]
        public void TestBH006_结附本方角色_进场抓1弃1_授予宿主智谋且解附收回()
        {
            var g = NewGame();
            string a0 = JzWmFixture.Area(g, 0);
            var tmpl = LoadCard("BH", "BH006_shuijingqiu");

            var ally = JzWmFixture.Field(g, CharacterProbe("bh006-ally", cost: 2), 1, 0);
            var enemy = JzWmFixture.Field(g, CharacterProbe("bh006-enemy", cost: 2), 2, 0);
            var bh006 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(bh006, 1);

            // 反例：不能结附于敌方角色
            Assert.IsFalse(g.TurnManager.PlayCard(1, bh006.UID, targetCardUid: enemy.UID),
                "水晶球仅可结附于目标本方角色，必须拒绝敌方角色");

            ClearHand(g, 1);
            g.ZoneManager.MoveToHand(bh006, 1);
            var keepInHand = g.CardManager.CreateCardInstance(CharacterProbe("bh006-keep", cost: 1), 1);
            g.ZoneManager.MoveToHand(keepInHand, 1);
            var topDraw = PutOnDeckTop(g, 1, CharacterProbe("bh006-drawn", cost: 1));

            // 正例：结附本方角色 → 进场触发抓 1 弃 1，宿主获得智谋
            Assert.IsTrue(g.TurnManager.PlayCard(1, bh006.UID, targetCardUid: ally.UID),
                "水晶球结附本方角色应成功");
            JzWmFixture.Settle(g);

            Assert.AreEqual(ally, bh006.AttachedTo, "水晶球应结附于本方宿主");
            Assert.AreEqual(1, g.CardManager.GetHandCardsByOwner(1).Count, "进场抓1弃1后手牌净变化为 0（保持 1 张）");
            Assert.IsTrue(keepInHand.CurrentZone == CardZone.Graveyard || topDraw.CurrentZone == CardZone.Graveyard,
                "应已弃置 1 张手牌进入墓地");
            Assert.IsTrue(ally.HasActiveKeyword("智谋"), "受水晶球结附的角色应获得智谋");

            int before = g.AreaManager.GetPowerMark(a0, 1);
            g.TurnManager.EmitPoints.OnInvestigationWon(1, a0);
            JzWmFixture.Settle(g);
            Assert.AreEqual(before + 1, g.AreaManager.GetPowerMark(a0, 1),
                "运行期授予的智谋应在调查对抗获胜时放置 1 枚本方势力标志");

            // 水晶球离场后，宿主失去智谋
            g.ZoneManager.MoveToGraveyard(bh006, 1);
            Assert.IsFalse(ally.HasActiveKeyword("智谋"), "水晶球离场后宿主应失去智谋");
            var afterLeave = CollectTriggers(g, GameEvent.OnInvestigationWon,
                new TriggerContext { TriggeringPlayerId = 1, TargetAreaId = a0 }, ally);
            Assert.AreEqual(0, afterLeave.Count, "失去智谋后调查获胜不再收集智谋触发");
        }

        // ==================== 7. BH008 追踪高手 + C-S6 换先手重算 ====================

        [Scenario("SCN-BH008-MANEUVER-SEAT-ACTUAL-MOVE")]
        public void TestBH008_实际机动由当前先手一方选择地区并移动()
        {
            foreach (int firstSeat in new[] { 1, 2 })
            {
                var game = NewGame();
                string original = JzWmFixture.Area(game, 0);
                string destination = JzWmFixture.Area(game, 1);
                var template = LoadCard("BH", "BH008_zhuizonggaoshou");
                var first = JzWmFixture.Field(game, template, firstSeat);
                var second = JzWmFixture.Field(game, template, firstSeat == 1 ? 2 : 1);
                if (firstSeat == 2) game.TurnManager.NextTurn();
                Assert.AreEqual(firstSeat, game.TurnManager.FirstPlayerId);
                var gate = TestGateway.InstallAny(game, new PendingGateway());
                game.TurnManager.EnterPhase(TurnManager.TurnPhase.PreCombat);
                var move = gate.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, move?.RequestKind);
                Assert.AreEqual(firstSeat, move.PlayerId);
                Assert.AreEqual(first.UID, move.SourceUid);
                gate.AnswerAt(0, destination);
                JzWmFixture.Settle(game);
                Assert.AreEqual(destination, first.ZoneDetailId);
                Assert.AreEqual(original, second.ZoneDetailId);
                Assert.AreEqual(1, gate.CountOf(ChoiceRequest.Kind.SelectTarget));
            }
        }

        [Scenario("SCN-BH008-FIRST-PLAYER-MANEUVER-AND-ENEMY-MOVES")]
        public void TestBH008_先手机动随NextTurn切换_敌方角色与暗藏者移动触发锁定与黑眼()
        {
            var g = NewGame();
            string a0 = JzWmFixture.Area(g, 0);
            string a1 = JzWmFixture.Area(g, 1);
            var tmpl = LoadCard("BH", "BH008_zhuizonggaoshou");
            Assert.IsFalse(tmpl.HasUnconditionalInherentKeyword("机动"),
                "【先手】机动带前提，不得视为无条件固有关键字");

            var p1Tracker = JzWmFixture.Field(g, tmpl, 1, 0);
            var p2Tracker = JzWmFixture.Field(g, tmpl, 2, 1);
            g.EffectEngine.RegisterPersistent(p1Tracker);
            g.EffectEngine.RegisterPersistent(p2Tracker);
            g.EffectEngine.ReevaluatePrereqs(1);
            g.EffectEngine.ReevaluatePrereqs(2);

            // 回合 1（P1 先手）：P1 有机动、P2 无机动
            Assert.IsTrue(p1Tracker.HasActiveKeyword("机动"), "P1 先手时追踪高手应具有机动");
            Assert.IsFalse(p2Tracker.HasActiveKeyword("机动"), "P2 后手时追踪高手不应具有机动");

            // C-S6：NextTurn 换先手（P2 变先手）→ 双方立即重算
            g.TurnManager.NextTurn();
            Assert.AreEqual(2, g.TurnManager.FirstPlayerId, "NextTurn 后应切换为 P2 先手");
            Assert.IsFalse(p1Tracker.HasActiveKeyword("机动"), "C-S6：换先手后 P1 追踪高手应立即失去机动");
            Assert.IsTrue(p2Tracker.HasActiveKeyword("机动"), "C-S6：换先手后 P2 追踪高手应立即获得机动");

            // 切回 ActionFirst 测试敌方移动触发
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            g.TurnManager.PriorityPlayerId = 1;

            // 反例 1：敌方角色从手牌进场不算“移动”，不得触发 BH008
            int invBefore = p1Tracker.CurrentInvestigation;
            var enemyChar = g.CardManager.CreateCardInstance(CharacterProbe("bh008-enemy-char", cost: 1), 2);
            g.ZoneManager.MoveToHand(enemyChar, 2);
            g.ZoneManager.MoveToArea(enemyChar, a0, 2);
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, enemyChar.Counters.TryGetValue("锁定标志", out var lc0) ? lc0 : 0,
                "敌方从手牌进场不算移动，不应放锁定标志");
            Assert.AreEqual(invBefore, p1Tracker.CurrentInvestigation, "进场不应给追踪高手加黑眼");

            // 反例 2：本方角色移动不触发本方 BH008（但会触发 P2 的追踪高手，这里先撤掉 p2Tracker 隔离验证）
            g.ZoneManager.MoveToGraveyard(p2Tracker, 2);
            var allyMover = JzWmFixture.Field(g, CharacterProbe("bh008-ally-mover"), 1, 0);
            Assert.IsTrue(g.CardManager.MoveCardToArea(allyMover, a1), "本方角色移动至另一地区");
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, allyMover.Counters.TryGetValue("锁定标志", out var lcAlly) ? lcAlly : 0,
                "本方角色移动不得触发本方追踪高手");
            Assert.AreEqual(invBefore, p1Tracker.CurrentInvestigation, "本方移动不应加黑眼");

            // 正例 1：敌方正面角色跨地区移动 → 放 1 个锁定标志 + 追踪高手获得［黑眼］至回合结束
            Assert.IsTrue(g.CardManager.MoveCardToArea(enemyChar, a1), "敌方正面角色从地区 0 移动到地区 1");
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, enemyChar.Counters.TryGetValue("锁定标志", out var lc1) ? lc1 : 0,
                "敌方正面角色移动后应被放置 1 个锁定标志");
            Assert.AreEqual(invBefore + 1, p1Tracker.CurrentInvestigation, "追踪高手应获得 1 个［黑眼］（+1 调查）");
            Assert.IsTrue(p1Tracker.HasIcon("黑眼"), "追踪高手应带有［黑眼］图标");

            // 正例 2：敌方暗藏者跨地区移动 → 同样放锁定标志 + 再获 1 个［黑眼］
            var enemyCovert = g.CardManager.CreateCardInstance(CharacterProbe("bh008-enemy-covert"), 2);
            enemyCovert.SetCovert(true);
            g.ZoneManager.MoveToArea(enemyCovert, a1, 2);
            JzWmFixture.Settle(g);
            Assert.IsTrue(g.CardManager.MoveCardToArea(enemyCovert, a0), "敌方暗藏者从地区 1 移动到地区 0");
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, enemyCovert.Counters.TryGetValue("锁定标志", out var lc2) ? lc2 : 0,
                "敌方暗藏者移动后同样应被放置 1 个锁定标志");
            Assert.AreEqual(invBefore + 2, p1Tracker.CurrentInvestigation, "追踪高手应再获得 1 个［黑眼］");

            // 回合结束后临时［黑眼］还原
            g.EffectEngine.ExpireTurnEndEffects(g.EffectEngine.CurrentTurn);
            Assert.AreEqual(invBefore, p1Tracker.CurrentInvestigation, "回合结束后［黑眼］加成应还原");
        }

        // ==================== 8. BH009 弦琴诗人 ====================

        [Scenario("SCN-BH009-REAL-ASSET-DENIAL-AND-TOP-FOUR")]
        public void TestBH009_非资产与顶4检索余牌置墓_无威名寻1_有威名寻至多2_空匹配全置墓()
        {
            var g = NewGame();
            string a0 = JzWmFixture.Area(g, 0);
            var tmpl = LoadCard("BH", "BH009_xianqinshiren");
            Assert.IsTrue(tmpl.HasUnconditionalInherentKeyword("非资产"), "BH009 应具非资产词条");

            // ① 非资产拦建立资产
            var nonAssetCheck = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(nonAssetCheck, 1);
            Assert.IsFalse(g.TurnManager.EstablishAsset(1, nonAssetCheck.UID),
                "非资产角色不可用于建立资产基础行动");

            // ② 无本方威名角色：顶 4 张中找 1 张角色或装备，余 3 张置墓，牌库底第 5 张顺序不变（不洗库）
            ClearDeck(g, 1);
            ClearHand(g, 1);
            var deckBottom = PutOnDeckTop(g, 1, SorceryProbe("bh009-bottom"));
            var top4 = PutOnDeckTop(g, 1, SorceryProbe("bh009-top4-spell"));
            var top3 = PutOnDeckTop(g, 1, AttachmentProbe("bh009-top3-equip", 1, "装备"));
            var top2 = PutOnDeckTop(g, 1, CharacterProbe("bh009-top2-char"));
            var top1 = PutOnDeckTop(g, 1, AttachmentProbe("bh009-top1-state", 1, "状态"));

            var bh009A = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(bh009A, 1);
            Assert.IsTrue(g.TurnManager.PlayCard(1, bh009A.UID, targetUid: a0), "打出 BH009（无威名）应成功");
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.Hand, top2.CurrentZone, "无威名时应从顶4中取 1 张匹配牌置入手牌");
            Assert.AreEqual(CardZone.Graveyard, top1.CurrentZone, "未选中的非装备附属应置墓");
            Assert.AreEqual(CardZone.Graveyard, top3.CurrentZone, "未选中的其余装备应置墓");
            Assert.AreEqual(CardZone.Graveyard, top4.CurrentZone, "未选中的事务牌应置墓");
            Assert.AreEqual(1, g.TurnManager.GetDeckOf(1).Count, "牌库应仅剩第 5 张牌");
            Assert.AreEqual(deckBottom, g.TurnManager.GetDeckOf(1)[0], "余牌置墓不得洗整库，第 5 张牌应原位保留");

            // ③ 敌方威名在同区、本方威名在异区均不算“本地区有本方威名角色”；本地区放本方 C-S5 JC018 后成立 → 寻至多 2 张
            var enemyWm = JzWmFixture.Field(g, LoadCard("BH", "BH007_quanjishou"), 2, 0);
            var otherAreaAllyWm = JzWmFixture.Field(g, LoadCard("JC", "JC018_morenchuanren"), 1, 1);
            g.EffectEngine.RegisterPersistent(enemyWm);
            g.EffectEngine.RegisterPersistent(otherAreaAllyWm);
            Assert.IsFalse(g.EffectEngine.EvaluateCondition("本地区有本方威名角色", bh009A, null, null, -1, a0),
                "敌方同区威名与本方异区威名均不得使条件成立");

            var localAllyWm = JzWmFixture.Field(g, LoadCard("JC", "JC018_morenchuanren"), 1, 0);
            g.EffectEngine.RegisterPersistent(localAllyWm);
            Assert.IsTrue(g.EffectEngine.EvaluateCondition("本地区有本方威名角色", bh009A, null, null, -1, a0),
                "C-S5 后本地区本方 JC018 应满足「本地区有本方威名角色」");

            ClearDeck(g, 1);
            ClearHand(g, 1);
            var bBottom2 = PutOnDeckTop(g, 1, SorceryProbe("bh009-b2"));
            var c4 = PutOnDeckTop(g, 1, SorceryProbe("bh009-c4-spell"));
            var c3 = PutOnDeckTop(g, 1, AttachmentProbe("bh009-c3-equip", 1, "装备"));
            var c2 = PutOnDeckTop(g, 1, CharacterProbe("bh009-c2-char"));
            var c1 = PutOnDeckTop(g, 1, CharacterProbe("bh009-c1-char"));

            var bh009B = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(bh009B, 1);
            Assert.IsTrue(g.TurnManager.PlayCard(1, bh009B.UID, targetUid: a0), "打出 BH009（本地区有威名）应成功");
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.Hand, c1.CurrentZone, "有本方威名时应取满 2 张匹配牌（第 1 张）");
            Assert.AreEqual(CardZone.Hand, c2.CurrentZone, "有本方威名时应取满 2 张匹配牌（第 2 张）");
            Assert.AreEqual(CardZone.Graveyard, c3.CurrentZone, "其余牌（第 3 张）应置于墓地");
            Assert.AreEqual(CardZone.Graveyard, c4.CurrentZone, "其余牌（第 4 张）应置于墓地");
            Assert.AreEqual(1, g.TurnManager.GetDeckOf(1).Count);
            Assert.AreEqual(bBottom2, g.TurnManager.GetDeckOf(1)[0]);

            // ④ 空匹配边界：顶 4 张全为事务牌 → 0 张入手，全部 4 张置于墓地且不洗库
            ClearDeck(g, 1);
            ClearHand(g, 1);
            var bBottom3 = PutOnDeckTop(g, 1, CharacterProbe("bh009-b3-char"));
            var s4 = PutOnDeckTop(g, 1, SorceryProbe("bh009-s4"));
            var s3 = PutOnDeckTop(g, 1, SorceryProbe("bh009-s3"));
            var s2 = PutOnDeckTop(g, 1, SorceryProbe("bh009-s2"));
            var s1 = PutOnDeckTop(g, 1, SorceryProbe("bh009-s1"));

            var bh009C = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(bh009C, 1);
            Assert.IsTrue(g.TurnManager.PlayCard(1, bh009C.UID, targetUid: a0), "打出 BH009（顶4零匹配）应成功");
            JzWmFixture.Settle(g);

            Assert.AreEqual(0, g.CardManager.GetHandCardsByOwner(1).Count, "顶4无匹配时不应入手任何牌");
            foreach (var s in new[] { s1, s2, s3, s4 })
                Assert.AreEqual(CardZone.Graveyard, s.CurrentZone, "零匹配时顶4张应全部置于本方墓地");
            Assert.AreEqual(1, g.TurnManager.GetDeckOf(1).Count);
            Assert.AreEqual(bBottom3, g.TurnManager.GetDeckOf(1)[0], "第 5 张角色牌不应被检索或洗乱");
        }

        [Scenario("SCN-BH009-TOP-FOUR-EXPLICIT-CHOICE-TO-HAND")]
        public void TestBH009_联机网关多选非首个候选且余牌置墓()
        {
            var g = NewGame();
            string a0 = JzWmFixture.Area(g, 0);
            var gw = TestGateway.InstallAny(g, new PendingGateway());

            var tmpl = LoadCard("BH", "BH009_xianqinshiren");
            var wm = JzWmFixture.Field(g, LoadCard("BH", "BH007_quanjishou"), 1, 0);
            g.EffectEngine.RegisterPersistent(wm);

            ClearDeck(g, 1);
            ClearHand(g, 1);
            var keep5 = PutOnDeckTop(g, 1, SorceryProbe("bh009-gw-keep5"));
            var m3 = PutOnDeckTop(g, 1, AttachmentProbe("bh009-gw-equip", 1, "装备"));
            var m2 = PutOnDeckTop(g, 1, CharacterProbe("bh009-gw-char2"));
            var m1 = PutOnDeckTop(g, 1, CharacterProbe("bh009-gw-char1"));
            var miss = PutOnDeckTop(g, 1, SorceryProbe("bh009-gw-miss"));

            var bh009 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(bh009, 1);
            Assert.IsTrue(g.TurnManager.PlayCard(1, bh009.UID, targetUid: a0), "联机打出 BH009 应入栈");
            JzWmFixture.Invoke(g, "ResolveStackTop"); // BH009 进场 → 收集 EnterTrigger 入栈
            JzWmFixture.Invoke(g, "ResolveStackTop"); // 结算 EnterTrigger → 挂起 SelectDeckCard 多选窗

            Assert.AreEqual(1, gw.PendingCount, "应挂起联机检索多选窗");
            var req = gw.PendingRequestAt(0);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectDeckCard, req.RequestKind);
            Assert.AreEqual(2, req.SelectCount, "有本方威名时上限应为 2");
            Assert.AreEqual(0, req.SelectMin, "『至多两张』下限应为 0");
            Assert.AreEqual(3, req.OptionUids.Count, "候选应为顶4中的 3 张角色/装备");

            // 刻意选非首个候选（第 2、第 3 张），严禁 AnswerOldest()
            gw.AnswerManyAt(0, m2.UID, m3.UID);

            Assert.AreEqual(CardZone.Hand, m2.CurrentZone, "选中的第 2 张候选应入手");
            Assert.AreEqual(CardZone.Hand, m3.CurrentZone, "选中的装备候选应入手");
            Assert.AreEqual(CardZone.Graveyard, m1.CurrentZone, "未选中的第 1 张候选应置墓");
            Assert.AreEqual(CardZone.Graveyard, miss.CurrentZone, "未命中的事务牌应置墓");
            Assert.AreEqual(1, g.TurnManager.GetDeckOf(1).Count);
            Assert.AreEqual(keep5, g.TurnManager.GetDeckOf(1)[0], "联机路径余牌置墓同样不洗整库");
        }

        // ==================== 9. MSBQ04 天闻山庄 ====================

        [Scenario("SCN-MSBQ04-FIRST-PLAYER-MARK-GRANTS-DUEL-SHOWN-PLUS-ONE")]
        public void TestMSBQ04_先手隐秘对抗展示牌加一_非先手不加()
        {
            var g = NewGame();
            var tmpl = LoadCouncil("BQ", "MSBQ04_tianwenshanzhuang");
            Assert.AreEqual(6, tmpl.StartingHandSize, "天闻山庄初始手牌应为 6");
            PutCouncil(g, tmpl, 1);

            var anyShown = g.CardManager.CreateCardInstance(CharacterProbe("msbq04-shown"), 1);
            g.TurnManager.FirstPlayerId = 1;
            g.PlayerManager.SetFirstPlayer(1);
            Assert.AreEqual(1, ShownBonus(g, anyShown, 1), "P1 为先手时，隐秘对抗展示任意牌均应 +1");
            var gateway = TestGateway.InstallAny(g, new PendingGateway { SuspendEffectMode = true });
            var router = new Script.Net.Godot.GodotIntentRouter(g.PlayerActionService, g.CardManager);
            RunRealDuel();
            Assert.AreEqual(1, gateway.PendingRequestAt(0)?.PlayerId, "等印刷值展示时，先手加一真实改变胜负");
            gateway.AnswerAt(0, SecretDuelRule.OwnSecretOption);
            Assert.IsTrue(g.EffectEngine.HasWonSecretDuelThisTurn(1));
            int ownSecret = CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret);
            int opponentSecret = CouncilMarks.CountFor(g.ZoneManager, 2, CouncilMarks.Secret);
            Assert.AreEqual(1, ownSecret, "获胜者已实际领取一枚隐秘标志");

            // 切换为 P2 先手后，P1 的天闻山庄不再提供 +1
            g.TurnManager.NextTurn();
            Assert.AreEqual(2, g.TurnManager.FirstPlayerId);
            Assert.AreEqual(0, ShownBonus(g, anyShown, 1), "P1 失去先手后，隐秘对抗展示牌加值必须归零");
            var tiedCommand = RunRealDuel();
            Assert.AreEqual(0, gateway.PendingCount, "同样展示在失去先手后是平手");
            Assert.AreEqual(CardZone.Graveyard, tiedCommand.CurrentZone, "平手结算后命令正常入墓");
            Assert.AreEqual(ownSecret, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret));
            Assert.AreEqual(opponentSecret, CouncilMarks.CountFor(g.ZoneManager, 2, CouncilMarks.Secret));

            CardInstance RunRealDuel()
            {
                g.TurnManager.CurrentPhase = g.TurnManager.FirstPlayerId == 1
                    ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond;
                g.TurnManager.PriorityPlayerId = 1;
                var shown = LoadCard("JC", "JC125_wuzhiluren");
                var mine = g.CardManager.CreateCardInstance(shown, 1);
                var theirs = g.CardManager.CreateCardInstance(shown, 2);
                g.ZoneManager.MoveToHand(mine, 1);
                g.ZoneManager.MoveToHand(theirs, 2);
                var duel = g.CardManager.CreateCardInstance(LoadCard("BQ", "BQ060_liebian"), 1);
                g.ZoneManager.MoveToHand(duel, 1);
                Assert.IsTrue(router.PlayCard(1, duel.UID, null, null, out string reason), reason);
                Assert.AreEqual(ChoiceRequest.Kind.SelectEffectMode, gateway.PendingRequestAt(0)?.RequestKind);
                gateway.AnswerModeAt(0, 1);
                JzWmFixture.Settle(g);
                Assert.AreEqual(1, gateway.PendingRequestAt(0)?.PlayerId);
                gateway.AnswerAt(0, mine.UID);
                Assert.AreEqual(2, gateway.PendingRequestAt(0)?.PlayerId);
                gateway.AnswerAt(0, theirs.UID);
                return duel;
            }
        }

        [Scenario("SCN-MSBQ04-PAID-PRIVATE-INSPECT-HAND-COVERT-OR-SECRET-PLAN")]
        public void TestMSBQ04_行动2横置三子项分别检视手牌暗藏者与秘密计划()
        {
            var g = NewGame();
            string a0 = JzWmFixture.Area(g, 0);
            var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendInspect = true });

            var tmpl = LoadCouncil("BQ", "MSBQ04_tianwenshanzhuang");
            Assert.AreEqual(1, tmpl.ActivationOptions.Count, "1 条行动行对应 1 个激活选项");
            var opt = tmpl.ActivationOptions[0];
            Assert.AreEqual(3, opt.EffectDataList.Count, "应包含 3 条检视子效果");
            Assert.AreEqual(3, opt.ChildLabels.Count, "ChildLabels 须与子效果同序同数");

            var councilP1 = PutCouncil(g, tmpl, 1);
            var councilP2 = PutCouncil(g, tmpl, 2);

            var effHand = opt.EffectDataList[0];
            var effCovert = opt.EffectDataList[1];
            var effPlan = opt.EffectDataList[2];

            // ① 检视目标玩家的手牌（P2 手牌）
            ClearHand(g, 2);
            var p2HandCard = g.CardManager.CreateCardInstance(CharacterProbe("msbq04-p2-hand"), 2);
            g.ZoneManager.MoveToHand(p2HandCard, 2);
            int manaBefore = g.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(councilP1, effHand, null, targetPlayerId: 2),
                "发动『检视目标玩家手牌』应成功");
            Assert.IsTrue(councilP1.IsTapped, "发动后天闻山庄必须横置");
            Assert.AreEqual(manaBefore - 2, g.PlayerManager.GetAvailableMana(1), "应扣除 2 点费用");
            JzWmFixture.Settle(g);

            Assert.AreEqual(1, gw.PendingCount, "应弹出检视窗展示 P2 手牌");
            var reqHand = gw.PendingRequestAt(0);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.InspectCards, reqHand.RequestKind);
            Assert.AreEqual(1, reqHand.PlayerId, "检视窗应发给发动者 P1");
            Assert.IsTrue(reqHand.OptionUids.Contains(p2HandCard.UID), "检视窗应包含 P2 手牌");
            gw.AnswerAt(0, p2HandCard.UID);

            // ② 检视目标暗藏者（重置秘社后再测；正面角色应被拒绝）
            councilP1.SetTapped(false);
            var faceUp = JzWmFixture.Field(g, CharacterProbe("msbq04-faceup"), 2, 0);
            var covert = g.CardManager.CreateCardInstance(CharacterProbe("msbq04-covert"), 2);
            covert.SetCovert(true);
            g.ZoneManager.MoveToArea(covert, a0, 2);

            Assert.IsFalse(ActivateEligibility.IsLegalActivateTarget(councilP1, effCovert, faceUp, g.CardManager, g.PlayerManager),
                "检视暗藏者不得选中正面角色");
            Assert.IsTrue(g.EffectEngine.ActivateAbility(councilP1, effCovert, covert),
                "发动『检视目标暗藏者』应成功");
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, gw.PendingCount, "应弹出检视窗展示目标暗藏者");
            Assert.IsTrue(gw.PendingRequestAt(0).OptionUids.Contains(covert.UID));
            Assert.AreEqual(1, gw.PendingRequestAt(0).PlayerId);
            gw.AnswerAt(0, covert.UID);

            // ③ 检视目标秘密计划（仅命中背面结附于秘社的秘密计划；拒绝普通正面附属与暗藏者）
            councilP1.SetTapped(false);
            var normalAtt = g.CardManager.CreateCardInstance(AttachmentProbe("msbq04-normal-att", 1, "状态"), 2);
            g.ZoneManager.AttachAndRegister(normalAtt, faceUp);

            var planTmpl = LoadCard("BH", "BH032_jihuachuangshiji");
            var secretPlan = g.CardManager.CreateCardInstance(planTmpl, 2);
            secretPlan.IsPlanFaceDown = true;
            g.ZoneManager.AttachAndRegister(secretPlan, councilP2);

            Assert.IsFalse(ActivateEligibility.IsLegalActivateTarget(councilP1, effPlan, normalAtt, g.CardManager, g.PlayerManager),
                "检视秘密计划不得选中普通正面附属");
            Assert.IsFalse(ActivateEligibility.IsLegalActivateTarget(councilP1, effPlan, covert, g.CardManager, g.PlayerManager),
                "检视秘密计划子项不得选中场上暗藏者");
            Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(councilP1, effPlan, secretPlan, g.CardManager, g.PlayerManager),
                "背面秘密计划应为合法目标");

            Assert.IsTrue(g.EffectEngine.ActivateAbility(councilP1, effPlan, secretPlan),
                "发动『检视目标秘密计划』应成功");
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, gw.PendingCount, "应弹出检视窗展示目标秘密计划");
            Assert.IsTrue(gw.PendingRequestAt(0).OptionUids.Contains(secretPlan.UID));
            Assert.AreEqual(1, gw.PendingRequestAt(0).PlayerId);
            gw.AnswerAt(0, secretPlan.UID);
        }
    }
}
