using Godot;
using Script.Game.Entities;
using Script.Manager;
using System.Collections.Generic;

namespace Script.UI
{
    /// <summary>
    /// 【联机专用·战斗对抗窗口】与单机 `StrengthWindow` 的**视觉与操作完全一致**：
    /// 点击场上败方角色左键 +1 / 右键 -1、清空分配、剩余点数不足时禁用确认。
    ///
    /// 与单机版的差异（因此必须新建而不是复用）：
    ///  - **不做任何本地结算**：确认时把"预分配结果"交给 `OnConfirmed`（由 ArenaOl 封装成 ChoiceResult 上行），
    ///    真正的伤害由服务端在收到回包后统一结算；
    ///  - 合法承伤目标由 `IsLegalTarget` 注入判定（联机用服务端下发的合法目标集合，避免客户端复制规则）；
    ///  - 不持有 CardManager / CombatManager 等规则层依赖。
    ///
    /// 【LC·创伤 N·2026-11-07】新增"伤害 / 创伤"双池分配（用户口径见《原语需求-LC》§七）：
    ///  · 服务端下发 `TraumaCapacity`（＝获胜方参与战斗角色的「创伤 N」之和）> 0 时才启用本组控件；
    ///  · 带 −/＋ 的**转换点数**控件：把 T 点总点数划给创伤池（伤害池随之缩小）⇒ 两个池子加起来恒为 WIN；
    ///  · 一个**模式切换按钮**：伤害模式 ⇄ 创伤模式（点卡时分配到当前模式的池）；
    ///  · 自动切换：「伤害分完但创伤还有剩余」→ 自动进创伤模式；反之自动回伤害模式；
    ///  · 两池都分完才允许确认；`＋`/`−` 的可用性、确认键的可用性**一律走 `TraumaAllocationRule`**
    ///    （唯一判据实现，UI 不自己算条件 —— 那样负例就没有鉴别力）。
    /// </summary>
    [GlobalClass]
    public partial class OnlineStrengthWindow : Window
    {
        private void ReflowLayout()
        {
            if (_hintLabel == null || _clearButton == null) return;
            float left = 24, width = System.Math.Max(480, Size.X - 48);
            void Place(Control c, float y, float h)
            {
                if (c == null) return;
                c.Position = new Vector2(left, y);
                c.Size = new Vector2(width, System.Math.Max(h, c.GetMinimumSize().Y));
            }
            Place(_titleLabel, 20, 28);
            Place(_remainingLabel, 56, 28);
            Place(_hintLabel, 92, 24);
            float next = _hintLabel.Position.Y + System.Math.Max(_hintLabel.Size.Y, _hintLabel.GetMinimumSize().Y) + 12;
            Place(_traumaStatusLabel, next, 28);
            next += System.Math.Max(28, _traumaStatusLabel?.GetMinimumSize().Y ?? 0) + 8;
            if (_traumaBox != null) { _traumaBox.Position = new Vector2(left, next); _traumaBox.Size = new Vector2(220, 36); }
            if (_modeButton != null) { _modeButton.Position = new Vector2(left + 240, next); _modeButton.Size = new Vector2(220, 36); }
            next += 52;
            _clearButton.Position = new Vector2(left, next);
            _confirmButton.Position = new Vector2(left + width - _confirmButton.Size.X, next);
            MinSize = new Vector2I(540, (int)(next + System.Math.Max(_clearButton.Size.Y, _confirmButton.Size.Y) + 24));
            if (Size.Y < MinSize.Y) Size = new Vector2I(Size.X, MinSize.Y);
        }

        private Label _titleLabel;
        private Label _remainingLabel;
        private Label _hintLabel;
        private Button _clearButton;
        private Button _confirmButton;

        // ---- 【LC·创伤 N】转换控件（场景缺这组节点时全为 null ⇒ 自动退化成纯伤害分配＝旧行为）----
        private Control _traumaBox;        // 整组创伤控件（−/转换值/＋）的容器
        private Label _traumaStatusLabel;
        private Label _traumaConvertedLabel;
        private Button _traumaMinusButton;
        private Button _traumaPlusButton;
        private Button _modeButton;

