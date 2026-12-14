using System.Collections.Generic;
using Script.Enums;
using Script.Net;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-05·M6】`CardVisualChange` 的契约：什么算"卡还在原区、但看起来变了"
    /// （决定快照门禁要不要抓动画起点）。
    ///
    /// 为什么单独一个套件：这一条漏了的表现是"某张卡瞬移 / 原地刷新"，而且**没有日志**，
    /// 只能靠真机发现。③ 号问题（控制权转移）就是这一条 —— `Zone`/`ZoneOwnerId`/`ZoneDetailId`
    /// 全不变，只有 `ControllerId` 变，不写进测试就会被下一个人"顺手优化掉"。
    ///
    /// 【2026-11-06·A3】原 `CardStackOriginTests` 里混着的"进出堆叠判据"已随 A3 整体删除
    /// （改由 `CardTransitionPlanner` 按 `StableId` 换桶判定）；`CardVisualChange` 这条判据**保留**，
    /// 因为它的职责不是"哪张卡去了哪儿"，而是"这份快照要不要重建卡片层"。
    /// </summary>
    public class CardVisualChangeTests : TestRunner
    {
        private static ZoneCardRef Ref(string uid, CardZone zone, int owner = 1,
                                       bool hidden = false, int controller = 1)
            => new ZoneCardRef
            {
                Uid = uid,
                Zone = zone,
                ZoneOwnerId = owner,
                OwnerId = owner,
                ControllerId = controller,
                IsHidden = hidden,
            };

        public void TestVisual_控制权转移必须抓起点()
        {
            var p = Ref("c1", CardZone.AreaZone, -1, false, 1);
            var c = Ref("c1", CardZone.AreaZone, -1, false, 2);

            Assert.IsTrue(CardVisualChange.Changed(p, c),
                "争夺区的卡换控制者时 Zone/ZoneOwnerId(-1)/ZoneDetailId 全不变，只有 ControllerId 变；"
                + "不认这一条 ⇒ 卡从我方争夺区瞬移到对方争夺区，没有任何位移");
            Assert.IsTrue(CardVisualChange.HasChange(new List<ZoneCardRef> { p }, new List<ZoneCardRef> { c }),
                "整表判据也必须认出来（门禁不过就不会抓起点）");
        }

        public void TestVisual_翻面横置封印各字段都必须认()
        {
            var b = Ref("c1", CardZone.AreaZone, -1, false, 1);

            var covert = Ref("c1", CardZone.AreaZone, -1, false, 1); covert.IsCovert = true;
            var tapped = Ref("c1", CardZone.AreaZone, -1, false, 1); tapped.IsTapped = true;
            var sealedDown = Ref("c1", CardZone.AreaZone, -1, false, 1); sealedDown.IsSealedFaceDown = true;
            var attached = Ref("c1", CardZone.AreaZone, -1, false, 1); attached.IsAttached = true;
            var seal = Ref("c1", CardZone.AreaZone, -1, false, 1); seal.IsSeal = true;

            Assert.IsTrue(CardVisualChange.Changed(b, covert), "暗藏/现身 ⇒ 原地翻面");
            Assert.IsTrue(CardVisualChange.Changed(b, tapped), "横置/重置 ⇒ 视觉宽度变化导致整排让位");
            Assert.IsTrue(CardVisualChange.Changed(b, sealedDown), "背面封印 ⇒ 视角相关的正反面");
            Assert.IsTrue(CardVisualChange.Changed(b, attached), "结附/解除 ⇒ cat-2 折叠态");
            Assert.IsTrue(CardVisualChange.Changed(b, seal), "封印/揭露 ⇒ cat-2 折叠态");
        }

        /// <summary>
        /// 【转变·2026-11-27 用户线上复报】"JZ065 依然没有动画"。
        ///
        /// 转变（双面卡换面）**不换区、不增删卡**，`SnapshotDiff` 只给一条 `UpdateCard`；
        /// 而 `IsTransformed` 原来不在判据里 ⇒ `animate=false` ⇒ `poses=null` ⇒
        /// `CardMoveAnim.ApplyAll` 的 `from` 表里根本没有该卡 ⇒ `BeginArtInvertFrom` 一次都不调用，
        /// 卡图只能由 `SetupCardUI` 直接瞬置 180°。这正是"动画消失"的根因。
        ///
        /// 守两层：单卡判据 + 整表判据（门禁读的是后者）。
        /// 反向验证：删掉 `Changed` 里 `p.IsTransformed != c.IsTransformed` 那一行 ⇒ 本用例红在第一条断言。
        /// </summary>
        public void TestVisual_转变必须抓起点()
        {
            var p = Ref("c1", CardZone.AreaZone, -1, false, 1); p.IsTransformed = false;
            var c = Ref("c1", CardZone.AreaZone, -1, false, 1); c.IsTransformed = true;

            Assert.IsTrue(CardVisualChange.Changed(p, c),
                "★转变（IsTransformed false→true）必须判成视觉变化 —— 否则 animate=false、连起点都不抓，"
                + "卡图 180° 只能瞬置，动画永远播不出来");
            Assert.IsTrue(CardVisualChange.HasChange(new List<ZoneCardRef> { p }, new List<ZoneCardRef> { c }),
                "整表判据也必须认（快照门禁读的是它）");

            // 反向也认：版本号变动回退原卡（转变面 → 基础面）时，卡图要转回去，同样需要起点。
            Assert.IsTrue(CardVisualChange.Changed(c, p), "回退（true→false）同样是视觉变化");
        }

        /// <summary>
        /// 【闪烁·2026-11-22】**净朝向不变、但中间翻过两次面**（`Flicker` 潜伏→立刻现身）也必须抓起点。
        ///
        /// 只比 `IsCovert` 时，闪烁前后两份投影**一模一样** ⇒ 本判据 false ⇒ `animate` false、
        /// `SnapshotDiff` 也一条指令都不发 ⇒ `ArenaOl` 走"零变化捷径"直接跳过整个卡片层，
        /// 玩家看到的就是"闪烁什么都没发生"。判据改看服务端累计计数 `FaceFlipCount`。
        /// 反向验证：把 `Changed` 里那一行去掉，本用例红。
        /// </summary>
        public void TestVisual_闪烁净朝向来去相同也必须抓起点()
        {
            var p = Ref("c1", CardZone.AreaZone, -1, false, 1); p.FaceFlipCount = 7;   // 正面
            var c = Ref("c1", CardZone.AreaZone, -1, false, 1); c.FaceFlipCount = 9;   // 仍正面，但翻过两次
            Assert.IsFalse(c.IsCovert, "前置：闪烁之后仍是正面（净朝向不变）");
            Assert.IsTrue(CardVisualChange.Changed(p, c),
                "计数 7→9（翻面两次）必须判成视觉变化，否则闪烁没有任何动画");
            Assert.IsTrue(CardVisualChange.HasChange(new List<ZoneCardRef> { p }, new List<ZoneCardRef> { c }),
                "整表判据也必须认（门禁不过就不会抓动画起点）");

            var same = Ref("c1", CardZone.AreaZone, -1, false, 1); same.FaceFlipCount = 7;
            Assert.IsFalse(CardVisualChange.Changed(p, same),
                "计数没变就不得判成变化（否则每份快照都会给整桌重抓起点）");
        }

        public void TestVisual_无变化不得误判()
        {
            var p = Ref("c1", CardZone.Hand);
            var c = Ref("c1", CardZone.Hand);
            Assert.IsTrue(!CardVisualChange.HasChange(new List<ZoneCardRef> { p }, new List<ZoneCardRef> { c }),
                "字段全同的两次投影不得判成视觉变化（否则每份快照都给整桌抓起点）");
        }

        public void TestVisual_同一实例引用直接跳过()
        {
            var one = Ref("c1", CardZone.Hand);
            var list = new List<ZoneCardRef> { one };
            Assert.IsTrue(!CardVisualChange.HasChange(list, list),
                "同一份快照被重复投递时不得判成变化（`ReferenceEquals` 早退）");
        }

        public void TestVisual_数值字段刻意不算()
        {
            var p = Ref("c1", CardZone.AreaZone, -1);
            var c = Ref("c1", CardZone.AreaZone, -1);
            c.Damage = 3; c.Trauma = 2; c.CurrentStrength = 9;
            Assert.IsTrue(!CardVisualChange.HasChange(new List<ZoneCardRef> { p }, new List<ZoneCardRef> { c }),
                "伤害/创伤/势力只改卡面角标文字、不改位置或朝向，不能被算成视觉变化");
        }

        // ==================== 门禁接线（源码契约） ====================

        private static string Read(string resRelative)
        {
            using var f = global::Godot.FileAccess.Open("res://" + resRelative,
                global::Godot.FileAccess.ModeFlags.Read);
            if (f == null) return string.Empty;
            return f.GetAsText();
        }

        /// <summary>
        /// 【2026-11-06·A6】"diff 为空但视觉变了"的快照**不得**被零变化早退跳过。
        ///
        /// 用户报的「同一地区内夺控，UI 完全不刷新、角色留在原来的半边」就是这条：
        /// `SnapshotDiff.Moved/Changed` 都不比 `ControllerId` ⇒ `cmds` 为空；
        /// A1 为"别打断飞行"加的零变化早退只判 `cmds.Count == 0` ⇒ 直接返回，
        /// 而 `CardVisualChange`（认 `ControllerId`）排在早退之后 ⇒ 这套判据永远用不上。
        ///
        /// 刻意锁**接线**而不是锁实现：将来把 `ControllerId` 挪进 `SnapshotDiff` 也不会误伤，
        /// 只要"早退前先算过 animate"这条契约还在，就不会出现同类缺陷。
        ///
        /// 【2026-11-24】判据从"逐字相等"放宽为"同一行里 `animate` 由 `structural` ∨ `visualChanged` 算出"：
        /// 首份快照没有本视角前态，实现在该行前加了 `prev != null &&` 守卫（`prev == null` 时整层本来就要重建，
        /// animate 无意义）。那是**同义收窄**，不影响本条要钉的不变量，逐字比对只会把合法实现变更判红。
        /// </summary>
        public void TestGate_零变化早退必须让位给视觉变化()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");

            int animateAt = ol.IndexOf("bool animate =", System.StringComparison.Ordinal);
            int earlyExit = ol.IndexOf("if (!animate && publicMoves.Count == 0", System.StringComparison.Ordinal);

            Assert.IsTrue(animateAt >= 0, "必须先算出 animate（结构变化 ∨ 视觉状态变化）");
            int animateLineEnd = ol.IndexOf('\n', animateAt);
            string animateLine = ol.Substring(animateAt,
                (animateLineEnd < 0 ? ol.Length : animateLineEnd) - animateAt);
            Assert.IsTrue(animateLine.Contains("structural") && animateLine.Contains("visualChanged"),
                "animate 必须由『结构变化 ∨ 视觉状态变化』算出（当前行：" + animateLine.Trim() + "）");
            Assert.IsTrue(earlyExit >= 0,
                "零变化早退的条件必须同时排除 animate —— 只判 `cmds.Count == 0` 会让"
                + "「控制权转移 / 原地翻面 / 横置」这类 diff 为空但视觉变了的快照整层不重建");
            Assert.IsTrue(earlyExit > animateAt, "animate 必须在早退判断之前算出（顺序不能倒）");
        }
    }
}
