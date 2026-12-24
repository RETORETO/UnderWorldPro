using System.Collections.Generic;
using System.Linq;
using Godot;
using Script.Enums;
using Script.Data.Effects;
using Script.Game.Entities;

namespace Script.UI
{
    public partial class CardUI : Control
    {
        // ---------- 导出的子节点引用 ----------
        [Export] private Label _costLabel;
        [Export] private Label _nameLabel;
        [Export] private TextureRect _cardImage;      // 保留但实际使用 _frontface
        [Export] private Label _investigationLabel;
        [Export] private Label _subCategoriesLabel;   // 子类型显示（如"子类型：鸟/魔宠"，含运行时授予）
        [Export] private Label _magicDomainsLabel;     // 魔法领域显示（如"领域：心灵"，JC060 光环运行时授予"心"）
        [Export] private Label _instanceIdLabel;       // 实例ID显示（inst_xx）
        [Export] private Label _categoryLabel;         // 类别显示（角色/事务/附属/任务/地区/指示物，复合类别用"/"连接）
        [Export] private Label _combatLabel;
        [Export] private Label _powerLabel;
        [Export] private Label _defenseLabel;
        [Export] private Panel _selectionHighlight;

        [Export] private TextureRect _frontface;      // 正面卡图
        [Export] private TextureRect _backface;       // 背面卡图
        [Export] private Label _damageAllocationLabel;   // 战斗对抗分配的伤害数字（默认隐藏）

        // ---------- 信号 ----------
        [Signal] public delegate void CardDragStartedEventHandler(CardUI cardUI);
        [Signal] public delegate void CardDragEndedEventHandler(CardUI cardUI, Vector2 releasePoint);
        [Signal] public delegate void CardClickedEventHandler(CardUI cardUI);
        [Signal] public delegate void CovertRevealRequestedEventHandler(CardUI cardUI);
        [Signal] public delegate void TappedChangedEventHandler(CardUI cardUI, bool tapped);
        // 附属卡双击激活信号：与秘社双击一致，单击不再弹出激活窗口（JC012 交互修正）。
        [Signal] public delegate void AttachmentDoubleClickedEventHandler(CardUI cardUI);
        // 【2026-10 用户口径·JC085】墓地中的"墓地行动"卡（`PlayerCardData.PlayableFromGraveyard`）
        // 双击请求"从墓地正面打出"：由 Arena/ArenaOl 弹**选择地区**窗（墓地牌没有拖拽通道）。
        [Signal] public delegate void GraveyardPlayRequestedEventHandler(CardUI cardUI);

        // ---------- 内部状态 ----------
        private CardInstance _instance;
        private string _pendingArtPath;
        private string _appliedArtPath;
        private bool _appliedPrintedFace;
        private System.Action<Texture2D> _artCallback;
        public CardInstance Instance => _instance;
        public bool IsSelected { get; private set; }

        // ---------- 拖拽状态 ----------
        private bool _isDragging;
        private Vector2 _dragOffset;
        private Vector2 _initialGlobalPosition;   // 拖拽开始时的全局位置（用于 CancelDrag 归位）

        // 是否允许拖拽：仅手牌区卡为 true，卡组卡默认 false
        public bool CanDrag { get; set; } = false;

        // 是否可发动角色激活能力：场上己方卡在玩家拥有优先权、费用足够、有合法目标时为 true（D9 激活框架）
        public bool CanActivate { get; set; } = false;

        /// <summary>
        /// 【JZ-F03·2026-11-24】"这张墓地卡此刻能否作为**从墓地正面打出**的来源"的判据提供者。
        ///
        /// 为什么必须是注入的委托而不是一个 bool：来源资格有两种——印刷 `PlayableFromGraveyard`
        /// （JC085 类，卡数据里就有）与**效果授予**的 `PlayPermissionZone`（JZ052 大维齐尔迈哈穆德 /
        /// CQ014 盖罗涅类，只在服务端 `EffectEngine` 的许可表里）。客户端拿不到后者，
        /// 只能读服务端逐座位算好的投影（`GameViewSnap.GraveyardPlayUids`）⇒ 由 `ArenaOl` 注入
        /// `IsGraveyardPlaySource`，**事件发生时求值**（投影随快照刷新，不能在建 UI 时固化）。
        /// 未注入（旧调用方 / 单机本地）时退回印刷标志。
        /// </summary>
        public System.Func<CardInstance, bool> GraveyardPlayAuthorizer;

        // ---------- 平滑移动 ----------
        private Vector2 _targetPosition;
        public Vector2 TargetPosition
        {
            get => _targetPosition;
            set
            {
                if (_targetPosition != value) WakeMotion();
                _targetPosition = value;
            }
        }

        /// <summary>
        /// 【2026-11-08·7-1b】**排版静止位**（相对父容器的 local，`CardLayoutHelper.PlaceCardInContainer` 是唯一写入口）。
        ///
        /// 为什么必须单独记一份：`_targetPosition` 是"卡应该停在哪"，而 `GlobalPosition` 是"卡现在在哪"。
        /// 换区飞行期间二者**必然不同**（前者是终点、后者在半路）。快照重建收尾的 `SyncSmoothTargets`
        /// 原先拿 `GlobalPosition` 当目标 ⇒ 一份"这张卡数据没变（分区跳过重放）"的快照正好落在飞行途中时，
        /// 会把**半路位置**固化成终点 ⇒ 卡永久停在容器外（用户报的"资产区/地区内的卡坐标偏移，
        /// 切视角后正常"）。有了本字段，`SyncSmoothTargets` 只需按"父容器当前变换 × 静止位"重算，
        /// 容器移动时目标跟着动、卡在飞时**完全不打扰**。
        ///
        /// 🔴 **存的是「视觉中心」，不是 `Position`**（2026-11-10 修正，用户第 N 次报"横置卡偏左"）：
        /// 旋转绕 `PivotOffset` 进行，视觉中心 ＝ `Position + PivotOffset` 是**唯一与旋转角无关**的点；
        /// 而 `Position`（未旋转左上角）与 `GlobalPosition`（transform origin）之间差着 `pivot − R·pivot` 一项
        /// （140×196 卡横置时 = (168,28)，倒置 180° = (140,0)）。
        /// 之前这里存 `Position`、重算时直接 `父变换 × Position` ⇒ 该项被漏掉 ⇒ 目标是**恒定偏左偏上**的，
        /// `CardUI._Process` 每帧把卡 Lerp 过去 ⇒ 横置卡稳定偏移、竖置卡完全正常（0° 时该项为 0）。
        /// 现在统一由 `CardLayoutHelper.RestGlobalOrigin` 换算，禁止任何地方再手写这个补偿量。
        ///
        /// `null` ＝ 未走过排版（如附属/封印的自锁写法），此时才回落到旧口径。
        /// </summary>
        public Vector2? RestCenterLocal { get; set; }

        /// <summary>
        /// 写 <see cref="RestCenterLocal"/> 时的**排版目标角**（度，横置 90 / 倒置 180 合成）。
        /// 重算 origin 必须用它而不是 `RotationDegrees`：后者在横置过渡动画中是中间值，
        /// 拿中间角重算会得到"动画途中才成立"的目标位。
        /// </summary>
        public float RestRotationDeg { get; set; } = float.NaN;

        /// <summary>排版目标角（无排版历史时退化为当前角）。供 `CardLayoutHelper.RestGlobalOrigin` 使用。</summary>
        public float TargetRotationDeg => float.IsNaN(_rotApplied) ? RotationDegrees : _rotApplied;

        /// <summary>写 `RestCenterLocal` 时的父容器。父节点一旦换了（被飞行层接管 / 折叠成宿主角标），
        /// 这个 local 位就不再属于当前父节点 ⇒ `SyncSmoothTargets` 必须停手，交给接管方。</summary>
        public Control RestOwner { get; set; }
        /// <summary>
        /// 归位插值速度（60fps 基准的每帧系数，实际用 `CardMoveAnim.StepFactor` 换算成帧率无关步长）。
        /// 【2026-10-22·用户口径】0.15 → **0.11**：换区平滑移动"偏快"，放慢约 27%（到位 ≈ 1.1s）。
        /// 该值同时影响拖拽松手回弹与悬停偏移归位，改之前先想清楚是三处一起变。
        /// </summary>
        [Export] public float ReturnSpeed = 0.11f;

        // ---------- 换区平滑移动（`CardMoveAnim` 的挂载点） ----------
        /// <summary>是否抓到了"换区前的屏幕位置"（Capture 写入，排版收尾 Apply 消费）。</summary>
        public bool HasMoveFrom { get; private set; }
        public Vector2 MoveFrom { get; private set; }
        /// <summary>动画抬层前的原层级（Apply 记、Settle/Cancel 还原）。</summary>
        public int MoveSavedZ { get; set; }
        private bool _moveZApplied;
        public bool MoveZApplied
        {
            get => _moveZApplied;
            set
            {
                if (value) WakeMotion();
                _moveZApplied = value;
            }
        }
        private float MoveSpeed => MoveZApplied ? ReturnSpeed * CardMoveAnim.ZoneTravelSpeedFactor : ReturnSpeed;

        /// <summary>
        /// 【2026-11-06·S5】错峰起跑等待时间（秒）。`CardMoveAnim.ApplyAt` 写入：
        /// 同批多张卡从**同一个锚点**出发时（一次抽/弃/洗回多张），全部从同一像素起跑会叠成一张，
        /// 读作"只飞了一张"。延迟期间位置保持在起点不动，到点才出发 —— 观感是"一张张抽出来"。
        /// </summary>
        public float MoveDelay;

        public void SetMoveFrom(Vector2 p) { MoveFrom = p; HasMoveFrom = true; }
        public void ClearMoveFrom() { HasMoveFrom = false; }

        // ---------- 【2026-11-06·S1】横置/重置的旋转过渡（`CardLayoutHelper` 的挂载点） ----------
        //
        // 为什么不能把排版里的 `RotationDegrees = isTapped ? 90f : 0f` 直接改成插值：
        // `SetSmoothTarget` 读的是**旋转完成后**的实时 `GlobalPosition` —— 旋转绕 `PivotOffset`，
        // 90° 时 origin 比 0° 多出 `pivot − R·pivot` 一项（卡片 140×196 ⇒ (168,−168)）。
        // 先转一半再取位，目标位就错了，表现正是注释里那个"反复修不掉的横置卡整体偏移"。
        // 所以排版必须分三步：① 写目标角 → ② 取目标位 → ③ 退回起点角交给 `_Process` 插值。
        private float _rotApplied = float.NaN;   // 上一次排版写入的角度（NaN ＝ 还没排过版）
        private float _rotFromDeg;
        private float _rotToDeg;
        private bool _rotPending;                // 已写目标角，等 `SetSmoothTarget` 之后回退起点
        private bool _rotActive;                 // 正在插值
        private Vector2 _rotCenterGoal;          // 目标姿态下的**视觉中心**（全局）

        /// <summary>是否正在播横置/重置旋转（诊断与测试用）。</summary>
        public bool IsRotatingTapped => _rotActive;

        /// <summary>
        /// 排版第一步：把横置角写成目标值，并判断这次该不该过渡。
        /// **必须排在 `PivotOffset` 之后、`SetSmoothTarget` 之前**（后者依赖目标姿态的 `GlobalPosition`）。
        /// 返回 true 时调用方还必须在 `SetSmoothTarget` 之后调 `BeginTappedRotation()`。
        /// </summary>
        public bool PrepareTappedRotation(bool tapped)
        {
            // 【转变·2026-11-26 用户口径】**倒置不再旋转卡体**：卡上除卡图以外的元素
            // （附属区/封印区的悬浮按钮、标志、调查/战斗/势力数值）必须保持正立，
            // 所以 180° 挪到了卡图节点自己身上（见 `ApplyArtInvertedPose`）。
            // 本方法只剩横置 90°——排版/枢轴那一整套公式因此**逐字不变**（倒置不再产生
            // `pivot − R·pivot` 项，`RestCenterLocal` 的视觉中心即卡中心）。
            float target = tapped ? 90f : 0f;
            float prev = _rotApplied;
            bool firstTime = float.IsNaN(prev);
            bool changed = !firstTime && !Mathf.IsEqualApprox(prev, target);

            _rotApplied = target;
            RotationDegrees = target;   // 目标姿态：供 SetSmoothTarget 取正确的 GlobalPosition

            if (firstTime || !changed || !CanRotateAnimate())
            {
                _rotPending = false;
                _rotActive = false;
                return false;
            }

            _rotFromDeg = prev;
            _rotToDeg = target;
            _rotPending = true;
            return true;
        }

        /// <summary>排版第三步：记下目标姿态的视觉中心（与角度无关的量），再把角度退回起点。</summary>
        public void BeginTappedRotation()
        {
            if (!_rotPending) return;
            _rotPending = false;
            // 用 `TargetPosition`（排版刚写好的目标 origin）而不是 `GlobalPosition`：
            // 两者此刻相等，但本方法会被"排版后"和"回跳起点后"两个时机共用，用目标位才不依赖调用时机。
            _rotCenterGoal = TargetPosition + PivotOffset.Rotated(Mathf.DegToRad(_rotToDeg));
            RotationDegrees = _rotFromDeg;
            WakeMotion();
            _rotActive = true;
        }

        /// <summary>
        /// 【2026-11-06·S1】跨重建接续：从上一份快照采到的实际角度（`CardPose.RotationDeg`）转过去。
        ///
        /// 联机侧横置变化必然伴随一次全量重建 ⇒ 新节点没有排版历史，光靠 `PrepareTappedRotation`
        /// 会把"首次排版"判成瞬置。这条通道把旧节点的角度带过来，才让过渡在真机上真的播得出来。
        /// 必须排在 `CardMoveAnim.ApplyAll` 里的 `ApplyAt` **之后**（`TargetPosition` 已在排版阶段写好）。
        /// </summary>
        public void BeginTappedRotationFrom(float fromDeg)
        {
            float target = float.IsNaN(_rotApplied) ? RotationDegrees : _rotApplied;
            if (float.IsNaN(fromDeg)) return;
            if (Mathf.IsEqualApprox(fromDeg, target)) return;   // 角度本来就没变，不必凭空转一次
            if (!CanRotateAnimate()) return;

            _rotFromDeg = fromDeg;
            _rotToDeg = target;
            _rotCenterGoal = TargetPosition + PivotOffset.Rotated(Mathf.DegToRad(_rotToDeg));
            RotationDegrees = _rotFromDeg;
            WakeMotion();
            _rotActive = true;
        }

        /// <summary>
        /// 瞬置旋转（牌库 / 墓地 / 堆叠 / 角标 / 拖拽 / 冻结 = 不该播过渡的地方）。
        /// 必须走这里而不是裸写 `RotationDegrees`，否则残留的 `_rotActive` 会把角度又拉走。
        /// </summary>
        public void SnapRotation(float degrees = 0f)
        {
            _rotPending = false;
            _rotActive = false;
            // 同时忘掉排版历史：这些位置（牌库/墓地/堆叠/角标）里的卡下一次露面时是"新出现"，
            // 应该直接是目标姿态，而不是补一段从旧角度转过来的过渡。
            _rotApplied = float.NaN;
            RotationDegrees = degrees;
        }

