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
    public class JzWmSearchCostAndDuelTests : TestRunner
    {
        private static CardInstance Spell(GameInitializer g, ExtraCostSpec extra, int cost)
        {
            var t = JzWmFixture.Probe("cost"); t.CategoryFlag = CardCategory.Sorcery; t.Cost = cost; t.ExtraCost = extra;
            t.EffectDataList.Add(new EffectData { Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false } });
            var card = g.CardManager.CreateCardInstance(t, 1); g.ZoneManager.MoveToHand(card, 1);
            g.TurnManager.PriorityPlayerId = 1; g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            return card;
        }
        public void TestJZ033_JZ042_动态毁灭地区减费与分配标志减费叠加且先校验()
        {
            var g = JzWmFixture.Game(); g.AreaManager.AddDestroyMark(JzWmFixture.Area(g));
            var holder = JzWmFixture.Field(g, JzWmFixture.Probe("holder")); g.CardManager.AddCounter(holder, "时间标志", 3);
            var extra = new ExtraCostSpec { Kind = ExtraCostKind.DynamicDiscount, DiscountExpr = "乘算:2:计数:已毁灭地区",
                CounterDiscount = new CounterCostSpec { Markers = new Array<string> { "时间标志" }, AmountByPlayerChoice = true } };
            var card = Spell(g, extra, 5);
            Assert.IsFalse(g.TurnManager.PlayCard(1, card.UID, extraCounterAllocation: new System.Collections.Generic.Dictionary<string, int> { [holder.UID] = 2 }), "5-2-2=1，没法力拒绝");
            Assert.AreEqual(3, holder.Counters["时间标志"], "费用不足不移除标志");
            Assert.IsFalse(g.TurnManager.PlayCard(1, card.UID, extraCounterAllocation: new System.Collections.Generic.Dictionary<string, int> { [holder.UID] = -1 }), "负分配不变成减费");
            Assert.IsTrue(g.TurnManager.PlayCard(1, card.UID, extraCounterAllocation: new System.Collections.Generic.Dictionary<string, int> { [holder.UID] = 3 }), "5-2-3=0可打出");
            Assert.IsFalse(holder.Counters.ContainsKey("时间标志"), "移除的3点真支付");
            Assert.AreEqual(CardZone.Stack, card.CurrentZone, "付清才入栈");
        }
        public void TestJZ020_JZ036_牺牲数量跨入栈复位仍可取值()
        {
            var g = JzWmFixture.Game(); var a = JzWmFixture.Field(g, JzWmFixture.Probe("a"));
            var b = JzWmFixture.Field(g, JzWmFixture.Probe("b"));
            var spell = Spell(g, new ExtraCostSpec { Kind = ExtraCostKind.SacrificeMany }, 0);
            Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID, extraRevealUids: new List<string> { a.UID, b.UID }), "支付2张");
            Assert.AreEqual(2, JzWmFixture.Count(g, spell, "牺牲额外费用数量"), "入栈基础状态复位后X仍为2");
        }
        public void TestJZ070_先选搜索区域墓地不洗牌且不窥探牌库候选()
        {
            var g = JzWmFixture.Game(); var source = JzWmFixture.Field(g, JzWmFixture.Probe("caster"));
            var t = JzWmFixture.Probe("needle", "纹身"); t.CategoryFlag = CardCategory.Attachment;
            var card = g.CardManager.CreateCardInstance(t, 1); g.ZoneManager.MoveToGraveyard(card, 1);
            var originalDeck = g.TurnManager.GetDeckOf(1).Select(c => c.UID).ToArray();
            var gw = new JzWmChoiceGateway { Choose = req => new ChoiceResult
                { SelectedUid = req.RequestKind == ChoiceRequest.Kind.ForceChoice ? "墓地" : card.UID } };
            g.EffectEngine.InputGateway = gw;
            JzWmGroupPrimitiveTests.Run(g, source, ActionVerb.Search, new[] { "子类别:纹身", "手牌", "", "牌库或墓地" });
            Assert.AreEqual(CardZone.Hand, card.CurrentZone, "选墓地后取得墓地牌");
            Assert.AreEqual("墓地", gw.Seen[0].OptionUids[1], "先选区域才展示该区候选");
            Assert.IsTrue(originalDeck.SequenceEqual(g.TurnManager.GetDeckOf(1).Select(c => c.UID)), "未搜索牌库，不洗牌");
            Assert.AreEqual(1, gw.Seen[1].OptionUids.Count, "候选不混入另一来源区");
        }
        public void TestWM071_检索后才选三种落点并正确暗藏进场()
        {
            var g = JzWmFixture.Game(); var source = JzWmFixture.Field(g, JzWmFixture.Probe("caster"));
            var card = g.CardManager.CreateCardInstance(JzWmFixture.Probe("dream", "梦境"), 1);
            g.ZoneManager.MoveToDeckBottom(card, 1, false);
            var gw = new JzWmChoiceGateway { Choose = req => new ChoiceResult
                { SelectedUid = req.RequestKind == ChoiceRequest.Kind.SelectDeckCard ? card.UID : "暗藏进场" } };
            g.EffectEngine.InputGateway = gw;
            g.EffectEngine.ResolveEffect(new EffectData { Timing = EffectTiming.CharacterActivated,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Search, ChooseSearchDestination = true,
                    Args = new Array<string> { "子类别:梦境", "手牌", "", "牌库" } } } }, source, null, source.ZoneDetailId);
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, gw.Seen[0].RequestKind, "先找牌");
            Assert.AreEqual(3, gw.Seen[1].OptionUids.Count, "再选手牌/封印/暗藏进场");
            Assert.IsTrue(card.IsCovert && card.CurrentZone == CardZone.AreaZone && card.ZoneDetailId == source.ZoneDetailId, "实际暗藏进场到本地区");
        }

        // ==================== WM071 结束步骤检索：**真实入口** ====================
        //
        // 上面那条 `TestWM071_检索后才选三种落点并正确暗藏进场` 是**原语级**取证：
        // 它自造一条 `EffectData` 直接 `ResolveEffect`，只证明 `Search + ChooseSearchDestination`
        // 这条通道本身能跑，证明不了「这张卡在自己的结束步骤会不会自己触发」。
        //
        // 而"会不会自己触发"以及四个去向各自的落点，已经由
        // `WmCardTextGapTests.TestWM071_结束步骤检索按选择去向且待答期间不迁区`
        // 用反射 `DoCleanup` 逐个验过。所以这里只补那条没覆盖的一维：**「然后洗牌」**，
        // 且改用真正的阶段入口 `EnterPhase(EndCleanup)`（顺带证明阶段→时机映射没断）。
        //
        // 真实链路：`EnterPhase(EndCleanup)` → `DoCleanup()` → 事件总线广播 `GameEvent.OnTurnEnded`
        // → `TriggerRegistry.EventToTiming` 映射到 `EffectTiming.OnTurnEnded`
        // → 收集 `WM071_4_EndSearchDreamCharacter` 入堆 → `Settle` 结算。

        /// <summary>
        /// 布景：WM071 真卡在地区（控制者 1），牌库底放一张「梦境角色」当检索目标。
        /// 返回时还没进结束步骤。
        /// <para>
        /// 用**真卡** `Load("WM","WM071_beilandanna")` 而不是探针：`EffectTiming.OnTurnEnded`
        /// 与 `Scope=AreaZone` 的收集依赖卡上真实的 `EffectDataList`，探针造不出这个时机。
        /// </para>
        /// <para>
        /// 不清空牌库：`StartMatch` 发的真卡里可能本来就有梦境/梦魇角色，多几张候选不影响
        /// 「按 UID 选中目标那张」；筛选是否生效由上面提到的 `WmCardTextGapTests` 那条负责。
        /// </para>
        /// </summary>
        private static (GameInitializer Game, CardInstance Source, CardInstance Dream,
            JzWmChoiceGateway Gateway) SetupWm071EndStep()
        {
            var g = JzWmFixture.Game();
            var source = JzWmFixture.Field(g, JzWmFixture.Load("WM", "WM071_beilandanna"), 1);
            var dream = g.CardManager.CreateCardInstance(JzWmFixture.Probe("dream", "梦境"), 1);
            g.ZoneManager.MoveToDeckBottom(dream, 1, false);
            var gw = new JzWmChoiceGateway();
            g.EffectEngine.InputGateway = gw;
            return (g, source, dream, gw);
        }

        /// <summary>
        /// 【D04·WM071】卡文最后一句「**然后洗牌**」的取证。
        /// <para>
        /// 四个去向（手牌／封印／暗藏进场／放弃）的**落点**与「待答期间不迁区」已由
        /// `WmCardTextGapTests.TestWM071_结束步骤检索按选择去向且待答期间不迁区` 逐个验过；
        /// 那条用例没覆盖的只有"洗牌"这一维，所以这里不重复建用例，只补这一句。
        /// </para>
        /// <para>
        /// 牌序不能作证（三张牌洗完有 1/6 概率还原原序），因此把 `DeckManager` 的随机源包一层计数。
        /// 之所以要四个分支都验：引擎在 `ResolveSearchWithDestinationChoiceAsync` 用 `finally` 收尾，
        /// 连"中途判无效直接 return"的路径都会洗牌。若有人把 `finally` 挪成方法末尾一行，
        /// 放弃与失败两条路径就会漏洗 —— 而那正是卡文明写「然后洗牌」的位置。
        /// </para>
        /// </summary>
        [Scenario("SCN-WM071-END-STEP-STILL-SHUFFLE")]
        public void TestWM071_结束步骤检索_四种去向之后都洗一次牌()
        {
            foreach (string dest in new[] { "手牌", "封印", "暗藏进场", null })
            {
                var s = SetupWm071EndStep();
                var g = s.Game;
                var host = JzWmFixture.Field(g, JzWmFixture.Probe("host"), 2);
                int deckBefore = g.TurnManager.GetDeckOf(1).Count;

                // 只数 `Shuffle`：`Next()` 在检索里不会被调用，不影响判定。
                var counting = new CountingRandomSource(g.RandomSource);
                typeof(DeckManager).GetField("_rng", System.Reflection.BindingFlags.Instance
                    | System.Reflection.BindingFlags.NonPublic)!.SetValue(g.DeckManager, counting);

                s.Gateway.Choose = req => req.RequestKind switch
                {
                    ChoiceRequest.Kind.SelectDeckCard => new ChoiceResult { SelectedUid = s.Dream.UID },
                    ChoiceRequest.Kind.SelectTarget => new ChoiceResult { SelectedUid = host.UID },
                    _ when dest == null => new ChoiceResult { Cancelled = true },
                    _ => new ChoiceResult { SelectedUid = dest },
                };

                // 真实阶段入口（不是反射 `DoCleanup`）：同时证明 EndCleanup 确实映射到 OnTurnEnded。
                g.TurnManager.EnterPhase(TurnManager.TurnPhase.EndCleanup);
                JzWmFixture.Settle(g);

                Assert.AreEqual(1, counting.Shuffles,
                    $"卡文「然后洗牌」：去向={dest ?? "放弃"} 之后必须恰好洗一次牌");
                if (dest == null)
                {
                    Assert.AreEqual(CardZone.Deck, s.Dream.CurrentZone, "放弃 ⇒ 牌留在牌库，不被取走");
                    Assert.AreEqual(deckBefore, g.TurnManager.GetDeckOf(1).Count, "放弃后牌库张数不变");
                }
            }
        }

        /// <summary>把洗牌调用记成可断言的次数（见「放弃去向仍洗牌」用例：牌序无法证明洗过）。</summary>
        private sealed class CountingRandomSource : Script.Game.IRandomSource
        {
            private readonly Script.Game.IRandomSource _inner;
            public int Shuffles;
            public CountingRandomSource(Script.Game.IRandomSource inner) => _inner = inner;
            public int Next(int maxExclusive) => _inner.Next(maxExclusive);
            public int Next(int minInclusive, int maxExclusive) => _inner.Next(minInclusive, maxExclusive);
            public void Shuffle<T>(System.Collections.Generic.IList<T> list) { Shuffles++; _inner.Shuffle(list); }
        }
        [Scenario("SCN-WM092-WIRING-CA9F69329A")]
        [Scenario("SCN-WM092-BOUNDARY-CA9F69329A")]
        public void TestWM092_一次性隐秘加成只用于下一次真实对抗并到期清理()
        {
            var g = JzWmFixture.Game();
            for (int pid = 1; pid <= 2; pid++)
            {
                foreach (var c in g.CardManager.GetHandCardsByOwner(pid).ToArray()) g.ZoneManager.MoveToGraveyard(c, pid);
                foreach (var c in g.TurnManager.GetDeckOf(pid).ToArray())
                { g.TurnManager.RemoveCardFromDeckOf(pid, c); g.ZoneManager.MoveToGraveyard(c, pid); }
                var t = JzWmFixture.Probe("shown" + pid); t.Cost = 1;
                var shown = g.CardManager.CreateCardInstance(t, pid); g.ZoneManager.MoveToHand(shown, pid);
            }
            var source = JzWmFixture.Field(g, JzWmFixture.Probe("bonus"));
            var plan = g.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM092_jihuashenmixueyanjiu"), 1);
            g.ZoneManager.AttachAndRegister(plan, g.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);
            plan.IsPlanFaceDown = true; g.CardManager.AddCounter(plan, "推进标志", 3);
            var ability = plan.EffectiveEffects.First(e => e.EffectId == "WM092_4_NextDuelBonus");
            g.TurnManager.PriorityPlayerId = 1; g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            Assert.IsTrue(g.PlayerActionService.ActivateAbility(plan, ability, null), "真实计划支付牺牲费用发动");
            Assert.AreEqual(CardZone.Graveyard, plan.CurrentZone, "先支付牺牲，不能等结算才牺牲");
            JzWmFixture.Settle(g);
            JzWmGroupPrimitiveTests.Run(g, source, ActionVerb.SecretDuel);
            Assert.AreEqual(1, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret), "1比1时本次+3获胜");
            JzWmGroupPrimitiveTests.Run(g, source, ActionVerb.SecretDuel);
            Assert.AreEqual(1, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret), "下一次恢复平手，不重复使用+3");
            JzWmGroupPrimitiveTests.Run(g, source, ActionVerb.NextSecretDuelBonus, new[] { "5" });
            g.EffectEngine.ExpireTurnEndEffects(g.EffectEngine.CurrentTurn);
            JzWmGroupPrimitiveTests.Run(g, source, ActionVerb.SecretDuel);
            Assert.AreEqual(1, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret), "未用加成回合末过期");
        }
        public void TestWM017_参照槽角色才是伤害来源且按其图标取值()
        {
            var g = JzWmFixture.Game(); var spell = JzWmFixture.Field(g, JzWmFixture.Probe("caster"));
            var t = JzWmFixture.Probe("actor"); t.Strength = 2; t.FirstStrikeStrength = 1;
            var actor = JzWmFixture.Field(g, t); var victim = JzWmFixture.Field(g, JzWmFixture.Probe("victim"), 2);
            CardInstance seenSource = null; g.CardManager.DamagePreventer = (card, n, trauma) => { seenSource = g.CardManager.CurrentDamageSource; return false; };
            var e = new EffectData { Timing = EffectTiming.CharacterActivated,
                TargetSlots = new Array<TargetSlot>
                { new TargetSlot { Optional = false, ReferenceOnly = true, Spec = new TargetSpec { Kind = TargetKind.Character } },
                  new TargetSlot { Optional = false, Spec = new TargetSpec { Kind = TargetKind.Character } } },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.DealDamage, DamageSourceSlot = 1,
                    PerTargetValueExpr = "计数:图标:黑刀,白刀:自身", Args = new Array<string> { "$X" } } } };
            g.EffectEngine.ResolveEffect(e, spell, victim, victim.ZoneDetailId, -1, -1, -1,
                new List<TargetChoice> { TargetChoice.Card(actor.UID), TargetChoice.Card(victim.UID) });
            Assert.AreEqual(3, victim.Damage, "读取参照角色2+1个图标");
            Assert.AreEqual(actor, seenSource, "是选中角色造成伤害");
            Assert.AreEqual(0, actor.Damage, "参照槽不执行受伤动作");
        }
    }
}
