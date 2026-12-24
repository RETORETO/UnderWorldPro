using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Godot;
using Script.IO;
using Kind = Script.Net.PlayerIntent.Kind;

namespace Script.Net.Godot
{
    // 只在本地装配器使用。无文件路径、账号、房间凭据或可以覆盖胜负记录的字段。
    internal sealed class BattleSave
    {
        internal const int CurrentVersion = 1;
        internal const int MaxBytes = 4 * 1024 * 1024;
        internal const int MaxSteps = 10000;
        private static readonly JsonSerializerOptions Json = new()
        {
            IncludeFields = true, IgnoreReadOnlyProperties = true, MaxDepth = 16,
        };
        public int Version;
        public int Seed;
        public DeckList Deck1, Deck2;
        public string Bot1, Bot2, Strategy1, Strategy2, Challenge;
        public int Level1, Level2;
        public List<BattleStep> Steps;
        public int UndoFloor;
        public string State;

        internal static string Fingerprint(GameInitializer game)
        {
            var snap = game.BuildSnapshot();
            snap.PublicHistoryMatchId = null; // 每次创建引擎都会重新分配
            return SnapshotSerializer.Serialize(snap).Sha256Text();
        }

        internal string Encode()
        {
            Validate();
            var json = JsonSerializer.Serialize(this, Json);
            if (Encoding.UTF8.GetByteCount(json) > MaxBytes) throw new InvalidDataException("存档超过 4 MB。");
            return json;
        }

        internal static BattleSave Decode(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || Encoding.UTF8.GetByteCount(text) > MaxBytes)
                throw new InvalidDataException("存档为空或超过 4 MB。");
            BattleSave result;
            try { result = JsonSerializer.Deserialize<BattleSave>(text.TrimStart('\uFEFF'), Json); }
            catch (JsonException) { throw new InvalidDataException("存档格式不正确或文件已损坏。"); }
            if (result == null) throw new InvalidDataException("存档为空。");
            result.Validate();
            return result;
        }

        private void Validate()
        {
            if (Version != CurrentVersion) throw new InvalidDataException("不支持这个存档版本。");
            if (State?.Length != 64 || Steps == null || Steps.Count is < 2 or > MaxSteps || UndoFloor < 0 || UndoFloor > Steps.Count)
                throw new InvalidDataException("存档缺少对局记录或超出长度限制。");
            CheckDeck(Deck1);
            CheckDeck(Deck2);
            foreach (var step in Steps)
            {
                if (step == null || step.Seat is not (1 or 2) || (step.Action == null) == (step.Reply == null))
                    throw new InvalidDataException("无效的对局操作。");
                if (step.Action is { } action)
                {
                    if (action.PlayerId != step.Seat || action.Args == null || action.Args.Count > 512 ||
                        action.Args.Any(a => a?.Length > 1024) ||
                        action.IntentKind is not (Kind.MulliganReport or Kind.Pass or Kind.PlayCard or Kind.DeployCovert
                            or Kind.EstablishAsset or Kind.RevealCovert or Kind.ActivateAbility or Kind.ActivateAreaAbility
                            or Kind.TapForMana or Kind.AdvancePlan or Kind.InspectByHover) && !IsBoardSetup(action))
                        throw new InvalidDataException("存档含不支持的调试命令或非法操作。");
                }
                else if (step.Reply.RequestId?.StartsWith("req_", StringComparison.Ordinal) != true ||
                    step.Reply.RequestId.Length > 24 || step.Reply.SelectedUid?.Length > 1024 ||
                    step.Reply.SelectedUids?.Count > 1024 || step.Reply.BottomUids?.Count > 1024 ||
                    step.Reply.SelectedIndices?.Count > 1024 || step.Reply.SelectedAreaUids?.Count > 1024 ||
                    step.Reply.SelectedAmounts?.Count > 1024 || step.Reply.SelectedTraumaAmounts?.Count > 1024 ||
                    step.Reply.SelectedAmounts?.Any(n => n is < -10000 or > 10000) == true ||
                    step.Reply.SelectedTraumaAmounts?.Any(n => n is < 0 or > 10000) == true)
                    throw new InvalidDataException("无效的决策记录。");
            }
        }

        // 单机测试常用的摆盘操作。不能从外部文件提交任意命令或调用旧快照回滚。
        private static bool IsBoardSetup(PlayerIntent action)
        {
            if (action.IntentKind != Kind.DebugCommand || action.Args is not [string command] ||
                command.Length > 256 || command.Contains('\n') || command.Contains('\r')) return false;
            string[] args = command.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (args.Length == 0 || args.Any(token => WebSafeText.TryParseInt(token, out int n) &&
                n is < -512 or > 512)) return false;
            return WebSafeText.ToLowerAscii(args[0]) is "jump" or "jumpto" or "move" or "draw" or
                "player1draw" or "player2draw" or "tap" or "untap" or "flip" or "marker" or "placemarker" or
                "damage" or "trauma" or "kill" or "heal" or "reset" or "setassetfromdeck" or "covert" or
                "addarea" or "replacearea" or "swaparea" or "attach" or "detach" or "attacharea" or "seal" or
                "sealarea" or "returnhandtodeck" or "list" or "deck" or "printdeck";
        }

        private static void CheckDeck(DeckList deck)
        {
            static bool ValidPath(string path) => path != null && path.Length < 256 &&
                path.StartsWith("res://Cards/Data/", StringComparison.Ordinal) &&
                path.EndsWith(".tres", StringComparison.Ordinal) &&
                !path.Contains("..", StringComparison.Ordinal) && !path.Contains('\\');
            if (deck?.Cards == null || deck.Councils?.Count != 1 ||
                deck.Cards.Concat(deck.Councils).Any(e => e == null || !ValidPath(e.TemplatePath) || e.Copies is < 1 or > 512) ||
                deck.Cards.Sum(e => (long)e.Copies) > 512 ||
                !string.IsNullOrEmpty(deck.CoreCharacterPath) && !ValidPath(deck.CoreCharacterPath))
                throw new InvalidDataException("存档中的卡组路径或张数无效。");
            if (!new GameDeckValidator().Validate(DeckListLoader.ToJsonText(deck), null, out _, out _, out _, out var error))
                throw new InvalidDataException($"存档卡组校验失败：{error}");
        }
    }
}
