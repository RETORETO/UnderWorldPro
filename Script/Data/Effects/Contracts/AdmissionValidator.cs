using System;
using System.Collections.Generic;
using System.Linq;

namespace Script.Data.Effects.Contracts
{
    public static partial class RuleManagementValidator
    {
        public static AdmissionUnit EvaluateAdmission(IndexedNode unit, IReadOnlyList<IndexedNode> all,
            ExpectationDocument expectations, ManagedScopeDocument scope,
            IEnumerable<ScenarioBindingEntry> bindings)
        {
            var r = new AdmissionUnit { NodeId = unit.CardUid + "@" + unit.Path };
            if (!IsCoverageUnit(unit)) { r.Errors.Add("NotCoverageUnit"); return r; }
            if (!IsInManagedScope(unit, all, scope)) r.Errors.Add("ScopeMissing");
            var promises = CoveringExpectations(unit, all,
                expectations?.Expectations?.Where(p => p.CardUid == unit.CardUid));
            if (promises.Count == 0) r.Errors.Add("PromiseMissing");
            var bound = (bindings ?? Array.Empty<ScenarioBindingEntry>())
                .Where(b => !string.IsNullOrWhiteSpace(b.Suite) && !string.IsNullOrWhiteSpace(b.Method))
                .Select(b => b.ScenarioId).ToHashSet(StringComparer.Ordinal);
            foreach (var p in promises)
            {
                r.ExpectationIds.Add(p.ExpectationId);
                if (!p.IsConfirmed) r.Errors.Add("NeedsRuling:" + p.ExpectationId);
                if (p.ContractIds == null || p.ContractIds.Count == 0) r.Errors.Add("ContractMissing:" + p.ExpectationId);
                foreach (var id in p.ContractIds ?? new())
                {
                    r.ContractIds.Add(id);
                    var contract = EffectContractRegistry.Get(id);
                    if (contract == null) r.Errors.Add("ContractUnknown:" + id);
                    else if (!contract.Consumers.Any(c => c.Wired)) r.Errors.Add("ConsumerMissing:" + id);
                }
                if (p.RequiredScenarios == null || p.RequiredScenarios.Count == 0) r.Errors.Add("ScenarioMissing:" + p.ExpectationId);
                foreach (var id in p.RequiredScenarios ?? new())
                {
                    r.RequiredScenarios.Add(id);
                    if (!bound.Contains(id)) r.Errors.Add("BindingMissing:" + id);
                }
            }
            r.ExpectationIds = r.ExpectationIds.Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
            r.ContractIds = r.ContractIds.Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
            r.RequiredScenarios = r.RequiredScenarios.Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
            r.Errors = r.Errors.Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
            return r;
        }

        public static bool IsCoverageUnit(IndexedNode n)
            => n != null && (n.Kind == "ability" || n.Kind == "mode" || n.Kind == "cardRule");

        public static bool IsInManagedScope(IndexedNode unit, IReadOnlyList<IndexedNode> all, ManagedScopeDocument scope)
            => scope?.Cards?.Any(c => c.CardUid == unit.CardUid && c.IsManaged) == true
               || scope?.Nodes?.Any(n => n.CardUid == unit.CardUid && PromiseCovers(n.NodePath, unit, all)) == true;
    }
}
