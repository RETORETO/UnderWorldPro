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
    /// 【地区卡·批次3（2026-11-02）】**地区卡的"持续/行动"效果**（区别于赢取触发）。
    ///
    /// 覆盖：
    ///  ① DQ016 洛杉矶：本地区额外进行一次势力对抗（与 JC067 同时存在 ⇒ 共 3 次，追加次数按来源累加）；
    ///     本地区声望能力额外触发一次（声望触发复制成两条）且本次广播声望标记上限放宽到 2。
    ///  ② DQ018 加州一号公路：本地区角色获得「行动，横置：移动至相邻地区」——授予可见、候选只给相邻地区、
    ///     激活后角色真的移动、离开本地区即收回。
    ///  ③ DQ022 集体潜意识之海：本地区所有角色（**双方**）获得【灵体】，离开即失去。
    ///
    /// 关键实现口径：地区卡实例由 `AreaManager` 自持、**不在任何 Zone 里** ⇒
    ///  · 静态标记（ExtraAreaPowerContest / AreaRenownDouble）由 `EffectEngine` **实时读地区实例模板**；
    ///  · 持续授予走 `AreaWideGrants` + `ReapplyAreaWideKeywordGrants` / `ApplyAreaWideGrantedAbilities`。
    /// </summary>
    public class P3AreaStaticEffectsTests : TestRunner
    {
        private const string Dq016Tres = "res://Cards/Data/AreaCards/DQ016_luoshanji.tres";
        private const string Dq018Tres = "res://Cards/Data/AreaCards/DQ018_jiazhouyihaogonglu.tres";
        private const string Dq022Tres = "res://Cards/Data/AreaCards/DQ022_jitiqianyishizhihai.tres";
        private const string Jc067Tres = "res://Cards/Data/PlayerCards/JC/JC067_yuehanFnateli.tres";

        // ==================== 通用助手 ====================

        private static GameInitializer NewGame(int areas = 3)
        {
            var game = new GameInitializer { DebugSeed = 1602 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            game.TurnManager.SetTriggerView(new AbandonTriggerView());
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

        private static PlayerCardData LoadCard(string tresPath)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(tresPath);
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static List<string> Areas(GameInitializer game) => game.AreaManager.GetOrderedAreaUids();

        /// <summary>把指定槽位（0-based）的默认地区替换为该地区卡（保持槽位编号）。</summary>
        private static string PlantArea(GameInitializer game, AreaCardData data, int slotZeroBased, int controllerId = 1)
        {
            var slots = game.AreaManager.GetOrderedAreaInstances();
            var old = slots[slotZeroBased];
            int slot = game.AreaManager.GetSlotIndex(old.UID);
            game.AreaManager.UnregisterArea(old.UID);
            var inst = game.CardManager.CreateCardInstance(data, controllerId);
            inst.OwnerId = controllerId;
            inst.ControllerId = controllerId;
            game.AreaManager.RegisterArea(inst.UID, slot, inst);
            return inst.UID;
        }

        private static PlayerCardData Probe(string uid, int defense = 3)
            => new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 1,
                CategoryFlag = CardCategory.Character, Defense = defense,
                _effectsInjected = true,
            };

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId, string area)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, area, playerId);
            return card;
        }

        private static EffectData FindEffect(AreaCardData tmpl, string effectId) => FindIn(tmpl?.EffectDataList, effectId);
        private static EffectData FindEffect(PlayerCardData tmpl, string effectId) => FindIn(tmpl?.EffectDataList, effectId);

        private static EffectData FindIn(Godot.Collections.Array<EffectData> list, string effectId)
        {
            if (list == null) return null;
            foreach (var e in list)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static void PrepareActionWindow(GameInitializer game)
        {
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.FirstPlayerId = 1;
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            for (int i = 0; i < 3; i++)
            {
                var asset = game.CardManager.CreateCardInstance(Probe($"TS_as_asset_{i}"), 1);
                game.ZoneManager.MoveToAsset(asset, 1);
            }
        }

        private static void ResolveStack(GameInitializer game)
        {
            for (int i = 0; i < 4 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        private static bool HasGrantedAbility(CardInstance card, string effectId)
        {
            var list = EffectEngine.Instance.GetGrantedAbilities(card);
            if (list == null) return false;
            foreach (var e in list)
                if (e != null && e.EffectId == effectId) return true;
            return false;
        }

        private sealed class AbandonTriggerView : Script.Interfaces.ITriggerView
        {
            public void OpenTriggerOrderForPlayer(int ownerPlayerId,
                List<StackEffectInstance> triggers,
                System.Action<List<StackEffectInstance>> onEnterStack, System.Action onDone)
                => onDone?.Invoke();

            public void RequestTargetSelection(StackEffectInstance trigger, List<string> validTargetUids,
                System.Action<string> onPicked) => onPicked?.Invoke(null);

            public void RemoveOrderEntries(List<StackEffectInstance> pushed) { }
        }

        // ==================== ① DQ016：额外势力对抗（次数按来源累加） ====================

        public void TestAreaStatic_DQ016结构调整()
        {
            var data = LoadArea(Dq016Tres);
            var e = FindEffect(data, "DQ016_A_ContinuousExtraPowerAndRenown");
            Assert.IsNotNull(e, "DQ016 应有『额外势力对抗 + 声望额外触发』持续效果");
            Assert.AreEqual(EffectTiming.Continuous, e.Timing, "时机＝持续");
            Assert.IsNotNull(e.StaticEffects, "应声明静止标记");
            bool hasExtra = false, hasRenown = false;
            foreach (var s in e.StaticEffects)
            {
                if (s.Kind == StaticKind.ExtraAreaPowerContest) hasExtra = true;
                if (s.Kind == StaticKind.AreaRenownDouble) hasRenown = true;
            }
            Assert.IsTrue(hasExtra, "应声明 ExtraAreaPowerContest（额外一次势力对抗）");
            Assert.IsTrue(hasRenown, "应声明 AreaRenownDouble（声望额外触发一次）");
        }

        public void TestAreaStatic_DQ016追加次数按来源累加()
        {
            var game = NewGame();
            var area = PlantArea(game, LoadArea(Dq016Tres), 0);
            var ee = EffectEngine.Instance;

            Assert.AreEqual(1, ee.AreaExtraPowerContestCount(area), "只有 DQ016 地区 ⇒ 追加 1 次（共 2 次势力对抗）");
            Assert.IsFalse(ee.AreaExtraPowerContestCount(Areas(game)[1]) > 0, "其它地区不追加");

            // 同地区再放 JC067（角色卡，声明同一静止标记）
            var jc067 = game.CardManager.CreateCardInstance(LoadCard(Jc067Tres), 1);
            game.ZoneManager.MoveToArea(jc067, area, 1);
            Assert.AreEqual(2, ee.AreaExtraPowerContestCount(area),
                "DQ016 + JC067 同地区 ⇒ 追加 2 次（1 正常 + 2 = 共 3 次势力对抗，用户口径）");

            // JC067 离场 ⇒ 回到 1
            game.ZoneManager.MoveToGraveyard(jc067, 1);
            Assert.AreEqual(1, ee.AreaExtraPowerContestCount(area), "JC067 离场 ⇒ 追加次数回落为 1");
        }

        public void TestAreaStatic_DQ016声望标记上限放宽为2()
        {
            var game = NewGame();
            var area = PlantArea(game, LoadArea(Dq016Tres), 0);
            var ee = EffectEngine.Instance;

            Assert.IsTrue(ee.AreaHasRenownDouble(area), "DQ016 地区声明『声望能力额外触发一次』");
            Assert.IsFalse(ee.AreaHasRenownDouble(Areas(game)[1]), "其它地区不受影响");
            Assert.AreEqual(2, ee.GetPlacementDedupCap(PlacementDedupTags.Renown, area),
                "本地区声望标记上限＝2（用户口径：单地区只能加一个 → 本地区可以加两个）");
            Assert.AreEqual(1, ee.GetPlacementDedupCap(PlacementDedupTags.Renown, Areas(game)[1]),
                "其它地区仍为 1");
        }

        // ==================== ② DQ018：本地区角色获得「行动，横置：移动至相邻地区」 ====================

        public void TestAreaStatic_DQ018结构调整()
        {
            var data = LoadArea(Dq018Tres);
            var e = FindEffect(data, "DQ018_A_AreaWideGrantedMoveAdjacent");
            Assert.IsNotNull(e, "DQ018 应声明『本地区角色获得移动能力』持续效果");
            Assert.IsTrue(e.AreaWideGrants, "授予范围＝本地区所有角色（AreaWideGrants）");
            Assert.IsNotNull(e.GrantedAbility, "应内嵌一条授予的激活能力");
            var g = e.GrantedAbility;
            Assert.AreEqual(EffectTiming.CharacterActivated, g.Timing, "授予的能力＝角色激活（行动）");
            Assert.IsTrue(g.ActivateWindow.Contains("行动"), "窗口＝行动");
            Assert.IsTrue(g.ActivateCondition != null && g.ActivateCondition.Contains("横置本角色"), "代价＝横置本角色");
            Assert.IsTrue(g.NeedsAreaTarget, "需要选一个目标地区");
            Assert.IsTrue(g.AreaTargetAdjacentOnly, "目标地区只能是相邻地区");
            Assert.AreEqual(ActionVerb.Move, g.Actions[0].Verb, "动作＝移动");
        }

        public void TestAreaStatic_DQ018地区附属角色获得行动但仍遵守禁止移动()
        {
            var game = NewGame(areas: 2);
            string area = PlantArea(game, LoadArea(Dq018Tres), 0);
            var resident = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ072"), 1);
            game.ZoneManager.AttachAndRegister(resident, null, area);
            Assert.IsTrue(HasGrantedAbility(resident, "DQ018_G_MoveToAdjacentArea"));
            Assert.IsFalse(game.CardManager.MoveCardToArea(resident, Areas(game)[1]));
            Assert.AreEqual(CardZone.AttachedZone, resident.CurrentZone);
            Assert.AreEqual(area, resident.ZoneDetailId);
        }

        public void TestAreaStatic_DQ018本地区角色获得能力并可移动到相邻地区()
        {
            var game = NewGame(areas: 3);
            var areas = Areas(game);
            string dq018 = PlantArea(game, LoadArea(Dq018Tres), 0);
            var mover = OnField(game, Probe("TS_dq018_mover"), 1, dq018);

            Assert.IsTrue(HasGrantedAbility(mover, "DQ018_G_MoveToAdjacentArea"),
                "位于本地区的角色应获得『移动至相邻地区』能力");

            // 候选：只有槽位 ±1（槽 1 ⇔ 槽 2）；自身地区（槽 1）与不相邻的槽 3 都不在候选里
            var ability = FindEffect(LoadArea(Dq018Tres), "DQ018_A_AreaWideGrantedMoveAdjacent").GrantedAbility;
            var candidates = ActivateEligibility.GetAreaTargetCandidates(mover, ability, null);
            Assert.IsFalse(candidates.Contains(dq018), "候选不含角色自己所在地区");
            Assert.IsTrue(candidates.Contains(areas[1]), "候选含相邻地区（槽 2）");
            Assert.IsFalse(candidates.Contains(areas[2]), "候选不含不相邻地区（槽 3）");

            // 真的移动过去
            PrepareActionWindow(game);
            Assert.IsTrue(EffectEngine.Instance.ActivateAbility(mover, ability, null, -1, null, areas[1]),
                "行动，横置本角色：发动『移动至相邻地区』");
            ResolveStack(game);
            Assert.AreEqual(areas[1], mover.ZoneDetailId, "角色移动到相邻地区");
            Assert.IsTrue(mover.IsTapped, "代价：横置本角色");

            // 离开本地区 ⇒ 授予收回（不再位于 DQ018 地区）
            Assert.IsFalse(HasGrantedAbility(mover, "DQ018_G_MoveToAdjacentArea"),
                "离开本地区后收回该能力（地区卡持续授予随位置实时重算）");
        }

        // ==================== ②-b DQ018 回归：授予能力经网关由玩家选高亮相邻地区（修复"自动选首区"） ====================

        /// <summary>
        /// 【DQ018 回归·2026-11-04】地区选择请求桩：记录全部请求，对 <see cref="ChoiceRequest.Kind.SelectTarget"/>
        /// （地区/卡目标）回包 <see cref="TargetAreaAnswer"/>（默认首个候选）；其余请求一律取消（不污染断言）。
        /// </summary>
        private sealed class Dq018Gateway : IInputGateway
        {
            public readonly List<ChoiceRequest> Requests = new List<ChoiceRequest>();
            public string TargetAreaAnswer;   // SelectTarget 回包（地区 UID）；null＝取首个候选
            public bool CancelTarget;

            public System.Threading.Tasks.Task<ChoiceResult> RequestChoice(int playerId, ChoiceRequest req)
            {
                Requests.Add(req);
                var r = new ChoiceResult { RequestId = req?.RequestId, Cancelled = false };
                if (req?.RequestKind == ChoiceRequest.Kind.SelectTarget)
                {
                    r.Cancelled = CancelTarget;
                    if (!CancelTarget)
                        r.SelectedUid = TargetAreaAnswer
                            ?? (req.OptionUids != null && req.OptionUids.Count > 0 ? req.OptionUids[0] : null);
                }
                else
                {
                    r.Cancelled = true;   // 非地区选择一律取消（本测试不关心其它入参）
                }
                return System.Threading.Tasks.Task.FromResult(r);
            }
        }

        /// <summary>
        /// 【DQ018 回归·2026-11-04】修复前：授予的「移动至相邻地区」能力不在卡模板里，
        /// <c>FindActivationAbility</c> 查不到 ⇒ <c>TryBeginActivationChoiceOnline</c> 返回 false ⇒
        /// 退化到同步 <c>ActivateAbility</c> 的 <c>areas[0]</c> 兜底（自动选第一个合法地区，玩家没得选）。
        /// 修复：两处查找函数均补查 <c>EffectEngine</c> 授权表 ⇒ 本断言应返回 true（服务端接管）。
        /// </summary>
        public void TestAreaStatic_DQ018授予能力被服务端接管路由()
        {
            var game = NewGame(areas: 3);
            string dq018 = PlantArea(game, LoadArea(Dq018Tres), 1);   // 本地区放槽位1（"地区2"），相邻=槽0/槽2
            var mover = OnField(game, Probe("TS_dq018_route"), 1, dq018);
            Assert.IsTrue(HasGrantedAbility(mover, "DQ018_G_MoveToAdjacentArea"), "本地区角色获得移动能力");
            var ability = FindEffect(LoadArea(Dq018Tres), "DQ018_A_AreaWideGrantedMoveAdjacent").GrantedAbility;

            // 用"取消"回包，避免后台接管流程实际改动局面（本测试只验证路由判定）
            var gw = new Dq018Gateway { CancelTarget = true };
            game.SetInputGateway(gw);

            bool routed = game.PlayerActionService.TryBeginActivationChoiceOnline(1, mover.UID, ability.EffectId, null, -1);
            Assert.IsTrue(routed, "授予的『移动至相邻地区』（NeedsAreaTarget）应被服务端接管，而非退化同步兜底自动选首区");
        }

        /// <summary>
        /// 【DQ018 回归·2026-11-04】接管后下发 <c>SelectTarget</c>，候选＝**相邻地区**（不含自身所在地区），
        /// 且玩家选定后角色真的移动到所选相邻地区（与 JC117 等地区选择 UI 同一窗口：场上高亮 + 点击）。
        /// </summary>
        public void TestAreaStatic_DQ018玩家选高亮相邻地区候选正确()
        {
            var game = NewGame(areas: 3);
            string dq018 = PlantArea(game, LoadArea(Dq018Tres), 1);
            var areas = Areas(game);
            var mover = OnField(game, Probe("TS_dq018_pick"), 1, dq018);
            Assert.IsTrue(HasGrantedAbility(mover, "DQ018_G_MoveToAdjacentArea"));
            var ability = FindEffect(LoadArea(Dq018Tres), "DQ018_A_AreaWideGrantedMoveAdjacent").GrantedAbility;

            PrepareActionWindow(game);

            var gw = new Dq018Gateway { TargetAreaAnswer = areas[2] };   // 玩家选"高亮的"槽2（而非自动首区）
            game.SetInputGateway(gw);

            bool ok = game.TurnManager.ActivateAbilityWithChoicesAsync(1, mover.UID, ability.EffectId, null, -1)
                .GetAwaiter().GetResult();
            Assert.IsTrue(ok, "接管流程应完成");

            var areaReq = gw.Requests.Find(r => r.RequestKind == ChoiceRequest.Kind.SelectTarget
                                                && r.OptionUids != null && r.OptionUids.Count > 0
                                                && r.OptionUids.Exists(u => areas.Contains(u)));
            Assert.IsNotNull(areaReq, "应下发一个地区选择请求（SelectTarget，候选为地区 UID）");
            Assert.AreEqual(2, areaReq.OptionUids.Count, "候选只有相邻两区，不多不少");
            Assert.IsTrue(areaReq.OptionUids.Contains(areas[0]), "候选含相邻地区（槽0）");
            Assert.IsTrue(areaReq.OptionUids.Contains(areas[2]), "候选含相邻地区（槽2）");
            Assert.IsFalse(areaReq.OptionUids.Contains(dq018), "候选不含角色自己所在的本地区（DQ018 地区）");

            // 入堆叠时锁定玩家所选地区，再让过结算 ⇒ 角色移动到所选相邻地区
            Assert.IsFalse(game.StackManager.IsEmpty, "激活已入堆叠");
            Assert.AreEqual(areas[2], game.StackManager.Top?.TargetAreaId, "入堆叠锁定**玩家所选**的相邻地区（非自动首区）");
            ResolveStack(game);
            Assert.AreEqual(areas[2], mover.ZoneDetailId, "角色移动到玩家所选的相邻地区");
            Assert.IsTrue(mover.IsTapped, "代价：横置本角色");
        }

        // ==================== ③ DQ022：本地区所有角色（双方）获得【灵体】 ====================

        public void TestAreaStatic_DQ022附属区仅正面角色获得灵体()
        {
            var game = NewGame(areas: 2);
            string area = PlantArea(game, LoadArea(Dq022Tres), 0);
            var resident = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ072"), 2);
            game.ZoneManager.AttachAndRegister(resident, null, area);
            var attachment = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("LC010"), 2);
            game.ZoneManager.AttachAndRegister(attachment, null, area);
            Assert.IsTrue(resident.HasKeyword("灵体"));
            Assert.IsFalse(attachment.HasKeyword("灵体"));
            game.CardManager.MoveCardToHand(resident);
            Assert.IsFalse(resident.HasKeyword("灵体"));
        }

        public void TestAreaStatic_DQ022本地区双方角色获得灵体()
        {
            var game = NewGame(areas: 2);
            string dq022 = PlantArea(game, LoadArea(Dq022Tres), 0);
            string other = Areas(game)[1];

            var mine = OnField(game, Probe("TS_dq022_mine"), 1, dq022);
            var foe = OnField(game, Probe("TS_dq022_foe"), 2, dq022);
            var outside = OnField(game, Probe("TS_dq022_out"), 1, other);

            Assert.IsTrue(mine.HasKeyword("灵体"), "本地区**本方**角色获得【灵体】");
            Assert.IsTrue(foe.HasKeyword("灵体"), "本地区**对手**角色也获得【灵体】（卡文『所有位于本地区的角色』）");
            Assert.IsFalse(outside.HasKeyword("灵体"), "其它地区的角色不获得");

            // 离开本地区 ⇒ 失去
            game.ZoneManager.MoveToArea(mine, other, 1);
            Assert.IsFalse(mine.HasKeyword("灵体"), "离开本地区后失去【灵体】");
        }
    }
}
