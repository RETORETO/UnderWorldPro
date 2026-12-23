using Godot;
using System.Collections.Generic;

namespace Script.UI;

internal enum Rim { None, Hover, Ready, Source, Asset, Covert, Grid, Target, Pick, Damage, Trauma, AttachSignal, SealSignal }
internal readonly record struct StackMark(int Own = 0, int Attached = 0, int Seal = 0,
    int Extra = 0, int Kind = 0, bool Focus = false);

internal partial class CardGlow : Control
{
    internal static readonly Color Gold = new("ffd66b"), Cyan = new("52f4ec"), Purple = new("bf97ff"),
        Blue = new("75baff"), Pink = new("ff99dc"), Green = new("61e99b"), Red = new("ff665e"), Rose = new("ff6097");
    private static readonly Color[] Palette = { Colors.Transparent, new("e8f4ff"), Green, Purple,
        new("56da87"), new("9982f5"), Gold, Gold, Cyan, Red, Rose, Blue, Pink };
    private static readonly Dictionary<(Rim, bool, bool), ShaderMaterial> Materials = new();
    private static Texture2D _readyIcon;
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
                vec2 outside = max(q + 3.0,vec2(0.0));
                float d = min(max(q.x,q.y)+3.0,0.0)+length(outside)-3.0;
                if (d < -10.0 || (bottom_only && p.y < 0.0)) discard;
                float corner = smoothstep(-19.0,-14.0,min(q.x,q.y));
                float t = motion ? TIME : 0.0;
                float a = power_scale;
                if (corners_only) a *= corner;
                if (bottom_only) a *= step(0.0,p.y)*step(q.x,q.y)*smoothstep(0.0,8.0,-q.x);
                if (dashed) a *= mix(0.1,1.0,step(0.34,fract((p.x+p.y)*0.065-t*0.52)));
                if (breathe && motion) a *= 0.83 + 0.17*sin(t*2.618);
                float spark = 0.0;
                if (sweep && motion) spark = pow(max(0.0,cos(atan(p.y,p.x+0.0001)-t*2.244)),12.0);
                float core = 1.0-smoothstep(weight+corner-0.65,weight+corner+0.35,abs(d));
                float glow = exp(-abs(d)*0.26) * (0.70+spark) * (1.0-smoothstep(7.0,10.0,d));
                vec3 rgb = mix(ink.rgb,vec3(1.0),min(1.0,core*(0.15+corner*0.34)+spark));
                COLOR = vec4(rgb, COLOR.a * min(1.0,(core+glow)*a));
            }
            """ };
        var m = new ShaderMaterial { Shader = _shader };
        m.SetShaderParameter("ink",Palette[(int)mode]);
        m.SetShaderParameter("motion",Motion);
        m.SetShaderParameter("dashed",mode is Rim.Asset or Rim.Covert);
        m.SetShaderParameter("breathe",mode is Rim.Target or Rim.Ready or Rim.SealSignal);
        m.SetShaderParameter("sweep",(mode == Rim.Source || mode == Rim.AttachSignal) && top);
        m.SetShaderParameter("corners_only",mode == Rim.Grid && !hover);
        m.SetShaderParameter("bottom_only",mode == Rim.Ready);
        m.SetShaderParameter("weight",mode >= Rim.Pick ? 1.65f : 1.1f);
        m.SetShaderParameter("power_scale",hover ? 1.45f : mode == Rim.Grid ? .65f : mode == Rim.Source && !top ? .74f : 1f);
        return Materials[key] = m;
    }

    internal Rim Mode { get; private set; }
    internal StackMark Mark { get; private set; }
    private ColorRect _rim;
    private bool _hover, _ready, _locked;
    private Tween _fade;
    private ColorRect _signal;
    // One small animated strip per active host, independent of the action rim.
    private void ShowSignal(StackMark mark)
    {
        bool seal = mark.Seal == 1;
        bool attachment = mark.Attached == 1;
        if (!attachment && !seal)
        {
            _signal?.Hide();
            return;
        }
        if (_signal == null)
        {
            _signal = new ColorRect { MouseFilter = MouseFilterEnum.Ignore, ShowBehindParent = true,
                Size = new Vector2(34,64) };
            AddChild(_signal);
        }
        _signal.Show();
        _signal.Material = MaterialFor(seal ? Rim.SealSignal : Rim.AttachSignal,false,true);
        _signal.PivotOffset = _signal.Size/2;
        PositionSignal();
    }

    private void PositionSignal()
    {
        if (_signal?.Visible != true) return;
        float a = GetParent<Control>().Rotation;
        float width = Size.X*Mathf.Abs(Mathf.Cos(a))+Size.Y*Mathf.Abs(Mathf.Sin(a));
        _signal.Rotation = -a;
        _signal.Position = Size/2 + new Vector2(width/2,Mark.Seal == 1 ? 26 : 0).Rotated(-a) - _signal.Size/2;
    }

    internal static void Apply(Control owner, ref CardGlow view, Rim mode, StackMark mark = default,
        bool hover = false, bool ready = false, bool locked = false)
    {
        if (mode == Rim.None && mark.Own > 0) mode = Rim.Source;
        if (mode == Rim.None && ready) mode = Rim.Ready;
        if (mode == Rim.None && hover) mode = Rim.Hover;
        if (view == null)
        {
            if (mode == Rim.None && mark == default && !locked) return;
            view = new CardGlow { Name = "__Glow", MouseFilter = MouseFilterEnum.Ignore, ZIndex = 5 };
            owner.AddChild(view);
            view.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            view._rim = new ColorRect { MouseFilter = MouseFilterEnum.Ignore, ShowBehindParent = true, Visible = false };
            view.AddChild(view._rim);
            view._rim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            view._rim.GrowHorizontal = GrowDirection.Both;
            view._rim.OffsetLeft = view._rim.OffsetTop = -10;
            view._rim.OffsetRight = view._rim.OffsetBottom = 10;
        }
        view.UpdateState(mode,mark,hover,ready,locked);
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

    private void UpdateState(Rim mode, StackMark mark, bool hover, bool ready, bool locked)
    {
        if ((Mode,Mark,_hover,_ready,_locked) == (mode,mark,hover,ready,locked)) return;
        bool animate = Motion && IsInsideTree() && (Mode != mode || Mark != mark || hover != _hover);
        bool enteringPick = mode == Rim.Pick && Mode != Rim.Pick;
        (Mode,Mark,_hover,_ready,_locked) = (mode,mark,hover,ready,locked);
        SetNotifyTransform(mark != default || locked || ready || mode >= Rim.Pick);
        bool show = mode != Rim.None || mark != default || locked;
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
        Modulate = Colors.White;
        ShowSignal(mark);
        _rim.Visible = mode != Rim.None;
        if (_rim.Visible) _rim.Material = MaterialFor(mode,hover || mark.Focus,mark.Own == 1 || mark.Focus);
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
        if (!enteringPick || !animate) _rim.Scale = Vector2.One;
        QueueRedraw();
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
        if (_ready) ReadyBadge(bounds.Y/2-6);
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

    // 复用项目行动图标，保持纹理原色和原有标记边框。
    private void ReadyBadge(float y)
    {
        var box = new Rect2(-10,y-10,20,20);
        DrawRect(box,new Color("101622"));
        DrawRect(box,Green,false,1.5f);
        _readyIcon ??= GD.Load<Texture2D>("res://Assets/Icons/Symbol/fast_action.webp");
        if (_readyIcon == null) return;
        var size = _readyIcon.GetSize();
        if (size.X <= 0 || size.Y <= 0) return;
        var fitted = size * (16f / Mathf.Max(size.X,size.Y));
        DrawTextureRect(_readyIcon,new Rect2(new Vector2(0,y)-fitted/2,fitted),false);
    }

    private void Side(string text,Color c,float x,float y,int rank)
    {
        float glow = Mark.Focus || rank == 1 ? 1 : .55f;
        for (int i=3;i>0;i--) DrawLine(new(x,y-14),new(x,y+14),new Color(c,.26f*glow),i*6);
        DrawLine(new(x,y-14),new(x,y+14),c,3);
        Badge(text,c,x-16,y);
    }

    private void Badge(string text,Color c,float x,float y)
    {
        var font = GetThemeDefaultFont();
        float w = font.GetStringSize(text,fontSize:14).X+10;
        var box = new Rect2(x-w/2,y-10,w,20);
        DrawRect(box,new Color("101622"));
        DrawRect(box,c,false,1.5f);
        DrawString(font,new Vector2(x+5-w/2,y+5),text,HorizontalAlignment.Left,-1,14,c);

    }
}
