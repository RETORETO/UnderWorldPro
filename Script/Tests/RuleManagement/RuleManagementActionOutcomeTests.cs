using System.Collections.Generic;
using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Data.Effects.Contracts;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【S05】动作**真实结果**与从属失败（`ACTION.COMPLETION`）。
    ///
    /// <para>修的是 J02／J03／Q07：</para>
    ///  · `Draw` 把 `DrawCardsForPlayer` 的回执丢掉，四条早退（无来源／谁解析为空／无 TurnManager／抓牌被持续规则禁止）
    ///    只 `break` 不置失败位 ⇒ **"抓 N 张，然后…"** 在什么都没抓时后段照常执行；
    ///  · `SacrificeSelfOptional` 丢弃 `ResolveDeath` 的返回值 ⇒ **死亡被防止**（「不能被牺牲」）时也当成"牺牲成功"，
    ///    `若你如此做` 的从属段照常执行（JC114 用户反馈）。
    ///
    /// <para>口径纪律（写死在 <see cref="ActionOutcomeRules"/> 里）：</para>
    ///  · 阻断从属段按**结果类别**判，不是看 `Actual == 0`——
    ///    "牺牲了一张印刷费用 0 的资产"是 Completed，X=0 是合法业务值；
    ///  · `PartiallyCompleted`（要 3 张只抓到 2 张）**阻断**从属段——2026-11-14 用户裁定「不放行」，
    ///    见 `TestDraw_少抓时从属段不执行`；
    ///  · 未纳入契约的动词 `LastActionOutcome == null`（"没结果"≠"失败"），不能当成已验证。
    /// </summary>
    public class RuleManagementActionOutcomeTests : TestRunner
    {
        private const string JcDir = "res://Cards/Data/PlayerCards/JC/";
        private const string XqDir = "res://Cards/Data/PlayerCards/XQ/";
        private const string JzDir = "res://Cards/Data/PlayerCards/JZ/";

        // ==================== 夹具 ====================

        /// <summary>
        /// 本套件专用的应答网关。为什么不用 `AutoAnswerGateway`：
        /// JC114 的第一个动作是 `Inspect{PauseForConfirm=true}`（展示手牌后**等确认**才继续），
        /// 而 `AutoAnswerGateway` 没有 `InspectCards` 分支、只塞 `SelectedUid`，不保证把"确认"回出去，
        /// 于是链会停在检视窗 ⇒ 后面的可选牺牲根本走不到（用例会假红/假绿）。
        /// 这里显式：检视＝确认；数值窗＝`NumberAnswer`；其余取候选第一项。
        /// </summary>
        private sealed class S05Gateway : Script.Net.IInputGateway
        {
            public int NumberAnswer;
            public readonly List<Script.Net.ChoiceRequest> Requests = new List<Script.Net.ChoiceRequest>();

            public int CountOf(Script.Net.ChoiceRequest.Kind kind)
            {
                int n = 0;
                foreach (var q in Requests) if (q != null && q.RequestKind == kind) n++;
                return n;
            }

            public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(int playerId,
                Script.Net.ChoiceRequest req)
            {
                Requests.Add(req);
                var r = new Script.Net.ChoiceResult { RequestId = req?.RequestId };
                switch (req?.RequestKind)
                {
                    case Script.Net.ChoiceRequest.Kind.NumberInput:
                        r.SelectedAmounts.Add(NumberAnswer);
                        break;
                    case Script.Net.ChoiceRequest.Kind.InspectCards:
                        r.Confirmed = true;   // "看完了，继续"
                        break;
                    case Script.Net.ChoiceRequest.Kind.ConfirmTargets:
                    case Script.Net.ChoiceRequest.Kind.TieBreak:
                        r.Confirmed = true;
                        break;
                    case Script.Net.ChoiceRequest.Kind.SelectTriggerOrder:
                        for (int i = 0; i < (req.OptionUids?.Count ?? 0); i++) r.SelectedIndices.Add(i);
                        break;
                    case Script.Net.ChoiceRequest.Kind.SelectPlayer:
                        r.SelectedPlayerId = req.OptionPlayerIds != null && req.OptionPlayerIds.Count > 0
                            ? req.OptionPlayerIds[0] : -1;
                        break;
                    default:
                        if (req?.OptionUids != null && req.OptionUids.Count > 0)
                            r.SelectedUid = req.OptionUids[0];
                        break;
                }
                return System.Threading.Tasks.Task.FromResult(r);
            }
        }


        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261114 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            return game;
        }

        private static PlayerCardData Load(string dir, string file)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>(dir + file + ".tres");
            Assert.IsNotNull(tmpl, "应能加载模板：" + file);
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static EffectData Effect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        /// <summary>合成探针（不落盘、不改真实资源）。</summary>
        private static PlayerCardData Probe(string uid, CardCategory cat = CardCategory.Character, int defense = 3)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0, CategoryFlag = cat, Defense = defense,
            };
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static CardInstance ToHand(GameInitializer game, PlayerCardData tpl, int pid)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToHand(c, pid);
            return c;
        }

        private static string Area(GameInitializer game, int index)
            => game.AreaManager.GetOrderedAreaUids()[index];

        private static int HandCount(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.Hand, pid).Count;

        /// <summary>给玩家 n 个可横置的资产（＝可用费用 ＋ **全色全领域忠诚**）。
        /// 必须带 `Colors`/`MagicDomains`：只给无色资产时，带颜色忠诚要求的卡（JC130 费用 2／紫）
        /// 会以"忠诚不足"直接打不出来，用例就停在"前置"断言上（首轮实测）。</summary>
        private static void GiveMana(GameInitializer game, int pid, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var asset = new PlayerCardData
                {
                    UID = $"T_s05_asset_{pid}_{i}", CardName = $"探针资产_{pid}_{i}",
                    Cost = 0, CategoryFlag = CardCategory.Attachment, Defense = -1,
                };
                foreach (CardColor c in System.Enum.GetValues<CardColor>()) asset.Colors.Add(c);
                foreach (MagicDomain d in System.Enum.GetValues<MagicDomain>()) asset.MagicDomains.Add(d);
                asset._effectsInjected = true;
                var c2 = game.CardManager.CreateCardInstance(asset, pid);
                game.ZoneManager.MoveToAsset(c2, pid);
            }
        }

        /// <summary>把优先权/阶段摆到 pid 的行动步骤（打出与发动都要求它）。</summary>
        private static void AdvanceToAction(GameInitializer game, int pid)
        {
            var tm = game.TurnManager;
            tm.FirstPlayerId = pid;
            tm.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            tm.PriorityPlayerId = pid;
        }

        /// <summary>推堆叠：固定次数让过（不早退——响应窗口要双方各自让过才结算）。</summary>
        private static void ResolveStack(GameInitializer game)
        {
            for (int i = 0; i < 12 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        // ==================== ① Draw：真实张数 + 禁抓 ====================

        /// <summary>
        /// 【S05·J03】禁抓状态（JZ066「所有玩家在非抓牌步骤不能抓牌」）下，JC130「抓两张，然后弃一张」
        /// **必须整段什么都不做**：一张不抓、一张不弃，且结果记为 `Blocked`。
        /// 旧实现：`DrawCardsForPlayer` 内部静默 return ⇒ 结果记为"做成"、`弃一张` 照常执行。
        /// </summary>
        [Scenario("SCN-JC130-1-DRAW-BLOCKED-NO-DISCARD")]
        public void TestJC130_禁抓状态不抓也不弃_结果记为被禁()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            // 对手场上的 JZ066：卡文"**所有玩家**在非抓牌步骤不能抓牌"（双方都受限）
            OnField(game, Load(JzDir, "JZ066_chenmiandehailatemiwosen"), 2, a0);

            ToHand(game, Probe("T_s05_130_h1"), 1);
            ToHand(game, Probe("T_s05_130_h2"), 1);
            var spell = ToHand(game, Load(JcDir, "JC130_shenruyanjiu"), 1);
            var gw = TestGateway.InstallAny(game, new S05Gateway());
            GiveMana(game, 1, 4);
            AdvanceToAction(game, 1);

            Assert.AreEqual(0, gw.CountOf(Script.Net.ChoiceRequest.Kind.SelectHandCard),
                "前置：网关此时还没有'选一张手牌'请求");
            int before = HandCount(game, 1);   // 起点含开局发的手牌，只能比**增量**
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, null, null), "前置：JC130 应能打出");
            ResolveStack(game);

            Assert.AreEqual(before - 1, HandCount(game, 1),
                "打出后法术离手（−1）；禁抓 ⇒ 一张不抓、一张不弃（旧实现这里会变成 −1+2−1）");
            Assert.AreEqual(0, gw.CountOf(Script.Net.ChoiceRequest.Kind.SelectHandCard),
                "**禁抓后不得再问'弃哪张'**（旧实现会照常弹窗并弃牌）");

            var outcome = game.EffectEngine.LastActionOutcome;
            Assert.IsNotNull(outcome, "Draw 必须留下结果记录（旧实现什么都不记）");
            Assert.IsTrue(outcome.Verb == ActionVerb.Draw, "记录的是 Draw");
            Assert.AreEqual(ActionOutcomeKind.Blocked, outcome.Kind, "被持续规则禁止 ⇒ Blocked（不是'做成 0 张'）");
        }

        /// <summary>
        /// 对照：没有禁抓时 JC130 正常"抓 2 弃 1"（手牌净 +1），并且确实问了"弃哪张"。
        /// 没有这条，上面那条可以靠"Draw 永远不做事"通过。
        /// </summary>
        [Scenario("SCN-JC130-1-NORMAL")]
        public void TestJC130_正常抓到两张并弃一张()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            ToHand(game, Probe("T_s05_130n_h1"), 1);
            ToHand(game, Probe("T_s05_130n_h2"), 1);
            var deckCard = game.CardManager.CreateCardInstance(Probe("T_s05_130n_d1"), 1);
            game.ZoneManager.MoveToDeckBottom(deckCard, 1, true);
            var deckCard2 = game.CardManager.CreateCardInstance(Probe("T_s05_130n_d2"), 1);
            game.ZoneManager.MoveToDeckBottom(deckCard2, 1, true);

            var spell = ToHand(game, Load(JcDir, "JC130_shenruyanjiu"), 1);
            var gw = TestGateway.InstallAny(game, new S05Gateway());
            GiveMana(game, 1, 4);
            AdvanceToAction(game, 1);

            int before = HandCount(game, 1);   // 起点含开局发的手牌，只能比**增量**
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, null, null), "前置：JC130 应能打出");
            ResolveStack(game);

            // 法术离手（−1）＋ 抓 2 － 弃 1 ⇒ 与起点相同
            Assert.AreEqual(before, HandCount(game, 1), "抓 2 弃 1 的净效果：−1 ＋2 －1 = 0（与打出前持平）");
            Assert.IsTrue(gw.CountOf(Script.Net.ChoiceRequest.Kind.SelectHandCard) >= 1,
                "正常路径必须问'弃哪张'（ThenDependent 从属段执行）");
        }

        /// <summary>
        /// 【S05】`Draw` 回报**实际**张数：牌库是空的却要抓 3 张 ⇒ `PartiallyCompleted`、`Actual=0`
        /// （不是"失败"，也不改 15.6 的判负口径）。
        ///
        /// ⚠ 必须先把牌库**清空**：`SetupInitialAreas` 自带真实卡组（25+ 张），
        /// 首轮直接"抓 3 张"其实是抓满了、结果正确地是 Completed —— 那样这条用例就没有区分力（实测踩过）。
        /// 这里直接对探针效果结算（不经过打出流程）：被测的只是"结果记账"，不涉及身份/入栈语义。
        /// </summary>
        public void TestDraw_牌库不足回报实际张数与部分完成()
        {
            var game = NewGame();
            var src = OnField(game, Probe("T_s05_draw_src"), 1, Area(game, 0));
            TestGateway.InstallAny(game, new S05Gateway());
            // 把牌库清空（全部移到手牌），制造"抓不到"的真实局面
            foreach (var c in new List<CardInstance>(game.ZoneManager.GetZoneCards(CardZone.Deck, 1)))
                game.ZoneManager.MoveToHand(c, 1);
            AdvanceToAction(game, 1);

            var effect = new EffectData
            {
                EffectId = "T_s05_Draw3",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "3" } },
                },
            };
            int before = HandCount(game, 1);
            game.EffectEngine.ResolveEffect(effect, src, null);

            var outcome = game.EffectEngine.LastActionOutcome;
            Assert.IsNotNull(outcome, "Draw 必须留下结果记录");
            Assert.AreEqual(3, outcome.Expected, "期望张数＝3");
            Assert.AreEqual(HandCount(game, 1) - before, outcome.Actual, "实际张数必须等于真实入手张数");
            Assert.AreEqual(ActionOutcomeKind.PartiallyCompleted, outcome.Kind,
                "少于期望 ⇒ PartiallyCompleted（旧实现没有这条记录）");
        }

        /// <summary>
        /// 【2026-11-14 用户裁定「不放行」】子产出少于卡文要求 ⇒ `ThenDependent` 从属段**不执行**。
        ///
        /// 场景＝卡文「抓 2 张，**然后**将本卡横置」：牌库只剩 1 张时只能抓到 1 张。
        /// 旧口径（少抓也照横置）会让玩家在没抓够时照样付出后段代价，裁定后必须停下。
        ///
        /// **必须带对照组**：牌库充足时同一个效果要真的横置——否则这条断言对"`Tap` 根本没接上"
        /// 也是绿的（本套件已经被"某一张手牌"式的绝对断言坑过一次）。
        /// </summary>
        [Scenario("SCN-CONTRACT-ACTION-FAILURE-PROPAGATION")]
        public void TestDraw_少抓时从属段不执行()
        {
            // —— A：牌库只剩 1 张，要抓 2 张 ⇒ PartiallyCompleted，后段不执行 ——
            var game = NewGame();
            var src = OnField(game, Probe("T_s05_partial_src"), 1, Area(game, 0));
            TestGateway.InstallAny(game, new S05Gateway());
            var deckBefore = new List<CardInstance>(game.ZoneManager.GetZoneCards(CardZone.Deck, 1));
            foreach (var c in deckBefore) game.ZoneManager.MoveToHand(c, 1);
            Assert.AreEqual(0, game.ZoneManager.GetZoneCards(CardZone.Deck, 1).Count, "前置：牌库已清空");
            game.ZoneManager.MoveToDeckTop(deckBefore[0], 1, true);
            Assert.AreEqual(1, game.ZoneManager.GetZoneCards(CardZone.Deck, 1).Count, "前置：牌库只剩 1 张");
            AdvanceToAction(game, 1);

            game.EffectEngine.ResolveEffect(DrawThenTap(), src, null);

            // 先断行为、后断记账：把"后段有没有执行"放第一位，负例（改回放行）才会红在真实判据上——
            // 后段一旦执行，`Tap` 入口会把 `_lastOutcome` 作废成 null，先读记账只会得到"没有结果"的间接红。
            Assert.IsFalse(src.IsTapped, "少抓 ⇒ `然后横置` 不执行（用户裁定「不放行」）");

            var outcome = game.EffectEngine.LastActionOutcome;
            Assert.IsNotNull(outcome, "Draw 必须留下结果记录");
            Assert.AreEqual(ActionOutcomeKind.PartiallyCompleted, outcome.Kind, "抓到 1／要求 2 ⇒ 部分完成");
            Assert.AreEqual(1, outcome.Actual, "实际只抓到 1 张");

            // —— B：同一效果、牌库充足 ⇒ 后段必须执行 ——
            // 注意：`Tap` 是**未纳入**结果契约的动词（成功路径不记账，且 `ExecuteVerb` 入口会作废上一条结果），
            // 所以本组只看可观察行为，不读 `LastActionOutcome`（那里此刻是 null，读它会假红）。
            var game2 = NewGame();
            var src2 = OnField(game2, Probe("T_s05_partial_src2"), 1, Area(game2, 0));
            TestGateway.InstallAny(game2, new S05Gateway());
            AdvanceToAction(game2, 1);
            int hand2 = HandCount(game2, 1);
            game2.EffectEngine.ResolveEffect(DrawThenTap(), src2, null);

            Assert.AreEqual(hand2 + 2, HandCount(game2, 1), "对照组：确实抓到 2 张");
            Assert.IsTrue(src2.IsTapped, "抓够了 ⇒ `然后横置` 照常执行");
        }

        /// <summary>被测效果：`Draw 2` ＋ `ThenDependent` 的 `Tap 自身`（卡文「抓 2 张，然后将本卡横置」）。</summary>
        private static EffectData DrawThenTap()
            => new EffectData
            {
                EffectId = "T_s05_Draw2ThenTap",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "2" } },
                    new EffectAction
                    {
                        Verb = ActionVerb.Tap, Args = new Array<string> { "自身" }, ThenDependent = true,
                    },
                },
            };

        // ==================== ①b 同一个 Draw 从属段：封印（XQ040） ====================
        /// <summary>
        /// 【S05】同一机制的第二个消费者：XQ040「抓一张，然后**将一张手牌封印**在目标角色上」。
        /// 禁抓时后段（封印）必须不执行——**手牌仍在手上**、目标身上没有封印卡。
        /// （与 JC130 的区别：从属动词是 `Seal`（要选手牌）而不是 `Discard`，走的是另一条挂起路径。）
        /// </summary>
        [Scenario("SCN-XQ040-1-DRAW-BLOCKED-NO-SEAL")]
        public void TestXQ040_禁抓状态不封印手牌()
        {
            var game = NewGame();
            var a0 = Area(game, 0);
            OnField(game, Load(JzDir, "JZ066_chenmiandehailatemiwosen"), 2, a0);

            var card = OnField(game, Load(XqDir, "XQ040_cuimianshubiaoyanzhe"), 1, a0);
            card.SetTapped(false);
            var target = OnField(game, Probe("T_s05_040_target"), 1, a0);
            ToHand(game, Probe("T_s05_040_hand"), 1);   // 确保手牌非空（否则"封印"无从发生，用例会假绿）
            var effect = Effect(card.PlayerTemplate as PlayerCardData, "XQ040_1_DrawThenSealHandOnTarget");
            Assert.IsNotNull(effect, "XQ040 应有'抓牌后封印手牌'的能力");
            Assert.IsTrue(effect.Actions.Count >= 2 && effect.Actions[1].ThenDependent,
                "前置：封印是'然后'的从属段");

            TestGateway.InstallAny(game, new S05Gateway());
            GiveMana(game, 1, 4);
            AdvanceToAction(game, 1);

            // ⚠ 不要断言"某一张特定手牌还在手上"：开局自带手牌，封印的候选是**整只手牌**，
            // 网关按候选第一项选 ⇒ 被封的可能是开局那张（首轮实测：探针留在手上，用例假绿）。
            // 只有"手牌总数不变 + 封印区没有新增"才是"后段没执行"的判据。
            int handBefore = HandCount(game, 1);
            int sealedBefore = game.ZoneManager.GetZoneCards(CardZone.SealedZone, 1).Count;

            Assert.IsTrue(game.EffectEngine.ActivateAbility(card, effect, target), "前置：XQ040 应能发动");
            ResolveStack(game);

            Assert.AreEqual(handBefore, HandCount(game, 1),
                "禁抓 ⇒ 后段封印不执行，手牌总数不变（旧实现会少一张）");
            Assert.AreEqual(sealedBefore, game.ZoneManager.GetZoneCards(CardZone.SealedZone, 1).Count,
                "禁抓 ⇒ 封印区没有新增（这张牌不该被搬到目标角色身上）");
            Assert.AreEqual(CardZone.AreaZone, target.CurrentZone, "目标角色仍在争夺区");
        }

        // ==================== ② SacrificeSelfOptional（JC114） ====================

        /// <summary>JC114 的发动：目标玩家（2），代价＝行动1 + 横置。</summary>
        private static CardInstance ActivateJC114(GameInitializer game, out EffectData effect)
        {
            var card = OnField(game, Load(JcDir, "JC114_haoqideheike"), 1, Area(game, 0));
            card.SetTapped(false);
            effect = Effect(card.PlayerTemplate as PlayerCardData, "JC114_1_RevealHandOptionalSacrificeDiscard");
            Assert.IsNotNull(effect, "JC114 应有'展示→可选牺牲→弃牌'的能力");
            GiveMana(game, 1, 4);
            AdvanceToAction(game, 1);
            return card;
        }

        /// <summary>
        /// 合法牺牲：选"牺牲" ⇒ 卡真的进墓地、目标玩家弃 1 张，结果记为 `Completed`。
        /// 对照项（下面三条反例都依赖它）：没有这条，"永远不弃牌"也能让反例全绿。
        /// </summary>
        [Scenario("SCN-JC114-1-NORMAL")]
        public void TestJC114_合法牺牲后目标玩家弃牌()
        {
            var game = NewGame();
            var gw = TestGateway.InstallAny(game, new S05Gateway { NumberAnswer = 1 });
            var card = ActivateJC114(game, out var effect);
            ToHand(game, Probe("T_s05_114_v1"), 2);
            ToHand(game, Probe("T_s05_114_v2"), 2);
            int before = HandCount(game, 2);

            Assert.IsTrue(game.EffectEngine.ActivateAbility(card, effect, null, 2), "前置：JC114 应能发动");
            ResolveStack(game);

            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "选择牺牲 ⇒ 好奇的黑客进墓地");
            Assert.AreEqual(before - 1, HandCount(game, 2), "**若你如此做** ⇒ 目标玩家弃 1 张");
            Assert.IsTrue(gw.CountOf(Script.Net.ChoiceRequest.Kind.SelectHandCard) >= 1, "弃牌要问'弃哪张'");
        }

        /// <summary>
        /// 【S05·J02】死亡被防止（「不能被牺牲」）⇒ 卡**没有**被牺牲，`若你如此做` 的从属段不得执行。
        /// 旧实现丢弃 `ResolveDeath` 返回值，无条件当成成功 ⇒ 目标玩家照样弃牌。
        /// </summary>
        [Scenario("SCN-JC114-1-SACRIFICE-FAILED-NO-DISCARD")]
        public void TestJC114_牺牲被防止时不弃牌()
        {
            var game = NewGame();
            TestGateway.InstallAny(game, new S05Gateway { NumberAnswer = 1 });
            var card = ActivateJC114(game, out var effect);
            // 生产入口就是 `CardManager.DeathPreventer`（「此卡不能被牺牲」类效果挂在这里）
            game.CardManager.DeathPreventer = (target, cause) => cause == CardManager.DeathCause.Sacrifice;
            ToHand(game, Probe("T_s05_114p_v1"), 2);
            int before = HandCount(game, 2);

            Assert.IsTrue(game.EffectEngine.ActivateAbility(card, effect, null, 2), "前置：JC114 应能发动");
            ResolveStack(game);

            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, "牺牲被防止 ⇒ 卡留在场上");
            Assert.AreEqual(before, HandCount(game, 2), "**牺牲没发生 ⇒ 不得弃牌**（旧实现这里会 −1）");

            var outcome = game.EffectEngine.LastActionOutcome;
            Assert.IsNotNull(outcome, "可选牺牲必须留下结果记录");
            Assert.AreEqual(ActionOutcomeKind.NotPerformed, outcome.Kind, "牺牲没落地 ⇒ NotPerformed（不冒充成功）");
        }

        /// <summary>玩家选"不牺牲" ⇒ 不弃牌，结果记为 `Cancelled`（不是"失败"，是一种明确的选择）。</summary>
        [Scenario("SCN-JC114-1-DECLINE")]
        public void TestJC114_选择不牺牲不弃牌_结果记取消()
        {
            var game = NewGame();
            TestGateway.InstallAny(game, new S05Gateway { NumberAnswer = 0 });
            var card = ActivateJC114(game, out var effect);
            ToHand(game, Probe("T_s05_114n_v1"), 2);
            int before = HandCount(game, 2);

            Assert.IsTrue(game.EffectEngine.ActivateAbility(card, effect, null, 2), "前置：JC114 应能发动");
            ResolveStack(game);

            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, "选不牺牲 ⇒ 卡留在场上");
            Assert.AreEqual(before, HandCount(game, 2), "选不牺牲 ⇒ 不弃牌");

            var outcome = game.EffectEngine.LastActionOutcome;
            Assert.IsNotNull(outcome, "可选牺牲必须留下结果记录");
            Assert.AreEqual(ActionOutcomeKind.Cancelled, outcome.Kind, "玩家主动不做 ⇒ Cancelled");
        }

        /// <summary>
        /// 【S05】"选是，但来源已离场"：入栈后来源先被移走，结算时 `ResolveDeath` 明确返回 false
        /// （非场上卡不是"死亡"）⇒ 牺牲没做成，不得弃牌。
        /// 这条覆盖的是"玩家答应了、但对象已经不在"的情形，与"死亡被防止"是两条不同的失败路径。
        /// </summary>
        public void TestJC114_选是但来源已离场不弃牌()
        {
            var game = NewGame();
            TestGateway.InstallAny(game, new S05Gateway { NumberAnswer = 1 });
            var card = ActivateJC114(game, out var effect);
            ToHand(game, Probe("T_s05_114g_v1"), 2);
            int before = HandCount(game, 2);

            Assert.IsTrue(game.EffectEngine.ActivateAbility(card, effect, null, 2), "前置：JC114 应能发动");
            // 入栈之后、结算之前把来源移走（来源变版/离场，结算时它已不在场上）
            game.ZoneManager.MoveToGraveyard(card, 1);
            ResolveStack(game);

            Assert.AreEqual(before, HandCount(game, 2), "来源已离场 ⇒ 牺牲无从发生 ⇒ 不得弃牌");
            var outcome = game.EffectEngine.LastActionOutcome;
            Assert.IsNotNull(outcome, "可选牺牲必须留下结果记录");
            Assert.AreEqual(ActionOutcomeKind.NotPerformed, outcome.Kind, "来源已离场 ⇒ NotPerformed");
        }

        // ==================== ③ 未纳入契约的动词不能冒充"已验" ====================

        /// <summary>
        /// 【S05】"缺结果即默认已验"是本契约最危险的假绿：未迁移动词必须显式 `null`，
        /// 而不是沿用上一条动作留下的记录。
        ///
        /// ⚠ 必须放在**同一个动作序列**里（先 Draw 再 Tap）：只跨序列的话，序列开头那次
        /// `ClearActionOutcome` 就已经把结果清掉了，用例会在"没修好"时照样绿（首轮踩过——
        /// 负例注入 `_lastOutcome = null` 被注释掉，本用例仍然通过）。
        /// </summary>
        public void Test未迁移动词不沿用上一条结果()
        {
            var game = NewGame();
            var src = OnField(game, Probe("T_s05_unmig_src"), 1, Area(game, 0));
            TestGateway.InstallAny(game, new S05Gateway());
            AdvanceToAction(game, 1);

            var effect = new EffectData
            {
                EffectId = "T_s05_Unmig_DrawThenTap",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "0" } },
                    new EffectAction { Verb = ActionVerb.Tap, Args = new Array<string> { "自身" } },
                },
            };
            game.EffectEngine.ResolveEffect(effect, src, null);

            Assert.IsTrue(src.IsTapped, "前置：Tap 真的执行了（它是本序列最后一条动作）");
            Assert.IsNull(game.EffectEngine.LastActionOutcome,
                "未纳入结果契约的动词必须把上一条结果作废成 null"
                + "（'没结果'≠'已验通过'，也不能沿用同一序列里上一条 Draw 的记录）");
        }
    }
}