        private int _winnerPlayer;
        private int _areaNo;
        private string _areaUid;
        private int _win;          // 本次获胜总点数（已含杀伤加成）
        private int _capacity;     // 创伤转换上限（＝获胜方参战角色的「创伤 N」之和）
        private int _converted;    // 已划转给创伤池的点数 T
        private bool _traumaMode;  // 当前点卡是分配到「创伤」池（true）还是「伤害」池（false）
        private bool _confirmed;

        // 窗口存活期间快照可重绑实例引用；同一张卡的分配身份以权威UID为准。
        private sealed class CardUidComparer : IEqualityComparer<CardInstance>
        {
            public bool Equals(CardInstance a, CardInstance b)
                => ReferenceEquals(a, b) || (a != null && b != null && a.UID == b.UID);
            public int GetHashCode(CardInstance c) => System.StringComparer.Ordinal.GetHashCode(c.UID);
        }
        private static readonly CardUidComparer AllocationIdentity = new CardUidComparer();
        private readonly Dictionary<CardInstance, int> _damage = new Dictionary<CardInstance, int>(AllocationIdentity);
        private readonly Dictionary<CardInstance, int> _trauma = new Dictionary<CardInstance, int>(AllocationIdentity);

        // ---- 【LC·护卫 N·2026-11-07】败方各合法承伤目标的「护卫 N」（uid → N；缺键＝无护卫）----
        private readonly Dictionary<string, int> _guardNeed = new Dictionary<string, int>();
        private readonly List<string> _targetUids = new List<string>();

        /// <summary>合法承伤目标判定（由 ArenaOl 用服务端下发的合法目标集合注入）。</summary>
        public System.Func<CardInstance, bool> IsLegalTarget { get; set; }

        /// <summary>按实例取主战场 CardUI（用于显示/清除分配数字）。</summary>
        public System.Func<string, CardUI> FindCardUI { get; set; }

        /// <summary>
        /// 确认回调：传入"实例 → 分配**伤害**点数"与"实例 → 分配**创伤**点数"（都只含 &gt; 0 的条目），
        /// 由调用方合并成 ChoiceResult 上行。两笔**并列**而非相加（同一张卡可以同时被分配伤害与创伤）。
        /// </summary>
        public System.Action<Dictionary<CardInstance, int>, Dictionary<CardInstance, int>> OnConfirmed { get; set; }

        public override void _Ready()
        {
            SizeChanged += ReflowLayout;
            _titleLabel = GetNodeOrNull<Label>("RootControl/TitleLabel");
            _remainingLabel = GetNodeOrNull<Label>("RootControl/RemainingLabel");
            _hintLabel = GetNodeOrNull<Label>("RootControl/HintLabel");
            _clearButton = GetNodeOrNull<Button>("RootControl/ClearButton");
            _confirmButton = GetNodeOrNull<Button>("RootControl/ConfirmButton");
            _traumaBox = GetNodeOrNull<Control>("RootControl/TraumaBox");
            _traumaStatusLabel = GetNodeOrNull<Label>("RootControl/TraumaStatusLabel");
            _traumaConvertedLabel = GetNodeOrNull<Label>("RootControl/TraumaBox/TraumaConvertedLabel");
            _traumaMinusButton = GetNodeOrNull<Button>("RootControl/TraumaBox/TraumaMinusButton");
            _traumaPlusButton = GetNodeOrNull<Button>("RootControl/TraumaBox/TraumaPlusButton");
            _modeButton = GetNodeOrNull<Button>("RootControl/ModeButton");

            if (_clearButton != null) _clearButton.Pressed += OnClearPressed;
            if (_confirmButton != null) _confirmButton.Pressed += OnConfirmPressed;
            if (_traumaMinusButton != null) _traumaMinusButton.Pressed += OnMinusTraumaPressed;
            if (_traumaPlusButton != null) _traumaPlusButton.Pressed += OnPlusTraumaPressed;
            if (_modeButton != null) _modeButton.Pressed += OnToggleModePressed;
        }

