using System.Collections.Generic;
using System.Linq;
using Cards.Effects.PlayerCards.BH;
using Cards.Effects.PlayerCards.BQ;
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
    /// 【BQ 批 4A（T-IMPL-BQ-B3a）·附属与光环规则齐备批 6 卡及 4 项共享引擎原语单元测试】
    /// 覆盖：`BQ017 星野葵`、`BQ030 裁定官`、`BQ035 幽冥骑士`、`BQ036 菲尼克斯`、`BH042 威廉夫妇`、`MSBQ03 圣甲虫药业`。
    /// 全部用例走真实触发/网关/结算路径，禁止使用首项兜底应答，多候选窗显式指定非首候选 UID。
    /// </summary>
    public class BqFourthBatchATests : TestRunner
    {
        private static void RegisterAllEffects()
        {
            Cards.Effects.AllEffects.RegisterAll();
            BQEffects.RegisterAll();
            BHEffects.RegisterAll();
        }

        private static GameInitializer NewGame(int areas = 3, bool seedAssets = true)
        {
            RegisterAllEffects();
            var g = new GameInitializer { DebugSeed = 20261206 };
            g.InitializeAll();
            g.StartMatch();
            g.PlayerActionService.SetupInitialAreas(areas);
            g.TurnManager.SetTriggerView(new EnterAllTriggerView());
            if (seedAssets)
            {
                for (int pid = 1; pid <= 2; pid++)
                {
                    for (int i = 0; i < 8; i++)
                    {
                        var t = JzWmFixture.Probe($"bq4a-asset-{pid}-{i}");
                        foreach (CardColor c in System.Enum.GetValues(typeof(CardColor))) t.Colors.Add(c);
                        t.MagicDomains.Add(MagicDomain.Mind);
                        t.MagicDomains.Add(MagicDomain.Star);
                        t.MagicDomains.Add(MagicDomain.Death);
                        t.MagicDomains.Add(MagicDomain.Blood);
                        var inst = g.CardManager.CreateCardInstance(t, pid);
                        g.ZoneManager.MoveToAsset(inst, pid);
                    }
                }
            }
            g.TurnManager.FirstPlayerId = 1;
            g.PlayerManager.SetFirstPlayer(1);
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            g.TurnManager.PriorityPlayerId = 1;
            return g;
        }

        private static PlayerCardData LoadPlayer(string pack, string uid)
        {
            RegisterAllEffects();
            var t = ResourceLoader.Load<PlayerCardData>($"res://Cards/Data/PlayerCards/{pack}/{uid}.tres");
            Assert.IsNotNull(t, $"应加载玩家卡模板：{pack}/{uid}");
            CardEffectFactory.EnsureEffects(t);
            return t;
        }

        private static CouncilCardData LoadCouncil(string pack, string uid)
        {
            var t = ResourceLoader.Load<CouncilCardData>($"res://Cards/Data/CouncilCards/{pack}/{uid}.tres");
            Assert.IsNotNull(t, $"应加载秘社卡模板：{pack}/{uid}");
            return t;
        }

        private static CardInstance PutCouncil(GameInitializer g, CouncilCardData tmpl, int pid)
        {
            g.ZoneManager.ClearCouncilZone(pid);
            var c = g.CardManager.CreateCardInstance(tmpl, pid);
            g.ZoneManager.MoveToCouncil(c, pid);
            return c;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            var e = tmpl?.EffectDataList?.FirstOrDefault(x => x != null && x.EffectId == effectId);
            Assert.IsNotNull(e, $"模板 {tmpl?.UID} 应包含效果 {effectId}");
            return e;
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

        private static void ClearGraveyards(GameInitializer g)
        {
            for (int pid = 1; pid <= 2; pid++)
            {
                foreach (var c in new List<CardInstance>(g.ZoneManager.GetZoneCards(CardZone.Graveyard, pid)))
                    g.ZoneManager.MoveToDeckBottom(c, pid, false);
            }
        }

        private static CardInstance PutOnDeckTop(GameInitializer g, int pid, PlayerCardData tmpl)
        {
            var c = g.CardManager.CreateCardInstance(tmpl, pid);
            g.ZoneManager.MoveToDeckTop(c, pid, toTop: true);
            return c;
        }

        private static PlayerCardData MakeChar(
            string uid,
            string cardName = null,
            int cost = 1,
            int defense = 3,
            string subCardName = "",
            params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = cardName ?? uid,
                SubCardName = subCardName ?? "",
                Cost = cost,
                Defense = defense,
                CategoryFlag = CardCategory.Character,
                _effectsInjected = true,
            };
            t.Colors.Add(CardColor.Brown);
            foreach (var s in subs) t.SubCategories.Add(s);
            return t;
        }

        private static PlayerCardData MakeSorcery(string uid, string cardName = null, int cost = 1)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = cardName ?? uid,
                Cost = cost,
                Defense = -1,
                CategoryFlag = CardCategory.Sorcery,
                _effectsInjected = true,
            };
            t.Colors.Add(CardColor.Brown);
            return t;
        }

        private static PlayerCardData MakeAttachment(
            string uid,
            string cardName = null,
            TargetKind attachTarget = TargetKind.Character,
            string subCardName = "",
            params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = cardName ?? uid,
                SubCardName = subCardName ?? "",
                Cost = 1,
                Defense = -1,
                CategoryFlag = CardCategory.Attachment,
                _effectsInjected = true,
            };
            t.Colors.Add(CardColor.Brown);
            foreach (var s in subs) t.SubCategories.Add(s);
            t.TargetRules = new Array<TargetRule> { TargetRule.Make(attachTarget) };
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

        // ==================== 1. BQ017 星野葵 ====================

        [Scenario("SCN-BQ017-OWN-GRAVE-EQUIPMENT-WITHOUT-EXPOSURE")]
        public void TestBQ017_进场无暴露从墓地固定结附装备至自身_有暴露或非装备武器不触发()
        {
            // 分支 A：本方秘社有【暴露】→ 进场不弹窗不结附
            {
                var g = NewGame();
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                ClearHandsAndDecks(g);
                ClearGraveyards(g);

                CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Exposed, 1);
                var equip = g.CardManager.CreateCardInstance(MakeAttachment("bq017-eq-blocked", "铁甲", TargetKind.Character, "", "装备"), 1);
                g.ZoneManager.MoveToGraveyard(equip, 1);

                var bq017Tmpl = LoadPlayer("BQ", "BQ017_xingyekui");
                JzWmFixture.Field(g, bq017Tmpl, 1, 0);
                JzWmFixture.Settle(g);

                Assert.AreEqual(0, gw.CountOf(ChoiceRequest.Kind.SelectZoneCard), "本方秘社有【暴露】时不得触发墓地结附");
                Assert.AreEqual(CardZone.Graveyard, equip.CurrentZone, "有【暴露】时墓地装备应留在墓地");
            }

            // 分支 B：本方秘社无【暴露】→ 仅装备/武器附属为合法候选，显式选第 2 张直接结附星野葵且不弹宿主选择窗
            {
                var g = NewGame();
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                ClearHandsAndDecks(g);
                ClearGraveyards(g);

                var statusAtt = g.CardManager.CreateCardInstance(MakeAttachment("bq017-status", "诅咒印记", TargetKind.Character, "", "状态"), 1);
                var enemyEquip = g.CardManager.CreateCardInstance(MakeAttachment("bq017-enemy-eq", "敌方盾", TargetKind.Character, "", "装备"), 2);
                var equip1 = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ022_hejinzhihu"), 1);
                var weapon2 = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ110_M16buqiang"), 1);
                g.ZoneManager.MoveToGraveyard(statusAtt, 1);
                g.ZoneManager.MoveToGraveyard(enemyEquip, 2);
                g.ZoneManager.MoveToGraveyard(equip1, 1);
                g.ZoneManager.MoveToGraveyard(weapon2, 1);

                var bq017Tmpl = LoadPlayer("BQ", "BQ017_xingyekui");
                var aoi = JzWmFixture.Field(g, bq017Tmpl, 1, 0);

                var req = gw.PendingRequestAt(0);
                Assert.IsNotNull(req, "无【暴露】且墓地有合格装备/武器时应弹出墓地选目标窗");
                Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, req.RequestKind);
                Assert.AreEqual(2, req.OptionUids.Count, "仅本方墓地中的装备/武器附属应入候选（排除状态与敌方墓地）");
                Assert.IsTrue(req.OptionUids.Contains(equip1.UID));
                Assert.IsTrue(req.OptionUids.Contains(weapon2.UID));

                // 显式选第 2 个候选（M16步枪）
                gw.AnswerAt(0, weapon2.UID);
                JzWmFixture.Settle(g);

                Assert.AreEqual(0, gw.CountOf(ChoiceRequest.Kind.SelectTarget), "固定结附于星野葵不得弹出额外选宿主窗");
                Assert.AreEqual(CardZone.AttachedZone, weapon2.CurrentZone, "选中的武器应进入附属区");
                Assert.IsTrue(ReferenceEquals(weapon2.AttachedTo, aoi), "武器应直接结附于星野葵上");
                Assert.IsTrue(aoi.AttachedCards.Contains(weapon2));
                Assert.AreEqual(CardZone.Graveyard, equip1.CurrentZone, "未选中的装备应留在墓地");
            }
        }

        [Scenario("SCN-BQ017-OLD-ENTER-SOURCE-CANNOT-ATTACH")]
        public void TestBQ017_进场触发版本锁保护_结算前离场不结附()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            ClearHandsAndDecks(g);
            ClearGraveyards(g);

            var weapon = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ110_M16buqiang"), 1);
            g.ZoneManager.MoveToGraveyard(weapon, 1);

            var aoi = JzWmFixture.Field(g, LoadPlayer("BQ", "BQ017_xingyekui"), 1, 0);
            var req = gw.PendingRequestAt(0);
            Assert.IsNotNull(req);
            gw.AnswerAt(0, weapon.UID);

            // 结算前星野葵回手（版本变更）
            g.ZoneManager.MoveToHand(aoi, 1);
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.Graveyard, weapon.CurrentZone, "星野葵离场（版本变更）后，不得将墓地武器结附到已离场来源");
            Assert.IsNull(weapon.AttachedTo);
        }

        [Scenario("SCN-BQ017-QUICK-BARRIER")]
        public void TestBQ017_快速行动1横置自身获屏障直到回合结束_版本锁保护()
        {
            // 分支 A：正常发动与结算，回合结束撤销屏障
            {
                var g = NewGame();
                TestGateway.Install(g, new AutoAnswerGateway());
                var tmpl = LoadPlayer("BQ", "BQ017_xingyekui");
                var quick = FindEffect(tmpl, "BQ017_2_QuickTapGainBarrier");
                var aoi = JzWmFixture.Field(g, tmpl, 1, 0);

                int manaBefore = g.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(g.EffectEngine.ActivateAbility(aoi, quick, null), "快速行动1 应可发动");
                Assert.AreEqual(manaBefore - 1, g.PlayerManager.GetAvailableMana(1), "发动应扣除 1 点费用");
                Assert.IsFalse(aoi.IsTapped, "横置星野葵写在冒号后属于效果而非发动代价，入栈前不应提前横置");
                Assert.IsFalse(TargetValidity.IsBarrierBlocking(aoi, 2), "入堆叠时尚未获得屏障");

                JzWmFixture.Settle(g);
                Assert.IsTrue(aoi.IsTapped, "结算后星野葵应被横置");
                Assert.IsTrue(TargetValidity.IsBarrierBlocking(aoi, 2), "结算后获得的屏障应拦截敌方取目标");
                Assert.IsFalse(TargetValidity.IsBarrierBlocking(aoi, 1), "屏障不拦截本方取目标");

                g.EffectEngine.ExpireTurnEndEffects(g.TurnManager.TurnCount);
                Assert.IsFalse(TargetValidity.IsBarrierBlocking(aoi, 2), "回合结束后屏障必须自动撤销");
            }

            // 分支 B：版本锁保护——结算前离场不授予屏障
            {
                var g = NewGame();
                TestGateway.Install(g, new AutoAnswerGateway());
                var tmpl = LoadPlayer("BQ", "BQ017_xingyekui");
                var quick = FindEffect(tmpl, "BQ017_2_QuickTapGainBarrier");
                var aoi = JzWmFixture.Field(g, tmpl, 1, 0);

                Assert.IsTrue(g.EffectEngine.ActivateAbility(aoi, quick, null));
                g.ZoneManager.MoveToHand(aoi, 1);
                JzWmFixture.Settle(g);
                Assert.IsFalse(aoi.IsTapped, "来源离场变更版本后不横置");
                Assert.IsFalse(TargetValidity.IsBarrierBlocking(aoi, 2), "来源离场变更版本后不授予屏障");
            }
        }

        // ==================== 2. BQ030 裁定官 ====================

        [Scenario("SCN-BQ030-ACTUAL-ATTACHMENT-TO-FRIENDLY-CHARACTER-DRAWS")]
        public void TestBQ030_附属结附于本方角色触发抓牌_含敌方附属与自身_排除地区秘社敌方与暗藏()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());
            ClearHandsAndDecks(g);

            var draw1 = PutOnDeckTop(g, 1, MakeChar("bq030-draw1"));
            var draw2 = PutOnDeckTop(g, 1, MakeChar("bq030-draw2"));
            var draw3 = PutOnDeckTop(g, 1, MakeChar("bq030-draw3"));

            var arbiter = JzWmFixture.Field(g, LoadPlayer("BQ", "BQ030_caidingguan"), 1, 0);
            var ally = JzWmFixture.Field(g, MakeChar("bq030-ally"), 1, 1);
            var enemy = JzWmFixture.Field(g, MakeChar("bq030-enemy"), 2, 0);
            var covertAlly = JzWmFixture.Field(g, MakeChar("bq030-covert"), 1, 0);
            covertAlly.SetCovert(true);
            var p1Council = CouncilMarks.GetCouncil(g.ZoneManager, 1);

            // 反例 1：结附于地区（host == null）→ 不触发
            var areaAtt = g.CardManager.CreateCardInstance(MakeAttachment("bq030-area-att", "地区附属", TargetKind.Area), 1);
            g.ZoneManager.AttachAndRegister(areaAtt, null, JzWmFixture.Area(g, 0));
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, g.CardManager.GetHandCardsByOwner(1).Count, "结附于地区不得触发裁定官抓牌");

            // 反例 2：结附于本方秘社 → 不触发
            var councilAtt = g.CardManager.CreateCardInstance(MakeAttachment("bq030-council-att", "秘社附属", TargetKind.Council), 1);
            g.ZoneManager.AttachAndRegister(councilAtt, p1Council, "");
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, g.CardManager.GetHandCardsByOwner(1).Count, "结附于秘社不得触发裁定官抓牌");

            // 反例 3：结附于敌方角色 → 不触发
            var onEnemyAtt = g.CardManager.CreateCardInstance(MakeAttachment("bq030-enemy-att", "诅咒", TargetKind.Character), 1);
            g.ZoneManager.AttachAndRegister(onEnemyAtt, enemy);
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, g.CardManager.GetHandCardsByOwner(1).Count, "结附于敌方角色不得触发裁定官抓牌");

            // 反例 4：结附于暗藏者 → 不触发
            var onCovertAtt = g.CardManager.CreateCardInstance(MakeAttachment("bq030-covert-att", "假附属", TargetKind.Character), 1);
            g.ZoneManager.AttachAndRegister(onCovertAtt, covertAlly);
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, g.CardManager.GetHandCardsByOwner(1).Count, "结附于暗藏者不得触发裁定官抓牌");

            // 正例 1：本方附属结附于本方其他角色 → 抓 1 张
            var allyAtt = g.CardManager.CreateCardInstance(MakeAttachment("bq030-ally-att", "长剑", TargetKind.Character), 1);
            g.ZoneManager.AttachAndRegister(allyAtt, ally);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, g.CardManager.GetHandCardsByOwner(1).Count, "本方附属结附于本方角色应触发裁定官抓 1 张牌");
            Assert.AreEqual(CardZone.Hand, draw3.CurrentZone);

            // 正例 2：敌方附属结附于裁定官自身（也是本方角色）→ 再抓 1 张
            var enemyDebuff = g.CardManager.CreateCardInstance(MakeAttachment("bq030-enemy-debuff", "枷锁", TargetKind.Character), 2);
            g.ZoneManager.AttachAndRegister(enemyDebuff, arbiter);
            JzWmFixture.Settle(g);
            Assert.AreEqual(2, g.CardManager.GetHandCardsByOwner(1).Count, "敌方附属结附于本方角色（含裁定官自身）同样应触发抓 1 张牌");
            Assert.AreEqual(CardZone.Hand, draw2.CurrentZone);

            // 反例 5：裁定官暗藏（背面）时，附属结附于本方角色不触发
            arbiter.SetCovert(true);
            var allyAtt2 = g.CardManager.CreateCardInstance(MakeAttachment("bq030-ally-att2", "披风", TargetKind.Character), 1);
            g.ZoneManager.AttachAndRegister(allyAtt2, ally);
            JzWmFixture.Settle(g);
            Assert.AreEqual(2, g.CardManager.GetHandCardsByOwner(1).Count, "裁定官处于暗藏态时不得触发");
            Assert.AreEqual(CardZone.Deck, draw1.CurrentZone);
        }

        // ==================== 3. BQ035 幽冥骑士 ====================

        [Scenario("SCN-BQ035-FRIENDLY-VAMPIRE-ATTACHMENT-AURAS-AND-LIFECYCLE")]
        public void TestBQ035_固有机动与威名不双触发_且光环按鲜血与装备武器授予本方吸血鬼()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());
            string a0 = JzWmFixture.Area(g, 0);

            var knight = JzWmFixture.Field(g, LoadPlayer("BQ", "BQ035_youmingqishi"), 1, 0);
            var vampA = JzWmFixture.Field(g, MakeChar("bq035-vampA", "吸血鬼A", subs: new[] { "吸血鬼" }), 1, 0);
            var vampB = JzWmFixture.Field(g, MakeChar("bq035-vampB", "吸血鬼B", subs: new[] { "吸血鬼" }), 1, 0);
            var humanC = JzWmFixture.Field(g, MakeChar("bq035-humanC", "人类C", subs: new[] { "人类" }), 1, 0);
            var enemyVamp = JzWmFixture.Field(g, MakeChar("bq035-enemyVamp", "敌方吸血鬼", subs: new[] { "吸血鬼" }), 2, 0);

            Assert.IsTrue(knight.HasActiveKeyword("机动"), "幽冥骑士应固有机动");
            Assert.IsTrue(knight.HasActiveKeyword("威名"), "幽冥骑士应固有威名");
            Assert.IsFalse(vampA.HasActiveKeyword("机动"), "未结附鲜血的吸血鬼不应获得机动");
            Assert.IsFalse(vampB.HasActiveKeyword("威名"), "未结附装备/武器的吸血鬼不应获得威名");

            // 结附「鲜血」到 vampA、humanC、enemyVamp 与幽冥骑士自身
            var bloodA = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ040_xianxue"), 1);
            var bloodKnight = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ040_xianxue"), 1);
            var bloodHuman = g.CardManager.CreateCardInstance(MakeAttachment("bq035-blood-h", "鲜血", TargetKind.Character), 1);
            var bloodEnemy = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ040_xianxue"), 2);
            g.ZoneManager.AttachAndRegister(bloodA, vampA);
            g.ZoneManager.AttachAndRegister(bloodKnight, knight);
            g.ZoneManager.AttachAndRegister(bloodHuman, humanC);
            g.ZoneManager.AttachAndRegister(bloodEnemy, enemyVamp);

            Assert.IsTrue(vampA.HasActiveKeyword("机动"), "结附名为「鲜血」附属的本方吸血鬼应获得机动");
            Assert.IsFalse(vampA.HasActiveKeyword("威名"), "鲜血并非装备或武器，不应授予威名");
            Assert.IsFalse(humanC.HasActiveKeyword("机动"), "非吸血鬼本方角色即使结附鲜血也不得获得机动");
            Assert.IsFalse(enemyVamp.HasActiveKeyword("机动"), "敌方吸血鬼不得吃本方幽冥骑士光环");

            // 结附武器到 vampB 与幽冥骑士自身；结附装备到 humanC
            var weaponB = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ110_M16buqiang"), 1);
            var weaponKnight = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ110_M16buqiang"), 1);
            var equipHuman = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ022_hejinzhihu"), 1);
            g.ZoneManager.AttachAndRegister(weaponB, vampB);
            g.ZoneManager.AttachAndRegister(weaponKnight, knight);
            g.ZoneManager.AttachAndRegister(equipHuman, humanC);

            Assert.IsTrue(vampB.HasActiveKeyword("威名"), "结附武器附属的本方吸血鬼应获得威名");
            Assert.IsFalse(vampB.HasActiveKeyword("机动"), "未结附鲜血不应获得机动");
            Assert.IsFalse(humanC.HasActiveKeyword("威名"), "非吸血鬼角色即使结附装备也不得获得威名");

            // 校验触发收集：幽冥骑士自身不双触发，被授予的 vampA/vampB 各精确收集 1 条运行期合成触发
            var maneuverList = CollectTriggers(g, GameEvent.ManeuverTrigger, new TriggerContext { TargetAreaId = a0 }, knight, vampA, vampB);
            Assert.AreEqual(1, maneuverList.Count(t => ReferenceEquals(t.Source, knight)), "幽冥骑士固有机动即使自受鲜血光环也不得双触发");
            Assert.AreEqual(1, maneuverList.Count(t => ReferenceEquals(t.Source, vampA)), "获得机动的吸血鬼 A 应通过运行期合成收集 1 条机动触发");
            Assert.AreEqual(0, maneuverList.Count(t => ReferenceEquals(t.Source, vampB)), "无鲜血的吸血鬼 B 不应收集机动触发");

            var combatWonList = CollectTriggers(g, GameEvent.OnCombatWon,
                new TriggerContext { TargetAreaId = a0, TriggeringPlayerId = 1 }, knight, vampA, vampB);
            Assert.AreEqual(1, combatWonList.Count(t => ReferenceEquals(t.Source, knight)), "幽冥骑士固有威名即使自受武器光环也不得双触发");
            Assert.AreEqual(1, combatWonList.Count(t => ReferenceEquals(t.Source, vampB)), "获得威名的吸血鬼 B 应通过运行期合成收集 1 条威名触发");
            Assert.AreEqual(0, combatWonList.Count(t => ReferenceEquals(t.Source, vampA)), "无装备/武器的吸血鬼 A 不应收集威名触发");

            // 附属脱离 → 对应关键词实时撤销
            g.ZoneManager.MoveToGraveyard(bloodA, 1);
            Assert.IsFalse(vampA.HasActiveKeyword("机动"), "鲜血脱离后吸血鬼 A 必须立即失去机动");
            g.ZoneManager.MoveToGraveyard(weaponB, 1);
            Assert.IsFalse(vampB.HasActiveKeyword("威名"), "武器脱离后吸血鬼 B 必须立即失去威名");

            // 重新结附装备并令幽冥骑士离场 → 光环立即撤销
            var equipB = g.CardManager.CreateCardInstance(LoadPlayer("BQ", "BQ022_hejinzhihu"), 1);
            g.ZoneManager.AttachAndRegister(equipB, vampB);
            Assert.IsTrue(vampB.HasActiveKeyword("威名"), "结附装备附属的本方吸血鬼应获得威名");
            g.ZoneManager.MoveToGraveyard(knight, 1);
            Assert.IsFalse(vampB.HasActiveKeyword("威名"), "幽冥骑士离场后光环授予的威名必须撤销");
        }

        [Scenario("SCN-BQ035-TRANSFORMED-BLOOD-GRANTS-MANEUVER")]
        public void TestBQ035_变形为鲜血的附属同样命中鲜血机动光环()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());

            JzWmFixture.Field(g, LoadPlayer("BQ", "BQ035_youmingqishi"), 1, 0);
            var vamp = JzWmFixture.Field(g, MakeChar("bq035-vamp-jc028", "吸血鬼", subs: new[] { "吸血鬼" }), 1, 0);

            // 模拟 JC028 鲜血奴仆变形为名为「鲜血」的附属（模板名非「鲜血」，实例 NameOverride="鲜血"）
            var servant = g.CardManager.CreateCardInstance(MakeChar("bq035-servant", "鲜血奴仆"), 1);
            servant.ApplyFormOverride(CardCategory.Attachment, "鲜血", true, true, null);
            g.ZoneManager.AttachAndRegister(servant, vamp);

            Assert.IsTrue(vamp.HasActiveKeyword("机动"), "通过实例形态改名为「鲜血」的附属同样应满足名称:鲜血光环");
        }

        // ==================== 4. BQ036 菲尼克斯 ====================

        [Scenario("SCN-BQ036-PAID-REVEAL-TOP-SIX-SHOW-HAND-OR-ZERO")]
        public void TestBQ036_现身触发顶6寻任意数量装备武器状态附属展示置手_支持多选非首项与零选()
        {
            // 分支 A：顶 6 中有 3 张合格附属（装备/武器/状态）+ 3 张不合格牌，第 7 张武器在范围外；显式选非首 2 张
            {
                var g = NewGame();
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                ClearHandsAndDecks(g);

                var outOfRangeWeapon = PutOnDeckTop(g, 1, MakeAttachment("bq036-w7", "范围外步枪", TargetKind.Character, "", "武器"));
                var missSorcery = PutOnDeckTop(g, 1, MakeSorcery("bq036-miss-sorc", "普通事务"));
                var missChar = PutOnDeckTop(g, 1, MakeChar("bq036-miss-char", "普通角色"));
                var missFacility = PutOnDeckTop(g, 1, MakeAttachment("bq036-miss-fac", "设施附属", TargetKind.Area, "", "设施"));
                var hitStatus = PutOnDeckTop(g, 1, MakeAttachment("bq036-hit-status", "狂热状态", TargetKind.Character, "", "状态"));
                var hitWeapon = PutOnDeckTop(g, 1, MakeAttachment("bq036-hit-weapon", "银刃", TargetKind.Character, "", "武器"));
                var hitEquip = PutOnDeckTop(g, 1, MakeAttachment("bq036-hit-equip", "护符", TargetKind.Character, "", "装备"));

                var phoenix = JzWmFixture.Field(g, LoadPlayer("BQ", "BQ036_feinikesi"), 1, 0);
                phoenix.SetCovert(true);
                Assert.IsTrue(g.TurnManager.RevealCovert(1, phoenix.UID), "菲尼克斯应成功付费现身");
                JzWmFixture.Settle(g);

                var req = gw.PendingRequestAt(0);
                Assert.IsNotNull(req, "现身触发应弹出牌库多选检索窗");
                Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, req.RequestKind);
                Assert.AreEqual(0, req.SelectMin, "『任意数量』下限应为 0");
                Assert.AreEqual(3, req.SelectCount, "顶 6 张中应恰有 3 张装备/武器/状态附属候选");
                Assert.AreEqual(3, req.OptionUids.Count);
                Assert.IsTrue(req.OptionUids.Contains(hitEquip.UID));
                Assert.IsTrue(req.OptionUids.Contains(hitWeapon.UID));
                Assert.IsTrue(req.OptionUids.Contains(hitStatus.UID));
                Assert.IsFalse(req.OptionUids.Contains(outOfRangeWeapon.UID), "第 7 张牌不得进入顶 6 候选");
                Assert.IsFalse(req.OptionUids.Contains(missFacility.UID), "设施附属不得入候选");

                // 显式选择第 2、第 3 候选（武器 + 状态），放弃第 1 候选（装备）
                gw.AnswerManyAt(0, hitWeapon.UID, hitStatus.UID);
                JzWmFixture.Settle(g);

                Assert.AreEqual(CardZone.Hand, hitWeapon.CurrentZone, "选中的武器应置入手牌");
                Assert.AreEqual(CardZone.Hand, hitStatus.CurrentZone, "选中的状态附属应置入手牌");
                Assert.AreEqual(CardZone.Deck, hitEquip.CurrentZone, "未选中的装备应洗回牌库");
                Assert.AreEqual(CardZone.Deck, outOfRangeWeapon.CurrentZone, "第 7 张牌应留在牌库");
                Assert.AreEqual(5, g.TurnManager.GetDeckOf(1).Count, "其余 5 张牌应均在牌库中");
            }

            // 分支 B：『任意数量』允许选 0 张，全部留在牌库
            {
                var g = NewGame();
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                ClearHandsAndDecks(g);

                var hitEquip = PutOnDeckTop(g, 1, MakeAttachment("bq036-zero-eq", "轻甲", TargetKind.Character, "", "装备"));
                var phoenix = JzWmFixture.Field(g, LoadPlayer("BQ", "BQ036_feinikesi"), 1, 0);
                phoenix.SetCovert(true);
                Assert.IsTrue(g.TurnManager.RevealCovert(1, phoenix.UID));
                JzWmFixture.Settle(g);

                var req = gw.PendingRequestAt(0);
                Assert.IsNotNull(req);
                Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, req.RequestKind);
                gw.AnswerManyAt(0); // 选 0 张
                JzWmFixture.Settle(g);

                Assert.AreEqual(0, g.CardManager.GetHandCardsByOwner(1).Count, "选 0 张时手牌应仍为空");
                Assert.AreEqual(CardZone.Deck, hitEquip.CurrentZone, "选 0 张时候选应洗回牌库");
            }
        }

        [Scenario("SCN-BQ036-SACRIFICE-FRIENDLY-HOST-ATTACHMENT-WIN-DUEL")]
        public void TestBQ036_行动1牺牲结附于本方角色的附属发起加2隐秘对抗_排除地区秘社与敌方()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            ClearHandsAndDecks(g);

            var tmpl = LoadPlayer("BQ", "BQ036_feinikesi");
            var act = FindEffect(tmpl, "BQ036_2_ActionSacrificeAttachedForDuel");
            var phoenix = JzWmFixture.Field(g, tmpl, 1, 0);
            var ally = JzWmFixture.Field(g, MakeChar("bq036-ally", "本方队友"), 1, 0);
            var enemy = JzWmFixture.Field(g, MakeChar("bq036-enemy", "敌方角色"), 2, 0);
            var p1Council = CouncilMarks.GetCouncil(g.ZoneManager, 1);

            // 放 4 类不合法附属：地区附属 / 秘社附属 / 结附于敌方角色的本方附属 / 结附于本方角色的敌方附属
            var areaAtt = g.CardManager.CreateCardInstance(MakeAttachment("bq036-area-att", "地区设施", TargetKind.Area), 1);
            var councilAtt = g.CardManager.CreateCardInstance(MakeAttachment("bq036-council-att", "秘社徽记", TargetKind.Council), 1);
            var onEnemyAtt = g.CardManager.CreateCardInstance(MakeAttachment("bq036-on-enemy", "敌身诅咒", TargetKind.Character), 1);
            var enemyOwnedOnAlly = g.CardManager.CreateCardInstance(MakeAttachment("bq036-enemy-owned", "敌方枷锁", TargetKind.Character), 2);
            g.ZoneManager.AttachAndRegister(areaAtt, null, JzWmFixture.Area(g, 0));
            g.ZoneManager.AttachAndRegister(councilAtt, p1Council, "");
            g.ZoneManager.AttachAndRegister(onEnemyAtt, enemy);
            g.ZoneManager.AttachAndRegister(enemyOwnedOnAlly, ally);

            Assert.AreEqual(0, g.EffectEngine.GetCardCostCandidates(phoenix, act.CardCost).Count,
                "地区附属、秘社附属、敌方宿主附属与敌方操控附属均不得进入代价候选");
            Assert.IsFalse(g.EffectEngine.ActivateAbility(phoenix, act, null, -1, null, null, null, null, new List<string> { areaAtt.UID }));
            Assert.IsFalse(g.EffectEngine.ActivateAbility(phoenix, act, null, -1, null, null, null, null, new List<string> { councilAtt.UID }));
            Assert.IsFalse(g.EffectEngine.ActivateAbility(phoenix, act, null, -1, null, null, null, null, new List<string> { onEnemyAtt.UID }));
            Assert.IsFalse(g.EffectEngine.ActivateAbility(phoenix, act, null, -1, null, null, null, null, new List<string> { enemyOwnedOnAlly.UID }));

            // 放 2 个合法附属（att1 在菲尼克斯自身、att2 在本方队友），显式选择牺牲第 2 个
            var att1 = g.CardManager.CreateCardInstance(MakeAttachment("bq036-valid-1", "护腕", TargetKind.Character), 1);
            var att2 = g.CardManager.CreateCardInstance(MakeAttachment("bq036-valid-2", "披风", TargetKind.Character), 1);
            g.ZoneManager.AttachAndRegister(att1, phoenix);
            g.ZoneManager.AttachAndRegister(att2, ally);

            var cands = g.EffectEngine.GetCardCostCandidates(phoenix, act.CardCost);
            Assert.AreEqual(2, cands.Count, "应收集到结附于本方角色上的 2 个本方附属");

            // 准备双方手牌进行隐秘对抗：P1 手牌 1 费（+2 加成后 = 3），P2 手牌 2 费（= 2）→ 靠 +2 获胜
            var p1CardA = g.CardManager.CreateCardInstance(MakeChar("bq036-p1-a", "P1低费A", cost: 0), 1);
            var p1CardB = g.CardManager.CreateCardInstance(MakeChar("bq036-p1-b", "P1低费B", cost: 1), 1);
            var p2CardA = g.CardManager.CreateCardInstance(MakeChar("bq036-p2-a", "P2中费A", cost: 2), 2);
            var p2CardB = g.CardManager.CreateCardInstance(MakeChar("bq036-p2-b", "P2中费B", cost: 2), 2);
            g.ZoneManager.MoveToHand(p1CardA, 1);
            g.ZoneManager.MoveToHand(p1CardB, 1);
            g.ZoneManager.MoveToHand(p2CardA, 2);
            g.ZoneManager.MoveToHand(p2CardB, 2);

            int manaBefore = g.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(phoenix, act, null, -1, null, null, null, null, new List<string> { att2.UID }),
                "牺牲合法附属应成功发动行动 1");
            Assert.AreEqual(manaBefore - 1, g.PlayerManager.GetAvailableMana(1), "应扣除 1 点费用");
            Assert.AreEqual(CardZone.Graveyard, att2.CurrentZone, "选中的第 2 个附属应在入栈前被牺牲入墓");
            Assert.AreEqual(CardZone.AttachedZone, att1.CurrentZone, "未选中的第 1 个附属应继续结附");

            JzWmFixture.Settle(g);
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, gw.PendingRequestAt(0)?.RequestKind);
            gw.AnswerAt(0, p1CardB.UID); // 显式选第 2 张（1 费 + 2 = 3）
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, gw.PendingRequestAt(0)?.RequestKind);
            gw.AnswerAt(0, p2CardB.UID); // 显式选第 2 张（2 费）

            var reward = gw.PendingRequestAt(0);
            Assert.IsNotNull(reward, "P1 凭借 +2 加成获胜，应弹出隐秘对抗奖励窗");
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, reward.RequestKind);
            Assert.AreEqual(1, reward.PlayerId, "胜者应为 P1");
            gw.AnswerAt(0, SecretDuelRule.OwnSecretOption);
            JzWmFixture.Settle(g);

            Assert.AreEqual(1, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret),
                "P1 赢得隐秘对抗并选择放置本方【隐秘】后，本方秘社应获得 1 枚【隐秘】");
        }

        // ==================== 5. BH042 威廉夫妇 ====================

        [Scenario("SCN-BH042-RENOWN-SINGLE-TRIGGER")]
        public void TestBH042_固有声望与隐秘撤回随标志开关()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());
            string a0 = JzWmFixture.Area(g, 0);

            var couple = JzWmFixture.Field(g, LoadPlayer("BH", "BH042_weilianfufu"), 1, 0);

            // 固有声望：关键字命中且势力对抗结束仅收集 1 条（不与运行期合成双触发）
            Assert.IsTrue(couple.HasActiveKeyword("声望"), "威廉夫妇应固有声望");
            var renownTriggers = CollectTriggers(g, GameEvent.OnPowerCombatEnded,
                new TriggerContext { TargetAreaId = a0, TriggeringPlayerId = 0 }, couple);
            Assert.AreEqual(1, renownTriggers.Count(t => ReferenceEquals(t.Source, couple)),
                "固有声望应精确收集 1 条触发，不得双触发");

            // 【隐秘】撤回：无隐秘标志时不具撤回，加标志后获得，移除标志后撤销
            Assert.IsFalse(couple.HasActiveKeyword("撤回"), "无【隐秘】标志时威廉夫妇不应具有撤回");
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsTrue(couple.HasActiveKeyword("撤回"), "本方秘社获得【隐秘】标志后威廉夫妇应获得撤回");

            CouncilMarks.Remove(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsFalse(couple.HasActiveKeyword("撤回"), "本方秘社移除【隐秘】标志后威廉夫妇应失去撤回");
        }

        [Scenario("SCN-BH042-SCARAB-AREA-ATTACHMENT-AURA")]
        public void TestBH042_地区圣甲虫产业附属获黑眼黑星并计入地区属性_排除秘社附属与敌方()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());
            string a1 = JzWmFixture.Area(g, 1);
            var p1Council = CouncilMarks.GetCouncil(g.ZoneManager, 1);

            var scarabArea = g.CardManager.CreateCardInstance(
                MakeAttachment("bh042-scarab-area", "病理化验室", TargetKind.Area, "圣甲虫产业", "设施"), 1);
            var scarabCouncil = g.CardManager.CreateCardInstance(
                MakeAttachment("bh042-scarab-council", "圣甲虫药业集团总部", TargetKind.Council, "圣甲虫产业", "设施"), 1);
            var otherArea = g.CardManager.CreateCardInstance(
                MakeAttachment("bh042-other-area", "普通设施", TargetKind.Area, "其他副名", "设施"), 1);
            var enemyScarabArea = g.CardManager.CreateCardInstance(
                MakeAttachment("bh042-enemy-scarab", "敌方化验室", TargetKind.Area, "圣甲虫产业", "设施"), 2);

            g.ZoneManager.AttachAndRegister(scarabArea, null, a1);
            g.ZoneManager.AttachAndRegister(scarabCouncil, p1Council, "");
            g.ZoneManager.AttachAndRegister(otherArea, null, a1);
            g.ZoneManager.AttachAndRegister(enemyScarabArea, null, a1);

            var (invBefore, batBefore, powBefore) = AreaStatsCalculator.GetAreaStats(g.ZoneManager, g.PlayerManager, a1, 1);
            Assert.AreEqual(0, invBefore);
            Assert.AreEqual(0, batBefore);
            Assert.AreEqual(0, powBefore);

            // 威廉夫妇进场（在地区 0，跨地区同样覆盖地区 1 的本方地区圣甲虫产业附属）
            var couple = JzWmFixture.Field(g, LoadPlayer("BH", "BH042_weilianfufu"), 1, 0);

            Assert.IsTrue(scarabArea.HasIcon("黑眼"), "本方地区圣甲虫产业附属应获得［黑眼］");
            Assert.IsTrue(scarabArea.HasIcon("黑星"), "本方地区圣甲虫产业附属应获得［黑星］");
            Assert.AreEqual(1, scarabArea.CurrentInvestigation, "［黑眼］应折算 +1 调查");
            Assert.AreEqual(1, scarabArea.CurrentPower, "［黑星］应折算 +1 势力");
            Assert.AreEqual(0, scarabArea.CurrentStrength, "按 .tres 原文不授予［黑刀］，战力应为 0");

            var (invAfter, batAfter, powAfter) = AreaStatsCalculator.GetAreaStats(g.ZoneManager, g.PlayerManager, a1, 1);
            Assert.AreEqual(1, invAfter, "AreaStatsCalculator 应将地区附属获得的［黑眼］计入地区调查合计");
            Assert.AreEqual(0, batAfter);
            Assert.AreEqual(1, powAfter, "AreaStatsCalculator 应将地区附属获得的［黑星］计入地区势力合计");

            // 排除检查
            Assert.AreEqual(0, scarabCouncil.CurrentInvestigation, "结附于秘社的圣甲虫产业附属不在地区上，不得获益");
            Assert.AreEqual(0, scarabCouncil.CurrentPower, "结附于秘社的圣甲虫产业附属不得获［黑星］");
            Assert.AreEqual(0, otherArea.CurrentInvestigation, "非圣甲虫产业副名的地区附属不得获益");
            Assert.AreEqual(0, enemyScarabArea.CurrentInvestigation, "敌方圣甲虫产业地区附属不得获益");

            // 威廉夫妇离场 → 立即撤销
            g.ZoneManager.MoveToGraveyard(couple, 1);
            Assert.AreEqual(0, scarabArea.CurrentInvestigation, "威廉夫妇离场后应撤销［黑眼］");
            Assert.AreEqual(0, scarabArea.CurrentPower, "威廉夫妇离场后应撤销［黑星］");
            var (invEnd, _, powEnd) = AreaStatsCalculator.GetAreaStats(g.ZoneManager, g.PlayerManager, a1, 1);
            Assert.AreEqual(0, invEnd);
            Assert.AreEqual(0, powEnd);
        }

        // ==================== 6. MSBQ03 圣甲虫药业 ====================

        [Scenario("SCN-MSBQ03-SCARAB-BLACK-STAR-COUNTS-ACTUAL-SEALED-CHARACTERS")]
        public void TestMSBQ03_持续光环按封印角色牌数动态授黑星并计入地区势力_含解封与非角色排除及与BH042叠加()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());
            string a0 = JzWmFixture.Area(g, 0);

            var msTmpl = LoadCouncil("BQ", "MSBQ03_shengjiachongyaoye");
            PutCouncil(g, msTmpl, 1);

            var lab = g.CardManager.CreateCardInstance(
                MakeAttachment("msbq03-lab", "废弃收容所", TargetKind.Area, "圣甲虫产业", "设施"), 1);
            var nonScarab = g.CardManager.CreateCardInstance(
                MakeAttachment("msbq03-other", "普通实验室", TargetKind.Area, "其他", "设施"), 1);
            g.ZoneManager.AttachAndRegister(lab, null, a0);
            g.ZoneManager.AttachAndRegister(nonScarab, null, a0);

            Assert.AreEqual(0, lab.CurrentPower, "未封印角色牌时圣甲虫产业附属势力应为 0");

            // 封印第 1 张角色牌
            var corpse1 = g.CardManager.CreateCardInstance(MakeChar("msbq03-c1", "无名尸体"), 1);
            g.ZoneManager.MoveToGraveyard(corpse1, 1);
            Assert.IsTrue(g.TurnManager.SealCard(corpse1, lab));
            Assert.AreEqual(1, lab.CurrentPower, "封印 1 张角色牌后应获 1 个［黑星］（+1 势力）");
            Assert.AreEqual(1, AreaStatsCalculator.GetAreaStats(g.ZoneManager, g.PlayerManager, a0, 1).pow,
                "AreaStatsCalculator 应计入 MSBQ03 授予的 1 点势力");

            // 封印 1 张非角色牌（事务牌）→ 不增加势力
            var sorc = g.CardManager.CreateCardInstance(MakeSorcery("msbq03-sorc", "实验记录"), 1);
            g.ZoneManager.MoveToGraveyard(sorc, 1);
            Assert.IsTrue(g.TurnManager.SealCard(sorc, lab));
            Assert.AreEqual(1, lab.CurrentPower, "封印非角色牌不得增加［黑星］");

            // 封印第 2 张角色牌 → 动态增至 +2 势力
            var corpse2 = g.CardManager.CreateCardInstance(MakeChar("msbq03-c2", "无名尸体"), 1);
            g.ZoneManager.MoveToGraveyard(corpse2, 1);
            Assert.IsTrue(g.TurnManager.SealCard(corpse2, lab));
            Assert.AreEqual(2, lab.CurrentPower, "封印 2 张角色牌后应动态增至 2 个［黑星］（+2 势力）");

            // 非圣甲虫产业附属即使封印角色牌也不得获益
            var corpseOther = g.CardManager.CreateCardInstance(MakeChar("msbq03-c3", "无名尸体"), 1);
            g.ZoneManager.MoveToGraveyard(corpseOther, 1);
            Assert.IsTrue(g.TurnManager.SealCard(corpseOther, nonScarab));
            Assert.AreEqual(0, nonScarab.CurrentPower, "非圣甲虫产业附属不得受 MSBQ03 光环影响");

            // 叠加 BH042 威廉夫妇（在地区 1 避免自身势力混入地区 0）：lab 势力应为 2 + 1 = 3
            var couple = JzWmFixture.Field(g, LoadPlayer("BH", "BH042_weilianfufu"), 1, 1);
            Assert.AreEqual(3, lab.CurrentPower, "MSBQ03（+2）与 BH042（+1）叠加后附属势力应为 3");
            Assert.AreEqual(1, lab.CurrentInvestigation, "BH042 授予的［黑眼］应同步生效");

            // 解封 1 张角色牌 → 降为 1 + 1 = 2
            g.ZoneManager.MoveToHand(corpse1, 1);
            Assert.AreEqual(2, lab.CurrentPower, "解封 1 张角色牌后势力应降为 2（MSBQ03 +1 与 BH042 +1）");

            // 解封第 2 张角色牌 → MSBQ03 归 0，BH042 的 +1 与［黑星］图标仍保持完整
            g.ZoneManager.MoveToHand(corpse2, 1);
            Assert.AreEqual(1, lab.CurrentPower, "全部角色牌解封后 MSBQ03 贡献归 0，仅剩 BH042 的 +1");
            Assert.IsTrue(lab.HasIcon("黑星"), "两趟光环重算应保证重叠来源 BH042 的［黑星］图标不丢失");

            // BH042 离场后归 0
            g.ZoneManager.MoveToGraveyard(couple, 1);
            Assert.AreEqual(0, lab.CurrentPower);
        }

        [Scenario("SCN-MSBQ03-PAID-TAP-SEALS-CHOSEN-CORPSE-TO-FRIENDLY-SCARAB")]
        public void TestMSBQ03_行动2横置封印墓地无名尸体至目标圣甲虫产业附属_多候选显式选非首项()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            ClearHandsAndDecks(g);
            ClearGraveyards(g);
            string a0 = JzWmFixture.Area(g, 0);

            var msTmpl = LoadCouncil("BQ", "MSBQ03_shengjiachongyaoye");
            var council = PutCouncil(g, msTmpl, 1);
            var sealEff = msTmpl.ActivationOptions[0].EffectDataList[0];

            var lab = g.CardManager.CreateCardInstance(
                MakeAttachment("msbq03-act1-lab", "化验室", TargetKind.Area, "圣甲虫产业", "设施"), 1);
            var nonScarab = g.CardManager.CreateCardInstance(
                MakeAttachment("msbq03-act1-other", "普通附属", TargetKind.Area, "其他", "设施"), 1);
            g.ZoneManager.AttachAndRegister(lab, null, a0);
            g.ZoneManager.AttachAndRegister(nonScarab, null, a0);

            var otherDead = g.CardManager.CreateCardInstance(MakeChar("msbq03-dead-other", "普通路人"), 1);
            var corpse1 = g.CardManager.CreateCardInstance(LoadPlayer("XQ", "XQ046_wumingshiti"), 1);
            var corpse2 = g.CardManager.CreateCardInstance(LoadPlayer("XQ", "XQ046_wumingshiti"), 1);
            g.ZoneManager.MoveToGraveyard(otherDead, 1);
            g.ZoneManager.MoveToGraveyard(corpse1, 1);
            g.ZoneManager.MoveToGraveyard(corpse2, 1);

            // 反例：非圣甲虫产业附属不可作为目标
            Assert.IsFalse(g.EffectEngine.ActivateAbility(council, sealEff, nonScarab),
                "非圣甲虫产业附属不得成为 MSBQ03 行动 2 的目标");

            int manaBefore = g.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(council, sealEff, lab),
                "以本方圣甲虫产业附属为目标应成功发动行动 2");
            Assert.IsTrue(council.IsTapped, "发动后圣甲虫药业应横置");
            Assert.AreEqual(manaBefore - 2, g.PlayerManager.GetAvailableMana(1), "应扣除 2 点费用");

            JzWmFixture.Settle(g);
            var req = gw.PendingRequestAt(0);
            Assert.IsNotNull(req, "结算应弹出墓地选牌窗");
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, req.RequestKind);
            Assert.AreEqual(2, req.OptionUids.Count, "仅名为「无名尸体」的墓地牌可入候选（排除普通路人）");
            Assert.IsTrue(req.OptionUids.Contains(corpse1.UID));
            Assert.IsTrue(req.OptionUids.Contains(corpse2.UID));

            // 显式选第 2 张无名尸体
            gw.AnswerAt(0, corpse2.UID);
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.SealedZone, corpse2.CurrentZone, "选中的第 2 张无名尸体应进入封印区");
            Assert.IsTrue(ReferenceEquals(corpse2.SealedBy, lab), "无名尸体应封印在目标圣甲虫产业附属上");
            Assert.AreEqual(CardZone.Graveyard, corpse1.CurrentZone, "未选中的第 1 张无名尸体应留在墓地");
            Assert.AreEqual(1, lab.CurrentPower, "封印角色牌后应立即触发 MSBQ03 光环获得 +1 势力");
        }

        [Scenario("SCN-MSBQ03-PAID-SCARAB-SEARCH-ONLY-ONCE-PER-MATCH")]
        public void TestMSBQ03_行动3横置检索圣甲虫产业牌展示置手_每局仅一次()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            ClearHandsAndDecks(g);

            var msTmpl = LoadCouncil("BQ", "MSBQ03_shengjiachongyaoye");
            var council = PutCouncil(g, msTmpl, 1);
            var searchEff = msTmpl.ActivationOptions[1].EffectDataList[0];

            var missCard = PutOnDeckTop(g, 1, LoadPlayer("JC", "JC125_wuzhiluren"));
            for (int i = 0; i < 5; i++) PutOnDeckTop(g, 1, missCard.PlayerTemplate);
            var hit1 = PutOnDeckTop(g, 1, LoadPlayer("BQ", "BQ075_binglihuayanshi"));
            var hit2 = PutOnDeckTop(g, 1, LoadPlayer("BQ", "BQ094_feigemabianliangshiyanshi"));

            int manaBefore = g.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(council, searchEff, null),
                "行动 3 检索圣甲虫产业牌应成功发动");
            Assert.IsTrue(council.IsTapped, "发动后圣甲虫药业应横置");
            Assert.AreEqual(manaBefore - 3, g.PlayerManager.GetAvailableMana(1), "应扣除 3 点费用");

            JzWmFixture.Settle(g);
            var req = gw.PendingRequestAt(0);
            Assert.IsNotNull(req, "应弹出牌库检索窗");
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, req.RequestKind);
            Assert.AreEqual(2, req.OptionUids.Count, "仅副名为「圣甲虫产业」的牌应进入候选");
            Assert.IsTrue(req.OptionUids.Contains(hit1.UID));
            Assert.IsTrue(req.OptionUids.Contains(hit2.UID));

            // 显式选第 2 张候选
            var orderBefore = g.TurnManager.GetDeckOf(1).Where(card => card != hit2).Select(card => card.UID).ToArray();
            gw.AnswerAt(0, hit2.UID);
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.Hand, hit2.CurrentZone, "选中的第 2 张圣甲虫产业牌应置入手牌");
            Assert.AreEqual(CardZone.Deck, hit1.CurrentZone, "未选中的牌应留在牌库");
            Assert.AreEqual(CardZone.Deck, missCard.CurrentZone);
            Assert.IsTrue(g.BuildSnapshotFor(2).RevealLog.Any(reveal => reveal.Card?.Uid == hit2.UID));
            Assert.IsFalse(orderBefore.SequenceEqual(g.TurnManager.GetDeckOf(1).Select(card => card.UID)));

            // 每局仅一次：重置秘社后同一局内不得再次发动
            council.SetTapped(false);
            Assert.IsFalse(g.EffectEngine.ActivateAbility(council, searchEff, null),
                "该能力每局游戏只能发动一次，第二次发动必须被拒");
        }

        [Scenario("SCN-MSBQ03-NAMELESS-CORPSE-EXEMPT-FROM-COPY-LIMIT")]
        public void TestMSBQ03_构筑规则无名尸体不限量_非无名尸体仍受三张限制()
        {
            var msTmpl = LoadCouncil("BQ", "MSBQ03_shengjiachongyaoye");
            var corpseTmpl = LoadPlayer("XQ", "XQ046_wumingshiti");
            var normalTmpl = MakeChar("msbq03-normal-card", "普通实验员");

            var sixCorpses = new List<PlayerCardData>
            {
                corpseTmpl, corpseTmpl, corpseTmpl, corpseTmpl, corpseTmpl, corpseTmpl,
            };
            Assert.IsTrue(DeckCopyLimit.HasViolation(sixCorpses),
                "未携带圣甲虫药业秘社时，6 张无名尸体应超限违规");
            Assert.IsFalse(DeckCopyLimit.HasViolation(sixCorpses, new[] { msTmpl }),
                "携带圣甲虫药业秘社时，无名尸体在牌组中的数量没有限制");

            var fourNormals = new List<PlayerCardData>
            {
                normalTmpl, normalTmpl, normalTmpl, normalTmpl,
            };
            Assert.IsTrue(DeckCopyLimit.HasViolation(fourNormals, new[] { msTmpl }),
                "非「无名尸体」卡名的牌在圣甲虫药业下仍须遵守同名上限 3 张");
        }

        // ==================== 7. 批 4A 六卡 ChoiceSpecs 与注册自洽对账 ====================

        public void TestBQFourthBatchA_六卡ChoiceSpecs与效果注册自洽对账()
        {
            RegisterAllEffects();

            var bqMap = new System.Collections.Generic.Dictionary<string, string>
            {
                { "BQ017", "BQ017_xingyekui" },
                { "BQ030", "BQ030_caidingguan" },
                { "BQ035", "BQ035_youmingqishi" },
                { "BQ036", "BQ036_feinikesi" },
            };
            var bqSpecs = ChoiceSpecsBq.Build().ToDictionary(s => s.CardId);
            foreach (var kv in bqMap)
            {
                var tmpl = LoadPlayer("BQ", kv.Value);
                Assert.IsTrue(tmpl.EffectDataList.Count > 0, $"{kv.Key} 应至少注册 1 条效果");
                var seen = new System.Collections.Generic.HashSet<string>();
                foreach (var e in tmpl.EffectDataList)
                {
                    Assert.IsNotNull(e);
                    Assert.IsFalse(string.IsNullOrWhiteSpace(e.EffectId), $"{kv.Key} EffectId 必须非空");
                    Assert.IsTrue(seen.Add(e.EffectId), $"{kv.Key} EffectId 不得重复：{e.EffectId}");
                }
                Assert.IsTrue(bqSpecs.TryGetValue(kv.Key, out var spec), $"ChoiceSpecsBq 应包含 {kv.Key}");
                if (spec.HasChoiceWindow)
                {
                    Assert.IsTrue(spec.Expectations.Count > 0);
                    foreach (var exp in spec.Expectations)
                    {
                        if (!string.IsNullOrEmpty(exp.EffectId))
                        {
                            var eff = FindEffect(tmpl, exp.EffectId);
                            Assert.AreEqual(eff.Timing, exp.Timing, $"{kv.Key}.{exp.EffectId} Timing 须一致");
                        }
                    }
                }
                else
                {
                    Assert.IsFalse(string.IsNullOrWhiteSpace(spec.NoWindowReason));
                }
            }

            // BH042 对账
            var bh042 = LoadPlayer("BH", "BH042_weilianfufu");
            Assert.AreEqual(4, bh042.EffectDataList.Count, "BH042 应含声望关键字/触发、隐秘撤回与地区圣甲虫产业光环共 4 条 EffectData");
            var bhSpecs = ChoiceSpecsBh.Build().ToDictionary(s => s.CardId);
            Assert.IsTrue(bhSpecs.TryGetValue("BH042", out var bhSpec) && !bhSpec.HasChoiceWindow);

            // MSBQ03 对账
            var msbq03 = LoadCouncil("BQ", "MSBQ03_shengjiachongyaoye");
            Assert.AreEqual(6, msbq03.StartingHandSize);
            Assert.AreEqual(2, msbq03.ActivationOptions.Count, "MSBQ03 应有 2 个激活选项");
            Assert.AreEqual(1, msbq03.StaticEffectList.Count, "MSBQ03 应有 1 条持续光环");
            Assert.AreEqual(1, msbq03.ActivationOptions[1].EffectDataList[0].MaxUsesPerGame, "行动 3 须标每局一次");
            Assert.IsNull(msbq03.ActivationOptions[1].EffectDataList[0].Target, "无目标秘社能力必须显式 Target = null");
            Assert.IsTrue(msbq03.UnlimitedCopyCardNames.Contains("无名尸体"));
        }
    }
}
