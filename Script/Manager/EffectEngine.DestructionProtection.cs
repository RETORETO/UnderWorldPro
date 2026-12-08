using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    public partial class EffectEngine
    {
        public bool HasDestructionProtection(CardInstance card)
            => card != null && _timedModStack.Any(mod => mod.Kind == "DestructionProtection"
                && mod.TargetUid == card.UID && mod.TargetVersionId == card.VersionId && mod.ExpireTurn >= NowTurn);

        private void RegisterDestructionProtection(EffectAction action, CardInstance source, CardInstance target)
        {
            int owner = EffectController(source);
            var targets = ArgAt(action, 0, "") == "本方所有角色"
                ? CM.GetAllInstances().Where(card => card.EffectiveControllerId == owner).ToArray()
                : new[] { target };
            foreach (var card in targets)
            {
                if (card == null || !IsOnField(card) || card.IsCovert || card.IsDying
                    || (card.EffectiveCategoryFlag & CardCategory.Character) == 0 || HasDestructionProtection(card))
                    continue;
                RegisterTimedMod(new TimedMod
                {
                    Kind = "DestructionProtection",
                    TargetUid = card.UID,
                    TargetVersionId = card.VersionId,
                    SourceUid = source?.UID,
                    ExpireTurn = NowTurn,
                });
            }
        }
    }
}
