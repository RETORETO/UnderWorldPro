using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.IO;
using Script.Net.Lobby;

namespace Script.Net.Godot
{
    internal sealed class BotMatchPlayStatistics : IDisposable
    {
        internal const string ReportDirectory = "user://bot-match-stats";

        public sealed record CardCount(string TemplateUid, string CardName, int Seat1, int Seat2)
        {
            public int Total => Seat1 + Seat2;
        }

        public sealed record AreaCount(int Position, string AreaCardNumber, string AreaTemplateUid, string AreaCardName,
            CardCount[] Characters)
        {
            public int Seat1 => Characters.Sum(card => card.Seat1);
            public int Seat2 => Characters.Sum(card => card.Seat2);
            public int Total => Seat1 + Seat2;
        }

        public sealed record PositionCount(int Position, int Seat1, int Seat2)
        {
            public int Total => Seat1 + Seat2;
        }

        private sealed record AreaPlays(string Name, Dictionary<string, CardCount> Characters);

        private readonly MatchHost _match;
        internal BotDecisionStatistics Decisions { get; }
        private readonly BotEffectStatistics _effects;

        internal sealed record CoverageReport(int Version, BotDecisionStatistics.CardUsage[] Cards,
            BotDecisionStatistics.ActionUsage[] Actions, BotDecisionStatistics.ChoiceUsage[] Choices,
            BotEffectStatistics.EffectCount[] Effects);

        internal CoverageReport Coverage() => new(1, Decisions.Cards(), Decisions.Actions(), Decisions.Choices(), _effects.Snapshot());
        private readonly Dictionary<string, CardCount> _cards = new(StringComparer.Ordinal);
        private readonly Dictionary<(int Position, string TemplateUid), AreaPlays> _areas = new();
        private readonly string[] _deckNames;
        private readonly int[] _seatTotals = new int[2];
        private readonly string _reportPath;

        internal BotMatchPlayStatistics(MatchHost match, RoomSession room)
        {
            _match = match;
            Decisions = new BotDecisionStatistics(match);
            _effects = new BotEffectStatistics(match.Game);
            // 保留原文件名格式，避免 Web 运行时调用带文化信息的日期格式化。
            var now = DateTime.UtcNow;
            string timestamp = WebSafeText.Int(now.Year).PadLeft(4, '0')
                + TwoDigits(now.Month) + TwoDigits(now.Day) + "-"
                + TwoDigits(now.Hour) + TwoDigits(now.Minute) + TwoDigits(now.Second);
            _reportPath = $"{ReportDirectory}/{timestamp}-{Guid.NewGuid():N}.json";
            var decks = new[] { room.Seat(1)?.Deck, room.Seat(2)?.Deck };
            _deckNames = decks.Select(deck => deck?.DeckName).ToArray();
            for (int i = 0; i < decks.Length; i++)
            {
                var deck = decks[i];
                if (deck == null) continue;
                foreach (var entry in deck.Cards)
                {
                    var template = CardTemplateLookup.LoadPlayerByPath(entry.TemplatePath);
                    Register(template);
                    Decisions.Register(i + 1, template, entry.Copies);
                }
                if (!string.IsNullOrEmpty(deck.CoreCharacterPath))
                {
                    var core = CardTemplateLookup.LoadPlayerByPath(deck.CoreCharacterPath);
                    Register(core);
                    Decisions.Register(i + 1, core, 1);
                }
            }
            CaptureAreas();
            _match.Game.AreaManager.OnAreaReplaced += OnAreaReplaced;
            _match.Game.TurnManager.OnCardPlayed += OnCardPlayed;
        }

        private static string TwoDigits(int value) => WebSafeText.Int(value).PadLeft(2, '0');

        private void Register(PlayerCardData card)
        {
            if (card != null && !string.IsNullOrEmpty(card.UID))
                _cards.TryAdd(card.UID, new CardCount(card.UID, card.CardName, 0, 0));
        }

        private void OnCardPlayed(int seat, string uid, string targetUid)
        {
            if (seat is not (1 or 2)) return;
            var instance = _match.Game.CardManager.GetInstance(uid);
            var template = instance?.BaseTemplate as PlayerCardData ?? instance?.PlayerTemplate;
            Register(template);
            if (template == null || !_cards.TryGetValue(template.UID, out var count)) return;
            _seatTotals[seat - 1]++;
            _cards[template.UID] = Increment(count, seat);

            CaptureAreas();
            if ((instance.EffectiveCategoryFlag & CardCategory.Character) == 0) return;
            var entry = _match.Game.StackManager?.Top;
            string areaUid = targetUid;
            if (entry?.SourceCardUid == uid)
            {
                if (entry.Kind is not (ResolveKind.PlayToArea or ResolveKind.AmbushReveal)) return;
                areaUid = entry.TargetAreaId;
            }
            else if (string.IsNullOrEmpty(areaUid) && instance.CurrentZone == CardZone.AreaZone)
                areaUid = instance.ZoneDetailId;

            var area = _match.Game.AreaManager.GetAreaInstance(areaUid);
            var plays = RegisterArea(area);
            if (plays == null) return;
            if (!plays.Characters.TryGetValue(template.UID, out var characterCount))
                characterCount = new CardCount(template.UID, template.CardName, 0, 0);
            plays.Characters[template.UID] = Increment(characterCount, seat);
        }

