using System;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;
using Script.Data.Effects;
using Script.Game.Entities;
using Script.Net;

public partial class TurnManager
{
    private async Task<List<EffectMode>> SelectUntargetedActivationModesAsync(int playerId, CardInstance source, EffectData ability)
    {
        var available = ability.Modes.Select((mode, index) => (Mode: mode, Index: index))
            .Where(row => row.Mode != null && row.Mode.Target?.NeedsSelection != true && row.Mode.Effect == null).ToList();
        if (available.Count != ability.Modes.Count) return null;
        int version = source.VersionId;
        int generation = EE.SettlementGeneration;
        var chosen = new List<EffectMode>();
        while (chosen.Count < ability.ActivationModePickLimit && available.Count > 0)
        {
            var request = new ChoiceRequest
            {
                PlayerId = playerId,
                SourceUid = source.UID,
                RequestKind = ChoiceRequest.Kind.SelectEffectMode,
                Prompt = $"选择至多{ability.ActivationModePickLimit}项（已选择{chosen.Count}项）",
                ForceChoice = true,
                Amount = available.Count + 1,
                ModeOptionIndices = available.Select(row => row.Index).Append(-1).ToList(),
            };
            request.OptionLabels.AddRange(available.Select(row => row.Mode.Label));
            request.OptionLabels.Add("完成选择");
            var result = await AskAsync(playerId, request, ability.EffectId);
            if (EE.SettlementGeneration != generation || source.VersionId != version
                || !ReferenceEquals(_cardManager?.GetInstance(source.UID), source)
                || result?.Cancelled != false || result.SelectedIndices?.Count != 1) return null;
            int index = result.SelectedIndices[0];
            if (index == available.Count) break;
            if (index < 0 || index >= available.Count) return null;
            chosen.Add(available[index].Mode);
            available.RemoveAt(index);
        }

        return chosen;
    }
}
