using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using Script.IO;
using Script.Net.Account;
using Script.Net.Lobby;
using Script.Enums;

namespace Script.Net.Godot
{
    // The recorder sits on the authoritative host but only sees the consenting seat's filtered view.
    // No future/random stream, opponent hand contents or raw PM commands enter the archive.
    internal sealed class TrainingTrace
    {
        private readonly string _id = new Guid(new global::Godot.Crypto().GenerateRandomBytes(16)).ToString("N");
        private readonly bool[] _seats;
        private readonly Action<string, byte[]> _save;
        private readonly MemoryStream _rows = new();
        private readonly string[] _last = new string[3];
        private int _number;
        private bool _closed;
        private int? _winner, _first;
        private string _endKind = "rules";
        private readonly System.Collections.Generic.HashSet<(int,string)> _accepted = new();
        private readonly System.Collections.Generic.Dictionary<(int,string), Action<bool>> _pending = new();
        internal bool Active(int seat) => !_closed && seat is 1 or 2 && _seats[seat];

        private TrainingTrace(RoomSession room, bool[] seats, string source, string mode,
            string difficulty, Action<string, byte[]> save)
        {
            _seats = seats;
            _save = save;
            Row("header", w =>
            {
                w.WriteNumber("version", 1); w.WriteString("id", _id); w.WriteString("source", source);
                w.WriteString("mode", mode); w.WriteString("difficulty", difficulty);
                w.WriteString("build", typeof(MatchHost).Assembly.ManifestModule.ModuleVersionId.ToString());
                w.WriteString("utc", DateTime.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
                w.WriteStartArray("decks");
                for (int s = 1; s <= 2; s++)
                {
                    bool bot = source == "client" ? !seats[s] : room.Seat(s).IsBot;
                    if (!seats[s] && !bot) continue;
                    var d = room.Seat(s).Deck;
                    if (d == null) continue;
                    w.WriteStartObject(); w.WriteNumber("seat", s); w.WriteBoolean("bot", bot);
                    // Do not retain custom deck names.
                    void Cards(string name, System.Collections.Generic.List<DeckList.DeckEntry> cards)
                    {
                        w.WriteStartArray(name);
                        foreach (var card in cards)
                        { w.WriteStartObject(); w.WriteString("path", card.TemplatePath); w.WriteNumber("copies", card.Copies); w.WriteEndObject(); }
                        w.WriteEndArray();
                    }
                    Cards("cards", d.Cards); Cards("councils", d.Councils);
                    w.WriteString("core", d.CoreCharacterPath); w.WriteEndObject();
                }
                w.WriteEndArray();
            });
        }

        internal static TrainingTrace Online(RoomSession room, string root)
        {
            if (string.IsNullOrEmpty(root)) return null;
            var human = new[] { false, !room.Seat(1).IsBot, !room.Seat(2).IsBot };
            if (!human[1] && !human[2] || Enumerable.Range(1,2).Any(s => human[s] && !room.Seat(s).TrainingConsent))
                return null;
            human[1] = !room.Seat(1).IsBot; human[2] = !room.Seat(2).IsBot;
            return new TrainingTrace(room,human,"authority","online","unspecified",
                (id,bytes) => { if (!TrainingRecordStore.Save(root,"authority",id,bytes,"authority"))
                    global::Godot.GD.Print("[TrainingTrace] archive rejected"); });
        }

        internal static TrainingTrace Local(RoomSession room, bool seat1IsBot, bool seat2IsBot,
            string difficulty, string mode, Action<string,byte[]> save)
        {
            // Local room seats are created before the launcher selects a BOT. The launcher,
            // not RoomSeat.IsBot (online JoinAsBot metadata), owns this local configuration.
            if (room == null || seat1IsBot == seat2IsBot) return null;
            return new TrainingTrace(room,new[] { false, !seat1IsBot, !seat2IsBot },"client",mode,difficulty,save);
        }

        private void Row(string type, Action<Utf8JsonWriter> body)
        {
            if (_closed) return;
            try
            {
                using var line = new MemoryStream();
                using (var writer = new Utf8JsonWriter(line))
                {
                    writer.WriteStartObject(); writer.WriteString("type", type);
                    writer.WriteNumber("seq", ++_number); body(writer); writer.WriteEndObject();
                }
                if (line.Length > 2 * 1024 * 1024 || _rows.Length + line.Length + 1 > TrainingRecordStore.MaxExpanded)
                { Cancel(); return; }
                line.Position = 0; line.CopyTo(_rows); _rows.WriteByte(10);
            }
            catch { Cancel(); }
        }

        internal void View(int seat, GameSnapshot filtered)
        {
            if (!Active(seat) || filtered?.View?.ViewerPlayerId != seat) return;
            try
            {
                if (filtered.TurnCount == 1 && !_first.HasValue) _first = filtered.FirstPlayerId;
                var view = filtered.ShallowCopy();
                view.ExportSeed = null; view.Random = null; view.WorldDeckCards = null;
                view.PublicHistoryMatchId = null;
                if (view.PendingInput?.PlayerId != seat) view.PendingInput = null;
                // Preserve counts using only masked deck and opponent-hand references.
                view.Zones = view.Zones.Select((c, i) => c.Zone == CardZone.Deck ||
                    c.Zone == CardZone.Hand && c.ZoneOwnerId != seat ? SnapshotFilter.MakeHiddenRef(c, i) : c).ToList();
                _last[seat] = SnapshotSerializer.Serialize(view);
            }
            catch { Cancel(); }
        }

        private void Frame(int seat, string snapshot)
        {
            if (snapshot == null) return;
            Row("frame", w => { w.WriteNumber("seat", seat); w.WritePropertyName("state"); w.WriteRawValue(snapshot); });
        }

        internal void Intent(int seat, PlayerIntent intent)
        {
            if (intent == null) return;
            if (intent.IntentKind is PlayerIntent.Kind.DebugCommand or PlayerIntent.Kind.ReturnCardToDeck or PlayerIntent.Kind.ReturnCardToHand
                or PlayerIntent.Kind.DrawCards or PlayerIntent.Kind.DealDamage or PlayerIntent.Kind.DealAreaDamage or PlayerIntent.Kind.ResetActionCharges)
            { Cancel("debug"); return; }
            if (!Active(seat) || intent.IntentKind is PlayerIntent.Kind.ClockSync or PlayerIntent.Kind.InspectByHover) return;
            if (string.IsNullOrEmpty(intent.IntentId) || _accepted.Contains((seat,intent.IntentId))) return;
            // Record raw choices only on authoritative acceptance, no arbitrary rejected user text.
            string snapshot = _last[seat];
            _pending[(seat,intent.IntentId)] = ok =>
            {
                if (!ok || !_accepted.Add((seat,intent.IntentId))) return;
                if (intent.IntentKind == PlayerIntent.Kind.Concede) _endKind = "concede";
                Frame(seat, snapshot);
                Row("intent", w =>
                {
                    w.WriteNumber("seat", seat); w.WriteString("id", intent.IntentId);
                    w.WriteString("kind", intent.IntentKind.ToString());
                    w.WriteStartArray("args"); foreach (string arg in intent.Args ?? new System.Collections.Generic.List<string>()) w.WriteStringValue(arg); w.WriteEndArray();
                });
                Row("ack", w => { w.WriteNumber("seat",seat); w.WriteString("id",intent.IntentId); w.WriteBoolean("ok",true); });
            };
        }

        internal void Choice(int seat, ChoiceRequest request, ChoiceResult result)
        {
            if (!Active(seat) || request == null || result == null) return;
            if (string.IsNullOrEmpty(result.RequestId) || _accepted.Contains((seat,result.RequestId))) return;
            string snapshot = _last[seat];
            _pending[(seat,result.RequestId)] = ok =>
            {
                if (!ok || !_accepted.Add((seat,result.RequestId))) return;
                Frame(seat, snapshot);
                Row("choice", w => { w.WriteNumber("seat", seat); w.WriteString("id", result.RequestId);
                    w.WritePropertyName("request"); w.WriteRawValue(ChoiceSerializer.Serialize(request));
                    w.WritePropertyName("result"); w.WriteRawValue(ChoiceSerializer.SerializeResult(result)); });
                Row("ack", w => { w.WriteNumber("seat",seat); w.WriteString("id",result.RequestId); w.WriteBoolean("ok",true); });
            };
        }
        internal void Ack(int seat, string id, bool ok)
        {
            if (Active(seat) && id != null && _pending.Remove((seat,id), out var write))
                try { write(ok); } catch { Cancel(); }
        }
        internal void Winner(int winner) => _winner = winner;
        internal void FinishIfWon(int first, int score1, int score2)
        {
            if (_closed || !_winner.HasValue || _pending.Count != 0) return;
            Row("end", w => { w.WriteBoolean("completed",true); w.WriteNumber("winner",_winner.Value); w.WriteString("endKind",_endKind);
                w.WriteNumber("first",_first ?? first); w.WriteNumber("score1",score1); w.WriteNumber("score2",score2); });
            if (_closed) return;
            try
            {
                // The custom Web .NET runtime may not have the native .NET zlib shim.
                // Godot's own gzip works in both exports and emits standard gzip for the server.
                var compressed = global::Godot.GD.Compress(_rows.ToArray(),global::Godot.FileAccess.CompressionMode.GZip);
                if (compressed.Length > 0 && compressed.Length <= TrainingRecordStore.MaxCompressed) _save(_id,compressed);
                else global::Godot.GD.Print("[TrainingTrace] excluded: compressed-limit");
            }
            catch (Exception e) { global::Godot.GD.Print("[TrainingTrace] archive failed: " + e.GetType().Name); }
            finally { Cancel(null); }
        }
        internal void Cancel(string reason = "incomplete-or-invalid")
        {
            if (_closed) return;
            if (reason != null) global::Godot.GD.Print("[TrainingTrace] excluded: " + reason);
            _closed = true; _pending.Clear(); _rows.Dispose();
        }
    }
}