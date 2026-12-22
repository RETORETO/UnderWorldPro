using System;
using System.Linq;
using System.Text;
using System.Text.Json;
using Godot;
using Script.IO;

namespace Script.Net.Godot
{
    // The client reads one frozen table. No candidate files, directory search, or training paths.
    internal static class BotRelease
    {
        internal const string FileName = "res://Cards/bot_release.json";
        internal sealed record Selection(string Version, BotParameters Parameters, string Fallback = null, string Strategy = "baseline");
        internal static bool InRange(BotParameters p) => p != null && Math.Abs(p.AssetBias) <= 12 &&
            Math.Abs(p.DrawBias) <= 6 && Math.Abs(p.InvestigationBias) <= 6 && Math.Abs(p.StrengthBias) <= 6 &&
            Math.Abs(p.PowerBias) <= 6 && Math.Abs(p.ResponseBias) <= 6;

        private static Selection Fallback(string reason) => new("baseline", BotParameters.Default, reason);

        // Re-encode deck text like ExperimentSeat; a UTF-8 BOM is not part of the deck.
        internal static string Digest(string text)
        {
            using var hash = new HashingContext();
            if (hash.Start(HashingContext.HashType.Sha256) != Error.Ok ||
                hash.Update(Encoding.UTF8.GetBytes(text)) != Error.Ok) return "";
            return Convert.ToHexString(hash.Finish());
        }

        internal static string ChallengeStrategy(string id) => id switch
        {
            "red-black-modern" => BotTactics.ModernBell,
            "blue-black-throne" => BotTactics.StreetLane,
            "bell-mages" => BotTactics.SilencerVersion,
            "radio-luoteren" => BotTactics.NightmareVersion,
            "revival" => BotTactics.RevivalEndVersion,
            _ => null
        };

        internal static Selection Resolve(string path, BotDifficulty difficulty)
        {
            string id = BotDeckCatalog.ProfileIdOf(path);
            if (id == null) return Fallback("custom-deck");
            try
            {
                if (!FileAccess.FileExists(FileName) || !FileAccess.FileExists(path)) return Fallback("absent");
                return Parse(FileAccess.GetFileAsString(FileName), id, difficulty,
                    Digest(Encoding.UTF8.GetString(FileAccess.GetFileAsBytes(path)).TrimStart('\uFEFF')));
            }
            catch (Exception) { return Fallback("unreadable"); }
        }

        internal static Selection Parse(string text, string id, BotDifficulty difficulty, string deckSha)
        {
            if (string.IsNullOrWhiteSpace(text)) return Fallback("absent");
            try
            {
                using var doc = JsonDocument.Parse(text);
                var root = doc.RootElement;
                var data = root.GetProperty("Data");
                if (data.GetProperty("Schema").GetInt32() != 1 || data.GetProperty("StrategyVersion").GetString() != "baseline")
                    return Fallback("incompatible");
                string digest = Digest(data.GetRawText().Replace("\r\n", "\n"));
                if (digest.Length != 64 || digest != root.GetProperty("Sha256").GetString()) return Fallback("checksum");
                var row = data.GetProperty("Profiles").EnumerateArray().Single(item =>
                    item.GetProperty("Id").GetString() == id && item.GetProperty("Difficulty").GetString() == difficulty.ToString());
                if (row.GetProperty("Archetype").GetString() != id ||
                    deckSha?.Length != 64 || row.GetProperty("DeckSha256").GetString() != deckSha)
                    return Fallback("binding");
                var version = row.GetProperty("ParameterVersion").GetString();
                var p = row.GetProperty("Parameters");
                var selected = new BotParameters(p.GetProperty("AssetBias").GetDouble(), p.GetProperty("DrawBias").GetDouble(),
                    p.GetProperty("InvestigationBias").GetDouble(), p.GetProperty("StrengthBias").GetDouble(),
                    p.GetProperty("PowerBias").GetDouble(), p.GetProperty("ResponseBias").GetDouble());
                if (!InRange(selected) || string.IsNullOrWhiteSpace(version) || p.EnumerateObject().Count() != 6 ||
                    row.GetProperty("Rollback").GetString() != "baseline" ||
                    version == "baseline" && selected != BotParameters.Default) return Fallback("parameters");
                var strategy = row.TryGetProperty("StrategyVersion", out var field) ? field.GetString() : "baseline";
                if (strategy != "baseline" && strategy != ChallengeStrategy(id) &&
                    !(id == "white-anglican" && strategy is "angel-tenure" or "angel-pivot") &&
                    !(id == "yellow-white-spells" && strategy == "spell-force-window") &&
                    !(id == "green-black-renown" && strategy == "renown-victory") &&
                    (id != "red-black-bell" ||
                    (difficulty == BotDifficulty.Normal ? strategy is not ("curve-basic" or "curve-basic-patient") :
                        strategy is not ("curve-host" or "curve-stakes" or "curve-patient-eye")))) return Fallback("strategy");
                return new Selection(version, selected, Strategy: strategy);
            }
            catch (Exception) { return Fallback("invalid"); }
        }
    }
}
