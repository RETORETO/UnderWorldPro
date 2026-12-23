using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Godot;
using Script.IO;
using Script.Net.Godot;

namespace Script.Tests
{
    // An experiment is local to the test runner. Loading a seat never edits the public roster.
    internal sealed record ExperimentSeat
    {
        public string Id { get; init; }
        public string Name { get; init; }
        public string DeckPath { get; init; }
        public string DeckJson { get; init; }
        public string Archetype { get; init; }
        [JsonConverter(typeof(JsonStringEnumConverter<BotDifficulty>))]
        public BotDifficulty Difficulty { get; init; }
        public string StrategyVersion { get; init; } = "baseline";
        public string ParameterVersion { get; init; } = "baseline";
        public BotParameters Parameters { get; init; } = new();

        internal ExperimentSeat Resolve()
        {
            if (string.IsNullOrWhiteSpace(Id) || !Regex.IsMatch(Id, @"\A[a-zA-Z0-9][a-zA-Z0-9_-]{0,63}\z"))
                throw new InvalidDataException("需要稳定的 BOT 标识，限英文字母、数字、下划线和连字符");
            var builtin = BotDeckCatalog.Profiles.SingleOrDefault(p => p.Id == Id);
            var style = Archetype ?? BotDeckCatalog.BaseStyle(builtin?.Id) ?? "generic";
            if (StrategyVersion is BotTactics.MageVersion or BotTactics.SilencerVersion or BotTactics.MageTrial && (Id != BotTactics.MageStyle || style != "generic"))
                throw new InvalidDataException("Mage strategy requires the bell-mages experiment seat");
            if (style != "generic" && !BotDeckCatalog.Profiles.Any(p => p.Id == style))
                throw new InvalidDataException($"未知打法 {style}");
            if (StrategyVersion is BotTactics.ModernBell or BotTactics.KeeperEyes or BotTactics.KeeperTrial or BotTactics.KeeperSetupTrial && (Id != "red-black-modern" || style != "red-black-bell"))
                throw new InvalidDataException("Modern Bell requires a dedicated red-black-modern experiment seat");
            bool throne = style == "generic" && (BotTactics.IsMixedThrone(StrategyVersion)
                ? Id == "blue-black-throne"
                : StrategyVersion is BotTactics.ThroneVersion or BotTactics.ThroneResponse && Id == "blue-throne");
            bool radio = (BotTactics.ExtendedRadio(StrategyVersion) || StrategyVersion is BotTactics.RadioVersion or BotTactics.NightmareVersion or BotTactics.RadioCocoon or BotTactics.RadioLong or BotTactics.RadioRush or BotTactics.RadioEarly or BotTactics.RadioBoth or BotTactics.RadioSync or BotTactics.RadioChain or BotTactics.RadioTrial or BotTactics.RadioSetupTrial) && Id == "radio-luoteren" && style == "rumor-radio";
            bool revival = StrategyVersion is BotTactics.RevivalVersion or BotTactics.RevivalEndVersion or BotTactics.FleetControl
                && Id == BotTactics.RevivalStyle && style == "generic";
            if (!throne && !radio && !revival && StrategyVersion != "baseline" && !BotCurvePlanner.IsCurve(StrategyVersion) || string.IsNullOrWhiteSpace(ParameterVersion) ||
                !Enum.IsDefined(Difficulty) || Parameters == null ||
                !new[] { Parameters.AssetBias, Parameters.DrawBias, Parameters.InvestigationBias,
                         Parameters.StrengthBias, Parameters.PowerBias, Parameters.ResponseBias }.All(double.IsFinite))
                throw new InvalidDataException($"{Id} 策略版本、难度或参数无效");
            string path = DeckPath ?? (DeckJson == null ? builtin?.DeckPath : null);
            if (DeckJson == null && string.IsNullOrWhiteSpace(path))
                throw new InvalidDataException($"{Id} 未提供卡组");
            if (DeckJson != null && DeckPath != null)
                throw new InvalidDataException($"{Id} 只能指定 DeckPath 或 DeckJson 之一");
            var json = DeckJson ?? File.ReadAllText(BotExperiment.AbsolutePath(path), Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json)) throw new InvalidDataException($"{Id} 卡组为空");
            if (!new GameDeckValidator().Validate(json, null, out _, out _, out _, out string error))
                throw new InvalidDataException($"{Id} 卡组无效 {error}");
            return this with { Name = Name ?? builtin?.Name ?? Id, DeckPath = path, DeckJson = json, Archetype = style };
        }
    }

    internal sealed record BotExperiment
    {
        public required string Purpose { get; init; }
        public required int Seed { get; init; }
        public required int FirstPlayer { get; init; }
        public bool Full { get; init; } = true;
        public required ExperimentSeat[] Seats { get; init; }
        public string ExploreCard { get; init; }
        public string ExploreEffect { get; init; }
        public string ExploreZone { get; init; }
        public string ExploreBranch { get; init; }
        public string[] ExploreSetup { get; init; }
        public int ExploreSeat { get; init; } = 1;
        internal string SourceSha256 { get; init; }

        internal static string AbsolutePath(string path) =>
            path.StartsWith("res://", StringComparison.Ordinal) || path.StartsWith("user://", StringComparison.Ordinal)
                ? ProjectSettings.GlobalizePath(path) : Path.GetFullPath(path);

        internal static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

        internal static BotExperiment Load(string path)
        {
            var bytes = File.ReadAllBytes(AbsolutePath(path));
            using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, true);
            return Parse(reader.ReadToEnd()) with { SourceSha256 = Hash(bytes) };
        }

        internal static BotExperiment Parse(string json)
        {
            var input = JsonSerializer.Deserialize<BotExperiment>(json, new JsonSerializerOptions
            {
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            }) ?? throw new InvalidDataException("空对战配置");
            if (input.Seed < 0 || input.FirstPlayer is not (1 or 2) ||
                input.Seats is not [not null, not null] || input.ExploreSeat is not (1 or 2))
                throw new InvalidDataException("需要非负种子、两席配置和有效先手");
            if (input.Purpose is not ("regression" or "training" or "evaluation" or "exploration" or "challenge"))
                throw new InvalidDataException("未知对战用途");
            if (input.Purpose == "challenge" && (!input.Full || !input.Seats.Any(s => s.Difficulty == BotDifficulty.Hard)))
                throw new InvalidDataException("牌库控制对照需要完整对局及困难席");
            if (!input.Full && input.Purpose is "training" or "evaluation")
                throw new InvalidDataException("训练和独立评测只允许完整对战");
            if (input.Seats.Any(s => BotCurvePlanner.IsCurve(s.StrategyVersion) || s.StrategyVersion is BotTactics.ThroneVersion or BotTactics.ThroneResponse ||
                BotTactics.IsMixedThrone(s.StrategyVersion)) &&
                (!input.Full || input.Purpose == "exploration"))
                throw new InvalidDataException("出牌规划只用于完整的玩家对战实验");
            bool targeted = input.ExploreEffect != null || input.ExploreZone != null || input.ExploreBranch != null;
            if (input.ExploreSetup != null && (!targeted || !BotExplorationPolicy.ValidSetup(input.ExploreSetup)))
                throw new InvalidDataException("配合步骤仅允许用于指定分支的探索对战");
            if (input.Purpose == "exploration")
            {
                bool triggerOrigin = input.ExploreZone is "DuelShown" or "DeckRegistered" &&
                    input.ExploreBranch?.Split(':')[0] == "trigger";
                if (targeted && (!triggerOrigin && (!Enum.TryParse<Script.Enums.CardZone>(input.ExploreZone, out var zone) ||
                    zone.ToString() != input.ExploreZone || !Enum.IsDefined(zone)) ||
                    !Regex.IsMatch(input.ExploreBranch ?? "", @"\A(forbidden|(play|activate|establish|deploy|reveal|advance|trigger)(:mode:[0-9]{1,5})?)\z") ||
                    input.ExploreBranch == "forbidden" && (input.ExploreZone != "Hand" || input.ExploreEffect != null) ||
                    (input.ExploreBranch.Contains(":mode:") || input.ExploreBranch is "activate" or "trigger") &&
                    string.IsNullOrWhiteSpace(input.ExploreEffect)))
                    throw new InvalidDataException("探索分支、来源区或效果标识无效");
                if (!Regex.IsMatch(input.ExploreCard ?? "", @"\A[A-Z]{2,4}[0-9]{2,4}\z") ||
                    input.Seats.Any(s => s.Difficulty != BotDifficulty.Normal))
                    throw new InvalidDataException("探索需要牌号和两席普通难度");
            }
            else if (input.ExploreCard != null || input.ExploreSeat != 1 || targeted)
                throw new InvalidDataException("非探索任务不能使用探索参数");
            return input with { Seats = input.Seats.Select(s => s.Resolve()).ToArray() };
        }

        // Reproduction uses the frozen deck bodies even if the source file is later edited or removed.
        internal BotExperiment Frozen() => this with
        {
            Seats = Seats.Select(seat => seat with { DeckPath = null }).ToArray()
        };
    }
}
