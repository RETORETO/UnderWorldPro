using System.Collections.Generic;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【用户 2026-09 口径 A14】"参与了该次战斗对抗"＝**近似「位于战斗地区且属于获胜方」** → JC034 心兽之道③
    /// （"持续：当你赢得一次战斗对抗时，若有**本方吸血鬼角色**参与了这次战斗对抗，你可以令**目标对手**弃一张手牌"）。
    ///  · 新谓词 **`WinnerIsSelfWithAllySubCategoryInCombatArea`**（`Param`＝子类别名，如"吸血鬼"）：
    ///    ① 本卡控制者 ＝ 对抗获胜方（`triggeringPlayerId`）② 战斗地区内存在**同控制者**、带该子类别的**场上角色**；
    ///  · 目标＝**玩家目标**（`Kind=Player` + `Restrictions=Enemy`，K24：入堆叠时锁定）；
    ///  · 弃牌＝`Discard{"1","目标玩家","自选"}`（由该对手自己选）。
    /// </summary>
    public class P3CombatWonAllyTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        private sealed class RecordingBus
        {
            public readonly List<GameEvent> Events = new List<GameEvent>();
            public GameEventBus Bus { get; }
            public RecordingBus()
            {
                Bus = new GameEventBus();
                Bus.SetDispatch((e, c) => Events.Add(e));
            }
        }

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 34 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static TriggerEmitPoints WireEmitPoints(GameInitializer game, RecordingBus rec)
        {
            var registry = new TriggerRegistry(rec.Bus);
            rec.Bus.SetDispatch((e, c) =>
            {
                rec.Events.Add(e);
                registry.HandleEvent(e, c);
            });
            var emit = new TriggerEmitPoints(rec.Bus);
            game.TurnManager.SetTriggerSystem(registry, emit, rec.Bus);
            return emit;
        }

        private static PlayerCardData Load(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + fileName + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static PlayerCardData Probe(string uid, string subCategory = null,
            CardCategory category = CardCategory.Character)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = category, Defense = 3,
            };
            if (subCategory != null) tmpl.SubCategories.Add(subCategory);
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId, string area)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, area, playerId);
            return card;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private sealed class EnterAllTriggerView : Script.Interfaces.ITriggerView
        {
            public void OpenTriggerOrderForPlayer(int ownerPlayerId,
                List<Script.Data.Effects.StackEffectInstance> triggers,
                System.Action<List<Script.Data.Effects.StackEffectInstance>> onEnterStack, System.Action onDone)
                => onEnterStack?.Invoke(triggers);

            public void RequestTargetSelection(Script.Data.Effects.StackEffectInstance trigger, List<string> validTargetUids,
                System.Action<string> onPicked)
                => onPicked?.Invoke(validTargetUids != null && validTargetUids.Count > 0 ? validTargetUids[0] : null);

            public void RemoveOrderEntries(List<Script.Data.Effects.StackEffectInstance> pushed) { }
        }

        // ==================== ① 结构 ====================

        public void TestCombatWonAlly_JC034结构()
        {
            var tmpl = Load("JC034_xinshouzhidao");
            var e = FindEffect(tmpl, "JC034_C_CombatWonDiscardIfAllyVampire");
            Assert.IsNotNull(e, "JC034 应有『赢得战斗对抗且本方吸血鬼参与 → 目标对手弃牌』效果");
            // 【2026-10-30 用户口径】卡文前缀是「持续」⇒ **持续能力直接结算**，不是触发：
            // 不入堆叠、不进触发排序窗；窗口在"战斗对抗伤害分配后"立刻打开并阻塞后续流程。
            Assert.AreEqual(EffectTiming.ContinuousDirect, e.Timing,
                "时机＝持续能力直接结算（不是 OnCombatWon 触发——那条要进排序窗/入堆叠）");
            Assert.AreEqual(ContinuousDirectKind.CombatWon, e.DirectKind,
                "绑定事件＝战斗对抗获胜（消费点＝CombatManager，在伤害落地之后、广播 OnCombatWon 之前）");
            Assert.AreEqual("WinnerIsSelfWithAllySubCategoryInCombatArea", e.Condition.Predicate, "条件＝新复合谓词");
            Assert.AreEqual("吸血鬼", e.Condition.Param, "参数＝吸血鬼");
            Assert.IsFalse(e.Forced, "卡文『你可以』→ 非强制（先问控制者是否发动）");
            Assert.IsFalse(string.IsNullOrWhiteSpace(e.DirectAskPrompt), "『是否发动』的确认文案必须给出");
            Assert.AreEqual(TargetKind.Player, e.Target.Kind, "目标＝玩家");
            Assert.IsTrue(e.Target.Restrictions.Contains(TargetRestriction.Enemy), "目标限定＝对手");
            Assert.AreEqual(ActionVerb.Discard, e.Actions[0].Verb, "动作＝弃牌");
            Assert.AreEqual("目标玩家", e.Actions[0].Args[1], "弃牌者＝目标玩家");
            Assert.AreEqual("自选", e.Actions[0].Args[2], "由该对手自己选择弃哪张");
        }

        /// <summary>【判据·不误分类】JC034 的那条**不得**再以任何**触发时机**出现
        /// （触发管线只会收集 `TriggerRegistry.EventToTiming` 值域里的时机；一旦退回 `OnCombatWon`
        /// 就会重新进排序窗/堆叠，卡文「持续」的语义又丢了）。</summary>
        /// 【B-JC034-2】报障原话：「先做成触发效果了」。卡文前缀是「持续」⇒ 必须 `ContinuousDirect`（不进排序窗、不入堆叠）。
        public void TestCombatWonAlly_JC034不得残留在触发管线()
        {
            var tmpl = Load("JC034_xinshouzhidao");
            var e = FindEffect(tmpl, "JC034_C_CombatWonDiscardIfAllyVampire");
            Assert.IsNotNull(e, "前置：效果存在");
            Assert.IsFalse(e.Timing == EffectTiming.OnCombatWon,
                "不得再是 OnCombatWon 触发（会进触发排序窗并入堆叠 ⇒ 不是『持续』）");
            Assert.IsFalse(e.Timing == EffectTiming.Continuous,
                "也不得是普通持续（那条只登记授予/规则，没有事件时机，永远不会弹窗）");
            Assert.AreEqual(EffectTiming.ContinuousDirect, e.Timing, "必须是『持续·直接结算』时机");
            Assert.IsFalse(e.DirectKind == ContinuousDirectKind.None, "必须绑定一个已接入的事件消费点");
        }

        // ==================== ② 谓词边界 ====================

        public void TestCombatWonAlly_谓词边界()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();

            // 场景：A 地区（战斗地区）有本方吸血鬼角色；B 地区有本方普通角色
            var lord = OnField(game, Load("JC034_xinshouzhidao"), 1, areas[0]);
            var vampire = OnField(game, Probe("TS_cwa_vampire", "吸血鬼"), 1, areas[0]);
            var plain = OnField(game, Probe("TS_cwa_plain"), 1, areas[1]);

            Assert.IsTrue(EffectEngine.Instance.EvaluateCondition("WinnerIsSelfWithAllySubCategoryInCombatArea",
                lord, lord, lord, 1, areas[0], "吸血鬼"), "本方获胜 + 本地区有本方吸血鬼 → 满足");

            Assert.IsFalse(EffectEngine.Instance.EvaluateCondition("WinnerIsSelfWithAllySubCategoryInCombatArea",
                lord, lord, lord, 2, areas[0], "吸血鬼"), "敌方获胜 → 不满足");

            Assert.IsFalse(EffectEngine.Instance.EvaluateCondition("WinnerIsSelfWithAllySubCategoryInCombatArea",
                lord, lord, lord, 1, areas[1], "吸血鬼"), "打赢的是别的地区（该地区只有普通角色）→ 不满足");

            // 把吸血鬼移出战斗地区 → 不再满足
            game.ZoneManager.MoveToArea(vampire, areas[1], 1);
            Assert.IsFalse(EffectEngine.Instance.EvaluateCondition("WinnerIsSelfWithAllySubCategoryInCombatArea",
                lord, lord, lord, 1, areas[0], "吸血鬼"), "吸血鬼不在战斗地区 → 不满足");
            Assert.IsTrue(plain.CurrentZone == CardZone.AreaZone, "前置：普通角色仍在场");
        }

        /// <summary>
        /// 【B-JC034-4】【2026-10-30·用户报障】"参与对抗"必须排除**已横置**的角色。
        /// 用户原话：「现在战斗对抗获胜的时候地区里如果有已经横置的吸血鬼也可以让对手弃牌」——这是错的：
        /// 横置的角色不提供任何能力值（`CombatManager` 抬头规则），它根本没参与这次对抗。
        /// 负例：把吸血鬼横置后条件必须为假（旧实现只按"地区内存在本方吸血鬼"判，这里会误判为真）。
        /// </summary>
        public void TestCombatWonAlly_已横置的吸血鬼不算参与对抗()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var lord = OnField(game, Load("JC034_xinshouzhidao"), 1, areas[0]);
            var vampire = OnField(game, Probe("TS_cwa_vampire2", "吸血鬼"), 1, areas[0]);

            Assert.IsTrue(EffectEngine.Instance.EvaluateCondition("WinnerIsSelfWithAllySubCategoryInCombatArea",
                lord, lord, lord, 1, areas[0], "吸血鬼"), "前置：未横置的吸血鬼 → 满足");

            vampire.SetTapped(true);
            Assert.IsFalse(EffectEngine.Instance.EvaluateCondition("WinnerIsSelfWithAllySubCategoryInCombatArea",
                lord, lord, lord, 1, areas[0], "吸血鬼"),
                "已横置的吸血鬼不提供能力值 ⇒ 没有参与这次对抗 ⇒ 不满足（旧实现会误判为满足）");

            vampire.SetTapped(false);
            Assert.IsTrue(EffectEngine.Instance.EvaluateCondition("WinnerIsSelfWithAllySubCategoryInCombatArea",
                lord, lord, lord, 1, areas[0], "吸血鬼"), "重置后又算参与 → 满足");
        }

        /// <summary>
        /// 【口径复用】"参与对抗"只有一处判定（`CombatManager.ParticipatedInCombat`），
        /// 将来类似卡（「XXX 参与对抗」）必须走它，不许各写"地区内存在某子类别角色"的近似。
        /// 这条钉住四条判据的边界，防止有人为了某张卡把横置检查又去掉。
        /// </summary>
        public void TestCombatWonAlly_参与对抗判定的四条边界()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var vampire = OnField(game, Probe("TS_cwa_vampire3", "吸血鬼"), 1, areas[0]);
            var plain = OnField(game, Probe("TS_cwa_plain3"), 1, areas[0]);
            var enemyVamp = OnField(game, Probe("TS_cwa_vampire4", "吸血鬼"), 2, areas[0]);

            Assert.IsTrue(CombatManager.ParticipatedInCombat(vampire, 1, areas[0]), "本方吸血鬼在该地区、未横置 → 参与");
            Assert.IsFalse(CombatManager.ParticipatedInCombat(vampire, 2, areas[0]), "不是该座位的卡 → 不参与");
            Assert.IsFalse(CombatManager.ParticipatedInCombat(vampire, 1, areas[1]), "不在对抗地区 → 不参与");
            Assert.IsFalse(CombatManager.ParticipatedInCombat(enemyVamp, 1, areas[0]), "对手的卡不算本方参与");
            plain.SetTapped(true);
            Assert.IsFalse(CombatManager.ParticipatedInCombat(plain, 1, areas[0]), "横置 → 不参与");
        }

        // ==================== ③ 端到端：获胜 → 目标对手弃一张（**持续能力直接结算**，不入堆叠） ====================

        /// <summary>决策桩：记录"是否发动"与"对手弃哪张"的提问顺序，并顺带记下提问时刻 `OnCombatWon` 广播了没。</summary>
        private sealed class DirectAskGateway : Script.Net.IInputGateway
        {
            public readonly List<string> Log = new List<string>();
            public bool AnswerYes = true;
            /// <summary>收到"对手弃牌"请求时，总线里已经出现的 `OnCombatWon` 事件数（0＝持续能力排在广播之前）。</summary>
            public int CombatWonEventsAtDiscard = -1;
            public RecordingBus Bus;

            public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(
                int playerId, Script.Net.ChoiceRequest req)
            {
                if (req.RequestKind == Script.Net.ChoiceRequest.Kind.ForceChoice)
                {
                    bool isDirectAsk = req.OptionUids != null && req.OptionUids.Contains("__direct_yes");
                    Log.Add(isDirectAsk ? $"ask:P{playerId}" : "ask:other");
                    string pick = isDirectAsk
                        ? (AnswerYes ? "__direct_yes" : "__direct_no")
                        : (req.OptionUids != null && req.OptionUids.Count > 0 ? req.OptionUids[0] : null);
                    return System.Threading.Tasks.Task.FromResult(
                        new Script.Net.ChoiceResult { SelectedUid = pick, Cancelled = false });
                }
                if (req.RequestKind == Script.Net.ChoiceRequest.Kind.SelectHandCard)
                {
                    CombatWonEventsAtDiscard = Bus == null ? -1 : Bus.Events.FindAll(x => x == GameEvent.OnCombatWon).Count;
                    Log.Add($"discard:P{playerId}");
                    string pick = (req.OptionUids != null && req.OptionUids.Count > 0) ? req.OptionUids[0] : null;
                    return System.Threading.Tasks.Task.FromResult(
                        new Script.Net.ChoiceResult { SelectedUid = pick, Cancelled = false });
                }
                Log.Add("other:" + req.RequestKind);
                return System.Threading.Tasks.Task.FromResult(new Script.Net.ChoiceResult { Cancelled = true });
            }
        }

        /// <summary>把 JC034 结附到玩家1 的秘社上（真实位置＝附属区），并在指定地区放一个本方吸血鬼角色。</summary>
        private static CardInstance AttachLordAndVampire(GameInitializer game, string area, out CardInstance vampire)
        {
            var council = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1);
            Assert.IsTrue(council != null && council.Count > 0, "前置：P1 有秘社实例");
            var lord = game.CardManager.CreateCardInstance(Load("JC034_xinshouzhidao"), 1);
            lord.IsAttached = true;
            lord.AttachedTo = council[0];
            council[0].AttachedCards.Add(lord);
            game.ZoneManager.MoveToAttachedZone(lord, "", 1);
            vampire = OnField(game, Probe("TS_cwa_vampire2", "吸血鬼"), 1, area);
            return lord;
        }

        /// <summary>
        /// 【2026-10-30 用户口径】"满足条件直接弹出窗口给控制者是否让对手弃牌，**不需要经过触发流程**"：
        /// 判定满足 → 直接问控制者（是/否）→ 选是则目标对手自选弃一张 ⇒ 全程零堆叠条目。
        /// </summary>
        public void TestCombatWonAlly_目标对手弃一张_不入堆叠()
        {
            var game = NewGame();
            var rec = new RecordingBus();
            WireEmitPoints(game, rec);
            var gw = new DirectAskGateway { Bus = rec };
            game.EffectEngine.InputGateway = gw;
            var areas = game.AreaManager.GetOrderedAreaUids();

            AttachLordAndVampire(game, areas[0], out _);
            var h1 = game.CardManager.CreateCardInstance(Probe("TS_cwa_hand1"), 2);
            var h2 = game.CardManager.CreateCardInstance(Probe("TS_cwa_hand2"), 2);
            game.ZoneManager.MoveToHand(h1, 2);
            game.ZoneManager.MoveToHand(h2, 2);
            int handBefore = game.ZoneManager.GetZoneCards(CardZone.Hand, 2).Count;

            int done = game.EffectEngine
                .RunContinuousDirectAsync(ContinuousDirectKind.CombatWon, 1, areas[0])
                .GetAwaiter().GetResult();

            Assert.AreEqual(1, done, "条件满足 ⇒ 该持续能力被发动并结算完成");
            Assert.AreEqual(handBefore - 1, game.ZoneManager.GetZoneCards(CardZone.Hand, 2).Count,
                "目标对手弃掉 1 张手牌");
            Assert.IsTrue(game.StackManager.IsEmpty,
                "**不入堆叠**：整个过程不产生任何堆叠条目（这条是『持续』不是『触发』的核心判据）");
            Assert.AreEqual(0, rec.Events.FindAll(x => x == GameEvent.OnCombatWon).Count,
                "本通道不广播任何事件（不会被响应、不会互相触发）");
            Assert.IsTrue(gw.Log.Contains("ask:P1"), "先问**控制者**（P1）是否发动");
            Assert.IsTrue(gw.Log.Contains("discard:P2"), "弃哪张由**目标对手**（P2）自己选");
            Assert.AreEqual(0, gw.CombatWonEventsAtDiscard, "（顺序）弃牌发生在获胜触发广播之前");
        }

        /// <summary>负例①：没有本方吸血鬼参与 → 条件不满足 → 连"是否发动"都不该问。</summary>
        public void TestCombatWonAlly_无吸血鬼参与则不问也不弃()
        {
            var game = NewGame();
            var gw = new DirectAskGateway();
            game.EffectEngine.InputGateway = gw;
            var areas = game.AreaManager.GetOrderedAreaUids();

            // 只结附道途，不放吸血鬼角色
            var council = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1);
            var lord = game.CardManager.CreateCardInstance(Load("JC034_xinshouzhidao"), 1);
            lord.IsAttached = true;
            lord.AttachedTo = council[0];
            game.ZoneManager.MoveToAttachedZone(lord, "", 1);
            var h1 = game.CardManager.CreateCardInstance(Probe("TS_cwa_hand3"), 2);
            game.ZoneManager.MoveToHand(h1, 2);
            int handBefore = game.ZoneManager.GetZoneCards(CardZone.Hand, 2).Count;

            int done = game.EffectEngine
                .RunContinuousDirectAsync(ContinuousDirectKind.CombatWon, 1, areas[0])
                .GetAwaiter().GetResult();

            Assert.AreEqual(0, done, "条件不满足 ⇒ 不发动");
            Assert.IsTrue(gw.Log.Count == 0, "连『是否发动』都不该问（避免无意义弹窗）");
            Assert.AreEqual(handBefore, game.ZoneManager.GetZoneCards(CardZone.Hand, 2).Count, "对手手牌不变");
        }

        /// <summary>负例②：控制者选『不发动』 → 什么都不发生（fail-closed，绝不替玩家做主）。</summary>
        public void TestCombatWonAlly_控制者选不发动则弃牌不发生()
        {
            var game = NewGame();
            var gw = new DirectAskGateway { AnswerYes = false };
            game.EffectEngine.InputGateway = gw;
            var areas = game.AreaManager.GetOrderedAreaUids();

            AttachLordAndVampire(game, areas[0], out _);
            var h1 = game.CardManager.CreateCardInstance(Probe("TS_cwa_hand4"), 2);
            game.ZoneManager.MoveToHand(h1, 2);
            int handBefore = game.ZoneManager.GetZoneCards(CardZone.Hand, 2).Count;

            int done = game.EffectEngine
                .RunContinuousDirectAsync(ContinuousDirectKind.CombatWon, 1, areas[0])
                .GetAwaiter().GetResult();

            Assert.AreEqual(0, done, "选『不发动』⇒ 本条不结算");
            Assert.AreEqual(handBefore, game.ZoneManager.GetZoneCards(CardZone.Hand, 2).Count, "对手手牌不变");
            Assert.IsFalse(gw.Log.Contains("discard:P2"), "选『不发动』后不得再去问对手弃牌");
        }

        /// <summary>
        /// 【顺序·用户口径"结算完弃牌后才会继续后续进程"】**真实战斗结算链**：
        /// `CombatManager` 在伤害分配窗口关闭后**先**跑持续能力（弃牌落地），**再**广播 `OnCombatWon`
        /// ——后者是触发管线（会进触发排序窗），必须排在后面，否则两个窗背靠背同时弹出。
        /// </summary>
        public void TestCombatWonAlly_弃牌在获胜触发广播之前完成()
        {
            var game = NewGame();
            var rec = new RecordingBus();
            var emit = WireEmitPoints(game, rec);
            // 顺序观测要用 `CombatManager` 自己的广播口（它默认持有 GameInitializer 装配的那份 emitPoints）
            game.CombatManager.SetTriggerEmitPoints(emit);
            var gw = new DirectAskGateway { Bus = rec };
            game.EffectEngine.InputGateway = gw;
            var areas = game.AreaManager.GetOrderedAreaUids();

            AttachLordAndVampire(game, areas[0], out _);
            for (int i = 0; i < 2; i++)
            {
                var c = game.CardManager.CreateCardInstance(Probe($"TS_cwa_handx{i}"), 2);
                game.ZoneManager.MoveToHand(c, 2);
            }
            int handBefore = game.ZoneManager.GetZoneCards(CardZone.Hand, 2).Count;

            // 单机战斗窗口：订阅后立刻"关闭窗口"，模拟玩家分配完伤害
            game.CombatManager.OnCombatWindowRequired += (type, w, diff, no, onResolved) => onResolved?.Invoke();
            game.CombatManager.ResolveCombatFromDebug(CombatManager.CombatType.Strength, 1, 1, 3);

            Assert.IsTrue(gw.Log.Contains("discard:P2"), "战斗窗口关闭后必须紧接着问对手弃牌");
            Assert.AreEqual(handBefore - 1, game.ZoneManager.GetZoneCards(CardZone.Hand, 2).Count, "弃牌已落地");
            Assert.AreEqual(0, gw.CombatWonEventsAtDiscard,
                "（顺序）问弃牌的那一刻 `OnCombatWon` 尚未广播 ⇒ 持续能力排在触发之前");
            Assert.IsTrue(rec.Events.FindAll(x => x == GameEvent.OnCombatWon).Count >= 1,
                "收尾仍照常广播获胜触发（持续能力不得吞掉后续流程）");
        }
    }
}
