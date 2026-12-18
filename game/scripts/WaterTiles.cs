using System;
using Godot;

namespace ColonyGame;

/// <summary>
/// The water's two per-column maps (WaterView: the cut's R8 depth over the cut; clear water's RGh top and bottom), kept in
/// 256x256 tiles instead of map-sized textures. Only tiles holding a near wet block get one: each is a layer of a
/// <see cref="Texture2DArray"/> per map, and a small page texture (a texel per tile: its layer + 1, 0 = none) tells the
/// shaders where to look. A change uploads only the tiles it touched (64 KB + 256 KB each); the map-sized pair was 320 MB
/// at 8192, uploaded up to five times a second while water near the camera moved (70-130 ms frames).
/// </summary>
public sealed class WaterTiles
{
    public const int Size = WorldView.FarBlock, Shift = 8;

    private readonly int _pagesX, _pagesY;
    private readonly bool _cols;
    private readonly byte[] _pageData;
    private readonly Image _pageImage;
    public readonly ImageTexture Pages;
    private int[] _layerOf;            // tile -> layer, -1 none
    private readonly System.Collections.Generic.List<int> _tileOf = new(); // layer -> tile, -1 free
    private readonly System.Collections.Generic.Stack<int> _free = new();
    private readonly System.Collections.Generic.List<byte[]> _cap = new(), _col = new();
    private readonly System.Collections.Generic.List<bool> _dirty = new();
    private readonly System.Collections.Generic.List<int> _blocks = new(); // layer -> wet blocks drawn into it
    private bool _pagesDirty, _rebuilt;

    /// <summary>The layered textures (null until a tile is used); rebuilt larger when they run out of layers (then
    /// <see cref="Rebuilt"/> is true until <see cref="Upload"/> next reports it, and the shaders need them bound again).</summary>
    public Texture2DArray? Cap { get; private set; }
    public Texture2DArray? Col { get; private set; }

    public WaterTiles(int width, int depth, bool cols)
    {
        _pagesX = (width + Size - 1) >> Shift;
        _pagesY = (depth + Size - 1) >> Shift;
        _cols = cols;
        _layerOf = new int[_pagesX * _pagesY];
        Array.Fill(_layerOf, -1);
        _pageData = new byte[_pagesX * _pagesY];
        _pageImage = Image.CreateFromData(_pagesX, _pagesY, false, Image.Format.R8, _pageData);
        Pages = ImageTexture.CreateFromImage(_pageImage);
    }

    public Vector2 PageCount => new(_pagesX, _pagesY);

    /// <summary>The layer for the tile holding column (x, y), taken if it has none (its texels zero).</summary>
    private int Layer(int x, int y, bool take)
    {
        int tile = (y >> Shift) * _pagesX + (x >> Shift);
        int layer = _layerOf[tile];
        if (layer >= 0 || !take) return layer;
        if (_free.Count > 0) layer = _free.Pop();
        else
        {
            layer = _tileOf.Count;
            _tileOf.Add(-1);
            _cap.Add(new byte[Size * Size]);
            _col.Add(_cols ? new byte[Size * Size * 4] : Array.Empty<byte>());
            _dirty.Add(false);
            _blocks.Add(0);
        }
        _tileOf[layer] = tile;
        _layerOf[tile] = layer;
        _pageData[tile] = (byte)(layer + 1);
        _pagesDirty = true;
        _dirty[layer] = true;
        return layer;
    }

    /// <summary>A wet block (16x16 columns from (x0, y0)) is drawn into its tile from now on (taking one if need be).</summary>
    public void AddBlock(int x0, int y0) => _blocks[Layer(x0, y0, take: true)]++;

    /// <summary>A block no longer drawn (its columns written dry first): its tile goes free once it holds none.</summary>
    public void RemoveBlock(int x0, int y0)
    {
        int layer = Layer(x0, y0, take: false);
        if (layer < 0 || --_blocks[layer] > 0) return;
        int tile = _tileOf[layer];
        _layerOf[tile] = -1;
        _pageData[tile] = 0;
        _tileOf[layer] = -1;
        _free.Push(layer);
        _pagesDirty = true;
    }

