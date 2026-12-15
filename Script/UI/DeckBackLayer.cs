using Godot;

namespace Script.UI
{
    // The pile contains no card identity. Hover and draw animations use the zone itself.
    internal partial class DeckBackLayer : Control
    {
        private Texture2D _texture;
        private Vector2 _cardSize;
        internal int Count { get; private set; }

        public DeckBackLayer()
        {
            TextureFilter = TextureFilterEnum.LinearWithMipmaps;
            TextureRepeat = TextureRepeatEnum.Enabled;
            MouseFilter = MouseFilterEnum.Ignore;
            ProcessMode = ProcessModeEnum.Disabled;
        }

        internal void SetPile(Texture2D texture, Vector2 cardSize, int count)
        {
            count = System.Math.Max(count, 0);
            if (Count == count && _texture == texture && _cardSize == cardSize) return;
            Count = count;
            _texture = texture;
            _cardSize = cardSize;
            QueueRedraw();
        }

        public override void _Draw()
        {
            if (_texture == null || Count == 0) return;
            float step = CardLayoutHelper.PileStep(Count, 0.5f, 10f);
            for (int i = 0; i < Count; i++)
                DrawTextureRect(_texture, new Rect2(new Vector2(i * step, i * step), _cardSize), false);
        }
    }
}
