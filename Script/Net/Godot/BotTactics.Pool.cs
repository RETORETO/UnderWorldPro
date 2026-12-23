using System;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.IO;
using static CombatManager;
using static TurnManager.TurnPhase;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        internal const string KeeperTrial = "bell-keeper-cargo";
        internal const string RadioTrial = "radio-safe";
        internal const string KeeperSetupTrial = "bell-keeper-setup";
        internal const string RadioSetupTrial = "radio-setup";
        internal const string RadioBalance = "radio-balance";
        internal const string RadioReserve = "radio-reserve";
        private readonly bool _balanceRadio, _reserveRadio;
        internal const string RadioPurple = "radio-purple";
        private readonly bool _purplePlan;
        internal const string RadioHandSafe = "radio-hand";
        private readonly bool _radioHandSafe;
        internal const string Radio128 = "radio-128";
        internal const string RadioHatch = "radio-hatch";
        internal const string RadioGuard = "radio-guard";
        internal const string RadioNest = "radio-nest";
        internal static bool ExtendedRadio(string id) => id is RadioReserve or RadioBalance or RadioPurple or RadioHandSafe or Radio128 or RadioHatch or RadioGuard or RadioNest;
        private readonly bool _hatch, _guardRadio;
        internal const string RadioCocoon = "radio-cocoon";
        private readonly bool _radioCocoon;
        internal const string RadioLong = "radio-long";
        internal const string RadioRush = "radio-rush";
        internal const string RadioEarly = "radio-early";
        internal const string RadioBoth = "radio-both";
        private readonly bool _rush, _earlyRadio;
        internal const string RadioSync = "radio-sync";
        internal const string RadioChain = "radio-chain";
        internal const string KeeperEyes = "bell-keeper-eyes";
        internal const string MageTrial = "bell-mages-covert";
        private readonly string _trialVersion;
        internal static string ParentStyle(string version) => version switch
        {
            _ when ExtendedRadio(version) => NightmareVersion,
            KeeperTrial or KeeperSetupTrial or KeeperEyes => ModernBell, RadioTrial or RadioSetupTrial or RadioChain or RadioSync or RadioCocoon or RadioLong or RadioEarly or RadioRush or RadioBoth => NightmareVersion, MageTrial => SilencerVersion, _ => version
        };

        internal const string SilencerVersion = "bell-mages-v2";
        internal const string NightmareVersion = "radio-v2";
        internal static bool UsesThrone(string version) =>
            version is ThroneVersion or ThroneResponse || IsMixedThrone(version);

        internal static string DecisionStyle(string version, string fallback) => version switch
        {
            _ when ExtendedRadio(version) => version,
            RadioCocoon or RadioLong or RadioEarly or RadioRush or RadioBoth or KeeperEyes or RadioSync or RadioChain or KeeperTrial or KeeperSetupTrial or RadioTrial or RadioSetupTrial or MageTrial or ModernBell or ThroneResponse or FleetControl or SilencerVersion or NightmareVersion => version,
            _ when IsMixedThrone(version) => version,
            RevivalEndVersion => RevivalEndStyle,
            RevivalVersion => RevivalStyle,
            RadioVersion => RadioStyle,
            MageVersion => MageStyle,
            _ => fallback
        };

        private readonly string _poolVersion;
        internal static string BasePoolStyle(string id) => ParentStyle(id) switch
        {
            ModernBell => "red-black-bell",
            ThroneResponse => "generic",
            _ when IsMixedThrone(id) => "generic",
            SilencerVersion => MageStyle,
            NightmareVersion => RadioStyle,
            _ => id,
        };

        private bool FriendlyLockCost(string area) => _field[area].Any(c => c.ControllerId == _seat && Character(c) &&
            !c.PrintedEffectsSuppressed && (IsCard(c, "XQ005") || IsCard(c, "JZ040") || IsCard(c, "JC003")));

        internal int SilencerDeployment(ZoneCardRef c, string area, int available)
        {
            if (_poolVersion != SilencerVersion || !IsCard(c, "XQ001")) return 0;
            if (_snapshot.TurnCount < 3 || FriendlyLockCost(area)) return -100;
            // Existing commitments and the visible prize are evidence, not knowledge of a hidden card.
            var (mine, theirs) = ClaimMarks(area);
            int bodies = _field[area].Count(k => k.ControllerId == 3 - _seat && (k.IsCovert || Character(k)));
            return (available >= 3 ? 67 : 21) + 8 * Math.Min(3, bodies) + 6 * Prize(area).Score +
                Math.Min(15, (mine + theirs) * 3) + (IsWinningClaim(area, 3 - _seat) ? 25 : 0);
        }

        internal int? SilencerReveal(ZoneCardRef c, bool threatened)
        {
            if (_poolVersion != SilencerVersion || !IsCard(c, "XQ001")) return null;
            if (c.IsTapped || FriendlyLockCost(c.ZoneDetailId)) return 0;
            foreach (var e in _stack)
            {
                if (!IsEnemy(e) || e.BoardArrival is not { Attachment: false, AlreadyInvalid: false } a ||
                    a.AreaUid != c.ZoneDetailId || string.IsNullOrEmpty(e.SourceTemplateUid) ||
                    CardTemplateLookup.ResolveByUid(e.SourceTemplateUid) is not PlayerCardData role) continue;
                if (role.EffectDataList.Any(effect => effect.Timing == EffectTiming.EnterTrigger)) return 205;
            }
            if (threatened) return 96;
            if (_phase != PreCombat || _stack.Length != 0) return 0;
            int gap = Total(c.ZoneDetailId, 3 - _seat, CombatType.Investigation) -
                Total(c.ZoneDetailId, _seat, CombatType.Investigation);
            return gap == 0 ? 73 : 0;
        }

        private bool RecyclableToken(ZoneCardRef c) => c != null && c.ControllerId == _seat &&
            IsCard(c, "TK005") && Character(c) && RemainingDefense(c) == 1;

        private int TokenCargo(ZoneCardRef token) => _cards.Count(c => c.Zone == CardZone.SealedZone &&
            c.SealedByUid == token.Uid && c.OwnerId == _seat && !IsCard(c, "JC100"));

        private bool CanUseToken(int mana)
        {
            if (mana < 1 || _trialVersion == RadioSync && mana == 2 || !_cards.Any(c => c.Zone == CardZone.AssetZone && c.ZoneOwnerId == _seat &&
                Template(c)?.Colors.Contains(CardColor.Purple) == true) || !RadioLive("WM066") || !RadioLive("WM095") ||
                !_cards.Any(c => RadioHand(c) && IsCard(c, "JC100"))) return false;
            if (mana >= 3) return _stack.Any(e => e.EffectId == RadioReturn && !IsEnemy(e) &&
                _cards.Any(k => k.SealedByUid == e.SourceUid && k.Zone == CardZone.SealedZone && k.OwnerId == _seat));
            // Price in the loss of the original token and the shifter returning to hand.
            return _snapshot.FirstPlayerId == _seat && _snapshot.AreaCards.Any(a =>
                IsWinningClaim(a.Uid, _seat) && Pending(a.Uid, CombatType.Power) &&
                NeededPower(a.Uid) == 1 && !_field[a.Uid].Any(k => k.ControllerId == _seat &&
                    (IsCard(k, "WM004") || IsCard(k, "TK005"))));
        }

        private double? TokenCycle(string uid, string effect, int mana, bool ownStep, int slots)
        {
            if (!ownStep || mana < 1 || _stack.Any(e => IsEnemy(e) || e.SourceUid != uid || e.EffectId != RadioReturn))
                return null;
            bool loaded = _cards.Any(c => RecyclableToken(c) && TokenCargo(c) > 0);
            if (!CanUseToken(mana) && !(loaded && _stack.Length > 0 && _cards.Any(c => RadioHand(c) && IsCard(c, "JC100"))))
                return null;
            bool finisher = mana < 3;
            if (!loaded && (!finisher || _stack.Length != 0 || slots < 2 || !_cards.Any(RecyclableToken) ||
                !_cards.Any(c => RadioHand(c) && IsCard(c, "XQ041") && RadioMaterial(c, RadioReturn, mana) > 0)))
                return null;
            if (loaded && !finisher && slots < 2) return null;
            if (effect == RadioFlash) return 0;
            return 230;
        }
    }
}
