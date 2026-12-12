using System.Collections.Generic;
using System.Linq;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【XQ 卡效果·批 J】2026-11-03。五张卡、四条机制线：
    ///
    ///  · **XQ001 联会禁音使**（零新原语）：`Static + AbilityLockInArea{"触发,行动"} + SelfUntapped`；
    ///  · **XQ010 邪物克星 / XQ034 灵感**（手牌弃牌触发）：用户 2026-11-03 裁定
    ///    「手牌触发…**实际上是从手牌丢弃在墓地触发**，原本的描述可能造成程序上的误解」
    ///    ⇒ `OnDiscard` + `Scope = Graveyard` + `EventCardMustBeSelf`；
    ///  · **XQ019 熵力化身**（新增 `CannotBePlayedNormally` / `BoardMarkerAtLeast` / 地区落点）：
    ///    手牌行动0 从手牌放置进场到地区一，前提是**场上**（角色/地区/秘社/附属）≥4 个时间标志；
    ///  · **XQ032 面壁苦修**（零新原语）：`OnInvestigationWon + WinnerIsSelf`（用户口径：参考威名时机，
    ///    战斗对抗获胜换成效果/调查对抗获胜）+ 快速行动移除 4 个冥想标志 → 计分区 → 抓三张。
    /// </summary>
    public class XQCardBatchJTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/XQ/";

        // ==================== 夹具 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261114 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            return game;
        }

        private static PlayerCardData Load(string uid)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + uid + ".tres");
            Assert.IsNotNull(tmpl, $"{uid} 的 .tres 应可加载");
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static string Area(GameInitializer game, int index)
            => game.AreaManager.GetOrderedAreaUids()[index];

        private static CardInstance ProbeOnField(GameInitializer game, string uid, int pid, string area,
            int investigation = 0)
        {
            var tpl = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = 0,
                CategoryFlag = CardCategory.Character,
                Defense = 3,
                Investigation = investigation,
            };
            tpl.SubCategories.Add("人类");
            tpl._effectsInjected = true;
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static CardInstance CardInHand(GameInitializer game, string uid, int pid)
        {
            var c = game.CardManager.CreateCardInstance(Load(uid), pid);
            game.ZoneManager.MoveToHand(c, pid);
            return c;
        }

        private static int TimeMarkers(CardInstance c)
            => (c?.Counters != null && c.Counters.TryGetValue("时间标志", out int n)) ? n : 0;

        private static void ResolveStack(GameInitializer game)
        {
            for (int i = 0; i < 12 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        private static void GiveMana(GameInitializer game, int pid, int mana)
        {
            var tm = game.TurnManager;
            tm.FirstPlayerId = pid;
            tm.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            tm.PriorityPlayerId = pid;
            game.PlayerManager.GrantTemporaryMana(pid, mana);
        }

        private static int HandCount(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.Hand, pid)?.Count ?? 0;

        /// <summary>触发排序桩：全部触发按默认顺序直接入堆叠（"你可以"类不筛，一律入栈）。</summary>
        private sealed class EnterAllTriggerView : Script.Interfaces.ITriggerView
        {
            public void OpenTriggerOrderForPlayer(int ownerPlayerId,
                List<Script.Data.Effects.StackEffectInstance> triggers,
                System.Action<List<Script.Data.Effects.StackEffectInstance>> onEnterStack, System.Action onDone)
                => onEnterStack?.Invoke(triggers);

            public void RequestTargetSelection(Script.Data.Effects.StackEffectInstance trigger, List<string> validTargetUids,
                System.Action<string> onPicked)
            {
                string pick = (validTargetUids != null && validTargetUids.Count > 0) ? validTargetUids[0] : null;
                onPicked?.Invoke(pick);
            }

            public void RemoveOrderEntries(List<Script.Data.Effects.StackEffectInstance> pushed) { }
        }

        // ==================== 结构 ====================

        /// <summary>XQ001：静止效果 + 能力封锁"触发,行动" + 前提"未横置"。</summary>
        public void TestXQ001_结构_未横置时封锁本地区能力()
        {
            var tmpl = Load("XQ001_lianhuijinyinshi");
            Assert.IsNotNull(tmpl, "XQ001 应可加载");
            var e = Find(tmpl, "XQ001_1_SilenceLocalCharacterAbilities");
            Assert.IsNotNull(e, "应有『持续：只要…未横置，本地区角色不能发动触发/行动能力』");
            Assert.AreEqual(EffectTiming.Continuous, e.Timing,
                "与 `SkipAreaCombat`/`ExcludeCovertPower` 同款：持续效果 + `StaticEffects` 声明（登记表只在 Continuous 分支填充）");
            Assert.AreEqual(ZoneScope.AreaZone, e.Scope, "在争夺区常驻生效");
            Assert.IsNotNull(e.PrereqSpec, "『只要未横置』必须结构化声明，否则横置后不会撤销");
            Assert.AreEqual(PrereqKind.SelfUntapped, e.PrereqSpec.Kind, "前提＝来源卡自身未横置");
            Assert.IsNotNull(e.StaticEffects, "必须声明 StaticEffects");
            Assert.AreEqual(1, e.StaticEffects.Count, "一条静止规则");
            Assert.AreEqual(StaticKind.AbilityLockInArea, e.StaticEffects[0].Kind, "能力封锁");
            Assert.AreEqual("触发,行动", e.StaticEffects[0].Param, "卡文『触发能力和行动能力』＝两种都封");
        }

        /// <summary>XQ010：手牌触发＝被弃入墓地时；只认自己；落点地区一。</summary>
        public void TestXQ010_结构_弃入墓地后放置进场到地区一()
        {
            var tmpl = Load("XQ010_xiewukexing");
            var e = Find(tmpl, "XQ010_1_EnterFromGraveyardOnDiscard");
            Assert.IsNotNull(e, "应有『手牌触发：被弃掉时可放置进场』");
            Assert.AreEqual(EffectTiming.OnDiscard, e.Timing, "时机＝弃牌（唯一出口 TurnManager.DiscardCards）");
            Assert.AreEqual(ZoneScope.Graveyard, e.Scope,
                "`Scope`＝**结算时**所在区（此刻卡已入墓）；『触发时在手牌』由 `SourceZoneAtTrigger=Hand` 快照表达");
            Assert.IsTrue(e.EventCardMustBeSelf,
                "OnDiscard 是『任何卡被弃』都广播；缺这道门禁会让每张弃牌都引爆墓地里所有邪物克星");
            // 【XQ010·2026-11-09 用户裁定】卡文限定「**对手的卡牌或能力**令你弃掉」⇒ 必须判**致因**，
            // 不能用 `Always`（那样自己付费弃牌、回合结束弃牌也会触发）。
            Assert.AreEqual("DiscardCausedByEnemy", e.Condition.Predicate,
                "『对手的卡牌或能力令你弃掉』＝致因判定（不是弃牌者判定 `DiscardByEnemy`）");
            Assert.IsFalse(e.Forced, "卡文『你可以』");
            Assert.AreEqual(1, e.Actions.Count, "一条动作：放置进场");
            Assert.AreEqual(ActionVerb.MoveToZone, e.Actions[0].Verb, "从墓地移进争夺区");
            Assert.AreEqual("地区一", e.Actions[0].Args[4], "卡文『置于地区一』⇒ 走地区落点通道");
        }

        /// <summary>XQ034：快速行动（响应档）+ 弃牌触发里的『支付1，若你如此做，抓一张』。</summary>
        public void TestXQ034_结构_快速抓牌与弃牌触发的条件抓牌()
        {
            var tmpl = Load("XQ034_linggan");
            var quick = Find(tmpl, "XQ034_1_QuickDraw");
            Assert.IsNotNull(quick, "应有『快速行动：抓一张牌』");
            Assert.AreEqual(EffectTiming.OnSorceryCast, quick.Timing, "事务卡打出即结算");
            Assert.AreEqual(PlayTiming.Response, quick.PlayTiming, "『快速行动』＝可在响应窗口打出");

            var disc = Find(tmpl, "XQ034_2_DrawOnDiscardFromHand");
            Assert.IsNotNull(disc, "应有『手牌触发：从手牌弃掉灵感时』");
            Assert.AreEqual(EffectTiming.OnDiscard, disc.Timing, "弃牌时机");
            Assert.AreEqual(ZoneScope.Graveyard, disc.Scope,
                "`Scope`＝结算时所在区（已入墓）；『生效时仍在手牌』由 `SourceZoneAtTrigger=Hand` 表达（与卡文 FAQ 一致）");
            Assert.IsTrue(disc.EventCardMustBeSelf, "只认『弃掉的是灵感自己』");
            Assert.IsFalse(disc.Forced, "卡文『你可以』");
            // 【P02·2026-11-13】「你可以支付1」＝**发动时**的可选固定费用（`OptionalPayCost`），
            // 不再是动作链里的 `Pay`＋`ThenDependent`（那是"结算时再掏钱"，与"发动代价入堆叠前付清"不符）。
            Assert.AreEqual(1, disc.OptionalPayCost, "费用＝入堆叠前的可选固定 1（是/否两按钮）");
            Assert.AreEqual(1, disc.Actions.Count, "结算动作只剩『若你如此做：抓一张』（支付不占动作位）");
            Assert.AreEqual(ActionVerb.Draw, disc.Actions[0].Verb, "动作＝抓一张牌");
            Assert.IsFalse(disc.Actions[0].ThenDependent,
                "支付门禁已在入堆叠前完成 ⇒ 动作级不再需要 ThenDependent 传导");
        }

        /// <summary>XQ019：不能正面打出 + 手牌行动0 + 前提"场上≥4 时间标志" + 落点地区一。</summary>
        public void TestXQ019_结构_手牌行动0与场上标志前提()
        {
            var tmpl = Load("XQ019_shanglihuashen");
            Assert.IsTrue(tmpl.CannotBePlayedNormally,
                "卡文『不能正面打出或付费现身』⇒ 卡数据级标志（不是 StaticKind：静止效果要卡在场才生效）");

            var e = Find(tmpl, "XQ019_1_HandActionPlaceInAreaOne");
            Assert.IsNotNull(e, "应有『手牌行动0：从手中放置进场，置于地区一』");
            Assert.AreEqual(EffectTiming.CharacterActivated, e.Timing, "激活类能力");
            Assert.AreEqual(ZoneScope.HandZone, e.Scope, "【K27】手牌行动＝在手牌区发动");
            Assert.AreEqual(0, e.Cost, "卡文『手牌行动**0**』");
            Assert.AreEqual("行动", e.ActivateWindow, "『行动』＝限自己的行动步骤");
            Assert.IsNotNull(e.Condition, "『只能在场上有四个或更多时间标志时发动』必须声明条件");
            Assert.AreEqual("BoardMarkerAtLeast", e.Condition.Predicate, "场上（跨地区、含秘社）标志计数");
            Assert.AreEqual("时间标志,4", e.Condition.Param, "≥4 个时间标志");
            Assert.AreEqual("地区一", e.Actions[0].Args[4], "落点＝地区一");

            // 『灵体 杀伤3』两条关键词都在（灵体＝持续关键字授予；杀伤＝属性通道）
            bool hasSpirit = false, hasKill = false;
            foreach (var x in tmpl.EffectDataList)
            {
                if (x?.ContinuousGrants == null) continue;
                foreach (var g in x.ContinuousGrants)
                {
                    if (g.Kind == "Keyword" && g.Value == "灵体") hasSpirit = true;
                    if (g.Kind == "Attribute" && g.Value == "杀伤" && g.Amount == 3) hasKill = true;
                }
            }
            Assert.IsTrue(hasSpirit, "卡文『灵体』⇒ 必须授予【灵体】关键词（否则伤害防止永不生效）");
            Assert.IsTrue(hasKill, "卡文『杀伤3』⇒ 授予属性『杀伤』3");
        }

        /// <summary>XQ032：结附本方秘社 + 调查对抗获胜放标志 + 快速行动移除四个换三张。</summary>
        public void TestXQ032_结构_调查对抗获胜放标志与快速换牌()
        {
            var tmpl = Load("XQ032_mianbikuxiu");

            Assert.IsNotNull(tmpl.TargetRules, "必须有打出目标声明");
            Assert.AreEqual(1, tmpl.TargetRules.Count, "只许结附秘社");
            Assert.AreEqual(TargetKind.Council, tmpl.TargetRules[0].Kind, "目标＝秘社");
            Assert.IsTrue(tmpl.TargetRules[0].Restrictions.Contains(TargetRestriction.Friendly),
                "『本方秘社』⇒ 必须 Friendly（秘社目标池双方都扫，不筛会指向对手秘社）");
            Assert.AreEqual(1, tmpl.Score, "印刷分值 1（卡面『1分值』，不靠效果）");

            var onWin = Find(tmpl, "XQ032_1_MeditationOnInvestigationWon");
            Assert.IsNotNull(onWin, "应有『赢得调查对抗时放置冥想标志』");
            Assert.AreEqual(EffectTiming.OnInvestigationWon, onWin.Timing,
                "用户口径：调查对抗获胜＝与威名同一时机（战斗对抗获胜换成调查对抗获胜）");
            Assert.AreEqual("WinnerIsSelf", onWin.Condition?.Predicate, "只在本方获胜时触发");
            Assert.IsFalse(onWin.Forced, "卡文只写『触发：』、无『强制』⇒ 可放弃（十问 §三-3）");
            Assert.AreEqual(ActionVerb.PlaceCounter, onWin.Actions[0].Verb, "放置卡上标志");
            Assert.AreEqual("冥想标志", onWin.Actions[0].Args[0], "标志名＝冥想标志");

            var quick = Find(tmpl, "XQ032_2_RemoveFourToScoreAndDrawThree");
            Assert.IsNotNull(quick, "应有『快速行动：移除四个冥想标志 → 计分区 → 抓三张』");
            Assert.AreEqual(EffectTiming.AttachmentActivated, quick.Timing, "附属的激活能力");
            Assert.AreEqual("快速", quick.ActivateWindow, "『快速行动』");
            // 【P04·2026-11-13】条件式发动前提已撤掉：「不足四个不能发动」改由**代价候选**（`SelfOnly`）＋
            // 代价预检（`AtLeast`）双门禁，结算期不再重判（否则标志已被代价移除 ⇒ 条件恒假、抓牌被吞）。
            Assert.AreEqual("Always", quick.Condition?.Predicate ?? "Always",
                "标志已是发动代价 ⇒ 结算期不得再挂 `CardMarkerAtLeast`（会在代价付清后恒假、吞掉抓牌）");
            Assert.IsNotNull(quick.CounterCost, "代价必须是声明式的 `CounterCost`（旧实现写成结算动作 ⇒ 响应窗口里尚未付清）");
            Assert.IsTrue(quick.CounterCost.SelfOnly, "只数**本卡**身上的冥想标志（别的卡不能代付）");
            Assert.IsTrue(quick.CounterCost.AtLeast, "卡文『至少四个』＝4 是下限，不能固定成 4");
            Assert.AreEqual(4, quick.CounterCost.Amount, "下限 4");
            Assert.AreEqual("计分区", quick.CounterCost.MoveSourceToZone,
                "『将面壁苦修置入你的计分区』与标志移除同属一次入堆叠前支付");
            Assert.AreEqual(1, quick.Actions.Count, "结算动作只剩『抓三张』");
            Assert.AreEqual(ActionVerb.Draw, quick.Actions[0].Verb, "抓牌");
            Assert.AreEqual("3", quick.Actions[0].Args[0], "抓三张");
        }

        // ==================== 行为 ====================

        /// <summary>XQ001：同地区角色被封锁；横置来源 ⇒ 解除；别的地区不受影响。</summary>
        [Scenario("SCN-XQ001-ADMISSION-A773059553")]
        public void TestXQ001_封锁同地区角色且横置即解除()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            var a1 = Area(game, 1);

            var silence = game.CardManager.CreateCardInstance(Load("XQ001_lianhuijinyinshi"), 1);
            game.ZoneManager.MoveToArea(silence, a0, 1);

            var victimSameArea = ProbeOnField(game, "T_xqj001_victim_same", 2, a0);
            var victimOtherArea = ProbeOnField(game, "T_xqj001_victim_other", 2, a1);

            Assert.IsTrue(game.EffectEngine.IsAbilityLocked(victimSameArea, "行动"),
                "同地区角色不能发动『行动』能力");
            Assert.IsTrue(game.EffectEngine.IsAbilityLocked(victimSameArea, "触发"),
                "同地区角色不能发动『触发』能力");
            Assert.IsFalse(game.EffectEngine.IsAbilityLocked(victimOtherArea, "行动"),
                "另一地区的角色不受影响（按地区实时匹配）");

            silence.SetTapped(true);
            Assert.IsFalse(game.EffectEngine.IsAbilityLocked(victimSameArea, "行动"),
                "『只要未横置』⇒ 禁音使横置后封锁必须解除（前提丧失自动注销）");
        }

        [Scenario("SCN-XQ010-BATCH-SELF")]
        public void TestXQ010_暗夜密谋弃两张逐张触发且旁观只有一次()
        {
            var game = BtFixture.Game();
            foreach (var old in game.TurnManager.GetHandOf(2))
                game.ZoneManager.MoveToDeckBottom(old, 2);
            var observer = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC040_anpushamingfudeshinv"));
            var first = CardInHand(game, "XQ010_xiewukexing", 2);
            var second = CardInHand(game, "XQ010_xiewukexing", 2);
            var spell = BtFixture.Hand(game, "XG043_anyemimou");
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, null, null, null, -1, null, null,
                false, false, false, 2), "打出暗夜密谋指定对手");
            JzWmFixture.Invoke(game, "ResolveStackTop");
            var entries = game.StackManager.Entries;
            var seen = entries.Where(e => e.SourceCardUid == observer.UID).ToList();
            Assert.AreEqual(1, seen.Count, "旁观者只收集一次");
            Assert.AreEqual(2, seen[0].EventAmount, "旁观者读取整批实际弃牌数");
            foreach (var card in new[] { first, second })
            {
                Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "实际入墓后才入栈");
                Assert.AreEqual(1, entries.Count(e => e.SourceCardUid == card.UID), "各有一条手牌触发");
            }
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, first.CurrentZone, "首张进场");
            Assert.AreEqual(CardZone.AreaZone, second.CurrentZone, "次张也进场");

            var own = CardInHand(game, "XQ010_xiewukexing", 1);
            var filler = CardInHand(game, "XQ003_lichangshufu", 1);
            game.TurnManager.DiscardCards(1, new[] { filler, own }, 2, causePlayerId: 1, byEffect: true);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, own.CurrentZone, "本方致因的第二张不能触发");
        }

        [Scenario("SCN-XQ034-BATCH-SELF")]
        public void TestXQ034_同批两张灵感分别支付并抓牌()
        {
            var game = NewGame();
            GiveMana(game, 1, 2);
            var gw = TestGateway.Install(game, new AutoAnswerGateway { ForceChoiceFirst = true });
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());
            var first = CardInHand(game, "XQ034_linggan", 1);
            var second = CardInHand(game, "XQ034_linggan", 1);
            int before = HandCount(game, 1);
            game.TurnManager.DiscardCards(1, new[] { first, second }, 2, causePlayerId: 2, byEffect: true);
            Assert.AreEqual(2, gw.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice), "逐张询问支付");
            Assert.AreEqual(0, game.PlayerManager.GetAvailableMana(1), "两张各付一");
            Assert.AreEqual(2, game.StackManager.Entries.Count, "分别入栈");
            Assert.AreEqual(CardZone.Graveyard, second.CurrentZone, "结算前已在墓地");
            ResolveStack(game);
            Assert.AreEqual(before, HandCount(game, 1), "弃二抓二");
        }

        /// <summary>XQ010：**对手**令你弃掉 ⇒ 进墓地后触发 ⇒ 从墓地放置进场，落在**地区一**。</summary>
        [Scenario("SCN-XQ010-ADMISSION-0D5F3CEEBE")]
        public void TestXQ010_弃入手牌后在墓地触发并落地区一()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());

            var card = CardInHand(game, "XQ010_xiewukexing", 1);
            Assert.AreEqual(CardZone.Hand, card.CurrentZone, "前置：在手牌");

            // 致因＝玩家 2（对手的卡牌/能力）⇒ 卡文「对手的…令你弃掉」成立
            game.TurnManager.DiscardCards(1, new List<CardInstance> { card }, causePlayerId: 2, byEffect: true);

            Assert.IsTrue(game.StackManager.Entries.Count > 0,
                "弃牌应收集到『手牌触发』并入场堆叠（说明 Scope=Graveyard 的生效区判定通过了）");
            ResolveStack(game);

            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, "触发后应放置进场（从墓地回到争夺区）");
            Assert.AreEqual(a0, card.ZoneDetailId, "落点＝地区一（卡文『置于地区一』）");
            Assert.IsFalse(card.IsCovert, "卡文没写『暗藏』⇒ 正面进场");
        }

        /// <summary>XQ010 负例：弃掉的**不是本卡** ⇒ 墓地里那张邪物克星不触发（事件卡门禁）。</summary>
        [Scenario("SCN-XQ010-ADMISSION-28B5091E4D")]
        public void TestXQ010_别的卡被弃时不触发()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());

            // 先把邪物克星放进墓地（模拟它此前已被弃掉），再弃一张**别的**卡
            var xiewu = game.CardManager.CreateCardInstance(Load("XQ010_xiewukexing"), 1);
            game.ZoneManager.MoveToGraveyard(xiewu, 1);

            var other = new PlayerCardData
            {
                UID = "T_xqj010_other",
                CardName = "探针_无关牌",
                Cost = 0,
                CategoryFlag = CardCategory.Sorcery,
                Defense = -1,
            };
            other._effectsInjected = true;
            var otherCard = game.CardManager.CreateCardInstance(other, 1);
            game.ZoneManager.MoveToHand(otherCard, 1);

            game.TurnManager.DiscardCards(1, new List<CardInstance> { otherCard });
            ResolveStack(game);

            Assert.AreEqual(CardZone.Graveyard, xiewu.CurrentZone,
                "弃的是别的牌 ⇒ 墓地里那张邪物克星**不能**被事件卡门禁放行（否则每次弃牌都会把它捞回场上）");
            Assert.IsFalse(string.Equals(xiewu.ZoneDetailId, a0, System.StringComparison.Ordinal),
                "更不该落到地区一");
        }

        /// <summary>
        /// XQ010 负例（2026-11-09 用户裁定）：**没有对手致因**的弃牌不触发——
        /// 卡文是「**对手的卡牌或能力**令你弃掉」，自己付费弃牌、回合结束手牌上限弃牌都不算。
        /// 把 `Condition` 写回 `Always` ⇒ 本用例红（这正是判据 `DiscardCausedByEnemy` 的存在意义）。
        /// </summary>
        [Scenario("SCN-XQ010-ADMISSION-0ADBE979FF")]
        public void TestXQ010_自己弃牌不触发()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());

            var card = CardInHand(game, "XQ010_xiewukexing", 1);
            // 无致因（缺省 causePlayerId＝-1）：等同于"自己主动弃 / 规则弃牌"
            game.TurnManager.DiscardCards(1, new List<CardInstance> { card });
            ResolveStack(game);

            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone,
                "没有对手致因 ⇒ 不进堆叠、不被放置进场（负例：条件写成 Always 这条就红）");
            Assert.IsFalse(string.Equals(card.ZoneDetailId, a0, System.StringComparison.Ordinal),
                "更不该落到地区一");
        }

        /// <summary>
        /// XQ010 负例②：**自己**作为致因（"你付费弃一张"的场景）同样不触发。
        /// 与上一条区分：这条 `causePlayerId` 有值，但等于卡主 ⇒ 谓词判"非对手"。
        /// </summary>
        [Scenario("SCN-XQ010-ADMISSION-4D8B6E196D")]
        public void TestXQ010_致因是自己时不触发()
        {
            var game = NewGame();
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());

            var card = CardInHand(game, "XQ010_xiewukexing", 1);
            game.TurnManager.DiscardCards(1, new List<CardInstance> { card }, causePlayerId: 1, byEffect: true);
            ResolveStack(game);

            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone,
                "致因＝自己（付费弃牌）⇒ 不触发（负例：谓词写成『致因≠-1』这条就红）");
        }

        /// <summary>XQ034：从手牌弃掉 ⇒ 问「是否支付1」⇒ 支付则抓一张（P02：费用在入堆叠前付）。</summary>
        [Scenario("SCN-XQ034-ADMISSION-B7137A2A33")]
        public void TestXQ034_弃掉时支付一抓一张()
        {
            var game = NewGame();
            GiveMana(game, 1, 3);
            // 【P02】可选费用经网关询问（`Kind.ForceChoice` 两按钮）；ForceChoiceFirst=true ⇒ 选『支付 1』
            var gw = TestGateway.Install(game, new AutoAnswerGateway { ForceChoiceFirst = true });
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());

            var card = CardInHand(game, "XQ034_linggan", 1);
            int before = HandCount(game, 1);
            int manaBefore = game.PlayerManager.GetAvailableMana(1);

            game.TurnManager.DiscardCards(1, new List<CardInstance> { card });
            Assert.AreEqual(1, gw.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice),
                "入堆叠前必须问『是否支付 1』（`OptionalPayCost`）");
            Assert.AreEqual(manaBefore - 1, game.PlayerManager.GetAvailableMana(1),
                "费用在**入堆叠前**已扣（不是结算时才扣）");
            Assert.IsTrue(game.StackManager.Entries.Count > 0, "支付后该触发入堆叠");
            ResolveStack(game);

            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "触发时/之后卡都在墓地（用户口径）");
            // 弃掉 1 张（-1）、抓 1 张（+1）⇒ 净值不变
            Assert.AreEqual(before, HandCount(game, 1), "支付成功 ⇒ 抓一张（弃1 抓1 净值不变）");
        }

        /// <summary>
        /// XQ034 负例：**付不出**那 1 点 ⇒ 连问都不问，整条不入堆叠、不抓牌（`CanPayOptionalTriggerCost`）。
        /// 守的是"支付失败不得白抓"——把费用清空后弃牌，手牌只少 1 张。
        /// </summary>
        [Scenario("SCN-XQ034-ADMISSION-AFC8420331")]
        public void TestXQ034_付不出费用时不抓牌()
        {
            var game = NewGame();
            // 手动把费用压到 0（不备任何资金）
            game.TurnManager.FirstPlayerId = 1;
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            game.PlayerManager.GrantTemporaryMana(1, 0);
            var gw = TestGateway.Install(game, new AutoAnswerGateway { ForceChoiceFirst = true });
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());

            var card = CardInHand(game, "XQ034_linggan", 1);
            int before = HandCount(game, 1);
            Assert.AreEqual(0, game.PlayerManager.GetAvailableMana(1), "前置：没有可用费用");

            game.TurnManager.DiscardCards(1, new List<CardInstance> { card });
            Assert.AreEqual(0, gw.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice),
                "付不起 ⇒ **不弹窗**（2026-09 用户口径：付不起就不问）");
            Assert.IsTrue(game.StackManager.IsEmpty, "付不起 ⇒ 该触发不入堆叠");
            ResolveStack(game);

            Assert.AreEqual(before - 1, HandCount(game, 1),
                "付不出 1 ⇒ 只少掉被弃的那张（不能白抓）");
        }

        [Scenario("SCN-XQ019-ACTIVATE-ONLY")]
        public void TestXQ019_响应降至三枚仍进场但换手牌身份失效()
        {
            foreach (bool replaceHand in new[] { false, true })
            {
                var game = NewGame();
                GiveMana(game, 1, 2);
                var holder = ProbeOnField(game, "xq019_live", 1, Area(game, 0));
                holder.AddCounter("时间标志", 4);
                var card = CardInHand(game, "XQ019_shanglihuashen", 1);
                var action = Find(card.PlayerTemplate, "XQ019_1_HandActionPlaceInAreaOne");
                Assert.IsTrue(game.EffectEngine.ActivateAbility(card, action, null), "四枚时发动");
                holder.RemoveCounter("时间标志", 1);
                Assert.AreEqual(3, TimeMarkers(holder), "响应降至三枚");
                if (replaceHand)
                {
                    game.CardManager.MoveCardToGraveyard(card);
                    game.CardManager.ReturnCardToHand(card);
                }
                ResolveStack(game);
                Assert.AreEqual(replaceHand ? CardZone.Hand : CardZone.AreaZone, card.CurrentZone,
                    "不复检标志数，保留来源手牌身份锁");
            }
        }

        /// <summary>XQ019：场上 4 个时间标志（角色 2 + 地区 1 + 附属 1）⇒ 可发动，从手牌进地区一。</summary>
        [Scenario("SCN-XQ019-ADMISSION-20E01F8B23")]
        public void TestXQ019_场上四个时间标志时从手牌进地区一()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            GiveMana(game, 1, 2);

            // 角色身上 2 个
            var holder = ProbeOnField(game, "T_xqj019_holder", 1, a0);
            holder.AddCounter("时间标志", 2);

            // 地区卡上 1 个（**本批新增的检查面之一**）
            var areaCard = game.CardManager.GetInstance(a0);
            Assert.IsNotNull(areaCard, "前置：地区卡实例存在");
            areaCard.AddCounter("时间标志", 1);

            // 附属上 1 个（另一方阵营，证明『场上所有』不分敌我）
            var attTpl = new PlayerCardData
            {
                UID = "T_xqj019_att",
                CardName = "探针_附属",
                Cost = 0,
                CategoryFlag = CardCategory.Attachment,
                Defense = -1,
            };
            attTpl._effectsInjected = true;
            var att = game.CardManager.CreateCardInstance(attTpl, 2);
            game.ZoneManager.MoveToAttachedZone(att, a0, 2);
            att.AddCounter("时间标志", 1);

            Assert.AreEqual(4, EffectValueResolver.CountMarkersOnBoard("时间标志", game.CardManager),
                "前置：场上共 4 个时间标志（角色 2 + 地区 1 + 附属 1）");

            var card = CardInHand(game, "XQ019_shanglihuashen", 1);
            var e = Find(card.PlayerTemplate, "XQ019_1_HandActionPlaceInAreaOne");

            Assert.IsTrue(ActivateEligibility.CanActivateEffect(card, e, game.TurnManager,
                    game.PlayerManager, game.CardManager),
                "场上 ≥4 个时间标志 ⇒ 手牌行动0 应可发动");
            Assert.IsTrue(game.EffectEngine.ActivateAbility(card, e, null), "发动成功");
            ResolveStack(game);

            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, "从手牌放置进场");
            Assert.AreEqual(a0, card.ZoneDetailId, "落点＝地区一");
        }

        /// <summary>
        /// XQ019 负例：场上只有 3 个时间标志 ⇒ **不生成激活候选**
        /// （`ConditionAllowsActivation` 拦在发动前，不是"点了才失败"）。
        /// 同时也证明**秘社卡上的标志被数到了**：把地区那张 1 个拿走换成秘社上的 1 个，总数仍是 4。
        /// </summary>
        [Scenario("SCN-XQ019-ADMISSION-5ABD874068")]
        public void TestXQ019_标志不足三个时不能发动且秘社标志算数()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            GiveMana(game, 1, 2);

            var holder = ProbeOnField(game, "T_xqj019_holder2", 1, a0);
            holder.AddCounter("时间标志", 2);
            var areaCard = game.CardManager.GetInstance(a0);
            areaCard.AddCounter("时间标志", 1);

            var card = CardInHand(game, "XQ019_shanglihuashen", 1);
            var e = Find(card.PlayerTemplate, "XQ019_1_HandActionPlaceInAreaOne");

            Assert.AreEqual(3, EffectValueResolver.CountMarkersOnBoard("时间标志", game.CardManager),
                "前置：场上只有 3 个时间标志");
            Assert.IsFalse(ActivateEligibility.CanActivateEffect(card, e, game.TurnManager,
                    game.PlayerManager, game.CardManager),
                "不足 4 个 ⇒ 连候选都不该生成");
            Assert.AreEqual(CardZone.Hand, card.CurrentZone, "没发动 ⇒ 还在手里");

            // 秘社卡上再加 1 个 ⇒ 总数 4 ⇒ 应该能发动（秘社是玩家 2026-11-03 点名的第三个检查面）
            var councils = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1);
            Assert.IsTrue(councils != null && councils.Count > 0, "前置：本方秘社区应有秘社");
            councils[0].AddCounter("时间标志", 1);

            Assert.AreEqual(4, EffectValueResolver.CountMarkersOnBoard("时间标志", game.CardManager),
                "秘社卡上的时间标志必须计入『场上』");
            Assert.IsTrue(ActivateEligibility.CanActivateEffect(card, e, game.TurnManager,
                    game.PlayerManager, game.CardManager),
                "补上秘社那 1 个 ⇒ 达到 4 个，应恢复可发动");
        }

        /// <summary>
        /// XQ019 负例：卡文『不能正面打出』⇒ `PlayCard` 必须拒绝。
        ///
        /// ⚠ **不能用真实卡直接测**：XQ019 的印刷费用是 `-1`（"不能正打"的卡本来就没有费用），
        /// `PlayCard` 里有一条既有的"费用 &lt; 0 ⇒ 不可正常打出"门禁 ⇒ 无论本标志在不在，打出都会失败，
        /// 断言恒绿（本次负例实测抓到的**假绿**）。故用**费用 0 的探针模板**做对照实验：
        ///   · 对照组（同模板、标志 false）⇒ 必须能打出（证明探针本身是合法的）；
        ///   · 实验组（标志 true）⇒ 必须被拒（证明拒绝确实来自本标志）。
        /// 真实卡自身的标志由结构用例断言 `tmpl.CannotBePlayedNormally`。
        /// </summary>
        [Scenario("SCN-XQ019-ADMISSION-2CE39E9D91")]
        public void TestXQ019_不能正面打出()
        {
            var game = NewGame();
            GiveMana(game, 1, 6);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());

            PlayerCardData Probe(bool cannotNormal)
            {
                var t = new PlayerCardData
                {
                    UID = "T_xqj019_forbid_" + (cannotNormal ? "on" : "off"),
                    CardName = "探针_正打禁令",
                    Cost = 0,                      // 必须 ≥0：否则命中"费用非法"门禁，测不到本标志
                    CategoryFlag = CardCategory.Character,
                    Defense = 1,
                    CannotBePlayedNormally = cannotNormal,
                };
                t.SubCategories.Add("人类");
                t._effectsInjected = true;
                return t;
            }

            // 对照组：同样费用 0、同样门禁环境，只有标志不同 ⇒ 必须能打出
            var allowed = game.CardManager.CreateCardInstance(Probe(false), 1);
            game.ZoneManager.MoveToHand(allowed, 1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, allowed.UID, null, null, null, -1, null),
                "前置（对照组）：费用 0、无本标志的角色应能正常打出（否则本用例测的就不是『禁令』）");
            ResolveStack(game);

            // 实验组：其余都一样，只多了『不能正面打出』
            var forbidden = game.CardManager.CreateCardInstance(Probe(true), 1);
            game.ZoneManager.MoveToHand(forbidden, 1);

            Assert.IsFalse(game.TurnManager.PlayCard(1, forbidden.UID, null, null, null, -1, null),
                "『不能正面打出』⇒ 即使费用为 0、时机合法也必须拒绝");
            Assert.AreEqual(CardZone.Hand, forbidden.CurrentZone, "被拒 ⇒ 卡留在手牌");

            // 真实卡：印刷值本身也不该被"顺手打出来"
            var real = CardInHand(game, "XQ019_shanglihuashen", 1);
            Assert.IsFalse(game.TurnManager.PlayCard(1, real.UID, null, null, null, -1, null),
                "真实卡同样打不出（费用 -1 与禁令双保险）");
            Assert.AreEqual(CardZone.Hand, real.CurrentZone, "真实卡留在手牌");
        }

        /// <summary>XQ032：本方赢得调查对抗 ⇒ 在本卡上放一个冥想标志。</summary>
        [Scenario("SCN-XQ032-ADMISSION-79B7D60735")]
        public void TestXQ032_赢得调查对抗时放置冥想标志()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());

            // 本卡结附在**本方秘社**上（附属区；AttachTarget 生效区）
            var card = game.CardManager.CreateCardInstance(Load("XQ032_mianbikuxiu"), 1);
            game.ZoneManager.MoveToAttachedZone(card, a0, 1);

            // P1 在 a0 有调查 3 的角色，P2 没有 ⇒ P1 赢调查对抗
            var investigator = ProbeOnField(game, "T_xqj032_inv", 1, a0, investigation: 3);
            Assert.IsNotNull(investigator, "前置：本方调查角色在场");

            game.CombatManager.ResolveAreaCombat(CombatManager.CombatType.Investigation, a0, 1, null);
            ResolveStack(game);

            Assert.AreEqual(1, card.Counters.TryGetValue("冥想标志", out int m1) ? m1 : 0,
                "本方获胜 ⇒ 放置一个冥想标志");
        }

        /// <summary>XQ032 负例：**对手**赢得调查对抗 ⇒ 不放标志（`WinnerIsSelf` 门禁）。</summary>
        [Scenario("SCN-XQ032-ADMISSION-60795A5183")]
        public void TestXQ032_对手赢得调查对抗时不放标志()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());

            var card = game.CardManager.CreateCardInstance(Load("XQ032_mianbikuxiu"), 1);
            game.ZoneManager.MoveToAttachedZone(card, a0, 1);

            // 只有 P2 有调查角色 ⇒ P2 赢
            ProbeOnField(game, "T_xqj032_enemy_inv", 2, a0, investigation: 3);

            game.CombatManager.ResolveAreaCombat(CombatManager.CombatType.Investigation, a0, 1, null);
            ResolveStack(game);

            int m = card.Counters.TryGetValue("冥想标志", out int v) ? v : 0;
            Assert.AreEqual(0, m, "对手获胜 ⇒ 本卡不放标志（不能只看『有人获胜』）");
        }

        /// <summary>XQ032：四个冥想标志 ⇒ 移除四个 + 置入计分区 + 抓三张。</summary>
        [Scenario("SCN-XQ032-ADMISSION-3D50CCCFED")]
        public void TestXQ032_移除四个冥想标志后计分区并抓三张()
        {
            var game = NewGame();
            var a0 = Area(game, 0);

            var card = game.CardManager.CreateCardInstance(Load("XQ032_mianbikuxiu"), 1);
            game.ZoneManager.MoveToAttachedZone(card, a0, 1);
            card.AddCounter("冥想标志", 4);

            int before = HandCount(game, 1);
            var e = Find(card.PlayerTemplate, "XQ032_2_RemoveFourToScoreAndDrawThree");

            Assert.IsTrue(game.EffectEngine.ActivateAbility(card, e, null), "四个冥想标志 ⇒ 可以发动");
            ResolveStack(game);

            int left = card.Counters.TryGetValue("冥想标志", out int v) ? v : 0;
            Assert.AreEqual(0, left, "移除四个 ⇒ 清零");
            Assert.AreEqual(CardZone.ScoreZone, card.CurrentZone, "然后置入**你的计分区**");
            Assert.AreEqual(before + 3, HandCount(game, 1), "最后抓三张");
        }

        /// <summary>XQ032 负例：只有三个冥想标志 ⇒ 不生成激活候选（`CardMarkerAtLeast` 发动前提）。</summary>
        [Scenario("SCN-XQ032-ADMISSION-40B1D9E66E")]
        public void TestXQ032_冥想标志不足四个时不能发动()
        {
            var game = NewGame();
            var a0 = Area(game, 0);

            var card = game.CardManager.CreateCardInstance(Load("XQ032_mianbikuxiu"), 1);
            game.ZoneManager.MoveToAttachedZone(card, a0, 1);
            card.AddCounter("冥想标志", 3);

            var e = Find(card.PlayerTemplate, "XQ032_2_RemoveFourToScoreAndDrawThree");
            int before = HandCount(game, 1);

            Assert.IsFalse(ActivateEligibility.CanActivateEffect(card, e, game.TurnManager,
                    game.PlayerManager, game.CardManager),
                "只有 3 个 ⇒ 不该生成候选");
            Assert.IsFalse(game.EffectEngine.ActivateAbility(card, e, null), "即使硬调也必须被结算门禁拒绝");
            Assert.AreEqual(3, card.Counters.TryGetValue("冥想标志", out int v) ? v : 0,
                "标志不能被部分移除（费用型 fail-closed）");
            Assert.AreEqual(CardZone.AttachedZone, card.CurrentZone, "更不该进计分区");
            Assert.AreEqual(before, HandCount(game, 1), "更不该抓三张");
        }

        // ==================== XQ016 进场触发 × XQ001 能力封锁（2026-11-08 用户报障） ====================

        private static string ReadSource(string relPath)
        {
            string abs = global::Godot.ProjectSettings.GlobalizePath("res://" + relPath);
            try { return global::System.IO.File.Exists(abs) ? global::System.IO.File.ReadAllText(abs) : null; }
            catch (global::System.Exception) { return null; }
        }

        /// <summary>剔除整行 `//` 注释：`Contains("Foo()")` 会命中 `// Foo();`，把代码注释掉就假绿。</summary>
        private static string StripCommentLines(string src)
        {
            var kept = new List<string>();
            foreach (var line in src.Replace("\r\n", "\n").Split('\n'))
                if (!line.TrimStart().StartsWith("//", System.StringComparison.Ordinal)) kept.Add(line);
            return string.Join("\n", kept);
        }

        /// <summary>
        /// 🔴 **用户 2026-11-08 报障的真相**：「XQ016 法务部律师团进场触发不触发」。
        /// 现场日志（`user://logs/uwpro.log`）：
        /// <code>
        /// 🛠️ 执行PM命令: move 1 inst_80 1
        /// ⟳ 前提达成，持续效果 XQ001_1_SilenceLocalCharacterAbilities 现已生效
        /// ⊘ 能力封锁登记：联会禁音使 → 本地区角色不能发动触发/行动
        /// [Trigger] 事件 EnterTrigger 上下文: src=法务部律师团, area=inst_120
        /// [Trigger] EnterTrigger 扫描完成: 扫描=0, 区域过滤跳过=16, 收集=0
        /// </code>
        /// 同地区有一张**未横置**的 XQ001 联会禁音使，而卡文是「所有本地区的角色不能发动触发能力」
        /// —— **含己方**。所以「不触发」是**规则正确**，不是 bug。
        /// 本用例把这条钉死：防止将来被当成 bug 而放开 XQ001 的封锁范围（那会变成真 bug）。
        /// </summary>
        public void TestXQ016_同地区未横置的禁音使封掉本方进场触发()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            var a1 = Area(game, 1);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());

            var silence = game.CardManager.CreateCardInstance(Load("XQ001_lianhuijinyinshi"), 1);
            game.ZoneManager.MoveToArea(silence, a0, 1);
            // 合法目标：另一个本方角色。**必须有**，否则"不收集"可能只是"无合法目标"，测不纯。
            var ally = ProbeOnField(game, "T_xqj016_ally", 1, a1);

            var card = game.CardManager.CreateCardInstance(Load("XQ016_fawubulvshituan"), 1);
            game.ZoneManager.MoveToHand(card, 1);
            game.ZoneManager.MoveToArea(card, a0, 1);

            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, "前置：卡确实进了争夺区（否则测的是别的东西）");
            Assert.IsTrue(game.EffectEngine.IsAbilityLocked(card, "触发"),
                "前置：此刻它确实被封锁（否则本用例证明不了封锁就是原因）");
            Assert.IsNotNull(game.EffectEngine.FindAbilityLockSource(card, "触发"),
                "可观测性：必须能查回封锁来源（日志要靠它打印『被谁封的』）");
            Assert.AreEqual("联会禁音使",
                game.EffectEngine.FindAbilityLockSource(card, "触发")?.PlayerTemplate?.CardName,
                "封锁来源应正是同地区那张联会禁音使");

            ResolveStack(game);

            Assert.IsFalse(silence.IsCovert || ally.IsCovert,
                "同地区有未横置的联会禁音使 ⇒ 本方角色的『触发能力』被封 ⇒ XQ016 进场触发**不得收集**（卡文含己方）");
        }

        /// <summary>
        /// XQ016 的**正例**（同一副现场，只把禁音使横置）：封锁随前提丧失自动解除，
        /// 进场触发应正常收集、结算并把目标翻面为暗藏者。它与上一条组成配对——
        /// 少了这条，"不收集"也可能是任何别的 bug（例如无合法目标 / 取目标失败）。
        /// 判据落在**效果**而不是"堆叠里还有没有条目"：触发会在同一调用栈内被结算清空，
        /// 断言堆叠必然假红（实测：日志已 `触发收集` + `入栈`，`Entries` 却已空）。
        /// </summary>
        public void TestXQ016_禁音使横置后进场触发正常收集()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            var a1 = Area(game, 1);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());

            var silence = game.CardManager.CreateCardInstance(Load("XQ001_lianhuijinyinshi"), 1);
            game.ZoneManager.MoveToArea(silence, a0, 1);
            var ally = ProbeOnField(game, "T_xqj016_ally2", 1, a1);   // 另一个本方角色（候选）

            silence.SetTapped(true);   // 卡文"只要…未横置" ⇒ 横置即失效
            Assert.IsFalse(game.EffectEngine.IsAbilityLocked(silence, "触发"),
                "前置：横置后封锁必须已解除（否则下一条断言说明不了问题）");

            var card = game.CardManager.CreateCardInstance(Load("XQ016_fawubulvshituan"), 1);
            game.ZoneManager.MoveToHand(card, 1);
            game.ZoneManager.MoveToArea(card, a0, 1);
            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, "前置：卡确实进了争夺区");
            Assert.IsFalse(silence.IsCovert || ally.IsCovert, "前置：触发结算前两张都该是正面");

            ResolveStack(game);

            Assert.IsTrue(silence.IsCovert || ally.IsCovert,
                "禁音使已横置 ⇒ 封锁解除 ⇒ XQ016 进场触发应收集并结算（『将另一个本方角色翻面为暗藏者』）"
                + "—— 本用例与上一条配对，唯一的差别就是那张禁音使有没有横置");
        }

        /// <summary>
        /// 源码契约：触发被能力封锁时**不得静默丢弃**。
        /// 2026-11-08 排查「XQ016 不触发」时，`IsAbilityLocked` 分支只 `continue`、不打印、不计数，
        /// 日志上只剩 `扫描=0` —— 只能靠人肉推理"当场有张未横置的 XQ001"。
        /// 凡"检测到不该发生/被规则拦下"的分支都必须留痕，否则下次同样的报障还得重走一遍。
        /// </summary>
        public void Test源码契约_触发被能力封锁时必须留痕()
        {
            string src = ReadSource("Script/Manager/TriggerRegistry.cs");
            Assert.IsNotNull(src, "读不到 TriggerRegistry.cs（路径变了就更新本用例）");
            string code = StripCommentLines(src);

            Assert.IsTrue(code.Contains("FindAbilityLockSource", System.StringComparison.Ordinal),
                "🔴 触发被封锁时必须打印封锁来源（`FindAbilityLockSource`），不得静默 continue");
            Assert.IsFalse(code.Contains("IsAbilityLocked(card, \"触发\") == true) continue;",
                    System.StringComparison.Ordinal),
                "🔴 不得退回单行 `continue` 的静默写法");
        }
    }
}
