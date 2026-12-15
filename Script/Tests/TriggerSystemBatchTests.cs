using System.Collections.Generic;
using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【触发系统·收集粒度 / 开窗时机】2026-10-31 用户三例实测的回归锚点：
    ///
    ///  ① **JC105 在场时多只灵体同时被 JC050 消灭 → 只收集到一条触发**
    ///     根因：群体动作逐目标唤醒死亡事件，每次死亡都**立刻**派发一个触发阶段；异步路径
    ///     `RunTriggerPhaseAsync` 是 fire-and-forget ⇒ 第一个阶段还在等玩家排序/取目标/支付，
    ///     第二个阶段又开了窗（客户端只处理得了一个），另一条触发被吞。
    ///     口径：群体/多目标动作是"同一动作内同时发生"⇒ 收集**合成一批**，动作结束后**只开一个排序窗**；
    ///     且任何时刻只允许一个触发阶段在飞（在飞期间的收集进缓冲区，阶段结束后作为下一阶段开）。
    ///
    ///  ② **2 张 JC110 被封印却触发 4 次"被封印"效果**
    ///     根因：`OnSealed` 被当作"旁观事件"全表扫描 ⇒ 封印区里**已经封好**的卡在别人被封印时被重复收集
    ///     （n 张会累加成 1+2+…+n 次）。卡文是「当**此卡**被封印在…」，属**自身**语义
    ///     （与 EnterTrigger/UncoverTrigger/OnLatent/OnMove 同一判据：`card == ctx.SourceCard`）。
    ///
    ///  ③ **JC119 的死亡触发免费打出的牌进入堆叠后界面不刷新**
    ///     根因：免费打出的 `PlayCard` 跑在**决策回包的异步续算**里，既不属于"意图流程结束"
    ///     也不经过引擎链收尾 ⇒ 服务端不下发快照。口径：状态落地即 `NotifyResolutionSettled()`。
    /// </summary>
    public class TriggerSystemBatchTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 110 };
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

        private static PlayerCardData Probe(string uid, string inherentKeyword = null,
            CardCategory category = CardCategory.Character)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0,
                CategoryFlag = category, Defense = category == CardCategory.Character ? 3 : -1,
            };
            if (inherentKeyword != null)
            {
                tmpl.EffectDataList.Add(new EffectData
                {
                    EffectId = uid + "_inherent",
                    Timing = EffectTiming.Continuous,
                    ContinuousPrereq = "常驻",
                    ContinuousEffect = $"关键字：{inherentKeyword}",
                    ContinuousGrants = new Array<EffectGrant>
                    {
                        new EffectGrant { Kind = "Keyword", Value = inherentKeyword, Amount = 1 },
                    },
                    Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                });
            }
            tmpl._effectsInjected = true;
            return tmpl;
        }

        /// <summary>给某玩家若干资产（可用费用＝资产区未横置卡数）。</summary>
        private static void GiveAssets(GameInitializer game, int playerId, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var asset = game.CardManager.CreateCardInstance(
                    Probe($"TS_tb_asset_{playerId}_{i}", category: CardCategory.Attachment), playerId);
                game.ZoneManager.MoveToAsset(asset, playerId);
            }
        }

        private static int CountStackFrom(GameInitializer game, string cardUid)
        {
            int n = 0;
            foreach (var e in game.StackManager.Entries)
                if (e != null && e.SourceCardUid == cardUid) n++;
            return n;
        }

        private static int CountTrigger(GameInitializer game, CardInstance listener, string effectId)
        {
            int count = 0;
            foreach (var entry in game.StackManager.Entries)
                if (entry.SourceCardUid == listener.UID
                    && (entry.EffectDataEffect ?? entry.StackEffect?.EffectDataRef)?.EffectId == effectId)
                    count++;
            return count;
        }

        private static CardInstance DeployHidden(GameInitializer game, string cardId)
        {
            var card = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId(cardId), 1);
            game.ZoneManager.MoveToHand(card, 1);
            BtFixture.Action(game);
            Assert.IsTrue(game.TurnManager.DeployCovert(1, card.UID, JzWmFixture.Area(game)), cardId + " 应能秘密派遣");
            Assert.IsTrue(card.IsCovert, cardId);
            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, cardId);
            return card;
        }

        [Scenario("SCN-R187-ENTER")]
        public void Test进场监听_秘密派遣不读正面_现身只触发一次()
        {
            foreach (var (id, entrant, owner, effectId) in new[]
            {
                ("JZ003", "JC001", 2, "JZ003_2_EnemyNonHumanEntersPayFlicker"),
                ("LC002", "JC010", 2, "LC002_4_FreeRevealOnBigEnemyEnter"),
                ("XQ026", "JC031", 2, "XQ026_B_AmbushNamedCharacter"),
                ("XQ005", "JC031", 1, "XQ005_1_AllyMageEnterTapCharacter"),
                ("XG013", "JC042", 1, "XG013_1_TimeCounterOnOtherCultistEnter"),
                ("CQ029", "JC010", 1, "CQ029_4_BarrierOnOtherUniqueAllyEnter"),
                ("BQ004", "JC100", 1, "BQ004_1_SealStarAndDrawOnDreamEnter"),
            })
            {
                var game = BtFixture.Game();
                var listener = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId(id), owner);
                if (id == "XQ026")
                    game.ZoneManager.AttachAndRegister(listener, CouncilMarks.GetCouncil(game.ZoneManager, owner));
                else
                {
                    if (id == "LC002") listener.SetCovert(true);
                    game.ZoneManager.MoveToArea(listener, JzWmFixture.Area(game), owner);
                }
                JzWmFixture.Settle(game);
                listener.ResetAbilityUsesThisTurn();
                if (id == "XQ026") listener.NamedCardName = ChoiceSpecTextSource.LoadByCardId(entrant).CardName;
                if (id == "XG013") CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret);

                var card = DeployHidden(game, entrant);
                Assert.AreEqual(0, CountTrigger(game, listener, effectId), id + " 不得用暗藏者的正面触发");
                Assert.IsTrue(game.CardManager.RevealCard(card), id + " 对照牌应能现身");
                Assert.AreEqual(1, CountTrigger(game, listener, effectId), id + " 正面进场应正常触发一次");
                if (id == "XQ026")
                {
                    JzWmFixture.Settle(game);
                    Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "同名角色现身后才消灭");
                }
            }
        }

        [Scenario("SCN-R187-PLACEMENT")]
        public void Test进场监听_JZ071不把JC092暗藏放置的JZ072视作式神角色()
        {
            var game = BtFixture.Game();
            string area = JzWmFixture.Area(game);
            var mage = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JC031"), 1);
            game.ZoneManager.MoveToAsset(mage, 1);
            var spell = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JC092"), 1);
            game.ZoneManager.MoveToHand(spell, 1);
            var shiki = BtFixture.Grave(game, ChoiceSpecTextSource.LoadByCardId("JZ072"));
            var listener = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("JZ071"));
            JzWmFixture.Settle(game);
            BtFixture.Action(game);
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID,
                multiChoices: new[] { TargetChoice.Area(area), TargetChoice.Card(shiki.UID) }));
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.AreEqual(CardZone.AreaZone, shiki.CurrentZone);
            Assert.IsTrue(shiki.IsCovert);
            const string effectId = "JZ071_3_ShikigamiPredictAndSeal";
            Assert.AreEqual(0, CountTrigger(game, listener, effectId), "公开牌被效果暗藏放置也不能按正面触发");
            var faceUp = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ072"), 1);
            game.ZoneManager.AttachAndRegister(faceUp, null, area);
            Assert.AreEqual(1, CountTrigger(game, listener, effectId), "正面地区附属兼角色正常触发");
        }

        [Scenario("SCN-R187-DEATH")]
        public void Test死亡监听_按死亡前身份判断角色_不读取暗藏者正面()
        {
            foreach (var (id, victimId, owner, effectId) in new[]
            {
                ("BQ085", "JC001", 1, "BQ085_2_ReturnGhoulOnFriendlyDeath"),
                ("BQ086", "JC001", 1, "BQ086_2_LocalFriendlyDeathEnemySacrifice"),
                ("BQ094", "JC001", 1, "BQ094_2_ForcedPlaceTokenOnLocalAllyDied"),
                ("JZ015", "JC022", 1, "JZ015_2_WinterCourtFairyDeathDraw"),
                ("JZ034", "JC001", 1, "JZ034_2_PlaceMarkOnDestroyedAreaOnOtherDeath"),
                ("WM035", "JZ031", 1, "WM035_3_AllyHostDiedDraw"),
                ("XG007", "JC001", 2, "XG007_3_EnemyLocalDeathDraw"),
                ("XG027", "JC001", 2, "XG027_3_PaidGraveyardEntry"),
            })
            foreach (bool reveal in new[] { false, true })
            {
                var game = BtFixture.Game();
                string area = JzWmFixture.Area(game);
                if (id == "JZ015")
                {
                    game.EffectEngine.ReplaceCouncil(1, ChoiceSpecTextSource.LoadCouncilByCardId("MSJZ02"));
                    game.CardManager.TransformCard(CouncilMarks.GetCouncil(game.ZoneManager, 1));
                }
                if (id == "BQ085") BtFixture.Grave(game, ChoiceSpecTextSource.LoadByCardId("BQ079"));
                var listener = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId(id), owner);
                if (id == "BQ094") game.ZoneManager.AttachAndRegister(listener, null, area);
                else if (id == "XG027") game.ZoneManager.MoveToGraveyard(listener, owner);
                else game.ZoneManager.MoveToArea(listener, area, owner);
                JzWmFixture.Settle(game);
                if (id == "JZ034") game.AreaManager.AddDestroyMark(area);

                var victim = DeployHidden(game, victimId);
                if (reveal) Assert.IsTrue(game.CardManager.RevealCard(victim), id);
                JzWmFixture.Settle(game);
                Assert.AreEqual(!reveal, victim.IsCovert, id + " 消灭前朝向");
                Assert.AreEqual(CardZone.AreaZone, victim.CurrentZone, id);
                game.CardManager.DestroyInstance(victim);
                Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone, id);
                Assert.AreEqual(reveal ? 1 : 0, CountTrigger(game, listener, effectId),
                    $"{id} 只应对死亡前正面的 {victimId} 收集一次角色死亡触发，现身={reveal}");
            }
        }

        /// <summary>按"候选里有没有偏好 uid"回答一个挂起请求（取牌类）。</summary>
        private static void AnswerPick(PendingGateway gw, int index, string preferUid)
        {
            var req = gw.PendingRequestAt(index);
            var opts = req?.OptionUids;
            string pick = opts != null && opts.Contains(preferUid)
                ? preferUid
                : (opts != null && opts.Count > 0 ? opts[0] : "");
            gw.AnswerAt(index, pick);
        }

        // ==================== ① 群体消灭多只灵体：JC105 每条都要收集，且同一窗排序 ====================

        /// <summary>
        /// 【B-JC105-2】用户实测："JC105 在场时多个灵体同时被 JC050 消灭，只收集了一个 JC105 的触发"。
        /// 防住它的是"触发阶段串行化 + 群体动作同批开窗"（见 `TurnManager.BeginTriggerBatch`）。
        /// </summary>
        public void TestBatch_群体消灭多只灵体_JC105触发全部收集且只开一个排序窗()
        {
            var game = NewGame();
            string area = Areas(game)[0];
            GiveAssets(game, 1, 8);      // 两次"支付 2"要够

            var lord = game.CardManager.CreateCardInstance(Load("JC105_emenglingzhu"), 1);
            game.ZoneManager.MoveToArea(lord, area, 1);
            var host = game.CardManager.CreateCardInstance(Probe("TS_tb_host"), 1);
            game.ZoneManager.MoveToArea(host, area, 1);
            var s1 = game.CardManager.CreateCardInstance(Probe("TS_tb_sp1", "灵体"), 1);
            game.ZoneManager.MoveToArea(s1, area, 1);
            var s2 = game.CardManager.CreateCardInstance(Probe("TS_tb_sp2", "灵体"), 1);
            game.ZoneManager.MoveToArea(s2, area, 1);

            // 真实异步网关（挂起式）：模拟"服务端发请求 → 等玩家点窗"，这是缺陷能暴露的前提
            var gw = TestGateway.InstallAny(game, new PendingGateway());

            var mass = new EffectData
            {
                EffectId = "TS_tb_mass",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character, MassMode = MassMode.AllInArea, NeedsSelection = false,
                    IncludeCovert = true,
                },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Destroy } },
            };

            EffectEngine.Instance.ResolveEffect(mass, lord, null, area);

            Assert.AreEqual(CardZone.Graveyard, s1.CurrentZone, "前置：灵体1 已被消灭");
            Assert.AreEqual(CardZone.Graveyard, s2.CurrentZone, "前置：灵体2 已被消灭");

            // 排序窗只开过一次、且两条触发都在同一个窗里（旧实现：开两次、每次 1 条，且第二窗把第一窗顶掉）
            int orderRequests = gw.CountOf(Script.Net.ChoiceRequest.Kind.SelectTriggerOrder);
            Assert.AreEqual(1, orderRequests, "同一群体动作内的死亡触发应**只开一个**排序窗");
            Assert.AreEqual(2, LastOrderOptionCount(gw),
                "两条 JC105 触发必须在**同一个**排序窗里（各死一张灵体 → 各一条）");
            Assert.IsTrue(gw.PendingCount <= 1,
                $"同一时刻只允许一个触发阶段在飞（实际挂起请求数={gw.PendingCount}）");

            // 逐条作答：支付 2 → 选封印宿主
            int guard = 0;
            while (gw.PendingCount > 0 && guard++ < 20)
            {
                var req = gw.PendingRequestAt(0);
                if (req.RequestKind == Script.Net.ChoiceRequest.Kind.ForceChoice)
                    gw.AnswerAt(0, req.OptionUids != null && req.OptionUids.Count > 0 ? req.OptionUids[0] : "");
                else
                    AnswerPick(gw, 0, host.UID);
            }

            Assert.AreEqual(2, CountStackFrom(game, lord.UID),
                "两只灵体各应收集一条 JC105 死亡触发（旧实现只剩 1 条）");
        }

        // ==================== ② 两张 JC110 被封印：只应各触发一次 ====================

        /// <summary>【B-JC110-2】用户实测：2 张 JC110 被封印却触发 4 次（`OnSealed` 被当成旁观事件全表扫描）。</summary>
        [Scenario("SCN-JC110-2-NORMAL")]
        public void TestSeal_两张JC110被封印_只触发两次()
        {
            var game = NewGame();
            string area = Areas(game)[0];

            var lord = game.CardManager.CreateCardInstance(Load("JC105_emenglingzhu"), 1);
            game.ZoneManager.MoveToArea(lord, area, 1);

            var gw = TestGateway.InstallAny(game, new PendingGateway());

            var c1 = game.CardManager.CreateCardInstance(Load("JC110_xianrendelvdi"), 1);
            game.ZoneManager.MoveToHand(c1, 1);
            var c2 = game.CardManager.CreateCardInstance(Load("JC110_xianrendelvdi"), 1);
            game.ZoneManager.MoveToHand(c2, 1);

            game.TurnManager.SealCard(c1, lord);
            Drain(gw, lord);
            int afterFirst = CountEntriesInOrderWindows(gw);

            game.TurnManager.SealCard(c2, lord);
            Drain(gw, lord);
            int afterSecond = CountEntriesInOrderWindows(gw);

            Assert.AreEqual(1, afterFirst, "第 1 张 JC110 被封印 → 只应触发 1 次");
            Assert.AreEqual(2, afterSecond,
                "第 2 张 JC110 被封印 → 只应**再加 1 次**（旧实现会把已封好的第 1 张也重新收集一次，共 3 次）");
        }

        /// <summary>单独验证"别人被封印时，已封好的 JC110 不应再次触发"（负例，直击根因【B-JC110-2】）。</summary>
        public void TestSeal_别人被封印不重复触发已封印的JC110()
        {
            var game = NewGame();
            string area = Areas(game)[0];

            var lord = game.CardManager.CreateCardInstance(Load("JC105_emenglingzhu"), 1);
            game.ZoneManager.MoveToArea(lord, area, 1);
            var otherHost = game.CardManager.CreateCardInstance(Probe("TS_tb_otherhost"), 1);
            game.ZoneManager.MoveToArea(otherHost, area, 1);

            var gw = TestGateway.InstallAny(game, new PendingGateway());

            var c1 = game.CardManager.CreateCardInstance(Load("JC110_xianrendelvdi"), 1);
            game.ZoneManager.MoveToHand(c1, 1);
            game.TurnManager.SealCard(c1, lord);
            Drain(gw, lord);
            int baseline = CountEntriesInOrderWindows(gw);
            Assert.AreEqual(1, baseline, "前置：JC110 自己被封印 → 1 次");

            // 另一张**不相干**的牌被封印到另一个宿主上：不得把已封好的 JC110 再收集一次
            var plain = game.CardManager.CreateCardInstance(
                Probe("TS_tb_plain", category: CardCategory.Attachment), 1);
            game.ZoneManager.MoveToHand(plain, 1);
            game.TurnManager.SealCard(plain, otherHost);
            Drain(gw, lord);

            Assert.AreEqual(baseline, CountEntriesInOrderWindows(gw),
                "别人被封印 ⇒ 已封印的 JC110 不得重复触发（OnSealed 是**自身**语义）");
        }

        /// <summary>触发排序窗里出现过的条目总数（= 历次收集的触发条数）。</summary>
        private static int CountEntriesInOrderWindows(PendingGateway gw)
        {
            int n = 0;
            foreach (var r in gw.Requests)
                if (r != null && r.RequestKind == Script.Net.ChoiceRequest.Kind.SelectTriggerOrder)
                    n += r.OptionUids?.Count ?? 0;
            return n;
        }

        /// <summary>最后一次触发排序窗的候选条目数。</summary>
        private static int LastOrderOptionCount(PendingGateway gw)
        {
            for (int i = gw.Requests.Count - 1; i >= 0; i--)
            {
                var r = gw.Requests[i];
                if (r != null && r.RequestKind == Script.Net.ChoiceRequest.Kind.SelectTriggerOrder)
                    return r.OptionUids?.Count ?? 0;
            }
            return -1;
        }

        private static void Drain(PendingGateway gw, CardInstance host)
        {
            int guard = 0;
            while (gw.PendingCount > 0 && guard++ < 20)
            {
                var req = gw.PendingRequestAt(0);
                if (req.RequestKind == Script.Net.ChoiceRequest.Kind.ForceChoice)
                    gw.AnswerAt(0, req.OptionUids != null && req.OptionUids.Count > 0 ? req.OptionUids[0] : "");
                else
                    AnswerPick(gw, 0, host.UID);
            }
        }

        // ==================== ③ JC119：免费打出落地后必须下发快照 ====================

        /// <summary>
        /// 【B-JC119-3】用户实测："JC119 的死亡触发免费打出的牌进入堆叠，界面没有刷新"。
        /// 断言口径（服务端视角，等价于"客户端能不能看到"）：最后一次 `OnAsyncSettlementCompleted`
        /// （＝`MatchHost` 据此 `PushSnapshot`）必须发生在**最终入堆叠之后**。
        /// </summary>
        public void TestKeeper_免费打出落地后应通知下发快照()
        {
            var game = NewGame(1);
            string area = Areas(game)[0];

            var keeper = game.CardManager.CreateCardInstance(Load("JC119_shoumiren"), 1);
            game.ZoneManager.MoveToArea(keeper, area, 1);
            var sealedCard = game.CardManager.CreateCardInstance(Probe("TS_tb_sealed"), 1);
            sealedCard.PlayerTemplate.Cost = 9;                 // 9 费：免费打出才可能成立
            game.ZoneManager.MoveToHand(sealedCard, 1);
            game.TurnManager.SealCard(sealedCard, keeper, faceDown: true);

            var gw = TestGateway.InstallAny(game, new PendingGateway());
            var stackSizesAtNotify = new List<int>();
            // 【断言口径】记录"通知下发快照"时，那张**免费打出的牌是否已在堆叠区**：
            // 用户报障就是"牌进了堆叠但界面没刷新"，等价于"入堆叠之后服务端没有下发过快照"。
            int notifiedWhileFreePlayOnStack = 0;
            game.TurnManager.OnAsyncSettlementCompleted += () =>
            {
                stackSizesAtNotify.Add(game.StackManager.Entries.Count);
                if (sealedCard.CurrentZone == CardZone.Stack) notifiedWhileFreePlayOnStack++;
            };

            game.CardManager.DestroyInstance(keeper);

            // 驱动整条链：作答 → 让过结栈 → 再作答（选封印牌、选目标）… 直到堆叠清空且无挂起请求
            int guard = 0;
            while (guard++ < 40)
            {
                bool acted = false;
                while (gw.PendingCount > 0 && guard++ < 40)
                {
                    var req = gw.PendingRequestAt(0);
                    GD.Print($"[TriggerBatch·JC119] 挂起请求 kind={req.RequestKind} prompt={req.Prompt}");
                    AnswerPick(gw, 0, sealedCard.UID);
                    acted = true;
                }
                if (!game.StackManager.IsEmpty)
                {
                    game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
                    acted = true;
                }
                if (!acted) break;
            }

            GD.Print($"[TriggerBatch·JC119] 结束 stack={game.StackManager.Entries.Count}，" +
                     $"notify→堆叠规模={string.Join(",", stackSizesAtNotify)}，" +
                     $"『免费打出的牌在堆叠时通知过』={notifiedWhileFreePlayOnStack} 次");

            Assert.IsTrue(notifiedWhileFreePlayOnStack > 0,
                "免费打出的牌进入堆叠后**必须**通知下发一次快照（否则客户端仍显示它在手牌／堆叠区空着 —— 用户实测『没刷新』）");
        }
    }
}
