using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects.Contracts;

namespace Script.Tests
{
    /// <summary>全包发现；只导出事实，由增量门禁选择本次范围，不追溯拦截历史欠账。</summary>
    public static class AdmissionChoiceExporter
    {
        public sealed class Row
        {
            public string cardUid { get; set; }
            public bool requiresChoice { get; set; }
            public bool registered { get; set; }
            public List<string> errors { get; set; } = new();
        }

        public static List<Row> Export(AbilityExportResult export)
        {
            var rows = new List<Row>();
            foreach (var g in export.Nodes.GroupBy(n => n.CardUid).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var row = new Row { cardUid = g.Key, registered = ChoiceSpecTable.Get(g.Key) != null,
                    requiresChoice = g.Any(n => n.ContractIds.Contains(EffectContractRegistry.ChoiceProtocol)) };
                var resource = g.FirstOrDefault(n => n.Source == "player" && !string.IsNullOrEmpty(n.ResourcePath));
                if (resource != null)
                {
                    var template = ChoiceSpecTextSource.LoadByCardId(g.Key);
                    if (template == null) row.errors.Add("ChoiceResourceMissing");
                    else row.requiresChoice |= ChoiceSpecAuditTests.ContainsDecisionPhrase(
                        ChoiceSpecAuditTests.CardTextWithoutFaq(template));
                }
                else
                {
                    var councilResource = g.FirstOrDefault(n => n.Source == "council" && !string.IsNullOrEmpty(n.ResourcePath));
                    if (councilResource != null)
                    {
                        var template = ResourceLoader.Load<CouncilCardData>(councilResource.ResourcePath);
                        if (template == null) row.errors.Add("ChoiceResourceMissing");
                        else
                        {
                            CouncilRefs.Add(template);
                            row.requiresChoice |= ChoiceSpecAuditTests.ContainsDecisionPhrase(template.CardText);
                        }
                    }
                }
                if (row.registered)
                {
                    var view = ChoiceSpecTextSource.Build(new[] { ChoiceSpecTable.Get(g.Key) }, ChoiceSpecTextSource.LoadByCardId);
                    row.errors.AddRange(view.Missing.Select(x => "ChoiceResourceMissing:" + x));
                    row.errors.AddRange(view.Drift.Select(x => "ChoiceTextDrift:" + x));
                }
                rows.Add(row);
            }
            return rows;
        }
        private static readonly List<CouncilCardData> CouncilRefs = new();
    }
}