        /// <param name="traumaCapacity">【LC·创伤 N】可转换创伤上限；0 ＝ 不启用创伤控件（旧行为）。</param>
        public void Configure(int winnerPlayer, int totalDamage, string areaUid, int areaNo, int traumaCapacity = 0)
        {
            _winnerPlayer = winnerPlayer;
            _areaNo = areaNo;
            _areaUid = areaUid;
            _win = Mathf.Max(0, totalDamage);
            _capacity = Mathf.Max(0, traumaCapacity);
            // 初始转换点数＝min(总点数, 总创伤值)（用户口径："默认为总战斗伤害和总创伤值中最小的那个"）
            _converted = TraumaAllocationRule.DefaultConverted(_win, _capacity);
            _traumaMode = false;
            _confirmed = false;
            _damage.Clear();
            _trauma.Clear();
            if (_titleLabel != null) _titleLabel.Text = $"{areaNo}地区战斗对抗获胜";
            RefreshAll();
        }

        public int WinnerPlayer => _winnerPlayer;
        public string AreaUid => _areaUid;

        /// <summary>
        /// 【LC·护卫 N·2026-11-07】注入"与 OptionUids 同序的护卫 N"（服务端下发，客户端不重算）。
        /// 传空/全 0 ⇒ 无任何约束，行为与旧版逐字一致。
        /// </summary>
        public void SetGuardNeeds(List<string> uids, List<int> amounts)
        {
            foreach (var uid in _targetUids) FindCardUI?.Invoke(uid)?.ClearDamageDisplay();
            _guardNeed.Clear();
            _targetUids.Clear();
            if (uids == null) { RefreshAll(); return; }
            for (int i = 0; i < uids.Count; i++)
            {
                if (string.IsNullOrEmpty(uids[i])) continue;
                _targetUids.Add(uids[i]);
                int n = amounts != null && i < amounts.Count ? amounts[i] : 0;
                if (n > 0) _guardNeed[uids[i]] = n;
            }
            foreach (var uid in _guardNeed.Keys) RefreshCardDisplay(uid);
            RefreshAll();
        }

        /// <summary>该卡的护卫需求（0 ＝无护卫）。</summary>
        public bool CanPick(CardInstance card, bool undo)
            => card != null && IsLegalTarget?.Invoke(card) == true
                && (!undo || (_traumaMode ? _trauma : _damage).GetValueOrDefault(card, 0) > 0);

        /// <summary>把 `_damage` 投影成 uid → 已分配**伤害**（**只含伤害**：创伤不参与护卫判据）。</summary>
        private Dictionary<string, int> DamageByUid()
        {
            var d = new Dictionary<string, int>();
            foreach (var kv in _damage)
            {
                if (kv.Key?.UID == null || kv.Value <= 0) continue;
                d[kv.Key.UID] = d.GetValueOrDefault(kv.Key.UID, 0) + kv.Value;
            }
            return d;
        }

        /// <summary>还差多少点伤害才能解除护卫（0 ＝已全部填满或无护卫）。</summary>
        private int GuardRemaining()
            => GuardAllocationRule.RemainingRequired(_targetUids, _guardNeed, DamageByUid());

        /// <summary>主战场卡被点击时由 ArenaOl 调用。buttonIndex: 1=左键(+1)，2=右键(-1)。</summary>
        public bool TryAllocate(CardUI cardUI, int buttonIndex)
        {
            if (cardUI?.Instance == null) return false;
            var inst = cardUI.Instance;
            if (IsLegalTarget == null || !IsLegalTarget(inst)) return false;

            int delta = buttonIndex == 2 ? -1 : 1;
            // 【LC·护卫 N·2026-11-07】**只有「伤害」受护卫约束**（用户口径：创伤可以无视护卫分配），
            // 所以这里只在伤害池的「增加」方向拦；减少方向与创伤分配一律放行。
            if (!_traumaMode && delta > 0
                && !GuardAllocationRule.CanAssignDamage(_targetUids, _guardNeed, DamageByUid(), inst.UID ?? ""))
            {
                cardUI.RejectAllocation();
                return false;
            }
            // 【LC·创伤 N】点卡分配到"当前模式"的池子：伤害模式→伤害池，创伤模式→创伤池。
            var pool = _traumaMode ? _trauma : _damage;
            int left = _traumaMode ? TraumaLeft : DamageLeft;
            if (delta < 0)
            {
                if (pool.GetValueOrDefault(inst, 0) <= 0) return false;
            }
            else if (left <= 0) return false;

            pool[inst] = pool.GetValueOrDefault(inst, 0) + delta;
            if (pool[inst] <= 0) pool.Remove(inst);      // 归零就删键，避免"0 分配的卡"参与并集
            RefreshCardDisplay(inst.UID);
            if (delta > 0) AutoSwitchMode();
            RefreshAll();
            return true;
        }

