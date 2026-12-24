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
        internal const string Click = "mouse_click";
        internal const string Draw = "card_draw";
        internal const string Move = "card_play";
        internal const string Shuffle = "card_shuffle";
        internal const string Phase = "phase_advance";
        internal const string StackAdd = "stack_add";
        internal const string StackResolve = "stack_resolve";
        // 非重复微调音高循环：避免连续抽牌/落牌/点击完全同音发僵；阶段横幅保持 1.0 对齐时长。
        private static readonly float[] PitchCycle = { 0.97f, 1.03f, 0.99f, 1.04f, 0.96f, 1.01f };
        private int _pitchStep;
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
                Play(Click);
        }

        public override void _Input(InputEvent ev) => HandleClick(ev);

        internal static void Play(string id) => _current?.EmitClip(id);

        // A source checkout may contain .import metadata without any .godot/imported
        // files. dotnet build does not run Godot's importer. In a PCK the original
        // WAV is normally absent, and ResourceLoader resolves its imported sample.
        internal static AudioStream LoadClip(string id)
        {
            string path = $"res://Assets/Audio/SFX/{id}.wav";
            if (FileAccess.FileExists(path))
            {
                var wav = AudioStreamWav.LoadFromFile(path);
                if (wav != null && wav.GetLength() > 0) return wav;
            }
            return ResourceLoader.Exists(path) ? GD.Load<AudioStream>(path) : null;
        }

        internal static string Preview()
        {
            if (_current == null) return "音效播放器未启动，请检查客户端版本。";
            if (_current._volume == 0) return "已静音，向右拖动可恢复声音。";
            const string id = Move;
            Play(id);
            string driver = AudioServer.GetDriverName();
            bool loaded = _current._clips.ContainsKey(id);
            GD.Print($"[GameSfx] preview loaded={loaded} driver={driver} output={AudioServer.OutputDevice} volume={_current._volume}%");
            if (!loaded) return "试听文件加载失败，请检查客户端音效资源。";
            if (driver == "Dummy") return "当前客户端没有可用的音频输出，请连接音频设备后重启。";
            if (AudioServer.IsBusMute(0)) return "游戏主音轨已静音。";
            return $"试听音效已加载　·　{driver}　·　{(AudioServer.OutputDevice == "Default" ? "系统默认设备" : AudioServer.OutputDevice)}";
        }

        // No queued sounds: a cluster of movements should sound like one gesture.
        internal static bool ShouldSkip(string id, ulong now, bool voicesFull, IReadOnlyDictionary<string, ulong> last)
        {
            bool Recent(string cue, ulong ms) => last.TryGetValue(cue, out var at) && now - at < ms;
            // 每次横幅都要起音，允许与上一声和洗牌声重叠。
            if (id == Phase) return false;
            return voicesFull || (id switch
            {
                Click => Recent(Click, 45),
                Shuffle => Recent(Shuffle, 700),
                StackAdd => Recent(StackAdd, 160),
                StackResolve => Recent(StackResolve, 160),
                Draw => Recent(Draw, 200) || Recent(Move, 120) || Recent(Shuffle, 550),
                Move => Recent(Move, 200) || Recent(Shuffle, 550),
                _ => true
            });
        }

        private float NextPitch(string id)
        {
            if (id == Phase) return 1f;
            int step = _pitchStep++;
            if (id == Shuffle) return 0.98f + (step % 3) * 0.02f;
            return PitchCycle[step % PitchCycle.Length];
        }

        // 浏览器尚未解锁音频或后台暂停混音时，Playing 会一直为真，Finished 也不会触发。
        // 保留四路常驻和四路阶段重叠。满载期间丢弃新音效，不把旧事件积压到下一局。
        internal static bool WebVoiceLimitReached(int count, bool hasIdleVoice)
            => !hasIdleVoice && count >= 8;

        private void EmitClip(string id)
        {
            if (_quitting || _volume == 0) return;
            ulong now = Time.GetTicksMsec();
            var voice = _voices.Find(v => !v.Playing);
            if (OS.HasFeature("web") && WebVoiceLimitReached(_voices.Count, voice != null)) return;
            if (ShouldSkip(id, now, voice == null && _voices.Count >= 4, _last)) return;
            if (!_clips.TryGetValue(id, out var clip))
            {
                clip = LoadClip(id);
                if (clip == null)
                {
                    GD.PushWarning($"[GameSfx] Cannot load res://Assets/Audio/SFX/{id}.wav");
                    return;
                }
                _clips[id] = clip;
            }
            if (voice == null)
            {
                // Web sample playback bypasses bus effects. Use the same mixer on all platforms.
                voice = new AudioStreamPlayer { Bus = BusName, PlaybackType = AudioServer.PlaybackType.Stream };
                AddChild(voice);
                if (_voices.Count >= 4)
                {
                    // 突发推进临时扩容，播放完归还节点，常驻池仍为四路。
                    voice.Finished += () =>
                    {
                        _voices.Remove(voice);
                        voice.QueueFree();
                    };
                }
                _voices.Add(voice);
            }
            voice.Stream = clip;
            voice.PitchScale = NextPitch(id);
            _last[id] = now;
            voice.Play();
        }
    }
}
