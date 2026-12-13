using Godot;
using System.Collections.Generic;

namespace Script.UI
{
    // Shared between menus and matches. Only load clips that have actually been requested.
    public partial class GameSfx : Node
    {
        private static GameSfx _current;
        private readonly Dictionary<string, AudioStream> _clips = new();
        private readonly Dictionary<string, ulong> _last = new();
        private readonly List<AudioStreamPlayer> _voices = new();
        private bool _disconnected;
        private bool _quitting;
        private const string BusName = "GameSFX";
        private const string SettingsPath = "user://audio.cfg";
        internal const int DefaultVolume = 100;
        internal const int MaxVolume = 200;
        private AudioEffectAmplify _gain;
        private int _volume = DefaultVolume;
        internal static int VolumePercent => _current?._volume ?? DefaultVolume;

        public override void _Ready()
        {
            _current = this;
            // Keep gain before the limiter so simultaneous cues cannot overload the master.
            int bus = AudioServer.BusCount;
            AudioServer.AddBus();
            AudioServer.SetBusName(bus, BusName);
            AudioServer.SetBusSend(bus, "Master");
            _gain = new AudioEffectAmplify();
            AudioServer.AddBusEffect(bus, _gain);
            AudioServer.AddBusEffect(bus, new AudioEffectHardLimiter { CeilingDb = -1f });
            var config = new ConfigFile();
            if (config.Load(SettingsPath) == Error.Ok)
                SetVolume((int)config.GetValue("audio", "sfx_percent", DefaultVolume));
            ProcessMode = ProcessModeEnum.Always;
            GetTree().NodeAdded += WatchWindow;
            GetTree().NodeRemoved += UnwatchWindow;
        }

        public override void _ExitTree()
        {
            GetTree().NodeAdded -= WatchWindow;
            GetTree().NodeRemoved -= UnwatchWindow;
            if (_current == this) _current = null;
            StopVoices();
            int bus = AudioServer.GetBusIndex(BusName);
            if (bus > 0) AudioServer.RemoveBus(bus);
        }

        internal static void SetVolume(int percent)
        {
            if (_current == null) return;
            percent = Mathf.Clamp(percent, 0, MaxVolume);
            _current._volume = percent;
            _current._gain.VolumeLinear = Mathf.Max(1, percent) / 100f;
            AudioServer.SetBusMute(AudioServer.GetBusIndex(BusName), percent == 0);
        }

        internal static bool SaveVolume()
        {
            var config = new ConfigFile();
            config.SetValue("audio", "sfx_percent", VolumePercent);
            return config.Save(SettingsPath) == Error.Ok;
        }

        private void StopVoices()
        {
            foreach (var voice in _voices)
            {
                voice.Stop();
                voice.Stream = null;
            }
            _clips.Clear();
            _last.Clear();
        }

        // AudioServer 在后续混音周期释放播放对象。等到 _ExitTree 才停止，退出时可能仍有 WAV 在用。
        public static void QuitFromMenu(SceneTree tree)
        {
            if (_current == null || _current._voices.Count == 0)
            {
                tree.Quit();
                return;
            }
            if (_current._quitting) return;
            _current._quitting = true;
            _current.StopVoices();
            tree.CreateTimer(0.05, ignoreTimeScale: true).Timeout += () => tree.Quit();
        }

        // Modal windows own their input viewport, so root _Input alone misses clicks there.
        private void WatchWindow(Node child)
        {
            if (child is Window window) window.WindowInput += HandleClick;
        }

        private void UnwatchWindow(Node child)
        {
            if (child is Window window) window.WindowInput -= HandleClick;
        }

        private void HandleClick(InputEvent ev)
        {
            if (ev is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right })
                Play("mouse_click");
        }

        public override void _Input(InputEvent ev)
        {
            HandleClick(ev);
            if (ev is InputEventKey { Pressed: true, Echo: false } key && key.IsActionPressed("ui_accept")
                && GetViewport().GuiGetFocusOwner() is BaseButton { Disabled: false })
                Play("ui_confirm");
        }

        public static void ConnectionChanged(bool connected)
        {
            if (_current == null || _current._disconnected != connected) return;
            _current._disconnected = !connected;
            Play(connected ? "net_restored" : "net_lost");
        }

        public static void Play(string id, float pitch = 1f) => _current?.EmitClip(id, pitch);

        private void EmitClip(string id, float pitch)
        {
            if (_quitting || _volume == 0) return;
            ulong now = Time.GetTicksMsec();
            ulong interval = id switch
            {
                "mouse_click" => 20, "target_pick" or "deck_add" => 40,
                "input_ready" => 350, _ => 100
            };
            if (_last.TryGetValue(id, out var last) && now - last < interval) return;
            _last[id] = now;
            if (!_clips.TryGetValue(id, out var clip))
            {
                var path = $"res://Assets/Audio/SFX/{id}.wav";
                clip = ResourceLoader.Exists(path) ? GD.Load<AudioStream>(path) : null;
                _clips[id] = clip;
                if (clip == null) GD.PushWarning($"Missing sound: {path}");
            }
            if (clip == null) return;
            bool result = id is "match_win" or "match_loss";
            if (result)
                foreach (var v in _voices) v.Stop();
            var voice = _voices.Find(v => !v.Playing);
            if (voice == null)
            {
                if (_voices.Count >= 12) return;
                // Web sample playback bypasses bus effects. Use the same mixer on all platforms.
                voice = new AudioStreamPlayer { Bus = BusName, PlaybackType = AudioServer.PlaybackType.Stream };
                AddChild(voice);
                _voices.Add(voice);
            }
            voice.Stream = clip;
            voice.PitchScale = pitch;
            voice.VolumeDb = id switch
            {
                "mouse_click" => 7f,
                "card_draw" => 9f,
                "ui_confirm" or "pass_manual" or "card_pick" or "target_pick" => 6f,
                "damage_apply" => 0f,
                "input_ready" or "turn_start" or "match_win" or "match_loss" => 2f,
                _ => 4f
            };
            voice.Play();
        }
    }
}
