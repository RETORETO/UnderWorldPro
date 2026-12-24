using Godot;
using Script.Net;
using System.Collections.Generic;

namespace Script.UI;

internal enum Rim { None, Hover, Ready, Source, Asset, Covert, Grid, Target, Pick, Damage, Trauma, AttachSignal, SealSignal, ActionReady, DualReady }
internal readonly record struct StackMark(int Own = 0, int Attached = 0, int Seal = 0,
    int Extra = 0, int Kind = 0, bool Focus = false, int FocusKind = 0);

internal partial class CardGlow : Control
{
    internal static readonly Color Gold = new("ffd66b"), Cyan = new("52f4ec"), Purple = new("bf97ff"),
        Blue = new("75baff"), Pink = new("ff99dc"), Green = new("61e99b"), Red = new("ff665e"), Rose = new("ff6097");
    private static readonly Color[] Palette = { Colors.Transparent, new("e8f4ff"), Green, Purple,
        new("56da87"), new("9982f5"), Gold, Gold, Cyan, Red, Rose, Blue, Pink, new("ffb748"), new("ffb748") };
    private static readonly Dictionary<(Rim, bool, bool), ShaderMaterial> Materials = new();
    private static Texture2D _readyIcon, _actionIcon;
    internal CardCue Cue { get; private set; }
    private static Shader _shader;
    private static bool? _motion;
    private const string Path = "user://card_glow.cfg";
    internal static bool Motion
    {
        get
        {
            if (_motion.HasValue) return _motion.Value;
            using var cfg = new ConfigFile();
            return (_motion = cfg.Load(Path) != Error.Ok || cfg.GetValue("glow","motion",true).AsBool()).Value;
        }
        set
        {
            _motion = value;
            using var cfg = new ConfigFile();
            cfg.SetValue("glow","motion",value);
            cfg.Save(Path);
            foreach (var m in Materials.Values) m.SetShaderParameter("motion", value);
        }
    }

    // Shared materials. TIME animates only the narrow rim. No per-card process callback.
    private static ShaderMaterial MaterialFor(Rim mode, bool hover, bool top)
    {
        var key = (mode, hover, top);
        if (Materials.TryGetValue(key, out var cached)) return cached;
        _shader ??= new Shader { Code = """
            shader_type canvas_item;
            render_mode unshaded;
            uniform vec4 ink : source_color;
            uniform bool motion;
            uniform bool dual;
            uniform vec4 quick : source_color;
            uniform bool dashed;
            uniform bool breathe;
            uniform bool sweep;
            uniform bool corners_only;
            uniform bool bottom_only;
            uniform float weight;
            uniform float power_scale;
            varying vec2 border_px;
            void vertex(){
                border_px = vec2(length(MODEL_MATRIX[0].xy),length(MODEL_MATRIX[1].xy))*10.0;
            }
            void fragment(){
                vec2 size_px = 1.0 / max(fwidth(UV), vec2(0.00001));
                vec2 p = (UV - 0.5) * size_px;
                vec2 q = abs(p) - (size_px * 0.5 - border_px);
                // The action strip contributes zero alpha outside this band.
                if (bottom_only && (p.y < 0.0 || q.y < -10.0 || q.x > q.y)) discard;
                vec2 outside = max(q + 3.0,vec2(0.0));
                float d = min(max(q.x,q.y)+3.0,0.0)+length(outside)-3.0;
                if (d < -10.0) discard;
                float corner = smoothstep(-19.0,-14.0,min(q.x,q.y));
                float t = motion ? TIME : 0.0;
                float a = power_scale;
                if (corners_only) a *= corner;
                if (bottom_only) a *= smoothstep(0.0,8.0,-q.x);
                if (dashed) a *= mix(0.1,1.0,step(0.34,fract((p.x+p.y)*0.065-t*0.52)));
                if (breathe && motion) a *= 0.83 + 0.17*sin(t*2.618);
                float spark = 0.0;
                if (sweep && motion) spark = pow(max(0.0,cos(atan(p.y,p.x+0.0001)-t*2.244)),12.0);
                float core = 1.0-smoothstep(weight+corner-0.65,weight+corner+0.35,abs(d));
                float glow = exp(-abs(d)*0.26) * (0.70+spark) * (1.0-smoothstep(7.0,10.0,d));
                vec3 tint = dual ? mix(ink.rgb,quick.rgb,smoothstep(-3.0,3.0,p.x)) : ink.rgb;
                vec3 rgb = mix(tint,vec3(1.0),min(1.0,core*(0.15+corner*0.34)+spark));
                COLOR = vec4(rgb, COLOR.a * min(1.0,(core+glow)*a));
            }
            """ };
        var m = new ShaderMaterial { Shader = _shader };
        m.SetShaderParameter("ink",Palette[(int)mode]);
        m.SetShaderParameter("motion",Motion);
        m.SetShaderParameter("dashed",mode is Rim.Asset or Rim.Covert);
        bool bottom = mode is Rim.Ready or Rim.ActionReady or Rim.DualReady;
        m.SetShaderParameter("dual",mode == Rim.DualReady);
        m.SetShaderParameter("quick",Green);
        m.SetShaderParameter("breathe",bottom || mode is Rim.Target or Rim.SealSignal);
        m.SetShaderParameter("sweep",(mode == Rim.Source || mode == Rim.AttachSignal) && top);
        m.SetShaderParameter("corners_only",mode == Rim.Grid && !hover);
        m.SetShaderParameter("bottom_only",bottom);
        m.SetShaderParameter("weight",!bottom && mode >= Rim.Pick ? 1.65f : 1.1f);
        m.SetShaderParameter("power_scale",hover ? 1.45f : mode == Rim.Grid ? .65f : mode == Rim.Source && !top ? .74f : 1f);
        return Materials[key] = m;
    }

