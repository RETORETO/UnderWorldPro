using System.Linq;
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
                var requirements = CM.GetAllInstances().Where(c => c != null)
                    .SelectMany(c => c.EffectiveEffects.Select(e => (Source: c, Effect: e)))
                    .Where(x => x.Effect != null && (!string.IsNullOrWhiteSpace(x.Effect.SacrificeUnlessCouncilOrganization)
                        || !string.IsNullOrWhiteSpace(x.Effect.SacrificeUnlessCouncilName)))
                    .ToArray();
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
