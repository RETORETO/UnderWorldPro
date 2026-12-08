using Script.Enums;
using Script.Game.Entities;

namespace Script.Data.Effects
{
    internal sealed class SecretDuelReturn
    {
        private readonly CardInstance[] _shown;
        private readonly int[] _versions;
        private readonly bool[] _held = new bool[2];

        public bool FirstDuelThisTurn { get; }
        public bool HasHeldCards => _held[0] || _held[1];

        public SecretDuelReturn(CardInstance first, CardInstance second, bool firstDuelThisTurn)
        {
            _shown = new[] { first, second };
            _versions = new[] { first.VersionId, second.VersionId };
            FirstDuelThisTurn = firstDuelThisTurn;
        }

        public CardInstance Shown(int seat) => _shown[seat - 1];
        public bool IsHeld(int seat) => _held[seat - 1];
        public void Hold(int seat) => _held[seat - 1] = true;

        public CardInstance UnmovedShown(int seat)
        {
            var shown = Shown(seat);
            return shown.CurrentZone == CardZone.Hand && shown.VersionId == _versions[seat - 1]
                ? shown : null;
        }

        public bool Holds(CardInstance card)
            => ReferenceEquals(_shown[0], card) && _held[0] || ReferenceEquals(_shown[1], card) && _held[1];
    }
}
