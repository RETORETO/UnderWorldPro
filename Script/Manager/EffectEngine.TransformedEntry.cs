using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    public partial class EffectEngine
    {
        internal bool CanEnterAreaAsAlternateForm(CardInstance source, string area)
        {
            var alternate = Script.IO.CardTemplateLookup.ResolveAlternateForm(source?.PlayerTemplate) as PlayerCardData;
            return source?.CurrentZone == CardZone.AttachedZone && !source.IsDying
                && alternate != null && (alternate.CategoryFlag & CardCategory.Character) != 0
                && TurnManagerRef?.AreaManagerRef?.GetAreaInstance(area) != null
                && !IsEntryBlockedByOrgRule(alternate, area);
        }

        private bool TransformAttachmentIntoArea(CardInstance source, string area)
        {
            if (!CanEnterAreaAsAlternateForm(source, area) || CM == null || ZoneManagerRef == null) return false;
            var alternate = Script.IO.CardTemplateLookup.ResolveAlternateForm(source.PlayerTemplate);
            UnregisterPersistent(source);
            source.ResetToBaseState();
            if (!CM.TransformCard(source, alternate)) return false;
            ZoneManagerRef.MoveTransformedAttachmentToArea(source, area);
            return source.CurrentZone == CardZone.AreaZone && source.IsTransformed;
        }
    }
}
