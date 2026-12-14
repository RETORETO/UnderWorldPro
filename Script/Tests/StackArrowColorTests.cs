using Godot;
using Script.Data.Effects;
using Script.Game.Entities;
using Script.Manager;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-03·用户口径】堆叠箭头配色的回归契约。
    ///
    /// 需求原话：
    ///  · 「红方玩家打出的卡，激活效果箭头红色；蓝方玩家打出的卡，激活效果箭头蓝色」；
    ///  · 「特别地如果是地区效果需要取对象，**由哪个玩家做出选择，箭头就绘制成哪一方的颜色**」；
    ///  · 「箭头如果有类似默认颜色的设置，改为**灰色**，防止取不到玩家的时候蓝方效果显示成红色造成误会」。
    ///
    /// 三条落地要点（本套件逐条钉住）：
    ///  ① 颜色真源 `StackArrowColor`：座位1＝红、座位2＝蓝，与争夺区边框/合计条**同源色**；
    ///     未知归属＝灰（灰阶、绝不含红蓝色相）——旧实现是"非1即蓝"，会把未知当成蓝方。
    ///  ② 归属读 `StackEntry.ControllerId`（服务端权威），不是"牌归谁（OwnerId）"：
    ///     夺控/地区效果里两者不同。回退链仅用于老服务端没下发 ControllerId。
    ///  ③ 服务端"选择者"只有一处推导 `TurnManager.TriggerChooserSeat`，它同时决定
    ///     ①选目标窗推给谁 ②入堆叠的 ControllerId。旧实现两处各有一套回退
    ///     （选目标 `?? t.ControllerId`、箭头 `?? t.OwnerPlayerId`）⇒ 来源卡为空时
    ///     会出现"窗推给了蓝方、箭头却是红方颜色"，正是用户报的那个误会。
    /// </summary>
    public class StackArrowColorTests : TestRunner
    {
        private static string ReadSource(string resPath)
        {
            string abs = ProjectSettings.GlobalizePath(resPath);
            try { return System.IO.File.ReadAllText(abs); }
            catch { return ""; }
        }

        private static bool IsGray(Color c)
            => Mathf.IsEqualApprox(c.R, c.G) && Mathf.IsEqualApprox(c.G, c.B);

        // ============================================================
        // ① 红/蓝：按座位着色，与争夺区同源
        // ============================================================
        public void TestArrow_座位1红_座位2蓝()
        {
            var red = new StackEntry(1, "红方效果");
            var blue = new StackEntry(2, "蓝方效果");

            Color cr = StackArrowColor.ColorOf(red);
            Color cb = StackArrowColor.ColorOf(blue);

            Assert.AreEqual(1, StackArrowColor.SeatOf(red), "座位1 的条目必须判到座位1");
            Assert.AreEqual(2, StackArrowColor.SeatOf(blue), "座位2 的条目必须判到座位2");

            Assert.IsTrue(cr.IsEqualApprox(PlayerSide.ColorOf(1)),
                $"红方箭头必须是红方色（期望 {PlayerSide.ColorOf(1)}，实际 {cr}）—— 与争夺区边框/合计条同源");
            Assert.IsTrue(cb.IsEqualApprox(PlayerSide.ColorOf(2)),
                $"蓝方箭头必须是蓝方色（期望 {PlayerSide.ColorOf(2)}，实际 {cb}）");
            Assert.IsTrue(cr.R > cr.B, $"红方色必须偏红（实际 {cr}）");
            Assert.IsTrue(cb.B > cb.R, $"蓝方色必须偏蓝（实际 {cb}）");
            Assert.IsFalse(cr.IsEqualApprox(cb), "红蓝必须是两种颜色");
        }

        /// <summary>夺控/地区效果：`ControllerId`（谁在操控/谁做的选择）优先于 `OwnerId`（牌原本归谁）。</summary>
        public void TestArrow_控制者优先于拥有者()
        {
            var entry = new StackEntry(1, "被夺控的效果")   // OwnerId=1、ControllerId 先被构造设为 1
            {
                ControllerId = 2,                          // 实际由蓝方操控/选择
            };
            Assert.AreEqual(2, StackArrowColor.SeatOf(entry),
                "箭头归属必须看 ControllerId（谁在发动/谁做的选择），不是 OwnerId（牌原本归谁）");
            Assert.IsTrue(StackArrowColor.ColorOf(entry).IsEqualApprox(PlayerSide.ColorOf(2)),
                "由蓝方做出选择 ⇒ 蓝色箭头");
        }

        /// <summary>老服务端没下发 ControllerId 时的回退，与 `StackManager.ApplySnapshot` 同口径。</summary>
        public void TestArrow_无控制者时回退拥有者()
        {
            var entry = new StackEntry(2, "无控制者") { ControllerId = 0 };
            Assert.AreEqual(2, StackArrowColor.SeatOf(entry),
                "ControllerId 缺失时回退 OwnerId（老服务端快照兼容）");
        }

        // ============================================================
        // ② 默认色＝灰（不是"非1即蓝"）
        // ============================================================
        public void TestArrow_取不到归属时是灰色()
        {
            var unknown = new StackEntry(0, "无归属条目") { ControllerId = 0 };
            Color c = StackArrowColor.ColorOf(unknown);

            Assert.AreEqual(0, StackArrowColor.SeatOf(unknown), "两个归属字段都空 ⇒ 未知（0）");
            Assert.IsTrue(IsGray(c), $"未知归属必须是**灰**（R=G=B，实际 {c}）——" +
                "旧实现 `ControllerId == 1 ? 红 : 蓝` 会把未知画成蓝色，被当成蓝方效果");
            Assert.IsFalse(c.IsEqualApprox(PlayerSide.ColorOf(1)), "默认色不得是红方色");
            Assert.IsFalse(c.IsEqualApprox(PlayerSide.ColorOf(2)), "默认色不得是蓝方色");
            Assert.IsFalse(c.IsEqualApprox(CardBadgeStyle.Gold),
                "默认色也不得用暖金（它仍是某一方的识别色，容易与红/蓝混淆）");
        }

        // ============================================================
        // ③ 服务端"选择者"唯一推导：窗推给谁 == 箭头什么色
        // ============================================================
        /// <summary>
        /// 地区效果（地区卡不是谁"打出"的，来源卡可能为空/已离场）：
        /// 选目标窗推给谁，箭头就是谁的色。这里用「来源为空 + ControllerId=2 + OwnerPlayerId=1」
        /// 复现旧实现在两套回退下会分属两人的情形。
        /// </summary>
        public void TestArrow_地区效果按做选择的一方着色()
        {
            var t = new StackEffectInstance
            {
                Source = null,            // 地区效果：没有"打出的卡"
                OwnerPlayerId = 1,        // 效果归属元数据（旧箭头着色用的就是它）
                ControllerId = 2,         // 实际由蓝方做选择（D32：窗口归属以控制者为准）
            };

            int seat = CallTriggerChooserSeat(t);
            Assert.AreEqual(2, seat,
                "地区效果的选择者必须取 ControllerId（=选目标窗的推送对象 2），" +
                "不能用 OwnerPlayerId（=1）——否则窗推给蓝方、箭头却画成红色");

            var entry = new StackEntry(1, "地区效果") { ControllerId = seat };
            Assert.IsTrue(StackArrowColor.ColorOf(entry).IsEqualApprox(PlayerSide.ColorOf(2)),
                "由蓝方做出选择 ⇒ 箭头蓝色");
        }

        /// <summary>
        /// 【批4·2026-11-12 用户实测·第 4 条】**以"收集那一刻"的快照为准**（`StackEffectInstance.ControllerId`）。
        ///
        /// 🔴 本条 2026-11-12 前断言的正好是**反的**（"来源卡控制者优先，既有语义"）——
        /// 那条旧语义把 bug 锁成了"正确"：来源卡的 `ControllerId` 是**会变**的，
        /// 进墓地时 `ZoneManager.MoveToGraveyard` 走 `TransferOwnership(card, OwnerId)` 把它重置成拥有者；
        /// 夺控（"命令"类效果）也会改它。而触发的"由谁做选择"在**收集那一刻**就定了
        /// （`TriggerRegistry` 用 `card.EffectiveControllerId` 写进实例）。
        /// ⇒ 结算/选目标时去读**当前** `source.ControllerId` 等于读到别人的座位：
        /// 用户实测"我方夺控了对手的 XQ012，XQ012 死亡触发变成由**对手**选择哪个玩家弃牌"。
        ///
        /// 判据：Source 现任控制者=1（比如已回归拥有者）、实例快照=2（收集时是蓝方）⇒ 必须是 2。
        /// </summary>
        public void TestArrow_以收集时快照为准()
        {
            var src = CardFactory("inst_src", controller: 1);
            var t = new StackEffectInstance
            {
                Source = src,
                OwnerPlayerId = 1,
                ControllerId = 2,        // 收集那一刻由蓝方做选择（此后来源卡可能已被重置/夺控）
            };
            Assert.AreEqual(2, CallTriggerChooserSeat(t),
                "『由谁做选择』必须取收集时的快照（`StackEffectInstance.ControllerId`），"
                + "不能读来源卡的**当前** `ControllerId` —— 入墓地把控制者重置成拥有者、夺控会改它，"
                + "两者都会让窗口推给错误的玩家（用户实测：夺控来的卡死亡触发变成对手做选择）");
        }

        /// <summary>快照缺失（实例 `ControllerId` 为 0）时才回退来源卡控制者（死亡前控制者优先）。</summary>
        public void TestArrow_快照缺失时回退来源卡控制者()
        {
            var src = CardFactory("inst_src", controller: 1);
            var t = new StackEffectInstance
            {
                Source = src,
                OwnerPlayerId = 2,
                ControllerId = 0,        // 没写快照（老路径/手工构造）
            };
            Assert.AreEqual(1, CallTriggerChooserSeat(t),
                "实例没带快照 ⇒ 回退来源卡控制者（`EffectEngine.AttributionController`，"
                + "卡已在墓地时取『死前控制者』），最后才用 OwnerPlayerId");
        }

        /// <summary>反射调用私有静态 `TurnManager.TriggerChooserSeat`（唯一推导，必须可被约束）。</summary>
        private static int CallTriggerChooserSeat(StackEffectInstance t)
        {
            var mi = typeof(TurnManager).GetMethod("TriggerChooserSeat",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert.IsNotNull(mi, "TurnManager.TriggerChooserSeat 必须存在（选目标推送与箭头着色的唯一推导）");
            return (int)mi.Invoke(null, new object[] { t });
        }

        private static CardInstance CardFactory(string uid, int controller)
        {
            var inst = new CardInstance(null, uid) { OwnerId = controller, ControllerId = controller };
            return inst;
        }

        // ============================================================
        // ④ 源码契约：不许再冒出第二套推导 / 旧色值
        // ============================================================
        public void TestArrow_服务端只有一处选择者推导()
        {
            string tm = ReadSource("res://Script/Manager/TurnManager.cs");
            Assert.IsFalse(string.IsNullOrEmpty(tm), "必须能读到 TurnManager.cs");

            Assert.IsTrue(tm.Contains("ControllerId = TriggerChooserSeat(t)"),
                "入堆叠的 ControllerId 必须走 `TriggerChooserSeat(t)`（与选目标窗同源）");
            Assert.IsTrue(tm.Contains("int controller = TriggerChooserSeat(t)"),
                "选目标窗的推送对象必须走同一个推导");
            Assert.IsFalse(tm.Contains("t.Source?.ControllerId ?? t.OwnerPlayerId"),
                "禁止再出现第二套回退（箭头用 OwnerPlayerId、窗用 ControllerId ⇒ 颜色与选择者分属两人）");
            Assert.IsFalse(tm.Contains("int chooser = t.Source?.ControllerId ?? t.ControllerId"),
                "选模式的推送对象也必须走 TriggerChooserSeat（同一份口径）");
        }

        public void TestArrow_战场只用StackArrowColor()
        {
            string ol = ReadSource("res://Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");
            // 【2026-11-05】改判"逐条着色"的重载：一根条目里可能有**多位选择者**（"每位玩家各选一次"），
            // 颜色必须取每条的 `Seat`。判定仍在 `StackArrowColor` 一处，战场不自己算色。
            Assert.IsTrue(ol.Contains("StackArrowColor.ColorOf(entry, t)"),
                "堆叠箭头颜色必须取 `StackArrowColor.ColorOf(entry, t)`（红/蓝/灰的唯一判定，逐条看选择者）");
            Assert.IsFalse(ol.Contains("Colors.OrangeRed"),
                "禁止再用 `Colors.OrangeRed / CornflowerBlue` 那套临时色值（与争夺区红蓝不同源）");
            Assert.IsFalse(ol.Contains("entry.ControllerId == 1 ?"),
                "禁止再用 `ControllerId == 1 ? 红 : 蓝`（未知会落到蓝方色）");
        }

        public void TestArrow_红蓝双方曲线在同一连线两侧()
        {
            var from = new Godot.Vector2(70, 300);
            var to = new Godot.Vector2(420, 120);
            var midpoint = from.Lerp(to, 0.5f);
            var red = StackArrow.CurveControl(from, to, 1) - midpoint;
            var blue = StackArrow.CurveControl(from, to, 2) - midpoint;
            Assert.IsTrue((red + blue).IsZeroApprox());
            Assert.IsTrue(red.Length() > 0);

            var card = new Godot.Rect2(45, 240, 50, 120);
            Assert.AreEqual(new Godot.Vector2(95, 300),
                StackArrow.EdgeToward(card, new Godot.Vector2(200, 300)));
        }

        // ============================================================
        // ⑤ 【2026-11-05·DQ029】一根条目**多位选择者**：逐条按各自选择者着色
        // ============================================================
        /// <summary>
        /// 口径原话：「如果是地区效果需要取对象，**由哪个玩家做出选择，箭头就绘制成哪一方的颜色**」。
        /// DQ029「由赢取者开始，每位玩家各从手中放置一张」：条目 `ControllerId` ＝ 赢取者（1），
        /// 但 P2 那一组（他的手牌 + 他的落点）是**他自己选的** ⇒ 必须画蓝，不能跟着条目画红。
        /// </summary>
        public void TestArrow_每位玩家各选一次时逐条按选择者着色()
        {
            var entry = new StackEntry(1, "华盛顿 D．C．")
            {
                ControllerId = 1,                 // 条目级：赢取者＝红方
            };
            var p1Hand = new StackTargetRef { Kind = StackTargetRef.RefKind.Hand, PlayerId = 1, Seat = 1 };
            var p1Area = new StackTargetRef { Kind = StackTargetRef.RefKind.Area, AreaUid = "a1", Seat = 1 };
            var p2Hand = new StackTargetRef { Kind = StackTargetRef.RefKind.Hand, PlayerId = 2, Seat = 2 };
            var p2Area = new StackTargetRef { Kind = StackTargetRef.RefKind.Area, AreaUid = "a1", Seat = 2 };
            entry.Targets.AddRange(new[] { p1Hand, p1Area, p2Hand, p2Area });

            Assert.IsTrue(StackArrowColor.ColorOf(entry, p1Hand).IsEqualApprox(PlayerSide.ColorOf(1)),
                "红方自己选的（手牌）⇒ 红色");
            Assert.IsTrue(StackArrowColor.ColorOf(entry, p1Area).IsEqualApprox(PlayerSide.ColorOf(1)),
                "红方自己选的（落点）⇒ 红色");
            Assert.IsTrue(StackArrowColor.ColorOf(entry, p2Hand).IsEqualApprox(PlayerSide.ColorOf(2)),
                "蓝方自己选的（手牌）⇒ 必须蓝色，不能跟着条目画红");
            Assert.IsTrue(StackArrowColor.ColorOf(entry, p2Area).IsEqualApprox(PlayerSide.ColorOf(2)),
                "蓝方自己选的（落点）⇒ 必须蓝色（两人选同一地区时最容易暴露这个错）");
        }

        /// <summary>未标注 `Seat` 的普通条目（绝大多数效果）必须**回落条目级**，颜色行为逐字不变。</summary>
        public void TestArrow_未标注座位时回落条目控制者()
        {
            var entry = new StackEntry(2, "普通效果") { ControllerId = 2 };
            var t = new StackTargetRef { Kind = StackTargetRef.RefKind.Area, AreaUid = "a1" };   // Seat 缺省 0
            Assert.IsTrue(StackArrowColor.ColorOf(entry, t).IsEqualApprox(StackArrowColor.ColorOf(entry)),
                "Seat 未标注 ⇒ 与条目级判定同色（不得引入第二套推导）");
            Assert.IsTrue(StackArrowColor.ColorOf(entry, null).IsEqualApprox(StackArrowColor.ColorOf(entry)),
                "目标为空时同样回落条目级（防御空引用）");
        }

        /// <summary>跨进程：`Seat` 必须经快照往返保留，否则客户端只能全画成赢取者的颜色。</summary>
        public void TestArrow_座位随快照往返保留()
        {
            var mgr = new StackManager();
            using var mgrLifetime = new StandaloneNode(mgr);
            mgr.ApplySnapshot(new System.Collections.Generic.List<Script.Net.StackEntrySnap>
            {
                new Script.Net.StackEntrySnap
                {
                    OwnerId = 1, ControllerId = 1, EffectText = "华盛顿 D．C．",
                    Targets = new System.Collections.Generic.List<Script.Net.StackTargetSnap>
                    {
                        new Script.Net.StackTargetSnap { Kind = (int)StackTargetRef.RefKind.Hand, PlayerId = 1, Seat = 1 },
                        new Script.Net.StackTargetSnap { Kind = (int)StackTargetRef.RefKind.Area, AreaUid = "a1", Seat = 2 },
                    },
                },
            });
            Assert.AreEqual(1, mgr.Entries.Count, "快照应恢复 1 条堆叠");
            var targets = mgr.Entries[0].Targets;
            Assert.AreEqual(2, targets.Count, "两条目标引用都要恢复");
            Assert.AreEqual(1, targets[0].Seat, "座位必须跨进程保留（否则重连/对手端全画成一个颜色）");
            Assert.AreEqual(2, targets[1].Seat, "同上");
            Assert.AreEqual(StackTargetRef.RefKind.Hand, targets[0].Kind, "Hand 是新增引用种类，必须能往返");
        }
    }
}