        /// <summary>创伤池剩余（可分配创伤）＝ 转换点数 T − 已分配创伤 TR。</summary>
        private int TraumaLeft => _converted - SumOf(_trauma);

        /// <summary>伤害池剩余 ＝ 总点数 WIN − 转换点数 T − 已分配伤害 D。</summary>
        private int DamageLeft => _win - _converted - SumOf(_damage);

        private static int SumOf(Dictionary<CardInstance, int> d)
        {
            int s = 0;
            foreach (var kv in d) s += kv.Value;
            return s;
        }

        /// <summary>
        /// 自动切换分配模式（用户口径）：伤害分完但创伤还有剩余 ⇒ 进创伤模式；创伤分完但伤害还有剩余 ⇒ 回伤害模式。
        /// 两池都为 0 时不动（既分完就停在当前模式，玩家自己看得到）。
        /// </summary>
        private void AutoSwitchMode()
        {
            if (_capacity <= 0) return;
            if (!_traumaMode && DamageLeft == 0 && TraumaLeft > 0) _traumaMode = true;
            else if (_traumaMode && TraumaLeft == 0 && DamageLeft > 0) _traumaMode = false;
        }

        private void RefreshCardDisplay(string uid)
        {
            var ui = FindCardUI?.Invoke(uid);
            if (ui == null) return;
            // 【LC·护卫 N】卡面第三行显示护卫需求与进度（无护卫 ⇒ null ⇒ 与旧文本逐字一致）
            int need = _guardNeed.GetValueOrDefault(uid, 0);
            var inst = ui.Instance;
            int have = inst == null ? 0 : _damage.GetValueOrDefault(inst, 0);
            string guardLine = need > 0
                ? $"护卫{need}（已分伤害{Mathf.Min(have, need)}/{need}）"
                : null;
            ui.SetAllocationDisplay(have, inst == null ? 0 : _trauma.GetValueOrDefault(inst, 0), guardLine);
        }

        public override void _ExitTree()
        {
            foreach (var uid in _targetUids) FindCardUI?.Invoke(uid)?.ClearDamageDisplay();
        }

        /// <summary>
        /// 统一刷新（**唯一的 UI 状态出口**）：剩余点数、创伤状态、`＋`/`−` 置灰、模式按钮文案、确认键可用性。
        /// 所有判据都读 `TraumaAllocationRule`，本方法不含任何规则运算。
        /// </summary>
        private void RefreshAll()
        {
            var damage = DamageByUid();
            bool hasPoints = (_traumaMode ? TraumaLeft : DamageLeft) > 0;
            foreach (var uid in _targetUids)
            {
                bool blocked = !_traumaMode && hasPoints &&
                    !GuardAllocationRule.CanAssignDamage(_targetUids, _guardNeed, damage, uid);
                FindCardUI?.Invoke(uid)?.SetCombatCandidate(hasPoints && !blocked,blocked);
            }
            int dmg = SumOf(_damage);
            int tr = SumOf(_trauma);
            bool hasTrauma = _capacity > 0;

            if (_remainingLabel != null)
            {
                _remainingLabel.Text = hasTrauma
                    ? $"伤害剩余 {DamageLeft} 点　｜　创伤剩余 {TraumaLeft} 点（转换 {_converted}/{_capacity}）"
                    : $"剩余可分配：{DamageLeft} 点";
            }

            if (hasTrauma)
            {
                if (_traumaBox != null) _traumaBox.Visible = true;
                if (_traumaStatusLabel != null)
                {
                    _traumaStatusLabel.Visible = true;
                    _traumaStatusLabel.Text = _traumaMode
                        ? $"🩸 当前：**创伤**分配模式（已分创伤 {tr} 点）"
                        : $"⚔️ 当前：**伤害**分配模式（已分伤害 {dmg} 点）";
                }
                if (_traumaConvertedLabel != null) _traumaConvertedLabel.Text = $"转换 {_converted}";
                if (_traumaMinusButton != null)
                    _traumaMinusButton.Disabled = !TraumaAllocationRule.CanMinus(_converted, tr);
                if (_traumaPlusButton != null)
                    _traumaPlusButton.Disabled = !TraumaAllocationRule.CanPlus(_win, _capacity, _converted, dmg);
                if (_modeButton != null)
                {
                    _modeButton.Visible = true;
                    _modeButton.Text = _traumaMode ? "切回「伤害」分配" : "切换到「创伤」分配";
                }
            }
            else
            {
                if (_traumaBox != null) _traumaBox.Visible = false;
                if (_traumaStatusLabel != null) _traumaStatusLabel.Visible = false;
                if (_modeButton != null) _modeButton.Visible = false;
            }

            if (_hintLabel != null)
            {
                string baseHint = hasTrauma
                    ? (_traumaMode
                        ? "💡 点击角色分配**创伤**（右键减少）；创伤不会因「防止伤害」而失效"
                        : "💡 点击角色分配**伤害**（右键减少）")
                    : "💡 点击敌方角色分配伤害（右键减少）";
                // 【LC·护卫 N】还有护卫没填满时，追加一行明确告诉玩家"现在只能分给谁"
                int guardRem = GuardRemaining();
                if (guardRem > 0)
                    baseHint = $"🛡 护卫未填满：还须给护卫目标分配 {guardRem} 点**伤害**（此时不能分给其他目标；创伤不受此限）\n" + baseHint;
                _hintLabel.Text = baseHint;
                ReflowLayout();
            }

            if (_confirmButton != null)
                _confirmButton.Disabled = !TraumaAllocationRule.CanConfirm(_win, dmg, tr);
        }

