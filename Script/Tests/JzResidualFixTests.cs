using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【JZ 剩余缺陷修复与防复发·2026-11-24】《JZ 剩余缺陷修复与防复发执行方案》的验收用例。
    ///
    /// 分工（与方案一致）：
    ///  · **F01 触发系统统一收集与派发** —— 由上一批 SYS-01（原子分段嵌套＋最外层整批派发）自然修复，
    ///    本套件只做**真实卡验证**：JZ058＋JZ064 同一控制者，付费现身与效果现身两条路径都要
    ///    在**一个**排序窗里一次给出两条、顺序可换、同一条触发只入栈一次；
    ///  · **F02 现身按最终落点判迟缓** —— 由 SYS-02（`RevealCard` 混乱改判后重算光环）修复，
    ///    这里补齐**付费现身**的两个方向；
    ///  · **F04 检索展示范围** —— `LandSearchPicks` 的展示循环把"是否取满"写成 `landed.Count < take`
    ///    而 `landed` 此刻恒空 ⇒ 候选全被公开（本次修复）；JZ028 真实触发作为单选路径的回归。
    ///
    /// 纪律：真实卡模板 ＋ 真实生产入口（`DeployCovert` / `RevealCovert` / `ActivateAbility` /
    /// `DiscardCards`）；决策经 `ChoiceProbe` 自答，不伪造窗口、不直接构造服务器意图。
    /// </summary>
    public class JzResidualFixTests : TestRunner
    {
        private static PlayerCardData Load(string pack, string uid) => JzWmFixture.Load(pack, uid);

        private static GameInitializer NewGame(int areas, out List<string> areaUids)
        {
            var g = new GameInitializer { DebugSeed = 20261124 };
            g.InitializeAll();
            g.StartMatch();
            g.PlayerActionService.SetupInitialAreas(areas);
            g.TurnManager.SetTriggerView(new EnterAllTriggerView());
            areaUids = g.AreaManager.GetOrderedAreaUids();
            Assert.IsTrue(areaUids.Count >= areas, $"应建立 {areas} 个地区（实际 {areaUids.Count}）");
            return g;
        }

        /// <summary>自答：排序窗按 `swap` 决定正序/逆序；选目标取第一个候选；其余取消（fail-closed）。</summary>
        private static ChoiceResult Answer(ChoiceRequest req, bool swap = false)
        {
            var res = new ChoiceResult { RequestId = req.RequestId };
            switch (req.RequestKind)
            {
                case ChoiceRequest.Kind.SelectTriggerOrder:
                    if (swap && req.OptionUids.Count == 2)
                    {
                        res.SelectedIndices.Add(1);
                        res.SelectedIndices.Add(0);
                    }
                    else
                    {
                        for (int i = 0; i < req.OptionUids.Count; i++) res.SelectedIndices.Add(i);
                    }
                    break;
                case ChoiceRequest.Kind.SelectTarget:
                case ChoiceRequest.Kind.SelectHandCard:
                case ChoiceRequest.Kind.SelectDeckCard:
                    if (req.OptionUids != null && req.OptionUids.Count > 0) res.SelectedUid = req.OptionUids[0];
                    break;
                default:
                    res.Cancelled = true;
                    break;
            }
            return res;
        }

        private static ChoiceProbe Attach(GameInitializer g, bool swap = false)
        {
            var probe = new ChoiceProbe(null, g.EffectEngine) { Answer = req => Answer(req, swap) };
            g.SetInputGateway(probe);
            return probe;
        }

        private static int OrderWindows(ChoiceProbe probe)
            => probe.Records.Count(r => r.Kind == ChoiceRequest.Kind.SelectTriggerOrder);

        /// <summary>排序窗回包后真正入栈的效果 id（按入栈顺序）。</summary>
        private static List<string> StackedEffectIds(GameInitializer g)
            => g.StackManager.Entries
                .Where(e => e.EffectDataEffect != null)
                .Select(e => e.EffectDataEffect.EffectId)
                .ToList();

        /// <summary>固定随机源：`Next` 恒返回池中的第 N 项（混乱落点可复现）。</summary>
        private sealed class FixedIndexRng : Script.Game.IRandomSource
        {
            private readonly int _index;
            public FixedIndexRng(int index) => _index = index;
            public int Next(int maxExclusive) => maxExclusive <= 0 ? 0 : System.Math.Min(_index, maxExclusive - 1);
            public int Next(int minInclusive, int maxExclusive)
                => minInclusive + (maxExclusive <= minInclusive ? 0 : System.Math.Min(_index, maxExclusive - minInclusive - 1));
            public void Shuffle<T>(IList<T> list) { }   // 本用例不依赖洗牌
        }

        /// <summary>【死】领域 ＋ 模板层持续授予「混乱」的角色（现身落点由混乱决定）。</summary>
        private static CardInstance DeathDomainConfused(GameInitializer g, int pid, string tag)
        {
            var t = JzWmFixture.Probe(tag, "人类");
            t.Cost = 0;
            t.MagicDomains = new Godot.Collections.Array<MagicDomain> { MagicDomain.Death };
            t.EffectDataList.Add(new EffectData
            {
                EffectId = tag + "_confusion",
                CardText = "混乱",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                Duration = "常驻",
                ContinuousGrants = new Godot.Collections.Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = ConfusionEntryRule.Keyword, Amount = 1 },
                },
            });
            var c = g.CardManager.CreateCardInstance(t, pid);
            g.ZoneManager.MoveToHand(c, pid);
            Assert.IsTrue(c.MagicDomains != null && c.MagicDomains.Contains(MagicDomain.Death), "前置：【死】领域角色");
            return c;
        }

        // ============================================================
        // JZ-F01 · 同一次原子操作里的全部合格触发只开一个排序窗
        // ============================================================
        /// <summary>
        /// **付费现身**：JZ058 噩梦残像（灵体，现身触发：遏制1）在 JZ064 幽灵鲸（触发：另一个本方灵体进场）
        /// 所在地区现身。两条触发同属 P1 ⇒ 必须在**同一个**排序窗里一次列出两条
        /// （旧实现：现身先发进场、再发现身，两个发点各自成批 ⇒ 两窗各一条）。
        ///
        /// 断言面：窗数＝1；该窗候选＝2；`OrderContextId` 非空（同一窗口的标识）；顺序可换
        /// （正序/逆序两次运行，入栈顺序随之改变）；两条触发**各入栈一次**。
        /// </summary>
        [Scenario("SCN-JZ-F01-PAID-REVEAL-ONE-ORDER-BATCH")]
        public void TestF01_JZ058与JZ064付费现身同窗两条且顺序可换()
        {
            var forward = RunPaidReveal(swap: false);
            Assert.AreEqual(1, forward.Windows.Count,
                $"★付费现身：两条触发必须合批到一个排序窗（实际 {forward.Windows.Count} 个；记录=[{forward.Kinds}]）");
            Assert.AreEqual(2, forward.Windows[0].OptionCount,
                $"★同一窗必须一次列出两条触发（实际候选 {forward.Windows[0].OptionCount}）");
            Assert.IsFalse(string.IsNullOrEmpty(forward.Windows[0].OrderContextId),
                "排序窗必须带 OrderContextId（客户端据此复用同一窗口）");
            Assert.AreEqual(1, forward.EffectIds.Count(id => id == "JZ058_2_Curb1"),
                "★JZ058 现身触发只入栈一次");
            Assert.AreEqual(1, forward.EffectIds.Count(id => id == "JZ064_2_SelfTriggerOnOtherSpiritEnter"),
                "★JZ064 进场触发只入栈一次");
            Assert.AreEqual(2, forward.EffectIds.Count, "本窗只应产生这两条触发条目");

            var reversed = RunPaidReveal(swap: true);
            Assert.AreEqual(1, reversed.Windows.Count, "逆序运行同样只有一个排序窗");
            Assert.AreEqual(2, reversed.Windows[0].OptionCount, "逆序运行同样一次列出两条");
            Assert.IsTrue(reversed.Windows[0].OrderContextId?.StartsWith("trig_") == true,
                $"OrderContextId 应形如 trig_<owner>_…（实际 {reversed.Windows[0].OrderContextId ?? "空"}）");
            Assert.AreEqual(1, reversed.EffectIds.Count(id => id == "JZ058_2_Curb1"), "逆序运行 JZ058 也只入栈一次");
            Assert.AreEqual(1, reversed.EffectIds.Count(id => id == "JZ064_2_SelfTriggerOnOtherSpiritEnter"),
                "逆序运行 JZ064 也只入栈一次");
            Assert.AreNotEqual(forward.EffectIds[0], reversed.EffectIds[0],
                "★顺序可换：两次回包顺序不同 ⇒ 入栈顺序必须不同（旧实现两个窗各一条，玩家没有换序余地）");
        }

        private sealed class PaidRun
        {
            public List<ChoiceProbe.Record> Windows = new List<ChoiceProbe.Record>();
            public List<string> EffectIds = new List<string>();
            public string Kinds = "";
        }

        private static PaidRun RunPaidReveal(bool swap)
        {
            var g = NewGame(2, out var areas);
            // 有 `ITriggerView` 时排序走视图（直接入栈），**不经网关** ⇒ 想验"排序窗"就必须让视图退场，
            // 由 `ChoiceProbe` 接住 `SelectTriggerOrder`（生产联机路径就是这一条）。
            g.TurnManager.SetTriggerView(null);
            BtFixture.Action(g);
            g.PlayerManager.GrantTemporaryMana(1, 10);
            JzWmFixture.Asset(g, 1, CardColor.Purple);   // JZ058／JZ064 都是【紫色】忠诚 1（只按资产区颜色计数）
            JzWmFixture.Field(g, Load("JZ", "JZ064_youlingjing"), 1, 0);
            JzWmFixture.Settle(g);

            var afterimage = g.CardManager.CreateCardInstance(Load("JZ", "JZ058_emengcanxiang"), 1);
            g.ZoneManager.MoveToHand(afterimage, 1);
            Assert.IsTrue(g.PlayerActionService.DeployCovert(1, afterimage.UID, areas[0]), "暗藏派遣应成功");
            Assert.IsTrue(afterimage.IsCovert, "前置：暗藏者");

            var probe = Attach(g, swap);
            probe.Records.Clear();
            Assert.IsTrue(g.TurnManager.RevealCovert(1, afterimage.UID), "付费现身应成功");
            // 现身是**入堆叠**动作：翻面与"整批派发"都发生在结算那一步 ⇒ 先推进一步再取证。
            JzWmFixture.Invoke(g, "ResolveStackTop");

            var run = new PaidRun
            {
                Windows = probe.Records.Where(r => r.Kind == ChoiceRequest.Kind.SelectTriggerOrder).ToList(),
                EffectIds = StackedEffectIds(g),
                Kinds = string.Join(",", probe.Records.Select(r => r.Kind.ToString())),
            };
            JzWmFixture.Settle(g);
            Assert.IsFalse(afterimage.IsCovert, "现身结算后应已翻正");
            Assert.AreEqual(CardZone.AreaZone, afterimage.CurrentZone, "现身结算回地区");
            return run;
        }

        /// <summary>
        /// **效果现身**：`ActionVerb.Uncover` 令暗藏的 JZ058 翻面。
        /// 全卡池目前没有"以效果令**他人**现身"的实卡（`Uncover`/`Flicker` 的 `Args[0]` 一律是"自身"），
        /// 故驱动用**真实原语 + 真实发入口** `ActivateAbility`，卡侧只做载体——断言的是共享路径，
        /// 不是某张卡的特判（与方案「若原场景不能复现，记录具体入口和证据」口径一致）。
        /// </summary>
        [Scenario("SCN-JZ-F01-EFFECT-REVEAL-ONE-ORDER-BATCH")]
        public void TestF01_JZ058与JZ064效果现身同窗两条()
        {
            var g = NewGame(2, out var areas);
            g.TurnManager.SetTriggerView(null);          // 同上：让排序走网关，才看得到排序窗
            BtFixture.Action(g);
            JzWmFixture.Asset(g, 1, CardColor.Purple);   // JZ058 的【紫色】忠诚 1
            JzWmFixture.Field(g, Load("JZ", "JZ064_youlingjing"), 1, 0);
            JzWmFixture.Settle(g);

            var driver = JzWmFixture.Field(g, JzWmFixture.Probe("f01-driver", "人类"), 1, 1);
            var afterimage = g.CardManager.CreateCardInstance(Load("JZ", "JZ058_emengcanxiang"), 1);
            g.ZoneManager.MoveToHand(afterimage, 1);
            Assert.IsTrue(g.PlayerActionService.DeployCovert(1, afterimage.UID, areas[0]), "暗藏派遣应成功");

            var uncover = new EffectData
            {
                EffectId = "f01_uncover_target",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "行动",
                Cost = 0,
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = false },
                Actions = new Godot.Collections.Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Uncover,
                        Args = new Godot.Collections.Array<string> { "目标" },
                    },
                },
            };
            driver.PlayerTemplate.EffectDataList.Add(uncover);

            var probe = Attach(g);
            probe.Records.Clear();
            Assert.IsTrue(g.EffectEngine.ActivateAbility(driver, uncover, afterimage, -1, null, null),
                "效果现身应能发动");
            JzWmFixture.Invoke(g, "ResolveStackTop");   // 同上：翻面在结算那一步

            var windows = probe.Records.Where(r => r.Kind == ChoiceRequest.Kind.SelectTriggerOrder).ToList();
            Assert.AreEqual(1, windows.Count,
                $"★效果现身：同样只能有一个排序窗（实际 {windows.Count} 个）");
            Assert.AreEqual(2, windows[0].OptionCount,
                $"★同一窗一次列出两条（实际候选 {windows[0].OptionCount}）");
            var ids = StackedEffectIds(g);
            Assert.AreEqual(1, ids.Count(id => id == "JZ058_2_Curb1"), "JZ058 现身触发只入栈一次");
            Assert.AreEqual(1, ids.Count(id => id == "JZ064_2_SelfTriggerOnOtherSpiritEnter"), "JZ064 进场触发只入栈一次");
            JzWmFixture.Settle(g);
            Assert.IsFalse(afterimage.IsCovert, "效果现身结算后应已翻正");
        }

        // ============================================================
        // JZ-F02 · 付费现身同样按**最终**落点判迟缓
        // ============================================================
        /// <summary>
        /// JZ017 月华独角兽「所有本地区的【死】角色获得迟缓」。付费现身的落点会被「混乱」改判
        /// （`MoveToArea` 唯一出口），迟缓必须按改判后的地区判定：
        ///  · 跨入（暗藏在区外，混乱掷向 JZ017 所在区）⇒ 必须横置；
        ///  · 跨出（暗藏在 JZ017 所在区，混乱掷向区外）⇒ 不得横置。
        /// 两个方向同时守住"横置还原只补原值、不覆写迟缓"（JZ-RF01 的既有口径）。
        /// </summary>
        [Scenario("SCN-JZ-F02-PAID-REVEAL-FINAL-AREA-SLOW")]
        public void TestF02_JZ017付费现身按最终落点迟缓两方向()
        {
            // ① 跨入
            {
                var g = NewGame(3, out var areas);
                BtFixture.Action(g);
                g.PlayerManager.GrantTemporaryMana(1, 10);
                JzWmFixture.Field(g, Load("JZ", "JZ017_yuehuadujiaoshou"), 1, 0);

                var death = DeathDomainConfused(g, 1, "f02-in");
                Assert.IsTrue(g.PlayerActionService.DeployCovert(1, death.UID, areas[1]), "暗藏派遣到区外");
                Assert.AreEqual(areas[1], death.ZoneDetailId, "前置：暗藏在无光环的地区");
                Assert.IsFalse(death.IsTapped, "前置：背面不参与持续效果");

                Attach(g);
                g.TurnManager.SetRandomSource(new FixedIndexRng(0));   // 池内首项＝areas[0]
                Assert.IsTrue(g.TurnManager.RevealCovert(1, death.UID), "付费现身应成功");
                JzWmFixture.Settle(g);

                Assert.IsFalse(death.IsCovert, "应已翻正");
                Assert.AreEqual(areas[0], death.ZoneDetailId, "混乱必须把落点改到 JZ017 所在区");
                Assert.IsTrue(death.IsTapped, "★跨入：迟缓按**最终**地区授予（旧实现按旧落点判 ⇒ 不横置）");
            }

            // ② 跨出
            {
                var g = NewGame(3, out var areas);
                BtFixture.Action(g);
                g.PlayerManager.GrantTemporaryMana(1, 10);
                JzWmFixture.Field(g, Load("JZ", "JZ017_yuehuadujiaoshou"), 1, 0);

                var death = DeathDomainConfused(g, 1, "f02-out");
                Assert.IsTrue(g.PlayerActionService.DeployCovert(1, death.UID, areas[0]), "暗藏派遣到光环区");
                Assert.AreEqual(areas[0], death.ZoneDetailId, "前置：暗藏在光环地区");

                Attach(g);
                g.TurnManager.SetRandomSource(new FixedIndexRng(1));   // 池内第二项＝areas[1]
                Assert.IsTrue(g.TurnManager.RevealCovert(1, death.UID), "付费现身应成功");
                JzWmFixture.Settle(g);

                Assert.IsFalse(death.IsCovert, "应已翻正");
                Assert.AreEqual(areas[1], death.ZoneDetailId, "混乱必须把落点改到区外");
                Assert.IsFalse(death.IsTapped, "★跨出：最终地区不授迟缓");
            }
        }

        // ============================================================
        // JZ-F03 · 墓地来源资格（印刷 ∪ 效果授予）逐座位投影
        // ============================================================
        /// <summary>
        /// JZ052 大维齐尔迈哈穆德「你可以从墓地中正面打出【死】领域的角色牌」。
        ///
        /// 面板要给不给操作，只能读服务端算好的结论——印刷标志 `PlayableFromGraveyard` 客户端看得到，
        /// **效果授予的许可**只在服务端 `EffectEngine` 里（旧实现因此让"JZ052 在场的墓地卡双击毫无反应"）。
        /// 本用例钉住投影本身：逐座位、两种来源合一、对手墓地与不合领域一律不进。
        /// </summary>
        [Scenario("SCN-JZ-F03-GRAVE-PLAY-PROJECTION")]
        public void TestF03_JZ052墓地来源资格逐座位投影()
        {
            var g = NewGame(2, out var areas);
            Attach(g);
            BtFixture.Action(g);
            g.PlayerManager.GrantTemporaryMana(1, 10);
            JzWmFixture.Asset(g, 1, CardColor.Black, MagicDomain.Death);   // JZ049 的【黑色】忠诚 2
            JzWmFixture.Asset(g, 1, CardColor.Black, MagicDomain.Death);

            var vizier = JzWmFixture.Field(g, Load("JZ", "JZ052_daweiqiermaihamude"), 1, 0);
            JzWmFixture.Settle(g);

            var deathChar = g.CardManager.CreateCardInstance(Load("JZ", "JZ049_panshanxingshi"), 1);
            g.ZoneManager.MoveToGraveyard(deathChar, 1);
            var bloodChar = g.CardManager.CreateCardInstance(Load("JZ", "JZ017_yuehuadujiaoshou"), 1);
            g.ZoneManager.MoveToGraveyard(bloodChar, 1);
            var enemyDeath = g.CardManager.CreateCardInstance(Load("JZ", "JZ049_panshanxingshi"), 2);
            g.ZoneManager.MoveToGraveyard(enemyDeath, 2);
            var printed = g.CardManager.CreateCardInstance(Load("JC", "JC085_fushengxingshi"), 1);
            g.ZoneManager.MoveToGraveyard(printed, 1);

            var v1 = g.BuildSnapshotFor(1).View;
            var v2 = g.BuildSnapshotFor(2).View;
            Assert.IsNotNull(v1, "应生成座位1 的合法性投影");
            Assert.IsNotNull(v2, "应生成座位2 的合法性投影");

            Assert.IsTrue(v1.GraveyardPlayUids.Contains(deathChar.UID),
                "★效果授予的【死】角色必须进本座位投影（否则面板不给操作）");
            Assert.IsTrue(v1.GraveyardPlayUids.Contains(printed.UID),
                "印刷『墓地行动』的卡同样在投影里（两种来源合一）");
            Assert.IsFalse(v1.GraveyardPlayUids.Contains(bloodChar.UID),
                "非【死】领域角色不得进投影（许可只覆盖【死】）");
            Assert.IsFalse(v1.GraveyardPlayUids.Contains(enemyDeath.UID),
                "★对手墓地的牌不得进本座位投影");
            Assert.IsFalse(v2.GraveyardPlayUids.Contains(deathChar.UID),
                "★逐座位：对手无权从我墓地打出");
            Assert.IsTrue(v1.PlayTargets.Exists(x => x != null && x.SourceUid == deathChar.UID),
                "授权卡必须有自己的『合法卡目标』条目（客户端据此决定是否起手/高亮）");

            // 撤权：JZ052 离场 ⇒ 投影立刻不再承认那张【死】角色（面板随即不再提供操作）
            g.CardManager.MoveCardToGraveyard(vizier);
            JzWmFixture.Settle(g);
            var v1After = g.BuildSnapshotFor(1).View;
            Assert.IsFalse(v1After.GraveyardPlayUids.Contains(deathChar.UID),
                "★许可来源离场 ⇒ 投影立即撤权");
        }

        // ============================================================
        // JZ-F04 · 检索只展示"本次真正取走"的牌
        // ============================================================
        /// <summary>
        /// 「至多 N 张 ＋ 展示」：`LandSearchPicks` 的展示循环把"是否取满"写成
        /// `landed.Count < take`，而那一刻 `landed` **必然为空** ⇒ 条件恒真 ⇒ 全部候选被公开
        /// （卡文只允许展示被取走的那几张）。这里用合成检索动作取证：3 张匹配、至多 2 张、带展示
        /// ⇒ 恰好公开 2 张、进手 2 张，第 3 张仍留在牌库且**没有**被公开。
        /// </summary>
        [Scenario("SCN-JZ-F04-SEARCH-REVEAL-ONLY-TAKEN")]
        public void TestF04_至多两张检索只展示被取走的两张()
        {
            var g = NewGame(2, out var areas);
            BtFixture.Action(g);
            var src = JzWmFixture.Field(g, JzWmFixture.Probe("f04-src", "人类"), 1, 0);

            var wanted = new List<CardInstance>();
            for (int i = 0; i < 3; i++)
            {
                var t = JzWmFixture.Probe("f04-vamp-" + i, "吸血鬼");
                t.CategoryFlag = CardCategory.Character;
                var c = g.CardManager.CreateCardInstance(t, 1);
                g.ZoneManager.MoveToDeckBottom(c, 1, false);
                wanted.Add(c);
            }
            var filler = g.CardManager.CreateCardInstance(JzWmFixture.Probe("f04-filler", "人类"), 1);
            g.ZoneManager.MoveToDeckBottom(filler, 1, false);

            var ability = new EffectData
            {
                EffectId = "f04_search_multi_show",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "行动",
                Cost = 0,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Godot.Collections.Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Search,
                        Args = new Godot.Collections.Array<string>
                        {
                            "类别:角色;子类别:吸血鬼", "手牌", "展示", "牌库", "自己", "", "至多2",
                        },
                    },
                },
            };
            src.PlayerTemplate.EffectDataList.Add(ability);

            var revealed = new List<CardInstance>();
            var bus = UiNotificationBus.Instance;
            Assert.IsNotNull(bus, "应有 UI 通知总线");
            System.Action<CardInstance, int> onRevealed = (card, by) =>
            {
                if (card != null && wanted.Contains(card)) revealed.Add(card);
            };
            bus.CardRevealed += onRevealed;
            try
            {
                // 不装网关：走**确定性**落地路径（`LandSearchPicks` 取前 take 张），
                // 这正是本用例要取证的那条（联机多选路径 `SearchMultiViaGatewayForAsync` 只展示 `landed`）。
                Assert.IsTrue(g.EffectEngine.ActivateAbility(src, ability, null, -1, null, null), "检索应能发动");
                JzWmFixture.Settle(g);
            }
            finally
            {
                bus.CardRevealed -= onRevealed;
            }

            var inHand = wanted.Where(c => c.CurrentZone == CardZone.Hand).ToList();
            Assert.AreEqual(2, inHand.Count, "至多 2 张：应取走 2 张");
            Assert.AreEqual(2, revealed.Count,
                $"★只公开被取走的那 2 张（实际公开 {revealed.Count} 张：{string.Join(",", revealed.Select(c => c.UID))}）");
            foreach (var c in inHand)
                Assert.IsTrue(revealed.Contains(c), $"{c.UID} 被取走就必须公开");
            var leftover = wanted.Except(inHand).ToList();
            Assert.AreEqual(1, leftover.Count, "应有 1 张没被取走");
            Assert.IsFalse(revealed.Contains(leftover[0]), "★没被取走的候选不得公开");
            Assert.AreEqual(CardZone.Deck, leftover[0].CurrentZone, "没被取走的候选留在牌库");
        }

        /// <summary>
        /// JZ028 霍瓦特·爱弗罗德②「每当敌方玩家弃牌时，自你牌库顶的四张牌中寻找一张吸血鬼角色牌，
        /// 将该牌**展示后**以暗藏者状态置于本地区，然后将其余的牌洗回牌库」。
        ///
        /// 单选路径的既有实现在"展示 → 摘牌 → 暗藏落地"顺序上已正确，本用例把它钉成回归：
        ///  · 顶 4 里有**两张**吸血鬼 ⇒ 只公开**被选中的那张**（另一张不得顺手公开）；
        ///  · 公开发生在**迁区之前**（事件回调里该牌仍在牌库）；
        ///  · 落地后是暗藏者、在 JZ028 本地区；其余牌洗回牌库。
        /// </summary>
        [Scenario("SCN-JZ-F04-JZ028-REVEAL-ONLY-PICKED")]
        public void TestF04_JZ028只公开所选吸血鬼并按顺序暗藏入场()
        {
            var g = NewGame(2, out var areas);
            var source = JzWmFixture.Field(g, Load("JZ", "JZ028_huowateaifuluode"), 1, 0);
            JzWmFixture.Settle(g);

            // 牌库顶 4 张＝（顶）chosen、second、filler、filler ⇒ 两张吸血鬼都在「顶4」窗口内
            for (int i = 0; i < 3; i++)
                g.ZoneManager.MoveToDeckTop(g.CardManager.CreateCardInstance(JzWmFixture.Probe("f04-b" + i), 1), 1, true);
            var second = g.CardManager.CreateCardInstance(JzWmFixture.Probe("f04-vamp-b", "吸血鬼"), 1);
            g.ZoneManager.MoveToDeckTop(second, 1, true);
            var chosen = g.CardManager.CreateCardInstance(JzWmFixture.Probe("f04-vamp-a", "吸血鬼"), 1);
            g.ZoneManager.MoveToDeckTop(chosen, 1, true);

            var revealed = new List<CardInstance>();
            CardZone? zoneAtReveal = null;
            var bus = UiNotificationBus.Instance;
            System.Action<CardInstance, int> onRevealed = (card, by) =>
            {
                if (card == null) return;
                if (card.UID != chosen.UID && card.UID != second.UID) return;
                revealed.Add(card);
                if (card.UID == chosen.UID) zoneAtReveal = card.CurrentZone;
            };
            bus.CardRevealed += onRevealed;
            try
            {
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                g.TurnManager.DiscardCards(2, new[] { g.CardManager.GetHandCardsByOwner(2)[0] });
                JzWmFixture.Settle(g);
                Assert.AreEqual(1, gw.PendingCount, "检索窗真的挂起");
                Assert.IsTrue(gw.PendingRequestAt(0).OptionUids.Contains(chosen.UID), "顶 4 内的吸血鬼入候选");
                Assert.IsTrue(gw.PendingRequestAt(0).OptionUids.Contains(second.UID), "同理第二张吸血鬼也在候选里");
                gw.AnswerAt(0, chosen.UID);
                JzWmFixture.Settle(g);
            }
            finally
            {
                bus.CardRevealed -= onRevealed;
            }

            Assert.IsTrue(chosen.IsCovert, "展示后以暗藏者状态落地");
            Assert.AreEqual(source.ZoneDetailId, chosen.ZoneDetailId, "落在 JZ028 本地区");
            Assert.AreEqual(CardZone.Deck, zoneAtReveal,
                $"★展示必须发生在迁区之前（那一刻仍在牌库，实际 {zoneAtReveal?.ToString() ?? "未收到展示事件"}）");
            Assert.AreEqual(1, revealed.Count,
                $"★只公开被选中的那张（实际公开 {revealed.Count} 张）");
            Assert.AreEqual(chosen.UID, revealed[0].UID, "公开的必须是玩家选中的那张");
            Assert.AreEqual(CardZone.Deck, second.CurrentZone, "另一张吸血鬼洗回牌库");
        }
    }
}
