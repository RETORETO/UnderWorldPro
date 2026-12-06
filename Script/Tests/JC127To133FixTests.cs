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
    /// 【2026-11-01 用户实测四连修（JC127 / JC128 / JC130 / JC133）】
    ///
    /// ① **JC127**：打出后需要选地区时"地区没有高亮、点击无反馈、拖拽也无反馈"；
    ///    且"本地区时间标志"数量必须包含 地区自身 / 地区内角色 / 结附于地区的附属 / 结附于地区内角色的附属。
    /// ② **JC128**：以玩家为目标的效果被判"无合法目标无法使用"（打出时没有锁定目标玩家）。
    /// ③ **JC130**：弃手牌必须走 **CAT1**（提示窗 + 自己手牌高亮）。
    /// ④ **JC133**：选墓地角色必须走 **CAT2**（卡面选择窗）。
    /// 后端（分类与计数）由本套件锁定；③④ 的"窗"由 `ArenaOl` 按同一分类判定分流（见 `CardPickChannel`）。
    /// </summary>
    public class JC127To133FixTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 1207 };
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

        /// <summary>
        /// 把场上所有地区替换为**不带任何效果**的空白地区（保持原槽位编号与前移语义不变）。
        ///
        /// 【为什么需要】`SetupInitialAreas` 抓的是**真实地区卡**，其中部分（如 DQ009 上海）现在带
        /// `EffectTiming.AreaWinTrigger` 赢取效果。本套件验证的是 JC 卡自身纪律，若某用例在推堆叠时
        /// 顺带把地区打赢，地区效果会**反过来改写被测对象的区域**（实测：JC128 牺牲进墓地的角色被
        /// "墓地角色正面进场"带回场上 ⇒ 断言 Graveyard 失败）。
        /// 注意：安装网关时触发排序走网关异步路径（`_view` 桩不参与），所以只能从"场上没有带触发
        /// 的地区"入手隔离，靠 `SetTriggerView` 放弃是无效的。
        /// </summary>
        private static void ReplaceAreasWithBlank(GameInitializer game)
        {
            foreach (var uid in new List<string>(Areas(game)))
            {
                int slot = game.AreaManager.GetSlotIndex(uid);
                game.AreaManager.UnregisterArea(uid);
                var blank = new AreaCardData
                {
                    UID = "TS_blank_area_" + slot, CardName = "空白地区" + slot,
                    RequiredPower = 99,   // 本套件不验证地区赢取 ⇒ 抬高门槛，避免顺带触发
                    Category = CardCategory.Land, Score = 0,
                };
                var inst = game.CardManager.CreateCardInstance(blank, 1);
                inst.OwnerId = 1;
                inst.ControllerId = 1;
                game.AreaManager.RegisterArea(inst.UID, slot, inst);
            }
        }

        private static PlayerCardData Probe(string uid)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 1,
                CategoryFlag = CardCategory.Character, Defense = 3,
            };
            tmpl.SubCategories.Add("人类");
            tmpl._effectsInjected = true;
            return tmpl;
        }

        // ==================== ① JC127：时间标志计数范围（四个来源） ====================

        /// <summary>
        /// 用户口径：JC127「该地区有三个或更多时间标志」＝数 **地区的 / 地区内角色的 /
        /// 结附于地区的附属的 / 结附于地区内角色的附属的** 时间标志之和。
        /// </summary>
        public void TestFix_JC127时间标志计数含地区自身与四类来源()
        {
            var game = NewGame();
            string area = Areas(game)[0];

            // ① 地区自身：地区卡实例（UID ＝ 地区 UID）
            var areaCard = game.CardManager.GetInstance(area);
            Assert.IsNotNull(areaCard, "地区卡实例应可按地区 UID 取到");
            game.CardManager.AddCounter(areaCard, "时间标志", 1);

            // ② 地区内角色
            var role = game.CardManager.CreateCardInstance(Probe("TS_127_role"), 1);
            game.ZoneManager.MoveToArea(role, area, 1);
            game.CardManager.AddCounter(role, "时间标志", 1);

            // ③ 结附于地区的附属（AttachedTo == null）
            var areaAtt = game.CardManager.CreateCardInstance(Load("JC048_zuzhoushalou"), 1);
            game.ZoneManager.AttachAndRegister(areaAtt, null, area);
            game.CardManager.AddCounter(areaAtt, "时间标志", 1);

            // ④ 结附于"地区内角色"的附属
            var roleAtt = game.CardManager.CreateCardInstance(Load("JC048_zuzhoushalou"), 1);
            game.ZoneManager.AttachAndRegister(roleAtt, role, area);
            game.CardManager.AddCounter(roleAtt, "时间标志", 1);

            int total = EffectValueResolver.CountMarkersInArea(area, "时间标志", game.CardManager);
            Assert.AreEqual(4, total,
                "四类来源各 1 个 ⇒ 合计 4（地区自身 / 地区内角色 / 结附地区的附属 / 结附地区内角色的附属）");

            // 条件谓词与动态值共用同一实现：≥3 应成立
            Assert.IsTrue(EffectEngine.Instance.EvaluateCondition("AreaMarkerAtLeast", role, role, role,
                triggeringPlayerId: 1, triggeringAreaId: area, param: "时间标志,3"),
                "`AreaMarkerAtLeast(时间标志,3)` 应满足（计数含地区自身）");
            Assert.IsFalse(EffectEngine.Instance.EvaluateCondition("AreaMarkerAtLeast", role, role, role,
                triggeringPlayerId: 1, triggeringAreaId: area, param: "时间标志,5"),
                "门槛 5 不满足（合计 4）");
        }

        /// <summary>给某玩家若干"忠诚全满足"的资产（费用来源 + 九色五域，避免被忠诚门禁挡住）。</summary>
        private static void GiveLoyaltyAssets(GameInitializer game, int playerId, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var tmpl = Probe("TS_fix_asset_" + playerId + "_" + i);
                tmpl.CategoryFlag = CardCategory.Attachment;
                tmpl.Defense = -1;
                foreach (CardColor c in System.Enum.GetValues<CardColor>()) tmpl.Colors.Add(c);
                foreach (MagicDomain dm in System.Enum.GetValues<MagicDomain>()) tmpl.MagicDomains.Add(dm);
                var asset = game.CardManager.CreateCardInstance(tmpl, playerId);
                game.ZoneManager.MoveToAsset(asset, playerId);
            }
        }

        /// <summary>
        /// 【记录型网关】按既有 `AutoAnswerGateway` 的口径自动应答，并额外记录"每个请求到达时已经推过几次快照"。
        /// 用来锁"发请求**之前**必须先把状态推给客户端"这条时序纪律（JC130 抽牌后弃牌）。
        /// </summary>
        private sealed class CountingGateway : Script.Net.IInputGateway
        {
            public readonly List<Script.Net.ChoiceRequest> Requests = new List<Script.Net.ChoiceRequest>();
            private readonly System.Collections.Generic.Dictionary<Script.Net.ChoiceRequest, int> _settlementsAtAsk
                = new System.Collections.Generic.Dictionary<Script.Net.ChoiceRequest, int>();
            public int NumberAnswer;
            public string PreferUid;
            public System.Func<int> SettlementCount = () => 0;

            public int SettlementsAtAskOf(Script.Net.ChoiceRequest req)
                => req != null && _settlementsAtAsk.TryGetValue(req, out int n) ? n : -1;

            public Script.Net.ChoiceRequest LastOf(Script.Net.ChoiceRequest.Kind kind)
            {
                for (int i = Requests.Count - 1; i >= 0; i--)
                    if (Requests[i] != null && Requests[i].RequestKind == kind) return Requests[i];
                return null;
            }

            public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(int playerId,
                Script.Net.ChoiceRequest req)
            {
                Requests.Add(req);
                _settlementsAtAsk[req] = SettlementCount();
                var r = new Script.Net.ChoiceResult { RequestId = req?.RequestId };
                switch (req?.RequestKind)
                {
                    case Script.Net.ChoiceRequest.Kind.NumberInput:
                        r.SelectedAmounts.Add(NumberAnswer);
                        break;
                    case Script.Net.ChoiceRequest.Kind.SelectEffectMode:
                        r.SelectedIndices.Add(0);
                        break;
                    case Script.Net.ChoiceRequest.Kind.SelectTriggerOrder:
                        for (int i = 0; i < (req.OptionUids?.Count ?? 0); i++) r.SelectedIndices.Add(i);
                        break;
                    case Script.Net.ChoiceRequest.Kind.ConfirmTargets:
                        r.Confirmed = true;
                        break;
                    default:
                        if (!string.IsNullOrEmpty(PreferUid) && (req?.OptionUids?.Contains(PreferUid) ?? false))
                            r.SelectedUid = PreferUid;
                        else if (req?.OptionUids != null && req.OptionUids.Count > 0)
                            r.SelectedUid = req.OptionUids[0];
                        break;
                }
                return System.Threading.Tasks.Task.FromResult(r);
            }
        }

        // ==================== ② JC128：打出时锁定目标玩家 ====================

        /// <summary>
        /// JC128「选择目标敌方玩家」：打出时服务端必须锁定目标玩家并写进堆叠条目
        /// （`StackEntry.TargetPlayerId`），否则结算时判"无合法目标"整条失效。
        /// </summary>
        /// <summary>推进到 P1 的行动步骤且持优先权（A 档打出的前置条件）。</summary>
        private static void AdvanceToMyActionStep(GameInitializer game, int playerId = 1, int maxPasses = 120)
        {
            for (int i = 0; i < maxPasses; i++)
            {
                bool ready = (game.TurnManager.CurrentPhase == global::TurnManager.TurnPhase.ActionFirst
                              || game.TurnManager.CurrentPhase == global::TurnManager.TurnPhase.ActionSecond)
                             && game.TurnManager.PriorityPlayerId == playerId
                             && game.StackManager.IsEmpty;
                if (ready) return;
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
            }
        }

        public void TestFix_JC128打出时锁定目标玩家()
        {
            var game = NewGame();
            var tmpl = Load("JC128_tizuiyang");
            Assert.IsNotNull(tmpl, "JC128 模板应可加载");

            // 探针：把 JC128 放进 P1 手牌，并给足资产（费用来源）
            var card = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToHand(card, 1);
            GiveLoyaltyAssets(game, 1, 4);

            AdvanceToMyActionStep(game);   // A 档打出：需在自己的行动步骤且持优先权
            bool played = game.TurnManager.PlayCard(1, card.UID, null, null);
            Assert.IsTrue(played,
                $"JC128 应能打出（阶段={game.TurnManager.CurrentPhase} 优先权={game.TurnManager.PriorityPlayerId} "
                + $"费用={tmpl.Cost} 可用={game.PlayerManager.GetAvailableMana(1)}）");
            Assert.AreEqual(1, game.StackManager.Entries.Count, "JC128 已入堆叠");
            Assert.AreEqual(2, game.StackManager.Entries[0].TargetPlayerId,
                "堆叠条目必须锁定目标玩家＝敌方（玩家2），供结算时 `BribeOrSacrifice` 使用");
        }

        /// <summary>
        /// 【2026-11-01 用户实测·JC128 联机"选择牺牲角色后，角色进墓地但 UI 不刷新"】
        /// 场景：目标玩家有 3 个势力标志（够付）→ 问他"移除标志 or 改为牺牲"（选"改为牺牲"）→ 他自选一个角色牺牲。
        /// 纪律：牺牲**落地即刻**必须推一次服务端快照（`NotifyResolutionSettled`），否则客户端看不到墓地变化
        /// （`UiNotificationBus.NotifyVisualDirty` 在本工程没有订阅方）。
        /// </summary>
        public void TestFix_JC128牺牲落地后立刻推快照()
        {
            var game = NewGame();
            ReplaceAreasWithBlank(game);   // 隔离地区卡赢取触发（见助手注释）
            var gw = TestGateway.InstallAny(game, new CountingGateway());
            gw.NumberAnswer = 0;               // 0 ⇒ 不付标志 ⇒ 改为牺牲
            int settlements = 0;
            game.TurnManager.OnAsyncSettlementCompleted += () => settlements++;
            gw.SettlementCount = () => settlements;

            string area = Areas(game)[0];
            var victim = game.CardManager.CreateCardInstance(Probe("TS_128_victim"), 2);
            game.ZoneManager.MoveToArea(victim, area, 2);
            game.AreaManager.AddPowerMark(area, 2, 3);   // 够付 3 ⇒ 会先问"付标志 or 牺牲"
            gw.PreferUid = victim.UID;                   // 牺牲选它

            var tmpl = Load("JC128_tizuiyang");
            var card = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToHand(card, 1);
            GiveLoyaltyAssets(game, 1, 4);
            AdvanceToMyActionStep(game);
            Assert.IsTrue(game.TurnManager.PlayCard(1, card.UID, null, null), "前置：JC128 能打出");

            // 让过两次 → 结算（0/1 窗与牺牲取目标都由网关自动应答）
            for (int i = 0; i < 6 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);

            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone, "选了『改为牺牲』⇒ 该角色进墓地");
            var ask = gw.LastOf(Script.Net.ChoiceRequest.Kind.SelectTarget);
            Assert.IsNotNull(ask, "应下发『选择牺牲角色』请求");
            Assert.IsTrue(settlements > gw.SettlementsAtAskOf(ask),
                "牺牲落地后必须**推一次新快照**（发请求时还没推，落地后必须补推）⇒ 客户端才会看到墓地变化");
        }

        // ==================== ③ JC130：自己手牌 ⇒ CAT1 ====================

        /// <summary>用户口径："JC130 丢弃手牌需要弹出 CAT1"＝候选全是**自己手牌** ⇒ 场上手牌高亮（`FieldClick`）。</summary>
        public void TestFix_JC130弃手牌候选走CAT1()
        {
            var game = NewGame();
            var handCards = new List<CardInstance>();
            for (int i = 0; i < 3; i++)
            {
                var c = game.CardManager.CreateCardInstance(Probe("TS_130_hand" + i), 1);
                game.ZoneManager.MoveToHand(c, 1);
                handCards.Add(c);
            }

            Assert.AreEqual(Script.UI.CardPickChannelKind.FieldClick, Script.UI.CardPickChannel.Classify(handCards, 1),
                "候选全是自己手牌 ⇒ 走 CAT1（提示窗 + 手牌高亮 + 左键点选），不是卡面网格窗");
            // 对照：含对手手牌 ⇒ CAT2
            var enemyHand = game.CardManager.CreateCardInstance(Probe("TS_130_enemy"), 2);
            game.ZoneManager.MoveToHand(enemyHand, 2);
            var mixed = new List<CardInstance>(handCards) { enemyHand };
            Assert.AreEqual(Script.UI.CardPickChannelKind.Window, Script.UI.CardPickChannel.Classify(mixed, 1),
                "含对手手牌 ⇒ CAT2（卡面选择窗）");
        }

        // ==================== ④ JC133：墓地角色 ⇒ CAT2 ====================

        /// <summary>用户口径："JC133 选择墓地角色需要弹出 CAT2"＝墓地牌不在场上、点不到 ⇒ 必须走卡面选择窗。</summary>
        public void TestFix_JC133选墓地角色走CAT2()
        {
            var game = NewGame();
            var dead = game.CardManager.CreateCardInstance(Probe("TS_133_dead"), 1);
            game.ZoneManager.MoveToGraveyard(dead, 1);

            Assert.AreEqual(Script.UI.CardPickChannelKind.Window, Script.UI.CardPickChannel.Classify(new List<CardInstance> { dead }, 1),
                "墓地里的角色牌 ⇒ CAT2（卡面选择窗），不能走场上点选");

            // 服务端侧：多目标槽的"你墓地中的角色牌"槽不得标成"场上可见"（否则客户端会去场上找）
            var tmpl = Load("JC133_caokongsishi");
            Assert.IsNotNull(tmpl, "JC133 模板应可加载");
            var effect = MultiTargetSlots.FindMultiTargetEffect(tmpl, EffectTiming.OnSorceryCast);
            Assert.IsNotNull(effect, "JC133 应是多目标槽位卡");
            var slot = MultiTargetSlots.CollectSlot(effect, 1, 1, new List<TargetChoice>(),
                game.ZoneManager, game.CardManager, game.PlayerManager, null, game.AreaManager);
            Assert.IsFalse(slot.FieldVisible, "墓地卡槽不得标成『场上可见』（客户端据此走卡面选择窗）");
            Assert.IsTrue(slot.Cards.Count >= 1, "墓地角色牌应出现在候选里");
        }

        // ==================== ⑥ JC130：发弃牌请求前必须先推快照 ====================

        /// <summary>
        /// 【2026-11-01 用户实测·JC130 联机"抽 2 后要等一会才能选中新抽的两张"】
        /// 时序纪律：**先推快照、再发"选一张手牌"请求**。否则窗口已打开、而新抓的两张牌还没到客户端
        /// （客户端靠快照重建手牌 UI）⇒ 玩家点不到，只能等下一次快照。
        /// </summary>
        public void TestFix_JC130发弃牌请求前已推快照()
        {
            var game = NewGame();
            var gw = TestGateway.InstallAny(game, new CountingGateway());
            int settlements = 0;
            game.TurnManager.OnAsyncSettlementCompleted += () => settlements++;
            gw.SettlementCount = () => settlements;

            var tmpl = Load("JC130_shenruyanjiu");
            var card = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToHand(card, 1);
            GiveLoyaltyAssets(game, 1, 4);
            AdvanceToMyActionStep(game);
            Assert.IsTrue(game.TurnManager.PlayCard(1, card.UID, null, null), "前置：JC130 能打出");

            for (int i = 0; i < 6 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);

            var ask = gw.LastOf(Script.Net.ChoiceRequest.Kind.SelectHandCard);
            Assert.IsNotNull(ask, "弃一张手牌必须下发 `SelectHandCard` 请求（客户端据此走 CAT1 手牌高亮）");
            Assert.IsTrue(gw.SettlementsAtAskOf(ask) >= 1,
                "下发弃牌请求**之前**必须已推过快照（否则刚抽到的两张还没到客户端，玩家点不到）");
            Assert.IsTrue(ask.OptionUids != null && ask.OptionUids.Count >= 1, "候选应含手牌");
        }
    }
}
