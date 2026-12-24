using Godot;
using System.Collections.Generic;

namespace Script.UI
{
    /// <summary>
    /// 【2026-11-04·M2】卡牌"飞行投影层"：把一张**即将被销毁的真实卡**接管过来，
    /// 从它现在的位置飞到目标位，落地后自毁。
    ///
    /// ---- 为什么必须有这一层（缺口②③）----
    /// 牌库 / 世界牌库里的"卡"不是 `CardUI`：`OnlineDeckZone` 里是 `Setup(null)` 的 **100×140 卡背缩略牌**，
    /// `ProcessMode=Disabled`、位置由牌堆自己算。抽到手上时它是**另一个节点**（140×196、真卡面），
    /// 两者之间没有任何"同一个 uid 的节点"可供回跳 —— 所以 `CardMoveAnim` 那套"新节点回跳到旧位"用不上。
    ///
    /// 两个方向的做法不同，但都落在本层：
    ///  · **牌库 → 手牌（抽牌）**：不需要本层。`ArenaOl` 在采集起点时**额外**给"上一份快照里还在牌库的卡"
    ///    补一条"牌库位"姿态（见 `AddOriginPoses`），新造出来的手牌卡就会从牌堆位置起飞；
    ///    旧面＝背面、新面＝正面 ⇒ 顺带在**飞行途中翻面**（复用 `CardFlipAnim`）。
    ///  · **任意 → 牌库（洗回 / 放回牌顶 / 调查归还）**：必须用本层。目标位置在牌堆里没有可回跳的节点，
    ///    所以把**旧节点本身**接管过来飞向牌堆，落地销毁 —— 视觉上就是"这张卡被塞回牌堆"。
    ///
    /// ---- 为什么接管旧节点，而不是"再造一个投影"----
    /// 再造投影需要从 `ZoneCardRef` 反推卡面（模板 / 秘社 / 卡背占位各一套），等于把 `SetupCardUI` 复刻一遍；
    /// 而旧节点此刻正好**画着正确的卡面**，`RemoveChild` + `AddChild` 就搬过去了，零重建成本。
    ///
    /// ---- 与 `CardMoveAnim` 的关系（不要合并）----
    /// `CardMoveAnim` 的位移是"新节点回跳到旧位，再交给 `CardUI._Process` 自己插值"（**终点由排版写死**）；
    /// 本层是"由本层自己插值，终点是一个外部给的坐标"（**没有排版参与**）。两者都用"不引 Tween"的口径，
    /// 但驱动源不同：前者靠 `CardUI._Process`，后者靠本层 `_Process` —— 合并会让 `CardUI` 多一套"外部目标"状态。
    /// </summary>
    public partial class CardFlyLayer : Control
    {
        /// <summary>
        /// 飞行时长（秒）。
        ///
        /// 【2026-11-06·A6】0.26 → **0.55**：真机反馈"卡组进墓地有动画、墓地回卡组没有"。
        /// 排查结论是**这条通道本身是通的**（`LastDeckReturnsForTest` 在端到端测试里 &gt; 0，
        /// 节点确实被接管并飞向牌堆），只是 0.26 秒飞完全程 ⇒ 肉眼读作"闪一下就没"，
        /// 与反向那条（走 `CardMoveAnim` 的指数收敛，约 1.1 秒）观感差一个量级，
        /// 用户自然判定为"没有动画"。这里与 `CardUI.ReturnSpeed` 的感知时长对齐到同一档，
        /// 但仍刻意短一点点：它是一次性动作，玩家已经预期它结束，拖长会显得"卡在飞"。
        /// </summary>
        public const float DefaultDuration = 0.61f;
        public const float PlayDuration = 0.70f;
        public const float PlayLiftScale = 1.22f;
        // 缓出曲线在约 72% 的时间走完 92% 的距离，其余路程用于收回到目标尺寸。
        internal const float LiftPeakDistance = 0.92f;