    internal Rim Mode { get; private set; }
    internal StackMark Mark { get; private set; }
    private ColorRect _rim;
    private bool _hover, _ready, _locked;
    private Tween _fade;
    private ColorRect _signal;
    // The focused stack entry takes precedence over the top entry on the same host.
    private bool _signalSeal;
    private void ShowSignal(StackMark mark)
    {
        bool seal = mark.FocusKind == 2 || mark.FocusKind == 0 && mark.Seal == 1;
        bool attachment = mark.FocusKind == 1 || mark.FocusKind == 0 && mark.Attached == 1;
        if (!attachment && !seal)
        {
            _signal?.Hide();
            return;
        }
        if (_signal == null)
        {
            _signal = new ColorRect { MouseFilter = MouseFilterEnum.Ignore, ShowBehindParent = true };
            AddChild(_signal);
        }
        _signalSeal = seal;
        _signal.Show();
        _signal.Material = MaterialFor(seal ? Rim.SealSignal : Rim.AttachSignal,false,true);
        _signal.Size = BadgeBox(seal ? "◎封"+mark.Seal : "◇附"+mark.Attached,0,0).Size + Vector2.One*20;
        _signal.PivotOffset = _signal.Size/2;
        PositionSignal();
    }

    private void PositionSignal()
    {
        if (_signal?.Visible != true) return;
        float a = GetParent<Control>().Rotation;
        float width = Size.X*Mathf.Abs(Mathf.Cos(a))+Size.Y*Mathf.Abs(Mathf.Sin(a));
        _signal.Rotation = -a;
        _signal.Position = Size/2 + new Vector2(width/2-16,_signalSeal ? 26 : 0).Rotated(-a) - _signal.Size/2;
    }

