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
            if (!CanEnterAreaAsAlternateForm(source, area) || ZoneManagerRef == null) return false;
            var alternate = Script.IO.CardTemplateLookup.ResolveAlternateForm(source.PlayerTemplate);
            // BH005 先收附属旧身份，再清状态并以角色面进场。后续换面／迁区沿用此批次，
            // 既不会重复收离场，也不会把进场后才合法的状态误当作离场前状态。
            using var departure = ZoneManagerRef.BeginFieldDeparture(source, CardZone.AreaZone.ToString());
            UnregisterPersistent(source);
            source.ResetToBaseState();
            // 这次换面只是准备角色面；只有随后真实换区才更新版本号。
            if (!source.ApplyTransformForAreaEntry(alternate)) return false;
            ZoneManagerRef.MoveTransformedAttachmentToArea(source, area);
            return source.CurrentZone == CardZone.AreaZone && source.IsTransformed;
        }
    }
}