        /// <summary>
        /// 【2026-11-06·S5】错峰步长（秒）：同一批里**起点重合**的卡依次推迟这么久出发。
        ///
        /// 为什么必须有：一次抽 3 张 / 一次弃 3 张时，三张的起点是**同一个锚点**（牌堆中心、堆叠顶部），
        /// 同时起跑会完全叠成一张，肉眼读作"只飞了一张，另外两张凭空出现在终点"。
        /// 0.10s 是"能数出张数、又不至于让最后一张等太久"的折中（3 张 = 0 / 0.10 / 0.20）。
        /// </summary>
        public const float StaggerStep = 0.10f;

        /// <summary>起点相距小于这个距离就算"同一锚点"（牌堆卡背按索引有 2~4px 错位，必须容忍）。</summary>
        public const float StaggerRadius = 48f;

        private sealed class Flight
        {
            public Control Card;
            public Vector2 From;
            public Vector2 To;
            public float Duration;
            public float Age;      // 已存活时间（含延迟）
            public float Delay;    // 起跑前等待
            public bool Flips;
            public bool ToFaceUp;
            public bool FaceApplied;

            /// <summary>【2026-11-04·M5】落地时的尺寸系数（1 ＝ 保持原尺寸；洗回牌库 = 0.714）。</summary>
            public float ToScale;

            /// <summary>
            /// 【2026-11-20】起飞时的尺寸系数。旧实现写死 1 —— 因为战场卡都是 140×196。
            /// 资产区卡改为与牌库/墓地同尺寸（静止缩放 0.714）之后，从资产区飞到牌堆的卡
            /// 若仍从 1.0 起算，起飞那一刻会**先被撑大 40%**再缩回去。
            /// </summary>
            public float FromScale = 1f;
            public bool Settle;
            public bool FadeOnSettle;
            public System.Func<Vector2> TrackTarget;
            public float FromRotation;
            public float? ToRotation;

            /// <summary>
            /// 【2026-11-07·P2a】落地后**保留**节点（预测卡要停在落点等快照校正，不能像离场卡那样自毁）。
            /// 落地后位置不再由本层写 —— 预测卡自己没有 `_Process`，会静静停在落点。
            /// </summary>
            public bool KeepOnLand;
            public System.Action OnLanded;
        }

        private readonly List<Flight> _flights = new List<Flight>();
#if GODOT_WEB
        // 归底代理只引用出发时已显示的纹理，不注册异步卡图回调。
        private readonly Stack<GhostCard> _returnPool = new();

        internal GhostCard RentReturn(CardUI source, Texture2D art, string key)
        {
            if (!_returnPool.TryPop(out var ghost))
            {
                ghost = GhostCard.Create(null, false);
                AddChild(ghost);
            }
            else MoveChild(ghost, -1);
            ghost.BindReturn(art, key);
            ghost.Scale = Vector2.One * source.RestVisualScale;
            ghost.RotationDegrees = source.RotationDegrees;
            return ghost;
        }
#endif

        /// <summary>正在飞的张数（诊断/测试用）。</summary>
        public int ActiveCount => _flights.Count;

        internal bool ContinueAfterLanding(GhostCard ghost, System.Action continuation)
        {
            var flight = _flights.Find(item => item.Card == ghost);
            if (flight == null) return false;
            flight.KeepOnLand = true;
            flight.OnLanded += continuation;
            return true;
        }

        internal GhostCard FindMovingGhost(string stableKey)
            => _flights.Find(item => item.Card is GhostCard ghost && ghost.SourceStableKey == stableKey)
                ?.Card as GhostCard;

        internal Control TakeMovingCard(int stableId)
        {
            int index = _flights.FindIndex(f => GodotObject.IsInstanceValid(f.Card)
                && (f.Card is CardUI card && card.Instance?.StableId == stableId
                    || f.Card is GhostCard ghost && ghost.SourceStableKey == stableId.ToString()));
            if (index < 0) return null;
            var moving = _flights[index].Card;
            _flights.RemoveAt(index);
            return moving;
        }

        // ============================================================
        // 纯函数（可直接 headless 单测）
        // ============================================================

        /// <summary>
        /// 是否值得飞。**朝向变化也算**（"原地被塞回牌库"没有位移，但仍然要播翻面）。
        /// 位移阈值复用 `CardMoveAnim.MinDistance`，避免两套阈值各自漂移。
        /// </summary>
        public static bool ShouldFly(Vector2 from, Vector2 to, bool fromFaceUp, bool toFaceUp)
            => fromFaceUp != toFaceUp || from.DistanceTo(to) >= CardMoveAnim.MinDistance;

