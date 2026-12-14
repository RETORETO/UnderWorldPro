using System;
using System.Collections.Generic;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【P3·赢取地区触发·步骤5（2026-11）】
    /// 本套件锁定的形态：被赢走地区自身的"赢取触发"能力（与玩家卡的 OnAreaWon 第1步广播**不同时点**）。
    ///
    /// 架构（与玩家卡实现严格区分）：
    ///  · 数据：地区卡模板用 <see cref="AreaCardData.EffectDataList"/>（复用 EffectData/EffectAction），
    ///    由 <see cref="AreaEffectFactory"/> 按 UID 构建，WorldDeckManager 加载地区时 EnsureEffects。
    ///  · 接入：<see cref="TurnManager.ResolveEntry"/> 在结算完 AreaWon（步骤2~4）后，若该地区的
    ///    EffectDataList 非空，收集其中 <see cref="EffectTiming.AreaWinTrigger"/> 的效果为
    ///    <see cref="StackEffectInstance"/>，交**标准触发管线** <c>RunTriggerPhase</c> 处理
    ///    （与 OnAreaWon 等所有触发效果同一通道）：
    ///      · 触发排序窗中把效果"加入堆叠"＝玩家选择发动；"拒绝加入堆叠"（放弃）＝不发动，
    ///        **不做额外"是否发动"确认弹窗**（与其他触发效果口径完全一致）；
    ///      · 强制触发（<see cref="EffectData.Forced"/>＝true）在联机网关路径不可放弃；
    ///      · 入栈后由 <see cref="EffectEngine.ResolveEffect"/> 直接结算（不二次询问）。
    ///  · 牺牲顺序：来源为地区卡时以 <see cref="CardInstance.ControllerId"/>（＝赢取者）为先手
    ///    （满足"赢取者优先顺序选择，先选者后选者可见"的口径，见 `EffectEngine.ResolveSacrificeChoice`）。
    ///
    /// 覆盖范围：
    ///  ① 结构：DQ007 / DQ005 的赢取触发效果注册正确（时机＝AreaWinTrigger、动词/参数正确）。
    ///  ② 机制：真实赢取流程下，"加入堆叠"（发动）逐效果结算、"放弃"（不发动）不结算。
    ///  ③ DQ007：赢取切尔诺贝利对全场所有角色各造成 1 点伤害。
    ///  ④ DQ005（牺牲部分）：每位玩家牺牲一个角色，赢取者优先选择。
    ///  ⑤ 集成：真实赢取流程结算 AreaWon 后推入 Trigger 条目并结算；决策挂起期间堆叠非空
    ///     （原子连接，不误触发新一轮赢取）。
    ///  ⑥ 秘社标志类：DQ013 埃里伯斯山 / DQ026 杭州 ⇒ 双方秘社各 1 个【隐秘】（对象写成**秘社集合**）。
    ///  ⑦ 每位玩家抓牌：DQ024 巴黎 ⇒ 双方各抓 1 张；「你可以」的秘密对抗是**动作级**可选。
    ///  ⑧ DQ012 武陵源 ⇒ **强制**隐秘对抗实际发生 + 「获胜所需分数减少 2」只作用于赢取者。
    ///  ⑨ DQ003 京都 ⇒ 「所有**非人类**角色」（`DeckSearchFilter` 的 `!` 取反段）翻面为暗藏者。
    /// </summary>
    public class P3AreaWinTriggerEffectsTests : TestRunner
    {
        private const string Dq007Tres = "res://Cards/Data/AreaCards/DQ007_qieernuobeili.tres";
        private const string Dq005Tres = "res://Cards/Data/AreaCards/DQ005_mosike.tres";
        private const string Dq012Tres = "res://Cards/Data/AreaCards/DQ012_wulingyuan.tres";
        private const string Dq013Tres = "res://Cards/Data/AreaCards/DQ013_ailibosishan.tres";
        private const string Dq024Tres = "res://Cards/Data/AreaCards/DQ024_bali.tres";
        private const string Dq026Tres = "res://Cards/Data/AreaCards/DQ026_hangzhou.tres";
        private const string Dq003Tres = "res://Cards/Data/AreaCards/DQ003_jingdu.tres";

        // ==================== 通用助手 ====================

        private static GameInitializer NewGame(int areas = 2, Script.Interfaces.ITriggerView view = null)
        {
            var game = new GameInitializer { DebugSeed = 711 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            // 默认放弃全部玩家卡触发（无 JC079/JC120 类 OnAreaWon 触发干扰本批次时序）；
            // 调用方传 view 时覆盖为指定桩（用于驱动地区卡自身的赢取触发）。
            game.TurnManager.SetTriggerView(view ?? new AbandonTriggerView());
            return game;
        }

        /// <summary>加载地区卡模板并注入其"赢取触发"效果（必须先 RegisterAll，Builder 才在位）。</summary>
        private static AreaCardData LoadArea(string tresPath)
        {
            Cards.Effects.AllEffects.RegisterAll();
            Cards.Effects.AreaEffects.RegisterAll();
            var data = Godot.ResourceLoader.Load<AreaCardData>(tresPath);
            Assert.IsNotNull(data, "地区模板应可加载: " + tresPath);
            AreaEffectFactory.EnsureEffects(data);
            return data;
        }

        /// <summary>创建一个地区卡实例（赢取者＝控制者，决定牺牲先后手）。</summary>
        private static CardInstance MakeAreaInstance(GameInitializer game, AreaCardData data, int controllerId)
        {
            var inst = game.CardManager.CreateCardInstance(data, controllerId);
            inst.OwnerId = controllerId;
            inst.ControllerId = controllerId;
            return inst;
        }

        /// <summary>角色探针（有防御、正面、场上角色，可被赢取触发伤害/牺牲）。</summary>
        private static CardInstance ProbeCharacter(GameInitializer game, string uid, int playerId, string area,
            int defense = 2, string[] subCategories = null)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "角色_" + uid, Cost = 1,
                CategoryFlag = CardCategory.Character, Defense = defense,
            };
            if (subCategories != null)
                foreach (var s in subCategories) tmpl.SubCategories.Add(s);
            tmpl._effectsInjected = true;
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, area, playerId);
            return card;
        }

        private static string AreaUid(GameInitializer game, int slotZeroBased) => game.AreaManager.GetOrderedAreaUids()[slotZeroBased];

        /// <summary>把指定地区顶到"可赢取"（标记值取足够大，避免依赖地区 RequiredPower 具体值）。</summary>
        private static void MakeWinable(GameInitializer game, string area, int winnerId)
            => game.AreaManager.AddPowerMark(area, winnerId, 30);

        /// <summary>把堆叠推空（双方连续让过 ⇒ 逐条结算）。</summary>
        private static void Drain(GameInitializer game, int max = 24)
        {
            for (int i = 0; i < max && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        private static EffectData FindEffect(AreaCardData data, string effectId)
        {
            if (data?.EffectDataList == null) return null;
            foreach (var e in data.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        /// <summary>把槽位 0 的默认地区替换为指定地区卡实例（返回该实例 UID），供真实赢取流程使用。</summary>
        private static string PlantAreaAtSlot0(GameInitializer game, AreaCardData data, int controllerId)
        {
            var old = game.AreaManager.GetOrderedAreaInstances()[0];
            game.AreaManager.UnregisterArea(old.UID);
            var inst = MakeAreaInstance(game, data, controllerId);
            game.AreaManager.RegisterArea(inst.UID, 1, inst);
            return inst.UID;
        }

        // ==================== 触发排序视图桩（标准触发管线） ====================

        /// <summary>放弃全部触发（一条都不入堆叠）＝玩家选"不发动"。</summary>
        private sealed class AbandonTriggerView : Script.Interfaces.ITriggerView
        {
            public int Opened;
            public int Collected;

            public void OpenTriggerOrderForPlayer(int ownerPlayerId,
                List<StackEffectInstance> triggers,
                Action<List<StackEffectInstance>> onEnterStack, Action onDone)
            {
                Opened++;
                Collected = triggers?.Count ?? 0;
                onDone?.Invoke();   // 不入堆叠（不调用 onEnterStack）＝放弃
            }

            public void RequestTargetSelection(StackEffectInstance trigger, List<string> validTargetUids,
                Action<string> onPicked) => onPicked?.Invoke(null);

            public void RemoveOrderEntries(List<StackEffectInstance> pushed) { }
        }

        /// <summary>"玩家点『全部入堆叠』并关窗"＝玩家选"发动"。</summary>
        private sealed class PushAllTriggerView : Script.Interfaces.ITriggerView
        {
            public int Opened;
            public int Collected;

            public void OpenTriggerOrderForPlayer(int ownerPlayerId,
                List<StackEffectInstance> triggers,
                Action<List<StackEffectInstance>> onEnterStack, Action onDone)
            {
                Opened++;
                Collected = triggers?.Count ?? 0;
                onEnterStack?.Invoke(new List<StackEffectInstance>(triggers ?? new List<StackEffectInstance>()));
                onDone?.Invoke();
            }

            public void RequestTargetSelection(StackEffectInstance trigger, List<string> validTargetUids,
                Action<string> onPicked) => onPicked?.Invoke(null);

            public void RemoveOrderEntries(List<StackEffectInstance> pushed) { }
        }

        // ==================== 决策网关桩（DQ005 牺牲选目标） ====================

        /// <summary>
        /// 牺牲选目标专用网关：只处理 <see cref="ChoiceRequest.Kind.SelectTarget"/>（DQ005 的 SacrificeChoice），
        /// 按 <see cref="SacPick"/> 或首个候选回包；记录收到的全部请求（供顺序断言）。
        /// </summary>
        private sealed class SacGateway : IInputGateway
        {
            public Func<ChoiceRequest, string> SacPick;
            public readonly List<ChoiceRequest> Seen = new List<ChoiceRequest>();

            public System.Threading.Tasks.Task<ChoiceResult> RequestChoice(int playerId, ChoiceRequest req)
            {
                Seen.Add(req);
                if (req.RequestKind == ChoiceRequest.Kind.SelectTarget)
                {
                    string uid = SacPick != null ? SacPick(req)
                        : (req.OptionUids != null && req.OptionUids.Count > 0 ? req.OptionUids[0] : null);
                    return System.Threading.Tasks.Task.FromResult(new ChoiceResult { SelectedUid = uid, Cancelled = false });
                }
                return System.Threading.Tasks.Task.FromResult(new ChoiceResult { Cancelled = true });
            }
        }

        // ==================== ① 结构 ====================

        public void TestAreaWinTrigger_DQ007结构()
        {
            var data = LoadArea(Dq007Tres);
            Assert.IsTrue(data.EffectDataList.Count > 0, "DQ007 应带赢取触发效果");

            var e = FindEffect(data, "DQ007_A_WinTriggerDamage");
            Assert.IsNotNull(e, "DQ007 应有赢取触发效果 DQ007_A_WinTriggerDamage");
            Assert.AreEqual(EffectTiming.AreaWinTrigger, e.Timing, "时机＝赢取地区触发（步骤5，≠ OnAreaWon）");
            Assert.AreEqual(TargetKind.Character, e.Target.Kind, "目标＝所有角色");
            Assert.AreEqual(MassMode.AllInArea, e.Target.MassMode, "群体模式＝区域内全部");
            Assert.IsTrue(e.Target.AllAreas, "跨全部地区（全场）");
            Assert.IsFalse(e.Target.NeedsSelection, "无需玩家选择目标");
            Assert.AreEqual(ActionVerb.DealDamage, e.Actions[0].Verb, "动作＝造成伤害");
            Assert.AreEqual("1", e.Actions[0].Args[0], "伤害值＝1");
        }

        public void TestAreaWinTrigger_DQ005结构()
        {
            var data = LoadArea(Dq005Tres);
            Assert.IsTrue(data.EffectDataList.Count > 0, "DQ005 应带赢取触发效果");

            var e = FindEffect(data, "DQ005_A_WinTriggerSacrifice");
            Assert.IsNotNull(e, "DQ005 应有赢取触发效果 DQ005_A_WinTriggerSacrifice（牺牲部分）");
            Assert.AreEqual(EffectTiming.AreaWinTrigger, e.Timing, "时机＝赢取地区触发（步骤5）");
            Assert.AreEqual(ActionVerb.SacrificeChoice, e.Actions[0].Verb, "动作＝牺牲选择");
            Assert.AreEqual("角色", e.Actions[0].Args[0], "牺牲种类＝角色");
            Assert.AreEqual("每位玩家", e.Actions[0].Args[1], "牺牲范围＝每位玩家");
            Assert.AreEqual("任意", e.Actions[0].Args[2], "地区范围＝任意");
            Assert.AreEqual(4, e.Actions[0].Args.Count, "第 4 参数＝抓牌模式");
            Assert.AreEqual("抓防御力", e.Actions[0].Args[3], "牺牲后按牺牲角色的（实例）防御力抓牌");
            Assert.AreEqual(1, data.EffectDataList.Count, "牺牲+抓牌合为一条效果（抓牌张数依赖牺牲结果，不能拆）");
        }

        // ==================== ② 机制：发动 / 不发动 ====================

        /// <summary>赢取者放弃触发（排序窗不入堆叠）→ 不结算、角色不受伤害。</summary>
        public void TestAreaWinTrigger_选择不发动_不结算()
        {
            var view = new AbandonTriggerView();
            var game = NewGame(view: view);

            var data = LoadArea(Dq007Tres);
            string areaUid = PlantAreaAtSlot0(game, data, 1);
            string area2 = AreaUid(game, 1);
            var c = ProbeCharacter(game, "TS_dq_no", 1, area2);
            int dmgBefore = c.Damage;

            MakeWinable(game, areaUid, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.IsTrue(view.Opened > 0, "赢取触发应进入标准触发管线（弹出排序窗）");
            Assert.AreEqual(dmgBefore, c.Damage, "放弃发动 ⇒ 角色不受伤害");
        }

        // ==================== ③ DQ007：全场角色各 1 伤 ====================

        /// <summary>真实赢取流程 + 发动：对全场所有角色各造成 1 点伤害。</summary>
        public void TestAreaWinTrigger_DQ007发动_全场角色各1伤()
        {
            var view = new PushAllTriggerView();
            var game = NewGame(view: view);

            var data = LoadArea(Dq007Tres);
            string areaUid = PlantAreaAtSlot0(game, data, 1);
            string area2 = AreaUid(game, 1);

            // 双方各放 2 个角色（在槽位2，避开被赢地区的步骤3归位）
            var p1a = ProbeCharacter(game, "TS_dq_d1a", 1, area2);
            var p1b = ProbeCharacter(game, "TS_dq_d1b", 1, area2);
            var p2a = ProbeCharacter(game, "TS_dq_d2a", 2, area2);
            var p2b = ProbeCharacter(game, "TS_dq_d2b", 2, area2);

            MakeWinable(game, areaUid, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            // 全场所有角色各受 1 点伤害（未达防御，未死）
            Assert.AreEqual(1, p1a.Damage, "P1 角色 a 受 1 伤");
            Assert.AreEqual(1, p1b.Damage, "P1 角色 b 受 1 伤");
            Assert.AreEqual(1, p2a.Damage, "P2 角色 a 受 1 伤");
            Assert.AreEqual(1, p2b.Damage, "P2 角色 b 受 1 伤");
            Assert.IsFalse(p1a.IsDead(), "1 伤未达防御（Defense=2），不应死亡");

            // 触发确实经标准管线收集并发动
            Assert.IsTrue(view.Opened > 0, "赢取触发应弹出排序窗");
            Assert.IsTrue(view.Collected >= 1, "应收集到 DQ007 的赢取触发");
        }

        // ==================== ④ DQ005（牺牲部分）：双方各牺牲一个，赢取者先选 ====================

        /// <summary>真实赢取流程 + 发动：双方各牺牲一个角色，赢取者（P1）先选、对手（P2）后选。</summary>
        public void TestAreaWinTrigger_DQ005发动_双方各牺牲一个_赢取者先选()
        {
            var view = new PushAllTriggerView();
            var gw = new SacGateway();
            gw.SacPick = req =>
            {
                if (req.OptionUids.Contains("c1a")) return "c1a";
                if (req.OptionUids.Contains("c2a")) return "c2a";
                return req.OptionUids.Count > 0 ? req.OptionUids[0] : null;
            };
            var game = NewGame(view: view);
            game.EffectEngine.InputGateway = gw;

            var data = LoadArea(Dq005Tres);
            int winner = 1;
            string areaUid = PlantAreaAtSlot0(game, data, winner);

            string area2 = AreaUid(game, 1);
            // 牺牲对象用不同防御力（c1a=4、c2a=1）⇒ 各自抓 4 / 1 张（不是"都只抽 1 张"）
            var c1a = ProbeCharacter(game, "c1a", 1, area2, defense: 4);
            var c1b = ProbeCharacter(game, "c1b", 1, area2, defense: 5);
            var c2a = ProbeCharacter(game, "c2a", 2, area2, defense: 1);
            var c2b = ProbeCharacter(game, "c2b", 2, area2, defense: 3);

            int p1HandBefore = game.CardManager.GetHandCardsByOwner(1).Count;
            int p2HandBefore = game.CardManager.GetHandCardsByOwner(2).Count;

            MakeWinable(game, areaUid, winner);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            // 双方各牺牲一个：指定的 c1a / c2a 进墓地（牺牲＝死亡），另一只仍在争夺区存活
            Assert.AreEqual(CardZone.Graveyard, c1a.CurrentZone, "赢取者 P1 的 c1a 被牺牲（进墓地）");
            Assert.AreEqual(CardZone.AreaZone, c1b.CurrentZone, "P1 的 c1b 未被牺牲（仍在场）");
            Assert.AreEqual(CardZone.Graveyard, c2a.CurrentZone, "对手 P2 的 c2a 被牺牲（进墓地）");
            Assert.AreEqual(CardZone.AreaZone, c2b.CurrentZone, "P2 的 c2b 未被牺牲（仍在场）");

            // 顺序：先问赢取者（P1）牺牲选目标，再问 P2
            var sac = gw.Seen.FindAll(r => r.RequestKind == ChoiceRequest.Kind.SelectTarget);
            Assert.AreEqual(2, sac.Count, "双方各收到一次牺牲选目标请求");
            Assert.AreEqual(1, sac[0].PlayerId, "赢取者（P1）的牺牲选择先于对手（先选者后选者可见）");
            Assert.AreEqual(2, sac[1].PlayerId, "对手（P2）的牺牲选择在后");

            // 抓牌张数＝各自牺牲角色的（实例）防御力：P1 抓 4、P2 抓 1（不是"都只抽 1 张"）
            Assert.AreEqual(p1HandBefore + 4, game.CardManager.GetHandCardsByOwner(1).Count,
                "P1 牺牲防御力 4 的角色 ⇒ 抓 4 张");
            Assert.AreEqual(p2HandBefore + 1, game.CardManager.GetHandCardsByOwner(2).Count,
                "P2 牺牲防御力 1 的角色 ⇒ 抓 1 张");
        }

        /// <summary>
        /// 【跨动作取值·实例防御】`上一条动作卡:防御力` 取的是**实例防御**（`CurrentDefense`，含修正），
        /// 不是模板印刷防御（`PlayerTemplate.Defense`）。用户 2026-11 口径的直接验证。
        /// </summary>
        public void TestCrossActionValue_防御力取实例值()
        {
            var game = NewGame();
            var tmpl = new PlayerCardData
            {
                UID = "TS_def_probe", CardName = "实例防御探针", Cost = 1,
                CategoryFlag = CardCategory.Character, Defense = 2,
            };
            tmpl._effectsInjected = true;
            var card = game.CardManager.CreateCardInstance(tmpl, 1);
            card.CurrentDefense = 5;   // 实例被修正为 5（模板仍是 2）

            var ctx = new Script.Manager.EffectValueResolver.ValueContext { LastActionCard = card };
            var r = Script.Manager.EffectValueResolver.Evaluate("上一条动作卡:防御力", ctx, out int v, out string reason);

            Assert.AreEqual(Script.Manager.EffectValueResolver.ValueEvalResult.Ok, r, "应能求值：" + reason);
            Assert.AreEqual(5, v, "取实例防御 5，而不是模板防御 2");
        }

        // ==================== ⑤ 集成：真实赢取流程推入 Trigger 并结算 ====================

        /// <summary>
        /// 真实链路：把 DQ007 种到槽位1 → power 标记达标 → TryStartAreaWin 入栈（AreaWon）→
        /// 结算步骤2~4 后收集 AreaWinTrigger → 标准触发管线结算步骤5（发动 → 全场伤害）。
        /// 把断言角色放在**另一个**槽位（避免步骤3 卡归位把它们送回牌库），从而验证步骤5 的伤害确实落地。
        /// </summary>
        public void TestAreaWinTrigger_真实赢取推入Trigger并结算()
        {
            var view = new PushAllTriggerView();
            var game = NewGame(2, view: view);

            var data = LoadArea(Dq007Tres);
            string areaUid = PlantAreaAtSlot0(game, data, 1);
            string area2 = AreaUid(game, 1);
            var p1 = ProbeCharacter(game, "TS_int_p1", 1, area2);
            var p2 = ProbeCharacter(game, "TS_int_p2", 2, area2);

            int winner = 1;
            MakeWinable(game, areaUid, winner);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            // 步骤5 伤害落地：槽位2 的双方角色各受 1 伤
            Assert.AreEqual(1, p1.Damage, "真实流程：步骤5 赢取触发对全场角色造成伤害（P1）");
            Assert.AreEqual(1, p2.Damage, "真实流程：步骤5 赢取触发对全场角色造成伤害（P2）");

            // 触发确实经标准触发管线发动（证明来自被赢地区的"赢取触发"，而非玩家卡的 OnAreaWon 触发）
            Assert.IsTrue(view.Opened > 0, "真实流程也应弹出触发排序窗");
            Assert.IsTrue(game.StackManager.IsEmpty, "真实流程结束后堆叠应清空（AreaWon + Trigger 均结算完）");
        }

        // ==================== ⑤b 【B-JC079-1】圣婴：赢取后进计分区 ====================

        private static PlayerCardData LoadCard(string fileName)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>("res://Cards/Data/PlayerCards/JC/" + fileName + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        /// <summary>
        /// 【B-JC079-1】圣婴「赢取触发：当你赢取本地区时，将圣婴置入你的计分区，
        /// 而非置入其拥有者的牌库底」。
        ///
        /// 报障原话很含糊（「存在BUG，但是也可以后续再改」），所以本条把**两条分支**都钉死：
        ///  ① 本方赢取 ⇒ 圣婴进**计分区**（不是牌库底），且 1 分值即时计入总分；
        ///  ② 敌方赢取 ⇒ 条件 `WinnerIsSelfInSameArea` 不成立，照常回**拥有者牌库底**。
        /// 只测 ① 的话，"无条件把卡塞进计分区"这种错法也会绿 ⇒ ② 是必需的负例。
        ///
        /// 时点前提：`OnAreaWon` 在"赢取条目入栈**之前**"广播，此时圣婴还在争夺区，
        /// 所以 `MoveToZone{自身, 计分区}` 能真正落地，随后归位扫描扫不到它。
        /// </summary>
        public void TestAreaWinTrigger_JC079圣婴赢取后进计分区()
        {
            foreach (int winner in new[] { 1, 2 })
            {
                var game = NewGame(2, view: new PushAllTriggerView());
                string areaUid = AreaUid(game, 0);

                var tmpl = LoadCard("JC079_shengying");
                Assert.IsNotNull(tmpl, "JC079 模板应可加载");
                var card = game.CardManager.CreateCardInstance(tmpl, 1);
                Assert.IsNotNull(card, "应能创建圣婴实例");
                game.ZoneManager.MoveToArea(card, areaUid, 1);

                int scoreBefore = game.PlayerManager.GetScoreTotal(1);
                MakeWinable(game, areaUid, winner);
                game.AreaManager.TryStartAreaWin(game.StackManager);
                Drain(game);

                if (winner == 1)
                {
                    Assert.AreEqual(CardZone.ScoreZone, card.CurrentZone,
                        "本方赢取 ⇒ 圣婴必须进**计分区**，而不是被归位送回牌库底");
                }
                else
                {
                    Assert.AreEqual(CardZone.Deck, card.CurrentZone,
                        "敌方赢取 ⇒ 触发条件不成立，圣婴照常回拥有者牌库底");
                    Assert.AreEqual(scoreBefore, game.PlayerManager.GetScoreTotal(1),
                        "敌方赢取不得给 P1 加分（这是本条与前一条的区别：分的是『谁赢』）");
                }
            }

            // 分值判据必须用**对照**：赢取地区本身也给分（实测同样的场景不放圣婴也有 2 分），
            // 所以绝对值得按"放圣婴 vs 不放圣婴"的差值算，否则这条断言只是在测赢取流程。
            Assert.AreEqual(ScoreAfterOwnWin(withShengYing: false) + 1, ScoreAfterOwnWin(withShengYing: true),
                "圣婴是『1分值』卡：进计分区必须比不放它多 1 分（该卡 Score 曾被写成 0，效果等于白做）");
        }

        /// <summary>同构场景跑一遍"P1 赢取一次"，返回 P1 的分数；`withShengYing` 决定争夺区里有没有圣婴。</summary>
        private static int ScoreAfterOwnWin(bool withShengYing)
        {
            var game = NewGame(2, view: new PushAllTriggerView());
            string areaUid = AreaUid(game, 0);
            if (withShengYing)
            {
                var card = game.CardManager.CreateCardInstance(LoadCard("JC079_shengying"), 1);
                game.ZoneManager.MoveToArea(card, areaUid, 1);
            }
            MakeWinable(game, areaUid, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);
            return game.PlayerManager.GetScoreTotal(1);
        }

        // ==================== ⑥ 秘社标志类：DQ013 埃里伯斯山 / DQ026 杭州 ====================

        /// <summary>清空双方手牌与牌库（让"取牌库顶"的输入完全可控，同 SecretDuelTests 口径）。</summary>
        private static void ClearHandsAndDecks(GameInitializer game)
        {
            for (int pid = 1; pid <= 2; pid++)
            {
                foreach (var c in new List<CardInstance>(game.CardManager.GetHandCardsByOwner(pid)))
                    game.ZoneManager.MoveToGraveyard(c, pid);
                foreach (var c in new List<CardInstance>(game.TurnManager.GetDeckOf(pid)))
                {
                    game.TurnManager.RemoveCardFromDeckOf(pid, c);
                    game.ZoneManager.MoveToGraveyard(c, pid);
                }
            }
        }

        /// <summary>把一张探针牌放到指定玩家的牌库顶（必须走 `MoveToDeckTop`，否则 `CurrentZone` 不更新）。</summary>
        private static CardInstance PutOnDeckTop(GameInitializer game, string uid, int pid, int cost, int secret = 0,
            CardCategory cat = CardCategory.Character)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost,
                CategoryFlag = cat, Defense = 1, SecretValue = secret,
            };
            tmpl._effectsInjected = true;
            var c = game.CardManager.CreateCardInstance(tmpl, pid);
            game.ZoneManager.MoveToDeckTop(c, pid, toTop: true);
            return c;
        }

        private static int SecretCount(GameInitializer game, int pid)
            => CouncilMarks.CountFor(game.ZoneManager, pid, CouncilMarks.Secret);

        public void TestAreaWinTrigger_DQ013结构()
        {
            var data = LoadArea(Dq013Tres);
            var e = FindEffect(data, "DQ013_A_WinTriggerSecretOnAllCouncils");
            Assert.IsNotNull(e, "DQ013 应有赢取触发效果（在所有秘社上各放置一个【隐秘】）");
            Assert.AreEqual(EffectTiming.AreaWinTrigger, e.Timing, "时机＝赢取地区触发（步骤5）");
            Assert.AreEqual(ActionVerb.PlaceCounter, e.Actions[0].Verb, "动作＝在卡上放置标志");
            Assert.AreEqual("隐秘", e.Actions[0].Args[0], "标志名＝【隐秘】");
            Assert.AreEqual("1", e.Actions[0].Args[1], "数量＝1");
            Assert.AreEqual("所有秘社", e.Actions[0].Args[2], "对象＝秘社集合（不是单张卡）");
        }

        public void TestAreaWinTrigger_DQ026结构()
        {
            var data = LoadArea(Dq026Tres);
            var e = FindEffect(data, "DQ026_A_WinTriggerSecretOnEachCouncil");
            Assert.IsNotNull(e, "DQ026 应有赢取触发效果（每位玩家的秘社上各放置一个【隐秘】）");
            Assert.AreEqual(EffectTiming.AreaWinTrigger, e.Timing, "时机＝赢取地区触发（步骤5）");
            Assert.AreEqual(ActionVerb.PlaceCounter, e.Actions[0].Verb, "动作＝在卡上放置标志");
            Assert.AreEqual("隐秘", e.Actions[0].Args[0], "标志名＝【隐秘】");
            Assert.AreEqual("每位玩家的秘社", e.Actions[0].Args[2], "对象＝秘社集合（与「所有秘社」等价的写法）");
        }

        /// <summary>真实赢取 + 发动：双方秘社各得 1 个【隐秘】（秘社集合的落点收口 `CouncilMarks.Add`）。</summary>
        public void TestAreaWinTrigger_DQ013发动_双方秘社各一个隐秘()
        {
            var view = new PushAllTriggerView();
            var game = NewGame(view: view);
            var data = LoadArea(Dq013Tres);
            string areaUid = PlantAreaAtSlot0(game, data, 1);

            int p1Before = SecretCount(game, 1);
            int p2Before = SecretCount(game, 2);

            MakeWinable(game, areaUid, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.IsTrue(view.Opened > 0, "赢取触发应弹出排序窗");
            Assert.AreEqual(p1Before + 1, SecretCount(game, 1), "P1 秘社获得 1 个【隐秘】");
            Assert.AreEqual(p2Before + 1, SecretCount(game, 2), "P2 秘社同样获得 1 个【隐秘】（所有秘社）");
        }

        // ==================== ⑦ 每位玩家抓牌：DQ024 巴黎 ====================

        public void TestAreaWinTrigger_DQ024结构()
        {
            var data = LoadArea(Dq024Tres);
            var e = FindEffect(data, "DQ024_A_WinTriggerDrawAndDuel");
            Assert.IsNotNull(e, "DQ024 应有赢取触发效果（每位玩家抓一张牌，你可以进行一次隐秘对抗）");
            Assert.AreEqual(EffectTiming.AreaWinTrigger, e.Timing, "时机＝赢取地区触发（步骤5）");
            Assert.AreEqual(2, e.Actions.Count, "抓牌 + 可选隐秘对抗＝两个动作");
            Assert.AreEqual(ActionVerb.Draw, e.Actions[0].Verb, "第 1 个动作＝抓牌");
            Assert.AreEqual("1", e.Actions[0].Args[0], "每位玩家抓 1 张");
            Assert.AreEqual("双方", e.Actions[0].Args[1], "抓牌者＝双方（每位玩家各抓）");
            Assert.IsFalse(e.Actions[0].Optional, "抓牌是强制的");
            Assert.AreEqual(ActionVerb.SecretDuel, e.Actions[1].Verb, "第 2 个动作＝隐秘对抗");
            Assert.IsTrue(e.Actions[1].Optional, "「**你可以**进行一次隐秘对抗」＝动作级可选（抓牌不受影响）");
            Assert.IsFalse(e.Forced, "整条效果仍是可选发动（排序窗里可放弃）");
        }

        /// <summary>真实赢取 + 发动：**双方各抓 1 张**（此前 `Draw` 只能抓来源控制者，这类卡文写不出来）。</summary>
        public void TestAreaWinTrigger_DQ024发动_每位玩家各抓一张()
        {
            var view = new PushAllTriggerView();
            var game = NewGame(view: view);
            var data = LoadArea(Dq024Tres);
            string areaUid = PlantAreaAtSlot0(game, data, 1);

            int p1Before = game.CardManager.GetHandCardsByOwner(1).Count;
            int p2Before = game.CardManager.GetHandCardsByOwner(2).Count;

            MakeWinable(game, areaUid, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.AreEqual(p1Before + 1, game.CardManager.GetHandCardsByOwner(1).Count, "P1 抓 1 张");
            Assert.AreEqual(p2Before + 1, game.CardManager.GetHandCardsByOwner(2).Count, "P2 也抓 1 张（每位玩家）");
        }

        public void TestAreaWinTrigger_JC079先达胜分后不得重新开启地区赢取()
        {
            var game = NewGame(view: new PushAllTriggerView());
            string area = AreaUid(game, 0);
            var card = game.CardManager.CreateCardInstance(LoadCard("JC079_shengying"), 1);
            game.ZoneManager.MoveToArea(card, area, 1);
            game.PlayerManager.AddVictoryThresholdDelta(1, 1 - PlayerManager.VICTORY_SCORE_THRESHOLD);
            int wonEntries = 0;
            game.StackManager.OnEntryPushed += entry =>
            {
                if (entry.Kind == ResolveKind.AreaWon) wonEntries++;
            };
            MakeWinable(game, area, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);
            Assert.IsTrue(game.PlayerManager.IsGameOver);
            Assert.AreEqual(CardZone.ScoreZone, card.CurrentZone);
            Assert.AreEqual(1, game.PlayerManager.GetScoreTotal(1));
            Assert.AreEqual(1, wonEntries, "圣婴进计分区已结束对局，清栈后不得再发起同一赢取");
            game.AreaManager.RequestAreaWin(area, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Assert.IsTrue(game.StackManager.IsEmpty, "终局后效果指定和标记达标都不得再入栈");
        }

        public void TestAreaWinTrigger_DQ024抓牌批次判负后不再询问隐秘对抗()
        {
            var game = NewGame(view: new PushAllTriggerView());
            string areaUid = PlantAreaAtSlot0(game, LoadArea(Dq024Tres), 1);
            ClearHandsAndDecks(game);
            var survivingDraw = PutOnDeckTop(game, "TS_dq24_last_draw", 2, cost: 1);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            int winner = -1;
            game.PlayerManager.OnGameOver += seat => winner = seat;

            MakeWinable(game, areaUid, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.IsTrue(game.PlayerManager.IsGameOver, "P1 必须实际抓牌失败才判负");
            Assert.AreEqual(2, winner);
            Assert.AreEqual((true, false), game.PlayerManager.TerminalDrawFailures.GetValueOrDefault());
            Assert.AreEqual(CardZone.Hand, survivingDraw.CurrentZone, "P2 在同一批次成功抓取的牌应保留");
            Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.ForceChoice), "终局后不应下发巴黎的可选隐秘对抗");
            Assert.AreEqual(0, gateway.PendingCount);
            Assert.IsTrue(game.StackManager.IsEmpty);
        }

        // ==================== ⑧ DQ012 武陵源：强制隐秘对抗 + 分数门槛下降 ====================

        public void TestAreaWinTrigger_DQ012结构()
        {
            var data = LoadArea(Dq012Tres);
            Assert.AreEqual(2, data.EffectDataList.Count, "DQ012 有两条赢取触发：强制隐秘对抗 + 降门槛");

            var duel = FindEffect(data, "DQ012_A_WinTriggerForcedSecretDuel");
            Assert.IsNotNull(duel, "应有「赢取强制触发：进行一次隐秘对抗」");
            Assert.AreEqual(EffectTiming.AreaWinTrigger, duel.Timing, "时机＝赢取地区触发（步骤5）");
            Assert.IsTrue(duel.Forced, "卡文写的是**强制**触发 ⇒ 排序窗不可放弃");
            Assert.AreEqual(ActionVerb.SecretDuel, duel.Actions[0].Verb, "动作＝隐秘对抗");

            var lower = FindEffect(data, "DQ012_B_WinTriggerLowerThreshold");
            Assert.IsNotNull(lower, "应有「本局游戏中，你获胜所需的分数减少2」");
            Assert.AreEqual(EffectTiming.AreaWinTrigger, lower.Timing, "时机＝赢取地区触发（步骤5）");
            Assert.IsFalse(lower.Forced, "降门槛是普通赢取触发（可选发动）");
            Assert.AreEqual(ActionVerb.LowerVictoryThreshold, lower.Actions[0].Verb, "动作＝降低获胜所需分数");
            Assert.AreEqual("2", lower.Actions[0].Args[0], "减少 2 分");
        }

        /// <summary>真实赢取 + 发动：强制隐秘对抗实际发生（赢取者凭更高费用赢下 ⇒ 己方秘社 +【隐秘】），
        /// 且「获胜所需分数减少 2」对本局**只作用于赢取者**（对手仍是 8）。</summary>
        public void TestAreaWinTrigger_DQ012发动_强制隐秘对抗与分数门槛下降()
        {
            var view = new PushAllTriggerView();
            var game = NewGame(view: view);
            var data = LoadArea(Dq012Tres);
            string areaUid = PlantAreaAtSlot0(game, data, 1);

            // 完全控制隐秘对抗的输入：双方牌库各只留 1 张（费用 5 vs 1 ⇒ P1 必胜、无平手）
            ClearHandsAndDecks(game);
            PutOnDeckTop(game, "TS_duel_p1", 1, cost: 5);
            PutOnDeckTop(game, "TS_duel_p2", 2, cost: 1);

            int p1SecretBefore = SecretCount(game, 1);
            int p2SecretBefore = SecretCount(game, 2);
            int p1ThresholdBefore = game.PlayerManager.GetVictoryThreshold(1);
            int p2ThresholdBefore = game.PlayerManager.GetVictoryThreshold(2);

            MakeWinable(game, areaUid, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.AreEqual(p1SecretBefore + 1, SecretCount(game, 1),
                "强制隐秘对抗实际发生：赢取者（P1，费用 5 > 1）己方秘社 +1【隐秘】");
            Assert.AreEqual(p2SecretBefore, SecretCount(game, 2), "败方秘社不放标志");

            Assert.AreEqual(p1ThresholdBefore - 2, game.PlayerManager.GetVictoryThreshold(1),
                "赢取者「本局游戏中获胜所需分数减少 2」（8 ⇒ 6）");
            Assert.AreEqual(p2ThresholdBefore, game.PlayerManager.GetVictoryThreshold(2),
                "**只作用于赢取者**（对手仍是 8）");
            Assert.AreEqual(PlayerManager.VICTORY_SCORE_THRESHOLD - 2, game.PlayerManager.GetVictoryThreshold(1),
                "阈值基准来自 `VICTORY_SCORE_THRESHOLD`（不是写死 6）");
        }

        // ==================== ⑨ 非人类筛选：DQ003 京都 ====================
        /// <summary>`DeckSearchFilter` 的段前缀 `!` ＝对**该段**取反（卡文「所有非人类角色」）。
        /// 同时锁死"拼错字段仍 fail-closed"——取反**不得**把未知字段变成全匹配。</summary>
        public void TestDeckSearchFilter_取反段与非人类()
        {
            var game = NewGame();
            var tmplHuman = new PlayerCardData
            {
                UID = "TS_f_human", CardName = "人类探针", Cost = 1,
                CategoryFlag = CardCategory.Character, Defense = 1,
            };
            tmplHuman.SubCategories.Add("人类");
            tmplHuman._effectsInjected = true;
            var human = game.CardManager.CreateCardInstance(tmplHuman, 1);

            var tmplBeast = new PlayerCardData
            {
                UID = "TS_f_beast", CardName = "非人类探针", Cost = 1,
                CategoryFlag = CardCategory.Character, Defense = 1,
            };
            tmplBeast.SubCategories.Add("鸟");
            tmplBeast._effectsInjected = true;
            var beast = game.CardManager.CreateCardInstance(tmplBeast, 1);

            Assert.IsTrue(Script.Manager.DeckSearchFilter.Matches("子类别:人类", human), "前置：人类探针命中「子类别:人类」");
            Assert.IsFalse(Script.Manager.DeckSearchFilter.Matches("!子类别:人类", human), "取反 ⇒ 人类**不**命中「非人类」");
            Assert.IsTrue(Script.Manager.DeckSearchFilter.Matches("!子类别:人类", beast), "取反 ⇒ 非人类命中");
            Assert.IsFalse(Script.Manager.DeckSearchFilter.Matches("!字段拼错:人类", beast),
                "**内层无法解析时保持 fail-closed**（绝不能因取反变成全匹配）");
        }

        public void TestAreaWinTrigger_DQ003结构()
        {
            var data = LoadArea(Dq003Tres);
            var e = FindEffect(data, "DQ003_A_WinTriggerLatentNonHuman");
            Assert.IsNotNull(e, "DQ003 应有赢取触发效果（将所有非人类角色翻面为暗藏者）");
            Assert.AreEqual(EffectTiming.AreaWinTrigger, e.Timing, "时机＝赢取地区触发（步骤5）");
            Assert.AreEqual(TargetKind.Character, e.Target.Kind, "目标＝角色");
            Assert.AreEqual(MassMode.AllInArea, e.Target.MassMode, "群体模式＝区域内全部");
            Assert.IsTrue(e.Target.AllAreas, "跨全部地区（全场）");
            Assert.AreEqual("!子类别:人类", e.Target.Filter, "筛选＝非人类（段前缀 ! 取反）");
            Assert.AreEqual(ActionVerb.Latent, e.Actions[0].Verb, "动作＝翻面为暗藏者");
        }

        /// <summary>真实赢取 + 发动：只有**非人类**角色被翻面，人类角色不受影响。</summary>
        public void TestAreaWinTrigger_DQ003发动_只翻非人类角色()
        {
            var view = new PushAllTriggerView();
            var game = NewGame(view: view);
            var data = LoadArea(Dq003Tres);
            string areaUid = PlantAreaAtSlot0(game, data, 1);
            string area2 = AreaUid(game, 1);

            var human = ProbeCharacter(game, "TS_dq3_human", 1, area2, 2, new[] { "人类", "法师" });
            var beast = ProbeCharacter(game, "TS_dq3_beast", 2, area2, 2, new[] { "鸟", "魔宠" });

            MakeWinable(game, areaUid, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.IsTrue(beast.IsCovert, "非人类角色应被翻面为暗藏者");
            Assert.IsFalse(human.IsCovert, "人类角色**不**受「非人类」筛选影响");
        }

        // ==================== ⑩ 隐秘对抗的"牌库顶→手牌"必须立刻推快照 ====================

        /// <summary>
        /// 【UI 刷新·2026-11-01 用户实测】「隐秘对抗发起后卡组顶的牌置入手牌，UI 需要刷新一次」。
        ///
        /// 根因：`SecretDuelPrepare` 的步骤①把双方牌库顶各一张搬进手牌，但当时**没有任何刷新动作**。
        /// 而这条路径紧跟着就要向双方下发 `Kind.SelectHandCard`（选展示牌）——
        /// 客户端模型里那两张还"在牌库" ⇒ `ArenaOl.OpenOnlineSelectHandCardWindow` 的
        /// `CurrentZone != Hand` 判定失败 ⇒ 退到卡面网格、再退到通用面板，即用户看到的"遗留老窗口"。
        ///
        /// 修复口径：真正的刷新通道是**服务端快照**（`NotifyResolutionSettled` → `MatchHost.PushSnapshot`），
        /// 不是 `UiNotificationBus.NotifyVisualDirty()`（本工程已无订阅方）。
        /// 本用例用"结算收尾被触发了几次"作为快照的等价判据（`MatchHost` 就是订阅它推快照的）。
        /// </summary>
        public void TestAreaWinTrigger_隐秘对抗取牌库顶后立刻触发结算收尾()
        {
            var game = NewGame();
            int settled = 0;
            game.TurnManager.OnAsyncSettlementCompleted += () => settled++;

            // 直接跑"隐秘对抗"本体（与 DQ012/DQ024 的 `ActionVerb.SecretDuel` 同一实现）；
            // 测试里没有网关 ⇒ 走同步兜底路径，Task 同步完成，可在本方法内直接断言。
            _ = game.EffectEngine.PmStartSecretDuelAsync(1);

            Assert.IsTrue(settled >= 1,
                "牌库顶→手牌之后必须触发一次结算收尾（服务端据此推快照），否则客户端手牌 UI 与后续选牌窗全部滞后");
        }

        // ==================== ⑪「每位玩家」检索族：DQ001 / DQ021 / DQ027 / DQ028 ====================

        private const string Dq001Tres = "res://Cards/Data/AreaCards/DQ001_chenmodefeixu.tres";
        private const string Dq021Tres = "res://Cards/Data/AreaCards/DQ021_moerben.tres";
        private const string Dq027Tres = "res://Cards/Data/AreaCards/DQ027_shiluodeshenmiao.tres";
        private const string Dq028Tres = "res://Cards/Data/AreaCards/DQ028_zhangtan.tres";

        public void TestAreaWinTrigger_DQ001结构()
        {
            var data = LoadArea(Dq001Tres);
            var e = FindEffect(data, "DQ001_A_WinTriggerSearchToDeckTop");
            Assert.IsNotNull(e, "DQ001 应有赢取触发效果（每位玩家找一张放牌库顶）");
            Assert.AreEqual(EffectTiming.AreaWinTrigger, e.Timing, "时机＝赢取地区触发（步骤5）");
            Assert.AreEqual(ActionVerb.Search, e.Actions[0].Verb, "动作＝检索");
            Assert.AreEqual("", e.Actions[0].Args[0], "筛选为空＝任意牌");
            Assert.AreEqual("牌库顶", e.Actions[0].Args[1], "去向＝牌库顶");
            Assert.AreEqual("每位玩家", e.Actions[0].Args[4], "谁＝每位玩家（各自检索自己的牌库）");
        }

        /// <summary>
        /// 真实赢取 + 发动：**双方各自**检索自己的牌库一张，洗牌后放在**自己**的牌库顶。
        /// 顺带锁死 `牌库顶` 去向的顺序（先洗牌再放顶）——若顺序反了，放上去的牌会被洗走，断言必红。
        /// </summary>
        public void TestAreaWinTrigger_DQ001发动_每位玩家找一张放各自牌库顶()
        {
            var view = new PushAllTriggerView();
            var game = NewGame(view: view);
            var data = LoadArea(Dq001Tres);
            string areaUid = PlantAreaAtSlot0(game, data, 1);

            // 完全控制双方牌库：P1 两张（A 在上）、P2 一张，便于断言"放在牌库顶的是检索到的那张"
            ClearHandsAndDecks(game);
            var a = PutOnDeckTop(game, "TS_dq1_a", 1, cost: 1);
            var b = PutOnDeckTop(game, "TS_dq1_b", 1, cost: 1);   // 后放的在上，故牌库顶＝b
            var c = PutOnDeckTop(game, "TS_dq1_c", 2, cost: 1);

            MakeWinable(game, areaUid, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            // 取一张又放回牌库顶 ⇒ 牌库张数不变
            Assert.AreEqual(2, game.TurnManager.GetDeckOf(1).Count, "P1 牌库张数不变（找出后放回牌库顶）");
            Assert.AreEqual(1, game.TurnManager.GetDeckOf(2).Count, "P2 牌库张数不变");

            // 检索到的那张（确定性兜底＝牌库里第一张匹配）应位于**牌库顶**
            Assert.AreEqual(b.UID, game.TurnManager.GetDeckOf(1)[0].UID,
                "P1 找到的那张牌应被置于其牌库顶（先洗牌再放顶）");
            Assert.AreEqual(c.UID, game.TurnManager.GetDeckOf(2)[0].UID, "P2 找到的那张牌应被置于其牌库顶");
            Assert.IsTrue(game.TurnManager.GetDeckOf(1).Exists(x => x == a), "P1 牌库里的另一张不该被取走");
        }

        public void TestAreaWinTrigger_DQ027发动_每位玩家找一张放进各自手牌()
        {
            var view = new PushAllTriggerView();
            var game = NewGame(view: view);
            var data = LoadArea(Dq027Tres);
            string areaUid = PlantAreaAtSlot0(game, data, 1);

            ClearHandsAndDecks(game);
            PutOnDeckTop(game, "TS_dq27_p1", 1, cost: 1);
            PutOnDeckTop(game, "TS_dq27_p2", 2, cost: 1);

            int p1HandBefore = game.CardManager.GetHandCardsByOwner(1).Count;
            int p2HandBefore = game.CardManager.GetHandCardsByOwner(2).Count;

            MakeWinable(game, areaUid, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.AreEqual(p1HandBefore + 1, game.CardManager.GetHandCardsByOwner(1).Count, "P1 找到 1 张进手牌");
            Assert.AreEqual(p2HandBefore + 1, game.CardManager.GetHandCardsByOwner(2).Count, "P2 也找到 1 张进手牌（每位玩家）");
            Assert.AreEqual(0, game.TurnManager.GetDeckOf(1).Count, "P1 牌库该张已被取走");
            Assert.AreEqual(0, game.TurnManager.GetDeckOf(2).Count, "P2 牌库该张已被取走");
        }

        public void TestAreaWinTrigger_DQ021结构()
        {
            var data = LoadArea(Dq021Tres);
            var e = FindEffect(data, "DQ021_A_WinTriggerSearchSorcery");
            Assert.IsNotNull(e, "DQ021 应有赢取触发效果（每位玩家找一张事务牌）");
            Assert.AreEqual(ActionVerb.Search, e.Actions[0].Verb, "动作＝检索");
            Assert.AreEqual("类别:事务", e.Actions[0].Args[0], "筛选＝事务牌");
            Assert.AreEqual("手牌", e.Actions[0].Args[1], "去向＝手牌");
            Assert.AreEqual("展示", e.Actions[0].Args[2], "附加＝展示（公开展示后入手）");
            Assert.AreEqual("每位玩家", e.Actions[0].Args[4], "谁＝每位玩家");
        }

        public void TestAreaWinTrigger_DQ028结构()
        {
            var data = LoadArea(Dq028Tres);
            var e = FindEffect(data, "DQ028_A_WinTriggerSearchAttachment");
            Assert.IsNotNull(e, "DQ028 应有赢取触发效果（每位玩家找一张附属牌，展示后入手）");
            Assert.AreEqual(ActionVerb.Search, e.Actions[0].Verb, "动作＝检索");
            Assert.AreEqual("类别:附属", e.Actions[0].Args[0], "筛选＝附属牌");
            Assert.AreEqual("展示", e.Actions[0].Args[2], "附加＝展示");
            Assert.AreEqual("每位玩家", e.Actions[0].Args[4], "谁＝每位玩家");
        }

        /// <summary>筛选真的生效：牌库里同时有角色与事务，只能取走事务（证明 `Args[0]` 被消费）。</summary>
        public void TestAreaWinTrigger_DQ021发动_只取事务牌()
        {
            var view = new PushAllTriggerView();
            var game = NewGame(view: view);
            var data = LoadArea(Dq021Tres);
            string areaUid = PlantAreaAtSlot0(game, data, 1);

            ClearHandsAndDecks(game);
            // 先放角色、再放事务 ⇒ 牌库顶是事务；但断言不依赖顺序（筛选若不生效会取到角色）
            PutOnDeckTop(game, "TS_dq21_char", 1, cost: 1, cat: CardCategory.Character);
            var sorcery = PutOnDeckTop(game, "TS_dq21_sorc", 1, cost: 1, cat: CardCategory.Sorcery);
            PutOnDeckTop(game, "TS_dq21_sorc2", 2, cost: 1, cat: CardCategory.Sorcery);

            MakeWinable(game, areaUid, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.AreEqual(1, game.CardManager.GetHandCardsByOwner(1).Count, "P1 应取走 1 张");
            Assert.AreEqual(sorcery.UID, game.CardManager.GetHandCardsByOwner(1)[0].UID,
                "取走的必须是**事务牌**（筛选生效）");
            Assert.AreEqual(1, game.TurnManager.GetDeckOf(1).Count, "牌库里应只剩那张角色牌");
            Assert.AreEqual(CardCategory.Character,
                game.TurnManager.GetDeckOf(1)[0].PlayerTemplate.CategoryFlag, "角色牌没被取走");
        }
        // ==================== 批次2·2026-11-02：13 张地区卡 + 通用逐人决策动词 ====================

        /// <summary>「全部入堆叠」并且**替玩家选第一个合法目标**（DQ009 需要选地区）。</summary>
        private sealed class PickFirstTriggerView : Script.Interfaces.ITriggerView
        {
            public int Opened;
            public int TargetAsked;

            public void OpenTriggerOrderForPlayer(int ownerPlayerId, List<StackEffectInstance> triggers,
                Action<List<StackEffectInstance>> onEnterStack, Action onDone)
            {
                Opened++;
                onEnterStack?.Invoke(new List<StackEffectInstance>(triggers ?? new List<StackEffectInstance>()));
                onDone?.Invoke();
            }

            public void RequestTargetSelection(StackEffectInstance trigger, List<string> validTargetUids,
                Action<string> onPicked)
            {
                TargetAsked++;
                onPicked?.Invoke(validTargetUids != null && validTargetUids.Count > 0 ? validTargetUids[0] : null);
            }

            public void RemoveOrderEntries(List<StackEffectInstance> pushed) { }
        }

        /// <summary>
        /// 通用决策网关桩：覆盖本批次用到的全部请求种类。
        ///  · `ForceChoice` → 有 `__pick_yes` 就选它（＝"执行/置入"）；`Prediction` → 全部置顶（牌库不变）；
        ///  · `SelectHandCards` → 前 `HandPickCount` 张（＝"弃任意数量"的玩家输入）；
        ///  · `SelectEffectMode` → 选第 0 项；
        ///  · 其余选牌类（SelectTarget/SelectHandCard/SelectZoneCard/SelectDeckCard）→ `Choose` 或首个候选。
        /// </summary>
        private sealed class PickGateway : IInputGateway
        {
            public int HandPickCount = 2;
            public Func<ChoiceRequest, string> Choose;
            public readonly List<ChoiceRequest> Seen = new List<ChoiceRequest>();

            public System.Threading.Tasks.Task<ChoiceResult> RequestChoice(int playerId, ChoiceRequest req)
            {
                Seen.Add(req);
                var r = new ChoiceResult();
                switch (req.RequestKind)
                {
                    case ChoiceRequest.Kind.ForceChoice:
                        if (req.OptionUids != null && req.OptionUids.Contains("__pick_yes")) r.SelectedUid = "__pick_yes";
                        else if (req.OptionUids != null && req.OptionUids.Count > 0) r.SelectedUid = req.OptionUids[0];
                        break;
                    case ChoiceRequest.Kind.Prediction:
                        if (req.OptionUids != null) r.SelectedUids = new List<string>(req.OptionUids);
                        break;
                    case ChoiceRequest.Kind.SelectEffectMode:
                        r.SelectedIndices = new List<int> { 0 };
                        break;
                    case ChoiceRequest.Kind.SelectHandCards:
                        if (req.OptionUids != null)
                            for (int i = 0; i < req.OptionUids.Count && i < HandPickCount; i++)
                                r.SelectedUids.Add(req.OptionUids[i]);
                        r.Confirmed = true;
                        break;
                    default:
                        r.SelectedUid = Choose != null ? Choose(req)
                            : (req.OptionUids != null && req.OptionUids.Count > 0 ? req.OptionUids[0] : null);
                        break;
                }
                return System.Threading.Tasks.Task.FromResult(r);
            }
        }

        /// <summary>结构自检：13 张新卡的时机/动词/关键参数必须与卡文一一对应。</summary>
        public void TestAreaWinTrigger_批次2结构()
        {
            // DQ002 佛罗伦萨
            {
                var d = LoadArea("res://Cards/Data/AreaCards/DQ002_fuluolunsa.tres");
                var e = FindEffect(d, "DQ002_A_WinTriggerFreeUncover");
                Assert.IsNotNull(e, "DQ002 应有赢取触发");
                Assert.AreEqual(EffectTiming.AreaWinTrigger, e.Timing, "DQ002 时机");
                Assert.AreEqual(ActionVerb.EachPlayerPick, e.Actions[0].Verb, "DQ002 动作＝每位玩家挑牌");
                Assert.AreEqual("朝向:暗藏", e.Actions[0].Args[1], "DQ002 只认暗藏者");
                Assert.AreEqual("可以", e.Actions[0].Args[2], "DQ002 可选（卡文『可以』）");
                Assert.AreEqual("翻面", e.Actions[0].Args[3], "DQ002 处置＝翻面");
            }
            // DQ004 伦敦
            {
                var d = LoadArea("res://Cards/Data/AreaCards/DQ004_lundun.tres");
                var e = FindEffect(d, "DQ004_A_WinTriggerLatentAllAndShuffle");
                Assert.IsNotNull(e, "DQ004 应有赢取触发");
                Assert.IsTrue(e.Target.AllAreas, "DQ004 全场");
                Assert.IsTrue(e.Target.IncludeCovert, "DQ004 含已是暗藏者");
                Assert.IsTrue(e.Target.MassSequential, "DQ004 必须顺序执行（否则洗混会跑 N 次）");
                Assert.AreEqual(ActionVerb.Latent, e.Actions[0].Verb, "DQ004 ①翻面");
                Assert.IsTrue(e.Actions[0].MassInArea, "DQ004 ①对每张卡各执行");
                Assert.AreEqual(ActionVerb.ShuffleCovert, e.Actions[1].Verb, "DQ004 ②洗混");
                Assert.IsFalse(e.Actions[1].MassInArea, "DQ004 ②只执行一次");
            }
            // DQ006 纽约 / DQ023 巴塞罗那
            foreach (var (tres, eid, name) in new[]
                     {
                         ("res://Cards/Data/AreaCards/DQ006_niuyue.tres", "DQ006_A_WinTriggerDiscardAnyThenDraw", "DQ006"),
                         ("res://Cards/Data/AreaCards/DQ023_basailuona.tres", "DQ023_A_WinTriggerDiscardAnyThenDraw", "DQ023"),
                     })
            {
                var d = LoadArea(tres);
                var e = FindEffect(d, eid);
                Assert.IsNotNull(e, name + " 应有赢取触发");
                Assert.AreEqual(ActionVerb.Discard, e.Actions[0].Verb, name + " 动作＝弃牌");
                Assert.AreEqual("任意", e.Actions[0].Args[0], name + " 张数＝任意");
                Assert.AreEqual("每位玩家", e.Actions[0].Args[1], name + " 弃牌者＝每位玩家");
                Assert.AreEqual("抓等量", e.Actions[0].Args[3], name + " 弃后按实际数抓牌");
            }
            // DQ008 上海（选择一项）
            {
                var d = LoadArea("res://Cards/Data/AreaCards/DQ008_shanghai.tres");
                var e = FindEffect(d, "DQ008_A_WinTriggerChooseOne");
                Assert.IsNotNull(e, "DQ008 应有赢取触发");
                Assert.IsTrue(e.HasModes, "DQ008 必须声明模式分支（k16『选择一项』）");
                Assert.AreEqual(2, e.Modes.Count, "DQ008 两个模式");
                Assert.AreEqual(ActionVerb.Draw, e.Modes[0].Actions[0].Verb, "DQ008 模式①＝抓牌");
                Assert.AreEqual("2", e.Modes[0].Actions[0].Args[0], "DQ008 模式①抓 2");
                Assert.AreEqual(ActionVerb.Discard, e.Modes[1].Actions[0].Verb, "DQ008 模式②＝弃牌");
                Assert.AreEqual("2", e.Modes[1].Actions[0].Args[0], "DQ008 模式②弃 2");
            }
            // DQ009 死者之城
            {
                var d = LoadArea("res://Cards/Data/AreaCards/DQ009_sizhezhicheng.tres");
                var e = FindEffect(d, "DQ009_A_WinTriggerGraveyardToArea");
                Assert.IsNotNull(e, "DQ009 应有赢取触发");
                Assert.AreEqual(TargetKind.Area, e.Target.Kind, "DQ009 需要选一个地区");
                Assert.IsTrue(e.Target.NeedsSelection, "DQ009 地区由玩家选");
                Assert.AreEqual(ActionVerb.EachPlayerPick, e.Actions[0].Verb, "DQ009 动作＝每位玩家挑牌");
                Assert.AreEqual("墓地", e.Actions[0].Args[0], "DQ009 来源＝墓地");
                Assert.AreEqual("类别:角色", e.Actions[0].Args[1], "DQ009 只认角色牌");
                Assert.AreEqual("进场", e.Actions[0].Args[3], "DQ009 处置＝正面进场");
            }
            // DQ010 香港
            {
                var d = LoadArea("res://Cards/Data/AreaCards/DQ010_xianggang.tres");
                var e = FindEffect(d, "DQ010_A_WinTriggerOptionalSearchAttachment");
                Assert.IsNotNull(e, "DQ010 应有赢取触发");
                Assert.AreEqual(ActionVerb.Search, e.Actions[0].Verb, "DQ010 动作＝检索");
                Assert.AreEqual("类别:附属", e.Actions[0].Args[0], "DQ010 只找附属牌（卡类别 Attachment，不是子类别）");
                Assert.AreEqual("同时展示", e.Actions[0].Args[2], "DQ010 先各自私选再集中展示");
                Assert.AreEqual("每位玩家", e.Actions[0].Args[4], "DQ010 每位玩家各自检索");
                Assert.AreEqual("可以", e.Actions[0].Args[5], "DQ010 可选（卡文『可以』）");
            }
            // DQ011 拉斯维加斯
            {
                var d = LoadArea("res://Cards/Data/AreaCards/DQ011_lasiweijiasi.tres");
                var e = FindEffect(d, "DQ011_A_WinTriggerRevealTopEvenToAsset");
                Assert.IsNotNull(e, "DQ011 应有赢取触发");
                Assert.AreEqual(ActionVerb.EachPlayerRevealTop, e.Actions[0].Verb, "DQ011 动作＝每位玩家展示顶牌");
                Assert.AreEqual("偶数", e.Actions[0].Args[0], "DQ011 条件＝费用为偶数");
                Assert.AreEqual("资产区", e.Actions[0].Args[1], "DQ011 满足→资产区");
                Assert.AreEqual("洗回牌库", e.Actions[0].Args[2], "DQ011 不满足→洗回牌库");
            }
            // DQ017 劣地巴德兰兹
            {
                var d = LoadArea("res://Cards/Data/AreaCards/DQ017_liedibadelanzi.tres");
                var e = FindEffect(d, "DQ017_A_WinTriggerPredictThenDuel");
                Assert.IsNotNull(e, "DQ017 应有赢取触发");
                Assert.AreEqual(ActionVerb.Predict, e.Actions[0].Verb, "DQ017 ①预测");
                Assert.AreEqual("5", e.Actions[0].Args[0], "DQ017 预测 5");
                Assert.AreEqual("每位玩家", e.Actions[0].Args[1], "DQ017 每位玩家");
                Assert.AreEqual(ActionVerb.SecretDuel, e.Actions[1].Verb, "DQ017 ②隐秘对抗");
                Assert.IsTrue(e.Actions[1].Optional, "DQ017 ②是动作级可选（『你可以』）");
            }
            // DQ019 梦之回廊
            {
                var d = LoadArea("res://Cards/Data/AreaCards/DQ019_mengzhihuilang.tres");
                var e = FindEffect(d, "DQ019_A_WinTriggerClearCouncilMarks");
                Assert.IsNotNull(e, "DQ019 应有赢取触发");
                Assert.AreEqual(2, e.Actions.Count, "DQ019 两条动作（隐秘 + 暴露）");
                Assert.AreEqual("隐秘", e.Actions[0].Args[0], "DQ019 先清【隐秘】");
                Assert.AreEqual("暴露", e.Actions[1].Args[0], "DQ019 再清【暴露】");
                Assert.AreEqual("所有秘社", e.Actions[0].Args[2], "DQ019 双方秘社");
                Assert.AreEqual("全部", e.Actions[0].Args[1], "DQ019 全部移除");
            }
            // DQ020 洛杉矶
            {
                var d = LoadArea("res://Cards/Data/AreaCards/DQ020_luoshanji.tres");
                var e = FindEffect(d, "DQ020_A_WinTriggerPredictByIcons");
                Assert.IsNotNull(e, "DQ020 应有赢取触发");
                Assert.AreEqual(ActionVerb.Predict, e.Actions[0].Verb, "DQ020 预测");
                Assert.AreEqual("图标:黑眼,白眼", e.Actions[0].Args[0], "DQ020 X 由图标数决定");
                Assert.AreEqual("每位玩家", e.Actions[0].Args[1], "DQ020 每位玩家");
                Assert.AreEqual("2", e.Actions[0].Args[2], "DQ020 +2");
            }
            // DQ022 集体潜意识之海
            {
                var d = LoadArea("res://Cards/Data/AreaCards/DQ022_jitiqianyishizhihai.tres");
                var e = FindEffect(d, "DQ022_A_WinTriggerBounceOtherAreas");
                Assert.IsNotNull(e, "DQ022 应有赢取触发");
                Assert.IsTrue(e.Target.AllAreas, "DQ022 全场");
                Assert.AreEqual(TargetKind.Character, e.Target.Kind, "DQ022 只回手角色");
                Assert.AreEqual(ActionVerb.Bounce, e.Actions[0].Verb, "DQ022 动作＝回手");
            }
            // DQ025 日月潭
            {
                var d = LoadArea("res://Cards/Data/AreaCards/DQ025_riyuetan.tres");
                var e = FindEffect(d, "DQ025_A_WinTriggerEachPlayerBounceOne");
                Assert.IsNotNull(e, "DQ025 应有赢取触发");
                Assert.AreEqual(ActionVerb.EachPlayerPick, e.Actions[0].Verb, "DQ025 动作＝每位玩家挑牌");
                Assert.AreEqual("必须", e.Actions[0].Args[2], "DQ025 强制（卡文没有『可以』）");
                Assert.AreEqual("回手", e.Actions[0].Args[3], "DQ025 处置＝回手");
                Assert.AreEqual("其他地区", e.Actions[0].Args[4], "DQ025 排除本地区");
            }
        }

        /// <summary>DQ025：每位玩家各选一个自己的角色回手（先手优先、逐位落地）。</summary>
        public void TestAreaWinTrigger_DQ025每位玩家各回手一张()
        {
            var view = new PushAllTriggerView();
            var gw = new PickGateway();
            var game = NewGame(view: view);
            game.EffectEngine.InputGateway = gw;

            var data = LoadArea("res://Cards/Data/AreaCards/DQ025_riyuetan.tres");
            string areaUid = PlantAreaAtSlot0(game, data, 1);
            string area2 = AreaUid(game, 1);
            var p1a = ProbeCharacter(game, "d25_p1a", 1, area2);
            var p1b = ProbeCharacter(game, "d25_p1b", 1, area2);
            var p2a = ProbeCharacter(game, "d25_p2a", 2, area2);

            int p1Hand0 = game.CardManager.GetHandCardsByOwner(1).Count;
            int p2Hand0 = game.CardManager.GetHandCardsByOwner(2).Count;

            MakeWinable(game, areaUid, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.AreEqual(p1Hand0 + 1, game.CardManager.GetHandCardsByOwner(1).Count, "P1 恰好 1 张回手（每人只选一个）");
            Assert.AreEqual(p2Hand0 + 1, game.CardManager.GetHandCardsByOwner(2).Count, "P2 恰好 1 张回手");
            Assert.IsTrue(p1a.CurrentZone == CardZone.Hand || p1b.CurrentZone == CardZone.Hand, "P1 的两张之一回手");
            Assert.AreEqual(CardZone.Hand, p2a.CurrentZone, "P2 的角色回手");

            var picks = gw.Seen.FindAll(r => r.RequestKind == ChoiceRequest.Kind.SelectTarget);
            Assert.AreEqual(2, picks.Count, "两位玩家各收到一次选目标请求");
            Assert.AreEqual(1, picks[0].PlayerId, "先手（P1）先选");
            Assert.AreEqual(2, picks[1].PlayerId, "后手（P2）后选");
        }

        /// <summary>
        /// 【DQ025 回归·2026-11-04】修复前 <c>EachPlayerPick</c> 的筛选段为空（全匹配）⇒ 暗藏者也会被选入"回手"候选；
        /// 修复：筛选段改为 <c>!朝向:暗藏</c> ⇒ 暗藏者不在候选内。本测试构造"同玩家在同区既有暗藏者又有正面角色"的局面，
        /// 断言暗藏者被排除（不在候选、不回手），正面角色被选中回手。
        /// </summary>
        public void TestAreaWinTrigger_DQ025暗藏者排除出回手候选()
        {
            var view = new PushAllTriggerView();
            var gw = new PickGateway();
            var game = NewGame(view: view);
            game.EffectEngine.InputGateway = gw;

            var data = LoadArea("res://Cards/Data/AreaCards/DQ025_riyuetan.tres");
            string areaUid = PlantAreaAtSlot0(game, data, 1);
            string area2 = AreaUid(game, 1);

            // P1 在"其他地区"(area2) 同时有一张暗藏者 + 一张正面角色；P2 一张正面角色
            var p1cov = ProbeCharacter(game, "d25_cov", 1, area2);
            p1cov.SetCovert(true);
            var p1face = ProbeCharacter(game, "d25_face", 1, area2);
            var p2a = ProbeCharacter(game, "d25_p2", 2, area2);

            int p1Hand0 = game.CardManager.GetHandCardsByOwner(1).Count;

            MakeWinable(game, areaUid, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            // P1 的选目标请求：候选必须含正面角色、不含暗藏者
            var p1Pick = gw.Seen.Find(r => r.RequestKind == ChoiceRequest.Kind.SelectTarget && r.PlayerId == 1);
            Assert.IsNotNull(p1Pick, "P1 应收到一次选目标（回手）请求");
            Assert.IsTrue(p1Pick.OptionUids.Contains(p1face.UID), "P1 的正面角色在候选内");
            Assert.IsFalse(p1Pick.OptionUids.Contains(p1cov.UID), "P1 的暗藏者不在候选内（!朝向:暗藏 已排除）");

            // 落地结果：正面角色回手，暗藏者仍留在场上
            Assert.AreEqual(CardZone.Hand, p1face.CurrentZone, "P1 的正面角色被回手");
            Assert.AreEqual(CardZone.AreaZone, p1cov.CurrentZone, "P1 的暗藏者未被回手（仍在争夺区）");
            Assert.AreEqual(p1Hand0 + 1, game.CardManager.GetHandCardsByOwner(1).Count, "P1 恰好回手 1 张（暗藏者不计入）");
        }

        public void TestAreaWinTrigger_DQ025其他地区附属仅正面角色回手()
        {
            var game = NewGame(view: new PushAllTriggerView());
            var gateway = new PickGateway();
            game.EffectEngine.InputGateway = gateway;
            string area = PlantAreaAtSlot0(game, LoadArea("res://Cards/Data/AreaCards/DQ025_riyuetan.tres"), 1);
            string other = AreaUid(game, 1);
            var resident = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ072"), 1);
            game.ZoneManager.AttachAndRegister(resident, null, other);
            var attachment = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("LC010"), 1);
            game.ZoneManager.AttachAndRegister(attachment, null, other);
            MakeWinable(game, area, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);
            var pick = gateway.Seen.Find(r => r.RequestKind == ChoiceRequest.Kind.SelectTarget && r.PlayerId == 1);
            Assert.IsNotNull(pick);
            Assert.IsTrue(pick.OptionUids.Contains(resident.UID));
            Assert.IsFalse(pick.OptionUids.Contains(attachment.UID));
            Assert.AreEqual(CardZone.Hand, resident.CurrentZone);
            Assert.AreEqual(CardZone.AttachedZone, attachment.CurrentZone);
        }

        public void TestAreaWinTrigger_DQ002潜伏在附属区的角色也能翻面()
        {
            var game = NewGame(view: new PushAllTriggerView());
            var gateway = new PickGateway();
            game.EffectEngine.InputGateway = gateway;
            string area = PlantAreaAtSlot0(game, LoadArea("res://Cards/Data/AreaCards/DQ002_fuluolunsa.tres"), 1);
            string other = AreaUid(game, 1);
            var resident = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ072"), 1);
            game.ZoneManager.AttachAndRegister(resident, null, other);
            resident.SetCovert(true);
            Assert.AreEqual(CardZone.AttachedZone, resident.CurrentZone);
            MakeWinable(game, area, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);
            Assert.IsTrue(gateway.Seen.Exists(r => r.RequestKind == ChoiceRequest.Kind.SelectTarget
                && r.PlayerId == 1 && r.OptionUids.Contains(resident.UID)));
            Assert.IsFalse(resident.IsCovert);
            Assert.AreEqual(CardZone.AttachedZone, resident.CurrentZone);
            Assert.AreEqual(other, resident.ZoneDetailId);
        }

        /// <summary>DQ002：可选——玩家答"执行"后，自己的暗藏者翻面（不支付费用）。</summary>
        public void TestAreaWinTrigger_DQ002可选翻面暗藏者()
        {
            var view = new PushAllTriggerView();
            var gw = new PickGateway();
            var game = NewGame(view: view);
            game.EffectEngine.InputGateway = gw;

            var data = LoadArea("res://Cards/Data/AreaCards/DQ002_fuluolunsa.tres");
            string areaUid = PlantAreaAtSlot0(game, data, 1);
            string area2 = AreaUid(game, 1);
            var p1c = ProbeCharacter(game, "d2_p1", 1, area2);
            p1c.SetCovert(true);
            var p2c = ProbeCharacter(game, "d2_p2", 2, area2);
            p2c.SetCovert(true);
            var p1f = ProbeCharacter(game, "d2_p1_face", 1, area2);   // 正面角色不该被选中

            MakeWinable(game, areaUid, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.IsFalse(p1c.IsCovert, "P1 的暗藏者被翻面");
            Assert.IsFalse(p2c.IsCovert, "P2 的暗藏者被翻面");
            Assert.IsFalse(p1f.IsCovert, "正面角色本来就不是暗藏者");
            Assert.IsTrue(gw.Seen.Exists(r => r.RequestKind == ChoiceRequest.Kind.ForceChoice),
                "可选项必须先问『是否执行』");
        }

        /// <summary>DQ006：每位玩家弃任意数量手牌，然后按**实际弃牌数**抓牌。</summary>
        public void TestAreaWinTrigger_DQ006弃任意数量再抓等量()
        {
            var view = new PushAllTriggerView();
            var gw = new PickGateway { HandPickCount = 2 };
            var game = NewGame(view: view);
            game.EffectEngine.InputGateway = gw;

            var data = LoadArea("res://Cards/Data/AreaCards/DQ006_niuyue.tres");
            string areaUid = PlantAreaAtSlot0(game, data, 1);
            ClearHandsAndDecks(game);
            for (int i = 0; i < 4; i++) PutOnDeckTop(game, $"d6_p1_{i}", 1, cost: 1, cat: CardCategory.Sorcery);
            for (int i = 0; i < 4; i++) PutOnDeckTop(game, $"d6_p2_{i}", 2, cost: 1, cat: CardCategory.Sorcery);
            // 两人各发 2 张手牌（从牌库顶），牌库各余 2 张 —— 弃 2 后正好够抓 2
            game.CardManager.MoveCardToHand(game.TurnManager.GetDeckOf(1)[0]);
            game.CardManager.MoveCardToHand(game.TurnManager.GetDeckOf(1)[0]);
            game.CardManager.MoveCardToHand(game.TurnManager.GetDeckOf(2)[0]);
            game.CardManager.MoveCardToHand(game.TurnManager.GetDeckOf(2)[0]);

            int p1Deck0 = game.TurnManager.GetDeckOf(1).Count;
            int p2Deck0 = game.TurnManager.GetDeckOf(2).Count;
            int p1Grave0 = game.CardManager.GetGraveyardCardsByOwner(1).Count;
            int p2Grave0 = game.CardManager.GetGraveyardCardsByOwner(2).Count;

            MakeWinable(game, areaUid, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.AreEqual(p1Grave0 + 2, game.CardManager.GetGraveyardCardsByOwner(1).Count, "P1 弃 2 张");
            Assert.AreEqual(p2Grave0 + 2, game.CardManager.GetGraveyardCardsByOwner(2).Count, "P2 弃 2 张");
            Assert.AreEqual(p1Deck0 - 2, game.TurnManager.GetDeckOf(1).Count, "P1 抓 2 张（弃几张抓几张）");
            Assert.AreEqual(p2Deck0 - 2, game.TurnManager.GetDeckOf(2).Count, "P2 抓 2 张（弃几张抓几张）");

            // 【2026-11-03·用户报障】"弃任意数量"的请求形状必须让客户端走 **CAT1（场上手牌高亮 + 提示窗）**，
            // 而不是退回通用决策面板的勾选框列表 / 或误走"手牌上限弃牌"专用窗：
            //  · 用途 ≠ 手牌上限弃牌（否则标题会写"手牌上限"、还会触发弃牌乐观回显）；
            //  · `NumberMin == 0`（一张都不弃合法，用户口径）；
            //  · `NumberMax` ＝ 当前手牌数。
            var discardAsks = gw.Seen.FindAll(r => r.RequestKind == ChoiceRequest.Kind.SelectHandCards);
            Assert.AreEqual(2, discardAsks.Count, "两位玩家各被问一次『弃任意数量』");
            foreach (var r in discardAsks)
            {
                Assert.AreEqual(ChoiceRequest.HandCardsPurposes.Unspecified, r.HandCardsPurpose,
                    "『弃任意数量』不是手牌上限弃牌（用途必须 Unspecified ⇒ 走通用 CAT1 窗）");
                Assert.AreEqual(0, r.NumberMin, "0 张必须合法（弃 0 抓 0）");
                Assert.AreEqual(2, r.NumberMax, "上限＝该玩家当前手牌数");
                Assert.IsFalse(r.ForceChoice, "可以一张都不弃 ⇒ 非强制（客户端给取消入口）");
            }
        }

        /// <summary>DQ019：清空**双方**秘社上的【隐秘】【暴露】。</summary>
        public void TestAreaWinTrigger_DQ019清空双方秘社标志()
        {
            var view = new PushAllTriggerView();
            var game = NewGame(view: view);

            var data = LoadArea("res://Cards/Data/AreaCards/DQ019_mengzhihuilang.tres");
            string areaUid = PlantAreaAtSlot0(game, data, 1);

            int p1Secret = CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 2);
            int p2Secret = CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Secret, 1);
            Assert.IsTrue(p1Secret > 0 && p2Secret > 0, "先放上【隐秘】才有可移除的（前置条件）");

            MakeWinable(game, areaUid, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret), "P1 的【隐秘】被清空");
            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Secret), "P2 的【隐秘】被清空");
            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed), "P1 的【暴露】为 0");
            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Exposed), "P2 的【暴露】为 0");
        }

        /// <summary>DQ011：印刷费用偶数 ⇒ 可置于资产区；奇数 ⇒ 洗回牌库。</summary>
        public void TestAreaWinTrigger_DQ011偶数顶牌进资产区()
        {
            var view = new PushAllTriggerView();
            var gw = new PickGateway();   // ForceChoice 自动选 "__pick_yes"（置入）
            var game = NewGame(view: view);
            game.EffectEngine.InputGateway = gw;

            var data = LoadArea("res://Cards/Data/AreaCards/DQ011_lasiweijiasi.tres");
            string areaUid = PlantAreaAtSlot0(game, data, 1);

            ClearHandsAndDecks(game);
            var evenCard = PutOnDeckTop(game, "d11_even", 1, cost: 2, cat: CardCategory.Sorcery);
            var oddCard = PutOnDeckTop(game, "d11_odd", 2, cost: 3, cat: CardCategory.Sorcery);

            MakeWinable(game, areaUid, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.AreEqual(CardZone.AssetZone, evenCard.CurrentZone, "偶数费用牌 → 资产区（成为资产）");
            Assert.AreEqual(1, game.ZoneManager.GetZoneCards(CardZone.AssetZone, 1).Count, "P1 资产区应有 1 张");
            Assert.AreEqual(CardZone.Deck, oddCard.CurrentZone, "奇数费用牌 → 洗回牌库");
            Assert.IsTrue(game.TurnManager.GetDeckOf(2).Contains(oddCard), "奇数牌仍在 P2 牌库中");

            // 【2026-11-03·用户报障 DQ011】"展示"必须能被**双方看到**：
            // `UiNotificationBus.CardRevealed` 是进程内事件，联机服务端没有战场 UI 订阅 ⇒ 客户端只能从
            // 快照的 `RevealLog` 拿到。这里锁定"服务端确实登记了公开事件、且按玩家过滤时不被隐藏"。
            var snap = game.BuildSnapshot();
            Assert.AreEqual(2, snap.RevealLog.Count, "两位玩家各展示一次 ⇒ 两条公开事件");
            Assert.AreEqual(1, snap.RevealLog[0].PlayerId, "第一条来自先被问的玩家1");
            Assert.AreEqual(evenCard.UID, snap.RevealLog[0].Card?.Uid, "第一条记录的就是 P1 的牌库顶牌");
            Assert.AreEqual(2, snap.RevealLog[1].PlayerId, "第二条来自玩家2");
            Assert.AreEqual(oddCard.UID, snap.RevealLog[1].Card?.Uid, "第二条记录的就是 P2 的牌库顶牌");
            Assert.IsTrue(snap.RevealLog[0].Seq < snap.RevealLog[1].Seq, "序号单调递增（客户端据此做增量水位）");
            Assert.AreEqual("牌库顶", snap.RevealLog[0].Note, "注明来源＝牌库顶");

            var viewForP2 = Script.Net.SnapshotFilter.ForPlayer(snap, 2);
            Assert.AreEqual(2, viewForP2.RevealLog.Count,
                "公开展示是公开信息：对手也要能收到（过滤时不得丢失）");
        }

        [Scenario("SCN-DQ020-ATTACHED-CHARACTER-CURRENT-EYES")]
        public void TestDQ020_预测按双方正面角色眼数加二含道祖神排除暗藏和纯附属()
        {
            var gw = new PickGateway();
            var game = NewGame(view: new PushAllTriggerView());
            game.EffectEngine.InputGateway = gw;
            var won = PlantAreaAtSlot0(game, LoadArea("res://Cards/Data/AreaCards/DQ020_luoshanji.tres"), 1);
            var area = AreaUid(game, 1);
            game.AreaManager.AddPowerMark(area, 1, 1);
            var god = game.CardManager.CreateCardInstance(JzWmFixture.Load("JZ", "JZ073_daozushen"), 1);
            game.ZoneManager.AttachAndRegister(god, null, area);
            game.CardManager.AddCounter(god, "白眼", 1);
            var plain = game.CardManager.CreateCardInstance(JzWmFixture.Load("XG", "XG028_weijinpinlinshishourongsuo"), 1);
            game.ZoneManager.AttachAndRegister(plain, null, area);
            game.CardManager.AddCounter(plain, "黑眼", 1);
            var hidden = ProbeCharacter(game, "d20_hidden", 2, area);
            hidden.SetCovert(true);
            game.CardManager.AddCounter(hidden, "黑眼", 1);

            MakeWinable(game, won, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);
            var predictions = gw.Seen.FindAll(req => req.RequestKind == ChoiceRequest.Kind.Prediction);
            Assert.AreEqual(2, predictions.Count);
            Assert.AreEqual(4, predictions.Find(req => req.PlayerId == 1)?.Amount, "黑眼、白眼各一，加二");
            Assert.AreEqual(2, predictions.Find(req => req.PlayerId == 2)?.Amount, "暗藏者不贡献图标");
        }

        [Scenario("SCN-DQ004-MIXED-ZONES-SHUFFLE")]
        public void TestDQ004_地区附属潜伏后与同区同方暗藏者洗混()
        {
            var game = NewGame(view: new PushAllTriggerView());
            var won = PlantAreaAtSlot0(game, LoadArea("res://Cards/Data/AreaCards/DQ004_lundun.tres"), 1);
            var area = AreaUid(game, 1);
            var old = ProbeCharacter(game, "dq004_hidden", 1, area);
            old.SetCovert(true);
            int oldVersion = old.VersionId;
            var foe = ProbeCharacter(game, "dq004_foe", 2, area);
            var child = game.CardManager.CreateCardInstance(JzWmFixture.Load("JZ", "JZ072_daoheshenshetongzi"), 1);
            game.ZoneManager.AttachAndRegister(child, null, area);
            int childVersion = child.VersionId;
            game.EffectEngine.CovertShuffleRng = new WmFeedbackD5Tests.FixedShuffleRng();
            MakeWinable(game, won, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);
            Assert.IsTrue(child.IsCovert && old.IsCovert && foe.IsCovert);
            Assert.AreEqual(childVersion + 1, child.VersionId, "只在潜伏时更新版本");
            Assert.AreEqual(oldVersion, old.VersionId);
            Assert.AreEqual(CardZone.AttachedZone, child.CurrentZone);
            Assert.IsTrue(child.IsAttached && child.AttachedTo == null && child.ZoneDetailId == area);
            Assert.AreEqual(CardZone.AreaZone, old.CurrentZone);
            var snap = game.BuildSnapshot();
            Assert.AreEqual(1, snap.CovertShuffles.Count);
            Assert.AreEqual(2, snap.CovertShuffles[0].Count);
            Assert.AreEqual(1, snap.CovertShuffles[0].ControllerId);
            Assert.IsTrue(snap.Zones.FindIndex(r => r.Uid == child.UID) < snap.Zones.FindIndex(r => r.Uid == old.UID));
        }

        /// <summary>DQ004：所有角色翻面为暗藏者，且洗混不丢牌。</summary>
        public void TestAreaWinTrigger_DQ004全部翻面并洗混()
        {
            var view = new PushAllTriggerView();
            var game = NewGame(view: view);

            var data = LoadArea("res://Cards/Data/AreaCards/DQ004_lundun.tres");
            string areaUid = PlantAreaAtSlot0(game, data, 1);
            string area2 = AreaUid(game, 1);
            var a = ProbeCharacter(game, "d4_a", 1, area2);
            var b = ProbeCharacter(game, "d4_b", 1, area2);
            var c = ProbeCharacter(game, "d4_c", 2, area2);
            b.SetCovert(true);   // 已经是暗藏者：翻面无操作，但必须仍在场

            MakeWinable(game, areaUid, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.IsTrue(a.IsCovert, "正面角色被翻面");
            Assert.IsTrue(b.IsCovert, "已是暗藏者保持暗藏");
            Assert.IsTrue(c.IsCovert, "对手角色同样被翻面");
            int inArea = game.ZoneManager.GetZoneCards(CardZone.AreaZone, 0, area2).Count;
            Assert.AreEqual(3, inArea, "洗混不改变数量、不丢牌");
        }

        /// <summary>
        /// 【2026-11-09·用户口径】DQ004「洗混」必须是**严格均匀**的随机排列：
        /// n 张暗藏者有 n! 种相对次序，每一种出现的概率完全相同（1/n!），**原序也在其中**。
        ///
        /// 为什么要专门钉这条：2026-11-03 为了让玩家"看得出变化"，实现曾**排除**原序
        /// （8 次重试 + 循环左移兜底）。那会让分布失去均匀性，而且是对局中可被利用的信息 ——
        /// n=2 时交换被抬到 100%、原序压到 0（对手能确定"洗过之后两张必定互换"）；
        /// n≥3 时兜底排列（左移一格）的概率也略高于其余排列。现按用户要求恢复纯 Fisher-Yates。
        ///
        /// 同时保留原有用例的第二重目的：验证"逻辑层次序 ⇒ 快照次序"的因果关系。
        /// 地区卡显示顺序**唯一来源**就是快照里的区域桶顺序（`ToSnapshot` 按 `_area` 逐条导出 →
        /// 客户端 `ApplySnapshot` 按序 Add → `ArenaOl.RebuildAreaZoneCards` 按 index 平铺），
        /// 因此 **不需要也不应该在 UI 侧再打乱一次**（那样会被下一份快照全量重建冲掉）。
        /// </summary>
        public void TestDQ004洗混为严格均匀排列且快照保序()
        {
            var game = NewGame(areas: 3);
            var zm = game.ZoneManager;
            string area = AreaUid(game, 1);
            var a = ProbeCharacter(game, "shf_a", 1, area);
            var b = ProbeCharacter(game, "shf_b", 1, area);
            var c = ProbeCharacter(game, "shf_c", 1, area);   // 非暗藏者：不参与洗混
            a.SetCovert(true); b.SetCovert(true);

            var duo = new List<string> { a.UID, b.UID };
            string Order2() => string.Join(",", zm.GetZoneCards(CardZone.AreaZone, 0, area)
                .FindAll(x => x != null && duo.Contains(x.UID)).ConvertAll(x => x.UID));

            // ---- ① 2 张暗藏者：n!=2 种排列（原序 / 交换），概率各必须为 1/2 ----
            // 用**单个**随机源连续洗 (而不是每次 new 一个固定种子的实例)：即使测试宿主开着
            // `--seeds=` 全局改写种子，序列依然是均匀的，本统计断言照样成立。
            var rng = new Script.Game.SeededRandomSource(20261109);
            const int trials2 = 6000;
            int same = 0;
            int cIndex0 = zm.GetZoneCards(CardZone.AreaZone, 0, area).FindIndex(x => x?.UID == c.UID);
            Assert.IsTrue(cIndex0 >= 0, "前置：非暗藏者 c 应在该地区");
            for (int t = 0; t < trials2; t++)
            {
                string before = Order2();
                Assert.AreEqual(2, zm.ShuffleCovertInArea(area, 1, rng, log: false),
                    "只有同地区同玩家的暗藏者参与洗混（非暗藏者 c 不计入）");
                if (Order2() == before) same++;
            }
            // 二项分布：期望 3000，σ=√(6000×0.5×0.5)≈38.7 ⇒ 容差 250 ≈ 6.5σ（假红概率 <1e-9）
            Assert.IsTrue(Math.Abs(same - trials2 / 2) <= 250,
                $"2 张暗藏者洗混 {trials2} 次，'洗出原序'应约 {trials2 / 2} 次（等概率 1/2），实测 {same} 次 —— "
                + "偏小说明实现仍在排除原序（分布不均），偏大说明随机源有问题");
            Assert.AreEqual(cIndex0, zm.GetZoneCards(CardZone.AreaZone, 0, area).FindIndex(x => x?.UID == c.UID),
                "非暗藏者不参与洗混，它在地区桶里的位置不得被动过");
            Assert.AreEqual(0, zm.ShuffleCovertInArea(area, 2, new Script.Game.SeededRandomSource(7), log: false),
                "该地区没有玩家2的暗藏者 ⇒ 无可洗混，返回 0");

            // ---- ② 3 张暗藏者：n!=6 种相对次序，概率各必须为 1/6（**原序必须也可能出现**） ----
            var d = ProbeCharacter(game, "shf_d", 1, area);
            d.SetCovert(true);
            var trio = new List<string> { a.UID, b.UID, d.UID };
            List<string> Order3() => zm.GetZoneCards(CardZone.AreaZone, 0, area)
                .FindAll(x => x != null && trio.Contains(x.UID)).ConvertAll(x => x.UID);

            const int trials3 = 6000;
            var buckets = new int[6];
            for (int t = 0; t < trials3; t++)
            {
                var before = Order3();
                Assert.AreEqual(3, zm.ShuffleCovertInArea(area, 1, rng, log: false), "三张暗藏者全部参与洗混");
                var after = Order3();
                Assert.AreEqual(3, after.Count, "洗混不改变参与张数");
                buckets[LehmerRank(before, after)]++;
            }
            // 期望各 1000，σ=√(6000×(1/6)×(5/6))≈28.9 ⇒ 容差 200 ≈ 6.9σ
            for (int r = 0; r < 6; r++)
                Assert.IsTrue(Math.Abs(buckets[r] - trials3 / 6) <= 200,
                    $"3 张暗藏者的第 {r} 种相对次序出现 {buckets[r]} 次，应约 {trials3 / 6} 次（等概率 1/6）—— "
                    + "偏差过大说明洗混分布不均");
            Assert.IsTrue(buckets[0] > 0,
                "原序必须**可能出现**：等概率口径下原序概率 = 1/6，不是 0"
                + "（若实现又在排除原序，这里会是 0 ⇒ 直接抓住回归）");

            // ---- ③ 洗混后的次序 ⇒ 快照次序必须逐位一致（UI 顺序的唯一来源） ----
            var trioAll = new List<string> { a.UID, b.UID, c.UID, d.UID };
            var live = zm.GetZoneCards(CardZone.AreaZone, 0, area)
                .FindAll(x => x != null && trioAll.Contains(x.UID)).ConvertAll(x => x.UID);
            var refs = zm.ToSnapshot();
            var snapOrder = refs.FindAll(r => r != null && trioAll.Contains(r.Uid)).ConvertAll(r => r.Uid);
            Assert.AreEqual(string.Join(",", live), string.Join(",", snapOrder),
                "快照导出顺序必须与地区桶顺序逐位一致（客户端据此平铺，无需 UI 侧再打乱）");
        }

        /// <summary>把"洗混后的相对次序"编码成 0..n!-1（相对 `before` 的索引序列的 Lehmer 码）。</summary>
        private static int LehmerRank(List<string> before, List<string> after)
        {
            int n = after.Count;
            var idx = new List<int>(n);
            foreach (var u in after) idx.Add(before.IndexOf(u));
            int rank = 0;
            int fact = 1;                    // (n-1-i)!，从最低位往上累乘
            for (int i = n - 1; i >= 0; i--)
            {
                int smaller = 0;
                for (int j = i + 1; j < n; j++) if (idx[j] < idx[i]) smaller++;
                rank += smaller * fact;
                fact *= (n - i);
            }
            return rank;
        }

        /// <summary>
        /// 【2026-11-03·用户报障】DQ004 的「所有地区」必须取**实时**地区列表。
        /// 旧实现读 `TurnManager.GetOtherCombatAreaUids("")`（`_combatAreaUids`＝**开局快照**）：
        /// 一旦某地区被赢取（流程步骤4「换新地区」），快照里的 UID 与场上就对不上，
        /// 新地区内的暗藏者**永远洗不到**（用户实测"DQ004 赢取触发发动后卡在地区内没有洗混"）。
        /// 本测试在"槽位0 已被替换成新地区卡实例"的场上，验证**所有当前地区**的暗藏者都被洗到。
        /// </summary>
        public void TestDQ004洗混覆盖实时地区列表而非开局快照()
        {
            var game = NewGame(areas: 3);
            var zm = game.ZoneManager;
            // 替换槽位 0 的地区实例（模拟"换新地区"后 `_combatAreaUids` 已失效）
            var data = LoadArea("res://Cards/Data/AreaCards/DQ004_lundun.tres");

            // 【负向可测性】`_combatAreaUids` 是**开局快照**：生产环境里槽位被赢取后换成新地区实例（新 UID），
            // 这份快照就永远指向旧 UID。测试场上 `_combatAreaUids` 默认是空列表（`GetOtherCombatAreaUids`
            // 会退化成读 ZoneManager 的实时 UID），**旧实现也能过** ⇒ 必须把快照显式还原成"换新地区之前"
            // 的那份列表，本用例才有区分力（否则形同虚设）。
            var stalePre = game.AreaManager.GetOrderedAreaUids();
            PlantAreaAtSlot0(game, data, 1);
            var liveAreas = game.AreaManager.GetOrderedAreaUids();
            Assert.AreEqual(3, liveAreas.Count, "场上仍应有 3 个地区");

            var staleField = game.TurnManager.GetType().GetField("_combatAreaUids",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert.IsNotNull(staleField, "TurnManager._combatAreaUids 应存在（本用例据此还原『开局快照』）");
            var stale = (List<string>)staleField.GetValue(game.TurnManager);
            Assert.IsNotNull(stale, "_combatAreaUids 应已初始化");
            stale.Clear();
            stale.AddRange(stalePre);
            // 前置条件：快照与实时列表**确实不同**（槽位0 已换成新 UID），否则下面的断言无法区分两版实现
            Assert.AreNotEqual(string.Join(",", stalePre), string.Join(",", liveAreas),
                "换上新区块后『开局快照』与实时地区列表必须不一致，本用例才有区分力");

            // 每个地区各放 2 张同玩家暗藏者（含刚换上的新地区）
            var pairs = new List<List<CardInstance>>();
            for (int i = 0; i < liveAreas.Count; i++)
            {
                var x = ProbeCharacter(game, $"shf_r{i}_x", 1, liveAreas[i]);
                var y = ProbeCharacter(game, $"shf_r{i}_y", 1, liveAreas[i]);
                x.SetCovert(true); y.SetCovert(true);
                pairs.Add(new List<CardInstance> { x, y });
            }

            // 直接走引擎的洗混动作（Args[0]="所有地区"），不依赖赢取流程的时序
            var src = MakeAreaInstance(game, data, 1);
            game.ZoneManager.MoveToArea(src, liveAreas[0], 1);   // 给来源卡一个合法地区（解析用）
            var act = new EffectAction
            {
                Verb = ActionVerb.ShuffleCovert,
                Args = new Godot.Collections.Array<string> { "所有地区" },
            };
            var effData = new EffectData
            {
                EffectId = "shf_all_areas",
                Timing = EffectTiming.AreaWinTrigger,
                Actions = new Godot.Collections.Array<EffectAction> { act },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
            };

            // 【2026-11-09】判据改为**确定性**：注入记录型随机源，直接统计"哪些卡真的进了洗混列表"。
            // 旧写法断言"每个地区次序都变化"——在**均匀**洗混下每个地区都有 1/2 概率洗出原序
            // （3 个地区全变只有 1/8），会变成假红；而"洗了但结果恰好同序"并不能说明漏了地区。
            // 记录型随机源直接回答"这个地区的这两张牌进没进洗混"，与洗混结果无关。
            var rec = new RecordingShuffleRng();
            game.EffectEngine.CovertShuffleRng = rec;
            game.EffectEngine.ResolveEffect(effData, src, null, "");

            for (int i = 0; i < liveAreas.Count; i++)
            {
                Assert.IsTrue(rec.WashedPair(pairs[i][0], pairs[i][1]),
                    $"地区 {i + 1}（UID={liveAreas[i]}）的暗藏者必须被洗混 —— " +
                    "未被洗说明该地区不在『所有地区』的实时列表里（旧实现读开局快照，换上的新地区会漏掉）");
                var live = zm.GetZoneCards(CardZone.AreaZone, 0, liveAreas[i])
                    .FindAll(x => x != null && (x.UID == pairs[i][0].UID || x.UID == pairs[i][1].UID));
                Assert.AreEqual(2, live.Count, $"地区 {i + 1} 的暗藏者必须仍在原地区（洗混不改归属）");
            }
            Assert.AreEqual(liveAreas.Count, rec.ShuffleCalls,
                $"『所有地区』必须逐地区各洗一次（场上 {liveAreas.Count} 个地区）；"
                + "多于这个数＝重复洗，少于＝漏了地区");
            Assert.AreEqual(0, rec.OtherSizeCalls, "本次每个地区都恰好 2 张暗藏者参与（不该出现其它张数的洗混）");
        }

        /// <summary>
        /// 记录型随机源：只记录"哪些卡被放进了洗混列表"，**故意不改顺序**。
        /// 用于**确定性**验证"某地区的暗藏者是否被洗到"——若用"次序是否变化"来判，
        /// 均匀洗混下每个地区都有 1/2 概率洗出原序，断言会变成假红（这是本用例 2026-11-09 的修正）。
        /// </summary>
        private sealed class RecordingShuffleRng : Script.Game.IRandomSource
        {
            public readonly List<List<CardInstance>> Washed = new List<List<CardInstance>>();
            public int ShuffleCalls => Washed.Count;
            /// <summary>被要求洗、但列表长度不是 2 的次数（本用例应为 0）。</summary>
            public int OtherSizeCalls { get; private set; }

            public int Next(int maxExclusive) => 0;
            public int Next(int minInclusive, int maxExclusive) => minInclusive;

            public void Shuffle<T>(IList<T> list)
            {
                if (list == null) return;
                var items = new List<CardInstance>();
                foreach (var x in list)
                    if (x is CardInstance ci) items.Add(ci);
                if (items.Count != 2) OtherSizeCalls++;
                Washed.Add(items);
            }

            public bool WashedPair(CardInstance x, CardInstance y) =>
                Washed.Exists(l => l.Count == 2 && l.Contains(x) && l.Contains(y));
        }

        [Scenario("SCN-DQ010-PRIVATE-SEARCH-THEN-REVEAL-TOGETHER")]
        public void TestDQ010_双席私选后同时展示再入手取消和无网关仍洗牌()
        {
            foreach (string mode in new[] { "双方选择", "首席取消", "换版", "无网关" })
            {
                var game = NewGame(view: new PushAllTriggerView());
                var data = LoadArea("res://Cards/Data/AreaCards/DQ010_xianggang.tres");
                var area = MakeAreaInstance(game, data, 1);
                ClearHandsAndDecks(game);
                var rng = new RecordingShuffleRng();
                game.DeckManager.Initialize(game.CardManager, rng);
                game.TurnManager.FirstPlayerId = 1;
                for (int seat = 1; seat <= 2; seat++)
                    PutOnDeckTop(game, $"dq010_filler_{seat}", seat, 1);
                var first = PutOnDeckTop(game, "dq010_first", 1, 1, cat: CardCategory.Attachment);
                var second = PutOnDeckTop(game, "dq010_second", 2, 1, cat: CardCategory.Attachment);
                var gateway = mode == "无网关" ? null : TestGateway.InstallAny(game, new PendingGateway());
                int Revealed() => game.BuildSnapshotFor(2).RevealLog.FindAll(e =>
                    e.Card?.Uid == first.UID || e.Card?.Uid == second.UID).Count;
                int seenBeforeHand = -1;
                game.ZoneManager.OnCardMoved += (card, zone, _, _) =>
                {
                    if (zone == CardZone.Hand && seenBeforeHand < 0 && (card == first || card == second))
                        seenBeforeHand = Revealed();
                };
                game.EffectEngine.ResolveEffect(FindEffect(data, "DQ010_A_WinTriggerOptionalSearchAttachment"), area, null, "");
                if (gateway != null)
                {
                    var request = gateway.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, request?.RequestKind);
                    Assert.AreEqual(1, request.PlayerId);
                    Assert.IsFalse(request.ForceChoice);
                    if (mode == "首席取消") gateway.CancelAt(0);
                    else gateway.AnswerAt(0, first.UID);
                    var other = gateway.PendingRequestAt(0);
                    Assert.AreEqual(2, other?.PlayerId);
                    Assert.IsFalse(other.OptionUids.Contains(first.UID));
                    Assert.AreEqual(CardZone.Deck, first.CurrentZone);
                    Assert.AreEqual(0, Revealed(), "第二席作答前不能看到第一席选牌结果");
                    Assert.AreEqual(0, rng.ShuffleCalls);
                    if (mode == "换版")
                    {
                        game.ZoneManager.MoveToGraveyard(first, 1);
                        game.ZoneManager.MoveToDeckTop(first, 1);
                    }
                    gateway.AnswerAt(0, second.UID);
                    Assert.AreEqual(0, gateway.PendingCount);
                    Assert.AreEqual(mode == "双方选择" ? 2 : 1, seenBeforeHand, "全部有效选择都在首张入手前公开");
                }
                Assert.AreEqual(mode == "双方选择" ? CardZone.Hand : CardZone.Deck, first.CurrentZone);
                Assert.AreEqual(gateway == null ? CardZone.Deck : CardZone.Hand, second.CurrentZone);
                Assert.AreEqual(gateway == null ? 0 : seenBeforeHand, Revealed());
                Assert.AreEqual(2, rng.ShuffleCalls, "每席各洗一次，取消也洗");
            }
        }

        /// <summary>
        /// 【2026-11-03·用户报障】DQ010 香港「每位玩家可以自他的牌库中寻找一张**附属牌**，
        /// 同时展示并置于各自手中，然后洗牌」——原先筛选写成 `子类别:附属`（`SubCategories`），
        /// 而"附属"是**卡类别**（`CardCategory.Attachment`），两者在卡表里互不相交 ⇒ 候选恒为 0
        /// ⇒ 走进"未找到符合条件的牌 → 仍然洗牌"分支 ⇒ 用户实测"没有将卡加入手牌"。
        /// 本测试用**真实附属牌模板**走完整赢取触发链路，锁住筛选字段的正确性。
        /// </summary>
        public void TestAreaWinTrigger_DQ010检索附属牌加入手牌()
        {
            var gw = new PickGateway();
            var game = NewGame(view: new PushAllTriggerView());
            game.EffectEngine.InputGateway = gw;
            var data = LoadArea("res://Cards/Data/AreaCards/DQ010_xianggang.tres");
            string areaUid = PlantAreaAtSlot0(game, data, 1);
            ClearHandsAndDecks(game);   // 清掉开局牌库，保证候选只有本用例放进去的牌

            // P1 牌库里放一张真·附属牌（CategoryFlag=Attachment）＋一张角色牌（必须**不**被检索到）
            var attTmpl = new PlayerCardData
            {
                UID = "d10_att", CardName = "附属牌", Cost = 1,
                CategoryFlag = CardCategory.Attachment,
            };
            attTmpl._effectsInjected = true;
            var att = game.CardManager.CreateCardInstance(attTmpl, 1);
            game.ZoneManager.MoveToDeckBottom(att, 1, false);

            var chrTmpl = new PlayerCardData
            {
                UID = "d10_chr", CardName = "角色牌", Cost = 1,
                CategoryFlag = CardCategory.Character, Defense = 2,
            };
            chrTmpl._effectsInjected = true;
            var chr = game.CardManager.CreateCardInstance(chrTmpl, 1);
            game.ZoneManager.MoveToDeckBottom(chr, 1, false);

            MakeWinable(game, areaUid, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.AreEqual(CardZone.Hand, att.CurrentZone,
                "DQ010 必须把检索到的**附属牌**加入手牌（`类别:附属`，不是 `子类别:附属`）");
            Assert.AreEqual(CardZone.Deck, chr.CurrentZone, "角色牌不在筛选范围内 ⇒ 留在牌库");

            var deckAsk = gw.Seen.Find(r => r.RequestKind == ChoiceRequest.Kind.SelectDeckCard);
            Assert.IsNotNull(deckAsk, "DQ010 应下发一次『从牌库中寻找』请求");
            Assert.AreEqual(1, deckAsk.OptionUids.Count, "候选只有那张附属牌");
            Assert.AreEqual(att.UID, deckAsk.OptionUids[0], "候选就是附属牌");
        }

        /// <summary>DQ009：选一个地区，每人把自己墓地的一张角色牌正面放进该地区。</summary>
        public void TestAreaWinTrigger_DQ009墓地角色正面进场()
        {
            var view = new PickFirstTriggerView();
            var gw = new PickGateway();
            var game = NewGame(view: view);
            game.EffectEngine.InputGateway = gw;

            var data = LoadArea("res://Cards/Data/AreaCards/DQ009_sizhezhicheng.tres");
            string areaUid = PlantAreaAtSlot0(game, data, 1);

            var dead = new PlayerCardData
            {
                UID = "d9_dead", CardName = "墓地角色", Cost = 1,
                CategoryFlag = CardCategory.Character, Defense = 2,
            };
            dead._effectsInjected = true;
            var inst = game.CardManager.CreateCardInstance(dead, 1);
            game.ZoneManager.MoveToGraveyard(inst, 1);

            MakeWinable(game, areaUid, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.IsTrue(view.TargetAsked > 0, "DQ009 入堆叠前必须让玩家选一个地区");
            Assert.AreEqual(CardZone.AreaZone, inst.CurrentZone, "墓地里的角色牌被放进场");
            Assert.IsFalse(inst.IsCovert, "卡文要求**正面**进场");
            Assert.IsFalse(string.IsNullOrEmpty(inst.ZoneDetailId), "落在被选中的地区上");
        }
    }
}
