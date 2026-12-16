using Godot;
using Script.Net;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-07·P】客户端预测（乐观表现）的**范围白名单**与**轻量飞行卡**契约。
    ///
    /// 这一批的验收重点不是"动画好看"，而是两条不能破的边界：
    ///  ① **只改表现，不写 Model** —— 预测路径不得调用 `ZoneManager`/`CardManager` 写方法；
    ///  ② **预测卡必须是独立轻量节点** —— 不得 `Duplicate()` 一个 `CardUI`（会重跑 `_Ready`
    ///     重复订阅 `CardPreviewBus`/`MouseEntered`，销毁后留下悬空订阅）。
    ///
    /// headless 下能测的：白名单纯函数、GhostCard 的尺寸/朝向、飞行层"落地保留 vs 自毁"。
    /// 测不到的：真实拖拽手感（须真机，假延迟对比）。
    /// </summary>
    public class LocalPresentationTests : TestRunner
    {
        private static string Read(string resRelative)
        {
            using var f = global::Godot.FileAccess.Open("res://" + resRelative,
                global::Godot.FileAccess.ModeFlags.Read);
            return f == null ? string.Empty : f.GetAsText();
        }

        // ============================================================
        // ① 白名单（纯函数）
        // ============================================================

        public void TestScope_白名单只放落点可预测的三种出牌()
        {
            Assert.AreEqual(PresentationScope.CardMove, LocalPresentationPolicy.For(PlayerIntent.Kind.PlayCard),
                "出牌：落点由鼠标决定 ⇒ 允许松手即飞");
            Assert.AreEqual(PresentationScope.CardMove, LocalPresentationPolicy.For(PlayerIntent.Kind.DeployCovert),
                "暗藏：落点＝己方争夺区 ⇒ 允许");
            Assert.AreEqual(PresentationScope.CardMove, LocalPresentationPolicy.For(PlayerIntent.Kind.EstablishAsset),
                "建立资产：落点＝资产区/争夺区 ⇒ 允许");

            Assert.AreEqual(PresentationScope.HighlightOnly, LocalPresentationPolicy.For(PlayerIntent.Kind.ActivateAbility),
                "发动能力：目标合法性由服务端裁决 ⇒ 只高亮，不许位移");
            Assert.AreEqual(PresentationScope.HighlightOnly, LocalPresentationPolicy.For(PlayerIntent.Kind.ActivateAreaAbility),
                "地区能力同理：只高亮");

            // 没有位移语义的意图一律不许乐观（漏一个就会"飞过去又弹回来"）
            foreach (var k in new[]
                     {
                         PlayerIntent.Kind.Pass, PlayerIntent.Kind.DrawCards, PlayerIntent.Kind.DealDamage,
                         PlayerIntent.Kind.Concede, PlayerIntent.Kind.MulliganReport, PlayerIntent.Kind.TapForMana,
                         PlayerIntent.Kind.ReturnCardToHand, PlayerIntent.Kind.ReturnCardToDeck,
                     })
                Assert.AreEqual(PresentationScope.None, LocalPresentationPolicy.For(k),
                    $"{k} 没有可提前演出的位移语义，不得进预测范围");

            Assert.IsTrue(LocalPresentationPolicy.AllowsCardMove(PlayerIntent.Kind.PlayCard), "便捷判据");
            Assert.IsFalse(LocalPresentationPolicy.AllowsCardMove(PlayerIntent.Kind.ActivateAbility),
                "HighlightOnly 不得被 `AllowsCardMove` 误判成可位移");
        }

        /// <summary>
        /// 【批4·2026-11-12 用户实测·XQ020】"卡在手牌区外不回手牌"的**判据**（纯函数）。
        ///
        /// 场景：玩家打出 XQ020 后在目标窗里取消 / 选了两个不同玩家的卡（组合非法）⇒
        /// 服务端只 `return false`（无失败回执、无位移快照）⇒ 本地预测表现卡在落点、
        /// 手牌那张被 `Visible=false` 藏起来。判据见 `LocalPresentationRollback.ShouldRollback`。
        /// </summary>
        public void TestRollback_卡仍在手牌且无未答决策才回退()
        {
            Assert.IsTrue(LocalPresentationRollback.ShouldRollback(stillInHand: true, hasOpenDecision: false),
                "卡还在手牌 + 本座位没有开着的决策 ⇒ 这次打出已被中止（取消 / 组合非法）⇒ **必须回退**预测表现");
            Assert.IsFalse(LocalPresentationRollback.ShouldRollback(stillInHand: true, hasOpenDecision: true),
                "流程还在进行（取目标窗/多选窗/未回包请求）⇒ 一律保留，否则卡会『飞回来又飞走』");
            Assert.IsFalse(LocalPresentationRollback.ShouldRollback(stillInHand: false, hasOpenDecision: true),
                "卡已不在手牌 ⇒ 服务端接受了这次出牌 ⇒ 交给吸附销毁，不回退");
            Assert.IsFalse(LocalPresentationRollback.ShouldRollback(stillInHand: false, hasOpenDecision: false),
                "卡已不在手牌 ⇒ 同上（回退会把已经生效的出牌演成『没打出去』）");
        }

        // ============================================================
        // ② GhostCard（真实调用）
        // ============================================================
        public void TestGhost_尺寸与真卡一致且不接收鼠标()
        {
            var ghost = GhostCard.Create(null, faceUp: true);
            try
            {
                Assert.AreEqual(CardLayoutHelper.CARD_WIDTH, ghost.Size.X, "预测卡宽度必须等于真卡（否则落地瞬间跳一下）");
                Assert.AreEqual(CardLayoutHelper.CARD_HEIGHT, ghost.Size.Y, "预测卡高度必须等于真卡");
                Assert.AreEqual(Control.MouseFilterEnum.Ignore, ghost.MouseFilter,
                    "预测卡浮在战场上方，必须不吃鼠标（否则挡住拖拽/双击）");
                Assert.IsTrue(ghost.IsFaceUp, "初始朝向按参数");
                ghost.SetFace(false);
                Assert.IsFalse(ghost.IsFaceUp, "SetFace 必须真的切面");
            }
            finally
            {
                ghost.Free();
            }
        }

        /// <summary>
        /// 飞行层必须能把"朝向变化"应用到 `GhostCard` 上 —— `ApplyFace` 里少一个分支，
        /// 预测卡就会整段飞行都画着起飞那一面（对手侧的卡尤其明显）。
        /// </summary>
        public void TestGhost_飞行层必须支持预测卡翻面()
        {
            var host = GameManager.Instance;
            Assert.IsNotNull(host, "测试必须能拿到 autoload（GameManager）");
            var layer = new CardFlyLayer();
            host.AddChild(layer);
            var ghost = GhostCard.Create(null, faceUp: true);
            try
            {
                Assert.IsTrue(layer.AdoptFresh(ghost, new Vector2(100, 100), new Vector2(400, 400),
                        fromFaceUp: true, toFaceUp: false, duration: 0.2f),
                    "预测卡应被飞行层接管");
                // 【S1c】正→背是"掩饰"，换面现在留在**落地段**（`FlipPhase`）⇒ 要推进到 95% 才换。
                // 推进到中点确实还是正面，这是设计：卡在飞的过程中一直可读，进牌堆那一刻才合上。
                layer._Process(0.19);
                Assert.IsFalse(ghost.IsFaceUp, "落地段必须换成目标面（`ApplyFace` 缺 GhostCard 分支就会一直停在正面）");
            }
            finally
            {
                if (GodotObject.IsInstanceValid(ghost)) ghost.Free();
                if (GodotObject.IsInstanceValid(layer)) layer.Free();
            }
        }

        /// <summary>
        /// 落地语义必须分叉：**离场卡自毁**（回牌库/入堆叠），**预测卡保留**（等快照校正）。
        /// 若预测卡落地被销毁，玩家会看到"飞过去 → 凭空消失 → 快照到达才又出现"。
        /// </summary>
        public void TestGhost_落地保留而不是自毁()
        {
            var host = GameManager.Instance;
            Assert.IsNotNull(host, "测试必须能拿到 autoload（GameManager）");
            var layer = new CardFlyLayer();
            host.AddChild(layer);
            var ghost = GhostCard.Create(null, faceUp: true);
            var plain = new Control { Size = new Vector2(10, 10) };
            host.AddChild(plain);
            try
            {
                Assert.IsTrue(layer.AdoptFresh(ghost, new Vector2(0, 0), new Vector2(300, 300),
                    true, true, duration: 0.1f), "预测卡应被接管");
                Assert.IsTrue(layer.Adopt(plain, new Vector2(0, 0), new Vector2(300, 300),
                    true, true, duration: 0.1f), "普通卡应被接管");

                layer._Process(0.3);   // 两张都超过时长

                Assert.IsTrue(GodotObject.IsInstanceValid(ghost) && ghost.IsInsideTree()
                              && !ghost.IsQueuedForDeletion(),
                    "预测卡落地必须保留（否则会先消失、等快照才出现）");
                Assert.IsTrue(!GodotObject.IsInstanceValid(plain) || plain.IsQueuedForDeletion()
                              || !plain.IsInsideTree(),
                    "普通离场卡落地必须自毁（回牌库/入堆叠那条通道靠它收尾）");
                Assert.AreEqual(0, layer.ActiveCount, "两张都不应再占着飞行队列");
            }
            finally
            {
                if (GodotObject.IsInstanceValid(ghost)) ghost.Free();
                if (GodotObject.IsInstanceValid(plain)) plain.Free();
                if (GodotObject.IsInstanceValid(layer)) layer.Free();
            }
        }

        // ============================================================
        // ③ 红线契约（源码）
        // ============================================================

        /// <summary>
        /// 预测路径**不得写 Model**：`BeginLocalPresentation` / `CancelLocalPresentation` /
        /// `SyncLocalPresentations` 三个方法体内不得出现 `ZoneManager` / `CardManager` 的写调用。
        /// 一旦有人在这里"顺手把卡移过去"，客户端就变成第二真相源，拒绝/重连后必然状态漂移。
        /// </summary>
        public void TestScope_预测路径不得写Model()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");

            foreach (var name in new[] { "BeginLocalPresentation", "CancelLocalPresentation", "SyncLocalPresentations" })
            {
                int start = ol.IndexOf("private void " + name, System.StringComparison.Ordinal);
                Assert.IsTrue(start >= 0, $"必须存在 {name}");
                int next = ol.IndexOf("\n        private ", start + 10, System.StringComparison.Ordinal);
                string body = next > start ? ol.Substring(start, next - start) : ol.Substring(start);

                foreach (var bad in new[] { "ZoneManager.", "MoveToHand", "MoveToArea", "MoveToGraveyard",
                                            "MoveToStack", "MoveToDeckTop", "CardManager.", "SetTapped(" })
                    Assert.IsFalse(body.Contains(bad),
                        $"{name} 里出现了 Model 写调用 `{bad}` —— 预测只许改表现，状态一律等服务端快照");
            }
        }

        /// <summary>
        /// 预测卡必须是**独立轻量节点**：`GhostCard` 不得引用/复制 `CardUI`。
        /// `Duplicate()` 一个 `CardUI` 会重跑 `_Ready`（重复订阅 `CardPreviewBus`/`MouseEntered`），
        /// 销毁后留下悬空订阅，下一份快照重建就可能对已释放节点回调。
        /// </summary>
        public void TestScope_预测卡不得复制CardUI()
        {
            string ghost = Read("Script/UI/GhostCard.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ghost), "必须能读到 GhostCard.cs");
            Assert.IsFalse(ghost.Contains("Duplicate("), "预测卡不得 Duplicate 任何节点（重跑 _Ready ⇒ 悬空订阅）");
            Assert.IsFalse(ghost.Contains("new CardUI"), "预测卡不得实例化 CardUI（重量级：数值/角标/悬浮/拖拽全都不需要）");
            Assert.IsTrue(ghost.Contains("MouseFilter = MouseFilterEnum.Ignore"),
                "预测卡必须不吃鼠标");

            string fly = Read("Script/UI/CardFlyLayer.cs");
            Assert.IsTrue(fly.Contains("card is GhostCard g) g.SetFace(faceUp)"),
                "飞行层的 ApplyFace 必须有 GhostCard 分支（否则预测卡永远停在起飞那面）");
            int branch = fly.IndexOf("if (!f.KeepOnLand)", System.StringComparison.Ordinal);
            int end = fly.IndexOf("_flights.RemoveAt(i)", System.Math.Max(0, branch), System.StringComparison.Ordinal);
            Assert.IsTrue(branch >= 0 && end > branch, "预测卡必须跳过离场回收");
            string disposal = fly.Substring(branch, end - branch);
            Assert.IsTrue(disposal.Contains("GhostCard { ReturnOnly: true }") &&
                disposal.Contains("proxy.BindReturn(null, null)") && disposal.Contains("_returnPool.Push(proxy)") &&
                disposal.Contains("f.Card.QueueFree()"), "仅归底代理可以清空后入池，其他离场卡仍须释放");
        }

        /// <summary>
        /// 【P5】换视角 / 换局必须把预测卡与"被隐藏的手牌"一起复位。
        ///
        /// 反例很具体：`SyncLocalPresentations` 判"卡还在不在**当前视角的**手牌里"，
        /// 换视角后那个座位的手牌根本不是同一批 ⇒ 判据恒为"已接受"，预测卡被静默销毁、
        /// 而被 `Visible=false` 藏起来的那张卡随全量重建复活 —— 结果是"少一张 + 多一张"。
        /// 所以复位必须挂在 `SwitchViewTo`（F1/F2 与 `AttachMatchClient` 的唯一汇合点）上。
        /// </summary>
        public void TestP5_换视角必须清预测卡()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");

            int start = ol.IndexOf("private void SwitchViewTo", System.StringComparison.Ordinal);
            Assert.IsTrue(start >= 0, "必须存在 SwitchViewTo（换视角唯一汇合点）");
            int next = ol.IndexOf("\n        public ", start + 10, System.StringComparison.Ordinal);
            // 🔴 必须剔除注释行再判：把调用注释掉等于没调用，而 `Contains("ClearLocalPresentations()")`
            // 会命中文档注释里写的 `// ClearLocalPresentations();` —— 反向验证时正是这样假绿的。
            string body = StripCommentLines(next > start ? ol.Substring(start, next - start) : ol.Substring(start));

            Assert.IsTrue(body.Contains("ClearLocalPresentations()"),
                "SwitchViewTo 里必须清预测表现，否则换视角后旧 GhostCard 留在飞行层、旧手牌永久隐形");

            // 顺序：账本先清，预测随后清 —— 两者都在"订阅新快照/补帧"之前，否则清在了新快照之后就是白清
            int ledger = body.IndexOf("_ledger.Clear()", System.StringComparison.Ordinal);
            int clear = body.IndexOf("ClearLocalPresentations()", System.StringComparison.Ordinal);
            int resub = body.IndexOf("client.OnClientSnapshot +=", System.StringComparison.Ordinal);
            Assert.IsTrue(ledger >= 0 && clear > ledger, "清理必须排在 _ledger.Clear() 之后（同一段复位逻辑）");
            Assert.IsTrue(resub < 0 || clear < resub, "清理必须排在补帧/重订阅之前，否则新快照会把旧 GhostCard 当既成事实");

            // 清理体：三个动作一个都不能少
            int cs = ol.IndexOf("private void ClearLocalPresentations", System.StringComparison.Ordinal);
            Assert.IsTrue(cs >= 0, "必须存在 ClearLocalPresentations");
            int cnext = ol.IndexOf("\n        private ", cs + 10, System.StringComparison.Ordinal);
            string cbody = StripCommentLines(cnext > cs ? ol.Substring(cs, cnext - cs) : ol.Substring(cs));
            Assert.IsTrue(cbody.Contains("RestoreHandCard(p)"), "必须复位被隐藏的手牌（否则那张牌永远不可见）");
            Assert.IsTrue(cbody.Contains("QueueFree()"), "必须释放预测卡（否则飞行层残留旧视角的卡）");
            Assert.IsTrue(cbody.Contains("_localPresentations.Clear()"), "列表必须清空（否则下一份快照会去吸附已释放的节点）");
        }

        /// <summary>浮点近似断言（`Assert.AreEqual` 在本仓库没有 epsilon 重载）。</summary>
        private static void AssertNear(float expect, float actual, string msg)
            => Assert.IsTrue(Mathf.Abs(expect - actual) < 1e-4f, $"{msg}（期望 {expect}，实际 {actual}）");

        /// <summary>剔除整行注释（`//` 开头），避免"把代码注释掉"骗过源码契约。</summary>
        private static string StripCommentLines(string src)
        {
            var sb = new System.Text.StringBuilder(src.Length);
            foreach (var line in src.Split('\n'))
            {
                if (line.TrimStart().StartsWith("//", System.StringComparison.Ordinal)) continue;
                sb.Append(line).Append('\n');
            }
            return sb.ToString();
        }

        // ============================================================
        // ④ 真机回归（P6 / S1c）
        // ============================================================

        /// <summary>
        /// 【P6】"松手即播"把旧手牌节点 `Visible=false`，而 `AdoptFlyOutCards` 的判据是
        /// `!ui.IsVisibleInTree() ⇒ continue`（原本用于跳过"折叠成角标"的成员）——
        /// 于是自己的卡打出后**入堆叠完全没动画**（对手没有预测，所以照旧有）。
        /// 修法：这条通道改用**预测卡接着飞**（它正停在玩家松手的位置）。
        /// </summary>
        public void TestP6_预测卡必须接管入堆叠飞行()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");

            int at = ol.IndexOf("private void AdoptFlyOutCards", System.StringComparison.Ordinal);
            Assert.IsTrue(at >= 0, "必须存在 AdoptFlyOutCards");
            int next = ol.IndexOf("\n        private ", at + 10, System.StringComparison.Ordinal);
            string body = StripCommentLines(next > at ? ol.Substring(at, next - at) : ol.Substring(at));

            Assert.IsTrue(body.Contains("FindLocalPresentationByNode(ui)"),
                "不可见节点必须先问一句「是不是被预测隐藏的手牌」，否则一律当成折叠成员跳过 ⇒ 自己出牌无动画");
            Assert.IsTrue(body.Contains("fly = pending.Ghost"),
                "被预测隐藏时必须改用预测卡接管飞行（从松手点续飞，而不是从手牌重新起飞）");
            Assert.IsTrue(body.Contains("ConsumeLocalPresentation(pending)"),
                "接管后必须把预测记录移交给飞行层，否则 `SyncLocalPresentations` 会把它当场释放、掐掉刚起飞的动画");
            Assert.IsTrue(body.Contains("Adopt(fly,"), "接管对象必须是 `fly`（预测卡），不是被隐藏的旧节点");
        }

        /// <summary>
        /// 【S1c】对手手牌在本方视角是卡背，打出后进堆叠要翻成正面。旧实现固定 `t >= 0.5` 换面
        /// ⇒ 0.55s 的飞行里**前 0.28s 一直是背面**（用户真机：翻面过程中几乎一直都是背面）。
        /// 信息隔离上无必要：这张卡能出现在本方窗口，说明服务端已判定它进入公开区。
        /// </summary>
        public void TestFly_揭示在起飞段完成换面()
        {
            // 纯函数：换面窗口按**时间**给（`CardFlipAnim.Duration` = 0.32s），
            // 0.55s 的飞行里窗口占 58% ⇒ 半程时揭示已经翻过面、掩饰还没开始。
            Assert.IsTrue(CardFlyLayer.FlipPhase(0.5f, toFaceUp: true) > 0.5f,
                "揭示（背→正）必须在**起飞段**完成：半程时已经翻过面（否则整段飞行几乎都在看卡背）");
            Assert.IsTrue(CardFlyLayer.FlipPhase(0.5f, toFaceUp: false) < 0.5f,
                "掩饰（正→背）必须留到**落地段**：半程时还是正面");
            AssertNear(0f, CardFlyLayer.FlipPhase(0f, true), "起点：相位 0");
            AssertNear(1f, CardFlyLayer.FlipPhase(1f, true), "终点：相位 1");
            AssertNear(1f, CardFlyLayer.FlipPhase(1f, false), "掩饰终点也必须到 1（否则落地仍是正面）");
            // 换面**时长**按时间给（`CardFlipAnim.Duration` = 0.32s），不是按飞行比例：
            // 半窗时刻（0.16s / 0.55 ≈ 0.29 进度）相位必须正好是 0.5；0.4 进度还不能翻完。
            // 旧的"35% 比例"在这两点上分别是 0.83 和 1 —— 一次 0.55s 的飞行只花 0.19s 翻完，眼睛跟不上。
            float halfWindow = 0.5f * CardFlipAnim.Duration / CardFlyLayer.DefaultDuration;
            AssertNear(0.5f, CardFlyLayer.FlipPhase(halfWindow, true),
                "换面必须走满 `CardFlipAnim.Duration`（0.32s）：半窗时刻相位就该是 0.5");
            Assert.IsTrue(CardFlyLayer.FlipPhase(0.4f, true) < 1f,
                "0.4 进度（≈0.22s）时不能已经翻完 —— 那是「按比例压到 0.19s」的旧行为");

            // 真行为：0.55s 飞行，推进 0.22s（≈0.4 进度）时必须已经翻成正面。
            // 旧实现（t>=0.5 才换面）在这一刻仍是卡背 ⇒ 本条变红。
            var host = GameManager.Instance;
            Assert.IsNotNull(host, "测试必须能拿到 autoload（GameManager）");
            var layer = new CardFlyLayer();
            host.AddChild(layer);
            var ghost = GhostCard.Create(null, faceUp: false);   // 起飞＝卡背（对手手牌在本方视角）
            try
            {
                Assert.IsTrue(layer.AdoptFresh(ghost, Vector2.Zero, new Vector2(600, 600),
                    fromFaceUp: false, toFaceUp: true, duration: 0.55f), "应被飞行层接管");
                layer._Process(0.22f);
                Assert.IsTrue(ghost.IsFaceUp,
                    "0.22s（40% 进度）就必须是正面 —— 否则整段飞行几乎都在看卡背");
            }
            finally
            {
                if (GodotObject.IsInstanceValid(ghost)) ghost.Free();
                if (GodotObject.IsInstanceValid(layer)) layer.Free();
            }
        }
    }
}