        /// <summary>
        /// 【2026-11-07·S1c/S1d】换面在**整个飞行时长**里的相位（0＝起飞那面，1＝落地那面）。
        ///
        /// 🔴 旧实现固定 `t >= 0.5` 换面 ⇒ 一次 0.55s 的飞行里，**前 0.28s 一直画着起飞那一面**。
        /// 对手手牌在本方视角是卡背，"打出 → 堆叠"就成了"背面对着你飞一整段、快到终点才翻过来"——
        /// 用户真机：`翻面过程中几乎牌表现一直都是背面`。信息隔离上这并不必要：这张卡能出现在
        /// 本方窗口，说明服务端已经判定它进入公开区（堆叠），**看到正面是合理的**，早翻不泄露任何东西。
        ///
        /// 🔴 【S1d】窗口按**时间**给，不按比例：`CardFlipAnim.Duration`（0.32s，全游戏翻面的统一手速）。
        /// 按比例（35%）会把 0.55s 的飞行压成 0.19s 的翻面 —— 比别处翻得快一倍，眼睛跟不上：
        /// 用户第二次报的"起飞过程中没有翻面"就是压得太短之后的样子（真正没翻的原因见
        /// `ArenaOl.RevealFaceBeforeFlight`：卡背占位没有卡图，翻过来是一张白卡）。
        /// 下限仍是 `FlipWindow`（35%）——只有"飞行本身就很短"时才退化成按比例。
        ///
        /// 方向：
        ///  · **揭示**（背→正，如对手打出）：放在**起飞段** ⇒ 翻完还剩大半程看得见正面，
        ///    与"这张卡已经公开"的语义一致；
        ///  · **掩饰**（正→背，如洗回牌库）：放在**落地段** ⇒ 全程看得见正面，进牌堆那一刻才合上，
        ///    与"塞回牌堆"的物理感一致。
        ///
        /// 两端都落在 `[0,1]` 且曲线在 0/1 处是中性值（`SquashX/BulgeY/Shade` 两端都为 1），
        /// 所以相位提前饱和不会留下"半压缩"的尾巴。
        /// </summary>
        /// <param name="flightDuration">本次飞行总时长（秒）：换面窗口按它换算成比例。</param>
        public static float FlipPhase(float t, bool toFaceUp, float flightDuration = DefaultDuration)
        {
            t = Mathf.Clamp(t, 0f, 1f);
            float flight = Mathf.Max(0.05f, flightDuration);
            float window = Mathf.Clamp(CardFlipAnim.Duration / flight, FlipWindow, 1f);
            return toFaceUp
                ? Mathf.Min(t / window, 1f)                      // 揭示：起飞段翻完
                : Mathf.Max((t - (1f - window)) / window, 0f);   // 掩饰：落地段才翻
        }

        /// <summary>换面占用的飞行时长**下限比例**（见 <see cref="FlipPhase"/>）：飞行太短时兜底。</summary>
        public const float FlipWindow = 0.35f;

        /// <summary>
        /// 【2026-11-06·S1b】**离场飞行的落地朝向**（唯一判据，别再照抄起点朝向）。
        ///
        /// 只有两种迁移会离场（`CardTransition.LeavesField`）：
        ///  · `StackIn`（打出 / 结算进堆叠）：堆叠是**公开区** —— `SnapshotFilter.ForPlayer` 原样下发
        ///    `Stack = full.Stack`，双方都拿到全部条目 ⇒ 落地必为**正面**。
        ///    对手手牌里的卡在本方视角是卡背，打出来必须翻过来，否则等于"凭空换了一张牌"。
        ///  · `DeckReturn`（洗回 / 放回牌顶 / 归还）：进牌堆即**卡背**。
        ///
        /// 🔴 曾经这里传的是 `fromFace`（起点朝向）⇒ 对手打出被算成"背面 → 背面"，
        /// `Flips=false` 既不换面也不播压扁曲线 —— 对手出牌完全硬切。本方打出恰好"正面 → 正面"，
        /// 所以这个 bug 只在对侧显形，用单视角真机不容易发现。
        /// </summary>
        public static bool LandingFaceUp(TransitionKind kind)
            => kind == TransitionKind.StackIn;

