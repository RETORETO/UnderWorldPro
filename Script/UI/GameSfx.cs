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

        public override void _Ready()
        {
            _current = this;
            ProcessMode = ProcessModeEnum.Always;
            GetTree().NodeAdded += WatchWindow;
            GetTree().NodeRemoved += UnwatchWindow;
        }

        public override void _ExitTree()
        {
            GetTree().NodeAdded -= WatchWindow;
            GetTree().NodeRemoved -= UnwatchWindow;
            if (_current == this) _current = null;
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
                voice = new AudioStreamPlayer();
                AddChild(voice);
                _voices.Add(voice);
            }
            voice.Stream = clip;
            voice.PitchScale = pitch;
            voice.VolumeDb = id == "mouse_click" ? -5f : -3f;
            voice.Play();
        }
    }
}
