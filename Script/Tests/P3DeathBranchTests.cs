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
    /// 【P3·"门禁 + 分支"双条件（`EffectCondition.BranchPredicate`）+ JC031 唤灵师】
    /// 卡文：触发：每当另一个本方角色死亡时，你可以令目标玩家弃一张手牌。
    ///      若死亡的是吸血鬼角色，则改为可以令目标玩家随机弃一张手牌。该能力每回合只能发动一次。
    ///
    /// 交付的机制：
    ///  · `EffectCondition.BranchPredicate`：**触发门禁**（`Predicate`，收集与结算都按它过）满足后，
    ///    再按**第二条**条件在 `Actions` / `ElseBranch` 之间二选一（卡文"若 X 是 Y，则**改为**…"）；
    ///    缺省为空时行为与既有实现完全一致；
    ///  · 新谓词 `DiedVampireCharacter`：死亡的卡是**吸血鬼角色**（当前实际子类别含「吸血鬼」，
    ///    与 `TargetRestriction.CurrentSubCategory` 同口径，**含运行期授予**，如 JC030 授予的吸血鬼）；
    ///  · JC031 组合：`OnCardDied` + 门禁 `DiedAllyCharacter`（"另一个本方角色"）+ 分支 `DiedVampireCharacter`
    ///    + K24 玩家目标（触发路径独立窗口）+ `Discard{1,"目标玩家",随机/自选}` + `MaxUsesPerTurn=1`。
    /// </summary>
    public class P3DeathBranchTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 173 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static PlayerCardData Load(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + fileName + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static List<string> Areas(GameInitializer game) => game.AreaManager.GetOrderedAreaUids();

        /// <summary>探针卡（可选子类别）——`subCategories` 为空即"普通人类角色"。</summary>
        private static PlayerCardData Probe(string uid, params string[] subCategories)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = CardCategory.Character, Defense = 1,
            };
            foreach (var s in subCategories) tmpl.SubCategories.Add(s);
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static PlayerCardData ProbeAttachment(string uid)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "附属_" + uid, Cost = 0,
                CategoryFlag = CardCategory.Attachment,
            };
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        /// <summary>
        /// 触发排序窗口桩：全部按默认顺序入堆叠。
        /// ⚠️ 【2026-10-27 第三版】注入 `IInputGateway` 后触发排序走 `TurnManager.RunTriggerPhaseAsync`，
        /// 本视图的 `OpenTriggerOrderForPlayer` **不会被调用**（只是 `SetTriggerView` 的占位，避免 NRE）。
        /// 因此**不要**再用它记录的内容当"触发是否被收集"的证据——那条证据在网关的请求里（见 `NumberGatewayStub.OrderRequests`）。
        /// </summary>
        private sealed class EnterAllTriggerView : Script.Interfaces.ITriggerView
        {
            public void OpenTriggerOrderForPlayer(int ownerPlayerId,
                List<Script.Data.Effects.StackEffectInstance> triggers,
                System.Action<List<Script.Data.Effects.StackEffectInstance>> onEnterStack, System.Action onDone)
            {
                onEnterStack?.Invoke(triggers);
            }

            public void RequestTargetSelection(Script.Data.Effects.StackEffectInstance trigger, List<string> validTargetUids,
                System.Action<string> onPicked)
                => onPicked?.Invoke(validTargetUids != null && validTargetUids.Count > 0 ? validTargetUids[0] : null);

            public void RemoveOrderEntries(List<Script.Data.Effects.StackEffectInstance> pushed) { }
        }

        private sealed class NumberGatewayStub : Script.Net.IInputGateway
        {
            public int AskIndex = 0;
            public int AskRequests;
            /// <summary>【2026-10-27 第三版】`Kind.SelectTriggerOrder` 请求数＝"触发被收集进排序阶段"的**真实通道**判据
            /// （注入网关后 `TurnManager.RunTriggerPhaseAsync` 根本不调用 `ITriggerView`，视图记录不再能当证据）。</summary>
            public int OrderRequests;
            /// <summary>最近一次排序请求的 `OptionUids`（＝触发来源卡 UID，用来确认收集的是哪张卡的效果）。</summary>
            public readonly List<string> LastOrderUids = new List<string>();
            public int LastOptionCount = -1;
            public string LastFirstLabel = "";
            public readonly List<int> RequestedPlayers = new List<int>();

            // ---- 原 `DiscardStub` 的等价观测量（全部来自**真实下发的请求**，而不是桩被调了几次）----
            /// <summary>`Kind.SelectHandCard`（弃牌）请求数。</summary>
            public int HandRequests;
            /// <summary>`Kind.SelectPlayer`（选目标玩家）请求数。</summary>
            public int PlayerRequests;
            /// <summary>最近一次 `SelectPlayer` 请求的候选玩家。</summary>
            public readonly List<int> LastPlayerIds = new List<int>();
            /// <summary>最近一次 `SelectHandCard` 请求的玩家（＝选择者；本套件里弃牌者与选择者同人）。</summary>
            public int LastHandPlayerId = -1;
            /// <summary>`SelectPlayer` 回包按「取消」处理（模拟关窗）。</summary>
            public bool CancelPlayer;
            /// <summary>最近一次"列表二选一"请求的全部按钮文案。</summary>
            public readonly List<string> LastLabels = new List<string>();

            /// <summary>第 <paramref name="i"/> 个按钮文案（越界返回空串）。</summary>
            public string LastLabelAt(int i)
                => (i >= 0 && i < LastLabels.Count) ? LastLabels[i] : "";

            public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(int playerId,
                Script.Net.ChoiceRequest req)
            {
                RequestedPlayers.Add(playerId);
                var r = new Script.Net.ChoiceResult { RequestId = req?.RequestId, Cancelled = false };
                switch (req?.RequestKind)
                {
                    case Script.Net.ChoiceRequest.Kind.SelectEffectMode:
                        AskRequests++;
                        LastOptionCount = req.OptionLabels?.Count ?? -1;
                        LastFirstLabel = (req.OptionLabels != null && req.OptionLabels.Count > 0) ? req.OptionLabels[0] : "";
                        LastLabels.Clear();
                        if (req.OptionLabels != null) LastLabels.AddRange(req.OptionLabels);
                        r.SelectedIndices.Add(AskIndex);
                        break;
                    case Script.Net.ChoiceRequest.Kind.SelectPlayer:
                        PlayerRequests++;
                        LastPlayerIds.Clear();
                        if (req.OptionPlayerIds != null) LastPlayerIds.AddRange(req.OptionPlayerIds);
                        if (CancelPlayer) { r.Cancelled = true; r.SelectedPlayerId = 0; }
                        else r.SelectedPlayerId = 2;
                        break;
                    case Script.Net.ChoiceRequest.Kind.SelectTriggerOrder:
                        OrderRequests++;
                        LastOrderUids.Clear();
                        if (req.OptionUids != null) LastOrderUids.AddRange(req.OptionUids);
                        // 不填 SelectedIndices ⇒ 服务端按默认顺序全部入栈（`TurnManager:1763` 的兼容分支）。
                        break;
                    case Script.Net.ChoiceRequest.Kind.SelectHandCard:
                        HandRequests++;
                        LastHandPlayerId = playerId;
                        if (req.OptionUids != null && req.OptionUids.Count > 0) r.SelectedUid = req.OptionUids[0];
                        break;
                    default:
                        if (req?.OptionUids != null && req.OptionUids.Count > 0) r.SelectedUid = req.OptionUids[0];
                        break;
                }
                return System.Threading.Tasks.Task.FromResult(r);
            }
        }

        /// <summary>
        /// 装一个"自动答"网关（替代原来的 `（已删除的）IGameUIHooks` 桩）：`askIndex` 是"是否要求随机弃牌"的按钮下标
        /// （0＝是 / 1＝否）。服务端权威路径本来就只认网关，用例改为验**真实下发的请求**。
        /// </summary>
        private static NumberGatewayStub UseGateway(GameInitializer game, int askIndex = 0)
        {
            var gw = new NumberGatewayStub { AskIndex = askIndex };
            game.SetInputGateway(gw);
            return gw;
        }

        private static void ResolveStackOnce(GameInitializer game)
        {
            for (int i = 0; i < 2 && !game.StackManager.IsEmpty; i++)
            {
                int p = game.TurnManager.PriorityPlayerId;
                game.TurnManager.Pass(p);
            }
        }

        /// <summary>布置：场上本方 JC031 + 一个待死亡的本方角色；对手有手牌。</summary>
        private static (CardInstance summoner, CardInstance victim, string area) Setup(GameInitializer game,
            Script.Interfaces.ITriggerView view, params string[] victimSubCategories)
        {
            string area = Areas(game)[0];
            var summoner = game.CardManager.CreateCardInstance(Load("JC031_huanlingshi"), 1);
            game.ZoneManager.MoveToArea(summoner, area, 1);
            var victim = game.CardManager.CreateCardInstance(Probe("TS_db_victim", victimSubCategories), 1);
            game.ZoneManager.MoveToArea(victim, area, 1);
            // 对手放一张场上卡，保证有"对手玩家"可作目标
            var foe = game.CardManager.CreateCardInstance(Probe("TS_db_foe"), 2);
            game.ZoneManager.MoveToArea(foe, area, 2);
            game.TurnManager.SetTriggerView(view ?? new EnterAllTriggerView());
            return (summoner, victim, area);
        }

        private static (CardInstance summoner, CardInstance victim, string area) Setup(GameInitializer game,
            params string[] victimSubCategories)
            => Setup(game, null, victimSubCategories);

        // ==================== ① 结构 ====================

        public void TestDeathBranch_JC031结构()
        {
            var tmpl = Load("JC031_huanlingshi");
            Assert.IsNotNull(tmpl, "JC031 模板应可加载");
            var e = FindEffect(tmpl, "JC031_1_DiscardOnAllyDeath");
            Assert.IsNotNull(e, "JC031 应有『本方角色死亡 → 令目标玩家弃牌』触发");
            Assert.AreEqual(EffectTiming.OnCardDied, e.Timing, "时机＝死亡触发");
            Assert.AreEqual(1, e.MaxUsesPerTurn, "『每回合只能发动一次』→ 次数上限 1");
            Assert.IsFalse(e.Forced, "『你可以』→ 非强制");
            Assert.AreEqual("DiedAllyCharacter", e.Condition.Predicate, "门禁＝另一个本方角色死亡");
            Assert.AreEqual("DiedVampireCharacter", e.Condition.BranchPredicate,
                "分支＝死亡的是吸血鬼角色（新的门禁+分支双条件）");
            Assert.AreEqual(1, e.Condition.ElseBranch.Count, "ElseBranch 有 1 个动作");
            Assert.AreEqual(ActionVerb.Discard, e.Condition.ElseBranch[0].Verb, "ElseBranch＝弃牌");
            Assert.AreEqual("自选", e.Condition.ElseBranch[0].Args[2], "非吸血鬼 → 由该玩家自选");
            Assert.AreEqual(TargetKind.Player, e.Target.Kind, "目标大类＝玩家（K24）");
            // 【2026-09 用户裁定】卡文只写"目标玩家"⇒ 任意玩家（含自己）
            Assert.IsFalse(e.Target.Restrictions.Contains(TargetRestriction.Enemy),
                "『目标玩家』＝任意玩家（含自己）⇒ 不得限制为对手");
            Assert.AreEqual(ActionVerb.Discard, e.Actions[0].Verb, "主分支＝弃牌");
            Assert.AreEqual("随机", e.Actions[0].Args[2], "吸血鬼 → 随机弃");
            Assert.AreEqual("目标玩家", e.Actions[0].Args[1], "弃牌者＝目标玩家");
        }

        // ==================== ② 谓词：吸血鬼判据（含运行期授予） ====================

        public void TestDeathBranch_吸血鬼判据()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            var src = game.CardManager.CreateCardInstance(Load("JC031_huanlingshi"), 1);
            game.ZoneManager.MoveToArea(src, area, 1);

            // 模板固有吸血鬼
            var printed = game.CardManager.CreateCardInstance(Probe("TS_db_printed", "吸血鬼"), 1);
            game.ZoneManager.MoveToArea(printed, area, 1);
            Assert.IsTrue(EffectEngine.Instance.EvaluateCondition("DiedVampireCharacter", src, printed, printed, -1, area),
                "模板子类别含吸血鬼 → 满足");

            // 运行期授予吸血鬼（JC030 同款路径）
            var granted = game.CardManager.CreateCardInstance(Probe("TS_db_granted"), 1);
            game.ZoneManager.MoveToArea(granted, area, 1);
            granted.Grant("SubCategory", "吸血鬼", 1);
            Assert.IsTrue(EffectEngine.Instance.EvaluateCondition("DiedVampireCharacter", src, granted, granted, -1, area),
                "运行期授予的吸血鬼也满足（与 CurrentSubCategory 同口径）");

            // 非吸血鬼角色
            var plain = game.CardManager.CreateCardInstance(Probe("TS_db_plain"), 1);
            game.ZoneManager.MoveToArea(plain, area, 1);
            Assert.IsFalse(EffectEngine.Instance.EvaluateCondition("DiedVampireCharacter", src, plain, plain, -1, area),
                "普通角色 → 不满足");

            // 非角色（附属）
            var att = game.CardManager.CreateCardInstance(ProbeAttachment("TS_db_att"), 1);
            game.ZoneManager.MoveToArea(att, area, 1);
            Assert.IsFalse(EffectEngine.Instance.EvaluateCondition("DiedVampireCharacter", src, att, att, -1, area),
                "非角色卡 → 不满足");
        }

        // ==================== ③ 端到端：非吸血鬼死亡 → ElseBranch（该玩家自选） ====================

        public void TestDeathBranch_非吸血鬼死亡走自选()
        {
            var game = NewGame();
            var (_, victim, _) = Setup(game);
            var gw = UseGateway(game);

            int hand2Before = game.TurnManager.GetHandOf(2).Count;
            game.CardManager.ResolveDeath(victim, CardManager.DeathCause.Destroy);

            Assert.AreEqual(1, gw.PlayerRequests, "触发前应弹一次『目标玩家』独立窗口");
            Assert.AreEqual(2, gw.LastPlayerIds.Count, "任意玩家（含自己）⇒ 2 个候选（对手优先，自己最后）");
            Assert.AreEqual(2, gw.LastPlayerIds[0], "候选＝P2");
            ResolveStackOnce(game);

            Assert.AreEqual(1, gw.HandRequests, "非吸血鬼 → 走 ElseBranch（**自选**：询问弃牌者）");
            Assert.AreEqual(2, gw.LastHandPlayerId, "弃牌者＝目标玩家 P2");
            Assert.AreEqual(2, gw.LastHandPlayerId, "自选 → 选择者也是 P2 本人");
            Assert.AreEqual(hand2Before - 1, game.TurnManager.GetHandOf(2).Count, "P2 弃掉 1 张");
        }

        // ==================== ④ 端到端：吸血鬼死亡 → 单选框选"是" → 随机弃 ====================

        [Scenario("SCN-JC031-1-NORMAL")]
        public void TestDeathBranch_吸血鬼死亡走随机()
        {
            var game = NewGame();
            var (_, victim, _) = Setup(game, "吸血鬼");
            var gw = UseGateway(game, askIndex: 0);   // 选「是」→ 随机弃

            int hand2Before = game.TurnManager.GetHandOf(2).Count;
            game.CardManager.ResolveDeath(victim, CardManager.DeathCause.Destroy);
            ResolveStackOnce(game);

            // 【2026-09·用户口径】死亡者是吸血鬼 ⇒ **结算时必须先弹选择框**问发动者"是否要求随机弃牌"
            // （列表二选一，**不是**数值输入框 —— 用户实测："选择框多了一个输入框，可能复用了错误的选择框"）
            Assert.AreEqual(1, gw.AskRequests, "吸血鬼死亡应弹一次『是否要求随机弃牌』选择框");
            Assert.AreEqual("要求随机弃牌", gw.LastLabelAt(0), "第一个选项＝要求随机弃牌");
            Assert.AreEqual("由目标玩家自选弃牌", gw.LastLabelAt(1), "第二个选项＝由目标玩家自选弃牌");
            Assert.AreEqual(0, gw.HandRequests, "选『是』→ 走主分支（**随机**：不询问弃牌者）");
            Assert.AreEqual(hand2Before - 1, game.TurnManager.GetHandOf(2).Count, "P2 仍被随机弃掉 1 张");
        }

        [Scenario("SCN-EFFECT-FACTS-JC031-TWO-DEATHS")]
        public void TestJC031_同一角色再次死亡不覆盖第一笔触发的事实()
        {
            var game = NewGame();
            var (_, victim, area) = Setup(game);
            var gateway = UseGateway(game, askIndex: 0);
            victim.Grant("SubCategory", "吸血鬼", 1);
            Assert.IsTrue(game.CardManager.ResolveDeath(victim, CardManager.DeathCause.Destroy));

            game.ZoneManager.MoveToArea(victim, area, 2);
            Assert.IsFalse(victim.HasSubCategory("吸血鬼"));
            Assert.IsTrue(game.CardManager.ResolveDeath(victim, CardManager.DeathCause.Destroy));
            Assert.AreEqual(1, game.StackManager.Entries.Count, "敌方的第二次死亡不产生新的唤灵师触发");

            ResolveStackOnce(game);

            Assert.AreEqual(1, gateway.AskRequests, "第一次死亡仍按当时本方吸血鬼的事实结算");
        }

        /// <summary>【2026-09·用户口径】吸血鬼死亡但发动者选「否」→ 走 ElseBranch：**由对手自己选**弃哪张。</summary>
        public void TestDeathBranch_吸血鬼死亡选否则对手自选()
        {
            var game = NewGame();
            var (_, victim, _) = Setup(game, "吸血鬼");
            var gw = UseGateway(game, askIndex: 1);   // 选「否」→ 由对手自选

            int hand2Before = game.TurnManager.GetHandOf(2).Count;
            game.CardManager.ResolveDeath(victim, CardManager.DeathCause.Destroy);
            ResolveStackOnce(game);

            Assert.AreEqual(1, gw.AskRequests, "仍会弹选择框");
            Assert.AreEqual(1, gw.HandRequests, "选『否』→ 走 ElseBranch（**自选**：询问弃牌者本人）");
            Assert.AreEqual(2, gw.LastHandPlayerId, "弃牌者＝目标玩家 P2");
            Assert.AreEqual(2, gw.LastHandPlayerId, "自选 → 选择者也是 P2 本人");
            Assert.AreEqual(hand2Before - 1, game.TurnManager.GetHandOf(2).Count, "P2 弃掉 1 张");
        }

        /// <summary>非吸血鬼死亡 → **不弹**"是否随机弃"框（门禁/分支不满足，直接走 ElseBranch）。</summary>
        public void TestDeathBranch_非吸血鬼不弹随机询问框()
        {
            var game = NewGame();
            var (_, victim, _) = Setup(game);   // 普通人类角色
            var gw = UseGateway(game, askIndex: 0);   // 选「是」→ 随机弃

            game.CardManager.ResolveDeath(victim, CardManager.DeathCause.Destroy);
            ResolveStackOnce(game);

            Assert.AreEqual(0, gw.AskRequests, "非吸血鬼死亡**不应**弹『是否要求随机弃牌』框");
            Assert.AreEqual(1, gw.HandRequests, "直接走 ElseBranch（对手自选）");
        }

        /// <summary>无 UI（headless/联机无网关的确定性兜底）→ 不做询问、照既有行为走主分支（随机弃）。</summary>
        public void TestDeathBranch_无UI兜底走主分支()
        {
            var game = NewGame();
            var (_, victim, _) = Setup(game, "吸血鬼");

            int hand2Before = game.TurnManager.GetHandOf(2).Count;
            game.CardManager.ResolveDeath(victim, CardManager.DeathCause.Destroy);
            ResolveStackOnce(game);

            Assert.AreEqual(hand2Before - 1, game.TurnManager.GetHandOf(2).Count, "兜底＝不询问、直接随机弃 1 张");
        }

        /// <summary>【2026-09·联机】"是否要求随机弃牌"经网关下发**列表二选一**
        /// （`Kind.SelectEffectMode`＋两个 `OptionLabels`，客户端渲染为按钮列表，不带数值输入框）；
        /// 回包 0＝是 → 随机弃；1＝否 → 由对手自选。</summary>
        public void TestDeathBranch_联机经网关询问随机弃()
        {
            var game = NewGame();
            var (summoner, victim, area) = Setup(game, "吸血鬼");
            var gw = new NumberGatewayStub { AskIndex = 0 };
            game.SetInputGateway(gw);

            int hand2Before = game.TurnManager.GetHandOf(2).Count;
            game.CardManager.ResolveDeath(victim, CardManager.DeathCause.Destroy);
            ResolveStackOnce(game);

            Assert.AreEqual(1, gw.AskRequests, "应经网关下发一次列表二选一询问（是否要求随机弃牌）");
            Assert.AreEqual(2, gw.LastOptionCount, "两个选项");
            Assert.AreEqual("要求随机弃牌", gw.LastFirstLabel, "第一个选项＝要求随机弃牌");
            Assert.IsTrue(gw.RequestedPlayers.Contains(summoner.ControllerId), "询问对象＝发动者（JC031 控制者）");
            Assert.AreEqual(hand2Before - 1, game.TurnManager.GetHandOf(2).Count, "选『是』→ 随机弃 1 张");
        }

        // ==================== ⑤ 门禁：必须是"另一个**本方**角色" ====================

        /// <summary>唤灵师自己死亡 → 不触发（卡文"另一个"）。</summary>
        public void TestDeathBranch_来源自身死亡不触发()
        {
            var game = NewGame();
            var (summoner, _, _) = Setup(game);
            var gw = UseGateway(game);

            int hand2Before = game.TurnManager.GetHandOf(2).Count;
            game.CardManager.ResolveDeath(summoner, CardManager.DeathCause.Destroy);

            Assert.AreEqual(0, gw.PlayerRequests, "『另一个』→ 自身死亡不触发");
            Assert.AreEqual(hand2Before, game.TurnManager.GetHandOf(2).Count, "对手手牌不变");
        }

        /// <summary>**对手**角色死亡 → 不触发（门禁 DiedAllyCharacter 不满足）。</summary>
        [Scenario("SCN-JC031-1-NOT-ALLY-NO-TRIGGER")]
        public void TestDeathBranch_对手角色死亡不触发()
        {
            var game = NewGame();
            var (_, _, area) = Setup(game);
            var gw = UseGateway(game);

            var enemyChar = game.CardManager.CreateCardInstance(Probe("TS_db_enemychar"), 2);
            game.ZoneManager.MoveToArea(enemyChar, area, 2);
            int hand2Before = game.TurnManager.GetHandOf(2).Count;

            game.CardManager.ResolveDeath(enemyChar, CardManager.DeathCause.Destroy);
            ResolveStackOnce(game);

            Assert.AreEqual(0, gw.PlayerRequests, "本方之外的角色死亡 → 不触发");
            Assert.AreEqual(hand2Before, game.TurnManager.GetHandOf(2).Count, "对手手牌不变");
        }

        // ==================== ⑥ K23：每回合只能发动一次 ====================

        public void TestDeathBranch_每回合一次()
        {
            var game = NewGame();
            var (_, victim1, area) = Setup(game);
            var gw = UseGateway(game);

            int hand2Before = game.TurnManager.GetHandOf(2).Count;

            game.CardManager.ResolveDeath(victim1, CardManager.DeathCause.Destroy);
            ResolveStackOnce(game);
            Assert.AreEqual(hand2Before - 1, game.TurnManager.GetHandOf(2).Count, "第一次死亡：弃 1 张");

            // 同回合第二个本方角色死亡 → 触发被收集但结算时被次数上限拦下
            var victim2 = game.CardManager.CreateCardInstance(Probe("TS_db_victim2"), 1);
            game.ZoneManager.MoveToArea(victim2, area, 1);
            game.CardManager.ResolveDeath(victim2, CardManager.DeathCause.Destroy);
            ResolveStackOnce(game);

            Assert.AreEqual(hand2Before - 1, game.TurnManager.GetHandOf(2).Count,
                "『每回合只能发动一次』→ 第二次死亡不再弃牌");
        }

        // ==================== ⑦【2026-09 修复】次数用尽后**直接不能发动**（收集阶段即拦） ====================

        /// <summary>
        /// 用户实测：「JC031 可以一回合内多次发动效果，虽然只有一次生效了，但是需要后续**直接不能发动**」。
        /// 根因：次数上限原先只在**结算前**检查 ⇒ 已达上限的触发仍会入堆叠（并弹触发排序窗/目标玩家窗）。
        /// 修复：`TriggerRegistry` 在**收集阶段**就按同一判据拦下（`IsAbilityLimitReached`）。
        /// </summary>
        public void TestDeathBranch_次数用尽后不再收集触发()
        {
            var game = NewGame();
            var (summoner, victim1, area) = Setup(game);
            var gw = UseGateway(game);

            game.CardManager.ResolveDeath(victim1, CardManager.DeathCause.Destroy);
            ResolveStackOnce(game);

            // 【2026-10-27 第三版改锚点】注入网关后 `TurnManager.RunTriggerPhaseDispatch`(:1659) 整条转
            // `RunTriggerPhaseAsync`(:1697)，`ITriggerView.OpenTriggerOrderForPlayer` **一次都不会被调用** ⇒
            // 不能再拿视图的收集记录当判据（原来的 `EnterAllTriggerView.CollectedEffectIds` 断言恒为 0）。
            // 改验**服务端真实下发**的 `Kind.SelectTriggerOrder`：同为"收集进排序阶段"的证据，且走的是生产通道。
            Assert.AreEqual(1, gw.OrderRequests, "第一次死亡：触发被收集进排序阶段（下发 1 次 SelectTriggerOrder）");
            Assert.AreEqual(1, gw.LastOrderUids.Count, "收集的是 1 条触发");
            Assert.AreEqual(summoner.UID, gw.LastOrderUids[0], "收集的是 JC031 唤灵师自己的触发");
            Assert.AreEqual(1, gw.PlayerRequests, "第一次：弹过目标玩家窗");

            // 同回合第二个本方角色死亡 → 次数已用尽 ⇒ **不收集**（不弹窗、不入堆叠）
            var victim2 = game.CardManager.CreateCardInstance(Probe("TS_db_victim2"), 1);
            game.ZoneManager.MoveToArea(victim2, area, 1);
            game.CardManager.ResolveDeath(victim2, CardManager.DeathCause.Destroy);

            Assert.AreEqual(1, gw.OrderRequests,
                "『每回合只能发动一次』→ 第二次死亡**根本不再收集**该触发（不再下发排序请求）");
            Assert.AreEqual(1, gw.PlayerRequests, "不再弹目标玩家窗");
            Assert.IsTrue(game.StackManager.IsEmpty, "不再入堆叠");
        }

        // ==================== ⑨【2026-09 修复】运行期授予的"吸血鬼"子类别也满足分支（JC030 联动） ====================

        /// <summary>
        /// 用户实测："资产区有两个鲜血领域忠诚时 JC030 会获得吸血鬼类别，JC030 可以触发 JC031
        /// 让对手随机弃牌的效果，**现在不行**"。
        /// 根因：`DiedVampireCharacter` 读的是**当前**子类别，而 JC030 的"吸血鬼"是**运行期授予**的
        /// （条件持续：血领域忠诚≥2），**离场时被清空** —— 死亡触发在"卡已进墓地之后"才结算 ⇒ 恒不成立。
        /// 修复：`CardManager.ResolveDeath` 在广播前抓"死亡瞬间的当前子类别"快照，谓词读快照。
        /// </summary>
        public void TestDeathBranch_授予的吸血鬼子类别死亡也触发随机弃()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            // 资产区 2 张"血领域忠诚"卡 → JC030 获得吸血鬼类别（条件持续）
            for (int i = 0; i < 2; i++)
            {
                var asset = new PlayerCardData
                {
                    UID = $"TS_db_blood{i}", CardName = "血资产", Cost = 0,
                    CategoryFlag = CardCategory.Attachment, Defense = -1,
                };
                asset.MagicDomains.Add(MagicDomain.Blood);
                asset._effectsInjected = true;
                game.ZoneManager.MoveToAsset(game.CardManager.CreateCardInstance(asset, 1), 1);
            }

            var summoner = game.CardManager.CreateCardInstance(Load("JC031_huanlingshi"), 1);
            game.ZoneManager.MoveToArea(summoner, area, 1);
            // 对手场上放一张卡，保证有"对手玩家"可作目标
            var foe = game.CardManager.CreateCardInstance(Probe("TS_db_foe2"), 2);
            game.ZoneManager.MoveToArea(foe, area, 2);

            var bat = game.CardManager.CreateCardInstance(Load("JC030_juxingbianfu"), 1);
            game.ZoneManager.MoveToArea(bat, area, 1);
            EffectEngine.Instance.RegisterPersistent(bat);
            EffectEngine.Instance.ReevaluatePrereqs(1);
            Assert.IsTrue(bat.HasSubCategory("吸血鬼"), "前置：血领域忠诚≥2 → JC030 **运行期获得**吸血鬼类别");

            var gw = UseGateway(game, askIndex: 0);   // 选「是」→ 随机弃
            int hand2Before = game.TurnManager.GetHandOf(2).Count;

            game.CardManager.ResolveDeath(bat, CardManager.DeathCause.Destroy);
            ResolveStackOnce(game);

            Assert.IsTrue(bat.SubCategoriesAtDeath.Count > 0, "死亡瞬间抓到了子类别快照");
            Assert.AreEqual(1, gw.AskRequests, "运行期授予的『吸血鬼』同样满足分支 → 弹『是否要求随机弃牌』");
            Assert.AreEqual(0, gw.HandRequests, "选『是』→ 随机弃（不询问弃牌者）");
            Assert.AreEqual(hand2Before - 1, game.TurnManager.GetHandOf(2).Count, "P2 被随机弃掉 1 张");
        }

        // ==================== ⑪ 死亡事件资格：暗藏者不算角色 + 死亡控制者按事实（2026-11-15 用户报障） ====================
        //
        // 用户报障（JC090 灵魂契约「每当一个本方角色死亡时，在受此结附的地区上放置一个本方势力标记」）：
        //  · 本方**暗藏者**死亡也触发；
        //  · **敌方**角色死亡也触发。
        // 根因两条，均在本区守门：
        //  ① 谓词只看 `CategoryFlag & Character`。规则书 §2.7：「角色」＝场上**正面朝上**的角色对象，
        //     暗藏者＝背面朝上的角色牌 ⇒ 必须读**死亡瞬间朝向**（`WasCovertAtDeath`），不能只看类别；
        //  ② `ControllerAtDeathOrNow` 旧实现无条件优先 `LastControllerBeforeDeath`，而它在**进墓地**时才写
        //     （死亡广播在离场之前）⇒ 同一张卡**第二次**死亡读到的是**上一轮**的控制者：
        //     "曾在本方死亡、之后复活归敌方"的卡，敌方正身死亡照样判成本方。

        /// <summary>布置：JC090 结附于地区（P1 控制）。</summary>
        private static (CardInstance contract, string area) SetupJC090(GameInitializer game)
        {
            string area = Areas(game)[0];
            var contract = game.CardManager.CreateCardInstance(Load("JC090_linghunqiyue"), 1);
            game.ZoneManager.MoveToAttachedZone(contract, area, 1);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());
            return (contract, area);
        }

        private static bool StackHas(GameInitializer game, CardInstance src)
        {
            foreach (var e in game.StackManager.Entries)
                if (e.SourceCardUid == src.UID) return true;
            return false;
        }

        private static bool WaitStack(GameInitializer game, CardInstance src, int timeoutMs = 2000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (StackHas(game, src)) return true;
                System.Threading.Thread.Sleep(5);
            }
            return StackHas(game, src);
        }

        /// <summary>正例：本方**正面**角色死亡 → 触发入堆叠（对照组，防止"一刀砍掉整条触发"假绿）。</summary>
        [Scenario("SCN-JC090-2-ALLY-FACEUP-TRIGGER")]
        public void TestJC090_本方正面角色死亡触发()
        {
            var game = NewGame();
            var (contract, area) = SetupJC090(game);
            UseGateway(game);

            var victim = game.CardManager.CreateCardInstance(Probe("TS_jc090_ally"), 1);
            game.ZoneManager.MoveToArea(victim, area, 1);
            game.CardManager.ResolveDeath(victim, CardManager.DeathCause.Destroy);

            Assert.IsTrue(WaitStack(game, contract), "本方正面角色死亡必须触发（JC090 正例）");
        }

        /// <summary>反例①：本方**暗藏者**死亡 → 不触发（暗藏者不是「角色」，规则书 §2.7）。</summary>
        [Scenario("SCN-JC090-3-ALLY-COVERT-NO-TRIGGER")]
        public void TestJC090_本方暗藏者死亡不触发()
        {
            var game = NewGame();
            var (contract, area) = SetupJC090(game);
            UseGateway(game);

            var covert = game.CardManager.CreateCardInstance(Probe("TS_jc090_covert"), 1);
            game.ZoneManager.MoveToArea(covert, area, 1);
            covert.SetCovert(true);
            Assert.IsTrue(covert.IsCovert, "前置：本方暗藏者（背面朝上）");

            game.CardManager.ResolveDeath(covert, CardManager.DeathCause.Destroy);
            Assert.IsTrue(covert.WasCovertAtDeath, "前置：死亡瞬间朝向快照＝暗藏");

            Assert.IsFalse(StackHas(game, contract), "本方暗藏者死亡不算『本方角色死亡』→ 不得触发 JC090");
        }

        /// <summary>反例②：**敌方**角色死亡 → 不触发。</summary>
        [Scenario("SCN-JC090-4-ENEMY-NO-TRIGGER")]
        public void TestJC090_敌方角色死亡不触发()
        {
            var game = NewGame();
            var (contract, area) = SetupJC090(game);
            UseGateway(game);

            var enemy = game.CardManager.CreateCardInstance(Probe("TS_jc090_enemy"), 2);
            game.ZoneManager.MoveToArea(enemy, area, 2);
            game.CardManager.ResolveDeath(enemy, CardManager.DeathCause.Destroy);

            Assert.IsFalse(StackHas(game, contract), "敌方角色死亡 → 不得触发『每当一个本方角色死亡时』");
        }

        /// <summary>
        /// 【J05 验收用例】夺控角色死亡：**死亡时的控制者**是夺控方（P1）⇒ 算本方角色，触发。
        /// 进墓地会把 `ControllerId` 重置成拥有者（P2），所以必须读死亡事实快照。
        /// </summary>
        [Scenario("SCN-JC090-5-TAKEOVER-TRIGGER")]
        [Scenario("SCN-JC090-1-CONTROLLED-THEN-DIED")]
        public void TestJC090_夺控角色死亡按死亡控制者放势力()
        {
            var game = NewGame();
            var (contract, area) = SetupJC090(game);
            UseGateway(game);

            var takenOver = game.CardManager.CreateCardInstance(Probe("TS_jc090_takeover"), 2);
            game.ZoneManager.MoveToArea(takenOver, area, 2);
            takenOver.ControllerId = 1;                       // 被本方夺控（拥有者仍是 P2）
            Assert.AreEqual(2, takenOver.OwnerId, "前置：拥有者 P2");
            Assert.AreEqual(1, takenOver.ControllerId, "前置：控制者 P1");

            game.CardManager.ResolveDeath(takenOver, CardManager.DeathCause.Destroy);

            Assert.AreEqual(2, takenOver.ControllerId, "前置：进墓地后控制者被重置成拥有者");
            Assert.AreEqual(1, takenOver.ControllerAtDeathOrNow, "死亡事实＝P1（夺控方）");
            Assert.IsTrue(WaitStack(game, contract), "夺控来的角色死亡＝本方角色死亡 → 触发 JC090");
        }

        /// <summary>
        /// 反例③（本次根因②的守门）：一张卡**曾在本方控制下死亡**，之后复活归敌方再死亡 ⇒ 不得再算本方。
        ///
        /// 旧实现无条件优先 `LastControllerBeforeDeath`（写于进墓地，晚于死亡广播）⇒ 第二次死亡读到上一轮的 P1，
        /// 静默把敌方角色判成本方（用户报障"敌方角色死亡也触发"的实机形态）。
        /// </summary>
        [Scenario("SCN-JC090-6-REVIVED-ENEMY-NO-TRIGGER")]
        public void TestJC090_复活后归敌方的角色死亡不触发()
        {
            var game = NewGame();
            var (contract, area) = SetupJC090(game);
            UseGateway(game);

            // 第一次死亡：本方控制（写 LastControllerBeforeDeath=P1）
            var revived = game.CardManager.CreateCardInstance(Probe("TS_jc090_revived"), 1);
            game.ZoneManager.MoveToArea(revived, area, 1);
            game.CardManager.ResolveDeath(revived, CardManager.DeathCause.Destroy);
            Assert.AreEqual(1, revived.LastControllerBeforeDeath, "前置：上一轮死亡的控制者＝P1");
            Assert.IsTrue(WaitStack(game, contract), "前置：第一次（本方）死亡确实触发过 JC090");
            ResolveStackOnce(game);                       // 把第一次触发的堆叠条目结算掉，避免与第二次混淆
            Assert.IsTrue(game.StackManager.IsEmpty, "前置：堆叠已清空");

            // 复活回场，且已归敌方控制
            game.ZoneManager.MoveToArea(revived, area, 2);
            Assert.AreEqual(2, revived.ControllerId, "前置：回场后控制者＝P2");
            Assert.AreEqual(2, revived.ControllerAtDeathOrNow,
                "在场上时读实时控制者（不能拿上一轮死亡的控制者当事实）");

            // 第二次死亡：不得触发
            game.CardManager.ResolveDeath(revived, CardManager.DeathCause.Destroy);
            Assert.AreEqual(2, revived.ControllerAtDeathOrNow, "第二次死亡的事实控制者＝P2");
            Assert.IsFalse(StackHas(game, contract), "复活后归敌方的角色死亡 → 不得算本方角色");
        }

        /// <summary>
        /// 共享谓词的"角色"口径：暗藏者不是角色（规则书 §2.7）。
        /// 覆盖 `DiedAnyCharacter`（JC045）与 `DiedVampireCharacter`（JC031 分支）——
        /// 这四个死亡谓词共用同一 helper，任何一处退回"只看类别"都会让本用例变红。
        /// </summary>
        [Scenario("SCN-DEATH-PREDICATE-COVERT-NOT-CHARACTER")]
        public void Test死亡谓词_暗藏者不计为角色()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            var src = game.CardManager.CreateCardInstance(Probe("TS_dp_src"), 1);
            game.ZoneManager.MoveToArea(src, area, 1);

            var faceUp = game.CardManager.CreateCardInstance(Probe("TS_dp_faceup", "吸血鬼"), 1);
            game.ZoneManager.MoveToArea(faceUp, area, 1);
            var covert = game.CardManager.CreateCardInstance(Probe("TS_dp_covert", "吸血鬼"), 1);
            game.ZoneManager.MoveToArea(covert, area, 1);
            covert.SetCovert(true);

            var ee = EffectEngine.Instance;
            Assert.IsTrue(ee.EvaluateCondition("DiedAnyCharacter", src, faceUp, faceUp, 1, null),
                "对照：正面角色死亡满足 DiedAnyCharacter");
            Assert.IsFalse(ee.EvaluateCondition("DiedAnyCharacter", src, covert, covert, 1, null),
                "暗藏者不是「角色」→ DiedAnyCharacter 不满足");
            Assert.IsTrue(ee.EvaluateCondition("DiedVampireCharacter", src, faceUp, faceUp, 1, null),
                "对照：正面吸血鬼角色满足 DiedVampireCharacter");
            Assert.IsFalse(ee.EvaluateCondition("DiedVampireCharacter", src, covert, covert, 1, null),
                "暗藏者不是「角色」→ 吸血鬼分支不满足");
        }
    }
}