        /// <summary>不该播过渡的环境：不可见、拖拽/冻结，以及"位置由容器硬锁"的牌堆与堆叠面板。</summary>
        private bool CanRotateAnimate()
        {
            if (_isDragging || _freezeSmooth) return false;
            if (!IsInsideTree() || !IsVisibleInTree()) return false;
            for (Node n = GetParent(); n != null; n = n.GetParent())
                if (n is StackEntryUI || n is DeckZone || n is GraveyardZone || n is WorldDeckZone) return false;
            return true;
        }

        private void StepTappedRotation(float delta)
        {
            if (!_rotActive) return;
            float a = Mathf.Lerp(RotationDegrees, _rotToDeg, CardMoveAnim.StepFactor(ReturnSpeed, delta));
            if (Mathf.Abs(a - _rotToDeg) < 0.5f) { a = _rotToDeg; _rotActive = false; }
            RotationDegrees = a;
        }

        /// <summary>立刻落到目标角（拖拽/冻结/被打断时用），不让卡永久停在中间角度。</summary>
        private void FinishTappedRotation()
        {
            if (!_rotActive && !_rotPending) return;
            _rotPending = false;
            _rotActive = false;
            _rotApplied = _rotToDeg;
            RotationDegrees = _rotToDeg;
        }

        // ---------- 【2026-11-03·M0】翻面动画（`CardFlipAnim` 的挂载点） ----------
        private bool _flipping;
        private float _flipT;          // 0→1 的进度
        private bool _flipToFaceUp;    // 中点之后要切的**权威**面
        private bool _flipFaceApplied; // 中点是否已切过面（保证只切一次）
        /// <summary>完成当前段后还需播放的翻面段数。</summary>
        private int _flipExtraLegs;

        internal readonly record struct FlipPlayback(float Progress, bool ToFaceUp, bool FaceApplied, int ExtraLegs);

        internal FlipPlayback? CaptureFlipPlayback()
            => _flipping ? new FlipPlayback(_flipT, _flipToFaceUp, _flipFaceApplied, _flipExtraLegs) : null;

        internal void RestoreFlipPlayback(FlipPlayback playback)
        {
            // 新节点已经按最新投影设置权威面。若这一份同时换面，将该段接在原有播放之后。
            bool queuedFaceUp = playback.ToFaceUp ^ (playback.ExtraLegs % 2 != 0);
            WakeMotion();
            _flipping = true;
            _flipT = playback.Progress;
            _flipToFaceUp = playback.ToFaceUp;
            _flipFaceApplied = playback.FaceApplied;
            _flipExtraLegs = playback.ExtraLegs + (queuedFaceUp == IsFaceUp ? 0 : 1);
            ApplyFaceVisual(_flipFaceApplied ? _flipToFaceUp : !_flipToFaceUp);
            ApplyFlipPose(_flipT);
        }

        /// <summary>是否正在播翻面（悬浮 UI 据此让位，见 `BeginFlip`）。</summary>
        public bool IsFlipping => _flipping;

        /// <summary>
        /// 开始翻面。只由 `CardMoveAnim.ApplyAll` 调用（它是"该不该翻"的唯一判定方）。
        ///
        /// 三件事必须一起做，缺一个都会露馅：
        ///  ① **先把画面拨回旧面**（`ApplyFaceVisual(fromFaceUp)`）—— 新节点是按新快照的面建的，
        ///     不改就会"第一帧已经是结果"，翻面根本看不见；
        ///  ② `_hoverTarget = 0` + `CardPreviewBus.EndHover` —— 悬浮每帧写 `Scale`，会直接抹平压缩曲线
        ///     （这是**技术冲突**，不只是观感）；
        ///  ③ `IsFaceUp` **不动** —— 它保持权威值，见 `ApplyFaceVisual` 的注释。
        /// </summary>
        public void BeginFlip(bool fromFaceUp, bool toFaceUp)
        {
            if (fromFaceUp == toFaceUp) return;
            if (_flipping)
            {
                _flipExtraLegs++;
                return;
            }
            StartFlipLeg(fromFaceUp, toFaceUp, extraLegs: 0);
        }

        /// <summary>
        /// 【闪烁·2026-11-22】**闪烁动画：翻面再翻面**（正面 → 背面 → 正面，一次播完）。
        ///
        /// 用户口径：「闪烁缺少 UI 动画表现，动画上需要被闪烁的卡翻面再翻面（现身和潜伏都已经有动画表现），
        /// **不能因为卡前后状态是一致的自动省略中间态动画**」。
        ///
        /// 为什么必须单开入口而不是复用 `BeginFlip`：`Flicker` 是一次结算内"潜伏 → 立刻现身"，
        /// 结算结束时卡**还是正面** ⇒ `BeginFlip(正面, 正面)` 会被开头那句 `fromFaceUp == toFaceUp`
        /// 直接拒掉（那句本身是对的：普通换面动画绝不该在"没换面"时闪一下）。
        /// 闪烁是唯一的例外——它**确实翻了两次**，只是净效果为零，所以由这条显式通道播两段。
        ///
        /// 帧驱动与普通翻面完全共用：`StepFlip` 在每段末检查 `_flipExtraLegs`，
        /// 有余额就把 `_flipT` 归零、朝向取反继续翻 ⇒ 不需要第二条时间线，也不会与 `_Process` 抢 `Scale`。
        /// 播放中收到下一次闪烁时把它的两段接到同一时间线末尾。
        /// </summary>
        public void BeginFlicker(bool faceUpNow)
        {
            if (_flipping)
            {
                _flipExtraLegs += 2;
                return;
            }
            // 第一段：当前面 → 反面；第二段由 `_flipExtraLegs` 自动接上（反面 → 当前面）。
            StartFlipLeg(faceUpNow, !faceUpNow, extraLegs: 1);
            GD.Print($"[CardUI] 闪烁动画：{Instance?.PlayerTemplate?.CardName ?? Instance?.UID} 翻面再翻面（当前面={faceUpNow}）");
        }

        /// <summary>翻面动画的公共起点（单段 / 闪烁多段共用）：只负责摆好状态，推进交给 `StepFlip`。</summary>
        private void StartFlipLeg(bool fromFaceUp, bool toFaceUp, int extraLegs)
        {
            WakeMotion();
            _flipping = true;
            _flipT = 0f;
            _flipToFaceUp = toFaceUp;
            _flipFaceApplied = false;
            _flipExtraLegs = extraLegs;

            ApplyFaceVisual(fromFaceUp);   // 前半段显示旧面
            _hoverGlow = false;
            RefreshGlow();
            _hoverTarget = 0;              // 悬浮回落（逐帧 MoveToward，不硬切）
            CardPreviewBus.EndHover(this); // 浮层上挂的是翻面前的卡面，必须关掉
        }

        /// <summary>每帧推进；**必须排在 `UpdateHoverVisual` 之后**（两者都写 `Scale`，翻面要赢）。</summary>
        private void StepFlip(float delta)
        {
            if (!_flipping) return;

            _flipT += delta / CardFlipAnim.Duration;

            if (!_flipFaceApplied && _flipT >= 0.5f)
            {
                ApplyFaceVisual(_flipToFaceUp);   // 侧棱最窄的那一刻换面
                _flipFaceApplied = true;
            }

            if (_flipT >= 1f)
            {
                // 【闪烁·2026-11-22】还有余额 ⇒ 立刻接下一段（朝向取反、进度归零），
                // 中间**不**走 `EndFlipState`：那会把 `Scale`/`Modulate` 复位一帧，两段之间闪一下白。
                if (_flipExtraLegs > 0)
                {
                    _flipExtraLegs--;
                    bool from = _flipToFaceUp;
                    _flipT = 0f;
                    _flipFaceApplied = false;
                    _flipToFaceUp = !from;
                    ApplyFaceVisual(from);      // 新一段的前半段＝上一段的结果面
                    ApplyFlipPose(0f);          // 曲线归位（等价于 t=0：满宽、满光）
                    return;
                }
                EndFlipState();
                return;
            }

            ApplyFlipPose(_flipT);
        }

        /// <summary>
        /// 把 `t` 落成视觉：宽度 / 亮度 / 高度三个信号同时写。
        ///
        /// 【2026-11-04·用户反馈"翻面不明显"】原先只写 `Scale.X`，观感是"卡片被压扁"而非"转过去"。
        /// 现在补两个信号：
        ///  · `Modulate` 压暗 —— 提供"正面转开、受光减少"的物理直觉；**同时把压缩到 2.8px 时
        ///    挤成一坨竖线的文字/角标一起压暗**，让那几帧读作"侧棱"而不是"脏线"；
        ///  · `Scale.Y` 微膨胀 —— 透视补偿（近大远小），转起来看着略高一点。
        /// 上浮不在这里写位置（会被 `_Process` 的插值覆盖），走 `FlipOffset()` 并入目标位。
        ///
        /// 翻面只调整亮度，卡牌选中及发动信息由 CardGlow 维护。
        /// </summary>
        private void ApplyFlipPose(float t)
        {
            // 收缩曲线先落到字段，再由 `ApplyVisualScale()` 与区域尺寸系数相乘后一次写入 `Scale`
            // （两者同时进行时——例如抽牌"边飞边翻边变大"——必须相乘，谁覆盖谁都会丢一个信号）。
            _flipSX = CardFlipAnim.SquashX(t);
            _flipSY = CardFlipAnim.BulgeY(t);
            ApplyVisualScale();

            float shade = CardFlipAnim.Shade(t);
            var b = Colors.White;
            Modulate = new Color(b.R * shade, b.G * shade, b.B * shade, b.A);
        }

        /// <summary>翻面收尾（正常结束 / 中断共用）：落到权威面，三个视觉属性全部复位。</summary>
        private void EndFlipState()
        {
            _flipping = false;
            _flipFaceApplied = true;
            _flipExtraLegs = 0;          // 【闪烁】被打断/正常收尾都清掉余额，免得多翻一段
            _flipSX = 1f;
            _flipSY = 1f;
            ApplyFaceVisual(IsFaceUp);   // 与权威值对齐（防中途又被 SetFace 改过）
            ApplyVisualScale();          // 只复位翻面那一份，区域尺寸系数可能仍在推进
            // 边光由子节点独立维护，翻面结束只恢复卡图亮度。
            Modulate = Colors.White;
        }

        /// <summary>翻面上浮偏移（并入 `_Process` 的目标位，不走 `GlobalPosition` 直写，避免被插值覆盖）。</summary>
        private Vector2 FlipOffset()
            => _flipping ? new Vector2(0f, -CardFlipAnim.Lift(_flipT)) : Vector2.Zero;

        // ---------- 【2026-11-04·M5】换区尺寸过渡（`CardZoneScaleAnim` 的挂载点） ----------
        // 站位：`Scale` 这一个属性现在被三方共用（悬停放大 / 翻面压缩 / 区域尺寸），
        // 因此**唯一写入出口**是 `ApplyVisualScale()`，其余函数只更新各自的字段。
        // 谁都不许再直接 `Scale = ...`（新增视觉缩放请加字段 + 在 ApplyVisualScale 里相乘）。
        private float _zoneScale = 1f;          // 当前尺寸系数（静止时＝`_restScale`）
        private bool _zoneScaling;              // 是否正在推进
        private float _flipSX = 1f, _flipSY = 1f;   // 翻面压缩曲线（由 ApplyFlipPose 写）

        // ---------- 【2026-11-20·用户口径】本区域的**静止缩放** ----------
        // 资产区的卡要与牌库/墓地同尺寸（100×140），但逻辑尺寸仍是 140×196（文字排版/命中/旋转不动），
        // 只把"静止时的视觉缩放"记成 0.714。三者分工：
        //   `_restScale` ＝本区域的目标尺寸；`_zoneScale` ＝当前推进值（换区过渡用）；`Scale` 只由
        //   `ApplyVisualScale()` 写。换区过渡、悬停放大、翻面压缩、折叠全部在那一处相乘。
        private float _restScale = 1f;

        /// <summary>本区域的静止缩放（1＝战场标准尺寸；资产区＝0.714）。排版与动画账本都读它。</summary>
        public float RestVisualScale => _restScale;

        /// <summary>
        /// 设置本区域的静止缩放（由创建方在**排版之前**调用，如 `ArenaOl.RebuildAssetsInto`）。
        /// 正在播换区过渡时只改目标（让 `StepZoneScale` 收敛到新值），静止时立刻落到新值。
        /// </summary>
        public void SetRestVisualScale(float s)
        {
            float k = CardZoneScaleAnim.RatioOf(s);
            if (Mathf.Abs(k - _restScale) < 1e-4f) return;
            _restScale = k;
            if (!_zoneScaling) _zoneScale = k;
            ApplyVisualScale();
        }

        /// <summary>把视觉缩放收回到本区域的静止值（排版复位用；替代外部的 `Scale = One`）。</summary>
        public void ResetVisualScale()
        {
            // 只收尺寸过渡那一份：悬停/翻面若正在进行，各自字段保持不变（否则重排一次会把放大效果抹掉）
            _zoneScaling = false;
            _zoneScale = _restScale;
            ApplyVisualScale();
        }

        /// <summary>是否正在做区域尺寸过渡（诊断/测试用）。</summary>
        public bool IsZoneScaling => _zoneScaling;

        /// <summary>当前尺寸系数（1 ＝ 已到位；诊断/测试用）。</summary>
        public float ZoneScale => _zoneScale;

        // ---------- 【2026-11-06·B3】折叠进宿主角标时的缩小系数 ----------
        // 站位归 `ApplyVisualScale()`：`Scale` 只有那一个写入出口，`ArenaOl.TickUiFades`
        // 直接写 `Scale` 对 `CardUI` 是**无效**的（每帧被覆写），所以折叠过渡必须走这个字段。
        private float _collapseScale = 1f;

        /// <summary>折叠过渡中的缩放系数（1＝正常尺寸，0.55＝贴到宿主身上）。只由淡出推进器调用。</summary>
        public void SetCollapseScale(float s)
        {
            _collapseScale = Mathf.Clamp(s, 0.1f, 1f);
            ApplyVisualScale();      // 立刻生效：headless 下 `_Process` 未必跑，等下一帧会漏掉整段过渡
        }

        /// <summary>折叠结束后复位（否则下次展开会带着 0.55 的残影）。</summary>
        public void ResetCollapseScale()
        {
            _collapseScale = 1f;
            ApplyVisualScale();
        }

        /// <summary>当前折叠系数（诊断/测试用）。</summary>
        public float CollapseScale => _collapseScale;

