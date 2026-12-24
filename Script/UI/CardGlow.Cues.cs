using Godot;
using Script.Net;
using Script.Manager;
using Script.Game.Entities;
using System.Collections.Generic;

namespace Script.UI;

[System.Flags]
internal enum Trait
{
    Spirit = 1, Shield = 2, Eternal = 4, Chain = 8, Silence = 16, Trauma = 32, Pierce = 64,
    Attachment = 128, Seal = 256, ProtectedAttachment = 512, Asset = 1024, GraveThreat = 2048
}

internal readonly record struct CardCue(ActionCue Actions = 0, Trait Traits = 0, int Mine = 0, int Theirs = 0, string Reason = null)
{
    internal bool Has(Trait trait) => (Traits & trait) != 0;

    internal static CardCue Field(CardInstance card, ZoneManager zones,
        Dictionary<(string Area,int Seat),(int Mine,int Theirs)> counts = null)
    {
        if (card == null || card.IsHidden || card.IsCovert || card.IsPlanFaceDown || card.IsSealedFaceDown) return default;
        bool shield = card.ProjectedBarrier ?? TargetValidity.IsBarrierBlocking(card,3-card.ControllerId);
        Trait flags = shield ? Trait.Shield : 0;
        if (EternalCardRule.IsProtectedFromGraveyard(card)) flags |= Trait.Eternal;
        if (!(card.ProjectedSpirit ?? DamageRules.IsSpirit(card))) return new(Traits:flags);
        var key = (card.ZoneDetailId,card.ControllerId);
        if (counts == null || !counts.TryGetValue(key,out var total))
        {
            total = DamageRules.SpiritCounts(card,zones);
            if (counts != null) counts[key] = total;
        }
        return new(0, flags | Trait.Spirit, total.Mine, total.Theirs);
    }

    internal static Trait Protection(StackEntrySnap entry)
    {
        if (entry == null || entry.FaceDown) return 0;
        Trait flags = entry.IntrinsicTerminationProtection || entry.TerminationProtectors?.Count > 0 ? Trait.Chain : 0;
        if (entry.NonResponsive || entry.NonResponsiveCoreEntry) flags |= Trait.Silence;
        if (entry.FixedTargetTrauma > 0) flags |= Trait.Trauma;
        if (entry.FixedTargetUnpreventableDamage > 0) flags |= Trait.Pierce;
        return flags;
    }

    internal string Explain()
    {
        if (this == default) return "";
        var lines = new List<string>();
        if ((Actions & ActionCue.Action) != 0) lines.Add((Actions & ActionCue.ActionReady) != 0 ? "行动可用" : "行动暂不可用");
        if ((Actions & ActionCue.Quick) != 0) lines.Add((Actions & ActionCue.QuickReady) != 0 ? "快速行动可用" : "快速行动暂不可用");
        if (!string.IsNullOrEmpty(Reason)) lines.Add(Reason);
        if (Has(Trait.Attachment)) lines.Add("附属有可用行动");
        if (Has(Trait.Seal)) lines.Add("封印有可用行动");
        if (Has(Trait.ProtectedAttachment)) lines.Add("附属有屏障");
        if (Has(Trait.Shield)) lines.Add("屏障 · 对手不能指定此卡为目标");
        if (Has(Trait.Eternal)) lines.Add("永恒 · 在场时能力不能将此卡置入墓地");
        if (Has(Trait.Spirit)) lines.Add($"灵体 · 领域 {Mine} 比 {Theirs}，{(Mine > Theirs ? "防止普通伤害" : "未领先，不能防止伤害")}。创伤与不可防止伤害例外");
        if (Has(Trait.Pierce)) lines.Add("将受到不可防止伤害");
        if (Has(Trait.Trauma)) lines.Add("创伤不属于伤害");
        if (Has(Trait.Chain)) lines.Add("有堆叠条目不可终止");
        if (Has(Trait.Silence)) lines.Add("有堆叠条目不可响应");
        return string.Join("  ·  ",lines);
    }
}

internal partial class CardGlow
{
    private static readonly Color Amber = new("ffb748"), Steel = new("9099ac"), Night = new("101622");

    internal void Pulse(Trait kind)
    {
        if (!Motion || !Cue.Has(kind) || !IsVisibleInTree()) return;
        var flash = new ColorRect { MouseFilter = MouseFilterEnum.Ignore, ShowBehindParent = true,
            Material = MaterialFor(kind == Trait.Shield ? Rim.Source : Rim.Target,true,false) };
        AddChild(flash);
        flash.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        flash.OffsetLeft = flash.OffsetTop = -8;
        flash.OffsetRight = flash.OffsetBottom = 8;
        var tween = flash.CreateTween();
        tween.TweenMethod(Callable.From<float>(a => flash.Modulate = new Color(1,1,1,a)),.85f,0f,.38);
        tween.TweenCallback(Callable.From(flash.QueueFree));
    }

