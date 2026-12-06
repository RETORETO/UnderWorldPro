using System.Collections.Generic;
using System.Linq;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【NP79·2026-11-21】CQ014 盖罗涅的召令②「在至多三个目标地区上生成至多三个邪教徒角色指示物，
    /// 令这些角色横置进场」验收（含 `AreaAllocationRule` 与 `Kind.AreaAllocation` 决策通道）。
    ///
    /// <para>守七件事（每条都是"实现写错就会变绿/变红"的那种）：</para>
    /// <list type="number">
    /// <item>结构：CQ014② 是事务打出效果（`OnSorceryCast`），`GenerateToken` 走 `分配地区` ＋ `横置进场`；</item>
    /// <item>请求形状：`Kind.AreaAllocation`、`Amount=3`（**至多**）、`AmountMin=1`（至少一个）、
    ///       候选＝全部地区、每地区上限＝3；</item>
    /// <item>按回包落地：回 1/1/1 ⇒ 三个地区各 1 个，全部**横置**；</item>
    /// <item>**至多**语义：只回 1 个 ⇒ 就只生成 1 个（服务端**不补齐**到 3；这是"至多"与遏制的分界）；</item>
    /// <item>超量钳制：某地区回 5 个 ⇒ 按上限 3 落地（不是拒整包）；</item>
    /// <item>下限：回包合计 0 / 取消 ⇒ 按确定性兜底生成 **1** 个（卡文没有「可以」，不能空过）；</item>
    /// <item>旧路径不变：不带 `分配地区` 的 `GenerateToken` **不弹分配窗**（有网关也一样）。</item>
    /// </list>
    ///
    /// <para>⚠ 本套件不守 NP08-A（真正的"多地区**目标**槽"）：CQ014② 的"至多三个地区"由分配窗表达，
    /// "对每个目标地区各做一遍"这类语义仍无原语。</para>
    /// </summary>
    public class Cq014AreaAllocNp79Tests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";
        private const string CultistUid = "TK008_xiejiaotu";

        // ==================== rig ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261121 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(3);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        private static PlayerCardData LoadCq(string name)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(CqDir + name + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList) if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static PlayerCardData Probe(string uid, CardCategory cat, int cost,
            string name = null, params CardColor[] colors)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = name ?? ("探针_" + uid),
                Cost = cost,
                CategoryFlag = cat,
                Defense = (cat & CardCategory.Character) != 0 ? 3 : 0,
                Colors = new Array<CardColor>(),
                SubCategories = new Array<string>(),
                MagicDomains = new Array<MagicDomain>(),
            };
            foreach (var c in colors) { t.Colors.Add(c); }
            t._effectsInjected = true;
            return t;
        }

        /// <summary>
        /// 注入网关跑一段用例，**无论断言成败都把网关清掉**：
        /// `SetInputGateway` 改的是引擎/回合管理器的全局字段，漏清会让后续套件静默走进"联机决策"分支
        /// （那种失败极难归因——症状是别的套件里"凭空多了一个选择窗"）。
        /// </summary>
        private static void RunWithGateway(GameInitializer g, AllocGateway gw, System.Action body)
        {
            g.SetInputGateway(gw);
            try { body(); }
            finally { g.SetInputGateway(null); }
        }

        /// <summary>本地区已生成的邪教徒指示物（按数量断言用）。</summary>
        private static List<CardInstance> CultistsIn(GameInitializer g, string areaUid)
            => (g.ZoneManager.GetZoneCards(CardZone.AreaZone, 0, areaUid) ?? new List<CardInstance>())
                .Where(c => c != null && c.PlayerTemplate?.UID == CultistUid).ToList();

        private static int CultistTotal(GameInitializer g)
        {
            int n = 0;
            foreach (var area in g.AreaManager.GetOrderedAreaUids()) n += CultistsIn(g, area).Count;
            return n;
        }

        /// <summary>联机桩：把 `AreaAllocation` 请求按脚本作答，其余请求按"取消"（本套件不该出现别的请求）。</summary>
        private sealed class AllocGateway : Script.Net.IInputGateway
        {
            public readonly List<Script.Net.ChoiceRequest> Requests = new List<Script.Net.ChoiceRequest>();
            /// <summary>脚本化回包：地区 UID → 个数（同序写进 SelectedUids/SelectedAmounts）。</summary>
            public readonly List<(string areaUid, int amount)> Answer = new List<(string, int)>();
            public bool Cancel;

            public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(int playerId,
                Script.Net.ChoiceRequest req)
            {
                Requests.Add(req);
                var res = new Script.Net.ChoiceResult { RequestId = req.RequestId };
                if (req.RequestKind == Script.Net.ChoiceRequest.Kind.AreaAllocation)
                {
                    res.Cancelled = Cancel;
                    if (!Cancel)
                        foreach (var (uid, amount) in Answer)
                        {
                            res.SelectedUids.Add(uid);
                            res.SelectedAmounts.Add(amount);
                        }
                }
                else res.Cancelled = true;
                return System.Threading.Tasks.Task.FromResult(res);
            }

            public bool HasAllocRequest
                => Requests.Exists(r => r.RequestKind == Script.Net.ChoiceRequest.Kind.AreaAllocation);
            public Script.Net.ChoiceRequest AllocRequest
                => Requests.Find(r => r.RequestKind == Script.Net.ChoiceRequest.Kind.AreaAllocation);
        }

        /// <summary>把 CQ014 的②效果直接结算（等同"事务打出并进入结算"，跳过付费/堆叠，只测动作本体）。</summary>
        private static void ResolveCq014Second(GameInitializer g, CardInstance spell)
        {
            var effect = Find(spell.PlayerTemplate, "CQ014_2_TokensAcrossAreas");
            Assert.IsNotNull(effect, "CQ014 应有②（行动：生成邪教徒）");
            EffectEngine.Instance.ResolveEffect(effect, spell, null, null);
        }

        private static CardInstance MakeSpell(GameInitializer g)
        {
            var spell = g.CardManager.CreateCardInstance(LoadCq("CQ014_gailuoniedezhaoling"), 1);
            g.ZoneManager.MoveToHand(spell, 1);
            return spell;
        }

        // ==================== 用例 ====================

        [Scenario("SCN-CQ014-ALLOC-STRUCT")]
        public void TestCQ014结构_生成指示物走分配地区()
        {
            var tmpl = LoadCq("CQ014_gailuoniedezhaoling");
            Assert.IsNotNull(tmpl, "CQ014 模板应能加载");

            var e = Find(tmpl, "CQ014_2_TokensAcrossAreas");
            Assert.IsNotNull(e, "★应有②：行动生成邪教徒");
            Assert.IsTrue(e.Timing == EffectTiming.OnSorceryCast, "★事务卡的「行动」＝打出即结算（OnSorceryCast）");
            Assert.IsTrue(e.Forced, "卡文没有「可以」⇒ 强制结算");
            Assert.IsTrue(e.Target.Kind == TargetKind.None && !e.Target.NeedsSelection,
                "★不声明单目标地区（地区由分配窗选，不是「先选一个目标地区」）");
            Assert.IsFalse(e.NeedsAreaTarget, "★不是 NeedsAreaTarget（那是「恰好一个目标地区」的旧通道）");

            Assert.AreEqual(1, e.Actions.Count, "一条动作");
            var a = e.Actions[0];
            Assert.IsTrue(a.Verb == ActionVerb.GenerateToken, "动词＝生成指示物");
            Assert.AreEqual(CultistUid, a.Args[0], "指示物模板＝邪教徒");
            Assert.AreEqual("3", a.Args[1], "★数量位＝合计上限 3（不是「恰好 3」）");
            Assert.AreEqual("分配地区", a.Args[2], "★落点＝分配地区（玩家在分配窗里选地区并分配数量）");
            Assert.AreEqual("角色", a.Args[3], "卡文写明「邪教徒角色指示物」");
            Assert.IsTrue(a.Args.Contains("横置进场"), "★标志：横置进场");
        }

        [Scenario("SCN-CQ014-ALLOC-REPLY")]
        public void TestCQ014按回包_三个地区各一个且全部横置()
        {
            var g = NewGame();
            var areas = g.AreaManager.GetOrderedAreaUids();
            var gw = new AllocGateway
            {
                Answer = { (areas[0], 1), (areas[1], 1), (areas[2], 1) },
            };
            var spell = MakeSpell(g);
            RunWithGateway(g, gw, () =>
            {
                ResolveCq014Second(g, spell);

                Assert.IsTrue(gw.HasAllocRequest, "★有网关 ⇒ 必须下发分配请求（不能偷偷兜底）");
                var req = gw.AllocRequest;
                Assert.AreEqual(3, req.Amount, "★合计上限＝3（至多）");
                Assert.AreEqual(1, req.AmountMin, "★合计下限＝1（卡文没有「可以」）");
                Assert.IsTrue(req.AmountIsMax, "★至多语义（不是遏制的「恰好 X」）");
                Assert.AreEqual(areas.Count, req.OptionUids.Count, "候选＝全部地区");
                Assert.IsTrue(req.OptionMaxAmounts.All(c => c == 3), "★每地区上限＝3（同一地区放满也合法）");
                Assert.AreEqual("生成", req.AmountVerb, "文案动作词由服务端给（客户端不猜）");
            });

            Assert.AreEqual(1, CultistsIn(g, areas[0]).Count, "地区1 生成 1 个");
            Assert.AreEqual(1, CultistsIn(g, areas[1]).Count, "地区2 生成 1 个");
            Assert.AreEqual(1, CultistsIn(g, areas[2]).Count, "地区3 生成 1 个");
            Assert.AreEqual(3, CultistTotal(g), "合计 3 个");
            Assert.IsTrue(g.AreaManager.GetOrderedAreaUids()
                .SelectMany(uid => CultistsIn(g, uid)).All(c => c.IsTapped),
                "★「令这些角色横置进场」：全部横置");
        }

        [Scenario("SCN-CQ014-ALLOC-AT-MOST")]
        public void TestCQ014至多语义_只生成一个也合法且不补齐()
        {
            var g = NewGame();
            var areas = g.AreaManager.GetOrderedAreaUids();
            var gw = new AllocGateway { Answer = { (areas[1], 1) } };   // 只放 1 个
            var spell = MakeSpell(g);
            RunWithGateway(g, gw, () => ResolveCq014Second(g, spell));

            Assert.AreEqual(1, CultistTotal(g), "★「至多三个」⇒ 玩家只放一个就只有一个（服务端**不补齐**到 3）");
            Assert.AreEqual(1, CultistsIn(g, areas[1]).Count, "落在他选的那个地区");
            Assert.AreEqual(0, CultistsIn(g, areas[0]).Count, "没选的地区一个都不生成");
        }

        [Scenario("SCN-CQ014-ALLOC-CLAMP")]
        public void TestCQ014超量回包_按上限钳制()
        {
            var g = NewGame();
            var areas = g.AreaManager.GetOrderedAreaUids();
            var gw = new AllocGateway { Answer = { (areas[0], 5) } };   // 超过合计上限 3
            var spell = MakeSpell(g);
            RunWithGateway(g, gw, () => ResolveCq014Second(g, spell));

            Assert.AreEqual(3, CultistsIn(g, areas[0]).Count, "★某地区回 5 个 ⇒ 按上限 3 落地（不是拒整包、也不是照做 5 个）");
            Assert.AreEqual(3, CultistTotal(g), "合计不超过 3");
        }

        [Scenario("SCN-CQ014-ALLOC-MIN")]
        public void TestCQ014取消或零分配_按兜底生成一个()
        {
            var g = NewGame();
            var areas = g.AreaManager.GetOrderedAreaUids();
            var gw = new AllocGateway { Cancel = true };
            var spell = MakeSpell(g);
            RunWithGateway(g, gw, () => ResolveCq014Second(g, spell));

            Assert.AreEqual(1, CultistTotal(g), "★取消/超时 ⇒ 确定性兜底取**最小合法量 1**（不能空过、也不替玩家铺满 3）");
            Assert.AreEqual(1, CultistsIn(g, areas[0]).Count, "兜底落在第一个地区（按地区序号）");
            Assert.IsTrue(CultistsIn(g, areas[0])[0].IsTapped, "兜底生成同样横置进场");
        }

        [Scenario("SCN-CQ014-ALLOC-HEADLESS")]
        public void TestCQ014无网关_确定性兜底_不弹窗()
        {
            var g = NewGame();
            var areas = g.AreaManager.GetOrderedAreaUids();

            var spell = MakeSpell(g);
            ResolveCq014Second(g, spell);   // 没有注入网关

            Assert.AreEqual(1, CultistTotal(g), "无网关 ⇒ 兜底 1 个（最小值）");
            Assert.AreEqual(1, CultistsIn(g, areas[0]).Count, "落在第一个地区");
        }

        [Scenario("SCN-CQ014-ALLOC-LEGACY")]
        public void TestCQ014旧写法生成_不弹分配窗()
        {
            var g = NewGame();
            var areas = g.AreaManager.GetOrderedAreaUids();
            var gw = new AllocGateway();

            RunWithGateway(g, gw, () =>
            {
                // 探针：`Args[2]` 明确给地区（旧写法）
                var probe = Probe("TEST_LEGACY_TOKEN", CardCategory.Token, 0);
                probe.EffectDataList.Add(new EffectData
                {
                    EffectId = "TEST_LEGACY_TOKEN_1",
                    Timing = EffectTiming.EnterTrigger,
                    Forced = true,
                    Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                    Actions = new Array<EffectAction>
                    {
                        new EffectAction
                        {
                            Verb = ActionVerb.GenerateToken,
                            // 旧写法＝明确落点（`目标地区` 由结算参数给出；探针牌进争夺区会立刻死亡，
                            // 用 `本地区` 会读到已空的 `ZoneDetailId` ⇒ 与"弹不弹窗"这件事无关的假红）
                            Args = new Array<string> { CultistUid, "2", "目标地区" },
                        },
                    },
                });
                var src = g.CardManager.CreateCardInstance(probe, 1);
                g.ZoneManager.MoveToArea(src, areas[0], 1);
                EffectEngine.Instance.ResolveEffect(probe.EffectDataList[0], src, null, areas[0]);

                Assert.IsFalse(gw.HasAllocRequest, "★不带「分配地区」的生成**不该弹分配窗**（旧行为逐字不变）");
            });

            Assert.AreEqual(2, CultistsIn(g, areas[0]).Count, "旧写法照旧生成 2 个");
            Assert.IsTrue(CultistsIn(g, areas[0]).All(c => !c.IsTapped), "旧写法不横置（没有横置进场标志）");
        }

        [Scenario("SCN-CQ014-ALLOC-ILLEGAL")]
        public void TestCQ014非法地区回包_被忽略()
        {
            var g = NewGame();
            var areas = g.AreaManager.GetOrderedAreaUids();
            var gw = new AllocGateway { Answer = { ("no_such_area", 2) } };
            var spell = MakeSpell(g);
            RunWithGateway(g, gw, () => ResolveCq014Second(g, spell));

            Assert.AreEqual(1, CultistTotal(g), "★非法地区被忽略 ⇒ 合计 0 触发兜底 1 个（不会生成到不存在的地区）");
            Assert.AreEqual(1, CultistsIn(g, areas[0]).Count, "兜底落在第一个合法地区");
        }
    }
}
