using System;
using System.Linq;
using System.Collections.Generic;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    public class JzWmLifecyclePrimitiveTests : TestRunner
    {
        [Scenario("SCN-JZ038-EXTRA-DEATH-TRIGGER")]
        public void TestJZ038_额外触发的入栈选择不得覆盖原触发()
        {
            var original = new StackEffectInstance();
            var extra = original.CopyForAdditionalTrigger();
            original.FreePlaceChoices.Add(new StackFreePlace());
            Assert.AreEqual(0, extra.FreePlaceChoices.Count, "原触发填选项不污染额外触发");
            extra.FreePlaceChoices.Add(new StackFreePlace());
            extra.FreePlaceChoices.Clear();
            Assert.AreEqual(1, original.FreePlaceChoices.Count, "额外触发重新选择不清空原触发");
            Assert.IsTrue(extra.UID != original.UID, "两份触发有独立运行标识");
        }
        public void TestWM031_每位玩家仅选择自己角色并由来源造成创伤()
        {
            var g = JzWmFixture.Game(); var source = JzWmFixture.Field(g, JzWmFixture.Probe("demon"));
            var a = JzWmFixture.Field(g, JzWmFixture.Probe("a"));
            var b = JzWmFixture.Field(g, JzWmFixture.Probe("b"), 2);
            var gw = new JzWmChoiceGateway { Choose = req => {
                var own = req.PlayerId == 1 ? a : b;
                var enemy = req.PlayerId == 1 ? b : a;
                Assert.IsTrue(req.OptionUids.Contains(own.UID), "可选自己的角色");
                Assert.IsFalse(req.OptionUids.Contains(enemy.UID), "不能替对手选择");
                return new Script.Net.ChoiceResult { SelectedUid = own.UID };
            } };
            g.EffectEngine.InputGateway = gw;
            JzWmGroupPrimitiveTests.Run(g, source, ActionVerb.EachPlayerPick,
                new[] { "争夺区", "类别:角色", "必须", "创伤:1", "任意" });
            Assert.AreEqual(1, a.Trauma, "本方选择收到创伤");
            Assert.AreEqual(1, b.Trauma, "敌方选择收到创伤");
            Assert.AreEqual(2, gw.Seen.Count, "双方各开一次窗");
        }
        public void TestWM038_标志放置移除指向结附宿主而非附属自身()
        {
            var g = JzWmFixture.Game(); var host = JzWmFixture.Field(g, JzWmFixture.Probe("host"));
            var t = JzWmFixture.Probe("attachment"); t.CategoryFlag = CardCategory.Attachment;
            var source = g.CardManager.CreateCardInstance(t, 1); g.ZoneManager.AttachAndRegister(source, host);
            JzWmGroupPrimitiveTests.Run(g, source, ActionVerb.PlaceCounter, new[] { "时间标志", "2", "结附宿主" });
            Assert.AreEqual(2, host.Counters["时间标志"], "宿主获得标志");
            Assert.IsFalse(source.Counters.ContainsKey("时间标志"), "附属不误获标志");
            JzWmGroupPrimitiveTests.Run(g, source, ActionVerb.RemoveCounter, new[] { "时间标志", "1", "结附宿主" });
            Assert.AreEqual(1, host.Counters["时间标志"], "从宿主移除");
        }
        public void TestWM087_按死亡时类别记录而非进墓地复位后的印刷类别()
        {
            var g = JzWmFixture.Game(); var source = JzWmFixture.Field(g, JzWmFixture.Probe("watch"));
            JzWmGroupPrimitiveTests.Run(g, source, ActionVerb.TrackFriendlyDeathsUntilTurnEnd, area: source.ZoneDetailId);
            var t = JzWmFixture.Probe("animated"); t.CategoryFlag = CardCategory.Attachment;
            var animated = JzWmFixture.Field(g, t);
            animated.ApplyFormOverride(CardCategory.Character, "", false, false, null);
            var covert = JzWmFixture.Field(g, JzWmFixture.Probe("covert")); covert.SetCovert(true);
            g.CardManager.DestroyInstance(animated, 2); g.CardManager.DestroyInstance(covert, 2);
            g.EffectEngine.ExpireTurnEndEffects(g.EffectEngine.CurrentTurn);
            Assert.AreEqual(CardZone.AreaZone, animated.CurrentZone, "死亡时是角色，复位成附属仍履行回场承诺");
            Assert.AreEqual(CardZone.Graveyard, covert.CurrentZone, "暗藏者不因印刷角色类别误登记");
        }
        public void TestWM031_本回合首次标志在收集时锁定而非结算次数()
        {
            var g = JzWmFixture.Game(); var t = JzWmFixture.Probe("demon");
            t.EffectDataList.Add(new EffectData { EffectId = "first", Timing = EffectTiming.OnMarkerPlaced,
                FirstMarkerThisTurnOnly = true, EventCardMustBeSelf = true, Forced = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "防御", "1", "自身" } } } });
            var source = JzWmFixture.Field(g, t);
            g.TurnManager.BeginTriggerBatch();
            g.CardManager.AddCounter(source, "时间标志", 1); g.CardManager.AddCounter(source, "锁定标志", 1);
            g.TurnManager.EndTriggerBatch(); JzWmFixture.Settle(g);
            Assert.AreEqual(21, source.CurrentDefense, "同一收集批次多种标志也只首笔触发");
            g.TurnManager.TurnCount++; g.CardManager.AddCounter(source, "时间标志", 1); JzWmFixture.Settle(g);
            Assert.AreEqual(22, source.CurrentDefense, "下一回合重新获得首次资格");
        }
        public void TestWM006_抓牌步骤排除且零暴露条件不是未知谓词恒真()
        {
            var g = JzWmFixture.Game(); var source = JzWmFixture.Field(g, JzWmFixture.Probe("watch"));
            var e = new EffectData { ExcludedPhases = PhaseGateRule.DrawPhaseName };
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.StartDraw;
            Assert.IsTrue(PhaseGateRule.IsExcluded(e, g.TurnManager), "抓牌步骤排除");
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            Assert.IsFalse(PhaseGateRule.IsExcluded(e, g.TurnManager), "其他阶段放行");
            Assert.IsTrue(g.EffectEngine.EvaluateCondition("CouncilMarkEquals", source, null, param: "暴露,0"), "没有暴露成立");
            CouncilMarks.Add(g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0], g.CardManager, CouncilMarks.Exposed, 1);
            Assert.IsFalse(g.EffectEngine.EvaluateCondition("CouncilMarkEquals", source, null, param: "暴露,0"), "有暴露不成立");
            Assert.IsFalse(g.EffectEngine.EvaluateCondition("CouncilMarkEquals", source, null, param: "未知,0"), "非法标志不按零");
        }
        public void TestWM087_只回收登记后本地区战斗致死或敌方消灭()
        {
            var g = JzWmFixture.Game(); var source = JzWmFixture.Field(g, JzWmFixture.Probe("spell")); string area = source.ZoneDetailId;
            JzWmGroupPrimitiveTests.Run(g, source, ActionVerb.TrackFriendlyDeathsUntilTurnEnd, area: area);
            var battle = JzWmFixture.Field(g, JzWmFixture.Probe("battle"));
            var destroyed = JzWmFixture.Field(g, JzWmFixture.Probe("destroyed"));
            var sacrifice = JzWmFixture.Field(g, JzWmFixture.Probe("sacrifice"));
            var effectDamage = JzWmFixture.Field(g, JzWmFixture.Probe("effect-damage"));
            var far = JzWmFixture.Field(g, JzWmFixture.Probe("far"), 1, 1);
            g.CardManager.DealDamageToInstance(battle, 20, false, true, false, isCombat: true);
            g.CardManager.DestroyInstance(destroyed, 2); g.CardManager.DestroyInstance(far, 2);
            g.CardManager.ResolveDeath(sacrifice, CardManager.DeathCause.Sacrifice);
            g.CardManager.DealDamageToInstance(effectDamage, 20);
            Assert.AreEqual(CardZone.Graveyard, battle.CurrentZone, "本回合内不立即回场");
            g.EffectEngine.ExpireTurnEndEffects(g.EffectEngine.CurrentTurn);
            Assert.AreEqual(CardZone.AreaZone, battle.CurrentZone, "战斗致死回场");
            Assert.AreEqual(area, destroyed.ZoneDetailId, "敌方消灭回原地区");
            Assert.AreEqual(CardZone.Graveyard, sacrifice.CurrentZone, "牺牲不算");
            Assert.AreEqual(CardZone.Graveyard, effectDamage.CurrentZone, "普通效果伤害不算战斗伤害");
            Assert.AreEqual(CardZone.Graveyard, far.CurrentZone, "外地区不算");
        }
        public void TestWM087_同批战斗伤害死亡保留致因且离墓后旧记录失效()
        {
            var g = JzWmFixture.Game(); var source = JzWmFixture.Field(g, JzWmFixture.Probe("spell"));
            JzWmGroupPrimitiveTests.Run(g, source, ActionVerb.TrackFriendlyDeathsUntilTurnEnd, area: source.ZoneDetailId);
            var battle = JzWmFixture.Field(g, JzWmFixture.Probe("battle"));
            var other = JzWmFixture.Field(g, JzWmFixture.Probe("other"));
            g.CardManager.BeginDeathBatch();
            g.CardManager.DealDamageToInstance(battle, 20, false, true, false, isCombat: true);
            g.CardManager.DealDamageToInstance(other, 1); // 末笔非战斗不能覆盖前一张卡的致因。
            g.CardManager.EndDeathBatch();
            g.ZoneManager.MoveToHand(battle, 1); g.ZoneManager.MoveToGraveyard(battle, 1);
            g.EffectEngine.ExpireTurnEndEffects(g.EffectEngine.CurrentTurn);
            Assert.AreEqual(CardZone.Graveyard, battle.CurrentZone, "墓地身份已改变，旧回收承诺不追踪新卡");
        }
        /// <summary>
        /// **机制级**证据（合成探针）：`ExtraDeathTriggerFilter` 的通用行为——额外一次真结算 + 提供者离场即停止。
        /// 卡级证据见下面的 `TestJZ038_真卡只为宿主角色额外触发一次`（用真 `.tres`，判「子类别:宿主」真过滤）。
        /// </summary>
        public void TestJZ038_额外死亡触发独立入栈并随雕像离场停止()
        {
            var g = JzWmFixture.Game(); var providerData = JzWmFixture.Probe("statue");
            providerData.CategoryFlag = CardCategory.Attachment;
            providerData.EffectDataList.Add(new EffectData { Timing = EffectTiming.Continuous, ExtraDeathTriggerFilter = "类别:角色;子类别:宿主" });
            var provider = g.CardManager.CreateCardInstance(providerData, 1);
            g.ZoneManager.AttachAndRegister(provider, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);
            var t = JzWmFixture.Probe("host", "宿主");
            t.EffectDataList.Add(new EffectData { EffectId = "death", Timing = EffectTiming.OnCardDied, EventCardMustBeSelf = true,
                Forced = true, Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.PlaceToken, Args = new Array<string> { "势力标志", "1", "" } } } });
            var role = JzWmFixture.Field(g, t); string area = role.ZoneDetailId;
            int before = g.AreaManager.GetPowerMark(area, 1);
            g.CardManager.DestroyInstance(role, 2); JzWmFixture.Settle(g);
            Assert.AreEqual(before + 2, g.AreaManager.GetPowerMark(area, 1), "原死亡触发和额外一次都结算");
            g.ZoneManager.MoveToHand(provider, 1);
            Assert.AreEqual(0, g.EffectEngine.ExtraDeathTriggerCount(role), "提供者离场不再重复");
        }
        /// <summary>
        /// JZ038 仪式雕像的**卡级**证据（B4-2）：真 `.tres` 的 `ExtraDeathTriggerFilter` 必须逐字是
        /// 「类别:角色;子类别:宿主」。写宽成「类别:角色」会让**所有**角色死亡都翻倍（本用例第二段就会红），
        /// 写成别的子类别则一条都不额外（第一段会红）；所以两段合起来才判得出这条过滤条件写对。
        /// 提供者是**真卡**（结附本方秘社），被杀者是探针宿主／普通角色——验的是雕像的过滤，不是被杀者的实现。
        /// </summary>
        [Scenario("SCN-JZ038-STATUE-FILTER")]
        public void TestJZ038_真卡只为宿主角色额外触发一次()
        {
            var g = JzWmFixture.Game();
            var tmpl = JzWmFixture.Load("JZ", "JZ038_yishidiaoxiang");
            var node = tmpl.EffectDataList.FirstOrDefault(e => e.EffectId == "JZ038_2_AdditionalHostDeath");
            Assert.IsNotNull(node, "真卡应声明 JZ038_2_AdditionalHostDeath");

            var statue = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.AttachAndRegister(statue, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);

            CardInstance DeathProbe(string id, params string[] subs)
            {
                var t = JzWmFixture.Probe(id, subs);
                t.EffectDataList.Add(new EffectData { EffectId = "death", Timing = EffectTiming.OnCardDied, EventCardMustBeSelf = true,
                    Forced = true, Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                    Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.PlaceToken, Args = new Array<string> { "势力标志", "1", "" } } } });
                return JzWmFixture.Field(g, t);
            }

            var host = DeathProbe("T_jz038_host", "宿主");
            string area = host.ZoneDetailId;
            int before = g.AreaManager.GetPowerMark(area, 1);
            g.CardManager.DestroyInstance(host, 2); JzWmFixture.Settle(g);
            Assert.AreEqual(before + 2, g.AreaManager.GetPowerMark(area, 1),
                "★本方宿主角色死亡 ⇒ 死亡触发能力额外触发一次（1＋1）");

            var plain = DeathProbe("T_jz038_plain");
            int mid = g.AreaManager.GetPowerMark(area, 1);
            g.CardManager.DestroyInstance(plain, 2); JzWmFixture.Settle(g);
            Assert.AreEqual(mid + 1, g.AreaManager.GetPowerMark(area, 1),
                "★非宿主角色死亡 ⇒ 雕像不得额外（否则过滤条件写宽了）");

            // 字面断言放最后：行为段先证明过滤真生效，再锁死它到底写的是哪一条（两者失效方式不同）
            Assert.AreEqual("类别:角色;子类别:宿主", node.ExtraDeathTriggerFilter,
                "★过滤条件必须逐字「类别:角色;子类别:宿主」（宽一格就滥触发、窄一格就永不触发）");
        }
        public void TestJZ056_类别选择持久化且两条光环分别登记撤销()
        {
            var g = JzWmFixture.Game(); var t = JzWmFixture.Probe("night"); t.CategoryFlag = CardCategory.Attachment;
            foreach (var (id, attr, n) in new[] { ("one", "防御", 1), ("two", "调查", 2) })
                t.EffectDataList.Add(new EffectData { EffectId = id, Timing = EffectTiming.Continuous, IsAura = true,
                    AuraKeyByEffect = true, AuraFilterSubCategory = "$已选类别",
                    ContinuousGrants = new Array<EffectGrant> { new EffectGrant { Kind = "Attribute", Value = attr, Amount = n } } });
            var zombie = JzWmFixture.Field(g, JzWmFixture.Probe("zombie", "行尸"));
            var ghoul = JzWmFixture.Field(g, JzWmFixture.Probe("ghoul", "食尸鬼"));
            var source = g.CardManager.CreateCardInstance(t, 1); g.ZoneManager.AttachAndRegister(source, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);
            var gateway = new JzWmChoiceGateway { Choose = req => new ChoiceResult { SelectedUid = "行尸" } };
            g.EffectEngine.InputGateway = gateway;
            JzWmGroupPrimitiveTests.Run(g, source, ActionVerb.RememberSubCategory, new[] { "食尸鬼,行尸,骷髅" });
            Assert.AreEqual("行尸", source.ChosenSubCategory, "记住选择");
            Assert.AreEqual(21, zombie.CurrentDefense, "第一个光环授予防御");
            Assert.AreEqual(2, zombie.GetAttribute("调查"), "第二个光环独立授予");
            Assert.AreEqual(20, ghoul.CurrentDefense, "未选择的类别不授予");
            Assert.AreEqual("行尸", global::ZoneManager.ProjectCard(source, CardZone.AttachedZone, -1).ChosenSubCategory, "选择随快照投影");
            g.EffectEngine.ReevaluateAuras(1); g.EffectEngine.ReevaluateAuras(2);
            Assert.AreEqual(2, zombie.GetAttribute("调查"), "重复重算不叠加");
            g.ZoneManager.MoveToHand(source, 1);
            Assert.AreEqual(20, zombie.CurrentDefense, "离场撤销第一支");
            Assert.AreEqual(0, zombie.GetAttribute("调查"), "离场撤销第二支");
            Assert.AreEqual("", source.ChosenSubCategory, "离场清除旧选择");
        }
        public void TestJZ042_秘社替换先验证模板再按版本脱离挂载()
        {
            var g = JzWmFixture.Game(); var old = g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
            int version = old.VersionId; g.CardManager.AddCounter(old, "时间标志", 2);
            var attachmentData = JzWmFixture.Probe("attached"); attachmentData.CategoryFlag = CardCategory.Attachment;
            var attachment = g.CardManager.CreateCardInstance(attachmentData, 1); g.ZoneManager.AttachAndRegister(attachment, old);
            var sealedCard = g.CardManager.CreateCardInstance(JzWmFixture.Probe("sealed"), 1);
            g.ZoneManager.MoveToHand(sealedCard, 1); g.TurnManager.SealCard(sealedCard, old);
            Assert.IsFalse(g.EffectEngine.ReplaceCouncil(1, null), "无模板不得先销毁旧秘社");
            Assert.AreEqual(CardZone.CouncilZone, old.CurrentZone, "模板缺失保持旧秘社");
            var template = new CouncilCardData { UID = "test-replacement-only", CardName = "测试秘社" };
            Assert.IsTrue(g.EffectEngine.ReplaceCouncil(1, template), "用明确测试模板验证机制，不作为末日钟数据");
            Assert.AreEqual(CardZone.Exiled, old.CurrentZone, "旧秘社消失，不进墓地");
            Assert.IsTrue(old.VersionId > version, "旧引用版本失效");
            Assert.AreEqual(CardZone.Graveyard, attachment.CurrentZone, "附属按版本变化脱离");
            Assert.AreEqual(CardZone.Hand, sealedCard.CurrentZone, "封印按版本变化回拥有者手牌");
            Assert.IsFalse(old.Counters.ContainsKey("时间标志"), "旧秘社标志复位");
            Assert.AreEqual(1, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1).Count, "没有两张秘社同时留场");
        }
    }
}
