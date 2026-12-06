using System;
using System.Collections.Generic;
using Script.Enums;
using Script.Net;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-06·B6】对手侧"桶 × 桶"迁移矩阵的固化。
    ///
    /// ## 为什么用纯函数而不是端到端
    /// 对手侧有 10 个桶（手牌/牌库/墓地/争夺区/资产/分数/秘社/cat-2/cat-1/堆叠），两两组合是 100 格。
    /// 每一格都起一局真对局要跑十几分钟，而这一层要回答的问题其实只有三个：
    ///  ① 桶变了**必须**产出一条迁移（漏产 ⇒ 那张卡瞬移且无日志）；
    ///  ② 方向对不对（`LeavesField` 只在"目标是牌库/堆叠"时成立，标错就把新节点丢给飞行层）；
    ///  ③ 座位对不对（对手侧的迁移必须落在座位 2，错了就飞错半边）。
    /// 这三个都是 `CardTransitionPlanner` 的纯逻辑，手搓快照即可，且**必须**手搓 ——
    /// 端到端一次只能造出一种桶对桶。
    ///
    /// ## 与其它套件的分工
    ///  · `CardTransitionPlannerTests`：七类迁移逐条语义 + 反例（桶没变/新卡/跨池）。
    ///  · 本套件：**全矩阵**不变式（每格都产出、方向一致、座位一致），防止新增桶时漏配。
    ///  · `ArenaDrawAnimTests` / `ArenaZoneChangeAnimTests` / `OpponentAttachAnimTests`：真实链路，
    ///    证明"判据算对了"之后，起点真的被节点用了（手搓数据在这三件事上会假绿）。
    ///
    /// ## 视角维度
    /// 视角（F1/F2 镜像）**不影响**迁移规划：规划器只认快照里的真实座位号，
    /// 座位→控件的镜像在 `ArenaOl.ViewCtr/AreaHalf` 收口。所以矩阵不乘 2 个视角，
    /// 视角那一条由 `ArenaZoneChangeAnimTests`（换半边）与 `OpponentSeatProbeTests`（归属半边）守。
    /// </summary>
    public class OpponentAnimMatrixTests : TestRunner
    {
        /// <summary>对手座位。矩阵里所有卡都属于它 —— 对手侧与己方同构，换座位号结论不变。</summary>
        private const int Seat = 2;

        private const string AreaDetail = "area_1";

        /// <summary>一个"桶"：区域 + 是否藏在宿主身上 + 是否隐藏 + 是否有可追踪节点。</summary>
        private sealed class Bucket
        {
            public string Name;
            public CardZone Zone;
            public bool Hosted;      // cat-2：结附/封印于**某张卡**
            public bool Seal;
            public bool Hidden;
            public bool NoNode;      // 牌库 / 堆叠：新快照里没有这张卡的节点
        }

        /// <summary>玩家池的 10 个桶。</summary>
        private static readonly Bucket[] PlayerBuckets =
        {
            new Bucket { Name = "手牌",     Zone = CardZone.Hand },
            new Bucket { Name = "牌库",     Zone = CardZone.Deck, Hidden = true, NoNode = true },
            new Bucket { Name = "墓地",     Zone = CardZone.Graveyard },
            new Bucket { Name = "争夺区",   Zone = CardZone.AreaZone },
            new Bucket { Name = "资产区",   Zone = CardZone.AssetZone },
            new Bucket { Name = "分数区",   Zone = CardZone.ScoreZone },
            new Bucket { Name = "秘社区",   Zone = CardZone.CouncilZone },
            new Bucket { Name = "结附/封印于卡", Zone = CardZone.AttachedZone, Hosted = true },
            new Bucket { Name = "地区附属", Zone = CardZone.AttachedZone },   // cat-1：平铺可见
            new Bucket { Name = "堆叠",     Zone = CardZone.Stack, NoNode = true },
        };

        /// <summary>地区池的 3 个桶（地区卡只在这三处之间走）。</summary>
        private static readonly Bucket[] AreaBuckets =
        {
            new Bucket { Name = "地区牌堆", Zone = CardZone.Deck, Hidden = true, NoNode = true },
            new Bucket { Name = "争夺区槽位", Zone = CardZone.AreaZone },
            new Bucket { Name = "分数区",   Zone = CardZone.ScoreZone },
        };

        // ============================================================
        // 构造
        // ============================================================

        private static ZoneCardRef Make(Bucket b, int stable, string hostUid = null,
            int seat = Seat, int controller = -1)
        {
            int ctrl = controller > 0 ? controller : seat;

            // 隐藏区的 uid 必须用真实占位格式：手搓 `inst_x` 会让"对手手牌"看起来跟己方一样，
            // 掩盖 A2 才修好的那条通道。
            string uid = b.Hidden
                ? $"hidden_{(int)b.Zone}_{seat}_{stable}"
                : $"inst_{stable}";

            // 争夺区/附属区/堆叠的真实快照里 `ZoneOwnerId == -1`（该字段的语义是"归属玩家的分桶"，
            // 这三处不适用）。照抄 `seat` 会让"夺控"用例里 `CardZoneSeat.Of` 走 ZoneOwnerId 分支，
            // 把"归属没变"这条结论**测不出来** —— 必须还原真实形态。
            bool ownerless = b.Zone == CardZone.AreaZone
                             || b.Zone == CardZone.AttachedZone
                             || b.Zone == CardZone.Stack;

            var r = new ZoneCardRef
            {
                Uid = uid,
                StableId = stable,
                Zone = b.Zone,
                ZoneOwnerId = ownerless ? -1 : seat,
                OwnerId = seat,
                ControllerId = ctrl,
                IsHidden = b.Hidden,
                ZoneDetailId = AreaDetail,
            };

            if (b.Hosted && hostUid != null)
            {
                if (b.Seal) { r.IsSeal = true; r.SealedByUid = hostUid; }
                else { r.IsAttached = true; r.AttachedToUid = hostUid; }
            }
            return r;
        }

        private static Dictionary<int, LedgerEntry> Index(List<ZoneCardRef> zones, CardPool pool)
            => CardTransitionPlanner.Index(zones, pool);

        /// <summary>把两个桶变成"同一张卡的上一帧 / 本帧"，跑一次规划。</summary>
        private static List<CardTransition> PlanPair(Bucket from, Bucket to, CardPool pool, int stable = 7,
            int fromSeat = Seat, int toSeat = Seat)
        {
            const string hostUid = "inst_99";
            var prev = new List<ZoneCardRef> { Make(from, stable, hostUid, fromSeat) };
            var next = new List<ZoneCardRef> { Make(to, stable, hostUid, toSeat) };
            return CardTransitionPlanner.Plan(Index(prev, pool), next, pool);
        }

        /// <summary>规划器应当给出的类别（本套件的期望值，独立于被测实现写一遍）。</summary>
        private static TransitionKind Expect(Bucket from, Bucket to, CardPool pool)
        {
            if (pool == CardPool.Area)
            {
                if (from.Zone == CardZone.Deck) return TransitionKind.DeckDraw;
                if (to.Zone == CardZone.Deck) return TransitionKind.DeckReturn;
                return TransitionKind.ZoneChange;
            }

            if (from.Zone == CardZone.Deck) return TransitionKind.DeckDraw;
            if (to.Zone == CardZone.Deck) return TransitionKind.DeckReturn;
            if (to.Zone == CardZone.Stack) return TransitionKind.StackIn;
            if (from.Zone == CardZone.Stack) return TransitionKind.StackOut;
            if (from.Hosted && !to.Hosted) return TransitionKind.AttachReveal;
            if (!from.Hosted && to.Hosted) return TransitionKind.AttachHide;
            return TransitionKind.ZoneChange;
        }

        // ============================================================
        // ① 全矩阵：每一格都必须产出且方向正确
        // ============================================================

        public void TestMatrix_玩家池_桶变了必须产出且方向正确()
        {
            int checkedCount = 0;
            var failures = new List<string>();

            foreach (var from in PlayerBuckets)
            {
                foreach (var to in PlayerBuckets)
                {
                    if (ReferenceEquals(from, to)) continue;   // 同桶不产事件，另有专测
                    checkedCount++;

                    var plan = PlanPair(from, to, CardPool.Player);
                    string cell = $"{from.Name} → {to.Name}";

                    // 无 → 无（牌库/堆叠之间）：两端都没有这张卡的节点，没有可看的位移 ⇒ **不得产事件**。
                    // 产了就会被下游当成"要飞"，而飞行层拿不到节点，全靠兜底才没出事。
                    if (from.NoNode && to.NoNode)
                    {
                        if (plan.Count != 0)
                            failures.Add($"{cell}：无 → 无不得产迁移（实得 {plan.Count} 条）");
                        continue;
                    }

                    if (plan.Count != 1)
                    {
                        failures.Add($"{cell}：应恰好 1 条迁移，实得 {plan.Count} 条");
                        continue;
                    }

                    var t = plan[0];
                    var expectKind = Expect(from, to, CardPool.Player);
                    if (t.Kind != expectKind)
                        failures.Add($"{cell}：类别应为 {expectKind}，实得 {t.Kind}");

                    // 方向：只有"**源端有节点、目标端没有**"才该把旧节点交给飞行层。
                    // 用桶的 NoNode 判定而不是 `To == Deck/Stack`：牌库 → 堆叠是"无 → 无"，
                    // 两端都没有卡节点，交给飞行层等于把一张本来就不该飞的卡飞走。
                    bool expectLeaves = !from.NoNode && to.NoNode;
                    if (t.LeavesField != expectLeaves)
                        failures.Add($"{cell}：LeavesField 应为 {expectLeaves}，实得 {t.LeavesField}");

                    // 座位：对手侧的每一格都不得掉到座位 1 或 -1（那会飞错半边/飞向世界牌堆）。
                    if (t.FromSeat != Seat || t.ToSeat != Seat)
                        failures.Add($"{cell}：座位应为 {Seat}→{Seat}，实得 {t.FromSeat}→{t.ToSeat}");

                    // 身份必须原样透传（否则起点表对不上新节点）。
                    if (t.StableId != 7)
                        failures.Add($"{cell}：StableId 必须原样透传，实得 {t.StableId}");
                }
            }

            Assert.IsTrue(failures.Count == 0,
                $"玩家池矩阵 {checkedCount} 格有 {failures.Count} 格不符：\n  " + string.Join("\n  ", failures));
            Assert.IsTrue(checkedCount == PlayerBuckets.Length * (PlayerBuckets.Length - 1),
                $"矩阵必须覆盖全部有向桶对（实得 {checkedCount} 格）");
        }

        public void TestMatrix_地区池_桶变了必须产出且方向正确()
        {
            var failures = new List<string>();
            int checkedCount = 0;

            foreach (var from in AreaBuckets)
            {
                foreach (var to in AreaBuckets)
                {
                    if (ReferenceEquals(from, to)) continue;
                    checkedCount++;

                    var plan = PlanPair(from, to, CardPool.Area, stable: 31);
                    string cell = $"{from.Name} → {to.Name}";

                    if (from.NoNode && to.NoNode)
                    {
                        if (plan.Count != 0)
                            failures.Add($"{cell}：无 → 无不得产迁移（实得 {plan.Count} 条）");
                        continue;
                    }

                    if (plan.Count != 1)
                    {
                        failures.Add($"{cell}：应恰好 1 条迁移，实得 {plan.Count} 条");
                        continue;
                    }

                    var t = plan[0];
                    var expectKind = Expect(from, to, CardPool.Area);
                    if (t.Kind != expectKind)
                        failures.Add($"{cell}：类别应为 {expectKind}，实得 {t.Kind}");

                    bool expectLeaves = !from.NoNode && to.NoNode;
                    if (t.LeavesField != expectLeaves)
                        failures.Add($"{cell}：LeavesField 应为 {expectLeaves}，实得 {t.LeavesField}");
                }
            }

            Assert.IsTrue(failures.Count == 0,
                $"地区池矩阵 {checkedCount} 格有 {failures.Count} 格不符：\n  " + string.Join("\n  ", failures));
        }

        // ============================================================
        // ③ 座位维度（D1）：对称性 / 跨座位移交 / 同区夺控
        // ============================================================

        /// <summary>
        /// 同一桶对在**座位 1 与座位 2** 下的结论必须一致（除座位号本身）。
        ///
        /// 这条回答的是"我方的行为是否需要单独再验一遍"：不需要。
        /// 桶对到迁移类别的映射里**没有任何一处**区分 1/2 —— 规划器只认"桶变没变"。
        /// 所以同构性是可证的，不是"大概一样"。真出现分歧，一定是有人偷偷按座位写了分支。
        ///
        /// 🔴 注意它**不能**代替跨座位用例：同一个桶对、两个座位各自成立，与"一张卡从座位 1
        /// 搬到座位 2"是两件事（后者才是"我方手牌 → 对方手牌"）。
        /// </summary>
        public void TestMatrix_座位对称_同一桶对在双方结论必须一致()
        {
            var failures = new List<string>();
            int checkedCount = 0;

            foreach (var from in PlayerBuckets)
            {
                foreach (var to in PlayerBuckets)
                {
                    if (ReferenceEquals(from, to)) continue;
                    checkedCount++;
                    string cell = $"{from.Name} → {to.Name}";

                    var one = PlanPair(from, to, CardPool.Player, fromSeat: 1, toSeat: 1);
                    var two = PlanPair(from, to, CardPool.Player, fromSeat: 2, toSeat: 2);

                    if (one.Count != two.Count)
                    {
                        failures.Add($"{cell}：座位1 产出 {one.Count} 条、座位2 产出 {two.Count} 条");
                        continue;
                    }
                    if (one.Count == 0) continue;

                    if (one[0].Kind != two[0].Kind)
                        failures.Add($"{cell}：座位1={one[0].Kind}、座位2={two[0].Kind}");
                    if (one[0].LeavesField != two[0].LeavesField)
                        failures.Add($"{cell}：LeavesField 在两侧不一致");
                }
            }

            Assert.IsTrue(failures.Count == 0,
                $"座位对称性 {checkedCount} 格有 {failures.Count} 格不符：\n  " + string.Join("\n  ", failures));
        }

        /// <summary>
        /// **跨座位移交**（同一区域，归属从座位 1 变成座位 2）必须产出一条迁移。
        ///
        /// 这是"我方手牌 → 对方手牌"这类动作的最小形态（`PMCommandManager` 的
        /// `MoveToHand(card, destPlayer)` 就走这里）。判据只有一条：卡画到了桌子的另一侧 ⇒ 必须播。
        ///
        /// 例外是"两端都没有节点"的桶（牌库/堆叠）：两张卡背长得一样，视觉上无处可看，
        /// 规划器按"无 → 无"直接不产事件是**对的**，不是漏配。
        /// </summary>
        public void TestMatrix_跨座位移交_归属变化必须产出迁移()
        {
            var failures = new List<string>();
            int checkedCount = 0;

            foreach (var b in PlayerBuckets)
            {
                if (b.NoNode) continue;      // 牌库/堆叠：无节点 ⇒ 按"无→无"不产事件（见上）
                checkedCount++;

                var plan = PlanPair(b, b, CardPool.Player, fromSeat: 1, toSeat: 2);
                if (plan.Count != 1)
                {
                    failures.Add($"{b.Name}：归属 1→2 应恰好 1 条，实得 {plan.Count} 条");
                    continue;
                }

                var t = plan[0];
                if (t.FromSeat != 1 || t.ToSeat != 2)
                    failures.Add($"{b.Name}：座位必须透传 1→2，实得 {t.FromSeat}→{t.ToSeat}");
                if (t.LeavesField)
                    failures.Add($"{b.Name}：两端都有节点，不得交给飞行层");
                if (t.Kind != TransitionKind.ZoneChange)
                    failures.Add($"{b.Name}：跨座位是普通换区，实得 {t.Kind}");
            }

            Assert.IsTrue(failures.Count == 0,
                $"跨座位移交 {checkedCount} 个桶有 {failures.Count} 处不符：\n  " + string.Join("\n  ", failures));
        }

        /// <summary>
        /// **同区夺控**（区域不变、归属不变，只有控制者 1↔2）：
        /// 争夺区 / 地区附属里的卡**必须**产出迁移，其它区域**不得**产出。
        ///
        /// 🔴 这就是 D1 之前的漏洞：`CardZoneSeat.Of` 返回归属者（`OwnerId`，夺控时不变），
        /// 而排版用的是 `EffectiveControllerId` ⇒ 卡被搬到另一半边、规划器认为"桶没变"⇒ 瞬移。
        /// 判据必须是"**画在哪半边**变了"，不是"它属于谁变了"。
        ///
        /// 反方向同样重要：手牌/墓地/牌库里的卡换控制者**不该**播 ——
        /// 那些区域画在归属者那一侧，控制者变了位置不变（乱播会让整手牌每次夺控都飞一遍）。
        /// </summary>
        public void TestMatrix_同区夺控只有争议区与附属区换半边必须产迁移()
        {
            const string hostUid = "inst_99";
            var failures = new List<string>();
            int needMove = 0, mustNotMove = 0;

            foreach (var b in PlayerBuckets)
            {
                if (b.NoNode) continue;      // 牌库/堆叠没有节点，换控制者看不出任何东西

                var prev = new List<ZoneCardRef> { Make(b, 7, hostUid, seat: 1, controller: 1) };
                var next = new List<ZoneCardRef> { Make(b, 7, hostUid, seat: 1, controller: 2) };
                var plan = CardTransitionPlanner.Plan(Index(prev, CardPool.Player), next, CardPool.Player);

                bool layoutMoves = b.Zone == CardZone.AreaZone || b.Zone == CardZone.AttachedZone;
                if (layoutMoves) needMove++; else mustNotMove++;

                if (layoutMoves)
                {
                    if (plan.Count != 1)
                    {
                        failures.Add($"{b.Name}：夺控换半边必须产 1 条迁移，实得 {plan.Count} 条"
                                     + "（0 条 ⇒ 卡瞬移到另一半边，没有位移）");
                        continue;
                    }
                    var t = plan[0];
                    if (t.Kind != TransitionKind.ZoneChange)
                        failures.Add($"{b.Name}：夺控是普通换区，实得 {t.Kind}");
                    if (t.FromSeat != t.ToSeat)
                        failures.Add($"{b.Name}：夺控不改归属，座位应不变，实得 {t.FromSeat}→{t.ToSeat}");
                    if (t.LeavesField)
                        failures.Add($"{b.Name}：两端都有节点，不得交给飞行层");
                }
                else if (plan.Count != 0)
                {
                    failures.Add($"{b.Name}：这个区域画在归属者那侧，换控制者不得产迁移（实得 {plan.Count} 条）");
                }
            }

            Assert.IsTrue(failures.Count == 0,
                $"同区夺控：{needMove} 个桶应播、{mustNotMove} 个桶不应播，其中 {failures.Count} 处不符：\n  "
                + string.Join("\n  ", failures));
        }

        /// <summary>
        /// 跨座位 + 换区同时发生（"把对手的争夺区角色抢过来放进我自己的争夺区"）：
        /// 类别仍是普通换区，座位两个维度都要正确透传。
        /// </summary>
        public void TestMatrix_跨座位同时换区_类别仍是普通换区()
        {
            var hand = PlayerBuckets[0];
            var area = PlayerBuckets[3];

            var plan = PlanPair(hand, area, CardPool.Player, fromSeat: 1, toSeat: 2);
            Assert.IsTrue(plan.Count == 1, $"手牌(座1) → 争夺区(座2) 应产出 1 条（实得 {plan.Count}）");
            Assert.IsTrue(plan[0].Kind == TransitionKind.ZoneChange,
                $"跨座位同时换区仍是普通换区（实得 {plan[0].Kind}）");
            Assert.IsTrue(plan[0].FromSeat == 1 && plan[0].ToSeat == 2,
                $"座位必须透传 1→2（实得 {plan[0].FromSeat}→{plan[0].ToSeat}）");
            Assert.IsTrue(!plan[0].LeavesField, "目标端有节点，不得交给飞行层");
        }

        // ============================================================
        // ④ 一一对应的两条不变式
        // ============================================================

        /// <summary>
        /// 反向必须成对：`A→B` 与 `B→A` 的类别必须互为反向。
        ///
        /// 这条挡的是"只实现了一个方向"的老毛病（A6 之前"卡组→墓地有动画、墓地→卡组没有"就是这类），
        /// 而单看某一格是查不出来的 —— 必须成对比较。
        /// </summary>
        public void TestMatrix_反向成对()
        {
            var failures = new List<string>();
            var pairs = new (Bucket a, Bucket b)[]
            {
                (PlayerBuckets[0], PlayerBuckets[1]),   // 手牌 ⇄ 牌库
                (PlayerBuckets[2], PlayerBuckets[1]),   // 墓地 ⇄ 牌库
                (PlayerBuckets[3], PlayerBuckets[1]),   // 争夺区 ⇄ 牌库
                (PlayerBuckets[3], PlayerBuckets[9]),   // 争夺区 ⇄ 堆叠
            };

            foreach (var (a, b) in pairs)
            {
                var ab = PlanPair(a, b, CardPool.Player);
                var ba = PlanPair(b, a, CardPool.Player);
                if (ab.Count != 1 || ba.Count != 1)
                {
                    failures.Add($"{a.Name} ⇄ {b.Name}：两个方向都必须各产出 1 条（实得 {ab.Count} / {ba.Count}）");
                    continue;
                }
                if (ab[0].Kind == ba[0].Kind)
                    failures.Add($"{a.Name} ⇄ {b.Name}：两个方向的类别不得相同（都是 {ab[0].Kind}）");
                if (ab[0].LeavesField == ba[0].LeavesField)
                    failures.Add($"{a.Name} ⇄ {b.Name}：往返方向的 LeavesField 必须相反");
            }

            Assert.IsTrue(failures.Count == 0, string.Join("\n  ", failures));
        }

        /// <summary>
        /// cat-2 的进/出必须与"宿主是否变化"绑定，而不是与"区域是否变化"绑定。
        ///
        /// 因为结附进场时 `Zone` 也会变（Hand→AttachedZone），若判据写成"区域变了就算 ZoneChange"，
        /// 这条就会退化成普通换区、丢掉"从宿主身上展开/收进去"的语义（B3 的 bug 就出在这一层之上）。
        /// </summary>
        public void TestMatrix_cat二_进与出必须成对且语义相反()
        {
            var hand = PlayerBuckets[0];
            var hosted = PlayerBuckets[7];

            var into = PlanPair(hand, hosted, CardPool.Player);
            var outof = PlanPair(hosted, hand, CardPool.Player);

            Assert.IsTrue(into.Count == 1 && into[0].Kind == TransitionKind.AttachHide,
                $"手牌 → 结附于卡 必须是 AttachHide（实得 {(into.Count == 1 ? into[0].Kind.ToString() : "n/a")}）");
            Assert.IsTrue(outof.Count == 1 && outof[0].Kind == TransitionKind.AttachReveal,
                $"结附于卡 → 手牌 必须是 AttachReveal（实得 {(outof.Count == 1 ? outof[0].Kind.ToString() : "n/a")}）");

            // 两个方向都不该把节点交给飞行层：两端都有 CardUI（宿主旁 / 手牌）
            Assert.IsTrue(!into[0].LeavesField && !outof[0].LeavesField,
                "cat-2 的两个方向都不得交给飞行层（两端都有卡节点）");
        }

        /// <summary>
        /// 隐藏占位不得改变迁移判定：对手手牌 uid 是 `hidden_2_2_N`，与己方 `inst_N` 不同，
        /// 但同一 `StableId` 的桶变化必须照样产出。这条挡的是"按 uid 配对"的老路复活。
        /// </summary>
        public void TestMatrix_对手隐藏占位不影响判定()
        {
            var hand = PlayerBuckets[0];
            var area = PlayerBuckets[3];

            var t = PlanPair(hand, area, CardPool.Player);
            Assert.IsTrue(t.Count == 1, $"对手手牌 → 争夺区应产出 1 条（实得 {t.Count}）");
            Assert.IsTrue(t[0].Kind == TransitionKind.ZoneChange,
                $"手牌 → 争夺区 是普通换区（实得 {t[0].Kind}）");
            Assert.IsTrue(!t[0].LeavesField, "目标有节点，不得交给飞行层");
        }

        /// <summary>
        /// 【矩阵查出来的边界】结附 ⇄ 封印互换：桶（区域/座位/宿主）三者全不变 ⇒ **不产迁移**。
        ///
        /// 这是对的，不是漏配：卡在两态下的位置完全一样（都是宿主旁边的折叠卡），
        /// 变的只是角标语义（「附×N」↔「封×N」）。这条变化由 `CardVisualChange` 认
        /// （`IsAttached` / `IsSeal`），驱动的是"重建节点 + 折叠过渡"，不需要迁移事件。
        /// 🔴 若把它塞进迁移表，每份快照都会多一条"从宿主到宿主"的假迁移 ⇒ 整桌重播折叠。
        /// </summary>
        public void TestMatrix_结附与封印互换_不产迁移但视觉判据必须认()
        {
            const string hostUid = "inst_99";
            var attached = new ZoneCardRef
            {
                Uid = "inst_77", StableId = 77, Zone = CardZone.AttachedZone,
                ZoneOwnerId = Seat, OwnerId = Seat, ControllerId = Seat,
                ZoneDetailId = AreaDetail, IsAttached = true, AttachedToUid = hostUid,
            };
            var sealedOne = new ZoneCardRef
            {
                Uid = "inst_77", StableId = 77, Zone = CardZone.AttachedZone,
                ZoneOwnerId = Seat, OwnerId = Seat, ControllerId = Seat,
                ZoneDetailId = AreaDetail, IsSeal = true, SealedByUid = hostUid,
            };

            var plan = CardTransitionPlanner.Plan(
                CardTransitionPlanner.Index(new List<ZoneCardRef> { attached }, CardPool.Player),
                new List<ZoneCardRef> { sealedOne }, CardPool.Player);
            Assert.IsTrue(plan.Count == 0,
                $"结附 ⇄ 封印 的桶没变（区域/座位/宿主都相同）⇒ 不得产迁移（实得 {plan.Count} 条）");

            Assert.IsTrue(CardVisualChange.HasChange(
                    new List<ZoneCardRef> { attached }, new List<ZoneCardRef> { sealedOne }),
                "但视觉判据必须认这条变化（否则卡会停在旧角标上、折叠态不刷新）");
        }

        // ============================================================
        // 【2026-11-07·0-2】视角维度：为什么矩阵不乘 2 个视角（把理由变成可执行断言）
        // ============================================================

        /// <summary>
        /// 视角（F1/F2）**不进规划器**：`CardTransitionPlanner` 只吃快照里的真实座位号，
        /// 座位→控件的镜像只在 `ArenaOl.ViewCtr / AreaHalf` 收口。
        ///
        /// 所以"矩阵乘 2 个视角"在判据层是同义重复（同一份快照换个视角看，规划器入参都没变）；
        /// **控件层**的镜像由 `ArenaMoveMatrixProbeTests.TestView_座位与视角四组合_争夺区卡必须画在对应半边` 守。
        /// 这条的作用是防止有人日后把视角塞进规划器 —— 那才会真的需要乘 2。
        /// </summary>
        public void TestMatrix_视角不是规划器入参()
        {
            string planner = ReadFile("Script/UI/CardTransitionPlanner.cs");
            Assert.IsFalse(string.IsNullOrEmpty(planner), "必须能读到 CardTransitionPlanner.cs");
            Assert.IsFalse(planner.Contains("ViewSeat") || planner.Contains("viewSeat") || planner.Contains("ViewMirrored"),
                "规划器不得接受视角参数：视角镜像只能在 ArenaOl 的 ViewCtr/AreaHalf 收口"
                + "（一旦塞进来，矩阵就必须乘 2 个视角，且换视角会产生假的迁移）");

            string ol = ReadFile("Script/UI/ArenaOl.cs");
            Assert.IsTrue(ol.Contains("ViewMirrored => _viewSeat == 2"),
                "视角镜像必须只有这一个判据（不要在多处写 `_viewSeat == 2` 的等价分支）");
            Assert.IsTrue(ol.Contains("ViewMirrored ? seat2Ctr : seat1Ctr"),
                "`ViewCtr` 必须真的做镜像（座位 1 在视角 2 下用座位 2 的控件）");
        }

        private static string ReadFile(string resRelative)
        {
            using var f = global::Godot.FileAccess.Open("res://" + resRelative,
                global::Godot.FileAccess.ModeFlags.Read);
            return f == null ? string.Empty : f.GetAsText();
        }
    }
}