        /// <summary>二次缓出。半程走完 75% 的距离，到落点时速度降到零。</summary>
        public static float Progress(float t)
        {
            float x = Mathf.Clamp(t, 0f, 1f);
            return x * (2f - x);
        }

        // 抬升飞行的坐标约定是未旋转、未缩放时的左上角。Godot 的 GlobalPosition
        // 是变换后的局部原点，横置 90° 时与这个点不同。用父层坐标对齐卡心。
        private void Place(Control card, Vector2 point, bool settle)
        {
            if (!settle) { card.GlobalPosition = point; return; }
            var half = card.Size * 0.5f;
            card.Position = GetGlobalTransform().AffineInverse() * (point + half) - half;
        }

        /// <summary>
        /// 【2026-11-06·S5】给"第 n 张同锚点起飞的卡"分配起跑延迟：
        /// 已用过的起点里，与本张起点相距 &lt; `StaggerRadius` 的有几个，就推迟几个步长。
        /// 起点互不相同时（各区域各飞各的）一律返回 0 —— 不许给正常动画平白加等待。
        /// </summary>
        /// <param name="usedStarts">本批**已经成功起飞**的起点（调用方按顺序累积）。</param>
        public static float StaggerDelay(IReadOnlyList<Vector2> usedStarts, Vector2 from)
        {
            if (usedStarts == null || usedStarts.Count == 0) return 0f;
            int n = 0;
            for (int i = 0; i < usedStarts.Count; i++)
                if (usedStarts[i].DistanceTo(from) < StaggerRadius) n++;
            return n * StaggerStep;
        }

        // ============================================================
        // 生命周期
        // ============================================================

        public override void _Ready()
        {
            MouseFilter = MouseFilterEnum.Ignore;   // 纯表现层：不吃任何输入
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            // 绝对层：飞行卡必须压住牌堆面板（350）与卡本体（300~399），但低于拖拽层与浮层。
            ZAsRelative = false;
            ZIndex = Layers.CardFly;
        }

