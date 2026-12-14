using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-10-18 用户口径·角标展开面板】锁定两条**交互契约**（源码级，headless 下点不了 UI，故用文本锚点）：
    ///
    /// ① **封印卡与附属卡分开展示**——两者来自两个不同区域，绝不能混在一个列表里：
    ///    每类角标（`封×N` / `附×N`）各自是独立 hover 命中区，悬浮哪一类就只展开那一类。
    /// ② **面板里的卡双击＝发动激活能力**（如 JC020 引匕的飞刀：横置自身 + 横置目标暗藏者）：
    ///    附属/封印卡被折叠成角标后，场上已经没有可双击的卡面 ⇒ 双击入口必须由展开面板补回来，
    ///    且必须走**既有双击链路**（`_onAttachmentDoubleClickedForward` / `OnAttachmentDoubleClicked`），
    ///    不能自己另开一条绕开门禁的通道。
    ///
    /// 为什么值得单测：这两条都是"看着像小 UI、实际决定效果能不能用"的契约。
    ///   · 混排 ⇒ 玩家在"附"里点开却看到封印卡，选错对象；
    ///   · 双击入口丢失 ⇒ JC020 这类附属彻底变成死卡（用户实测反馈的原始问题）。
    /// </summary>
    public class BadgePeekTests : TestRunner
    {
        private static string Read(string resRelative)
        {
            using var f = global::Godot.FileAccess.Open("res://" + resRelative,
                global::Godot.FileAccess.ModeFlags.Read);
            if (f == null) return string.Empty;
            return f.GetAsText();
        }

        /// <summary>
        /// ① 角标分家：每类角标独立 hover，回调带 `CardBadgeKind`。
        ///
        /// 【2026-10-29 修复·hover 丢失】判定改为**每帧几何轮询**（`TickHover` + `GetGlobalRect().HasPoint`），
        /// 不再靠胶囊自己的 `mouse_entered`：胶囊是排版产物，鼠标不动时角标凭空长出来不会补发 enter 事件
        /// ⇒ 用户实测"角标在、悬停毫无反应"。故这里同时锁死"必须轮询"与"胶囊必须纯视觉（Ignore）"。
        /// </summary>
        public void TestBadge_封印与附属各自独立悬浮()
        {
            string src = Read("Script/UI/CardBadges.cs");
            Assert.IsFalse(string.IsNullOrEmpty(src), "必须能读到 CardBadges.cs");

            Assert.IsTrue(src.Contains("enum CardBadgeKind"), "必须用枚举区分角标种类（封印/附属）");
            Assert.IsTrue(src.Contains("CardBadgeKind.Seal") && src.Contains("CardBadgeKind.Attach"),
                "封印与附属必须各成一种角标");
            Assert.IsTrue(src.Contains("OnBadgeHover?.Invoke(host, kind)"),
                "hover 回调必须携带角标种类（否则视图无法只展开对应那一种）");
            Assert.IsTrue(src.Contains("MouseFilter = Control.MouseFilterEnum.Ignore"),
                "角标根节点只作布局容器（Ignore）");
            // 命中必须走几何轮询，不能退回 mouse_entered（那是"角标在但悬停没反应"的根因）
            Assert.IsTrue(src.Contains("public static void TickHover(Vector2 globalMouse)"),
                "必须提供每帧轮询入口 TickHover（视图 _Process 调用）");
            // 【2026-11-01】命中矩形必须取**视觉 AABB**：横置卡旋转 90° 后，胶囊的
            // `GetGlobalRect()`（原点+未旋转尺寸）与画面错开，用户实测"悬浮区和显示不一致"。
            Assert.IsTrue(src.Contains("CardLayoutHelper.VisualGlobalRect(pill).HasPoint(globalMouse)"),
                "命中判定必须用旋转后的视觉矩形轮询（横置卡上的胶囊画在哪就命中哪）");
            Assert.IsFalse(src.Contains("pill.MouseEntered +="),
                "禁止退回事件驱动：胶囊是排版产物，mouse_entered 在鼠标不动时不会补发");
            Assert.IsTrue(src.Contains("HoverTargets.Add(new HoverTarget"),
                "胶囊建出来必须登记进轮询表（否则永远命中不到）");
        }

        /// <summary>
        /// ①b 视图必须**每帧轮询**角标 hover（并负责离开/切场时的记账复位）。
        /// 单锁 `CardBadges` 里"有轮询方法"是不够的——没人调用等于没修。
        /// </summary>
        public void TestBadge_战场每帧轮询角标hover()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");
            Assert.IsTrue(ol.Contains("TickBadgeHover();"),
                "ArenaOl._Process 必须每帧调用 TickBadgeHover（否则角标悬停永远不会触发）");
            Assert.IsTrue(ol.Contains("CardBadges.TickHover(GetGlobalMousePosition())"),
                "轮询必须传当前鼠标全局坐标（与 GetGlobalRect 同一坐标系）");
            Assert.IsTrue(ol.Contains("CardBadges.EndHover();"),
                "鼠标不在战场（模态弹窗/切走）必须显式结束 hover");
            Assert.IsTrue(ol.Contains("CardBadges.ForgetHover();"),
                "离开战场必须清 hover 记账（否则下一场战场的首次展开会被幂等短路吃掉）；" +
                "但只能用 ForgetHover（清记账、保留胶囊登记），不能清进程级登记表");
        }

        /// <summary>
        /// ①c 轮询派发语义：同一目标持续悬停**只派发一次**（否则每帧重开面板会闪），
        /// 换一类胶囊要重新派发，移出后必须派发"结束"（视图靠它收尾）。
        /// 这是"角标 hover 完全失效"修复的运行时证据（不是源码字面量）。
        /// </summary>
        public void TestBadge_悬停轮询只派发一次_移出派发结束()
        {
            var host = new global::Godot.Control { Name = "Host", Size = new global::Godot.Vector2(140f, 196f) };
            var prevHover = CardBadges.OnBadgeHover;
            var prevEnd = CardBadges.OnBadgeHoverEnd;
            var hits = new System.Collections.Generic.List<string>();
            try
            {
                CardBadges.ResetHover();
                CardBadges.OnBadgeHover = (h, k) => hits.Add("hover:" + (k == CardBadgeKind.Seal ? "seal" : "attach"));
                CardBadges.OnBadgeHoverEnd = (h, k) => hits.Add("end:" + (k == CardBadgeKind.Seal ? "seal" : "attach"));

                CardBadges.Apply(host, attached: 1, sealedCount: 1);
                var seal = host.GetNodeOrNull<global::Godot.Panel>("__CardRelations/Seal");
                var attach = host.GetNodeOrNull<global::Godot.Panel>("__CardRelations/Attach");
                Assert.IsNotNull(seal, "封印区胶囊应已建出");
                Assert.IsNotNull(attach, "附属区胶囊应已建出");

                CardBadges.TickHover(seal.GetGlobalRect().GetCenter());
                Assert.AreEqual(1, hits.Count, "首次悬停应派发一次 hover");
                Assert.AreEqual("hover:seal", hits[0], "悬停封印区胶囊必须报 Seal");

                CardBadges.TickHover(seal.GetGlobalRect().GetCenter());
                Assert.AreEqual(1, hits.Count, "同一目标持续悬停不得重复派发（每帧重开面板会闪）");

                CardBadges.TickHover(attach.GetGlobalRect().GetCenter());
                Assert.AreEqual(2, hits.Count, "换一类胶囊应重新派发");
                Assert.AreEqual("hover:attach", hits[1], "悬停附属区胶囊必须报 Attach（不能混成封印）");

                CardBadges.TickHover(new global::Godot.Vector2(-5000f, -5000f));
                Assert.AreEqual(3, hits.Count, "移出胶囊必须派发一次结束");
                Assert.AreEqual("end:attach", hits[2], "结束事件要带上一类角标种类");

                CardBadges.TickHover(new global::Godot.Vector2(-5000f, -5000f));
                Assert.AreEqual(3, hits.Count, "已经在外面时不得重复派发结束");
            }
            finally
            {
                CardBadges.OnBadgeHover = prevHover;
                CardBadges.OnBadgeHoverEnd = prevEnd;
                CardBadges.ResetHover();
                host.Free();
            }
        }

        /// <summary>
        /// ①d 【2026-10-29 事故·切视角后悬停彻底失效】F1/F2 切视角必须**成对重新武装**角标悬停。
        ///
        /// 事故链（真机复现）：
        ///  ① 单机本地对局要操作双方 ⇒ 玩家必然按 F1/F2；
        ///  ② `SwitchViewSeat` → `ResetViewStateForSeatSwitch` → `DetachBadgePeek`，把 `CardBadges.OnBadgeHover`
        ///     置 null 并且 `ResetHover()` 清空了**进程级**胶囊登记表；
        ///  ③ 之后再也没有 `InitBadgePeek` ⇒ 胶囊照旧画在卡上，但悬停永远不触发（用户："依然没有展开"）。
        /// 锁三件事：切视角复位后必须重新 Init；Detach 不得清进程级登记表；登记表必须能被重排自愈。
        /// </summary>
        public void TestBadge_切视角后必须重新武装悬停()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");

            int reset = ol.IndexOf("private void ResetViewStateForSeatSwitch", System.StringComparison.Ordinal);
            Assert.IsTrue(reset >= 0, "必须能定位 ResetViewStateForSeatSwitch（F1/F2 的复位入口）");
            int detach = ol.IndexOf("DetachBadgePeek();", reset, System.StringComparison.Ordinal);
            int rearm = ol.IndexOf("InitBadgePeek();", reset, System.StringComparison.Ordinal);
            Assert.IsTrue(detach > 0, "切视角必须摘掉旧钩子（DetachBadgePeek）");
            Assert.IsTrue(rearm > detach,
                "切视角复位后**必须重新 InitBadgePeek**：否则按过一次 F1/F2 角标悬停就永久失效");

            // DetachBadgePeek 的方法体里不得出现清空登记表的调用
            int detachM = ol.IndexOf("private void DetachBadgePeek", System.StringComparison.Ordinal);
            Assert.IsTrue(detachM >= 0, "必须能定位 DetachBadgePeek");
            int endOfDetach = ol.IndexOf("private void ShowBadgePeek", detachM, System.StringComparison.Ordinal);
            Assert.IsTrue(endOfDetach > detachM, "必须能界定 DetachBadgePeek 的方法体");
            string body = ol.Substring(detachM, endOfDetach - detachM);
            Assert.IsFalse(body.Contains("CardBadges.ResetHover()"),
                "DetachBadgePeek 不得清**进程级**胶囊登记表：切视角后新胶囊只在重排时登记，清空即永久命中不到");
            Assert.IsTrue(body.Contains("CardBadges.ForgetHover()"),
                "DetachBadgePeek 只清 hover 记账（ForgetHover），保留胶囊登记");

            string badges = Read("Script/UI/CardBadges.cs");
            Assert.IsTrue(badges.Contains("public static void ForgetHover()"),
                "CardBadges 必须提供 ForgetHover（清记账、不清登记）");
            Assert.IsTrue(badges.Contains("RegisterHoverTarget(pill, host, kind);"),
                "胶囊必须在**每次重排**时登记（登记自愈），不能只在首次建出时登记一次");
        }

        /// <summary>
        /// ①e 登记自愈 + 记账复位：登记表被清空（旧战场退出、或切换过程中的旧实现行为）后，
        /// 只要重排一次就能重新命中；`ForgetHover` 之后同一张卡还能**再次**展开（不会被幂等短路吃掉）。
        /// </summary>
        public void TestBadge_登记自愈_记账复位后仍可命中()
        {
            var host = new global::Godot.Control { Name = "Host", Size = new global::Godot.Vector2(140f, 196f) };
            var prevHover = CardBadges.OnBadgeHover;
            var prevEnd = CardBadges.OnBadgeHoverEnd;
            var hits = new System.Collections.Generic.List<string>();
            try
            {
                CardBadges.ResetHover();
                CardBadges.OnBadgeHover = (h, k) => hits.Add("hover");
                CardBadges.OnBadgeHoverEnd = (h, k) => hits.Add("end");

                CardBadges.Apply(host, attached: 1, sealedCount: 0);
                var pill = host.GetNodeOrNull<global::Godot.Panel>("__CardRelations/Attach");
                Assert.IsNotNull(pill, "附属区胶囊应已建出");

                // 模拟"登记表被清空"（旧战场退出/切视角时清表）
                CardBadges.ResetHover();
                CardBadges.TickHover(pill.GetGlobalRect().GetCenter());
                Assert.AreEqual(0, hits.Count, "登记表被清空后确实命中不到（这是事故现场）");

                // 重排一次 ⇒ 自愈
                CardBadges.Apply(host, attached: 1, sealedCount: 0);
                CardBadges.TickHover(pill.GetGlobalRect().GetCenter());
                Assert.AreEqual(1, hits.Count, "重排后必须重新登记，悬停必须恢复");

                // ForgetHover（切视角用）：清记账但**不清登记**，同一张卡还能再展开一次
                CardBadges.ForgetHover();
                CardBadges.TickHover(pill.GetGlobalRect().GetCenter());
                Assert.AreEqual(2, hits.Count, "ForgetHover 之后同一胶囊必须能再次展开（切视角后还要能用）");
                Assert.AreEqual("hover", hits[1], "第二次仍应是展开事件（记账已复位，不应被幂等短路吃掉）");
                var unrelated = new global::Godot.Control();
                try { CardBadges.ReleaseTree(unrelated); }
                finally { unrelated.Free(); }
                CardBadges.ForgetHover();
                CardBadges.TickHover(pill.GetGlobalRect().GetCenter());
                Assert.AreEqual(3, hits.Count, "另一棵树退出不能取消当前悬停登记");
                CardBadges.ReleaseTree(host);
                CardBadges.TickHover(pill.GetGlobalRect().GetCenter());
                Assert.AreEqual(3, hits.Count, "整场退出必须摘除登记及其宿主引用");
            }
            finally
            {
                CardBadges.OnBadgeHover = prevHover;
                CardBadges.OnBadgeHoverEnd = prevEnd;
                CardBadges.ResetHover();
                host.Free();
            }
        }

        /// <summary>
        /// ①f 卡面 hover 会抬升 28px + 放大 1.18x，胶囊跟着移开 ⇒ 悬停必须**粘住**宿主卡，
        /// 否则"指针刚碰到胶囊，卡一抬、胶囊跑掉、展开又收回"，玩家看到的就是悬停没反应。
        /// </summary>
        public void TestBadge_卡片抬升时悬停粘住()
        {
            var host = new global::Godot.Control
            {
                Name = "Host",
                Size = new global::Godot.Vector2(140f, 196f),
                Position = new global::Godot.Vector2(100f, 100f),
            };
            var prevHover = CardBadges.OnBadgeHover;
            var prevEnd = CardBadges.OnBadgeHoverEnd;
            var hits = new System.Collections.Generic.List<string>();
            try
            {
                CardBadges.ResetHover();
                CardBadges.OnBadgeHover = (h, k) => hits.Add("hover");
                CardBadges.OnBadgeHoverEnd = (h, k) => hits.Add("end");

                CardBadges.Apply(host, attached: 0, sealedCount: 1);
                var pill = host.GetNodeOrNull<global::Godot.Panel>("__CardRelations/Seal");
                Assert.IsNotNull(pill, "封印区胶囊应已建出");

                global::Godot.Vector2 cursor = pill.GetGlobalRect().GetCenter();
                CardBadges.TickHover(cursor);
                Assert.AreEqual(1, hits.Count, "指针落到胶囊上必须展开");

                // 卡被 hover ⇒ 抬升 28px + 放大（胶囊随宿主一起上移），指针没动 ⇒ 不再落在胶囊矩形内
                // 单测里卡片不在树中，`Position` 的层级变换不保证即时反映到子节点，
                // 故直接平移胶囊本体来模拟"胶囊被抬走"，语义等价且不依赖布局时序。
                pill.OffsetTop -= 28f;
                pill.OffsetBottom -= 28f;
                Assert.IsFalse(pill.GetGlobalRect().HasPoint(cursor), "抬升后指针确实已不在胶囊上（事故现场）");
                CardBadges.TickHover(cursor);
                Assert.AreEqual(1, hits.Count, "指针还在宿主卡上时不得派发结束（否则展开会被抬升抖掉）");

                // 指针离开宿主卡 ⇒ 正常结束
                CardBadges.TickHover(new global::Godot.Vector2(-5000f, -5000f));
                Assert.AreEqual(2, hits.Count, "离开宿主卡必须派发结束");
                Assert.AreEqual("end", hits[1], "第二个事件应该是结束");
            }
            finally
            {
                CardBadges.OnBadgeHover = prevHover;
                CardBadges.OnBadgeHoverEnd = prevEnd;
                CardBadges.ResetHover();
                host.Free();
            }
        }

        /// <summary>
        /// ①g 【2026-11-01 用户实测·横置卡上的角标悬浮区与显示错位】胶囊是宿主卡的子节点，
        /// 宿主横置（旋转 90°）时胶囊也跟着转；此时 `Control.GetGlobalRect()` 仍返回
        /// "变换原点 + **未旋转**尺寸"，命中矩形落在胶囊右侧、还只有 16px 高 ⇒
        /// 玩家看到胶囊在左边、鼠标悬停却毫无反应（或在别处乱开）。
        ///
        /// 锁三件事：① 视觉 AABB 的宽高随旋转互换；② 旧 `GetGlobalRect` 中心与视觉胶囊错开（事故现场）；
        /// ③ 轮询命中必须用视觉框（本用例直接打真实的 `TickHover`，不是读源码字面量）。
        /// </summary>
        public void TestBadge_横置卡角标悬停用视觉包围盒()
        {
            var hostNode = new global::Godot.Control
            {
                Name = "TappedBadgeHost",
                Size = new global::Godot.Vector2(CardLayoutHelper.CARD_WIDTH, CardLayoutHelper.CARD_HEIGHT),
                PivotOffset = new global::Godot.Vector2(CardLayoutHelper.CARD_WIDTH / 2f, CardLayoutHelper.CARD_HEIGHT / 2f),
                Position = new global::Godot.Vector2(300f, 200f),
                RotationDegrees = 90f,
            };

            var tree = global::Godot.Engine.GetMainLoop() as global::Godot.SceneTree;
            var attachHost = GameManager.Instance != null
                             && global::Godot.GodotObject.IsInstanceValid(GameManager.Instance)
                ? (global::Godot.Node)GameManager.Instance
                : tree?.Root;
            try { attachHost?.AddChild(hostNode); } catch { /* 挂不上也继续：几何契约仍可断言 */ }

            var prevHover = CardBadges.OnBadgeHover;
            var prevEnd = CardBadges.OnBadgeHoverEnd;
            var hits = new System.Collections.Generic.List<string>();
            try
            {
                CardBadges.ResetHover();
                CardBadges.OnBadgeHover = (h, k) => hits.Add("hover:" + (k == CardBadgeKind.Seal ? "seal" : "attach"));
                CardBadges.OnBadgeHoverEnd = (h, k) => hits.Add("end");

                CardBadges.Apply(hostNode, attached: 0, sealedCount: 1);
                var pill = hostNode.GetNodeOrNull<global::Godot.Panel>("__CardRelations/Seal");
                Assert.IsNotNull(pill, "封印区胶囊应已建出");

                var visual = CardLayoutHelper.VisualGlobalRect(pill);
                Assert.IsTrue(global::Godot.Mathf.Abs(visual.Size.X - 16f) <= 0.6f,
                    $"横置后胶囊视觉宽＝原高（应≈16，实际 {visual.Size.X}）");
                Assert.IsTrue(global::Godot.Mathf.Abs(visual.Size.Y - pill.Size.X) <= 0.6f,
                    $"横置后胶囊视觉高＝原宽（应≈{pill.Size.X}，实际 {visual.Size.Y}）");

                var legacy = pill.GetGlobalRect();
                Assert.IsFalse(visual.HasPoint(legacy.GetCenter()),
                    "旧 GetGlobalRect 的中心与画面里的胶囊错开（这正是用户看到的『偏移』）");

                CardBadges.TickHover(legacy.GetCenter());
                Assert.AreEqual(0, hits.Count, "按旧的未旋转矩形不应再触发展开");

                CardBadges.TickHover(visual.GetCenter());
                Assert.AreEqual(1, hits.Count, "指针落在画出来的胶囊上必须展开");
                Assert.AreEqual("hover:seal", hits[0], "横置卡上悬停的仍应是封印区胶囊");
            }
            finally
            {
                CardBadges.OnBadgeHover = prevHover;
                CardBadges.OnBadgeHoverEnd = prevEnd;
                CardBadges.ResetHover();
                if (hostNode.GetParent() != null) hostNode.GetParent().RemoveChild(hostNode);
                hostNode.QueueFree();
            }
        }

        /// <summary>
        /// ①h 展开面板里的成员卡必须与场上卡**显示一致**（指示物/区域角标），
        /// 且只显示不参与悬停（否则面板里再开一层面板）。
        /// 面板与宿主/收起范围都必须用视觉包围盒（横置宿主的锚点不偏移）。
        /// </summary>
        public void TestBadge_展开面板成员显示角标且锚点用视觉框()
        {
            string peek = Read("Script/UI/CardBadgePeek.cs");
            Assert.IsTrue(peek.Contains("CardBadges.ApplyFor(ui, inst, registerHover: false)"),
                "面板成员必须补画角标（时间标志等），但不得登记悬停");
            Assert.IsTrue(peek.Contains("CardLayoutHelper.VisualGlobalRect(host)"),
                "面板锚点必须按宿主的视觉包围盒算（横置卡不偏移）");

            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsTrue(ol.Contains("CardLayoutHelper.VisualGlobalRect(_badgePeek.Host)"),
                "面板收起范围也必须按宿主视觉包围盒算");
        }

        /// <summary>② 展开列表必须按种类过滤：封印只认 SealedBy，附属只认 AttachedTo；禁止无过滤混排。</summary>
        public void TestBadge_展开列表按种类过滤()
        {
            // 【单机改造·批 3】单机热座 `Arena.BadgePeek.cs` 已删除，角标展开只剩联机一份实现。
            foreach (var path in new[] { "Script/UI/ArenaOl.cs" })
            {
                string src = Read(path);
                Assert.IsFalse(string.IsNullOrEmpty(src), $"必须能读到 {path}");

                Assert.IsTrue(src.Contains("kind == CardBadgeKind.Seal"),
                    $"{path}：必须按角标种类分支（封印 / 附属）");
                Assert.IsTrue(src.Contains("ReferenceEquals(s.SealedBy, inst)"),
                    $"{path}：封印卡必须校验 SealedBy == 宿主（不混入封印于地区的卡）");
                Assert.IsTrue(src.Contains("ReferenceEquals(m.AttachedTo, inst)"),
                    $"{path}：附属卡必须校验 AttachedTo == 宿主（不混入结附于地区的卡）");
                Assert.IsFalse(src.Contains("if (m != null) members.Add(m);"),
                    $"{path}：**禁止**无过滤地把附属塞进列表（旧实现＝封印/附属混排，用户已否决）");
            }
        }

        /// <summary>③ 双击＝激活：面板卡片双击必须转调既有双击激活链路，单击仍只置选中。</summary>
        public void TestBadge_面板内双击发动激活能力()
        {
            string peek = Read("Script/UI/CardBadgePeek.cs");
            Assert.IsFalse(string.IsNullOrEmpty(peek), "必须能读到 CardBadgePeek.cs");

            Assert.IsTrue(peek.Contains("Action<CardUI> onActivate"),
                "展开面板必须暴露 onActivate 出口（双击发动）");
            Assert.IsTrue(peek.Contains("mb.DoubleClick") && peek.Contains("_onActivate?.Invoke(capturedUi)"),
                "双击（DoubleClick）必须走 onActivate；单击仍走 onPick（只置选中、不提交）");

            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsTrue(ol.Contains("OnAttachmentDoubleClicked(ui)"),
                "联机：双击必须走上行激活意图的既有链路（服务端权威校验）");
        }

        // ============================================================
        // 【2026-10-19】"hover 展开附属卡后点那张卡，窗口直接关、JC020 发不动" 的回归契约。
        //
        // 事故是三处叠加，缺任何一处的锁，问题都会复发：
        //  ① 面板里的卡是真 `CardUI`，`MouseEntered` 会申请**整卡预览**（同层 830、后建 ⇒ 盖住面板），
        //     鼠标落点变成"在预览上" ⇒ 面板被判成"鼠标离开"自动收起；
        //  ② 联机端把**单击**出口写成了"收起面板"，而双击的第一次按下就是单击 ⇒ 第二次按下没面板可点；
        //  ③ 两个视图的 `_Input` 先于 `_GuiInput`，命中场上卡时 `AcceptEvent()` 把左键整条吞掉。
        // ============================================================

        /// <summary>① 面板内卡面只作画、不抢鼠标：输入必须由命中槽转交（否则整卡预览会盖住面板）。</summary>
        public void TestBadge_面板内卡面只作画不抢鼠标()
        {
            string peek = Read("Script/UI/CardBadgePeek.cs");
            Assert.IsFalse(string.IsNullOrEmpty(peek), "必须能读到 CardBadgePeek.cs");

            Assert.IsTrue(peek.Contains("slot.GuiInput += ev => HandleMemberInput"),
                "点击/双击必须由**命中槽**转发（CardUI 自己收会连带触发整卡预览浮层，把面板盖住）");
            Assert.IsTrue(peek.Contains("ui.MouseFilter = MouseFilterEnum.Ignore"),
                "内层 CardUI 必须压成 Ignore（只作画）：否则 MouseEntered 会弹出整卡预览与面板抢同一层");
            Assert.IsTrue(peek.Contains("MouseFilter = MouseFilterEnum.Stop"),
                "命中槽必须是 Stop（Pass/Ignore 都收不到 GuiInput）");
        }

        /// <summary>② 单击**绝不关闭**面板：双击的第一次按下就是单击，关了就没有第二次。</summary>
        public void TestBadge_单击不关闭展开面板()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(ol.Contains("_ => _badgePeek?.HideNow()"),
                "联机：禁止把单击出口写成『收起面板』——双击的第一次按下会被它吃掉（用户实测根因）");
            Assert.IsTrue(ol.Contains("ShowNear(host, title, members, OnPileMemberPicked, OnBadgeMemberActivated)"),
                "联机：单击出口必须是『置选中/纯浏览』，不能收起面板");

        }

        /// <summary>③ 双击判定要自带时间窗（`_Input` 吞掉第一次按下时，事件上的 DoubleClick 拿不到）。</summary>
        public void TestBadge_双击判定自带时间窗()
        {
            string peek = Read("Script/UI/CardBadgePeek.cs");
            Assert.IsTrue(peek.Contains("DoubleClickMs"),
                "必须自持双击时间窗常量（事件标记可能被全局输入吞掉）");
            Assert.IsTrue(peek.Contains("mb.DoubleClick || sameCard"),
                "双击＝事件标记 **或** 同一张卡在时间窗内的第二次按下");
            Assert.IsTrue(peek.Contains("_lastClickUid = isDoubleClick ? null : uid"),
                "双击后必须清记账，避免把第三次点击又算成一次双击");
        }

        /// <summary>④ 视图全局输入必须对『面板内落点』放行（`_Input` 先于 `_GuiInput` 且会 AcceptEvent）。</summary>
        public void TestBadge_全局输入放行面板内落点()
        {
            // 【单机改造·批 3】单机热座 `Arena.cs` 已删除，战场只剩 `ArenaOl` 一份实现；
            // 该契约现在只对 ArenaOl 有意义（保留循环形式，便于将来若有第二个战场实现时一眼看出缺口）。
            foreach (var path in new[] { "Script/UI/ArenaOl.cs" })
            {
                string src = Read(path);
                Assert.IsFalse(string.IsNullOrEmpty(src), $"必须能读到 {path}");
                Assert.IsTrue(src.Contains("_badgePeek.ContainsGlobalPoint(peekMb.GlobalPosition)"),
                    $"{path}：落点在可见展开面板内时，全局输入必须 return 放行给 GUI");
            }
        }

        /// <summary>⑤ 展开面板必须**照实表现横置**（旋转 90° + 槽位换成 (卡高, 卡宽)）。</summary>
        public void TestBadge_展开面板显示横置卡()
        {
            string peek = Read("Script/UI/CardBadgePeek.cs");
            Assert.IsTrue(peek.Contains("bool tapped = inst.IsTapped"),
                "面板必须读卡的横置状态");
            Assert.IsTrue(peek.Contains("float slotW = tapped ? cardH : cardW"),
                "横置卡的槽位必须是 (卡高, 卡宽)（视觉包围盒换成横的）");
            // 【2026-11-06·S1】写法从裸写 `RotationDegrees = 90f` 收口到 `SnapRotation(90f)`：
            // 面板内的卡位置由槽硬锁，旋转必须**瞬置**并且清掉 `_rotActive`
            // （否则 `CardUI._Process` 下一帧会把角度又拉回中间值）。语义等价、约束更强。
            Assert.IsTrue(peek.Contains("ui.SetTapped(true)") && peek.Contains("ui.SnapRotation(90f)"),
                "横置卡必须真的旋转 90°（玩家靠它判断本回合还能不能横置自身，如 JC020 的代价）");
        }

        // ============================================================
        // 【2026-10-19】两条"看着像布局、实际决定功能能不能用"的契约：
        //  A. **链式选择窗必须先关本窗、再跑回调**——否则下一级窗（墓地行动的"选择地区"）
        //     会被上一级仍然可见的模态 popup 压掉，用户看到的就是"点了没有任何反应"。
        //  B. **面板内可激活的卡必须画绿框**——成员卡被折叠成角标后场上没有可看的卡面，
        //     玩家只能从这个面板判断"这张能不能发动"，不画就等于不可发现。
        // ============================================================

        /// <summary>
        /// A. 链式选择窗：`Hide()` 必须在 `chosen` 回调之前执行。
        ///
        /// 【2026-10-27 收窄】原先还守着"单机 `ActivationChoiceWindow` 必须先 Dismiss 再跑 OnChosen"。
        /// 该窗口只由已删除的热座 `Arena` 实例化（2026-10-27 批 4 删除），现连同断言一并移除；
        /// 保留"先关本窗再开下一窗"的**联机**版本（`OnlineActivationChoiceWindow.ChooseAndClose`），
        /// 因为那才是唯一还在跑的链式选择出口。
        /// </summary>
        public void TestWindow_链式选择窗先关本窗再开下一窗()
        {
            string online = Read("Script/UI/OnlineActivationChoiceWindow.cs");
            Assert.IsFalse(string.IsNullOrEmpty(online), "必须能读到 OnlineActivationChoiceWindow.cs");
            int hideIdx = online.IndexOf("private void ChooseAndClose", System.StringComparison.Ordinal);
            Assert.IsTrue(hideIdx >= 0, "必须能定位 ChooseAndClose（联机选项窗的唯一选择出口）");
            int hideCall = online.IndexOf("PopupTransition.Close(this, free: true);", hideIdx, System.StringComparison.Ordinal);
            int invoke = online.IndexOf("chosen?.Invoke();", hideIdx, System.StringComparison.Ordinal);
            Assert.IsTrue(hideCall > 0 && invoke > 0, "ChooseAndClose 里必须同时有关闭窗口与 chosen?.Invoke()");
            Assert.IsTrue(hideCall < invoke,
                "联机：必须先 Hide() 再跑 chosen 回调（QueueFree 是帧末延迟释放，挡不住 popup 秩序）");

            string ol = Read("Script/UI/ArenaOl.cs");
            int openWin = ol.IndexOf("private void OpenOnlineChoiceWindow", System.StringComparison.Ordinal);
            Assert.IsTrue(openWin >= 0, "必须能定位 OpenOnlineChoiceWindow");
            int oldClose = ol.IndexOf("PopupTransition.Close(_onlineChoiceWindow, free: true);", openWin, System.StringComparison.Ordinal);
            int newPopup = ol.IndexOf("WindowCenter.PopupCentered(_onlineChoiceWindow);", openWin, System.StringComparison.Ordinal);
            Assert.IsTrue(oldClose > 0 && newPopup > oldClose, "旧选项窗在新窗弹出之前释放");
        }

        /// <summary>
        /// 【2026-11-14·用户口径 1】PM 面板的「选卡」必须能**点进展开浮窗**选卡
        /// （附属区 / 封印区 / 墓地区 / 资产区的卡被折叠成角标或堆叠后，场上已经没有任何命中矩形）。
        ///
        /// 【2026-11-30·用户口径 修正】"先问浮窗"必须加一道**落点门禁**，否则会反过来咬人：
        /// 浮窗在悬停宿主角标胶囊时就已打开，而它的命中域并入成员整卡浮层 ⇒ 无条件先问会变成
        /// 「点角色/秘社/附属，填进来的却是它附属区/封印区里的卡」。现在的口径：
        ///  ① 面板要能回答"这个点压中哪个成员"（`MemberUidAt`），否则视图无处可问；
        ///  ② **只有落点在浮窗自己身上**（`ContainsGlobalPoint`）才由它回答 —— 门禁必须在 `MemberUidAt` 之前；
        ///  ③ 浮窗没接住 ⇒ 走 `PickPmDirectUidAt`（点中哪张就是哪张，折叠成角标的卡不在直接命中范围内）；
        ///  ④ 命中后必须回填并退出拾取（只提示不填＝白点一次）。
        /// 另加一条反向约束：`MemberUidAt` **不得**接进 `HandleMemberInput` 的出口链 ——
        /// 拾取态的点击由 `_Input` 全权处理，接进来会变成一次点击填两次。
        /// </summary>
        public void TestBadge_展开浮窗内的卡可被PM选中()
        {
            string peek = Read("Script/UI/CardBadgePeek.cs");
            Assert.IsTrue(peek.Contains("public string MemberUidAt(Vector2 globalPos)"),
                "面板必须暴露 MemberUidAt（PM 拾取问「这个点压中谁」的唯一入口）");
            Assert.IsTrue(peek.Contains("_slots[i].Ui?.Instance?.UID"),
                "命中结果必须是成员**实例 UID**（PM 命令只认 inst_N；给卡号会让 move/attach 随机挑一张）");

            int inputAt = peek.IndexOf("private void HandleMemberInput", System.StringComparison.Ordinal);
            int inputEnd = peek.IndexOf("public void HideNow", inputAt, System.StringComparison.Ordinal);
            Assert.IsTrue(inputAt > 0 && inputEnd > inputAt, "应能定位 HandleMemberInput 的函数体");
            string inputBody = peek.Substring(inputAt, inputEnd - inputAt);
            Assert.IsFalse(inputBody.Contains("MemberUidAt"),
                "MemberUidAt 只能是只读查询，不得接进成员输入出口（拾取态点击由 _Input 全权处理，接进来会重复填值）");

            string ol = Read("Script/UI/ArenaOl.cs");
            int peekGate = ol.IndexOf("peek.ContainsGlobalPoint(globalPos)", System.StringComparison.Ordinal);
            int peekAsk = ol.IndexOf("peek.MemberUidAt(globalPos)", System.StringComparison.Ordinal);
            int direct = ol.IndexOf("string uid = PickPmDirectUidAt(globalPos)", System.StringComparison.Ordinal);
            Assert.IsTrue(peekGate > 0, "ArenaOl 的 PM 拾取必须先判「落点是否在浮窗里」");
            Assert.IsTrue(peekAsk > 0, "ArenaOl 的 PM 拾取必须询问展开浮窗");
            Assert.IsTrue(peekGate < peekAsk, "落点门禁必须排在 MemberUidAt 之前（否则浮窗一开着就抢宿主卡的点击）");
            Assert.IsTrue(direct > peekAsk, "浮窗没接住时才走场上命中（点中哪张就是哪张）");

            int fillAt = ol.IndexOf("_pmPad?.FillSlot(key, peekUid)", System.StringComparison.Ordinal);
            Assert.IsTrue(fillAt > peekAsk && fillAt < direct, "压中浮窗成员后必须立刻回填（只提示不填＝白点）");
        }

        /// <summary>
        /// 【2026-11-30·用户口径】点角色/秘社/附属必须填**它自己**，不能"默认选中附属区或封印区的卡"。
        ///
        /// 病根（源码级可守的部分）：被折叠成宿主角标的附属/封印，节点 `Visible=false` 但**仍在
        /// `_cardUIMap` 里**、位置被 `CollapseToHostBadge` 摆到宿主中心、尺寸还是整张卡。
        /// 旧实现第一步用 `PickFieldCardAt`（**不看 `Visible`**，也不含秘社）⇒ 点宿主会先命中它身上的附属。
        ///
        /// 三条硬约束：
        ///  ① 直接命中必须过 `IsPmDrawnCardUI`（`Visible &amp;&amp; IsVisibleInTree`）；
        ///  ② `PickPmDirectUidAt` **不得**再借 `PickFieldCardAt`（那条路的语义正是我们要绕开的）；
        ///  ③ 秘社必须与场上卡**同一次 ZIndex 比较**（否则秘社上的附属永远先命中）。
        /// 反面验证：把 `IsPmDrawnCardUI` 那道 `continue` 删掉 ⇒ ① 红。
        /// </summary>
        public void TestBadge_PM选卡点宿主填宿主自己()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            int fn = ol.IndexOf("private string PickPmDirectUidAt", System.StringComparison.Ordinal);
            Assert.IsTrue(fn > 0, "ArenaOl 应有 PickPmDirectUidAt（点中哪张就是哪张）");
            int fnEnd = ol.IndexOf("private static bool IsPmDrawnCardUI", fn, System.StringComparison.Ordinal);
            Assert.IsTrue(fnEnd > fn, "应能在 IsPmDrawnCardUI 之前找到该函数结尾");
            string body = ol.Substring(fn, fnEnd - fn);

            Assert.IsTrue(body.Contains("IsPmDrawnCardUI"),
                "直接命中必须排除「没画出来」的卡（折叠成角标的附属/封印 Visible=false）");
            Assert.IsFalse(body.Contains("PickFieldCardAt"),
                "不得再借 PickFieldCardAt：它不看 Visible、也不含秘社，正是「点宿主填附属」的根因");
            Assert.IsTrue(body.Contains("_councilCardUIMap"),
                "秘社必须参与命中（秘社上的附属同样被折到秘社中心）");
            Assert.IsTrue(body.Contains("CardZone.SealedZone"),
                "直接画在地区行里的封印卡也应能点（点封印＝选中封印本身）");

            // 判据本体：两个可见性开关都要判
            int helper = ol.IndexOf("private static bool IsPmDrawnCardUI", System.StringComparison.Ordinal);
            int helperEnd = ol.IndexOf("/// <summary>", helper, System.StringComparison.Ordinal);
            Assert.IsTrue(helperEnd > helper, "应能界定 IsPmDrawnCardUI 的函数体");
            string helperBody = ol.Substring(helper, helperEnd - helper);
            Assert.IsTrue(helperBody.Contains("ui.Visible && ui.IsVisibleInTree()"),
                "判据必须是「真的画在画面上」（Visible 且整条链可见）");
            Assert.IsTrue(helperBody.Contains("IsHidden"),
                "隐藏占位（对手牌库/手牌）不得被选中（填进去的命令一定被拒）");
        }

        /// <summary>
        /// 【2026-11-14·用户口径 2】PM 选卡**点卡组＝牌库顶那张**。
        ///
        /// 牌库面板整块只有卡背 + 数量，没有可点的卡面 ⇒ 只能按"该座位牌库桶的第 0 条"取顶牌。
        /// 两条硬约束：桶序是**自顶向下**（`DeckManager` 取 `[0]` 作抽牌口），面板要经
        /// `DeckZoneOf` 取（含视角镜像，直接读 `_p1DeckZone` 在 P2 视角会点谁都算 P1）；
        /// 且必须经 `PmPadSpecs.InstUidOf` 还原（牌库条目是 `hidden_...` 占位，自己拼 `inst_` 拼不出真 UID）。
        /// </summary>
        public void TestBadge_PM选卡点卡组等于牌库顶()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            int fn = ol.IndexOf("private string PickPmDeckTopUidAt", System.StringComparison.Ordinal);
            Assert.IsTrue(fn > 0, "ArenaOl 应有 PickPmDeckTopUidAt（点卡组＝顶牌）");
            int fnEnd = ol.IndexOf("private string PickPmDirectUidAt", fn, System.StringComparison.Ordinal);
            Assert.IsTrue(fnEnd > fn, "应能在 PickPmDirectUidAt 之前找到该函数结尾");
            string body = ol.Substring(fn, fnEnd - fn);

            Assert.IsTrue(body.Contains("GetZoneCards(CardZone.Deck"),
                "必须按座位取牌库桶（快照里牌库是 hidden 占位，但桶序与 StableId 都在）");
            Assert.IsTrue(body.Contains("cards[0]"),
                "牌库桶序自顶向下 ⇒ 顶牌是第 0 条（取末条会变成抽牌口另一头）");
            Assert.IsTrue(body.Contains("PmPadSpecs.InstUidOf"),
                "必须经 InstUidOf 还原实例 UID（隐藏区没有真 UID，自己拼不出来）");
            Assert.IsTrue(body.Contains("DeckZoneOf(s)"),
                "必须按 DeckZoneOf 取面板（含视角镜像）；直接读 _p1DeckZone 在 P2 视角会算错人");

            // 接线：点牌库要真的回填 + 明确"空库"的失败文案（静默什么都不做＝玩家以为面板坏了）
            Assert.IsTrue(ol.Contains("牌库是空的：没有顶牌可填"),
                "空牌库必须给出明确回执，不能静默什么都不发生");
        }

        /// <summary>B. 面板内可激活的卡必须显示绿框（探针由视图注入，面板本身不判定规则）。</summary>
        public void TestBadge_面板内可激活卡显示高亮()
        {
            string peek = Read("Script/UI/CardBadgePeek.cs");
            Assert.IsTrue(peek.Contains("ActivatableProbe"),
                "面板必须暴露 ActivatableProbe 探针（规则判定留在视图/Controller，面板只负责画）");
            Assert.IsTrue(peek.Contains("SetActivatableHighlight("),
                "造卡后必须调用 SetActivatableHighlight（否则折叠进面板的卡永远是白框）");

            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsTrue(ol.Contains("ActivatableProbe"),
                "联机：必须给面板注入可发动探针（服务端投影优先）");
        }

        // ============================================================
        // 【2026-11-20·用户口径】HOVER 窗里的牌自己还有封印/附属 ⇒ 在它上面**再开一层**
        // 例：LC015 上有封印卡，鼠标压住 HOVER 区里 LC015 的「封印区×N」→ 弹 LC015 的封印列表，
        // 且**原本那层不许关**。
        // ============================================================

        /// <summary>胶囊必须能"按种类取回"（嵌套轮询靠几何问'压在哪颗上'）。</summary>
        public void TestBadge_胶囊可按种类取回()
        {
            var host = new global::Godot.Control { Name = "PillHost", Size = new global::Godot.Vector2(140f, 196f) };
            try
            {
                CardBadges.ResetHover();
                CardBadges.Apply(host, attached: 0, sealedCount: 1, registerHover: false);

                var seal = CardBadges.GetRelationPill(host, CardBadgeKind.Seal);
                Assert.IsNotNull(seal, "有封印时封印胶囊应能按种类取回");
                Assert.IsTrue(ReferenceEquals(seal,
                        host.GetNodeOrNull<global::Godot.Control>("__CardRelations/Seal")),
                    "取回的必须是同一颗胶囊（不是新建的副本）");
                Assert.IsNull(CardBadges.GetRelationPill(host, CardBadgeKind.Attach),
                    "没有附属时必须返回 null（否则会把封印误判成附属）");
                Assert.IsNull(CardBadges.GetRelationPill(null, CardBadgeKind.Seal), "null 宿主返回 null");
            }
            finally
            {
                CardBadges.ResetHover();
                host.Free();
            }
        }

        /// <summary>
        /// 嵌套的三条硬约束（顺序/域/独占），任一条破了用户都会立刻看到：
        ///  ① 父窗的"域"必须包含子窗 —— 否则鼠标一移到子窗上，父窗按 0.25s 轮询把自己（连同子窗）收掉；
        ///  ② 子窗**不得**释放 `CardPreviewBus` 独占 —— 独占属于顶层那次展开；子窗收一次就把父窗的保护撤了，
        ///     战场整卡浮层会盖回父窗上；
        ///  ③ 开子窗**不得**收起本窗（用户原话："这个窗口打开的时候不能关闭原本的封印窗"）。
        ///
        /// headless 合不成"鼠标停胶囊"这件事（GPU 命中链不在），故用源码锚点钉接线，
        /// 观感仍由真机验收；几何判定本身由 `TestBadge_胶囊可按种类取回` + 既有悬停用例覆盖。
        /// </summary>
        public void TestBadge_面板内再开一层且父窗保持打开()
        {
            string peek = Read("Script/UI/CardBadgePeek.cs");
            Assert.IsFalse(string.IsNullOrEmpty(peek), "必须能读到 CardBadgePeek.cs");

            Assert.IsTrue(peek.Contains("private bool TickNestedBadgeHover(Vector2 mouse)"),
                "必须提供面板内的胶囊轮询入口");
            Assert.IsTrue(peek.Contains("bool onPill = TickNestedBadgeHover(mouse)"),
                "TickMemberHover 必须每帧先轮询面板内胶囊（否则 HOVER 区里的封印文字点不动）");
            Assert.IsTrue(peek.Contains("CardBadges.GetRelationPill(ui, NestedKinds[k])"),
                "胶囊必须按种类几何命中（镜像卡是 registerHover:false，进不了全局轮询表）");

            // ① 父窗域包含子窗
            Assert.IsTrue(peek.Contains("_nested.ContainsGlobalPoint(globalPos)"),
                "ContainsGlobalPoint 必须并入嵌套子窗的域，否则父窗会被自己的收起轮询收掉");

            // ② 子窗不持独占
            Assert.IsTrue(peek.Contains("if (!IsNested) CardPreviewBus.ReleaseExclusive(ExclusiveTag)"),
                "子窗不得释放父窗的 CardPreviewBus 独占");

            // ③ 开子窗不关自己：OpenNested 里只允许出现 `_nested...HideNow()`
            int at = peek.IndexOf("private void OpenNested", System.StringComparison.Ordinal);
            Assert.IsTrue(at > 0, "应存在 OpenNested");
            int end = peek.IndexOf("private void EnsureNested", at, System.StringComparison.Ordinal);
            Assert.IsTrue(end > at, "应能界定 OpenNested 的方法体");
            string body = peek.Substring(at, end - at);
            foreach (string raw in body.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("//", System.StringComparison.Ordinal)) continue;
                Assert.IsFalse(line == "HideNow();" || line == "this.HideNow();",
                    "OpenNested 里不得收起本窗 —— 子窗弹出时父窗必须保持打开（用户口径）");
            }
            Assert.IsTrue(body.Contains("_nested.ShowNear("), "子窗必须用 ShowNear 摆在那张镜像卡上方");

            // 子窗位置按全局坐标写（父节点是上一层浮窗，写 Position 会整体偏移）
            Assert.IsTrue(peek.Contains("GlobalPosition = new Vector2(x, y)"),
                "子窗位置必须是全局坐标（父节点不在原点）");

            // PM 拾取/收起域都要认得子窗
            Assert.IsTrue(peek.Contains("_nested.MemberUidAt(globalPos)"),
                "MemberUidAt 必须先问子窗（子窗在上，先答它）");
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsTrue(ol.Contains("_badgePeek.ContainsGlobalPoint(peekMb.GlobalPosition)"),
                "战场 _Input 的'面板内落点放行'靠 ContainsGlobalPoint ⇒ 子窗内点击也要能落到子窗上");
        }
    }
}