        /// <summary>
        /// 从 <paramref name="fromScale"/> 开始放大/缩小到 1（1 ＝ 本区域标准尺寸）。
        /// 只由 `CardMoveAnim.ApplyAll` 调用（它是"该不该播"的唯一判定方）。
        ///
        /// 为什么起点用**系数**而不是尺寸：牌库缩略牌 100×140 与战场卡 140×196 同比（5:7），
        /// 一个标量即可；缩放在卡心 `PivotOffset` 上做 ⇒ 视觉中心不跳。
        /// </summary>
        public void BeginZoneScale(float fromScale)
        {
            float k = CardZoneScaleAnim.RatioOf(fromScale);
            if (!CardZoneScaleAnim.ShouldScale(k, _restScale)) { CancelZoneScale(); return; }

            WakeMotion();
            _zoneScaling = true;
            _zoneScale = k;
            ApplyVisualScale();     // 立刻生效：否则第一帧还是目标尺寸，读作"先变大再缩回去"
        }

        /// <summary>中断/收尾：直接落回**本区域静止尺寸**（拖拽、冻结、被窗口接管时用）。</summary>
        public void CancelZoneScale()
        {
            if (!_zoneScaling && Mathf.Abs(_zoneScale - _restScale) < 1e-4f) return;
            _zoneScaling = false;
            _zoneScale = _restScale;
            ApplyVisualScale();
        }

        /// <summary>每帧推进（排在翻面之后；真正写 `Scale` 的是 `ApplyVisualScale`）。</summary>
        private void StepZoneScale(float delta)
        {
            if (!_zoneScaling) return;
            _zoneScale = CardZoneScaleAnim.Step(_zoneScale, delta, MoveSpeed, _restScale);
            if (CardZoneScaleAnim.Arrived(_zoneScale, _restScale))
            {
                _zoneScale = _restScale;
                _zoneScaling = false;
            }
        }

        /// <summary>
        /// `Scale` 的**唯一写入出口**：三方相乘。
        ///  · 翻面 → (SquashX, BulgeY)（拿的是 `ApplyFlipPose` 算好的字段，保证极值同帧）
        ///  · 悬停 → (s, s)（底边固定，偏移由 `HoverOffset()` 单独给）
        ///  · 区域 → (k, k)
        /// 值没变就不写，避免 140 张卡每帧都碰渲染属性。
        /// </summary>
        private void ApplyVisualScale()
        {
            Vector2 want;
            if (_flipping)
                want = new Vector2(_flipSX * _zoneScale, _flipSY * _zoneScale);
            else if (_hoverT > 0.001f)
            {
                float s = 1f + (_hoverStyle.ScaleMax - 1f) * _hoverT;
                want = new Vector2(s * _zoneScale, s * _zoneScale);
            }
            else
                want = new Vector2(_zoneScale, _zoneScale);

            // 【2026-11-06·B3】折叠系数是"要沉进宿主"的信号，必须压过悬停/翻面（它在收尾，
            // 而且折叠期间 `MouseFilter=Ignore` 不会有悬停）。
            if (_collapseScale < 0.999f) want *= _collapseScale;

            if (!Scale.IsEqualApprox(want)) Scale = want;
        }

        /// <summary>中断翻面（拖拽 / 冻结 / 被窗口接管）：直接落到权威面，不留半张脸。</summary>
        private void CancelFlip()
        {
            if (!_flipping) return;
            EndFlipState();
        }

        // ---------- 卡背缓存（避免重复加载） ----------
        private static Texture2D _cachedBackTexture;
#if GODOT_WEB
        private TextureRect _artFallback;
        private bool _opaqueFront;

        private void UpdateArtFallback(bool faceUp)
        {
            if (_artFallback == null) return;
            bool covered = faceUp ? _opaqueFront : _backface?.Texture != null;
            _artFallback.Visible = !covered;
        }
#endif
        private bool _deckBackOnly;
        private bool _hiddenHandOnly;

