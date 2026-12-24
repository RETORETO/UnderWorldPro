using System;
using System.IO;
using System.Linq;
using Script.IO;
using Script.Net.Lobby;

namespace Script.Net.Godot
{
    public partial class LocalMatchLauncher
    {
        private MatchHost _currentMatch;
        private string _importFailure;
        private Action<string> _onImportFailed;
        private bool _observationEnded;
        private BotHandInspection[] _restoredHands;
        internal bool UsesSave { get; private set; }
        internal bool RecordsChallenge => Challenge != null && !UsesSave;
        internal bool BotsPaused { get; private set; }
        internal bool SaveLimitReached => _currentMatch?.SaveLimitReached == true;
        internal bool CanExport => IsInMatchStage && _currentMatch?.CanExport == true;

        internal void ExportBattle(Action<string> write)
        {
            if (!IsInMatchStage || _currentMatch == null)
                throw new InvalidOperationException("当前没有单人对局。");
            var save = _currentMatch.ExportLocalSave();
            save.Bot1 = Seat1IsBot ? BotDeckCatalog.ProfileIdOf(_seat1DeckPath) ?? "custom" : null;
            save.Bot2 = Seat2IsBot ? BotDeckCatalog.ProfileIdOf(_seat2DeckPath) ?? "custom" : null;
            save.Strategy1 = Seat1Bot?.Release?.Version;
            save.Strategy2 = Bot?.Release?.Version;
            save.Level1 = (int)Seat1BotDifficulty;
            save.Level2 = (int)Seat2BotDifficulty;
            save.Challenge = Challenge?.Id;
            write(save.Encode());
            UsesSave = true;
            EndObservation();
        }

        private static string BotPath(string id, int level, DeckList saved, string version)
        {
            if (level is < 0 or > 2) throw new InvalidDataException("未知的 BOT 难度。");
            if (id == null) return null;
            if (id == "custom" && version == "baseline") return null;
            // 文件只保存内置策略编号。禁止将存档传入的任意路径交给 BOT 读取。
            var profile = BotDeckCatalog.Profiles.FirstOrDefault(p => p.Id == id);
            if (profile == null || DeckListLoader.ToJsonText(DeckListLoader.Load(profile.DeckPath)) != DeckListLoader.ToJsonText(saved))
                throw new InvalidDataException("BOT 卡组已变更，无法按原策略读取该存档。");
            if (BotRelease.Resolve(profile.DeckPath, (BotDifficulty)level).Version != version)
                throw new InvalidDataException("BOT 策略版本已变更，无法按原策略读取该存档。");
            return profile.DeckPath;
        }

        internal void ImportBattle(string text, Action<string> onFailed = null)
        {
            if (!IsWaitingDecksStage) throw new InvalidOperationException("请在单人房间中导入存档。");
            var save = BattleSave.Decode(text);
            var path1 = BotPath(save.Bot1, save.Level1, save.Deck1, save.Strategy1);
            var path2 = BotPath(save.Bot2, save.Level2, save.Deck2, save.Strategy2);
            var rival = SoloChallenge.Rivals.FirstOrDefault(r => r.Id == save.Challenge);
            if (save.Challenge != null && (rival == null || rival.Id != save.Bot2 || save.Bot1 != null))
                throw new InvalidDataException("存档中的挑战对手无效。");

            UsesSave = true;
            _onImportFailed = onFailed;
            Challenge = rival;
            Seat1IsBot = save.Bot1 != null;
            Seat2IsBot = save.Bot2 != null;
            Seat1BotDifficulty = (BotDifficulty)save.Level1;
            Seat2BotDifficulty = (BotDifficulty)save.Level2;
            _seat1DeckPath = path1;
            _seat2DeckPath = path2;
            _host.LocalFactory.LocalResume = save;
            // 沿用正常开局的双席卡组校验。玩家无需保存原卡组文件。
            _room1 = _room2 = null;
            _seat1.Send(Select(save.Deck1));
            _seat2.Send(Select(save.Deck2));
            StartWithSubmittedDecks(path1, path2);

            static LobbyRequest Select(DeckList deck) => new()
            {
                Kind = LobbyRequestKind.SelectDeck, DeckName = deck.DeckName,
                DeckJson = DeckListLoader.ToJsonText(deck)
            };
        }

        private void ConfigureLocalBots(GameInitializer game)
        {
            _restoredHands = new BotHandInspection[3];
            if (Seat1Bot?.Difficulty == BotDifficulty.Hard)
                HardBotLibraryPolicy.Attach(game, 1, Seat1Bot.Archetype);
            if (Bot?.Difficulty == BotDifficulty.Hard)
                HardBotLibraryPolicy.Attach(game, 2, Bot.Archetype);
        }

        private void ReplayInspection(GameInitializer game, ChoiceRequest request)
        {
            int seat = request.PlayerId;
            if ((seat == 1 ? Seat1Bot : Bot)?.Archetype != "yellow-white-spells") return;
            // 仅重放该席确实收到过的检视信息。撤销点之后揭示的卡不会进入记忆。
            var view = game.BuildSnapshotFor(seat);
            var visible = SnapshotFilter.ProjectChoiceTargets(request, seat, game.CardManager);
            (_restoredHands[seat] ??= new()).Observe(view, seat, visible);
        }

        private void EndObservation()
        {
            // 原分支的示范和出牌统计已经失效，换引擎前先退订，避免写出一局混合记录。
            _observationEnded = true;
            _currentMatch?.Training?.Cancel("saved-or-rewound");
            _demo?.Finish(null, "撤销");
            _demo = null;
            _playStatistics?.Dispose();
            _playStatistics = null;
        }

        private void PauseIfBotToAct()
        {
            var gateway = _currentMatch.Gateway;
            BotsPaused = gateway.PendingCount() == 0
                ? IsBotSeat(_currentMatch.Game.TurnManager.PriorityPlayerId)
                : (IsBotSeat(1) && gateway.PendingCount(1) > 0)
                  || (IsBotSeat(2) && gateway.PendingCount(2) > 0);
            if (BotsPaused) _currentMatch.Clock.ClearAll();
        }

        internal void ContinueBots()
        {
            if (!BotsPaused || _currentMatch == null || _currentMatch.IsOver) return;
            BotsPaused = false;
            if (_currentMatch.Gateway.PendingCount() == 0)
                _currentMatch.Clock.Reset(_currentMatch.Game.TurnManager.PriorityPlayerId, _currentMatch.Now());
            else for (int seat = 1; seat <= 2; seat++)
            {
                if (_currentMatch.Gateway.PendingCount(seat) == 0) continue;
                _currentMatch.Clock.Reset(seat, _currentMatch.Now());
                if (IsBotSeat(seat)) _currentMatch.ResendPendingChoices(seat);
            }
        }
    }
}
