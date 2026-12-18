using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using Script.Data.Cards;
using Script.Enums;
using Script.IO;
using Script.Net;
using Script.Net.Godot;

namespace Script.Tests
{
    // Test-only staging stream. It receives the client's filtered view, never the match host.
    internal sealed class BotNeuralTrace : IDisposable
    {
        private readonly StreamWriter _writer;

        internal static BotNeuralTrace Open(BotExperiment input, bool calibration)
        {
            var folder = Environment.GetEnvironmentVariable("UW_NN_TRACE_DIR");
            if (string.IsNullOrEmpty(folder) || input == null) return null;
            if (calibration || !input.Full || input.ExploreCard != null ||
                input.Purpose is not ("training" or "regression" or "evaluation") ||
                input.Seats.Any(p => p.Difficulty != BotDifficulty.Medium) ||
                input.SourceSha256 is not { Length: 64 } || !Path.IsPathFullyQualified(folder))
                throw new InvalidDataException("Neural capture requires full fair medium matches and an absolute staging directory.");
            Directory.CreateDirectory(folder);
            return new BotNeuralTrace(Path.Combine(folder, input.SourceSha256 + ".jsonl.gz"));
        }

        private BotNeuralTrace(string path) =>
            _writer = new StreamWriter(new GZipStream(new FileStream(path, FileMode.CreateNew, FileAccess.Write),
                CompressionLevel.Fastest));

        public void Dispose() => _writer.Dispose();

        internal static string Encode(GameSnapshot s, int seat, int index, bool choice)
        {
            if (seat is not (1 or 2) || s?.View?.ViewerPlayerId != seat ||
                !choice && !BotBrain.CanPlanAction(s, seat))
                throw new InvalidDataException("Wrong observer or action window.");
            int Side(int owner) => owner == seat ? 1 : owner == 3 - seat ? -1 : 0;
            int Flag(bool value) => value ? 1 : 0;
            int[] Player(int p)
            {
                var x = s.Players.Single(v => v.PlayerId == p);
                int Count(CardZone zone) => s.Zones.Count(c => c.ZoneOwnerId == p && c.Zone == zone);
                return new[] { x.AvailableMana, x.TemporaryMana, Count(CardZone.AssetZone), Count(CardZone.Hand),
                    Count(CardZone.Deck), Count(CardZone.Graveyard), x.HandLimit, x.ScoreTotal, x.VictoryThreshold,
                    x.RemainingTieBreaks, x.EstablishAssetCount, x.DeployCovertCount, Flag(x.DrawEffectsBlocked),
                    Flag(x.DeployCovertBlocked), Flag((s.PassedSeatsMask & (1 << (p - 1))) != 0) };
            }

            object Entity(ZoneCardRef c, bool area)
            {
                bool hidden = c.IsHidden || c.IsCovert && c.ControllerId != seat ||
                    c.Zone == CardZone.Hand && c.ZoneOwnerId != seat;
                var template = hidden ? null : CardTemplateLookup.ResolveByUid(c.TemplateUid);
                var marks = area ? s.AreaMarks.Find(m => m.AreaUid == c.Uid) : null;
                int Mark(int p) => (p == 1 ? marks?.P1 : marks?.P2) ?? 0;
                return new
                {
                    id = c.Uid, code = hidden ? null : c.TemplateUid,
                    loc = c.ZoneDetailId, host = hidden ? null : c.AttachedToUid ?? c.SealedByUid,
                    flags = new[] { area ? -1 : (int)c.Zone, Side(c.ZoneOwnerId), Side(c.ControllerId),
                        Flag(hidden), Flag(c.IsCovert), Flag(c.IsTapped) },
                    stats = hidden ? null : new[] { (template as PlayerCardData)?.Cost ?? 0, c.CurrentInvestigation,
                        c.CurrentStrength, c.CurrentPower, c.CurrentDefense, c.Damage, c.Trauma,
                        Flag(c.PrintedEffectsSuppressed), template?.Score ?? 0,
                        (template as AreaCardData)?.RequiredPower ?? 0, Mark(seat), Mark(3 - seat) },
                    counters = hidden ? null : c.Counters
                };
            }
            // Never expose either deck, the world deck, or rival hand handles. No raw instance
            // IDs enter the packed tensors. Only public references and local relations survive.
            var areas = s.AreaCards.Select(c => Entity(c, true));
            var cards = s.Zones.Where(c => c.Zone != CardZone.Deck &&
                (c.Zone != CardZone.Hand || c.ZoneOwnerId == seat)).Select(c => Entity(c, false));
            return JsonSerializer.Serialize(new
            {
                seat, index, choice,
                state = new[] { s.TurnCount, s.CurrentPhase, s.CombatAreaNo, Side(s.FirstPlayerId),
                    Side(s.PriorityPlayerId) }.Concat(Player(seat)).Concat(Player(3 - seat)),
                cards = areas.Concat(cards),
                stack = s.Stack.Select(e => new
                {
                    side = Side(e.ControllerId > 0 ? e.ControllerId : e.OwnerId),
                    hidden = e.FaceDown || e.PlayFaceDown,
                    src = e.FaceDown || e.PlayFaceDown ? null : e.SourceUid,
                    code = e.FaceDown || e.PlayFaceDown ? null : e.SourceTemplateUid,
                    effect = e.FaceDown || e.PlayFaceDown ? null : e.EffectId,
                    impact = e.FaceDown || e.PlayFaceDown ? 0 : (int)e.Impact,
                    targets = e.FaceDown || e.PlayFaceDown ? null : e.Targets?.Select(t =>
                        new { card = t.CardUid, area = t.AreaUid, side = Side(t.PlayerId) })
                })
            });
        }

        internal void Write(GameSnapshot view, int seat, int index, bool choice) =>
            _writer.WriteLine(Encode(view, seat, index, choice));
    }
}