        // Concealed hands still use CardUI motion, input and ordering. Reveals acquire
        // a full node because PlayerCards.Take matches by instance, never by UID alone.
        internal static CardUI CreateHiddenHandCard()
        {
            var card = new CardUI { _hiddenHandOnly = true };
            card._backface = new TextureRect
            {
                Name = "Backface",
                Texture = CardBackTexture(),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            card.AddChild(card._backface);
            card._backface.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            return card;
        }


        internal static Texture2D CardBackTexture()
        {
            if (_cachedBackTexture == null)
            {
                _cachedBackTexture = ResourceLoader.Load<Texture2D>(CardArtPath.CardBack);
                if (_cachedBackTexture == null)
                    GD.PrintErr($"[CardUI] 卡背加载失败: {CardArtPath.CardBack}");
            }
            return _cachedBackTexture;
        }

        // Pile backs never become hand cards. Keep the CardUI identity used for layout and
        // incremental removal without instantiating labels, front art or interaction signals.
        internal static CardUI CreateDeckBack()
        {
            CardBackTexture();
            return new CardUI
            {
                _deckBackOnly = true,
                TextureFilter = TextureFilterEnum.LinearWithMipmaps,
                TextureRepeat = TextureRepeatEnum.Enabled,
                ProcessMode = ProcessModeEnum.Disabled,
                MouseFilter = MouseFilterEnum.Ignore,
                FreezeSmoothMove = true,
            };
        }

        // ============================================================
        // 生命周期
        // ============================================================
        public override void _Ready()
        {
            // Godot enables physics notifications for an overridden _Notification.
            // This control only observes transforms, never physics ticks.
            SetPhysicsProcess(false);
            if (_deckBackOnly) return;
            if (!_hiddenHandOnly) CheckExports();
#if GODOT_WEB
            if (!_hiddenHandOnly) _artFallback = GetNodeOrNull<TextureRect>("Background");
#endif

            // 【转变·2026-11-26】卡图倒置的枢轴＝卡图自身中心，尺寸变了要重算。
            // 【2026-11-27】`Resized` 只重算枢轴：动画中途重排不能把角度瞬置回目标值（会掐断转变过渡）。
            //（`SetInverted` 可能早于本节点入树，这里补一次落地；过渡由 `BeginArtInvertFrom` 接续。）
            Resized += SyncArtPivots;
            ApplyArtInvertedPose();

            if (_selectionHighlight != null)
                _selectionHighlight.Modulate = new Color(1, 1, 1, 0);

            // 纯视觉子节点不接收鼠标输入，命中区收敛到根节点自身(卡面 100x140)
            // 避免 full-rect 的子节点(TextureRect/Panel)命中矩形异常扩大导致"点空隙也抓起牌"
            foreach (var child in GetChildren())
            {
                if (child is Control c)
                    c.MouseFilter = MouseFilterEnum.Ignore;
            }

            // 根节点自身必须显式设为 Stop，确保能接收 GuiInput（防止序列化/继承导致被忽略）
            MouseFilter = MouseFilterEnum.Stop;

            // 显式设定尺寸与最小尺寸，避免依赖布局推断导致 Size 为 0 进而命中测试失败（卡牌点不到）
            // 同时保持 CustomMinimumSize 与 Size 一致，使 HBoxContainer 等自动布局容器能正确排布
            // 注意：必须先设置 CustomMinimumSize，再设置 Size，否则 Size 会被旧的最小尺寸强制限制
            CustomMinimumSize = new Vector2(CARD_WIDTH, CARD_HEIGHT);
            Size = new Vector2(CARD_WIDTH, CARD_HEIGHT);
            OffsetLeft = OffsetTop = OffsetRight = OffsetBottom = 0;
            AnchorLeft = AnchorTop = AnchorRight = AnchorBottom = 0;
            PivotOffset = new Vector2(CARD_WIDTH, CARD_HEIGHT) / 2f;

            // 【2026-10-20】数值标签统一角标风格（暖金 + 黑描边）；提示性文字默认隐藏，见 `CardTextVisibility`。
            if (!_hiddenHandOnly && KeepPrintedFace) ApplyValueBadgeStyle();

            SetFace(false);
            _targetPosition = Position;

            GuiInput += OnGuiInput;

            // 【鼠标悬浮预览】鼠标进入/离开卡面 → 经 `CardPreviewBus` 请求"整张卡图"浮层。
            // 是否允许显示由视图注入的判定决定（`CovertInspectRule`：对手手牌/对手暗藏者默认不弹，
            // JC057 未横置且同地区时授权弹出）；未接管（无战场视图）→ 静默忽略。
            // 【2026-10-18 已实施·决策 5】手牌卡走 `IsHandContext` 分支：本体上浮 + 放大，**不**弹整卡预览；
            // 资产/分数区层叠卡走 `StackedMode` 分支：抬高层级露全卡面；角标/展开面板浮层优先于整卡预览。
            MouseEntered += OnMouseEnteredPreview;
            MouseExited += OnMouseExitedPreview;
        }

        // ============================================================
        // 【P5·2026-10-18】手牌 hover 本体上浮 + 放大
        //  - 只对"手牌容器里的卡"生效（父节点名为 HandContainer），其余场景（场上/堆叠/资产/
        //    选择窗/检视窗）行为逐字不变。
        //  - 上浮通过**移动节点**实现（不是 shader/pivot 伪装）⇒ `GetVisualGlobalRect()` 仍是
        //    真实视觉框，选卡方案的手牌命中自动正确。
        //  - 缩放以**底边为基准**向上长，并叠加上浮量，避免卡片压到下方按钮。
        //  - 手牌 hover 时**抑制整卡预览浮层**（同宿主多触发源互斥，见方案第五章）。
        // ============================================================
        public const float HoverLiftPx = 28f;
        public const float HoverScaleMax = 1.18f;

        /// <summary>【P4】本卡当前处于"层叠"排布（资产区/分数区）：悬停时抬高层级即可看全卡面。</summary>
        public bool StackedMode { get; set; }

        /// <summary>
        /// 【P4·决策 7 · 2026-10-19 已无使用者】抑制手牌 hover 上浮：原为**联机对手手牌**的牌背占位用
        /// （紧凑态只露一张牌背、hover 整排展开时与"放大 1.18＋上浮 28px"抢同一位置会抖）。
        /// 用户口径「对手手牌折叠 UI 回退」后，对手手牌恢复常规平铺、不再有展开动画，
        /// 也就不需要抑制上浮 ⇒ `ArenaOl.RebuildInto` 不再置 true。属性保留为将来"只想静态叠放"的开关。
        /// </summary>
        public bool SuppressHoverLift { get; set; }

        private float _hoverT;              // 0 → 1 的悬停进度
        private int _hoverTarget;
        private int _hoverSavedZ;
        private bool _hoverZSaved;
        private bool _hoverScaleApplied;

        /// <summary>
        /// 【2026-10-21】本次悬浮的表现配置（进入时由 `CardHoverPolicy` 查表写入）。
        /// 旧实现是"手牌上浮 / 层叠抬层 / 其余弹浮层"三选一互斥；现在按表可同时开 Scale + Preview。
        /// 默认值取手牌档，保证 `_hoverT>0` 时字段总是有效的（只有 Enter 才会推 `_hoverT`）。
        /// </summary>
        private HoverStyle _hoverStyle = HoverStyle.Hand;

        /// <summary>浮层锚点跟随用的委托（缓存，避免每次 enter 都分配闭包）。</summary>
        private System.Func<Rect2> _anchorProvider;

        /// <summary>是否处于手牌上下文（父容器名 HandContainer，单机/联机两侧同名）。</summary>
        // 抽牌和挤位也使用移动动画，但必须保持手牌槽位的左右遮挡顺序。
        // 重排可能发生在上一段动画或悬停尚未结束时，更新它们的还原值。
        internal int RestingZ => _hoverZSaved ? _hoverSavedZ : ZIndex;

        internal void SetHandOrder(int z)
        {
            // 极端手牌不能穿过操作栏和悬浮层。同层由手牌节点顺序决定。
            z = Mathf.Min(z, Layers.ZoneContainerPanel - 1);
            if (MoveZApplied) MoveSavedZ = z;
            if (_hoverZSaved) _hoverSavedZ = z;
            if (!_isDragging) ZIndex = _hoverZSaved && _hoverTarget > 0 ? Layers.CardDragging - 1 : z;
        }

        internal bool IsHandContext => GetParent() is Control p && p.Name == "HandContainer";

        /// <summary>当前悬停附加偏移（全局坐标，含缩放补偿）。</summary>
        private Vector2 HoverOffset()
        {
            if (_hoverT <= 0.001f) return Vector2.Zero;
            float s = 1f + (_hoverStyle.ScaleMax - 1f) * _hoverT;
            // 底边固定：中心上移 h(s−1)/2；再叠加上浮量（手牌 28px，其余区域 0）
            return new Vector2(0f, -(CARD_HEIGHT * (s - 1f) / 2f) - _hoverStyle.LiftPx * _hoverT);
        }

        private void UpdateHoverVisual(float delta)
        {
            _hoverT = Mathf.MoveToward(_hoverT, _hoverTarget, delta * 8f);

            // 只在真正发生悬停时才碰 Scale / ZIndex：选择窗、角标展开面板等外部代码会给卡面设
            // 缩放（0.55/0.61）与层级，若这里无条件写 Scale=One 会把它们每帧抹掉。
            if (_hoverT > 0.001f)
            {
                // 缩放值不在这里写：交给 `ApplyVisualScale()` 与区域尺寸系数相乘后统一落地
                _hoverScaleApplied = true;
                if (!_hoverZSaved) { _hoverSavedZ = ZIndex; _hoverZSaved = true; }
                ZIndex = IsHandContext ? (_hoverTarget > 0 ? Layers.CardDragging - 1 : _hoverSavedZ) : Layers.CardBase + 45;   // 悬停中的卡压住同排其它卡（仍低于拖拽层 400）
            }
            else if (_hoverScaleApplied || _hoverZSaved)
            {
                ApplyVisualScale();
                if (_hoverZSaved) { ZIndex = _hoverSavedZ; _hoverZSaved = false; }
                _hoverScaleApplied = false;
            }
        }

        internal void OnMouseEnteredPreview()
        {
            // 【2026-11-03·M0·用户口径】翻面期间屏蔽该卡的悬浮 UI：
            //  ① `UpdateHoverVisual` 每帧写 `Scale = (s,s)`，会把翻面的压缩曲线直接抹平；
            //  ② 悬浮一上来就抬 Z + 上浮 28px，会让"正在翻的那张卡"二次位移。
            // 翻完也不自动补弹（`_hoverTarget` 已在 `BeginFlip` 置 0），要玩家移开再移回。
            if (_flipping) return;

            // 【2026-10-21】按区域策略表决定"放大 / 抬层 / 弹浮层"，三者可同时成立（用户口径：并存）。
            // 表在 `CardHoverPolicy`（逐区域默认值的唯一真相源）；改行为请改表，不要在这里加 if。
            var zone = _instance?.CurrentZone ?? CardZone.Deck;
            var style = CardHoverPolicy.For(zone, IsHandContext, StackedMode);
            _hoverStyle = style;
            _hoverGlow = (_gridCandidate || style.Scale || style.Preview) && !SuppressHoverLift;
            RefreshGlow();

            if (style.Scale)
            {
                // 对手手牌的牌背占位（`SuppressHoverLift`）不参与上浮：它的 hover 语义是"整排展开数张数"，
                // 两套动画同时抢位置会抖（见 ArenaOl 注释）。
                bool blocked = IsHandContext && SuppressHoverLift;
                _hoverTarget = blocked ? 0 : 1;
                if (!blocked)
                {
                    WakeMotion();
                    if (IsHandContext)
                    {
                        if (!_hoverZSaved) { _hoverSavedZ = ZIndex; _hoverZSaved = true; }
                        ZIndex = Layers.CardDragging - 1;
                    }
                }
            }

            // 【2026-11-07·G7】原"只抬层不缩放"分支已删：`CardHoverPolicy` 表内没有任何一项是
            // `RaiseZ && !Scale`（唯一带 RaiseZ 的 `HoverStyle.Stacked` 同时开了 Scale），
            // 该分支自加入起从未执行过，配套的两个 ZIndex 暂存字段也永远停在默认值（已一并删除）。
            // 抬层实际由 `UpdateHoverVisual` 的 `_hoverT > 0` 分支完成（同样抬到 CardBase+45）。

            if (style.Preview && _instance != null)
            {
                CardPreviewBus.RequestHover(this, _instance, GetVisualGlobalRect(), style.Side);
                // 放大中的卡视觉框在变 ⇒ 让浮层跟着锚点走（手牌上浮 28px 时尤其明显）
                if (style.Scale) CardPreviewBus.TrackAnchor(this, _anchorProvider ??= GetVisualGlobalRect);
            }
        }

        private void OnMouseExitedPreview()
        {
            _hoverTarget = 0;
            _hoverGlow = false;
            RefreshGlow();
            // 回落动画仍在播放，但已移出的卡不应继续盖住当前悬浮卡。
            if (IsHandContext && _hoverZSaved) ZIndex = _hoverSavedZ;
            CardPreviewBus.EndHover(this);
        }

        // Opt in only for arena-controlled cards. Never re-enable processing
        // that a preview, deck or other owner disabled independently.
        internal bool AllowMotionSleep { get; set; }
        private bool _motionSleeping;
        private Vector2 _settledScale;

        private void WakeMotion()
        {
            if (!_motionSleeping) return;
            _motionSleeping = false;
            SetNotifyTransform(false);
            SetProcess(true);
        }

        public override void _Notification(int what)
        {
            if (what == NotificationTransformChanged && _motionSleeping &&
                (!GlobalPosition.IsEqualApprox(_targetPosition) || !Scale.IsEqualApprox(_settledScale)))
                WakeMotion();
        }

        private void RestMotion()
        {
            if (!AllowMotionSleep || _motionSleeping || _flipping || _rotActive || _zoneScaling ||
                _artRotActive || _hoverTarget != 0 || _hoverT > 0 || _hoverScaleApplied ||
                _collapseScale != 1f || TraceFrames > 0 || MoveZApplied || !IsInsideTree() || !IsProcessing()) return;
            _settledScale = Scale;
            _motionSleeping = true;
            SetNotifyTransform(true);
            SetProcess(false);
        }

        public override void _Process(double delta)
        {
            if (_freezeSmooth)
            {
                CardMoveAnim.Cancel(this);   // 冻结＝不参与位移，顺手把动画抬起的层级还回去
                CancelFlip();                // 冻结的卡 `_Process` 不推进翻面 ⇒ 必须立刻落到权威面
                FinishTappedRotation();      // 同理：旋转也不能停在中间角度
                FinishArtInvert();           // 同理：卡图倒置也不能停在中间角度
                return;
            }
            if (_isDragging)
            {
                if (UsesHandTargetArrow) return;
                // 拖拽中：直接跟随鼠标（不平滑，保证跟手）
                CardMoveAnim.Cancel(this);
                CancelFlip();
                FinishTappedRotation();
                FinishArtInvert();
                GlobalPosition = GetGlobalMousePosition() - _dragOffset;
                return;
            }

            // 【S5】错峰起跑：延迟期间停在起点（`ApplyAt` 已把 GlobalPosition 写成 from），
            // 连 hover/翻面都不推进 —— 最长 0.2s，且这些卡此刻在飞行途中不该响应鼠标。
            if (MoveDelay > 0f)
            {
                MoveDelay -= (float)delta;
                return;
            }

            UpdateHoverVisual((float)delta);
            // 【2026-11-03·M0】翻面排在 hover 之后：两者都写 `Scale`，翻面的压缩曲线必须赢。
            StepFlip((float)delta);
            // 【2026-11-04·M5】尺寸过渡排在翻面之后（它不改翻面曲线，只推进自己的系数），
            // 最后由 `ApplyVisualScale()` 把三份缩放一次乘好写出。
            StepZoneScale((float)delta);
            // 【2026-11-06·S1】旋转只写 RotationDegrees，不参与 Scale 的三方合成，紧跟其后即可
            StepTappedRotation((float)delta);
            // 【转变·2026-11-27】卡图倒置过渡：只写卡图节点的角度（卡体角度由上面那行负责），
            // 两者的枢轴各自独立（卡体绕卡心、卡图绕卡图中心），互不串扰。
            StepArtInvert((float)delta);
            ApplyVisualScale();

            // 悬停偏移直接并入平滑目标：不污染 `_targetPosition`（排版写的是"静止位"），
            // 松开后自然回落到静止位。
            // 【2026-11-04】翻面的"抬起来"同理并入目标位 —— 直写 `GlobalPosition` 会被下面这行插值覆盖。
            Vector2 goal = _targetPosition + HoverOffset() + FlipOffset();
            // 【2026-11-06·S1】旋转期间改按**视觉中心**归位：
            // `_targetPosition` 是"目标姿态"下的 origin（含 `pivot − R·pivot` 项），中间角度直接用它，
            // 视觉中心会画出一段弧线（140×196 的卡最大约 35px，肉眼可见地"鼓一下"）。
            // 换成当前角对应的 origin 后，视觉中心严格走指数收敛，与不旋转时手感一致。
            if (_rotActive)
                goal = _rotCenterGoal + HoverOffset() + FlipOffset()
                       - PivotOffset.Rotated(Mathf.DegToRad(RotationDegrees));
            var current = GlobalPosition;
            if (current.DistanceTo(goal) > CardMoveAnim.ArriveEpsilon)
            {
                // 【2026-10-21】系数改为帧率无关（60fps 下与旧的固定 0.15 逐帧一致）
                GlobalPosition = current.Lerp(goal, CardMoveAnim.StepFactor(MoveSpeed, delta));
            }
            else
            {
                if (current != goal) GlobalPosition = goal;
                if (MoveZApplied) CardMoveAnim.Settle(this);   // 到位：还原动画期间抬高的层级
            }
            StepMoveTrace((float)delta, goal);
            if (AllowMotionSleep && current.IsEqualApprox(goal)) RestMotion();
        }

        // ============================================================
        // 【2026-11-06·A7 取证】换区飞行的逐帧追踪（只在 `--wp-animlog` 下由 `ApplyAt` 埋点）
        //
        // 为什么需要它：日志已经能证明"起点算对了"（`moved=True`、`dist=147.7`），
        // 却解释不了"肉眼没有轨迹"。剩下的可能只有三种，而它们必须靠**逐帧**才能分开：
        //  ① `_Process` 根本没跑（`ProcessMode`/`SetProcess`）⇒ 一张都不会打印；
        //  ② 首帧 `delta` 极大（重建那一帧耗时几百毫秒）⇒ `StepFactor` 折算成一帧走掉 90%+；
        //  ③ 插值正常，但节点被下一份快照重建（追踪会在中途断掉，或换一个新节点重新开始）。
        // 打印格式刻意用"每帧 毫秒/剩余像素"的序列：一眼能看出到底是"没跑"还是"一帧到位"。
        // ============================================================

        internal int TraceFrames;
        private string _traceBuf = "";

        /// <summary>开始追踪（由 `CardMoveAnim.ApplyAt` 在回跳起点后调用）。</summary>
        internal void BeginMoveTrace()
        {
            WakeMotion();
            TraceFrames = 60;   // 60 帧 ≈ 1 秒；少于这个数没跑完就说明节点中途被重建销毁
            _traceBuf = "";
        }

        private void StepMoveTrace(float delta, Vector2 goal)
        {
            if (TraceFrames <= 0) return;
            TraceFrames--;
            _traceBuf += $"{(int)(delta * 1000f)}ms/{(int)GlobalPosition.DistanceTo(goal)} ";
            if (TraceFrames == 0)
                GD.Print($"[动画][追踪] uid={Instance?.UID} node={GetInstanceId()} "
                    + $"第一帧后剩距序列=[{_traceBuf}] processing={IsProcessing()} mode={ProcessMode}");
        }

        /// <summary>冻结平滑移动（调查窗口内临时卡使用，避免被 _Process 拉回）。</summary>
        public bool FreezeSmoothMove        {
            get => _freezeSmooth;
            set
            {
                WakeMotion();
            _freezeSmooth = value;
                if (value) CardMoveAnim.Cancel(this);   // 冻结前先还层级，避免动画状态残留
            }
        }
        private bool _freezeSmooth = false;

        /// <summary>
        /// 【2026-11-06·B3】归位目标由排版**之外**的代码指定（当前只有 cat-2 折叠进宿主角标）。
        ///
        /// 为什么要这个标志：`ArenaOl.SyncSmoothTargets` 的语义是"排版刚做完，当前位置就是静止位"，
        /// 它对整张 `_cardUIMap` 无条件写 `TargetPosition = GlobalPosition`。而 cat-2 的卡**不参与任何平铺**，
        /// 它的目标是"宿主身上"这个相对位置，由 `CollapseToHostBadge` 显式给出。
        /// 不跳过就会把目标改回起点 ⇒ 卡停在原地淡出，位移完全消失。
        /// </summary>
        public bool PinnedTargetPosition { get; set; }

        // 手牌的瞄准位置由战场接收，其他可拖卡的跟手由 _Process 处理。
        // 保留空实现以便后续需要时扩展；拖拽状态完全由 GuiInput 的按下/释放驱动。

        /// <summary>
        /// 【K27】该卡是否声明了"**手牌行动**"（`Scope = ZoneScope.HandZone` 的激活类效果）。
        /// 供双击分支判断"手牌中的卡是否可按激活处理"（普通手牌卡不受影响，仍走拖拽出牌）。
        /// 【2026-10·收口】判据统一到 `ActivateEligibility.HasHandScopedActivation`（原先 View/协调器
        /// 各内联一份，容易漂移），本方法只做转发。
        /// </summary>
        private static bool HasHandScopedActivation(CardInstance inst)
            => Script.Manager.ActivateEligibility.HasHandScopedActivation(inst);
        // GuiInput 处理按下/释放（Godot 命中分发正常时走这里；若命中失败则由 Arena 全局 _Input 驱动）
        internal System.Func<CardUI, Vector2, bool> HandPress;

        private void OnGuiInput(InputEvent @event)
        {            // 【2026-09 诊断】"卡有高亮但双击完全没日志"（用户实测，单机）：需要区分
            // "事件压根没到卡 UI（被上层遮挡/吞掉）"与"到了但链路静默 return"。
            // 故对**可发动的场上卡**记一条左键日志（量极小：只在高亮激活卡上落笔）。
            if (!KeepPrintedFace && GetNodeOrNull<BattleCounters>("__CardCounters")?.HandleInput(@event) == true)
            {
                AcceptEvent();
                return;
            }
            if (@event is InputEventMouseButton diagMouse && diagMouse.ButtonIndex == MouseButton.Left
                && diagMouse.Pressed && CanActivate && _instance != null)
            {
                GD.Print($"[CardUI] 左键到达卡 UI：{_instance.PlayerTemplate?.CardName} 双击={diagMouse.DoubleClick} " +
                         $"区={_instance.CurrentZone} 附属={_instance.IsAttached} →{(diagMouse.DoubleClick ? "请求激活" : "（等待第二次点击）")}");
            }
            // 有暗藏者专属行动时，点选和混合模式可轻触打开选择。普通暗藏仍沿用双击现身。
            if (OpenCovertAction != null && HandControls.Click && _instance?.IsCovert == true &&
                @event is InputEventMouseButton { ButtonIndex: MouseButton.Left, DoubleClick: false } tap)
            {
                var start = _covertTap;
                _covertTap = tap.Pressed ? tap.GlobalPosition : null;
                if (!tap.Pressed && start.HasValue && start.Value.DistanceTo(tap.GlobalPosition) <= 7 &&
                    GetVisualGlobalRect().HasPoint(tap.GlobalPosition) && OpenCovertAction(this))
                {
                    AcceptEvent();
                    return;
                }
            }
            // 双击场上的合格暗藏者即请求付费现身。
            // 先于 CanDrag 判断，因为暗藏者通常 CanDrag=false（背面不可拖拽出牌）。
            if (@event is InputEventMouseButton revealMouse
                && revealMouse.ButtonIndex == MouseButton.Left
                && revealMouse.Pressed
                && revealMouse.DoubleClick
                && global::CardManager.IsCovertOnFieldForPaidReveal(_instance))
            {
                _covertTap = null;
                if (OpenCovertAction?.Invoke(this) == true) { AcceptEvent(); return; }
                if (_paidRevealBlocked) PaidRevealDenied?.Invoke(this);
                else EmitSignal(SignalName.CovertRevealRequested, this);
                AcceptEvent();
                return;
            }

            // 【2026-10 用户口径·JC085】**墓地行动**：墓地中声明 `PlayableFromGraveyard` 的卡双击即请求
            // "从墓地正面打出"（先于 CanDrag 判断——墓地卡不可拖拽），由 Arena 弹**选择地区**窗。
            if (@event is InputEventMouseButton graveMouse
                && graveMouse.ButtonIndex == MouseButton.Left
                && graveMouse.Pressed
                && graveMouse.DoubleClick
                && _instance != null
                && _instance.CurrentZone.IsGraveyardLike()
                && (_instance.PlayerTemplate?.PlayableFromGraveyard == true
                    || GraveyardPlayAuthorizer?.Invoke(_instance) == true))
            {
                EmitSignal(SignalName.GraveyardPlayRequested, this);
                AcceptEvent();
                return;
            }

            // 附属卡双击激活：与秘社双击一致，单击不再弹窗（JC012 交互修正）。
            // 先于 CanDrag 判断，因为附属卡通常 CanDrag=false（不可拖拽出牌）。
            // 【K24】场上【正面角色】（争夺区、未暗藏）同样双击即请求激活：其激活能力可能"以玩家为目标"
            // （JC111 混沌蝴蝶），而玩家不是场上节点、无法用"拖到目标上"表达 → 必须由双击进选择窗口。
            // 争夺区卡 CanDrag=false（见 Arena.Layout），故不会与拖拽出牌冲突。
            // 【K27】**手牌**中的"手牌行动"卡（声明 `Scope=HandZone` 的激活能力，如 JC110）同样双击请求激活；
            // 该分支在 `CanDrag` 之前 `AcceptEvent`，因此不会触发拖拽出牌（其余手牌不受影响）。
            if (@event is InputEventMouseButton activateMouse
                && activateMouse.ButtonIndex == MouseButton.Left
                && activateMouse.Pressed
                && activateMouse.DoubleClick
                && _instance != null
                && (_instance.IsAttached
                    || (_instance.CurrentZone == CardZone.AreaZone && !_instance.IsCovert)
                    || (_instance.CurrentZone == CardZone.Hand && HasHandScopedActivation(_instance))
                    || (_instance.CurrentZone.IsGraveyardLike()
                        && Script.Manager.ActivateEligibility.HasGraveyardScopedActivation(_instance))))
            {
                EmitSignal(SignalName.AttachmentDoubleClicked, this);
                AcceptEvent();
                return;
            }

            if (UsesHandTargetArrow && @event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } down
                && HandPress?.Invoke(this, down.GlobalPosition) == true)
            {
                AcceptEvent();
                return;
            }
            if (!CanDrag) return;

            if (@event is InputEventMouseButton mouse)
            {
                if (mouse.ButtonIndex == MouseButton.Left)
                {
                    if (mouse.Pressed)
                    {
                        BeginDrag();
                        AcceptEvent();
                    }
                    else if (_isDragging)
                    {
                        EndDrag(mouse.GlobalPosition);
                        AcceptEvent();
                    }
                }
                else if (mouse.ButtonIndex == MouseButton.Right && mouse.Pressed)
                {
                    EmitSignal(SignalName.CardClicked, this);
                    AcceptEvent();
                }
            }
        }

