using Godot;

namespace Script.UI
{
    public partial class CardUI
    {
        internal bool KeepPrintedFace { get; set; }
        private BattleCardPlate _plate;
        internal Rect2 CounterBounds => _plate?.CounterBounds ?? new Rect2(16,129,108,48);
        private void RefreshBattlePlate()
        {
            if (KeepPrintedFace || _frontface == null) return;
            // 转变仅旋转卡图。数值与费用留在正向的卡体上，位于拖拽蒙版下方。
            if (_plate == null)
            {
                _plate = BattleCardPlate.Attach(this);
                MoveChild(_plate, _frontface.GetIndex() + 1);
                _plate.Visible = VisualFaceUp;
            }
            _plate.SetCard(_instance,
                ComputeDisplayed(CombatManager.CombatType.Investigation),
                ComputeDisplayed(CombatManager.CombatType.Strength),
                ComputeDisplayed(CombatManager.CombatType.Power));
            BattleCounters.Apply(this, CardBadges.BuildCounterTexts(_instance));
        }
    }
}