        private static CardCount Increment(CardCount count, int seat) => seat == 1
            ? count with { Seat1 = count.Seat1 + 1 } : count with { Seat2 = count.Seat2 + 1 };

        private void OnAreaReplaced(string oldUid, CardInstance area) => RegisterArea(area);

        private void CaptureAreas()
        {
            foreach (var area in _match.Game.AreaManager.GetOrderedAreaInstances()) RegisterArea(area);
        }

        private AreaPlays RegisterArea(CardInstance area)
        {
            var template = area?.BaseTemplate ?? area?.Template;
            if (string.IsNullOrEmpty(template?.UID)) return null;
            int slot = _match.Game.AreaManager.GetSlotIndex(area.UID);
            if (slot <= 0) return null;
            var key = (slot, template.UID);
            if (!_areas.TryGetValue(key, out var plays))
                _areas.Add(key, plays = new AreaPlays(template.CardName, new(StringComparer.Ordinal)));
            return plays;
        }

        internal CardCount[] Snapshot() => _cards.Values.OrderByDescending(card => card.Total)
            .ThenBy(card => card.TemplateUid, StringComparer.Ordinal).ToArray();

        internal AreaCount[] AreaSnapshot()
        {
            CaptureAreas();
            return SortedAreas();
        }

        private AreaCount[] SortedAreas()
        {
            return _areas.OrderBy(pair => pair.Key.Position).ThenBy(pair => pair.Key.TemplateUid, StringComparer.Ordinal)
                .Select(pair => new AreaCount(pair.Key.Position, pair.Key.TemplateUid.Split('_')[0],
                    pair.Key.TemplateUid, pair.Value.Name, pair.Value.Characters.Values
                        .OrderByDescending(card => card.Total).ThenBy(card => card.TemplateUid, StringComparer.Ordinal).ToArray()))
                .ToArray();
        }

        internal int CharacterPlayTotal => _areas.Values.Sum(area => area.Characters.Values.Sum(card => card.Total));

        internal int TotalForSeat(int seat) => seat is 1 or 2 ? _seatTotals[seat - 1] : 0;

        internal sealed record MatchReport(string Status, int? WinnerSeat, string Seat1Deck, string Seat2Deck,
            int Seat1Total, int Seat2Total, CardCount[] Cards, CoverageReport Coverage,
            AreaCount[] CharacterPlaysByArea, PositionCount[] CharacterPlaysByPosition);

        // Keep the generated serializer on its fast path. Configure escaping on the writer
        // so the local report remains readable and no UTF-16 copy is needed.
        internal static byte[] EncodeReport(MatchReport report)
        {
            using var buffer = new System.IO.MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions
            {
                Indented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }))
                JsonSerializer.Serialize(writer, report, BotPlayJsonContext.Default.MatchReport);
            return buffer.ToArray();
        }

        internal string Save(int? winnerSeat) => SaveStages(winnerSeat).Last();

        internal IEnumerable<string> SaveStages(int? winnerSeat)
        {
            if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("stats.begin");
            CaptureAreas();
            return WriteStages(winnerSeat);
        }

        // No live match reads after capture. Each yield precedes a separate unit of work.
        private IEnumerable<string> WriteStages(int? winnerSeat)
        {
            var cards = Snapshot();
            var areas = SortedAreas();
            yield return null;
            var usage = Decisions.Cards();
            var actions = Decisions.Actions();
            yield return null;
            var choices = Decisions.Choices();
            yield return null;
            var coverage = new CoverageReport(1, usage, actions, choices, _effects.Snapshot());
            yield return null;
            var report = new MatchReport(winnerSeat.HasValue ? "finished" : "interrupted", winnerSeat,
                _deckNames[0], _deckNames[1], TotalForSeat(1), TotalForSeat(2), cards, coverage, areas,
                areas.GroupBy(area => area.Position)
                    .Select(group => new PositionCount(group.Key, group.Sum(area => area.Seat1), group.Sum(area => area.Seat2)))
                    .ToArray());
            yield return null;
            if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("stats.serialize");
            var json = EncodeReport(report);
            if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("stats.write");
            yield return null;
            var dirError = DirAccess.MakeDirRecursiveAbsolute(ReportDirectory);
            if (dirError != Error.Ok && dirError != Error.AlreadyExists)
                throw new System.IO.IOException($"无法创建 BOT 统计目录（{dirError}）");
            using var file = FileAccess.Open(_reportPath, FileAccess.ModeFlags.Write);
            if (file == null) throw new System.IO.IOException($"无法写入 BOT 统计（{FileAccess.GetOpenError()}）");
            file.StoreBuffer(json);
            file.Flush();
            if (WebPerfParams.SnapshotPerf) WebDiagnostics.Mark("stats.saved");
            yield return ProjectSettings.GlobalizePath(_reportPath);
        }

        public void Dispose()
        {
            Decisions.Dispose();
            _effects.Dispose();
            _match.Game.TurnManager.OnCardPlayed -= OnCardPlayed;
            _match.Game.AreaManager.OnAreaReplaced -= OnAreaReplaced;
        }
    }

    [JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Serialization)]
    [JsonSerializable(typeof(BotMatchPlayStatistics.MatchReport))]
    internal partial class BotPlayJsonContext : JsonSerializerContext { }
}
