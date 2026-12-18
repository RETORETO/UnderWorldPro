using System.Collections.Generic;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    public partial class EffectEngine
    {
        private bool _enforcingCouncilLegality;
        private void EnforceCouncilLegality()
        {
            if (_enforcingCouncilLegality || CM == null) return;
            _enforcingCouncilLegality = true;
            try
            {
                // 先按新字段筛选，再评估前提；未声明该规则的旧牌不进入新判定路径。
                // Freeze eligible pairs before the first sacrifice. A death can change
                // which card is in play, so zone checks still belong in the second pass.
                List<(CardInstance, EffectData)> requirements = null;
                var members = CM.ScanInstances();
                for (int i = 0; i < members.Count; i++)
                {
                    var card = members[i];
                    // Before the first field candidate, no sacrifice can have
                    // moved a previously skipped card onto the field.
                    if (requirements == null && card?.CurrentZone != CardZone.AreaZone) continue;
                    var effects = card?.EffectiveEffectView;
                    int count = effects?.Count ?? 0;
                    for (int j = 0; j < count; j++)
                    {
                        var candidate = effects[j];
                        if (candidate == null || (string.IsNullOrWhiteSpace(candidate.SacrificeUnlessCouncilOrganization)
                            && string.IsNullOrWhiteSpace(candidate.SacrificeUnlessCouncilName))) continue;
                        (requirements ??= new()).Add((card, candidate));
                    }
                }
                if (requirements == null) return;
                foreach (var (source, effect) in requirements)
                {
                    if (source.IsDying || source.IsCovert || source.CurrentZone != CardZone.AreaZone || IsTextBlank(source)
                        || effect.Timing != Script.Data.Effects.EffectTiming.Continuous
                        || !IsEffectActiveInZone(effect, source) || !EvaluatePrereq(source, effect)) continue;
                    var councilName = CouncilMarks.GetCouncil(CM.ZoneManagerRef, source.ControllerId)?.CouncilTemplate?.CardName;
                    bool wrongName = !string.IsNullOrWhiteSpace(effect.SacrificeUnlessCouncilName)
                        && !string.IsNullOrWhiteSpace(councilName)
                        && !string.Equals(councilName, effect.SacrificeUnlessCouncilName, System.StringComparison.Ordinal);
                    if (wrongName || EvaluateCondition("秘社组织不是", source, null, param: effect.SacrificeUnlessCouncilOrganization))
                        CM.ResolveDeath(source, CardManager.DeathCause.Sacrifice);
                }
            }
            finally { _enforcingCouncilLegality = false; }
        }

    }
}