    internal static void Apply(Control owner, ref CardGlow view, Rim mode, StackMark mark = default,
        bool hover = false, bool ready = false, bool locked = false, CardCue cue = default)
    {
        if (mode == Rim.None && mark.Own > 0) mode = Rim.Source;
        if (cue.Actions == 0 && ready) cue = cue with { Actions = ActionCue.Quick | ActionCue.QuickReady };
        if (mode == Rim.None) mode = (cue.Actions & ActionCue.Ready) switch
        {
            ActionCue.Ready => Rim.DualReady,
            ActionCue.ActionReady => Rim.ActionReady,
            ActionCue.QuickReady => Rim.Ready,
            _ => Rim.None
        };
        if (mode == Rim.None && hover) mode = Rim.Hover;
        if (view == null)
        {
            if (mode == Rim.None && mark == default && !locked && cue == default) return;
            view = new CardGlow { Name = "__Glow", MouseFilter = MouseFilterEnum.Ignore, ZIndex = 5 };
            owner.AddChild(view);
            view.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        }
        view.UpdateState(mode,mark,hover,ready,locked,cue);
    }

    // A disabled action or persistent trait needs only the parent's draw commands.
    private void EnsureRim()
    {
        if (_rim != null) return;
        _rim = new ColorRect { MouseFilter = MouseFilterEnum.Ignore, ShowBehindParent = true, Visible = false };
        AddChild(_rim);
        _rim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _rim.GrowHorizontal = GrowDirection.Both;
        _rim.OffsetLeft = _rim.OffsetTop = -10;
        _rim.OffsetRight = _rim.OffsetBottom = 10;
    }

    internal static void ConfirmFlash(Control owner)
    {
        var flash = new ColorRect { MouseFilter = MouseFilterEnum.Ignore, ZIndex = 7,
            Material = MaterialFor(Rim.Pick,true,false) };
        owner.AddChild(flash);
        flash.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        flash.OffsetLeft = flash.OffsetTop = -10;
        flash.OffsetRight = flash.OffsetBottom = 10;
        var tween = flash.CreateTween();
        tween.TweenMethod(Callable.From<float>(a => flash.Modulate = new Color(1,1,1,a)),1f,0f,.15);
        tween.TweenCallback(Callable.From(flash.QueueFree));
    }

    // On the Web build TweenProperty can read Nil from script-backed controls.
    private void Opacity(float value) => Modulate = new Color(1,1,1,value);
    private void LockScale(float value) => _rim.Scale = Vector2.One * value;
    private void Shake(float x) => Position = new Vector2(x,0);

    private void UpdateState(Rim mode, StackMark mark, bool hover, bool ready, bool locked, CardCue cue)
    {
        if ((Mode,Mark,_hover,_ready,_locked) == (mode,mark,hover,ready,locked) &&
            Cue.Actions == cue.Actions && Cue.Traits == cue.Traits && Cue.Mine == cue.Mine && Cue.Theirs == cue.Theirs)
        {
            // Only the hover description changed.
            Cue = cue;
            return;
        }
        bool threatened = !Cue.Has(Trait.GraveThreat) && cue.Has(Trait.GraveThreat);
        Cue = cue;
        bool animate = Motion && IsInsideTree() && (Mode != mode || Mark != mark || hover != _hover);
        bool enteringPick = mode == Rim.Pick && Mode != Rim.Pick;
        (Mode,Mark,_hover,_ready,_locked) = (mode,mark,hover,ready,locked);
        SetNotifyTransform(cue != default || mark != default || locked || ready || mode >= Rim.Pick);
        bool show = mode != Rim.None || mark != default || locked || cue != default;
        ShowSignal(mark);
        QueueRedraw();
        _fade?.Kill();
        _fade = null;
        if (!show && animate && Visible)
        {
            _fade = CreateTween();
            _fade.TweenMethod(Callable.From<float>(Opacity),Modulate.A,0f,.15);
            _fade.TweenCallback(Callable.From(Hide));
            return;
        }
        Visible = show;
        if (threatened) Pulse(Trait.Eternal);
        Modulate = Colors.White;
        if (mode != Rim.None)
        {
            EnsureRim();
            _rim.Visible = true;
            _rim.Material = MaterialFor(mode,hover || mark.Focus,mark.Own == 1 || mark.Focus);
        }
        else _rim?.Hide();
        if (animate && show)
        {
            Modulate = new Color(1,1,1,hover ? .82f : .52f);
            _fade = CreateTween();
            _fade.TweenMethod(Callable.From<float>(Opacity),Modulate.A,1f,.12);
            if (enteringPick)
            {
                _rim.Scale = Vector2.One * 1.04f;
                _rim.PivotOffset = _rim.Size/2;
                _fade.Parallel().TweenMethod(Callable.From<float>(LockScale),1.04f,1f,.18);
            }
        }
        if (_rim != null && (!enteringPick || !animate)) _rim.Scale = Vector2.One;
    }

