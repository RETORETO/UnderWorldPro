using System.Collections.Generic;
using System.Linq;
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
    /// 【BH 首批·T-IMPL-BH-B0】覆盖 BH 卡包首批 7 张零缺口 A 类卡的正例与边界/反例行为测试：
    ///  · BH003 玛格丽特的能量灌注（快速行动二选一：［黑刀］×2 不双算 / +2 防御、不限阵营地区、回合结束还原）；
    ///  · BH004 幻灭实质（终止堆叠目标附属＋独立预测 2；不选中非附属；目标离栈仍执行预测 2）；
    ///  · BH007 拳击手（公开不可暗藏派遣；威名固有查询＋战斗获胜单触发不重复＋横置不触发；快速行动1获［黑刀］）；
    ///  · BH013 星野的决意（结附本方角色授黑刀/+2防/威名，敌方不可结附；手牌弃置入墓触发结附本方角色；入栈后离墓版本锁阻断）；
    ///  · BH045 走私船（【隐秘】撤回随秘社标志切换并决定赢区回手/置底；进场隐秘对抗+2反败为胜；赢隐秘对抗墓地回手角色/附属，排除事务与敌方获胜）；
    ///  · BH047 失眠症患者互助组（公开＋非资产门禁；梦境行者打出/现身双通道常驻减 1 费，非梦境行者与离场不减）；
    ///  · BH052 头狼灰霜（【隐秘】机动两态切换及运行期模板收集；不能被装备结附但允许非装备附属；现身生成 2 野狼并按本地区其他本方狼缩放黑眼与防御）。
    /// </summary>
    public class BhFirstBatchTests : TestRunner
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
                    var t = JzWmFixture.Probe($"bh-asset-{pid}-{i}");
                    foreach (CardColor c in System.Enum.GetValues(typeof(CardColor)))
                        t.Colors.Add(c);
                    var inst = g.CardManager.CreateCardInstance(t, pid);
                    g.ZoneManager.MoveToAsset(inst, pid);
                }
            }
            g.TurnManager.FirstPlayerId = 1;
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            g.TurnManager.PriorityPlayerId = 1;
            return g;
        }

        private static PlayerCardData LoadBh(string uid)
        {
            Cards.Effects.AllEffects.RegisterAll();
            Cards.Effects.PlayerCards.BH.BHEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>($"res://Cards/Data/PlayerCards/BH/{uid}.tres");
            Assert.IsNotNull(tmpl, $"应加载 BH 卡资源：{uid}");
            CardEffectFactory.EnsureEffects(tmpl);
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

        private static PlayerCardData CharacterProbe(string uid, int cost = 1, int str = 1, int def = 2,
            string org = "", params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = uid,
                Cost = cost,
                Strength = str,
                Defense = def,
                Organization = org,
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

        private static void ClearHandsAndDecks(GameInitializer g)
        {
            for (int pid = 1; pid <= 2; pid++)
            {
                foreach (var c in new List<CardInstance>(g.CardManager.GetHandCardsByOwner(pid)))
                    g.ZoneManager.MoveToGraveyard(c, pid);
                foreach (var c in new List<CardInstance>(g.TurnManager.GetDeckOf(pid)))
                {
                    g.TurnManager.RemoveCardFromDeckOf(pid, c);
                    g.ZoneManager.MoveToGraveyard(c, pid);
                }
            }
        }

        private static int CountTokensInArea(GameInitializer g, string areaUid, string tokenUid, int pid)
            => g.ZoneManager.GetZoneCards(CardZone.AreaZone, pid, areaUid)
                .Count(c => c != null && c.PlayerTemplate?.UID == tokenUid);

        // ==================== 1. BH003 玛格丽特的能量灌注 ====================

        [Scenario("SCN-BH003-FAST-BLADES-EXPIRE")]
        public void TestBH003_快速行动模式一获两黑刀不双算且回合结束还原()
        {
            var g = NewGame();
            var tmpl = LoadBh("BH003_magelitedenengliangguanzhu");
            Assert.AreEqual(3, tmpl.SecretValue, "BH003 隐秘值应为 3（来自 .tres）");
            var eff = FindEffect(tmpl, "BH003_1_QuickBladesOrDefense");
            Assert.AreEqual(PlayTiming.Response, eff.PlayTiming, "BH003 应为快速行动（Response）");
            Assert.AreEqual(2, eff.Modes.Count, "BH003 应有 2 个模式分支");
            Assert.IsTrue(eff.Modes[0].Target.CanTargetSelf, "十问 §4.4：未写其他，显式允许自指");

            var ally = JzWmFixture.Field(g, CharacterProbe("bh003-ally", str: 1, def: 2), 1, 0);
            var bh003 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(bh003, 1);

            Assert.IsTrue(g.TurnManager.PlayCard(1, bh003.UID, targetCardUid: ally.UID, modeIndex: 0),
                "模式 1 打出应成功");
            JzWmFixture.Settle(g);

            Assert.AreEqual(3, ally.CurrentStrength, "模式 1 应精准 +2 战力（1 → 3），不可双算");
            Assert.IsTrue(ally.HasIcon("黑刀"), "模式 1 应同步授予［黑刀］图标");
            Assert.AreEqual(2, ally.CurrentDefense, "模式 1 不应改动防御力");

            g.EffectEngine.ExpireTurnEndEffects(g.EffectEngine.CurrentTurn);
            Assert.AreEqual(1, ally.CurrentStrength, "回合结束后［黑刀］×2 战力加成应自动还原");
        }

        [Scenario("SCN-BH003-FAST-DEFENSE-EXPIRES")]
        public void TestBH003_模式二加两防御且可指定敌方外地区角色()
        {
            var g = NewGame();
            var tmpl = LoadBh("BH003_magelitedenengliangguanzhu");
            var enemy = JzWmFixture.Field(g, CharacterProbe("bh003-enemy", str: 1, def: 2), 2, 1);
            var bh003 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(bh003, 1);

            Assert.IsTrue(g.TurnManager.PlayCard(1, bh003.UID, targetCardUid: enemy.UID, modeIndex: 1),
                "模式 2 指定敌方外地区角色应合法");
            JzWmFixture.Settle(g);

            Assert.AreEqual(4, enemy.CurrentDefense, "模式 2 应精准 +2 防御力（2 → 4）");
            Assert.AreEqual(1, enemy.CurrentStrength, "模式 2 不应改动战力");

            g.EffectEngine.ExpireTurnEndEffects(g.EffectEngine.CurrentTurn);
            Assert.AreEqual(2, enemy.CurrentDefense, "回合结束后 +2 防御力应自动还原");
        }

        // ==================== 2. BH004 幻灭实质 ====================

        [Scenario("SCN-BH004-COUNTER-ATTACHMENT-AND-PREDICT")]
        public void TestBH004_终止堆叠目标附属并预测2_不选中非附属()
        {
            var g = NewGame();
            var tmpl = LoadBh("BH004_huanmieshizhi");
            Assert.AreEqual(3, tmpl.SecretValue, "BH004 隐秘值应为 3（来自 .tres）");
            var eff = FindEffect(tmpl, "BH004_1_TerminateStackAttachmentAndPredict2");
            Assert.AreEqual(PlayTiming.Response, eff.PlayTiming, "BH004 应为快速行动");
            Assert.IsTrue(eff.ContinueWithoutLostTarget, "预测 2 独立于目标终止，必须开启 ContinueWithoutLostTarget");
            Assert.IsFalse(eff.Actions[1].ThenDependent, "预测 2 非从属段，ThenDependent 必须为 false");

            var second = PutOnDeckTop(g, 1, LoadBh("BH001_xunilangyouzhe"));
            var first = PutOnDeckTop(g, 1, LoadBh("BH005_jihuaxunidaoshi"));

            var host = JzWmFixture.Field(g, CharacterProbe("bh004-host"), 2, 0);
            var att = BtFixture.Hand(g, "BH013_xingyedejueyi", 2);
            var spell = BtFixture.Hand(g, "WM053_xueshujiaoliuhuiyi", 2);

            var bh004 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(bh004, 1);

            // 反例：对手打出事务牌入栈，BH004 不能以堆叠中的事务牌为目标
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
            g.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(g.TurnManager.PlayCard(2, spell.UID), "P2 打出事务入栈");
            g.TurnManager.PriorityPlayerId = 1;
            int mana = g.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(g.TurnManager.PlayCard(1, bh004.UID, targetCardUid: spell.UID),
                "BH004 只接受堆叠中的附属牌，必须拒绝事务牌目标");
            Assert.AreEqual(TurnManager.PlayDenyStage.Target, g.TurnManager.LastPlayDenyStage, g.TurnManager.LastPlayDenyReason);
            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(CardZone.Hand, bh004.CurrentZone);
            Assert.AreEqual(spell.UID, g.StackManager.Top?.SourceCardUid);
            JzWmFixture.Settle(g);

            // 正例：对手打出附属牌入栈，BH004 响应终止之并弹出预测 2
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            g.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(g.TurnManager.PlayCard(2, att.UID, targetCardUid: host.UID), "P2 打出附属入栈");
            g.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(g.TurnManager.PlayCard(1, bh004.UID, targetCardUid: att.UID),
                "BH004 响应堆叠中的附属牌应成功入栈");
            Assert.AreEqual(mana - 2, g.PlayerManager.GetAvailableMana(1));

            JzWmFixture.Invoke(g, "ResolveStackTop");
            Assert.AreEqual(CardZone.Graveyard, att.CurrentZone, "目标附属牌应被终止并置入拥有者墓地");
            Assert.IsNull(att.AttachedTo, "被终止的附属牌不得结附到宿主");
            CompleteBh004Prediction(g, gw, first, second, bh004);
        }

        [Scenario("SCN-BH004-LOST-TARGET-KEEPS-PREDICTION")]
        public void TestBH004_目标附属离开堆叠后仍独立执行预测2()
        {
            var g = NewGame();
            var tmpl = LoadBh("BH004_huanmieshizhi");
            var second = PutOnDeckTop(g, 1, LoadBh("BH001_xunilangyouzhe"));
            var first = PutOnDeckTop(g, 1, LoadBh("BH005_jihuaxunidaoshi"));

            var host = JzWmFixture.Field(g, CharacterProbe("bh004-lost-host"), 2, 0);
            var att = BtFixture.Hand(g, "BH013_xingyedejueyi", 2);
            var counter = BtFixture.Hand(g, "XQ004_mochuxianshi", 2);

            var bh004 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(bh004, 1);

            var gw = TestGateway.InstallAny(g, new PendingGateway());
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
            g.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(g.TurnManager.PlayCard(2, att.UID, targetCardUid: host.UID), "P2 打出附属入栈");
            g.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(g.TurnManager.PlayCard(1, bh004.UID, targetCardUid: att.UID), "BH004 入栈锁定该附属");

            // 抹除现实先结算，让 BH004 原先锁定的附属确实离开堆叠。
            g.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(g.TurnManager.PlayCard(2, counter.UID, targetCardUid: att.UID), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Invoke(g, "ResolveStackTop");
            Assert.AreEqual(CardZone.Graveyard, att.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, counter.CurrentZone);
            Assert.AreEqual(bh004.UID, g.StackManager.Top?.SourceCardUid);
            Assert.AreEqual(0, gw.PendingCount);

            JzWmFixture.Invoke(g, "ResolveStackTop");
            CompleteBh004Prediction(g, gw, first, second, bh004);
        }

        private static void CompleteBh004Prediction(GameInitializer g, PendingGateway gw,
            CardInstance first, CardInstance second, CardInstance spell)
        {
            Assert.AreEqual(1, gw.PendingCount, "BH004 结算应挂起一次预测");
            var request = gw.PendingRequestAt(0);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.Prediction, request.RequestKind);
            Assert.AreEqual(1, request.PlayerId);
            Assert.AreEqual(2, request.Amount);
            Assert.IsTrue(request.OptionUids.SequenceEqual(new[] { first.UID, second.UID }), "仅展示原牌库顶两张，牌序应一致");
            gw.AnswerManyAt(0, second.UID);  // 第二张留顶，第一张置底。
            JzWmFixture.Settle(g);
            var deck = g.TurnManager.GetDeckOf(1);
            Assert.AreEqual(second, deck.First());
            Assert.AreEqual(first, deck.Last());
            Assert.AreEqual(1, gw.CountOf(Script.Net.ChoiceRequest.Kind.Prediction));
            Assert.AreEqual(0, gw.PendingCount);
            Assert.IsFalse(g.TurnManager.IsAtomicLocked);
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
        }

        // ==================== 3. BH007 拳击手 ====================

        [Scenario("SCN-BH007-PUBLIC-AND-SINGLE-WEIMING")]
        public void TestBH007_公开拦截暗藏派遣_威名可查且战斗获胜单触发()
        {
            var g = NewGame();
            string a0 = JzWmFixture.Area(g, 0);
            var tmpl = LoadBh("BH007_quanjishou");
            Assert.IsTrue(tmpl.HasUnconditionalInherentKeyword("公开"), "拳击手应有无条件固有公开");
            Assert.IsTrue(tmpl.HasUnconditionalInherentKeyword("威名"), "拳击手应有无条件固有威名");

            var bh007 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(bh007, 1);
            Assert.IsFalse(g.TurnManager.DeployCovert(1, bh007.UID, a0),
                "公开角色不得被秘密派遣为暗藏者");

            g.ZoneManager.MoveToArea(bh007, a0, 1);
            g.EffectEngine.RegisterPersistent(bh007);
            Assert.IsTrue(bh007.HasActiveKeyword("威名"), "在场正面拳击手应具有威名关键字");

            var won = CollectTriggers(g, GameEvent.OnCombatWon, new TriggerContext
            {
                TriggeringPlayerId = 1,
                TargetAreaId = a0,
            }, bh007);
            Assert.AreEqual(1, won.Count, "固有威名应恰收集 1 条触发（不得与 RuntimeTriggerTemplates 重复合成）");
            Assert.AreEqual("BH007_2b_WeiMing", won[0].EffectDataRef.EffectId);

            int marksBefore = g.AreaManager.GetPowerMark(a0, 1);
            g.TurnManager.EmitPoints.OnCombatWon(1, a0);
            JzWmFixture.Settle(g);
            Assert.AreEqual(marksBefore + 1, g.AreaManager.GetPowerMark(a0, 1),
                "威名结算应在本地区为本方放置 1 枚势力标志");

            // 反例：横置角色不触发威名
            bh007.SetTapped(true);
            var tappedWon = CollectTriggers(g, GameEvent.OnCombatWon, new TriggerContext
            {
                TriggeringPlayerId = 1,
                TargetAreaId = a0,
            }, bh007);
            Assert.AreEqual(0, tappedWon.Count, "横置状态不得触发威名");
        }

        [Scenario("SCN-BH007-PAID-TEMPORARY-BLADES")]
        public void TestBH007_快速行动1获黑刀可多次发动且回合结束还原()
        {
            var g = NewGame();
            var tmpl = LoadBh("BH007_quanjishou");
            var quick = FindEffect(tmpl, "BH007_3_QuickGainBlackBlade");
            Assert.AreEqual("快速", quick.ActivateWindow, "快速行动1 应为快速窗口");
            Assert.AreEqual(1, quick.Cost, "快速行动1 费用应为 1");

            var bh007 = JzWmFixture.Field(g, tmpl, 1, 0);
            g.EffectEngine.RegisterPersistent(bh007);
            Assert.AreEqual(1, bh007.CurrentStrength, "拳击手基础战力为 1");
            int mana = g.PlayerManager.GetAvailableMana(1);

            Assert.IsTrue(g.EffectEngine.ActivateAbility(bh007, quick, null), "第一次发动快速行动1应成功");
            JzWmFixture.Settle(g);
            Assert.AreEqual(mana - 1, g.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(2, bh007.CurrentStrength, "第一次发动后战力应 +1（1 → 2）");
            Assert.IsTrue(bh007.HasIcon("黑刀"), "应获得［黑刀］图标");
            Assert.IsFalse(bh007.IsTapped, "快速行动1 不要求横置");

            Assert.IsTrue(g.EffectEngine.ActivateAbility(bh007, quick, null), "同回合第二次发动快速行动1应成功");
            JzWmFixture.Settle(g);
            Assert.AreEqual(3, bh007.CurrentStrength, "第二次发动后战力应再 +1（2 → 3）");

            g.EffectEngine.ExpireTurnEndEffects(g.EffectEngine.CurrentTurn);
            Assert.AreEqual(1, bh007.CurrentStrength, "回合结束后全部临时［黑刀］加成应还原为 1");
        }

        // ==================== 4. BH013 星野的决意 ====================

        [Scenario("SCN-BH013-REAL-ATTACH-GRANTS-WEIMING-BLADE-DEFENSE")]
        public void TestBH013_结附本方角色授黑刀两防与威名_敌方不可结附()
        {
            var g = NewGame();
            var tmpl = LoadBh("BH013_xingyedejueyi");
            var ally = JzWmFixture.Field(g, CharacterProbe("bh013-ally", str: 1, def: 1), 1, 0);
            var enemy = JzWmFixture.Field(g, CharacterProbe("bh013-enemy", str: 1, def: 1), 2, 0);
            var bh013 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(bh013, 1);

            Assert.IsFalse(g.TurnManager.PlayCard(1, bh013.UID, targetCardUid: enemy.UID), "敌方角色不得作为结附目标");
            Assert.AreEqual(TurnManager.PlayDenyStage.Target, g.TurnManager.LastPlayDenyStage, g.TurnManager.LastPlayDenyReason);
            Assert.IsTrue(g.TurnManager.PlayCard(1, bh013.UID, targetCardUid: ally.UID), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(ally, bh013.AttachedTo);
            Assert.AreEqual(2, ally.CurrentStrength, "宿主战力应 +1（1 → 2）");
            Assert.IsTrue(ally.HasIcon("黑刀"), "宿主应获得［黑刀］图标");
            Assert.AreEqual(3, ally.CurrentDefense, "宿主防御力应 +2（1 → 3）");
            Assert.IsTrue(ally.HasActiveKeyword("威名"), "宿主应获得威名关键字");

            g.ZoneManager.MoveToGraveyard(bh013, 1);
            Assert.AreEqual(1, ally.CurrentStrength, "星野的决意离场后战力加成应撤销");
            Assert.AreEqual(1, ally.CurrentDefense, "星野的决意离场后防御加成应撤销");
            Assert.IsFalse(ally.HasActiveKeyword("威名"), "星野的决意离场后威名应撤销");
        }

        [Scenario("SCN-BH013-DISCARDED-TO-FRIENDLY-HOST")]
        public void TestBH013_手牌弃置触发从墓地结附显式指定本方角色()
        {
            var g = NewGame();
            var tmpl = LoadBh("BH013_xingyedejueyi");
            var allyA = JzWmFixture.Field(g, CharacterProbe("bh013-a", str: 1, def: 1), 1, 0);
            var allyB = JzWmFixture.Field(g, CharacterProbe("bh013-b", str: 1, def: 1), 1, 0);
            var bh013 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(bh013, 1);

            var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendTriggerOrder = true });
            Assert.AreEqual(1, g.TurnManager.DiscardCards(1, new[] { bh013 }), "弃置星野的决意入墓");
            Assert.AreEqual(1, gw.PendingCount, "弃置后应弹出触发排序窗");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTriggerOrder, gw.PendingRequestAt(0).RequestKind);
            gw.AnswerOrderAt(0, 0);

            Assert.AreEqual(1, gw.PendingCount, "接受触发后应弹出本方角色选目标窗");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, gw.PendingRequestAt(0).RequestKind);
            Assert.AreEqual(2, gw.PendingRequestAt(0).OptionUids.Count, "两张本方角色均应为候选");
            // 显式选择第二个候选（allyB），防止下标错位
            gw.AnswerAt(0, allyB.UID);

            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AttachedZone, bh013.CurrentZone, "星野的决意应从墓地放置进附属区");
            Assert.IsTrue(ReferenceEquals(allyB, bh013.AttachedTo), "应结附在显式选定的第二个本方角色 allyB 上");
            Assert.AreEqual(2, allyB.CurrentStrength, "结附后 allyB 立即获得［黑刀］(+1战力)");
            Assert.AreEqual(3, allyB.CurrentDefense, "结附后 allyB 立即获得 +2 防御力");
            Assert.IsTrue(allyB.HasActiveKeyword("威名"), "结附后 allyB 立即获得威名");
            Assert.AreEqual(1, allyA.CurrentDefense, "未选中的 allyA 不受影响");
        }

        [Scenario("SCN-BH013-STALE-GRAVEYARD-ATTACHMENT-REJECTED")]
        public void TestBH013_入栈后离开墓地版本锁阻断结附()
        {
            var g = NewGame();
            var tmpl = LoadBh("BH013_xingyedejueyi");
            var ally = JzWmFixture.Field(g, CharacterProbe("bh013-lock-ally", str: 1, def: 1), 1, 0);
            var bh013 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(bh013, 1);

            var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendTriggerOrder = true });
            Assert.AreEqual(1, g.TurnManager.DiscardCards(1, new[] { bh013 }), "弃置入墓");
            gw.AnswerOrderAt(0, 0);
            gw.AnswerOnlyCandidate();

            // 在堆叠结算前把星野的决意移出墓地（版本号变更）
            g.ZoneManager.MoveToHand(bh013, 1);
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.Hand, bh013.CurrentZone, "离墓后版本锁必须阻断结附，保留在手牌");
            Assert.IsNull(bh013.AttachedTo, "不得建立结附关系");
            Assert.AreEqual(1, ally.CurrentDefense, "目标角色不得获得防御加成");
        }

        // ==================== 5. BH045 走私船 ====================

        [Scenario("SCN-BH045-SECRET-WITHDRAW-AREA-WIN")]
        public void TestBH045_隐秘撤回随标志切换并在赢区时回手或置底()
        {
            var g = NewGame(areas: 0);
            var gateway = TestGateway.InstallAny(g, new PendingGateway());
            // 选用没有赢取触发的实卡地区，以便直接验证撤回后的牌库底。
            var firstArea = RegisterBh045Area(g, "DQ014_guchengwalaita", 1);
            var secondArea = RegisterBh045Area(g, "DQ015_yabolahanhu", 2);
            var winningShows = Bh045RevealCards(g, expectedWinner: 1);
            var shipWithSecret = PlayBh045(g, firstArea.UID);
            Assert.IsFalse(shipWithSecret.PlayerTemplate.HasUnconditionalInherentKeyword("撤回"));
            Assert.AreEqual(0, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret));
            Assert.IsFalse(shipWithSecret.HasActiveKeyword("撤回"), "无【隐秘】标志时不应具有撤回");

            AnswerBh045Duel(gateway, shipWithSecret, winningShows, expectedWinner: 1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret));
            Assert.IsTrue(shipWithSecret.HasActiveKeyword("撤回"), "赢得隐秘对抗的奖励应启用撤回");
            g.AreaManager.AddPowerMark(firstArea.UID, 1, firstArea.AreaTemplate.RequiredPower);
            g.AreaManager.TryStartAreaWin(g.StackManager);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.ScoreZone, firstArea.CurrentZone);
            Assert.AreEqual(CardZone.Hand, shipWithSecret.CurrentZone);
            Assert.IsTrue(g.TurnManager.GetHandOf(1).Contains(shipWithSecret), "地区被赢取后走私船应回拥有者手牌");

            var losingShows = Bh045RevealCards(g, expectedWinner: 2);
            var shipNoSecret = PlayBh045(g, secondArea.UID);
            AnswerBh045Duel(gateway, shipNoSecret, losingShows, expectedWinner: 2);
            JzWmFixture.Settle(g);
            Assert.IsTrue(shipNoSecret.HasActiveKeyword("撤回"), "第二个地区的走私船仍受本方现有标志影响");
            int secretMarks = CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret);
            Assert.IsTrue(secretMarks > 0);
            Assert.AreEqual(secretMarks, CouncilMarks.Remove(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret));
            Assert.AreEqual(0, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret));
            Assert.IsFalse(shipNoSecret.HasActiveKeyword("撤回"), "移除全部【隐秘】标志后，场上的同一实例失去撤回");
            g.AreaManager.AddPowerMark(secondArea.UID, 1, secondArea.AreaTemplate.RequiredPower);
            g.AreaManager.TryStartAreaWin(g.StackManager);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.ScoreZone, secondArea.CurrentZone);
            Assert.AreEqual(CardZone.Deck, shipNoSecret.CurrentZone);
            Assert.AreEqual(shipNoSecret, g.TurnManager.GetDeckOf(1).Last(), "无撤回时走私船应放在拥有者牌库底");
            Assert.AreEqual(0, gateway.PendingCount);
            Assert.IsFalse(g.TurnManager.IsAtomicLocked);
        }

        private static CardInstance RegisterBh045Area(GameInitializer g, string uid, int slot)
        {
            var data = ResourceLoader.Load<AreaCardData>($"res://Cards/Data/AreaCards/{uid}.tres");
            Assert.IsNotNull(data, uid);
            AreaEffectFactory.EnsureEffects(data);
            var area = g.CardManager.CreateCardInstance(data, 0);
            g.PlayerActionService.RegisterArea(area.UID, slot, area);
            return area;
        }

        [Scenario("SCN-BH045-REAL-ENTRY-DUEL-PLUS-TWO")]
        public void TestBH045_进场隐秘对抗展示加二胜出()
        {
            var g = NewGame();
            string a0 = JzWmFixture.Area(g, 0);
            var tmpl = LoadBh("BH045_zousichuan");
            var duelEff = FindEffect(tmpl, "BH045_2_EnterSecretDuelBonus2");
            Assert.AreEqual(ActionVerb.NextSecretDuelBonus, duelEff.Actions[0].Verb, "须先挂一次性展示加成");
            Assert.AreEqual("2", duelEff.Actions[0].Args[0], "加成数值应为 +2");
            Assert.AreEqual(ActionVerb.SecretDuel, duelEff.Actions[1].Verb, "随后发起隐秘对抗");

            ClearHandsAndDecks(g);
            // P1 展示 1 费（+2 => 3），P2 展示 2 费（=> 2）：无加成 P1 必败，有 +2 则 P1 胜出
            var p1Card = g.CardManager.CreateCardInstance(CharacterProbe("bh045-p1-c1", cost: 1), 1);
            var p2Card = g.CardManager.CreateCardInstance(CharacterProbe("bh045-p2-c2", cost: 2), 2);
            g.ZoneManager.MoveToHand(p1Card, 1);
            g.ZoneManager.MoveToHand(p2Card, 2);

            var ship = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(ship, 1);
            Assert.IsTrue(g.TurnManager.PlayCard(1, ship.UID, targetUid: a0), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);

            Assert.AreEqual(1, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret),
                "进场触发 +2 展示加成应令 P1（1+2=3 > 2）赢得隐秘对抗并获得 1 枚【隐秘】标志");
        }

        [Scenario("SCN-BH045-DUEL-WIN-RECOVER-OWNER-GRAVEYARD")]
        public void TestBH045_赢得隐秘对抗回手本方墓地角色或附属_排除事务与敌方胜()
        {
            const string character = "BH001_xunilangyouzhe";
            const string attachment = "BH013_xingyedejueyi";
            foreach (string recoverUid in new[] { character, attachment, null })
            {
                var g = NewGame();
                var gateway = TestGateway.InstallAny(g, new PendingGateway());
                var allyCharacter = BtFixture.Grave(g, LoadBh(character));
                var allyAttachment = BtFixture.Grave(g, LoadBh(attachment));
                var allySorcery = BtFixture.Grave(g, LoadBh("BH004_huanmieshizhi"));
                var enemyCharacter = g.CardManager.CreateCardInstance(LoadBh(character), 2);
                g.ZoneManager.MoveToGraveyard(enemyCharacter, 2);

                int winner = recoverUid == null ? 2 : 1;
                var shows = Bh045RevealCards(g, winner);
                var ship = PlayBh045(g, JzWmFixture.Area(g));
                AnswerBh045Duel(gateway, ship, shows, winner);
                CardInstance recovered = null;
                if (winner == 1)
                {
                    var request = gateway.PendingRequestAt(0);
                    Assert.IsNotNull(request, "本方赢得对抗应打开真实墓地取目标窗");
                    Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, request.RequestKind);
                    Assert.AreEqual(1, request.PlayerId);
                    Assert.AreEqual(ship.UID, request.SourceUid);
                    Assert.AreEqual(2, request.OptionUids.Count);
                    Assert.IsTrue(request.OptionUids.ToHashSet().SetEquals(new[] { allyCharacter.UID, allyAttachment.UID }),
                        "候选恰为本方墓地角色与附属，排除本方事务和敌方角色");
                    Assert.IsTrue(g.StackManager.IsEmpty, "须在入栈前选定目标");
                    recovered = recoverUid == character ? allyCharacter : allyAttachment;
                    gateway.AnswerAt(0, recovered.UID);
                    Assert.AreEqual(ship.UID, g.StackManager.Top?.SourceCardUid);
                    Assert.AreEqual(recovered.UID, g.StackManager.Top?.TargetCardUid);
                    Assert.AreEqual(CardZone.Graveyard, recovered.CurrentZone, "目标须等触发结算才回手");
                }

                JzWmFixture.Settle(g);
                Assert.AreEqual(winner == 1 ? 1 : 0, gateway.CountOf(ChoiceRequest.Kind.SelectZoneCard),
                    "本方赢得对抗打开一次取目标窗，敌方获胜不开窗");
                foreach (var card in new[] { allyCharacter, allyAttachment, allySorcery, enemyCharacter })
                    Assert.AreEqual(card == recovered ? CardZone.Hand : CardZone.Graveyard, card.CurrentZone,
                        $"P{winner} 获胜后 {card.PlayerTemplate.CardName} 的终态应符合所选目标");
                if (recovered != null)
                    Assert.IsTrue(g.TurnManager.GetHandOf(1).Contains(recovered), "所选牌应回到拥有者手牌");
                Assert.AreEqual(0, gateway.PendingCount);
                Assert.IsFalse(g.TurnManager.IsAtomicLocked);
            }
        }

        private static (CardInstance First, CardInstance Second) Bh045RevealCards(GameInitializer g, int expectedWinner)
        {
            // P1 展示 1 费加 2。让 P2 分别展示 2 费和 4 费，产生本方胜与敌方胜。
            return (BtFixture.Hand(g, "BH007_quanjishou"),
                BtFixture.Hand(g, expectedWinner == 1 ? "BH013_xingyedejueyi" : "BH018_yihuaegui", 2));
        }

        private static CardInstance PlayBh045(GameInitializer g, string area)
        {
            var ship = BtFixture.Hand(g, "BH045_zousichuan");
            g.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(g.TurnManager.PlayCard(1, ship.UID, targetUid: area), g.TurnManager.LastPlayDenyReason);
            BtFixture.AssertStacked(g, ship);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AttachedZone, ship.CurrentZone);
            Assert.AreEqual(area, ship.ZoneDetailId);
            return ship;
        }

        private static void AnswerBh045Duel(PendingGateway gateway, CardInstance ship,
            (CardInstance First, CardInstance Second) shows, int expectedWinner)
        {
            foreach (var shown in new[] { shows.First, shows.Second })
            {
                var request = gateway.PendingRequestAt(0);
                Assert.IsNotNull(request, "走私船进场应发起隐秘对抗并让双方分别选展示牌");
                Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, request.RequestKind);
                Assert.AreEqual(shown.OwnerId, request.PlayerId);
                Assert.IsTrue(request.OptionUids.Contains(shown.UID));
                gateway.AnswerAt(0, shown.UID);
            }
            var reward = gateway.PendingRequestAt(0);
            Assert.IsNotNull(reward, "对抗胜者应收到奖励窗");
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, reward.RequestKind);
            Assert.AreEqual(expectedWinner, reward.PlayerId);
            Assert.AreEqual(ship.UID, reward.SourceUid);
            gateway.AnswerAt(0, SecretDuelRule.OwnSecretOption);
        }

        // ==================== 6. BH047 失眠症患者互助组 ====================

        [Scenario("SCN-BH047-PUBLIC-AND-ASSET-DENIAL")]
        public void TestBH047_公开与非资产拦截暗藏派遣与建立资产()
        {
            var g = NewGame();
            string a0 = JzWmFixture.Area(g, 0);
            var tmpl = LoadBh("BH047_shimianzhenghuanzhehuzhuzu");
            Assert.AreEqual(1, tmpl.SecretValue, "BH047 隐秘值应为 1（来自 .tres）");
            Assert.IsTrue(tmpl.HasUnconditionalInherentKeyword("公开"), "应具公开词条");
            Assert.IsTrue(tmpl.HasUnconditionalInherentKeyword("非资产"), "应具非资产词条");

            var bh047 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(bh047, 1);

            Assert.IsFalse(g.TurnManager.DeployCovert(1, bh047.UID, a0),
                "公开牌不得被秘密派遣为暗藏者");
            Assert.IsFalse(g.TurnManager.EstablishAsset(1, bh047.UID),
                "非资产牌不得用于建立资产基础行动");
        }

        public void TestBH047_梦境行者打出与现身常驻减一费_非梦境行者与离场不减()
        {
            var g = NewGame();
            var tmpl = LoadBh("BH047_shimianzhenghuanzhehuzhuzu");
            var modEff = FindEffect(tmpl, "BH047_3_DreamwalkerCostMinusOne");
            Assert.IsNotNull(modEff.ContinuousCostMod, "应声明 ContinuousCostMod");
            Assert.IsFalse(modEff.ContinuousCostMod.PerTurn, "常驻减费不限每回合张数（PerTurn=false）");

            var bh047 = JzWmFixture.Field(g, tmpl, 1, 0);
            g.EffectEngine.RegisterPersistent(bh047);

            var dw = g.CardManager.CreateCardInstance(CharacterProbe("bh047-dw", cost: 3, org: "梦境行者"), 1);
            var other = g.CardManager.CreateCardInstance(CharacterProbe("bh047-other", cost: 3, org: "猎魔人"), 1);

            Assert.AreEqual(1, g.EffectEngine.GetCostModification(1, dw, dw.PlayerTemplate.CardName, "梦境行者", "打出"),
                "打出【梦境行者】牌应减费 1");
            Assert.AreEqual(1, g.EffectEngine.GetCostModification(1, dw, dw.PlayerTemplate.CardName, "梦境行者", "现身"),
                "付费翻面（现身）【梦境行者】牌应减费 1");
            Assert.AreEqual(0, g.EffectEngine.GetCostModification(1, other, other.PlayerTemplate.CardName, "猎魔人", "打出"),
                "非【梦境行者】牌打出不得减费");
            Assert.AreEqual(0, g.EffectEngine.GetCostModification(1, other, other.PlayerTemplate.CardName, "猎魔人", "现身"),
                "非【梦境行者】牌现身不得减费");
            Assert.AreEqual(0, g.EffectEngine.GetCostModification(2, dw, dw.PlayerTemplate.CardName, "梦境行者", "打出"),
                "对手打出【梦境行者】牌不得享受本方减费");

            // 来源离场后减费立即撤销
            g.ZoneManager.MoveToGraveyard(bh047, 1);
            Assert.AreEqual(0, g.EffectEngine.GetCostModification(1, dw, dw.PlayerTemplate.CardName, "梦境行者", "打出"),
                "来源离场后打出减费必须撤销");
            Assert.AreEqual(0, g.EffectEngine.GetCostModification(1, dw, dw.PlayerTemplate.CardName, "梦境行者", "现身"),
                "来源离场后现身减费必须撤销");
        }

        [Scenario("SCN-BH047-REAL-DREAMWALKER-PLAY-AND-REVEAL-DISCOUNT")]
        public void TestBH047_本方梦境行者实际打出付款与付费现身各减一_来源离场恢复()
        {
            foreach (bool sourceRemains in new[] { true, false })
            {
                var g = NewGame();
                string area = JzWmFixture.Area(g);
                var source = BtFixture.Hand(g, "BH047_shimianzhenghuanzhehuzhuzu");
                Assert.IsTrue(g.TurnManager.PlayCard(1, source.UID, targetUid: area), g.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(g);
                if (!sourceRemains) g.CardManager.MoveCardToGraveyard(source);
                int expected = sourceRemains ? 1 : 2;
                var play = BtFixture.Hand(g, "BH049_mitulaozhe");
                var reveal = BtFixture.Hand(g, "BH049_mitulaozhe");
                g.TurnManager.PriorityPlayerId = 1;
                int beforePlay = g.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(g.TurnManager.PlayCard(1, play.UID, targetUid: area), g.TurnManager.LastPlayDenyReason);
                Assert.AreEqual(beforePlay - expected, g.PlayerManager.GetAvailableMana(1));
                JzWmFixture.Settle(g);
                g.TurnManager.PriorityPlayerId = 1;
                Assert.IsTrue(g.TurnManager.DeployCovert(1, reveal.UID, area));
                int beforeReveal = g.PlayerManager.GetAvailableMana(1);
                g.TurnManager.PriorityPlayerId = 1;
                Assert.IsTrue(g.TurnManager.RevealCovert(1, reveal.UID));
                Assert.AreEqual(beforeReveal - expected, g.PlayerManager.GetAvailableMana(1));
                JzWmFixture.Settle(g);
                Assert.IsFalse(reveal.IsCovert);
            }
        }

        // ==================== 7. BH052 头狼灰霜 ====================

        [Scenario("SCN-BH052-SECRET-GRANTS-MANEUVER")]
        public void TestBH052_隐秘机动随秘社标志切换并经运行期模板收集()
        {
            var g = NewGame();
            string a0 = JzWmFixture.Area(g, 0);
            var tmpl = LoadBh("BH052_toulanghuishuang");
            Assert.IsFalse(tmpl.HasUnconditionalInherentKeyword("机动"),
                "【隐秘】机动带有前提，不应算无条件固有词条");

            var wolf = JzWmFixture.Field(g, tmpl, 1, 0);
            g.EffectEngine.RegisterPersistent(wolf);

            Assert.IsFalse(wolf.HasActiveKeyword("机动"), "无【隐秘】标志时不应具有机动");
            var noMarkTriggers = CollectTriggers(g, GameEvent.ManeuverTrigger, new TriggerContext
            {
                TriggeringPlayerId = 1,
                TargetAreaId = a0,
            }, wolf);
            Assert.AreEqual(0, noMarkTriggers.Count, "无【隐秘】标志时不得收集机动触发");

            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsTrue(wolf.HasActiveKeyword("机动"), "有【隐秘】标志时应获得机动关键字");
            var withMarkTriggers = CollectTriggers(g, GameEvent.ManeuverTrigger, new TriggerContext
            {
                TriggeringPlayerId = 1,
                TargetAreaId = a0,
            }, wolf);
            Assert.AreEqual(1, withMarkTriggers.Count, "有【隐秘】标志时应由 RuntimeTriggerTemplates 合成 1 条机动触发");
            Assert.IsTrue(withMarkTriggers[0].IsAreaTarget, "合成的机动触发应标记为地区目标");

            string destination = JzWmFixture.Area(g, 1);
            var gate = TestGateway.InstallAny(g, new PendingGateway());
            g.TurnManager.EnterPhase(TurnManager.TurnPhase.PreCombat);
            var request = gate.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, request?.RequestKind);
            Assert.IsFalse(request.OptionUids.Contains(a0));
            Assert.IsTrue(request.OptionUids.Contains(destination));
            gate.AnswerAt(0, destination);
            JzWmFixture.Settle(g);
            Assert.AreEqual(destination, wolf.ZoneDetailId);

            CouncilMarks.Remove(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsFalse(wolf.HasActiveKeyword("机动"), "移除【隐秘】标志后立刻失去机动");
            var afterRemove = CollectTriggers(g, GameEvent.ManeuverTrigger, new TriggerContext
            {
                TriggeringPlayerId = 1,
                TargetAreaId = a0,
            }, wolf);
            Assert.AreEqual(0, afterRemove.Count, "标志移除后不得再收集机动触发");
        }

        [Scenario("SCN-BH052-EQUIPMENT-ATTACHMENT-DENIED")]
        public void TestBH052_不能被装备结附但允许非装备附属()
        {
            var g = NewGame();
            var tmpl = LoadBh("BH052_toulanghuishuang");
            var wolf = JzWmFixture.Field(g, tmpl, 1, 0);
            g.EffectEngine.RegisterPersistent(wolf);
            Assert.IsTrue(wolf.HasStaticFlag(StaticKind.CannotBeAttached), "应登记 CannotBeAttached 静止标记");

            var equip = g.CardManager.CreateCardInstance(AttachmentProbe("bh052-equip", 1, "装备"), 1);
            var status = g.CardManager.CreateCardInstance(AttachmentProbe("bh052-status", 1, "状态"), 1);
            g.ZoneManager.MoveToHand(equip, 1);
            g.ZoneManager.MoveToHand(status, 1);

            Assert.IsTrue(EffectEngine.IsAttachmentBlocked(equip, wolf), "装备类附属必须被拦截");
            Assert.IsFalse(g.CardManager.IsLegalPlayTarget(equip, wolf), "装备类附属打出门禁应返回 false");
            Assert.IsFalse(EffectEngine.IsAttachmentBlocked(status, wolf), "非装备附属（状态）应被放行");
            Assert.IsTrue(g.CardManager.IsLegalPlayTarget(status, wolf), "非装备附属打出门禁应返回 true");
            Assert.IsFalse(g.TurnManager.PlayCard(1, equip.UID, targetCardUid: wolf.UID));
            Assert.AreEqual(CardZone.Hand, equip.CurrentZone);
            Assert.IsTrue(g.TurnManager.PlayCard(1, status.UID, targetCardUid: wolf.UID), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            Assert.AreEqual(wolf, status.AttachedTo);
        }

        [Scenario("SCN-BH052-REVEAL-WOLVES-AND-LIVE-LOCAL-SCALE")]
        public void TestBH052_现身生成两只野狼并按本地区其他本方狼缩放黑眼与防御()
        {
            var g = NewGame();
            string a0 = JzWmFixture.Area(g, 0);
            var tmpl = LoadBh("BH052_toulanghuishuang");

            // 暗藏进场到地区 0，然后现身触发生成 2 只 TK013_yelang
            var alpha = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(alpha, 1);
            Assert.IsTrue(g.TurnManager.DeployCovert(1, alpha.UID, a0));
            JzWmFixture.Settle(g);
            g.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(g.TurnManager.RevealCovert(1, alpha.UID), "头狼灰霜现身应成功");
            JzWmFixture.Settle(g);
            Assert.AreEqual(2, CountTokensInArea(g, a0, "TK013_yelang", 1),
                "现身触发应在本地区生成 2 只本方野狼指示物（TK013_yelang）");

            // 加入干扰项（敌方狼、外地区本方狼、同地区暗藏本方狼）均不得计入
            JzWmFixture.Field(g, CharacterProbe("bh052-enemy-wolf", subs: new[] { "狼" }), 2, 0);
            JzWmFixture.Field(g, CharacterProbe("bh052-far-wolf", subs: new[] { "狼" }), 1, 1);
            var covertWolf = JzWmFixture.Field(g, CharacterProbe("bh052-covert-wolf", subs: new[] { "狼" }), 1, 0);
            covertWolf.SetCovert(true);

            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(2, alpha.CurrentInvestigation,
                "应只计入本地区 2 只正面其他本方狼（排除自身/敌方/外地区/暗藏），调查 0 → 2");
            Assert.IsTrue(alpha.HasIcon("黑眼"), "应同步授予［黑眼］图标");
            Assert.AreEqual(3, alpha.CurrentDefense, "防御力应为印刷 1 + 2 = 3");

            // 移走一只野狼后缩放实时回落为 N=1
            var spawnedWolf = g.ZoneManager.GetZoneCards(CardZone.AreaZone, 1, a0)
                .First(c => c.PlayerTemplate?.UID == "TK013_yelang");
            g.ZoneManager.MoveToGraveyard(spawnedWolf, 1);
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(1, alpha.CurrentInvestigation, "剩 1 只其他本方狼时调查应回落为 1");
            Assert.AreEqual(2, alpha.CurrentDefense, "剩 1 只其他本方狼时防御力应回落为 1 + 1 = 2");
        }
    }
}
