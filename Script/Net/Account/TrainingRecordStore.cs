using System;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Linq;

namespace Script.Net.Account
{
    // Separate write-only archive. Client records are never authoritative results.
    internal static class TrainingRecordStore
    {
        internal const int MaxCompressed = 2 * 1024 * 1024;
        internal const int MaxExpanded = 24 * 1024 * 1024;
        internal static bool Hex(char c) => c is >= '0' and <= '9' or >= 'a' and <= 'f';
        internal static bool ValidId(string id) => id?.Length == 32 && id.All(Hex);
        internal static bool LooksLikeGzip(byte[] bytes) => bytes?.Length >= 18 && bytes.Length <= MaxCompressed && bytes[0]==0x1f && bytes[1]==0x8b && bytes[2]==8;
        internal static bool Validate(string id, byte[] bytes, string source)
        {
            if (!ValidId(id) || !LooksLikeGzip(bytes)) return false;
            try
            {
                using var zip = new GZipStream(new MemoryStream(bytes, false), CompressionMode.Decompress);
                using var decoded = new MemoryStream();
                byte[] chunk = new byte[8192];
                int n;
                while ((n = zip.Read(chunk, 0, chunk.Length)) != 0)
                {
                    if (decoded.Length + n > MaxExpanded) return false;
                    decoded.Write(chunk, 0, n);
                }
                decoded.Position = 0;
                using var reader = new StreamReader(decoded, new System.Text.UTF8Encoding(false, true));
                string line;
                int rows = 0, frames = 0, accepted = 0;
                bool ended = false;
                string pendingId = null;
                int pendingSeat = 0;
                while ((line = reader.ReadLine()) != null)
                {
                    if (ended || ++rows > 24000 || line.Length > 2 * 1024 * 1024) return false;
                    using var doc = JsonDocument.Parse(line);
                    var e = doc.RootElement;
                    string kind = e.GetProperty("type").GetString();
                    if (e.GetProperty("seq").GetInt32() != rows) return false;
                    if (rows == 1)
                    {
                        if (kind != "header" || e.GetProperty("id").GetString() != id ||
                            e.GetProperty("version").GetInt32() != 1 || e.GetProperty("source").GetString() != source)
                            return false;
                    }
                    else if (kind == "frame")
                    {
                        int seat = e.GetProperty("seat").GetInt32();
                        if (pendingId != null || seat is not (1 or 2)) return false;
                        var state = e.GetProperty("state");
                        if (state.GetProperty("view").GetProperty("viewerPlayerId").GetInt32() != seat ||
                            state.TryGetProperty("exportSeed", out _) || state.TryGetProperty("random", out _) ||
                            state.TryGetProperty("worldDeckCards", out _)) return false;
                        foreach (var card in state.GetProperty("zones").EnumerateArray())
                        {
                            var zone = (Script.Enums.CardZone)card.GetProperty("zone").GetInt32();
                            if ((zone == Script.Enums.CardZone.Deck || zone == Script.Enums.CardZone.Hand && card.GetProperty("zoneOwnerId").GetInt32() != seat) &&
                                card.TryGetProperty("templateUid", out var template) && template.ValueKind != JsonValueKind.Null) return false;
                        }
                        frames++;
                    }
                    else if (kind is "intent" or "choice")
                    {
                        if (pendingId != null) return false;
                        pendingId = e.GetProperty("id").GetString(); pendingSeat = e.GetProperty("seat").GetInt32();
                        if (string.IsNullOrEmpty(pendingId) || pendingId.Length > 128 || pendingSeat is not (1 or 2)) return false;
                    }
                    else if (kind == "ack")
                    {
                        if (pendingId == null || e.GetProperty("id").GetString() != pendingId ||
                            e.GetProperty("seat").GetInt32() != pendingSeat || !e.GetProperty("ok").GetBoolean()) return false;
                        pendingId = null; accepted++;
                    }
                    else if (kind == "end")
                    {
                        int winner = e.GetProperty("winner").GetInt32();
                        if (winner < 0 || winner > 2 || pendingId != null || !e.GetProperty("completed").GetBoolean()) return false;
                        ended = true;
                    }
                    else return false;
                }
                return ended && frames > 0 && accepted > 0;
            }
            catch { return false; }
        }

        internal static bool Save(string root, string bucket, string id, byte[] bytes, string source, bool validated = false)
        {
            if (string.IsNullOrEmpty(root) || !ValidId(id) || !LooksLikeGzip(bytes) || (!validated && !Validate(id, bytes, source))) return false;
            // bucket is server-derived; never a client path.
            if (bucket != "authority" && !System.Text.RegularExpressions.Regex.IsMatch(bucket ?? "", "^a-[0-9a-f]{12}$"))
                return false;
            string temp = null;
            try
            {
                var archiveRoot = Path.Combine(root, "training-records");
                if (OperatingSystem.IsLinux())
                {
                    const UnixFileMode privateDir = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
                    Directory.CreateDirectory(archiveRoot, privateDir);
                    File.SetUnixFileMode(archiveRoot, privateDir);
                }
                var dir = Path.Combine(archiveRoot, source, bucket);
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, id + ".jsonl.gz");
                if (File.Exists(path)) return File.ReadAllBytes(path).SequenceEqual(bytes);
                var files = new DirectoryInfo(dir).EnumerateFiles("*.jsonl.gz").ToArray();
                if (files.Length >= 500 || files.Sum(f => f.Length) + bytes.Length > 256L * 1024 * 1024) return false;
                var archive = new DirectoryInfo(Path.Combine(root, "training-records"));
                if (archive.EnumerateFiles("*.jsonl.gz", SearchOption.AllDirectories).Sum(f => f.Length) + bytes.Length > 2L * 1024 * 1024 * 1024) return false;
                temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllBytes(temp, bytes);
                File.Move(temp, path);
                temp = null;
                return true;
            }
            catch { return false; }
            finally { if (temp != null) try { File.Delete(temp); } catch { } }
        }
    }
}