    /// <summary>Sets column (x, y)'s cut depth; true if it changed. The tile must be held (<see cref="AddBlock"/>) unless
    /// the value is zero.</summary>
    public bool SetCap(int x, int y, byte value)
    {
        int layer = Layer(x, y, take: false);
        if (layer < 0) return value != 0 && SetCapTaken(x, y, value);
        ref byte texel = ref _cap[layer][((y & (Size - 1)) << Shift) | (x & (Size - 1))];
        if (texel == value) return false;
        texel = value;
        _dirty[layer] = true;
        return true;
    }

    private bool SetCapTaken(int x, int y, byte value)
    {
        Layer(x, y, take: true);
        return SetCap(x, y, value);
    }

    /// <summary>Sets column (x, y)'s clear-water top and bottom (half floats); true if they changed.</summary>
    public bool SetCol(int x, int y, float top, float bottom)
    {
        int layer = Layer(x, y, take: false);
        if (layer < 0) { if (top == 0 && bottom == 0) return false; layer = Layer(x, y, take: true); }
        var data = _col[layer];
        int i = (((y & (Size - 1)) << Shift) | (x & (Size - 1))) * 4;
        uint was = BitConverter.ToUInt32(data, i);
        BitConverter.TryWriteBytes(data.AsSpan(i, 2), (Half)top);
        BitConverter.TryWriteBytes(data.AsSpan(i + 2, 2), (Half)bottom);
        if (BitConverter.ToUInt32(data, i) == was) return false;
        _dirty[layer] = true;
        return true;
    }

    /// <summary>Every tile zeroed and let go (the view level changed: everything is drawn again).</summary>
    public void Clear()
    {
        for (int layer = 0; layer < _tileOf.Count; layer++)
        {
            Array.Clear(_cap[layer]);
            Array.Clear(_col[layer]);
            _blocks[layer] = 0;
            if (_tileOf[layer] < 0) continue;
            _layerOf[_tileOf[layer]] = -1;
            _pageData[_tileOf[layer]] = 0;
            _tileOf[layer] = -1;
            _free.Push(layer);
            _dirty[layer] = true;
        }
        _pagesDirty = true;
    }

    /// <summary>Uploads what changed: the dirty tiles' layers and the page texture. True if the textures were (re)made
    /// and must be bound to the materials again.</summary>
    public bool Upload()
    {
        bool made = false;
        int layers = _tileOf.Count;
        if (layers > 0 && (Cap == null || Cap.GetLayers() < layers))
        {
            // Room for more tiles than now: rebuilt whole at twice the size, so this is rare.
            int room = Math.Max(16, (Cap?.GetLayers() ?? 8) * 2);
            while (room < layers) room *= 2;
            Cap = Make(room, Image.Format.R8, 1, _cap);
            if (_cols) Col = Make(room, Image.Format.Rgh, 4, _col);
            for (int l = 0; l < layers; l++) _dirty[l] = false;
            made = true;
        }
        else if (Cap != null)
        {
            var capRid = Cap.GetRid();
            var colRid = Col?.GetRid() ?? default;
            for (int l = 0; l < layers; l++)
            {
                if (!_dirty[l]) continue;
                _dirty[l] = false;
                RenderingServer.Texture2DUpdate(capRid, Image.CreateFromData(Size, Size, false, Image.Format.R8, _cap[l]), l);
                if (_cols) RenderingServer.Texture2DUpdate(colRid, Image.CreateFromData(Size, Size, false, Image.Format.Rgh, _col[l]), l);
            }
        }
        if (_pagesDirty)
        {
            _pagesDirty = false;
            _pageImage.SetData(_pagesX, _pagesY, false, Image.Format.R8, _pageData);
            Pages.Update(_pageImage);
        }
        return made;
    }

    private static Texture2DArray Make(int layers, Image.Format format, int bytes, System.Collections.Generic.List<byte[]> data)
    {
        var images = new Godot.Collections.Array<Image>();
        var empty = new byte[Size * Size * bytes];
        for (int l = 0; l < layers; l++)
            images.Add(Image.CreateFromData(Size, Size, false, format, l < data.Count ? data[l] : empty));
        var tex = new Texture2DArray();
        tex.CreateFromImages(images);
        return tex;
    }
}
