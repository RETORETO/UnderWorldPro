using Godot;

namespace Script.UI
{
    public partial class CardUI
    {
        internal bool KeepPrintedFace { get; set; }
        private BattleCardPlate _plate;
        internal Rect2 CounterBounds => _plate?.CounterBounds ?? new Rect2(16,129,108,48);
        private void EnsureBattlePlate()
        {
            if (_plate != null) return;
            _plate = BattleCardPlate.Attach(this);
            MoveChild(_plate, _frontface.GetIndex() + 1);
            _plate.Hide();
        }

#if GODOT_WEB
        internal void PrepareBattlePlate()
        {
            if (KeepPrintedFace || _frontface == null || _plate != null) return;
            EnsureBattlePlate();
            TaskCardPresentation.SetCost(_plate, "0", Colors.White);
            TaskCardPresentation.SetCost(_plate, null);
        }
#endif
        private void RefreshBattlePlate()
        {
            if (KeepPrintedFace || _frontface == null) return;
            // 转变仅旋转卡图。数值与费用留在正向的卡体上，位于拖拽蒙版下方。
            EnsureBattlePlate();
            _plate.Visible = VisualFaceUp;
            _plate.SetCard(_instance,
                ComputeDisplayed(CombatManager.CombatType.Investigation),
                ComputeDisplayed(CombatManager.CombatType.Strength),
                ComputeDisplayed(CombatManager.CombatType.Power));
            BattleCounters.Apply(this, _instance?.Counters);
        }
    }
}
