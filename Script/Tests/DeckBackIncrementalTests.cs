using Godot;
using System.Collections.Generic;
using System.Text;
using Script.Data.Cards;
using Script.Enums;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【4-1b·2026-11-13】牌库卡背**差量**重建的守门。
    ///
    /// 取数依据（`--wp-auto=botvsbot --wp-timing --wp-timing2`，132 份快照）：单次重建中位 **226.2ms**，
    /// 其中 **牌库 244~268ms（≈55%，最大头）**、玩家区 43~77ms。牌库卡背是纯装饰（`Setup(null)`、恒背面、
    /// 不可拖拽），但按"每张牌一个 `CardUI`"建节点、两个牌库约 90 个；4-1 的"张数不变即跳过"在
    /// **抽牌/出牌**（每回合都发生）时必然失效 ⇒ 每份快照重造 90 个节点。抽一张只该新建 **1** 个。
    ///
    /// 这组用例锁三件事：① 差量只动差的那几个（其余节点**引用不变**）；② 位置/层序仍按**新总数**重排
    /// （错位步长依赖总数，不重排就会叠错）；③ 容器被外部动过时**退回全量**，不许出现重影或漏牌。
    /// </summary>
    public class DeckBackIncrementalTests : TestRunner
    {
        private const string CardUIScenePath = "res://Scenes/UI/CardUI.tscn";

        /// <summary>测试宿主：`TestsRunner._Ready` 期间不能往 `tree.Root` 加子节点，只能挂 autoload。</summary>
        private static Node Host()
        {
            var gm = GameManager.Instance;
            if (gm != null && GodotObject.IsInstanceValid(gm)) return gm;
            var tree = Engine.GetMainLoop() as SceneTree;
            Assert.IsNotNull(tree, "测试必须运行在 Godot 场景树内");
            return tree.Root;
        }

        public void TestPublicCovertBackFitsFieldCardWithoutBackground()
        {
            var card = GD.Load<PackedScene>(CardUIScenePath).Instantiate<CardUI>();
            Host().AddChild(card);
            try
            {
                var template = new PlayerCardData
                {
                    UID = CardArtPath.PublicCovertUid, CardName = "暗藏者",
                    CategoryFlag = CardCategory.Character, _effectsInjected = true
                };
                var inst = new Script.Game.Entities.CardInstance(template, "public_back") { IsCovert = true };
                card.SetupProjected(inst, null, CardFaceRule.IsFaceUp(inst, 1));
                // Web hides the redundant card-back background when the back texture is present.
                card.GetNode<TextureRect>("Background").Hide();
                var back = card.GetNode<TextureRect>("Backface");
                Assert.IsTrue(back.Visible && back.Texture != null);
                Assert.AreEqual(TextureRect.StretchModeEnum.KeepAspectCovered, back.StretchMode);
                Assert.AreEqual(TextureRect.ExpandModeEnum.IgnoreSize, back.ExpandMode);
                Assert.AreEqual(card.Size, back.Size, $"card={card.Size} back={back.Size}");
                Assert.AreEqual(Vector2.Zero, back.Position);
                card.SetFace(true);
                Assert.IsFalse(back.Visible);
                card.SetFace(false);
                Assert.IsTrue(back.Visible && !card.VisualFaceUp);
            }
            finally { card.Free(); }
        }

        public void TestHiddenHandKeepsOnlyBackAndSupportsReuse()
        {
            var card = CardUI.CreateHiddenHandCard();
            Host().AddChild(card);
            try
            {
                card.Setup(null);
                card.ResetForHandPool();
                card.Setup(null);
                Assert.IsFalse(card.IsFaceUp);
                Assert.IsFalse(card.HasFrontArt);
                Assert.IsTrue(card.Instance == null);
                var back = card.GetNode<TextureRect>("Backface");
                Assert.IsNotNull(back.Texture);
                Assert.IsTrue(back.Visible);
                Assert.AreEqual(card.Size, back.Size);
            }
            finally { card.Free(); }
        }

        public void TestWebDeckBackLayerKeepsOneNodeAndExactCount()
        {
            var zone = new OnlineDeckZone { BatchBacks = true, Size = new Vector2(100, 140) };
            Host().AddChild(zone);
            try
            {
                var scene = CardScene();
                zone.Initialize(45, scene);
                var layer = zone.GetChild<DeckBackLayer>(0);
                Assert.AreEqual(Control.MouseFilterEnum.Ignore, layer.MouseFilter);
                foreach (int n in new[] { 45, 44, 52, 1, 0, 37 })
                {
                    zone.AdjustTo(n, scene);
                    Assert.AreEqual(n, zone.Count);
                    Assert.AreEqual(1, zone.GetChildCount());
                    Assert.IsTrue(zone.GetChild(0) == layer);
                }
                zone.Clear();
                Assert.AreEqual(0, zone.Count);
                Assert.AreEqual(0, Backs(zone).Count);
            }
            finally { zone.Free(); }
        }

        private static OnlineDeckZone MakeZone()
        {
            var zone = new OnlineDeckZone { Name = "DeckBackTestZone", Size = new Vector2(100, 140) };
            Host().AddChild(zone);
            Assert.IsTrue(zone.IsInsideTree(), "牌库组件必须真正入树（否则子节点生命周期与生产不同）");
            return zone;
        }

        private static PackedScene CardScene()
        {
            var scene = ResourceLoader.Load<PackedScene>(CardUIScenePath);
            Assert.IsNotNull(scene, "CardUI.tscn 必须可加载");
            return scene;
        }

        /// <summary>当前真正的 `CardUI` 子节点（顺序即树序）。</summary>
        private static List<CardUI> Backs(OnlineDeckZone zone)
        {
            var list = new List<CardUI>();
            foreach (Node child in zone.GetChildren())
                if (child is CardUI c && GodotObject.IsInstanceValid(c)) list.Add(c);
            return list;
        }

        // ==================== 1) 行为：抽一张只新建一个节点，其余引用不变 ====================

        public void TestStaticBackKeepsDeckInputAndHasNoFaceControls()
        {
            var zone = MakeZone();
            try
            {
                zone.Initialize(45, CardScene());
                var cards = Backs(zone);
                Assert.AreEqual(45, cards.Count);
                foreach (var card in cards)
                {
                    Assert.AreEqual(0, card.GetChildCount());
                    Assert.AreEqual(Control.MouseFilterEnum.Ignore, card.MouseFilter);
                    Assert.AreEqual(Node.ProcessModeEnum.Disabled, card.ProcessMode);
                    Assert.IsTrue(!card.IsFaceUp && !card.CanDrag && card.Instance == null);
                    Assert.IsTrue(card.Size == new Vector2(CardLayoutHelper.DECK_CARD_WIDTH, CardLayoutHelper.DECK_CARD_HEIGHT));
                }
            }
            finally { zone.QueueFree(); }
        }

        public void Test差量_多一张只新建一个节点()
        {
            var zone = MakeZone();
            try
            {
                var scene = CardScene();
                zone.Initialize(10, scene);
                var before = Backs(zone);
                Assert.IsTrue(before.Count == 10 && zone.Count == 10, "前置：应先建出 10 个卡背");

                zone.AdjustTo(11, scene);

                var after = Backs(zone);
                Assert.IsTrue(zone.Count == 11, "差量后组件记录数应为 11");
                Assert.IsTrue(after.Count == 11, "差量后容器里应有 11 个卡背节点（不许重影）");
                for (int i = 0; i < 10; i++)
                    Assert.IsTrue(ReferenceEquals(before[i], after[i]),
                        "第 " + Script.IO.WebSafeText.Int(i) + " 张必须是**同一个节点实例**："
                        + "差量的意义就是不重造它们（重造 90 个节点正是那 244ms 的来源）");
            }
            finally { zone.QueueFree(); }
        }

        // ==================== 2) 行为：少几张只释放尾部那几个 ====================

        public void Test差量_少两张只释放尾部节点()
        {
            var zone = MakeZone();
            try
            {
                var scene = CardScene();
                zone.Initialize(11, scene);
                var before = Backs(zone);

                zone.AdjustTo(9, scene);

                var after = Backs(zone);
                Assert.IsTrue(after.Count == 9 && zone.Count == 9, "差量后应为 9 个卡背");
                for (int i = 0; i < 9; i++)
                    Assert.IsTrue(ReferenceEquals(before[i], after[i]), "保留下来的 9 张必须是原节点");
                for (int i = 9; i < 11; i++)
                    Assert.IsTrue(!GodotObject.IsInstanceValid(before[i]) || before[i].GetParent() != zone,
                        "被减掉的第 " + Script.IO.WebSafeText.Int(i) + " 张必须已摘离容器（否则会画出重影）");

                zone.AdjustTo(0, scene);
                Assert.IsTrue(zone.Count == 0 && Backs(zone).Count == 0, "归零后不得残留任何卡背节点");
            }
            finally { zone.QueueFree(); }
        }

        // ==================== 3) 行为：位置按新总数重排（错位步长依赖总数） ====================

        public void Test差量_位置必须按新总数重排()
        {
            var zone = MakeZone();
            try
            {
                var scene = CardScene();
                zone.Initialize(5, scene);
                zone.AdjustTo(11, scene);

                var backs = Backs(zone);
                float step = CardLayoutHelper.PileStep(11, 0.5f, 10f);
                Assert.IsTrue(step > 0f, "前置：11 张时错位步长应大于 0");
                for (int i = 0; i < backs.Count; i++)
                {
                    var p = backs[i].Position;
                    Assert.IsTrue(Mathf.Abs(p.X - i * step) < 0.01f && Mathf.Abs(p.Y - i * step) < 0.01f,
                        "第 " + Script.IO.WebSafeText.Int(i) + " 张错位应为 " + Script.IO.WebSafeText.Float(i * step)
                        + "，实际 " + Script.IO.WebSafeText.Float(p.X)
                        + "（差量把节点留下了、但没按新总数重排 ⇒ 整叠会错位）");
                    Assert.IsTrue(backs[i].ZIndex == i, "层序必须按新顺序重排（否则上下叠压关系错乱）");
                }
            }
            finally { zone.QueueFree(); }
        }

        // ==================== 4) 行为：容器被外部动过 ⇒ 退回全量，不许重影/漏牌 ====================

        public void Test差量_容器被外部塞过卡就退回全量()
        {
            var zone = MakeZone();
            try
            {
                var scene = CardScene();
                zone.Initialize(6, scene);

                // 模拟"换视角/被别处清过"：多出一个不是本组件建的 CardUI（组件记录仍是 6）
                var stray = scene.Instantiate<CardUI>();
                zone.AddChild(stray);
                Assert.IsTrue(Backs(zone).Count == 7, "前置：此刻容器里应有 7 个 CardUI 子节点");

                zone.AdjustTo(8, scene);

                Assert.IsTrue(zone.Count == 8, "退回全量后组件记录数应为 8");
                Assert.IsTrue(Backs(zone).Count == 8,
                    "退回全量后容器里必须恰好 8 个卡背：多出来的那个野节点要么被清掉、要么被计入记录，"
                    + "绝不允许「记录 8 实际 9」（那会画出多一层牌）");
            }
            finally { zone.QueueFree(); }
        }

        // ==================== 5) 幂等：同数量再调不许动任何节点 ====================

        public void Test差量_同数量再调不动任何节点()
        {
            var zone = MakeZone();
            try
            {
                var scene = CardScene();
                zone.Initialize(12, scene);
                var before = Backs(zone);

                zone.AdjustTo(12, scene);

                var after = Backs(zone);
                Assert.IsTrue(after.Count == 12, "同数量不应改变张数");
                for (int i = 0; i < 12; i++)
                    Assert.IsTrue(ReferenceEquals(before[i], after[i]), "同数量再调不应重造任何节点");
            }
            finally { zone.QueueFree(); }
        }

        // ==================== 6) 契约：牌库重建必须走差量入口 ====================

        public void Test契约_牌库重建必须走差量入口()
        {
            string src = StripCommentLines(Read("res://Script/UI/ArenaOl.cs"));
            Assert.IsTrue(src.Contains("AdjustTo(c1"), "`RebuildDecks` 必须对座位 1 走 `AdjustTo(c1, …)`（差量）");
            Assert.IsTrue(src.Contains("AdjustTo(c2"), "`RebuildDecks` 必须对座位 2 走 `AdjustTo(c2, …)`（差量）");
            Assert.IsTrue(!src.Contains("Initialize(d1") && !src.Contains("Initialize(d2"),
                "`RebuildDecks` 不得再走整段 `Initialize(d1/d2, …)`：那会一帧重造 ~90 个卡背节点（实测 244~268ms）");

            string zone = StripCommentLines(Read("res://Script/UI/OnlineDeckZone.cs"));
            Assert.IsTrue(zone.Contains("BacksConsistentWithContainer"),
                "`AdjustTo` 必须保留「容器子节点数与本组件记录一致」的兜底，否则换视角后会重影/漏牌");
        }

        // ==================== 助手 ====================

        private static string StripCommentLines(string src)
        {
            var sb = new StringBuilder(src.Length);
            foreach (var line in src.Split('\n'))
            {
                if (line.TrimStart().StartsWith("//", System.StringComparison.Ordinal)) continue;
                sb.Append(line).Append('\n');
            }
            return sb.ToString();
        }

        private static string Read(string resRelative)
        {
            using var f = FileAccess.Open(resRelative, FileAccess.ModeFlags.Read);
            if (f == null) return "";
            return f.GetAsText();
        }
    }
}
