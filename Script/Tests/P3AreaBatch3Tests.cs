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
    /// 【地区卡·批次3（2026-11-02）】**DQ029 华盛顿 D．C．**——"每位玩家可各从手中免费放置一张角色/附属进场"。
    ///
    /// 用户口径（2026-11-02）：
    ///  · 效果入堆叠后按**玩家优先权顺序**逐位询问；先问"是否放置"，选否＝不选目标；
    ///  · 选是 → 再选**一张手牌** → 按该牌的合法目标选目标（角色 → 地区；附属 → 卡/地区）；
    ///  · **不是免费打出**：不付费、不查忠诚、不占行动权；
    ///  · 结算时**任意一张卡的版本号改动** ⇒ 只有那一张不置入，其它照常。
    /// </summary>
    public class P3AreaBatch3Tests : TestRunner
    {
        private const string Dq029Tres = "res://Cards/Data/AreaCards/DQ029_huashengdunDC.tres";

        // ==================== 助手 ====================

        private static GameInitializer NewGame(int areas = 3, Script.Interfaces.ITriggerView view = null)
        {
            var game = new GameInitializer { DebugSeed = 1777 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            game.TurnManager.SetTriggerView(view ?? new PushAllTriggerView());
            return game;
        }

        private static AreaCardData LoadArea(string tresPath)
        {
            Cards.Effects.AllEffects.RegisterAll();
            Cards.Effects.AreaEffects.RegisterAll();
            var data = Godot.ResourceLoader.Load<AreaCardData>(tresPath);
            Assert.IsNotNull(data, "地区模板应可加载: " + tresPath);
            AreaEffectFactory.EnsureEffects(data);
            return data;
        }

        private static string Areas(GameInitializer game, int i) => game.AreaManager.GetOrderedAreaUids()[i];

        private static string PlantAreaAtSlot0(GameInitializer game, AreaCardData data, int controllerId)
        {
            var old = game.AreaManager.GetOrderedAreaInstances()[0];
            game.AreaManager.UnregisterArea(old.UID);
            var inst = game.CardManager.CreateCardInstance(data, controllerId);
            inst.OwnerId = controllerId;
            inst.ControllerId = controllerId;
            game.AreaManager.RegisterArea(inst.UID, 1, inst);
            return inst.UID;
        }

        private static PlayerCardData Probe(string uid, string subCategory = "人类")
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 3,
                CategoryFlag = CardCategory.Character, Defense = 3,
                _effectsInjected = true,
            };
            if (!string.IsNullOrEmpty(subCategory)) tmpl.SubCategories.Add(subCategory);
            return tmpl;
        }

        private static CardInstance ToHand(GameInitializer game, string uid, int playerId)
        {
            var card = game.CardManager.CreateCardInstance(Probe(uid), playerId);
            game.ZoneManager.MoveToHand(card, playerId);
            return card;
        }

        private static void MakeWinable(GameInitializer game, string area, int winnerId)
            => game.AreaManager.AddPowerMark(area, winnerId, 30);

        private static void Drain(GameInitializer game, int max = 30)
        {
            for (int i = 0; i < max && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        // ==================== ① 结构 ====================

        public void TestDQ029结构调整()
        {
            var data = LoadArea(Dq029Tres);
            EffectData e = null;
            foreach (var x in data.EffectDataList) if (x?.EffectId == "DQ029_A_WinTriggerFreePlaceFromHand") e = x;
            Assert.IsNotNull(e, "DQ029 应有赢取触发效果");
            Assert.AreEqual(EffectTiming.AreaWinTrigger, e.Timing, "时机＝赢取触发");
            Assert.AreEqual(ActionVerb.EachPlayerFreePlaceFromHand, e.Actions[0].Verb, "动作＝每位玩家免费放置");
        }

        // ==================== ② 端到端：双方各放一张（不付费） ====================

        public void TestDQ029双方各从手中放置一张角色()
        {
            var gw = new FreePlaceGateway();
            var game = NewGame();
            game.EffectEngine.InputGateway = gw;
            // 【2026-11-04】DQ029 的选牌/选目标现在发生在**入堆叠之前**，由 `TurnManager` 的触发管线经
            // 网关下发 ⇒ 与生产（`GameInitializer` 同时给 TurnManager / EffectEngine 注入同一网关）保持一致。
            game.TurnManager.InputGateway = gw;
            string won = PlantAreaAtSlot0(game, LoadArea(Dq029Tres), 1);
            string target = Areas(game, 1);

            var p1Card = ToHand(game, "d29_p1_char", 1);
            var p2Card = ToHand(game, "d29_p2_char", 2);
            gw.WantHandCards = new Dictionary<int, string> { { 1, p1Card.UID }, { 2, p2Card.UID } };
            gw.WantTarget = new Dictionary<int, string> { { 1, target }, { 2, target } };

            int mana1 = game.PlayerManager.GetAvailableMana(1);
            int mana2 = game.PlayerManager.GetAvailableMana(2);

            // 【2026-11-05】箭头在**入堆叠那一刻**才成形，结算后条目就没了 ⇒
            // 用 `OnStackChanged` 在进堆叠时把条目（与它对应的快照）抓下来再断言。
            StackEntry capturedEntry = null;
            Script.Net.StackEntrySnap capturedSnap = null;
            game.StackManager.OnStackChanged += () =>
            {
                foreach (var e in game.StackManager.Entries)
                    if (e != null && (e.EffectDataEffect?.EffectId ?? "").StartsWith("DQ029", System.StringComparison.Ordinal))
                        capturedEntry = e;
                foreach (var s in game.StackManager.ToSnapshot())
                    if (s?.Targets != null
                        && s.Targets.Exists(t => t.Kind == (int)StackTargetRef.RefKind.Hand))
                        capturedSnap = s;
            };

            MakeWinable(game, won, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.AreEqual(CardZone.AreaZone, p1Card.CurrentZone, "P1 的角色被直接放置进场");
            Assert.AreEqual(CardZone.AreaZone, p2Card.CurrentZone, "P2 的角色被直接放置进场");
            Assert.AreEqual(target, p1Card.ZoneDetailId, "P1 的角色进入所选地区");
            Assert.AreEqual(target, p2Card.ZoneDetailId, "P2 的角色进入所选地区");
            Assert.AreEqual(mana1, game.PlayerManager.GetAvailableMana(1), "不支付费用（P1 费用不变）");
            Assert.AreEqual(mana2, game.PlayerManager.GetAvailableMana(2), "不支付费用（P2 费用不变）");

            // 顺序：先手先被问（赢取者 / 优先权）
            var asks = gw.Seen.FindAll(r => r.RequestKind == ChoiceRequest.Kind.ForceChoice
                                            && r.OptionUids.Contains("__place_yes"));
            Assert.AreEqual(2, asks.Count, "两位玩家各被问一次『是否放置』");
            Assert.AreEqual(1, asks[0].PlayerId, "先手玩家先被问");

            // 【2026-11-05·箭头口径】用户报障：「应该有四个箭头，指向两个玩家的手牌和两个目标区域」。
            // 每位玩家 = ①他的**手牌区**（牌此刻还在他手里）②他将放进的**地区** ⇒ 两人共 4 支；
            // 每支都带 `Seat`＝**做出这次选择的那位玩家**（客户端据此逐条着色：红方选的画红、蓝方选的画蓝）。
            Assert.IsNotNull(capturedEntry, "DQ029 必须真的进过堆叠（否则下面的箭头断言没有意义）");
            var handArrows = capturedEntry.Targets.FindAll(x => x.Kind == StackTargetRef.RefKind.Hand);
            var areaArrows = capturedEntry.Targets.FindAll(x => x.Kind == StackTargetRef.RefKind.Area);
            Assert.AreEqual(2, handArrows.Count, "两位玩家各一支『手牌区』箭头");
            Assert.AreEqual(2, areaArrows.Count, "两位玩家各一支『目标地区』箭头");
            Assert.AreEqual(4, capturedEntry.Targets.Count, "合计 4 支箭头（两个手牌 + 两个目标区域）");
            Assert.IsTrue(handArrows.Exists(x => x.PlayerId == 1 && x.Seat == 1),
                "P1 的手牌箭头指向 P1 手牌区，且归属座位＝P1（做选择的那一方）");
            Assert.IsTrue(handArrows.Exists(x => x.PlayerId == 2 && x.Seat == 2),
                "P2 的手牌箭头指向 P2 手牌区，且归属座位＝P2");
            Assert.IsTrue(areaArrows.Exists(x => x.AreaUid == target && x.Seat == 1),
                "P1 的落点箭头归属座位＝P1");
            Assert.IsTrue(areaArrows.Exists(x => x.AreaUid == target && x.Seat == 2),
                "P2 的落点箭头归属座位＝P2（同一地区两条箭头也必须各归各人）");

            // 客户端**只**从快照的 `Targets` 画箭头 ⇒ 座位必须能跨进程保留（否则全画成赢取者的颜色）
            Assert.IsNotNull(capturedSnap, "快照里必须能找到这条带箭头目标的堆叠条目");
            Assert.AreEqual(4, capturedSnap.Targets.Count, "快照必须原样带出 4 条目标引用");
            Assert.AreEqual(4, capturedSnap.Targets.FindAll(t => t.Seat > 0).Count,
                "4 条目标的座位都要保留（手牌条与落点条各两条）");
            Assert.IsTrue(capturedSnap.Targets.Exists(t => t.Seat == 1)
                          && capturedSnap.Targets.Exists(t => t.Seat == 2),
                "两个座位的选择都必须保留（红/蓝各一组箭头）");

            // 【2026-11-03·用户报障】"从手牌选一张**放置**"绝不能被声明成"手牌上限弃牌"：
            // 客户端按 `HandCardsPurpose` 分流，用途≠弃牌 ⇒ 一律走通用 CAT1（文案取 `Prompt`），
            // 且**不做**"确认瞬间本地摘手牌"的弃牌乐观回显（用户实测："提示选择要弃掉的牌，
            // 而且牌先被弃掉了"）。
            var handPicks = gw.Seen.FindAll(r => r.RequestKind == ChoiceRequest.Kind.SelectHandCards);
            Assert.AreEqual(2, handPicks.Count, "两位玩家各被要求选一张手牌");
            foreach (var p in handPicks)
            {
                Assert.AreEqual(ChoiceRequest.HandCardsPurposes.Unspecified, p.HandCardsPurpose,
                    "『从手牌放置』的用途必须是 Unspecified（不得冒充手牌上限弃牌）");
                Assert.IsFalse((p.Prompt ?? "").Contains("弃", System.StringComparison.Ordinal),
                    "提示文案不得出现『弃』（应说明是『放置进场』）");
            }
        }

        // ==================== ③ 选"不放置" ⇒ 不选目标、不置入 ====================

        public void TestDQ029选不放置则该玩家跳过()
        {
            var gw = new FreePlaceGateway { DeclinePlayers = new List<int> { 1 } };
            var game = NewGame();
            game.EffectEngine.InputGateway = gw;
            // 【2026-11-04】DQ029 的选牌/选目标现在发生在**入堆叠之前**，由 `TurnManager` 的触发管线经
            // 网关下发 ⇒ 与生产（`GameInitializer` 同时给 TurnManager / EffectEngine 注入同一网关）保持一致。
            game.TurnManager.InputGateway = gw;
            string won = PlantAreaAtSlot0(game, LoadArea(Dq029Tres), 1);
            string target = Areas(game, 1);

            var p1Card = ToHand(game, "d29_no_p1", 1);
            var p2Card = ToHand(game, "d29_no_p2", 2);
            gw.WantHandCards = new Dictionary<int, string> { { 2, p2Card.UID } };
            gw.WantTarget = new Dictionary<int, string> { { 2, target } };

            MakeWinable(game, won, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.AreEqual(CardZone.Hand, p1Card.CurrentZone, "P1 选『不放置』⇒ 牌留在手里");
            Assert.AreEqual(CardZone.AreaZone, p2Card.CurrentZone, "P2 照常放置（不受 P1 影响）");
            var p1TargetAsks = gw.Seen.FindAll(r => r.PlayerId == 1 && r.RequestKind == ChoiceRequest.Kind.SelectTarget);
            Assert.AreEqual(0, p1TargetAsks.Count, "选『不放置』后**不再**问他选目标");
        }

        // ==================== ④ 版本号：只有变动的那张不置入 ====================

        public void TestDQ029版本号变动只跳过该卡()
        {
            var gw = new FreePlaceGateway { SabotageEnabled = true };
            var game = NewGame();
            game.EffectEngine.InputGateway = gw;
            // 【2026-11-04】DQ029 的选牌/选目标现在发生在**入堆叠之前**，由 `TurnManager` 的触发管线经
            // 网关下发 ⇒ 与生产（`GameInitializer` 同时给 TurnManager / EffectEngine 注入同一网关）保持一致。
            game.TurnManager.InputGateway = gw;
            string won = PlantAreaAtSlot0(game, LoadArea(Dq029Tres), 1);
            string target = Areas(game, 1);

            var p1Card = ToHand(game, "d29_v_p1", 1);
            var p2Card = ToHand(game, "d29_v_p2", 2);
            gw.WantHandCards = new Dictionary<int, string> { { 1, p1Card.UID }, { 2, p2Card.UID } };
            gw.WantTarget = new Dictionary<int, string> { { 1, target }, { 2, target } };
            gw.SabotageCard = new Dictionary<int, CardInstance> { { 1, p1Card } };
            gw.Game = game;

            MakeWinable(game, won, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.IsTrue(p1Card.CurrentZone != CardZone.AreaZone,
                "选完目标前该卡版本号已变（被移走）⇒ 该卡**不置入**");
            Assert.AreEqual(CardZone.AreaZone, p2Card.CurrentZone,
                "其它玩家/其它卡照常置入（逐张独立判定）");
        }

        // ==================== ④-b 取目标时机：必须在**入堆叠之前** ====================

        /// <summary>
        /// 【2026-11-04·用户口径】DQ029 是**取目标效果**：选牌/选目标必须发生在**效果入堆叠之前**
        /// （对手看到目标后才能响应），结算阶段只按锁定结果落地。
        /// 判据：收到"是否放置/选手牌/选目标"请求时，堆叠里**还没有** DQ029 这条效果。
        /// </summary>
        public void TestDQ029选择发生在入堆叠之前()
        {
            var gw = new FreePlaceGateway();
            var game = NewGame();
            game.EffectEngine.InputGateway = gw;
            game.TurnManager.InputGateway = gw;
            gw.Game = game;
            string won = PlantAreaAtSlot0(game, LoadArea(Dq029Tres), 1);
            string target = Areas(game, 1);

            var p1Card = ToHand(game, "d29_t_p1", 1);
            var p2Card = ToHand(game, "d29_t_p2", 2);
            gw.WantHandCards = new Dictionary<int, string> { { 1, p1Card.UID }, { 2, p2Card.UID } };
            gw.WantTarget = new Dictionary<int, string> { { 1, target }, { 2, target } };

            MakeWinable(game, won, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.AreEqual(CardZone.AreaZone, p1Card.CurrentZone, "P1 的角色照常落地（时机调整不影响结果）");
            Assert.AreEqual(CardZone.AreaZone, p2Card.CurrentZone, "P2 的角色照常落地");

            var decisionAsks = gw.Seen.FindAll(r =>
                r.RequestKind == ChoiceRequest.Kind.ForceChoice
                || r.RequestKind == ChoiceRequest.Kind.SelectHandCards
                || r.RequestKind == ChoiceRequest.Kind.SelectTarget);
            Assert.IsTrue(decisionAsks.Count >= 6, "两位玩家各问『是否放置/选手牌/选目标』三次");
            Assert.IsTrue(gw.Dq029WasOnStackAtRequest.TrueForAll(v => v == false),
                "所有选牌/选目标请求都必须在 DQ029 **入堆叠之前**下发（结算阶段不得再询问）");
            Assert.AreEqual(0, gw.MaxDq029StackCount,
                "请求期间堆叠里 DQ029 条目数恒为 0（同上口径的数值形式，便于定位回归）");
        }

        // ==================== ④-c 目标丢失：手牌编号变 / 地区编号变 ====================

        /// <summary>
        /// 【2026-11-04·用户口径】"手牌的目标卡**编号**变化 ⇒ 不结算"：
        /// 入堆叠时锁定 `VersionId`，结算时比对；编号变了（哪怕牌还在手里）就不放置。
        /// 这里在**选完手牌之后、结算之前**（选目标那一刻）只 +编号，牌始终留在手牌。
        /// </summary>
        public void TestDQ029手牌目标编号变化则不结算()
        {
            var gw = new FreePlaceGateway();
            var game = NewGame();
            game.EffectEngine.InputGateway = gw;
            game.TurnManager.InputGateway = gw;
            string won = PlantAreaAtSlot0(game, LoadArea(Dq029Tres), 1);
            string target = Areas(game, 1);

            var p1Card = ToHand(game, "d29_b_p1", 1);
            var p2Card = ToHand(game, "d29_b_p2", 2);
            gw.WantHandCards = new Dictionary<int, string> { { 1, p1Card.UID }, { 2, p2Card.UID } };
            gw.WantTarget = new Dictionary<int, string> { { 1, target }, { 2, target } };
            gw.BumpAfterLock = p1Card;          // P1 锁定之后（轮到 P2 时）再把编号 +1
            gw.BumpAfterLockOwner = 1;
            gw.Game = game;

            MakeWinable(game, won, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.IsTrue(gw.BumpedAfterLock, "前置条件：编号必须在**锁定之后**才被改动");
            Assert.AreEqual(CardZone.Hand, p1Card.CurrentZone, "手牌编号已变的这张不结算（仍留在手牌）");
            Assert.AreEqual(CardZone.AreaZone, p2Card.CurrentZone, "另一位玩家照常放置（逐条独立）");
        }

        /// <summary>
        /// 【2026-11-04·用户口径】"放置目标**区域编号**变化 ⇒ 不结算"：
        /// 地区被赢取后会「换新地区」＝换成新实例（新 UID）⇒ 入堆叠时锁定的地区编号已不存在。
        /// 这里在选完目标、结算之前把该地区的实例换掉。
        /// </summary>
        public void TestDQ029放置目标地区编号变化则不结算()
        {
            var gw = new FreePlaceGateway();
            var game = NewGame();
            game.EffectEngine.InputGateway = gw;
            game.TurnManager.InputGateway = gw;
            gw.Game = game;
            string won = PlantAreaAtSlot0(game, LoadArea(Dq029Tres), 1);
            string target = Areas(game, 1);

            var p1Card = ToHand(game, "d29_a_p1", 1);
            gw.WantHandCards = new Dictionary<int, string> { { 1, p1Card.UID } };
            gw.WantTarget = new Dictionary<int, string> { { 1, target } };
            gw.SabotageAreaUid = target;

            MakeWinable(game, won, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.IsTrue(gw.AreaSwapped, "前置条件：选完目标后该地区必须已被换成新实例");
            Assert.AreEqual(CardZone.Hand, p1Card.CurrentZone,
                "放置目标地区编号已变（已被换新地区）⇒ 该条不结算，牌留在手牌");
        }

        // ==================== ④-d 附属结附**地区**（JC035 传媒魔咒） ====================

        /// <summary>
        /// 【2026-11-04·用户报障】"有出现附属无法结附到地区的情况"。
        ///
        /// 根因：地区实例**本身也是 `CardInstance`**（`AreaManager.RegisterArea(uid, slot, instance)`），
        /// 而 DQ029 旧实现在结算时用 `CardManager.GetInstance(选中 UID) != null` 判断"是卡还是地区"——
        /// 地区 UID 永远能取到实例 ⇒ 一律当成"结附于卡" ⇒ 与地区**卡实例**建立结附关系，
        /// 该实例不在任何区域桶里 ⇒ 场上永远看不到这张附属（表现为"无法结附到地区"）。
        ///
        /// 本用例用**真实卡** JC035 传媒魔咒（目标规则＝仅地区）走完整链路。
        /// </summary>
        public void TestDQ029附属结附到地区()
        {
            var gw = new FreePlaceGateway();
            var game = NewGame();
            game.EffectEngine.InputGateway = gw;
            game.TurnManager.InputGateway = gw;
            string won = PlantAreaAtSlot0(game, LoadArea(Dq029Tres), 1);
            string target = Areas(game, 1);

            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>("res://Cards/Data/PlayerCards/JC/JC035_chuanmeimozhou.tres");
            Assert.IsNotNull(tmpl, "JC035 模板应可加载");
            Script.Data.Effects.CardEffectFactory.EnsureEffects(tmpl);
            var att = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToHand(att, 1);

            gw.WantHandCards = new Dictionary<int, string> { { 1, att.UID } };
            gw.WantTarget = new Dictionary<int, string> { { 1, target } };

            MakeWinable(game, won, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);

            Assert.AreEqual(CardZone.AttachedZone, att.CurrentZone, "附属应进入『附属』子区域（＝已结附）");
            Assert.IsNull(att.AttachedTo, "结附于地区时宿主必须为空（不得结附到『地区卡实例』上）");
            Assert.AreEqual(target, att.ZoneDetailId, "结附地区必须记录为该地区 UID");
            Assert.IsTrue(att.IsAttached, "必须标记为已结附");
            Assert.IsTrue(game.ZoneManager.GetZoneCards(CardZone.AttachedZone, 0).Contains(att),
                "该附属必须出现在附属区桶里（UI 才渲染得出来）");
        }

        public void TestDQ029_选落点期间变版只跳过该手牌()
            => CheckHandIdentityDuringTargetChoice(false);

        public void TestDQ029_选落点期间离手回手不接受新版本()
            => CheckHandIdentityDuringTargetChoice(true);

        private static void CheckHandIdentityDuringTargetChoice(bool roundTrip)
        {
            var game = NewGame();
            var gw = new FreePlaceGateway { Game = game, SabotageEnabled = true,
                BumpInsteadOfMove = !roundTrip, ReturnToHandAfterMove = roundTrip };
            game.SetInputGateway(gw);
            string won = PlantAreaAtSlot0(game, LoadArea(Dq029Tres), 1);
            string target = Areas(game, 1);
            var first = ToHand(game, "TS_d29_early_lock_1", 1);
            var second = ToHand(game, "TS_d29_early_lock_2", 2);
            int selectedVersion = first.VersionId;
            gw.WantHandCards = new Dictionary<int, string> { { 1, first.UID }, { 2, second.UID } };
            gw.WantTarget = new Dictionary<int, string> { { 1, target }, { 2, target } };
            gw.SabotageCard = new Dictionary<int, CardInstance> { { 1, first } };
            MakeWinable(game, won, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Drain(game);
            Assert.AreNotEqual(selectedVersion, first.VersionId, "前置：在选好手牌后的落点窗口变版");
            Assert.AreEqual(CardZone.Hand, first.CurrentZone, "同 UID 仍在手牌也不能用新版本覆盖原始锁");
            Assert.AreEqual(CardZone.AreaZone, second.CurrentZone, "另一位玩家独立结算");
            Assert.AreEqual(target, second.ZoneDetailId, "未变版角色正常进入所选地区");
        }

        // ==================== 桩 ====================

        /// <summary>DQ029 专用网关：可指定"不放置"的玩家、要选的手牌、目标、以及"在选目标时把某张卡移走"。</summary>
        private sealed class FreePlaceGateway : IInputGateway
        {
            public Dictionary<int, string> WantHandCards = new Dictionary<int, string>();
            public Dictionary<int, string> WantTarget = new Dictionary<int, string>();
            public Dictionary<int, CardInstance> SabotageCard = new Dictionary<int, CardInstance>();
            public List<int> DeclinePlayers = new List<int>();
            public bool SabotageEnabled = false;
            /// <summary>true＝破坏方式为"只 +版本号"（牌留在手牌），false＝移入墓地。</summary>
            public bool BumpInsteadOfMove = false;
            public bool ReturnToHandAfterMove = false;
            /// <summary>【锁定之后再动手】轮到**别人**的下一个请求时把这张牌的编号 +1
            /// （＝该玩家已在入堆叠阶段锁定目标之后，结算之前）⇒ 结算必须判"编号已变"。</summary>
            public CardInstance BumpAfterLock = null;
            public int BumpAfterLockOwner = 1;
            public bool BumpedAfterLock = false;
            /// <summary>选完目标时把该地区实例换掉（模拟"换新地区"⇒ 地区编号已变）。</summary>
            public string SabotageAreaUid = null;
            public bool AreaSwapped = false;
            /// <summary>每次收到请求时，"堆叠里 DQ029 条目数"（用于验证选择发生在入堆叠之前）。</summary>
            public readonly List<bool> Dq029WasOnStackAtRequest = new List<bool>();
            public int MaxDq029StackCount = 0;
            public GameInitializer Game;
            public readonly List<ChoiceRequest> Seen = new List<ChoiceRequest>();

            private void NoteStackState()
            {
                if (Game?.StackManager?.Entries == null) return;
                int n = 0;
                foreach (var e in Game.StackManager.Entries)
                    if (e?.EffectDataEffect != null
                        && (e.EffectDataEffect.EffectId ?? "").StartsWith("DQ029", System.StringComparison.Ordinal)) n++;
                Dq029WasOnStackAtRequest.Add(n > 0);
                if (n > MaxDq029StackCount) MaxDq029StackCount = n;
            }

            public System.Threading.Tasks.Task<ChoiceResult> RequestChoice(int playerId, ChoiceRequest req)
            {
                Seen.Add(req);
                NoteStackState();
                // 目标已锁定（该玩家问完了）、结算还没开始 ⇒ 此刻改编号＝教科书式的"入堆叠后目标丢失"
                if (BumpAfterLock != null && !BumpedAfterLock && playerId != BumpAfterLockOwner)
                {
                    BumpAfterLock.BumpVersion();
                    BumpedAfterLock = true;
                    Godot.GD.Print($"[测试] 锁定之后再改编号：{BumpAfterLock.PlayerTemplate?.CardName} → 版本 {BumpAfterLock.VersionId}");
                }
                var r = new ChoiceResult();
                switch (req.RequestKind)
                {
                    case ChoiceRequest.Kind.ForceChoice:
                        if (req.OptionUids.Contains("__place_yes") && DeclinePlayers.Contains(playerId))
                            r.SelectedUid = "__place_no";
                        else if (req.OptionUids.Contains("__place_yes"))
                            r.SelectedUid = "__place_yes";
                        else
                            r.SelectedUid = req.OptionUids.Count > 0 ? req.OptionUids[0] : null;
                        break;

                    case ChoiceRequest.Kind.SelectHandCards:
                        if (WantHandCards.TryGetValue(playerId, out var want) && req.OptionUids.Contains(want))
                            r.SelectedUids.Add(want);
                        else if (req.OptionUids.Count > 0)
                            r.SelectedUids.Add(req.OptionUids[0]);
                        r.Confirmed = true;
                        break;

                    case ChoiceRequest.Kind.SelectTarget:
                        // 模拟"选目标期间该卡被移走 / 编号变动"⇒ 效果侧应只跳过这一张
                        if (SabotageEnabled && SabotageCard.TryGetValue(playerId, out var victim) && victim != null && Game != null)
                        {
                            if (BumpInsteadOfMove)
                            {
                                victim.BumpVersion();
                                Godot.GD.Print($"[测试] 选目标期间把 {victim.PlayerTemplate?.CardName} 的编号 +1（牌仍在手牌）");
                            }
                            else
                            {
                                Game.ZoneManager.MoveToGraveyard(victim, playerId);
                                if (ReturnToHandAfterMove) Game.ZoneManager.MoveToHand(victim, playerId);
                                Godot.GD.Print($"[测试] 选目标期间把 {victim.PlayerTemplate?.CardName} 移入墓地（版本号 +1）");
                            }
                        }
                        // 模拟"选完目标后该地区被换新地区"⇒ 入堆叠时锁定的地区编号已不存在
                        if (!string.IsNullOrEmpty(SabotageAreaUid) && Game != null)
                        {
                            int slot = Game.AreaManager.GetSlotIndex(SabotageAreaUid);
                            var oldInst = Game.AreaManager.GetAreaInstance(SabotageAreaUid);
                            if (slot > 0 && oldInst?.AreaTemplate != null)
                            {
                                Game.AreaManager.UnregisterArea(SabotageAreaUid);
                                var ni = Game.CardManager.CreateCardInstance(oldInst.AreaTemplate, oldInst.ControllerId);
                                ni.OwnerId = oldInst.OwnerId;
                                ni.ControllerId = oldInst.ControllerId;
                                Game.AreaManager.RegisterArea(ni.UID, slot, ni);
                                AreaSwapped = true;
                                Godot.GD.Print($"[测试] 选目标后把地区 {SabotageAreaUid} 换成新实例 {ni.UID}（编号已变）");
                            }
                        }
                        if (WantTarget.TryGetValue(playerId, out var area) && req.OptionUids.Contains(area))
                            r.SelectedUid = area;
                        else
                            r.SelectedUid = req.OptionUids.Count > 0 ? req.OptionUids[0] : null;
                        break;

                    default:
                        r.SelectedUid = req.OptionUids.Count > 0 ? req.OptionUids[0] : null;
                        break;
                }
                return System.Threading.Tasks.Task.FromResult(r);
            }
        }

        /// <summary>"玩家点『全部入堆叠』并关窗"＝玩家选择发动赢取触发。</summary>
        private sealed class PushAllTriggerView : Script.Interfaces.ITriggerView
        {
            public void OpenTriggerOrderForPlayer(int ownerPlayerId,
                List<StackEffectInstance> triggers,
                System.Action<List<StackEffectInstance>> onEnterStack, System.Action onDone)
            {
                onEnterStack?.Invoke(new List<StackEffectInstance>(triggers ?? new List<StackEffectInstance>()));
                onDone?.Invoke();
            }

            public void RequestTargetSelection(StackEffectInstance trigger, List<string> validTargetUids,
                System.Action<string> onPicked)
                => onPicked?.Invoke(validTargetUids != null && validTargetUids.Count > 0 ? validTargetUids[0] : null);

            public void RemoveOrderEntries(List<StackEffectInstance> pushed) { }
        }
    }
}