        /// <summary>由 Arena 全局输入（坐标点选）或 GuiInput 调用，开始拖拽。</summary>
        public void BeginDrag()
        {
            if (!CanDrag || _isDragging) return;
            WakeMotion();
            _isDragging = true;
            CardMoveAnim.Cancel(this);   // 【2026-10-21】拖拽优先：先结束未完成的换区位移
            if (UsesHandTargetArrow)
            {
                CardPreviewBus.EndHover(this);
            }
            else
            {
                _initialGlobalPosition = GlobalPosition;
                _dragOffset = GetGlobalMousePosition() - GlobalPosition;
                GetParent()?.MoveChild(this, -1);
                ZIndex = Layers.CardDragging;
            }
            EmitSignal(SignalName.CardDragStarted, this);
            GD.Print($"[CardUI] 拖拽开始 {_instance?.PlayerTemplate?.CardName}");
        }

        /// <summary>结束拖拽（鼠标释放时调用）。</summary>
        public void EndDrag(Vector2 releasePoint)
        {
            if (!_isDragging) return;
            _isDragging = false;
            if (!UsesHandTargetArrow) ZIndex = 0;
            EmitSignal(SignalName.CardDragEnded, this, releasePoint);
            GD.Print($"[CardUI] 拖拽结束 {_instance?.PlayerTemplate?.CardName}");
        }

        /// <summary>当前是否正在拖拽（供 Arena 查询）。</summary>
        public bool IsDragging => _isDragging;
        internal bool UsesHandTargetArrow => _instance?.CurrentZone == CardZone.Hand;

        // ============================================================
        // 核心方法
        // ============================================================
        internal void SetupProjected(CardInstance instance, int? costMod, bool faceUp)
        {
            _externalCostMod = costMod;
            SetupFace(instance, faceUp);
        }

        public void Setup(CardInstance instance) => SetupFace(instance, true);

        private void SetupFace(CardInstance instance, bool faceUp)
        {
#if !GODOT_WEB
            SetupCountForTest++;
#endif
            if (instance == null)
            {
                CancelPendingArt();
                _instance = null;
                ClearLabels();
                SetFace(false);
                return;
            }

            _instance = instance;
            var template = instance.PlayerTemplate;
            if (template == null)
            {
                CancelPendingArt();
                GD.PrintErr("❌ PlayerTemplate 为 null");
                SetFace(false);
                return;
            }

            // 费用（2026-08-11）：若当前控制者享有玩家级费用修正（如 JC012 下一张帷幕守望牌-1），
            // 实时显示减后费用，并以绿色提示"可减费"。减费由 EffectEngine 费用修正栈驱动，TurnManager 读取。
            RefreshStats();
            RefreshCostReduction();

            // 实例ID（inst_xx，用于调试/规则定位，唯一标识一张卡实例）
#if !GODOT_WEB
            if (_instanceIdLabel != null)
                _instanceIdLabel.Text = instance.UID;

            // 类别（取实例有效类别 EffectiveCategoryFlag，含形态覆盖；复合类别用"/"连接）
            if (_categoryLabel != null)
                _categoryLabel.Text = CategoryText(instance.EffectiveCategoryFlag);
#endif

            // ---------- 加载正面卡图 ----------
            // 【A-2·2026-11-08】一律走 `CardArtStore`：编辑器/桌面/测试下它有缓存时**同步回调**
            // （行为与原来的直接 Load 一致）；Web 导出里卡图不在包内，它会在下载到货后回调补贴。
            if (_frontface != null)
            {
                TaskCardPresentation.SetOrientation(_frontface, template.IsTaskArea ? false : null);
                TaskCardPresentation.SetOrientation(_cardImage, template.IsTaskArea ? false : null);
                if (KeepPrintedFace && !template.IsTaskArea) TaskCardPresentation.SetCost(_frontface, null);
                string imagePath = ResolveCardImagePath(template.UID);
                if (_appliedArtPath != null && _appliedArtPath == imagePath &&
                    _appliedPrintedFace == KeepPrintedFace && _frontface.Texture != null)
                {
                    // 转变后又切回原图时，仍需取消尚未完成的异步请求。
                    if (_artCallback != null) CancelPendingArt();
                }
                else if (_pendingArtPath != imagePath || _artCallback == null)
                {
                    CancelPendingArt();
                    _pendingArtPath = imagePath;
                    _artCallback = texture =>
                    {
                        if (_pendingArtPath != imagePath) return;
                        _pendingArtPath = null;
                        _artCallback = null;
                        if (texture == null || !GodotObject.IsInstanceValid(this)) return;
#if GODOT_WEB
                        // Check the decoded WebP before FitArt wraps it in an AtlasTexture.
                        _opaqueFront = texture is ImageTexture image && image.GetFormat() == Image.Format.Rgb8;
#endif
                        if (!KeepPrintedFace) texture = BattleCardPlate.FitArt(texture);
                        _plate?.SetArtWidth(texture.GetWidth());
                        if (_frontface != null && GodotObject.IsInstanceValid(_frontface))
                        {
                            TaskCardPresentation.SetTexture(_frontface, texture);
                            _appliedArtPath = imagePath;
                            _appliedPrintedFace = KeepPrintedFace;
                            _frontface.Modulate = Colors.White;                  // 清掉可能的占位灰
                        }
                        // 同步赋值给 CardImage 节点，确保任意显示节点都有卡图（避免正面不显示）
                        if (_cardImage != null && GodotObject.IsInstanceValid(_cardImage))
                            TaskCardPresentation.SetTexture(_cardImage, texture);
#if GODOT_WEB
                        UpdateArtFallback(VisualFaceUp);
#endif
                    };
                    CardArtStore.Request(imagePath, _artCallback);
                }
            }

            // ---------- 加载背面卡图（仅首次加载，之后缓存） ----------
            if (_backface != null)
            {
                _backface.Texture = CardBackTexture();
            }

            SetFace(faceUp);
        }

        public void RefreshStats()
        {
            if (!GodotObject.IsInstanceValid(this) || _instance?.PlayerTemplate == null) return;
#if GODOT_WEB
            _hintDirty = true;
            if (VisualFaceUp && CardTextVisibility.ShowHintText) RefreshHintText();
#else
            RefreshSubCategoriesLabel();
            RefreshMagicDomainsLabel();
#endif
            if (!KeepPrintedFace)
            {
                RefreshBattlePlate();
                return;
            }

            ApplyValueBadgeStyle();
            if (_investigationLabel != null) _investigationLabel.Text = "调 " + SafeNum(ComputeDisplayed(CombatManager.CombatType.Investigation));
            if (_combatLabel != null) _combatLabel.Text = "战 " + SafeNum(ComputeDisplayed(CombatManager.CombatType.Strength));
            if (_powerLabel != null) _powerLabel.Text = "势 " + SafeNum(ComputeDisplayed(CombatManager.CombatType.Power));
            if (_defenseLabel != null && _instance.HasDefense) _defenseLabel.Text = "防 " + SafeNum(_instance.CurrentDefense);
        }

        /// <summary>外部注入的玩家级费用修正（联机客户端由 ArenaOl 从快照计算后注入）。
        /// 默认 null = 未接管 → 仍走下方单机 EffectEngine.Instance 逻辑，单机行为完全不变。</summary>
        public void SetExternalCostMod(int? mod)
        {
            _externalCostMod = mod;
            RefreshCostReduction();
        }

        // ============================================================
        // 【2026-09·JC051 用户口径】卡面势力显示所需依赖与取值（**复用既有实现，不新增机制**）
        // ------------------------------------------------------------
        // 取值单一来源＝`AreaStatsCalculator.ValueOf(card, Power, playerManager)`——与**地区合计逐卡**同一个函数、
        // 同一先手判定（`playerManager.IsFirstPlayer(card.ControllerId)`），故卡面数值 ≡ 该卡在地区合计中的贡献：
        //   先手回合：能力 ＋ 先手能力 ＋ 临时能力（“势力”）＋ 临时先手能力（“先手势力”）
        //   后手回合：能力 ＋ 临时能力
        // 注入范式照抄 `AreaSlot.SetStatsDependencies(ZoneManager, PlayerManager)`（本处只需 PlayerManager）。
        // 未注入（测试/未就绪）时 `ValueOf` 内部 isFirst=false，自然退化为“能力＋临时能力”，不崩不叠加。
        // ============================================================

        /// <summary>注入统计依赖（单机取 `Arena._playerManager`；联机取 `_matchClient.ClientPlayerManager`）。</summary>
        public void SetStatsDependencies(PlayerManager playerManager) => _playerManager = playerManager;

        private PlayerManager _playerManager;

        /// <summary>
        /// 【Web 红线】整数转文本的唯一安全写法（转发 `WebSafeText.Int`）。
        ///
        /// `$"{x}"` / `x.ToString()` 对**负数**会取 `NumberFormatInfo.NegativeSign` →
        /// `CultureInfo.CurrentCulture.NumberFormat` → 全球化/ICU；本工程魔改版 browser-wasm 运行时
        /// 在这条路径上**直接 abort 整个 wasm 进程**（`try/catch` 拦不住，桌面端则完全正常）。
        /// 卡面的调查/战斗/势力/防御都可能被减益压成负数，所以这几个数字一律走这里。
        /// </summary>
        private static string SafeNum(int v) => Script.IO.WebSafeText.Int(v);

        /// <summary>本卡当前应显示的**调查/战斗/势力**（三者对称）＝地区合计逐卡用的同一函数
        /// `AreaStatsCalculator.ValueOf(card, type, playerManager)`（内部按 `IsFirstPlayer` 判先手）。
        /// 未注入 `PlayerManager`（测试/未就绪）时其内部 isFirst=false，自然退化为"基础值＋临时授予"。</summary>
        private int ComputeDisplayed(CombatManager.CombatType type)
            => _instance == null
                ? 0
                : Script.Manager.AreaStatsCalculator.ValueOf(_instance, type, _playerManager);
        private int? _externalCostMod;

        /// <summary>刷新费用显示：若有玩家级费用修正（JC012 等"下一张帷幕守望牌-1"），实时显示减后费用并绿色提示；否则显示原始费用。</summary>
        public void RefreshCostReduction()
        {
            if (_costLabel == null || _instance == null || _instance.PlayerTemplate == null) return;
            var tmpl = _instance.PlayerTemplate;
            int mod = 0;
            if (_externalCostMod.HasValue)
            {
                // 联机客户端：ArenaOl 由快照投影算出减费额并注入（客户端无 EffectEngine 实例）。
                mod = _externalCostMod.Value;
            }
            else
            {
                // 【2026-10-14·Web 崩溃修复】单机/未接管：读 `EffectEngine.Instance` 的玩家级费用修正。
                //
                // 旧写法是「直接解引用 + 靠 catch 吞异常」：
                //     try { mod = Script.Manager.EffectEngine.Instance.GetCostModification(...); }
                //     catch (System.Exception) { mod = 0; }
                // 桌面端没问题——**联机客户端根本没有 EffectEngine 实例**（`Instance == null`，见
                // `EffectEngine` 由单机 Composition Root 创建），于是这里抛 NullReferenceException 被 catch 吞掉。
                // 但 **Web 运行时上任何托管异常都会 abort 整个 wasm 进程**
                //（浏览器控制台 `Aborted()` + `RuntimeError: unreachable`，wasm 栈固定；try/catch 拦不住，
                //  日志也拿不到异常文本）——表现为"联机进战场后一张牌都不显示"：
                // CardUI.Setup → RefreshCostReduction 崩在**第一张真卡**上，整页重建中断。
                //（已实测定位：CUI 打点显示崩点恰在 `EffectEngine.Instance` 解引用那一行。）
                //
                // 结论：**不能靠异常兜底**，必须显式判空。判空后行为与桌面端完全一致（mod=0）。
                var ee = Script.Manager.EffectEngine.Instance;
                if (ee != null)
                {
                    try { mod = ee.GetCostModification(_instance.ControllerId, tmpl.CardName, tmpl.Organization); }
                    catch (System.Exception) { mod = 0; }
                }
            }
            if (tmpl.Cost >= 0)
            {
                int shown = Mathf.Max(0, tmpl.Cost - mod);
                _costLabel.Text = shown.ToString();
                _costLabel.Modulate = mod > 0 ? new Color(0.4f, 1f, 0.5f) : Colors.White;   // 减费绿、原费白
            }
            else
            {
                _costLabel.Text = "—";
                _costLabel.Modulate = Colors.White;
            }
            if (_plate != null) TaskCardPresentation.SetCost(_plate, _costLabel.Text, _costLabel.Modulate);
            else if (tmpl.IsTaskArea) TaskCardPresentation.SetCost(_frontface, _costLabel.Text, _costLabel.Modulate);
        }

        /// <summary>当前是否为正面朝上（持久状态，供 PM 命令 flip 判断）</summary>
        public bool IsFaceUp { get; private set; } = false;