        public override void _Process(double delta)
        {
            if (_flights.Count == 0) return;
            float dt = (float)delta;

            for (int i = _flights.Count - 1; i >= 0; i--)
            {
                var f = _flights[i];
                if (f.Card == null || !GodotObject.IsInstanceValid(f.Card))
                {
                    WebDiagnostics.Mark("flight.removed");
                    _flights.RemoveAt(i);
                    f.OnLanded?.Invoke();
                    continue;
                }

                f.Age += dt;

                // 【S5】延迟期间整张不可见（否则会在起点叠成一坨），到点才现身并起跑
                if (f.Age < f.Delay)
                {
                    if (f.Card.Visible) f.Card.Visible = false;
                    continue;
                }
                if (!f.Card.Visible)
                {
                    f.Card.Visible = true;
                    Place(f.Card, f.From, f.Settle);
                }

                float t = Mathf.Clamp((f.Age - f.Delay) / Mathf.Max(0.05f, f.Duration), 0f, 1f);

                var target = f.TrackTarget?.Invoke() ?? f.To;
                // 卡心、角度与大小共用同一缓出进度。按已走过的路程划分抬升和下降，
                // 避免在抬升末尾先停止横移、再重新加速。
                float travel = Progress(t);
                float rise = Mathf.Min(1f, travel / LiftPeakDistance);
                float descent = Mathf.Max(0f, (travel - LiftPeakDistance) / (1f - LiftPeakDistance));
                float lift = f.Settle ? 48f * rise * (1f - descent) : CardFlipAnim.Lift(t);
                Place(f.Card, f.From.Lerp(target, travel) - new Vector2(0f, lift), f.Settle);
                if (f.ToRotation.HasValue)
                    f.Card.RotationDegrees = Mathf.Lerp(f.FromRotation, f.ToRotation.Value, travel);

                // 翻面与飞行同帧推进：中点换面（与 `CardUI.StepFlip` 同一套曲线，手感一致）
                // 【2026-11-04·M5】同时按 `ToScale` 收放尺寸：洗回牌库时 140×196 → 100×140，
                // 落地那一刻正好是缩略牌的大小，读作"被塞进牌堆"而不是"到位置后被缩小消失"。
                //
                // 🔴【2026-11-06·S1b 修正】压扁/拉长是**换面**的视觉（宽度=|cosθ| 的旋转投影），
                // 必须受 `f.Flips` 约束。此前无条件套用 ⇒ "打出卡进堆叠"这种朝向压根没变的飞行
                // 也被播了一次"翻面"，双方都看得到（用户真机：可见性没变的一方不该有翻面）。
                // 判定与换面同源（都看 `Flips`），不另立条件，避免两处判断漂移。
                float size = Mathf.Lerp(f.FromScale, f.ToScale, travel);
                if (f.Settle)
                {
                    float lifted = Mathf.Max(f.FromScale,
                        Mathf.Max(Mathf.Min(f.FromScale, 1f), f.ToScale) * PlayLiftScale);
                    size = Mathf.Lerp(Mathf.Lerp(f.FromScale, lifted, rise), f.ToScale, descent);
                }
                float ft = f.Flips ? FlipPhase(t, f.ToFaceUp, f.Duration) : 0f;   // 换面的视觉相位（见 FlipPhase）
                float sx = f.Flips ? CardFlipAnim.SquashX(ft) : 1f;
                float sy = f.Flips ? CardFlipAnim.BulgeY(ft) : 1f;
                f.Card.Scale = new Vector2(sx * size, sy * size);
                if (f.Flips)
                {
                    float shade = CardFlipAnim.Shade(ft);
                    f.Card.Modulate = new Color(shade, shade, shade, 1f);
                    if (!f.FaceApplied && ft >= 0.5f)
                    {
                        ApplyFace(f.Card, f.ToFaceUp);
                        f.FaceApplied = true;
                    }
                }
                if (f.FadeOnSettle)
                {
                    var tint = f.Card.Modulate;
                    tint.A = 1f - descent;
                    f.Card.Modulate = tint;
                }

                if (t >= 1f)
                {
                    // 【P2a】预测卡落地后要留在落点等快照校正（`KeepOnLand`），离场卡照旧自毁。
                    if (!f.KeepOnLand)
                    {
#if GODOT_WEB
                        if (f.Card is GhostCard { ReturnOnly: true } proxy && _returnPool.Count < 12)
                        {
                            proxy.BindReturn(null, null);
                            _returnPool.Push(proxy);
                        }
                        else
#endif
                            f.Card.QueueFree();
                    }
                    WebDiagnostics.Mark("flight.land", $"remaining={_flights.Count - 1}");
                    _flights.RemoveAt(i);
                    f.OnLanded?.Invoke();
                }
            }
        }

        // ============================================================
        // 接管
        // ============================================================

