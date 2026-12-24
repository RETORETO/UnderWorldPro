using Godot;
using Script.Net;

namespace Script.UI;

internal partial class TraumaCrack : Control
{
    public override void _Draw() => CardGlow.DrawSymbol(this,Trait.Trauma,Vector2.Zero);
}

internal partial class StackProtection : Control
{
    private Trait _flags;
    private int _trauma, _pierce;

    internal void UpdateFlags(Trait flags,StackEntrySnap row)
    {
        int trauma = row?.FixedTargetTrauma ?? 0, pierce = row?.FixedTargetUnpreventableDamage ?? 0;
        if (flags == 0) Hide();
        if ((_flags,_trauma,_pierce) == (flags,trauma,pierce)) return;
        (_flags,_trauma,_pierce) = (flags,trauma,pierce);
        Visible = flags != 0;
        QueueRedraw();
    }

    public override void _Draw()
    {
        float y = 42;
        void Tag(Trait kind,string text,Color color)
        {
            if ((_flags & kind) == 0) return;
            var font = GetThemeDefaultFont();
            float width = font.GetStringSize(text,fontSize:13).X+27;
            float x = Size.X-width-4;
            var rect = new Rect2(x,y-10,width,20);
            DrawRect(rect,new Color("101622f5"));
            DrawRect(rect,color,false);
            CardGlow.DrawSymbol(this,kind,new(x+10,y));
            DrawString(font,new(x+21,y+5),text,HorizontalAlignment.Left,-1,13,color);
            y += 22;
        }
        if ((_flags & Trait.Chain) != 0)
        {
            DrawRect(new Rect2(Vector2.Zero,Size).Grow(-2),CardGlow.Gold,false,2);
            foreach (float x in new[]{2f,Size.X-2})
                for (float top=10;top<Size.Y-6;top+=14)
                    DrawRect(new Rect2(x-2,top-4,4,8),CardGlow.Gold,false,1.4f);
        }
        Tag(Trait.Chain,"不可终止",CardGlow.Gold);
        Tag(Trait.Silence,"不可响应",CardGlow.Red);
        Tag(Trait.Trauma,$"创伤 {_trauma}",CardGlow.Rose);
        Tag(Trait.Pierce,$"不可防止 {_pierce}",new Color("ff994d"));
    }
}