        /// <summary>
        /// 【闪烁·2026-11-22】**画面**上此刻是正面吗（`ApplyFaceVisual` 写的那一面）。
        ///
        /// 与 `IsFaceUp`（**权威**朝向＝快照投影结果）可能短暂不一致：翻面/闪烁动画中途，
        /// 画面落后权威值最多一个动画时长。闪烁动画的守门用例必须读这个而不是 `IsFaceUp`——
        /// 闪烁的净朝向**始终不变**，只读 `IsFaceUp` 永远看不出"中间真的翻到过背面"，
        /// 而那正是用户要求的「不能因为卡前后状态是一致的自动省略中间态动画」。
        /// </summary>
        public bool VisualFaceUp => _frontface != null && _frontface.Visible;
#if GODOT_WEB
        // 仅复用当前已公开且已加载的画面。切图、翻面或暗藏中的牌仍由原节点播放。
        internal Texture2D ReturnFlightTexture => VisualFaceUp && IsFaceUp && !IsFlipping && !IsInverted &&
            _instance?.IsHidden == false && !_instance.IsCovert && _pendingArtPath == null &&
            _instance.PlayerTemplate?.IsTaskArea == false ? _frontface.Texture : null;
#endif

        /// <summary>
        /// 【2026-11-07·S1d】是否已经有**正面卡图**。
        ///
        /// 对手手牌的节点是 `Setup(null)` 建出来的**卡背占位**：有 `_backface`、没有 `_frontface.Texture`。
        /// 把它直接翻过来，玩家看到的是"卡背消失 → 一张空白卡"，读作"根本没有翻面"。
        /// 所以翻面之前必须先问一句"这张有脸吗"，没有就补上（见 `ArenaOl.RevealFaceBeforeFlight`）。
        /// </summary>
        public bool HasFrontArt => _frontface != null && _frontface.Texture != null;

        /// <summary>
        /// 【2026-10-20】卡面数值标签（费用 / 调 / 战 / 势 / 防）→ 统一"暖金 + 黑描边"的角标风格，
        /// 与封/附角标同族。**只改样式不改位置**（位置由场景锚点决定）。
        /// </summary>
        private bool _valueStyleApplied;
        private void ApplyValueBadgeStyle()
        {
            if (_valueStyleApplied) return;
            _valueStyleApplied = true;
            CardBadgeStyle.Apply(_costLabel, CardBadgeStyle.ValueFontSize, CardBadgeStyle.ValueOutline);
            CardBadgeStyle.Apply(_defenseLabel, CardBadgeStyle.ValueFontSize, CardBadgeStyle.ValueOutline);
            // 底部三连"调/战/势"是左对齐排布 ⇒ 不强制居中（否则 HBox 内每格居中会左右跳）
            CardBadgeStyle.Apply(_investigationLabel, CardBadgeStyle.ValueFontSize, CardBadgeStyle.ValueOutline, null, false);
            CardBadgeStyle.Apply(_combatLabel, CardBadgeStyle.ValueFontSize, CardBadgeStyle.ValueOutline, null, false);
            CardBadgeStyle.Apply(_powerLabel, CardBadgeStyle.ValueFontSize, CardBadgeStyle.ValueOutline, null, false);
        }

        /// <summary>GM 命令框开关变化 ⇒ 按当前正/背面重跑一次显隐（提示性文字只在开时可见）。</summary>
        private void OnCardTextVisibilityChanged()
        {
            if (!GodotObject.IsInstanceValid(this)) return;
            SetFace(IsFaceUp);
        }

        private void CancelPendingArt()
        {
            if (_artCallback != null) CardArtStore.Unsubscribe(_pendingArtPath, _artCallback);
            _pendingArtPath = null;
            _artCallback = null;
        }

        internal void ResetForHandPool()
        {
            CardPreviewBus.EndHover(this);
            CardMoveAnim.Cancel(this);
            ClearMoveFrom();
            MoveDelay = 0;
            CancelFlip();
            FinishArtInvert();
            SnapRotation();
            _hoverTarget = 0;
            _hoverGlow = false;
            RefreshGlow();
            _hoverT = 0;
            _hoverScaleApplied = _hoverZSaved = false;
            FreezeSmoothMove = PinnedTargetPosition = StackedMode = CanDrag = false;
            RestOwner = null;
            RestCenterLocal = null;
            RestRotationDeg = float.NaN;
            Position = _targetPosition = Vector2.Zero;
            SetRestVisualScale(1f);
            ResetCollapseScale();
            ResetVisualScale();
            ChoiceChanged = null;
            _sharedChoice = Rim.None;
            _stackMark = default;
            _gridCandidate = _combatCandidate = _guardLocked = false;
            SetSelected(false);
            SetCue(default);
            SetActivatableHighlight(false);
            SetSelectableHighlight(false);
            SetPickedHighlight(false);
            SetTargetHighlight(false);
            OpenCovertAction = null;
            _covertTap = null;
            PaidRevealDenied = null;
            SetPaidRevealBlocked(false);
            ClearDamageDisplay();
            SetMask(null);
            Modulate = Colors.White;
            ZIndex = 0;
        }

        public override void _EnterTree()
        {
            if (!_deckBackOnly) CardTextVisibility.Changed += OnCardTextVisibilityChanged;
            // 短暂移出树再挂回时恢复订阅，仍使用同一下载。
            if (_pendingArtPath != null && _artCallback != null)
            {
                CardArtStore.Unsubscribe(_pendingArtPath, _artCallback);
                CardArtStore.Request(_pendingArtPath, _artCallback);
            }
        }

        public override void _ExitTree()
        {
            WakeMotion();
            if (_artCallback != null) CardArtStore.Unsubscribe(_pendingArtPath, _artCallback);
            if (_deckBackOnly) return;
            CardTextVisibility.Changed -= OnCardTextVisibilityChanged;
            // 【2026-11-06·A7 取证】飞行追踪没跑完就被销毁 ⇒ 打印已飞的帧与残距，
            // 这是"新快照重建把飞行打断"的直接证据（换区动画只播了前几十毫秒）。
            if (TraceFrames > 0)
            {
                GD.Print($"[动画][追踪中断] uid={Instance?.UID} node={GetInstanceId()} "
                    + $"剩余帧={TraceFrames} 序列=[{_traceBuf}]");
                TraceFrames = 0;
            }
        }

        public void SetFace(bool isFaceUp)
        {
            IsFaceUp = isFaceUp;
            if (!_flipping) ApplyFaceVisual(isFaceUp);
            else if (Instance?.IsHidden == true) CancelFlip();
        }

        /// <summary>
        /// 只改**渲染面**（正/反贴图与数值标签），不动 `IsFaceUp`。
        ///
        /// 【2026-11-03·M0·翻面动画】为什么必须拆开：
        /// 翻面动画的前半段要把**画面**拨回"旧面"，但 `IsFaceUp` 从新快照落地那一刻就该是**新值** ——
        /// 否则任何"快照落地后断言朝向已更新"的地方（如 `ChoiceWindowContractsTests` 的
        /// "现身之后同一张卡必须翻成正面"）都会在动画中途读到旧值而超时。
        /// 语义上：`IsFaceUp` = **权威朝向**（快照投影结果），视觉表现允许短暂落后一个动画时长。
        /// </summary>
        private void ApplyFaceVisual(bool isFaceUp)
        {
            if (_frontface != null) _frontface.Visible = isFaceUp;
            if (_backface != null) _backface.Visible = !isFaceUp;
#if GODOT_WEB
            UpdateArtFallback(isFaceUp);
#endif

            // 【2026-10-20·用户口径】分两类：
            //  · **提示性文字**（实例ID/类别/子类型/领域）= 与印刷卡图重复的说明 ⇒ 默认隐藏，只有打开 GM 命令框才显示；
            //  · **数值**（费用/调/战/势/防）= 印刷卡图上没有当前值（含效果修正），必须常显，走角标风格。
            bool hint = isFaceUp && CardTextVisibility.ShowHintText;
#if GODOT_WEB
            if (hint && _hintDirty) RefreshHintText();
#endif
            if (_instanceIdLabel != null) _instanceIdLabel.Visible = hint;
            if (_categoryLabel != null) _categoryLabel.Visible = hint;
            if (_subCategoriesLabel != null) _subCategoriesLabel.Visible = hint;
            if (_magicDomainsLabel != null) _magicDomainsLabel.Visible = hint;

            // 战场牌显示框内数值，悬浮镜像保留原先按区域显示标签的规则。
            if (_plate != null) _plate.Visible = isFaceUp;
            if (!KeepPrintedFace && GetNodeOrNull<BattleCounters>("__CardCounters") is { } counters) counters.Visible = isFaceUp;
            bool stats = KeepPrintedFace && isFaceUp && _instance != null && ZoneShowsStatValues(_instance.CurrentZone);
            if (_costLabel != null) _costLabel.Visible = KeepPrintedFace && isFaceUp && _instance?.PlayerTemplate?.IsTaskArea != true;
            if (_investigationLabel != null) _investigationLabel.Visible = stats;
            if (_combatLabel != null) _combatLabel.Visible = stats;
            if (_powerLabel != null) _powerLabel.Visible = stats;
            if (_defenseLabel != null) _defenseLabel.Visible = stats;
            if (_cardImage != null) _cardImage.Visible = isFaceUp;
        }

        /// <summary>
        /// 【2026-10-20·用户口径】卡面"调 X / 战 X / 势 X / 防 X"**只在争夺区与附属/封印区显示**。
        /// 判据用卡实例的**逻辑区域**（不是 UI 所在容器）：附属/封印卡在 UI 上可能挂在宿主里、
        /// 或被折叠成宿主角标，但它的 `CurrentZone` 恒为 `AttachedZone`/`SealedZone`。
        /// 手续费（费用）不在此列 —— 费用是"打出前就要看"的数值，任何区域都显示。
        /// </summary>
        public static bool ZoneShowsStatValues(CardZone zone)
            => zone == CardZone.AreaZone
            || zone == CardZone.AttachedZone
            || zone == CardZone.SealedZone;

        public void CancelDrag()
        {
            if (_isDragging)
            {
                _isDragging = false;
                if (!UsesHandTargetArrow)
                {
                    ZIndex = 0;
                    TargetPosition = _initialGlobalPosition;
                }
                GD.Print($"[CardUI] 拖拽取消");
            }
        }

        public void SetSelected(bool selected)
        {
            IsSelected = selected;
            RefreshGlow();
        }

        /// <summary>横置表现：绕中心旋转 90°，逻辑尺寸保持 100x140 不变。
        /// 这样 Frontface 等子节点会随父节点一起旋转，视觉上从 100x140 变为 140x100。
        /// 同时保持视觉中心不变，使 GetGlobalRect() 直接等于真实视觉包围盒，
        /// 从而彻底解决命中范围、高亮边框与 UI 表现不一致的问题。</summary>
        public bool IsTapped { get; private set; } = false;

        /// <summary>
        /// 【转变·2026-11-09 用户口径】"转变后 UI 上卡**倒过来**"——180° 倒置标记。
        ///
        /// 【2026-11-26 用户口径修正】**只倒卡图，不倒卡体**：转变卡上除卡图以外的元素
        /// （附属区/封印区的悬浮按钮、卡上标志、调查/战斗/势力数值、费用/名称文字）
        /// 都必须保持正立可读。故 180° 落在 `Frontface`/`Backface` 两个卡图节点上
        /// （`ApplyArtInvertedPose`），卡体只承担横置 90°（`PrepareTappedRotation`）。
        /// 这样还额外兑现了一条副作用：卡体的排版角度与枢轴补偿公式**完全不必改**
        /// （`pivot − R·pivot` 项在 0°/90° 上早就被验证过，"横置卡整体偏移"那类问题不会复发）。
        ///
        /// 由 `ArenaOl.SetupCardUI` 按 `inst.IsTransformed` 同步，UI 自己不判断"是否转变"。
        /// </summary>
        public bool IsInverted { get; private set; } = false;

        /// <summary>卡图节点当前的倒置角（**目标**值 0 / 180）。**测试判据**：headless 下卡图不渲染，
        /// 只有这个字段能证明"倒置真的落在卡图上、且没有落到卡体上"。</summary>
        public float ArtRotationDeg => _artRotationDeg;
        private float _artRotationDeg;

        /// <summary>
        /// 【转变·2026-11-27 真机取证】**屏幕上真正那张卡面**节点的实时角度（过渡中会停在 0…180 之间）。
        ///
        /// 为什么不再固定读 `Frontface`：真机渲染探针（`InvertProbe`，两张卡图贴在两个节点上）
        /// 证明画面里显示的是 **`CardImage`**，`Frontface` 有 `Texture`、`Visible=true` 却不落在绘制层；
        /// 而且它缺 `expand_mode`，rect 被纹理原始尺寸撑成 400×560（卡体只有 140×196）。
        /// 早先只转 `Frontface`/`Backface` ⇒ 玩家看到的卡图完全不动（"无动画 + 不倒置"同一根因）。
        /// </summary>
        public float ArtNodeRotationDeg => VisibleArtNode() is { } art ? art.RotationDegrees : _artRotationDeg;

        /// <summary>当前**可见**的卡面节点：正面＝`CardImage`（真机实测的绘制层），背面＝`Backface`。
        /// `Frontface` 只作兜底（Web/未来启用时可能换层），不代表真机就一定画它。</summary>
        private TextureRect VisibleArtNode()
        {
            if (_cardImage != null && GodotObject.IsInstanceValid(_cardImage) && _cardImage.Visible) return _cardImage;
            if (_backface != null && GodotObject.IsInstanceValid(_backface) && _backface.Visible) return _backface;
            if (_frontface != null && GodotObject.IsInstanceValid(_frontface) && _frontface.Visible) return _frontface;
            return null;
        }

        /// <summary>
        /// 【转变·2026-11-27】**倒置要落到每一个卡面节点上**，不能只认一个。
        ///
        /// 三个节点的角色（真机取证后的分工）：
        ///  · `CardImage` —— 正面实际绘制层（`ApplyFaceVisual` 里 `Visible=isFaceUp`），**必须转**；
        ///  · `Backface`  —— 背面实际绘制层，翻面后仍要倒着（转变面朝下时同样成立）；
        ///  · `Frontface` —— 有图但不在绘制层，保留照转，避免哪天换层又静默失效。
        /// 漏掉 `CardImage` 就是用户报的"卡图没有旋转"。
        /// </summary>
        private void ForEachArtNode(System.Action<TextureRect> apply)
        {
            if (apply == null) return;
            apply(_cardImage);
            apply(_frontface);
            apply(_backface);
        }

        /// <summary>
        /// 【转变·2026-11-27 用户线上口径】"转变有一个很明显的卡牌转动动画，不希望它消失"。
        ///
        /// 上一版为了"卡上其它元素不倒置"把 180° 从卡体挪到卡图后改成了**瞬置**，动画因此消失。
        /// 现在仍然**只转卡图**（卡体 0°，附属/封印区按钮、标志、数值全都正立），
        /// 但卡图从 0 → 180 走一段过渡——卡图占满整卡，观感与原来"整卡转 180°"一致。
        ///
        /// **不用 Tween**（2026-11-27 修正）：本工程全仓无动画系统，`CardMoveAnim` 的类注释已写明理由
        /// （wasm 上每次重建 100+ 张卡各建一条 Tween 是纯 churn，且旧节点 `QueueFree` 后回调必丢）。
        /// 转变恰恰**每次都伴随一次全量重建**（`RebuildAreaZoneCards` 每份快照 `Instantiate` 新节点），
        /// 建在旧节点上的 Tween 在下一份快照就被丢掉了 —— 这就是"动画依然没有显示"的直接原因。
        /// 现在与横置旋转（`StepTappedRotation`）同款：自己的 `_Process` 每帧插值，跨重建由
        /// `CardPose.Inverted` 接续（见 `CardMoveAnim.ApplyAll`）。
        /// </summary>
        private const float ArtInvertSpeed = 0.11f;   // 与 `ReturnSpeed` 同一手速（帧率无关的指数收敛）