        private void OnPlusTraumaPressed()
        {
            if (!TraumaAllocationRule.CanPlus(_win, _capacity, _converted, SumOf(_damage))) return;
            _converted++;
            AutoSwitchMode();
            RefreshAll();
        }

        private void OnMinusTraumaPressed()
        {
            if (!TraumaAllocationRule.CanMinus(_converted, SumOf(_trauma))) return;
            _converted--;
            AutoSwitchMode();
            RefreshAll();
        }

        private void OnToggleModePressed()
        {
            _traumaMode = !_traumaMode;
            RefreshAll();
        }

        private void OnClearPressed()
        {
            var touched = new List<CardInstance>(_damage.Keys);
            foreach (var inst in _trauma.Keys) if (!touched.Exists(c => AllocationIdentity.Equals(c, inst))) touched.Add(inst);
            _damage.Clear();
            _trauma.Clear();
            // 清空后仍要保留「护卫」提示（它不随分配清空而消失）
            foreach (var inst in touched) RefreshCardDisplay(inst.UID);
            // 清空后转换点数回到默认值（不是 0：默认值就是"本可以转多少"）
            _converted = TraumaAllocationRule.DefaultConverted(_win, _capacity);
            _traumaMode = false;
            RefreshAll();
        }

        private void OnConfirmPressed()
        {
            if (_confirmed) return;
            int dmg = SumOf(_damage);
            int tr = SumOf(_trauma);
            // 兜底再校验一次（按钮已置灰，但异步路径/外部调用仍可能走到这里）
            if (!TraumaAllocationRule.CanConfirm(_win, dmg, tr)) return;

            _confirmed = true;
            if (_confirmButton != null) _confirmButton.Disabled = true;

            var dmgResult = new Dictionary<CardInstance, int>();
            var trResult = new Dictionary<CardInstance, int>();
            var all = new List<CardInstance>(_damage.Keys);
            foreach (var inst in _trauma.Keys) if (!all.Exists(c => AllocationIdentity.Equals(c, inst))) all.Add(inst);
            foreach (var inst in all)
            {
                int d = _damage.GetValueOrDefault(inst, 0);
                int t = _trauma.GetValueOrDefault(inst, 0);
                if (d > 0) dmgResult[inst] = d;
                if (t > 0) trResult[inst] = t;
            }
            foreach (var uid in _targetUids) FindCardUI?.Invoke(uid)?.ClearDamageDisplay();
            _targetUids.Clear();
            _damage.Clear();
            _trauma.Clear();

            OnConfirmed?.Invoke(dmgResult, trResult);
            PopupTransition.Close(this, free: true);
        }
    }
}
