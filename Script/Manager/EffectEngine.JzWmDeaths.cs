using System.Collections.Generic;
using System.Linq;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    public partial class EffectEngine
    {
        private sealed class DeathReturnRecord
        {
            public int Player, Turn;
            public string Area;
            public readonly List<(CardInstance Card, int Version)> Deaths = new();
        }
        private readonly List<DeathReturnRecord> _deathReturns = new();

        private void RegisterDeathReturn(CardInstance source, string area)
        {
            if (source == null || string.IsNullOrEmpty(area) || TurnManagerRef?.AreaManagerRef.GetAreaInstance(area) == null)
            { MarkActionIneffective("TrackFriendlyDeathsUntilTurnEnd", "来源或地区缺失"); return; }
            _deathReturns.Add(new DeathReturnRecord { Player = source.EffectiveControllerId, Turn = CurrentTurn, Area = area });
        }

        public void RecordDeathForReturns(CardInstance dead, int controllerAtDeath, string area, CardManager.DeathCause cause,
            int causePlayer, bool combatDamageDeath, bool wasCharacterAtDeath)
        {
            if (dead == null || !dead.CurrentZone.IsGraveyardLike()) return;
            foreach (var watch in _deathReturns)
                if (watch.Turn == CurrentTurn && watch.Player == controllerAtDeath && watch.Area == area
                    && wasCharacterAtDeath
                    && (cause == CardManager.DeathCause.Damage && combatDamageDeath
                        || cause == CardManager.DeathCause.Destroy && causePlayer is 1 or 2 && causePlayer != controllerAtDeath))
                    watch.Deaths.Add((dead, dead.VersionId));
        }

        private void ReturnWatchedDeaths(int turn)
        {
            var due = _deathReturns.Where(x => x.Turn <= turn).ToArray();
            _deathReturns.RemoveAll(x => x.Turn <= turn);
            foreach (var watch in due)
            {
                if (TurnManagerRef?.AreaManagerRef.GetAreaInstance(watch.Area) == null) continue;
                foreach (var entry in watch.Deaths)
                    if (entry.Card.CurrentZone.IsGraveyardLike() && entry.Card.VersionId == entry.Version)
                        ZoneManagerRef.MoveToArea(entry.Card, watch.Area, entry.Card.OwnerId);
            }
        }
    }
}