        /// <summary>卡图倒置当前角／目标角／是否在过渡中。</summary>
        private float _artDegCurrent;
        private float _artDegTarget;
        private bool _artRotActive;

        /// <summary>
        /// 【转变·2026-11-27】把倒置落到**卡图节点**上（绕自身中心转 180°，位置不变）。
        ///
        /// 为什么绕自身中心：`Frontface` 是 full-rect 锚点的 TextureRect，尺寸随卡体变化；
        /// 若用默认 `PivotOffset = 0` 旋转，卡图会整体飞到卡外。每次重排（`Resized`）都重算一次，
        /// 免得卡体尺寸变化后枢轴停在旧中心（资产区 0.714 缩放走的是 `Scale`，不改 Size，故不触发）。
        /// </summary>
        private void ApplyArtInvertedPose()
        {
            float deg = IsInverted ? 180f : 0f;
            _artRotationDeg = deg;
            _artDegCurrent = deg;
            _artDegTarget = deg;
            _artRotActive = false;
            ForEachArtNode(art => ApplyArtDegreesRaw(art, deg));
        }

        /// <summary>
        /// 【转变·2026-11-27】**跨重建接续**：从旧姿态的卡图角过渡到当前目标角。
        /// 与 `BeginTappedRotationFrom`（横置）/ `CardFlipAnim`（翻面）同一条范式 ——
        /// 新节点由 `SetupCardUI` 直接按新状态建出来，所谓"动画"就是先把它拨回**旧角**再插值过去。
        /// 两条路径：角度没变（普通重建）/ 不可动画环境 ⇒ 直接落位，绝不凭空转一圈。
        /// </summary>
        public void BeginArtInvertFrom(float fromDeg)
        {
            float target = IsInverted ? 180f : 0f;
            if (!CanRotateAnimate() || Mathf.IsEqualApprox(fromDeg, target))
            {
                ApplyArtInvertedPose();
                return;
            }
            _artRotationDeg = target;
            _artDegCurrent = fromDeg;
            _artDegTarget = target;
            ForEachArtNode(art => ApplyArtDegreesRaw(art, fromDeg));
            WakeMotion();
            _artRotActive = true;
        }

        /// <summary>每帧插值（排在 `StepTappedRotation` 之后；它只写卡图节点，不参与卡体角度）。</summary>
        private void StepArtInvert(float delta)
        {
            if (!_artRotActive) return;
            float a = Mathf.Lerp(_artDegCurrent, _artDegTarget, CardMoveAnim.StepFactor(ArtInvertSpeed, delta));
            if (Mathf.Abs(a - _artDegTarget) < 0.5f) { a = _artDegTarget; _artRotActive = false; }
            _artDegCurrent = a;
            ForEachArtNode(art => ApplyArtDegreesRaw(art, a));
        }

        /// <summary>立刻落到当前目标角（冻结/拖拽/被打断时用，不让卡图永久停在中间角）。</summary>
        private void FinishArtInvert()
        {
            if (!_artRotActive) return;
            _artRotActive = false;
            _artDegCurrent = _artDegTarget;
            ForEachArtNode(art => ApplyArtDegreesRaw(art, _artDegTarget));
        }

        private static void ApplyArtDegreesRaw(TextureRect art, float deg)
        {
            if (art == null || !GodotObject.IsInstanceValid(art)) return;
            art.PivotOffset = art.Size / 2f;
            art.RotationDegrees = deg;
        }

        /// <summary>`Resized` 回调：**只重算枢轴、不动角度**。
        /// 若这里顺手把角度写回目标值，转变过渡中途遇到一次重排就会被瞬间掐断（动画"闪一下没了"）。</summary>
        private void SyncArtPivots()
        {
            ForEachArtNode(art =>
            {
                if (art != null && GodotObject.IsInstanceValid(art))
                    art.PivotOffset = art.Size / 2f;
            });
        }

        /// <summary>设置倒置（转变）标记。**只改标记 + 落位**，过渡由跨重建接续驱动
        /// （`CardMoveAnim.ApplyAll` → `BeginArtInvertFrom`）；卡体角度只由排版按横置 90° 写。
        ///
        /// 为什么不在这里播：`ArenaOl.SetupCardUI` 是统一收口，而争夺区**每份快照都重建节点**
        /// （`RebuildAreaZoneCards` 里 `Instantiate`），于是"首次"永远是新节点 —— 在这里播等于永不播。</summary>
        public void SetInverted(bool inverted)
        {
            if (IsInverted == inverted) return;
            IsInverted = inverted;
            ApplyArtInvertedPose();
            QueueRedraw();
        }

        /// <summary>
        /// 设置横置标记。横置的【视觉旋转与定位】由 Arena.ArrangeAllCards → PlaceCardInContainer 统一负责
        /// （它会按 card.IsTapped 设置 RotationDegrees 并按旋转后的视觉宽度排布），此处只维护 IsTapped 标记，
        /// 避免与布局逻辑"双重控制"同一张卡的位置导致横置卡飞出可见区。
        /// </summary>
        public void SetTapped(bool tapped)
        {
            if (IsTapped == tapped) return;   // 状态未变无需处理，避免重复偏移
            IsTapped = tapped;

            QueueRedraw();   // 横置状态改变后重绘，确保伤害高亮边框跟随

            EmitSignal(SignalName.TappedChanged, this, tapped);

            GD.Print($"[CardUI] {_instance?.PlayerTemplate?.CardName} 横置表现 = {tapped}");
        }

        /// <summary>拖拽打出时，对合法目标卡做半透明高亮（拖拽结束/离开时清除）。</summary>
        private bool _targetHighlight = false;

        /// <summary>
        /// 【L2 呈现契约·2026-10-29】当前是否处于"可取目标"高亮态（只读）。
        ///
        /// 为什么要有这个属性：headless 里没有渲染，断言"场上高亮生效"原先只能读 `Modulate`——
        /// 那是渲染副产物（有人改配色就假红，有人别处设了 Modulate 就假绿），不能当判据。
        /// 这个属性读的是**意图字段本身**，与 `SetTargetHighlight` 同源，才是该守的契约。
        /// </summary>
        public bool IsTargetHighlighted => _targetHighlight;

        internal System.Func<CardUI, bool> OpenCovertAction;
        private Vector2? _covertTap;
        internal System.Action<CardUI> PaidRevealDenied;
        private bool _paidRevealBlocked;

        public void SetPaidRevealBlocked(bool blocked)
        {
            if (_paidRevealBlocked == blocked) return;
            _paidRevealBlocked = blocked;
            if (_backface != null)
                _backface.Modulate = blocked ? new Color(0.55f, 0.55f, 0.55f) : Colors.White;
        }

        private CardGlow _glow;
        private StackMark _stackMark;
        private bool _gridCandidate, _hoverGlow, _combatCandidate, _guardLocked, _traumaOnly;
        private Rim _action, _sharedChoice;
        internal System.Action<CardUI,Rim> ChoiceChanged;
        private Rim _publishedChoice;
        internal Rim Choice => _publishedChoice;
        internal void ShareChoice(Rim mode)
        {
            if (mode == _sharedChoice) return;
            _sharedChoice = mode;
            RefreshGlow();
        }
        internal void SetMirrorHover(bool hover)
        {
            _hoverGlow = hover;
            RefreshGlow();
        }
        private TraumaCrack _crack;
        internal void PulseShield(int seat)
        {
            if (_cue.Has(Trait.Shield) && Instance?.ControllerId != seat) _glow?.Pulse(Trait.Shield);
        }
        private CardCue _cue;
        private bool _projectedActions;
        internal void SetCue(CardCue cue,bool projectedActions = false)
        {
            if (_cue == cue && _projectedActions == projectedActions) return;
            _projectedActions = projectedActions;
            _cue = cue;
            RefreshGlow();
        }
        internal void SetStackMark(StackMark mark) { if (_stackMark == mark) return; _stackMark = mark; RefreshGlow(); }
        internal void SetGridCandidate(bool on) { if (_gridCandidate == on) return; _gridCandidate = on; RefreshGlow(); }
        internal void SetCombatCandidate(bool on, bool locked)
        {
            if ((_combatCandidate,_guardLocked) == (on,locked)) return;
            (_combatCandidate,_guardLocked) = (on,locked);
            RefreshGlow();
        }
        private void RefreshGlow()
        {
            var mode = _showDamageHighlight ? (_traumaOnly ? Rim.Trauma : Rim.Damage)
                : _showPickedHighlight || IsSelected ? Rim.Pick
                : _targetHighlight || _showSelectableHighlight || _combatCandidate ? Rim.Target
                : _gridCandidate ? Rim.Grid : _action;
            if (mode != _publishedChoice)
            {
                _publishedChoice = mode;
                ChoiceChanged?.Invoke(this,mode);
            }
            if (_sharedChoice > mode) mode = _sharedChoice;
            CardGlow.Apply(this,ref _glow,mode,_stackMark,_hoverGlow,_showActivateHighlight && !_projectedActions,_guardLocked,cue:_cue);
        }

        public void SetTargetHighlight(bool on)
        {
            if (_targetHighlight == on) return;
            _targetHighlight = on;
            RefreshGlow();
        }

        // 卡牌基础尺寸：唯一真源在 CardLayoutHelper（禁止在此写死数字）
        private const float CARD_WIDTH = CardLayoutHelper.CARD_WIDTH;
        private const float CARD_HEIGHT = CardLayoutHelper.CARD_HEIGHT;

        public void SetMask(Color? maskColor)
        {
            var next = maskColor is Color c ? (c.B > c.G ? Rim.Covert : Rim.Asset) : Rim.None;
            if (_action == next) return;
            _action = next;
            RefreshGlow();
        }
        public bool MaskVisible => _action != Rim.None;

        /// <summary>获取真实视觉包围盒（旋转后的 AABB）。
        /// Godot 的 GetGlobalRect() 返回的是 Rect2(transform.origin, scale*size)，
        /// 不会随旋转而真正包围视觉区域；因此这里手动计算四个顶点的全局 AABB。</summary>
        public Rect2 GetVisualGlobalRect() => CardLayoutHelper.VisualGlobalRect(this);

        /// <summary>命中检测基于本地未旋转的 Size 矩形。
        /// _HasPoint 传入的 point 是本地坐标，因此用本地 Rect 判断即可；
        /// 父节点/全局输入请使用 GetVisualGlobalRect()。</summary>
        public override bool _HasPoint(Vector2 point)
        {
            return new Rect2(Vector2.Zero, Size).HasPoint(point);
        }

        public override void _Draw()
        {
            base._Draw();
            if (_deckBackOnly)
            {
                if (_cachedBackTexture != null)
                    DrawTextureRect(_cachedBackTexture, new Rect2(Vector2.Zero, Size), false);
                return;
            }

        }

        /// <summary>选目标（触发/行动效果）可选目标黄色高光边框。由协调器在弹出选目标窗口时按合法集切换，选完后清除。</summary>
        public void SetSelectableHighlight(bool on)
        {
            if (_showSelectableHighlight == on) return;
            _showSelectableHighlight = on;
            RefreshGlow();
        }
        private bool _showSelectableHighlight = false;

        /// <summary>
        /// 【选卡/找卡 UI 优化·批次 2】选择窗内"已选中"绿色高光（`CardPickWindow.SelectByUid` 驱动）。
        /// 与选目标黄框（<see cref="SetSelectableHighlight"/>）、激活绿框（<see cref="SetActivatableHighlight"/>）
        /// 是三套独立标志：前者＝"可被点选"，本项＝"已经在窗内被选中、等待确认"。
        /// </summary>
        public void SetPickedHighlight(bool on)
        {
            if (_showPickedHighlight == on) return;
            _showPickedHighlight = on;
            RefreshGlow();
        }
        private bool _showPickedHighlight = false;

        /// <summary>可发动激活高亮边框（D9）。由 Arena 在优先权变化时根据可发动性切换。</summary>
        public void SetActivatableHighlight(bool on)
        {
            CanActivate = on;
            if (_showActivateHighlight == on) return;
            _showActivateHighlight = on;
            RefreshGlow();
        }
        private bool _showActivateHighlight = false;

        // ---------- 战斗对抗：伤害分配显示 ----------
        private bool _showDamageHighlight;
        private Tween _amountTween;
        private int _lastAmount;
        private StyleBoxFlat _allocationStyle;

        internal void LayoutAllocation()
        {
            var label = _damageAllocationLabel;
            if (label == null || !label.Visible) return;
            float height = Size.Y*Mathf.Abs(Mathf.Cos(Rotation))+Size.X*Mathf.Abs(Mathf.Sin(Rotation));
            label.Size = label.GetMinimumSize();
            label.PivotOffset = label.Size/2;
            label.Rotation = -Rotation;
            label.Position = Size/2 - label.Size/2 + new Vector2(0,-height/2-5-label.Size.Y/2).Rotated(-Rotation);
        }
        internal void RejectAllocation()
        {
            if (_glow == null || !CardGlow.Motion || !IsInsideTree()) return;
            _glow.Reject();
        }



        /// <summary>显示分配伤害数字（战斗对抗窗口调用）。amount<=0 时隐藏。文本为"分配伤害X点"。</summary>
        public void SetDamageAllocation(int amount)
        {
            // 【LC·创伤 N·2026-11-07】旧签名的行为**逐字不变**：只设伤害、不涉创伤。
            SetAllocationDisplay(amount, 0);
        }