    private void DrawCues(Vector2 bounds)
    {
        float y = bounds.Y/2-6;
        bool action = (Cue.Actions & ActionCue.Action) != 0;
        bool quick = (Cue.Actions & ActionCue.Quick) != 0;
        if (action) Icon(_actionIcon ??= GD.Load<Texture2D>("res://Assets/Icons/Symbol/action.webp"),
            new(quick ? -12 : 0,y), Amber,(Cue.Actions & ActionCue.ActionReady) != 0);
        if (quick) Icon(_readyIcon ??= GD.Load<Texture2D>("res://Assets/Icons/Symbol/fast_action.webp"),
            new(action ? 19 : 0,y), Green,(Cue.Actions & ActionCue.QuickReady) != 0);
        if (Cue.Traits == 0) return;
        if (Cue.Has(Trait.Asset)) Badge("可用",Amber,bounds.X/2-16,0);
        var at = new Vector2(-bounds.X/2+4, -bounds.Y/2+12);
        bool strong = _hover || Mode is Rim.Target or Rim.Pick or Rim.Trauma or Rim.Damage;
        foreach (var kind in Symbols)
        {
            if (!Cue.Has(kind)) continue;
            DrawSymbol(this,kind,at,strong || kind == Trait.Eternal && Cue.Has(Trait.GraveThreat),Cue.Mine > Cue.Theirs);
            at.Y += 21;
            if (at.Y > y-12) { at.Y = -bounds.Y/2+12; at.X += 21; }
        }
        string related = Cue.Has(Trait.Attachment) ? "附" : "";
        if (Cue.Has(Trait.ProtectedAttachment)) related += related == "" ? "附盾" : "盾";
        if (Cue.Has(Trait.Seal)) related += "封";
        if (related != "") Badge(related, Cue.Has(Trait.Attachment | Trait.Seal) ? Amber : Purple,
            -bounds.X/2+12, y-(_locked ? 40 : 19));
    }

    private void Icon(Texture2D texture, Vector2 at, Color color, bool lit)
    {
        if (texture == null) return;
        var size = texture.GetSize() * (16f / texture.GetHeight());
        var rect = new Rect2(at-size/2,size);
        DrawRect(rect.Grow(2),Night);
        DrawRect(rect.Grow(2),lit ? color : Steel,false,lit ? 1.7f : 1);
        DrawTextureRect(texture,rect,false,lit ? Colors.White : new Color(Steel,.65f));
    }

    private static readonly Trait[] Symbols = { Trait.Spirit, Trait.Shield, Trait.Eternal, Trait.Chain,
        Trait.Silence, Trait.Pierce, Trait.Trauma };

    internal static void DrawSymbol(CanvasItem layer,Trait kind,Vector2 at,bool strong=false,bool filled=false)
    {
        var ink = kind switch
        {
            Trait.Spirit => new Color("68ceff"), Trait.Shield => new Color("ad9aff"),
            Trait.Silence => Red, Trait.Trauma => new Color("eb4267"), Trait.Pierce => new Color("ff873f"),
            Trait.Eternal => new Color("fff1bd"), _ => Gold
        };
        if (strong || kind == Trait.Spirit && filled)
        {
            layer.DrawCircle(at,13,new Color(ink,.18f));
            layer.DrawCircle(at,11,new Color(ink,.38f));
        }
        layer.DrawCircle(at,9,Night);
        layer.DrawCircle(at,9,ink,false,strong ? 2 : 1,true);
        void Stroke(float x,float y,float u,float v) =>
            layer.DrawLine(at+new Vector2(x,y),at+new Vector2(u,v),ink,1.8f,true);
        switch (kind)
        {
            case Trait.Spirit:
                layer.DrawCircle(at,5,ink,filled,filled ? -1f : 1.6f,true);
                Stroke(0,-7,0,-4);
                break;
            case Trait.Shield: case Trait.Pierce:
                Stroke(-5,-4,0,-6); Stroke(0,-6,5,-4);
                Stroke(-5,-4,-4,2); Stroke(5,-4,4,2);
                Stroke(-4,2,0,6); Stroke(0,6,4,2);
                if (kind == Trait.Pierce) Stroke(-6,6,6,-6);
                break;
            case Trait.Eternal: case Trait.Chain:
                float offset = kind == Trait.Chain ? 2 : 0;
                foreach (int sign in new[]{-1,1})
                    layer.DrawCircle(at+new Vector2(sign*3,-sign*offset),3.4f,ink,false,1.6f,true);
                if (offset > 0) Stroke(-3,2,3,-2);
                break;
            case Trait.Silence:
                Stroke(-5,-2,4,-2); Stroke(-5,-2,-2,-5); Stroke(-5,-2,-2,1);
                Stroke(4,-2,4,4); Stroke(4,4,0,4); Stroke(-5,6,5,-6);
                break;
            case Trait.Trauma:
                Stroke(4,-6,-2,0); Stroke(-2,0,2,0); Stroke(2,0,-4,6);
                break;
        }
    }
}