    private Tween _reject;
    internal void Reject()
    {
        _reject?.Kill();
        _reject = CreateTween();
        _reject.TweenMethod(Callable.From<float>(Shake),0f,3f,.04);
        _reject.TweenMethod(Callable.From<float>(Shake),3f,-3f,.06);
        _reject.TweenMethod(Callable.From<float>(Shake),-3f,0f,.05);
    }

    private float _lastAngle;
    public override void _Notification(int what)
    {
        if (what != NotificationTransformChanged || !IsInsideTree()) return;
        float angle = GetParent<Control>().Rotation;
        if (Mathf.IsEqualApprox(angle,_lastAngle)) return;
        _lastAngle = angle;
        PositionSignal();
        if (GetParent() is CardUI card) card.LayoutAllocation();
        QueueRedraw();
    }

    public override void _Ready()
    {
        SetPhysicsProcess(false);
        Resized += PositionSignal;
    }

    public override void _Draw()
    {
        var angle = GetParent<Control>().Rotation;
        var bounds = new Vector2(Size.X*Mathf.Abs(Mathf.Cos(angle))+Size.Y*Mathf.Abs(Mathf.Sin(angle)),
            Size.Y*Mathf.Abs(Mathf.Cos(angle))+Size.X*Mathf.Abs(Mathf.Sin(angle)));
        DrawSetTransform(Size/2,-angle);
        if (Mode == Rim.Pick) Badge("✓",Cyan,0,7-bounds.Y/2);
        DrawCues(bounds);
        if (_locked) Badge("锁",new Color("c2cad4"),0,bounds.Y/2-25);
        float x = bounds.X/2;
        if (Mark.Own > 0)
        {
            var color = Mark.Kind == 1 ? Blue : Mark.Kind == 2 ? Pink : Purple;
            string prefix = Mark.Kind == 1 ? "◇附" : Mark.Kind == 2 ? "◎封" : "✦";
            Side(prefix+Mark.Own+(Mark.Extra>0 ? "+"+Mark.Extra : ""),color,x,-26,Mark.Own);
        }
        if (Mark.Attached > 0) Side("◇附"+Mark.Attached,Blue,x,0,Mark.Attached);
        if (Mark.Seal > 0) Side("◎封"+Mark.Seal,Pink,x,26,Mark.Seal);
    }

    private void Side(string text,Color c,float x,float y,int rank)
    {
        bool focused = Mark.Focus && (Mark.FocusKind == 0 || (Mark.FocusKind == 1 ? y == 0 : y == 26));
        float glow = focused || rank == 1 ? 1 : .55f;
        var rect = BadgeBox(text,x-16,y);
        for (int i=3;i>0;i--) DrawRect(rect.Grow(i*1.5f),new Color(c,.13f*glow),false,2);
        Badge(text,c,x-16,y);
    }

    internal Rect2 BadgeBox(string text,float x,float y)
    {
        float w = GetThemeDefaultFont().GetStringSize(text,fontSize:14).X+10;
        return new Rect2(x-w/2,y-10,w,20);
    }

    private void Badge(string text,Color c,float x,float y)
    {
        var font = GetThemeDefaultFont();
        var box = BadgeBox(text,x,y);
        float w = box.Size.X;
        DrawRect(box,new Color("101622"));
        DrawRect(box,c,false,1.5f);
        DrawString(font,new Vector2(x+5-w/2,y+5),text,HorizontalAlignment.Left,-1,14,c);

    }
}