        /// <summary>
        /// 接管一张卡：从 <paramref name="from"/> 飞到 <paramref name="to"/>，落地销毁。
        /// **调用方必须先把该卡从所有 uid 登记表里摘掉**，否则后续重建会二次释放它。
        /// </summary>
        /// <param name="fromFaceUp">起飞时的朝向（取"节点此刻实际画着的面"，不是规则权威值）。</param>
        /// <param name="toFaceUp">落地朝向。进牌库恒为 false（卡背）。</param>
        /// <param name="toScale">落地尺寸系数（1 ＝ 原尺寸）。洗回牌库传牌堆缩略比例，见 `CardZoneScaleAnim.DeckThumbScale`。</param>
        /// <param name="delay">起跑前等待（秒），用于同锚点多张错峰，见 `StaggerDelay`。延迟期间卡不可见。</param>
        public bool Adopt(Control card, Vector2 from, Vector2 to,
                          bool fromFaceUp, bool toFaceUp, float duration = DefaultDuration,
                          float toScale = 1f, float delay = 0f, bool keepOnLand = false,
                          System.Action onLanded = null, bool settle = false,
                          System.Func<Vector2> trackTarget = null, float? toRotation = null, bool fadeOnSettle = false)
        {
            if (card == null || !GodotObject.IsInstanceValid(card) || !card.IsInsideTree()) return false;
            if (!settle && !ShouldFly(from, to, fromFaceUp, toFaceUp)) return false;

            Node parent = card.GetParent();
            if (parent == null) return false;
            // 离场投影已脱离战场索引，后续离栈刷新不会再触达它。保留落地后仍在场的卡。
            if (!keepOnLand)
            {
                switch (card)
                {
                    case CardUI field: field.SetActivatableHighlight(false); field.SetCue(default); field.SetStackMark(default); break;
                    case CouncilCardUI council: council.SetCue(default); council.SetStackMark(default); break;
                    case AreaCardUI area: area.SetCue(default); area.SetStackMark(default); break;
                }
            }
            // 【P2a】允许已经挂在本层的卡（`AdoptFresh` 的预测卡先 AddChild 才有 GlobalPosition 可比）：
            // 只有父节点不是本层时才搬家，避免"自己从自己身上 RemoveChild"。
            if (parent != this)
            {
                parent.RemoveChild(card);
                AddChild(card);
            }

            card.ZAsRelative = true;
            card.ZIndex = 0;
            card.MouseFilter = MouseFilterEnum.Ignore;
            if (settle) card.PivotOffset = card.Size * 0.5f;
            Place(card, from, settle);
            if (card is GhostCard ghost) ghost.StopAnticipation();

            // 冻结自身的平滑归位，位置改由本层独占写入（否则 `CardUI._Process` 每帧会把卡拉回 TargetPosition）
            if (card is CardUI cui)
            {
                cui.FreezeSmoothMove = true;
                cui.CanDrag = false;
            }

            WebDiagnostics.Mark("flight.start", $"active={_flights.Count + 1} settle={settle} fade={fadeOnSettle}");
            _flights.Add(new Flight
            {
                Card = card,
                From = from,
                To = to,
                Duration = Mathf.Max(0.05f, duration),
                Age = 0f,
                Delay = Mathf.Max(0f, delay),
                Flips = fromFaceUp != toFaceUp,
                ToFaceUp = toFaceUp,
                FaceApplied = false,
                ToScale = Mathf.Clamp(toScale <= 0f ? 1f : toScale, CardZoneScaleAnim.MinRatio, CardZoneScaleAnim.MaxRatio),
                FromScale = Mathf.Clamp(
                    card is CardUI fromUi ? fromUi.RestVisualScale
                    : (card.Scale.X > 0.01f ? card.Scale.X : 1f),
                    CardZoneScaleAnim.MinRatio, CardZoneScaleAnim.MaxRatio),

                KeepOnLand = keepOnLand,
                OnLanded = onLanded,
                Settle = settle,
                FadeOnSettle = fadeOnSettle,
                TrackTarget = trackTarget,
                FromRotation = card.RotationDegrees,
                ToRotation = toRotation,
            });
            // 有延迟就先藏起来（`_Process` 到点再显示），避免"在起点排队"被看成三张叠在一起
            if (delay > 0f) card.Visible = false;
            return true;
        }

        /// <summary>立刻释放所有在飞的卡（换场/退出时用；正常流程由各自落地自毁）。</summary>
        public void Clear()
        {
            foreach (var f in _flights)
                if (f.Card != null && GodotObject.IsInstanceValid(f.Card)) f.Card.QueueFree();
            _flights.Clear();
        }

        private static void ApplyFace(Control card, bool faceUp)
        {
            if (card is CardUI c) c.SetFace(faceUp);
            else if (card is CouncilCardUI cc) cc.SetFace(faceUp);
            else if (card is AreaCardUI a) a.SetFace(faceUp);
            else if (card is GhostCard g) g.SetFace(faceUp);   // 【P2a】预测卡
        }

        /// <summary>
        /// 【2026-11-07·P2a】接管一个**新建的**预测卡（`GhostCard`，尚未入树）：
        /// 先挂进本层拿 GlobalPosition，再走同一套飞行；**落地保留**节点（等快照校正）。
        /// </summary>
        public bool AdoptFresh(Control card, Vector2 from, Vector2 to,
                               bool fromFaceUp, bool toFaceUp, float duration = DefaultDuration,
                               float delay = 0f)
        {
            if (card == null || !GodotObject.IsInstanceValid(card)) return false;
            if (card.GetParent() == null) AddChild(card);
            return Adopt(card, from, to, fromFaceUp, toFaceUp, duration, 1f, delay, keepOnLand: true);
        }
    }
}