        /// <summary>
        /// 【LC·创伤 N·2026-11-07】战斗对抗分配的**双笔显示**（伤害 ＋ 创伤）。
        /// 用户口径："被分配目标原本卡面上的『被分配x点伤害』，**如果有创伤被分配则增加一行『被分配X点创伤』**"
        /// ⇒ 复用同一个 Label 的多行文本（不为创伤新开场景节点，卡场景有多份、加节点会漏）。
        /// 文本口径：
        ///  · 只有伤害（或创伤为 0）⇒ `分配伤害N点` —— 与旧行为**逐字相同**；
        ///  · 只有创伤 ⇒ `分配创伤M点`；
        ///  · 两笔都有 ⇒ 两行。
        /// 高亮：任意一笔 &gt; 0 即高亮。
        /// </summary>
        public void SetAllocationDisplay(int damage, int trauma, string extraLine = null)
        {
            if (_damageAllocationLabel == null) return;
            if (trauma > 0 && _crack == null)
            {
                _crack = new TraumaCrack { MouseFilter = MouseFilterEnum.Ignore };
                _damageAllocationLabel.AddChild(_crack);
            }
            if (_crack != null)
            {
                _crack.Visible = trauma > 0;
                _crack.Position = new Vector2(-6,13 + (damage > 0 ? _damageAllocationLabel.GetLineHeight()+3 : 0));
            }
            if (damage <= 0 && trauma <= 0 && string.IsNullOrEmpty(extraLine))
            {
                if (_damageAllocationLabel.Visible)
                {
                    _damageAllocationLabel.Text = "";
                    _damageAllocationLabel.Visible = false;
                }
                _lastAmount = 0;
                SetDamageHighlight(false);
                return;
            }
            var lines = new System.Collections.Generic.List<string>(3);
            if (damage > 0) lines.Add($"分配伤害{damage}点");
            if (trauma > 0) lines.Add($"分配创伤{trauma}点");
            // 【LC·护卫 N·2026-11-07】第三行：护卫提示（"护卫2（已 1/2）"）。
            // 缺省 null ⇒ 与旧行为**逐字相同**（纯加）。
            if (!string.IsNullOrEmpty(extraLine)) lines.Add(extraLine);
            _damageAllocationLabel.Text = string.Join("\n", lines);
            _damageAllocationLabel.Visible = true;
            // 固定卡顶为底边，多行向上延展；统计浮层不受卡牌自身/邻卡层序遮挡。
            _damageAllocationLabel.ZAsRelative = false;
            _damageAllocationLabel.ZIndex = Layers.StatsLabel;
            _damageAllocationLabel.MouseFilter = MouseFilterEnum.Ignore;
            if (_allocationStyle == null)
            {
                _allocationStyle = new StyleBoxFlat { BgColor = new Color("101622f2") };
                _allocationStyle.SetContentMarginAll(4);
                _allocationStyle.SetBorderWidthAll(1);
                _allocationStyle.SetCornerRadiusAll(4);
                _damageAllocationLabel.AddThemeStyleboxOverride("normal",_allocationStyle);
                _damageAllocationLabel.AddThemeFontSizeOverride("font_size",12);
                _damageAllocationLabel.HorizontalAlignment = HorizontalAlignment.Center;
            }
            _allocationStyle.BorderColor = damage > 0 ? CardGlow.Red : trauma > 0 ? CardGlow.Rose : CardGlow.Gold;
            LayoutAllocation();
            int amount = damage+trauma;
            _amountTween?.Kill();
            _damageAllocationLabel.Scale = Vector2.One;
            if (amount != _lastAmount && CardGlow.Motion && IsInsideTree())
            {
                _damageAllocationLabel.Scale = Vector2.One*(amount > _lastAmount ? 1.16f : .88f);
                _amountTween = CreateTween();
                _amountTween.TweenMethod(Callable.From<float>(factor => _damageAllocationLabel.Scale = Vector2.One*factor),
                    _damageAllocationLabel.Scale.X,1f,.16);
            }
            _lastAmount = amount;
            _traumaOnly = damage == 0 && trauma > 0;
            SetDamageHighlight(damage > 0 || trauma > 0);
            RefreshGlow();
        }

        /// <summary>已分配伤害的红色高亮边框（由 _Draw 绘制，确保与旋转后的视觉区域严格重合）。</summary>
        public void SetDamageHighlight(bool on)
        {
            if (_showDamageHighlight == on) return;
            _showDamageHighlight = on;
            RefreshGlow();
        }

        /// <summary>清除战斗对抗的伤害显示（数字 + 高亮边框），窗口关闭/清空时调用。</summary>
        public void ClearDamageDisplay()
        {
            SetCombatCandidate(false,false);
            SetAllocationDisplay(0, 0);   // 【LC·创伤 N】伤害与创伤一起清（旧行为＝只清伤害，逐字一致）
            SetDamageHighlight(false);
        }

        /// <summary>
        /// 【测试观测口·批5·2026-11-12】卡面「子类型：人类/法师」标签的**当前文字**。
        ///
        /// 为什么需要它：这条文字属"提示性文字"，默认 `Visible=false`（只有打开 GM 命令框才显示），
        /// 所以用户"看得见"它的唯一途径就是按 `~`。而它的 `Text` **只在建节点 / `RefreshStats` 时写**，
        /// 分区重建一被签名跳过就永久停在旧值 ⇒ 必须有一个口子能直接读到它，否则这类
        /// "签名漏项"缺陷在 headless 下完全不可观测（节点几何、可见性全都正常）。
        /// 生产代码不读它。
        /// </summary>
#if !GODOT_WEB
        internal int SetupCountForTest { get; private set; }
#endif
        internal string SubCategoryTextForTest => _subCategoriesLabel?.Text ?? "";

        // ============================================================
        // 辅助
        // ============================================================
        /// <summary>刷新子类型标签，格式如"子类型：鸟/魔宠"。
        /// 静态模板子类型按原顺序在前，运行时授予的子类型（如 JC030 的"吸血鬼"）追加在末尾去重显示。
        /// 【P3·K4】被"改写掉"的子类别（JC036 初拥把人类改成吸血鬼）**不显示**——与 `HasSubCategory` 同解。</summary>
#if GODOT_WEB
        private bool _hintDirty;
        private void RefreshHintText()
        {
            if (_instance == null) return;
            if (_instanceIdLabel != null) _instanceIdLabel.Text = _instance.UID;
            if (_categoryLabel != null) _categoryLabel.Text = CategoryText(_instance.EffectiveCategoryFlag);
            RefreshSubCategoriesLabel();
            RefreshMagicDomainsLabel();
            _hintDirty = false;
        }
#endif

        private void RefreshSubCategoriesLabel()
        {
            if (_subCategoriesLabel == null || _instance == null) return;
            var template = _instance.PlayerTemplate;
            if (template == null) { _subCategoriesLabel.Text = ""; return; }
            // 静态顺序优先，运行时授予追加在末尾（去重），保证展示稳定且与模板顺序一致
            var ordered = new List<string>();
            foreach (var s in template.SubCategories)
                if (_instance.HasSubCategory(s)) ordered.Add(s);       // 跳过被"改写掉"的模板固有类别
            foreach (var s in _instance.EffectiveSubCategories)
                if (!ordered.Contains(s)) ordered.Add(s);
            _subCategoriesLabel.Text = ordered.Count > 0 ? $"子类型：{string.Join("/", ordered)}" : "";
        }

        /// <summary>刷新魔法领域标签，格式如"领域：心灵"。
        /// 显示实例当前 MagicDomains（模板固有 + JC060 光环运行时授予，如"心"=心灵领域）。
        /// 复用 Arena.Layout.DomainCn 的中文映射保持一致。</summary>
        private void RefreshMagicDomainsLabel()
        {
            if (_magicDomainsLabel == null || _instance == null) return;
            var domains = _instance.MagicDomains;
            if (domains == null || domains.Count == 0) { _magicDomainsLabel.Text = ""; return; }
            var names = domains.Select(d => ArenaTexts.DomainCn.TryGetValue(d, out var cn) ? cn : d.ToString());
            _magicDomainsLabel.Text = $"领域：{string.Join("/", names)}";
        }

        /// <summary>类别枚举（单一身份位）→ 中文名（与 DeckBuilder.CategoryCn 同解，保持全项目口径一致）。</summary>
        private static readonly Dictionary<CardCategory, string> CategoryCn = new Dictionary<CardCategory, string>
        {
            { CardCategory.Character, "角色" }, { CardCategory.Sorcery, "事务" }, { CardCategory.Attachment, "附属" },
            { CardCategory.Quest, "任务" }, { CardCategory.Land, "地区" }, { CardCategory.Token, "指示物" },
        };
        /// <summary>类别位掩码 → 中文串（按枚举定义顺序展开；只取"单一位"基础类别，复合组合用"/"连接）。
        /// 【2026-10-31】改为 `public`：悬浮浮层（`CardHoverPreview`）的"测试信息"也要用同一份映射，
        /// 免得多处各自维护一张类别表导致文案漂移。</summary>
        public static string CategoryText(CardCategory flag)
        {
            if (flag == CardCategory.None) return "无";
            var parts = new List<string>();
            foreach (CardCategory v in System.Enum.GetValues(typeof(CardCategory)))
            {
                if (v == CardCategory.None) continue;
                if ((((int)v) & (((int)v) - 1)) != 0) continue;   // 单一位才算基础类别，复合组合跳过
                if ((flag & v) == 0) continue;
                parts.Add(CategoryCn.TryGetValue(v, out var cn) ? cn : v.ToString());
            }
            return parts.Count > 0 ? string.Join("/", parts) : flag.ToString();
        }

        private void ClearLabels()
        {
            if (_nameLabel != null) _nameLabel.Text = "";
            if (_costLabel != null) _costLabel.Text = "";
            if (_investigationLabel != null) _investigationLabel.Text = "";
            if (_subCategoriesLabel != null) _subCategoriesLabel.Text = "";
            if (_magicDomainsLabel != null) _magicDomainsLabel.Text = "";
            if (_instanceIdLabel != null) _instanceIdLabel.Text = "";
            if (_categoryLabel != null) _categoryLabel.Text = "";
            if (_combatLabel != null) _combatLabel.Text = "";
            if (_powerLabel != null) _powerLabel.Text = "";
            if (_defenseLabel != null) _defenseLabel.Text = "";
        }

        private void CheckExports()
        {
            if (_costLabel == null) GD.PrintErr("[CardUI] ❌ _costLabel 未绑定");
            if (_cardImage == null) GD.PrintErr("[CardUI] ❌ _cardImage 未绑定");
            if (_investigationLabel == null) GD.PrintErr("[CardUI] ❌ _investigationLabel 未绑定");
            if (_subCategoriesLabel == null) GD.PrintErr("[CardUI] ❌ _subCategoriesLabel 未绑定");
            if (_magicDomainsLabel == null) GD.PrintErr("[CardUI] ❌ _magicDomainsLabel 未绑定");
            if (_instanceIdLabel == null) GD.PrintErr("[CardUI] ❌ _instanceIdLabel 未绑定");
            if (_categoryLabel == null) GD.PrintErr("[CardUI] ❌ _categoryLabel 未绑定");
            if (_combatLabel == null) GD.PrintErr("[CardUI] ❌ _combatLabel 未绑定");
            if (_powerLabel == null) GD.PrintErr("[CardUI] ❌ _powerLabel 未绑定");
            if (_defenseLabel == null) GD.PrintErr("[CardUI] ❌ _defenseLabel 未绑定");
            if (_selectionHighlight == null) GD.PrintErr("[CardUI] ❌ _selectionHighlight 未绑定");
            if (_frontface == null) GD.PrintErr("[CardUI] ❌ _frontface 未绑定");
            if (_backface == null) GD.PrintErr("[CardUI] ❌ _backface 未绑定");
        }

        public void RefreshDamageDisplay()
        {
            if (_instance == null) return;
            // 例如：在卡牌上显示伤害数字（需在 CardUI 中添加伤害标签）
            // _damageLabel.Text = _instance.Damage > 0 ? $"⚔️{_instance.Damage}" : "";
        }

        /// <summary>
        /// 根据 UID 推断卡图目录。项目约定：
        /// - 玩家卡图片位于 res://Cards/Image/PlayerCards/{字母前缀}/
        /// - UID 格式为 "字母前缀+数字_卡名"，如 XG01_yinyaotanqiuzhe、JC005_liejieshu
        ///   其中目录名只取开头连续字母部分（XG / JC），不包含数字。
        /// </summary>
        public static string ResolveCardImagePath(string uid)
        {
            if (uid == CardArtPath.PublicCovertUid) return CardArtPath.CardBack;
            if (string.IsNullOrEmpty(uid))
                return "res://Cards/Image/PlayerCards/JC/unknown" + CardArtPath.Ext;

            // 【转变·2026-11-27 用户口径】形态卡（`ZHJZ065` 等）**不加载独立卡图**：ZH 图就是基础图旋转
            // 180° 的同一张，场上的转变视觉由卡图节点倒置表达（`ApplyArtInvertedPose`），
            // 预览由 `FlipH+FlipV` 表达。这里先归一成基础面 UID，与 `CardArtPath.ForPlayerForm` 同源；
            // 否则"预览贴基础图、场上贴 ZH 图"会各贴一张，且后者再转 180° 等于转回正立。
            uid = CardArtPath.BaseUid(uid);

            // 取 UID 开头的连续字母作为目录名
            // 【2026-10-12 Web 修复】原来用 System.Char.IsLetter——它属于 Unicode 类别判定，
            // 在魔改版 Web 运行时上会走全球化路径（同类事故：String.StartsWith(string) 直接让 wasm abort）。
            // 卡号前缀只可能是 A-Z/a-z，改用共享的 ASCII 序数判断：行为对全部真实卡号完全一致，
            // 且不触碰任何全球化代码。桌面端结果也完全相同（工程内 UID 无带音标/非拉丁字母者）。
            // 【形态卡·2026-11-26】目录判定收敛到 `CardArtPath.PlayerFolder`：`ZH…` 形态卡与基础面
            // **同目录**（`PlayerCards/JZ/ZHJZ065_….webp`）。此前这里按 UID 直接取前缀 ⇒ 拼出
            // 不存在的 `PlayerCards/ZHJZ/` ⇒ 转变后卡图空白（"JZ065 转变后卡图消失"）。
            string folder = CardArtPath.PlayerFolder(uid);

            // 首选：{folder}/{uid}.webp（与卡号同名；扩展名见 `CardArtPath.Ext`，A-1 已全量转 WebP）
            string exact = $"res://Cards/Image/PlayerCards/{folder}/{uid}{CardArtPath.Ext}";
            if (ResourceLoader.Exists(exact))
                return exact;

            // 兜底：实际文件名为 "{uid}_中文名.webp"，用 DirAccess 模糊匹配
            string dir = $"res://Cards/Image/PlayerCards/{folder}";
            using (var da = DirAccess.Open(dir))
            {
                if (da != null)
                {
                    da.ListDirBegin();
                    string f = da.GetNext();
                    while (!string.IsNullOrEmpty(f))
                    {
                        // 导出后目录列表里的图片名是 "xxx.webp.import"（编辑器下是 "xxx.webp"），先归一化再匹配，
                        // 否则这条兜底在导出包里永远命不中（症状：目录名≠UID 的卡在编辑器有图、打包后没图）。
                        if (!da.CurrentIsDir())
                        {
                            string fileName = Script.IO.ResourceDirScan.NormalizePackedName(f);
                            // 红线：Web 端不得走 Globalization ⇒ 一律 Ordinal（卡图扩展名恒小写、UID 恒 ASCII）。
                            if (fileName.EndsWith(CardArtPath.Ext, System.StringComparison.Ordinal)
                                && fileName.StartsWith(uid, System.StringComparison.Ordinal))
                            {
                                da.ListDirEnd();
                                return $"{dir}/{fileName}";
                            }
                        }
                        f = da.GetNext();
                    }
                    da.ListDirEnd();
                }
            }
            // 都找不到，返回首选路径（交给上层打印加载失败日志）
            return exact;
        }
    }
}
