using Godot;

namespace ColonyGame.UI;

/// <summary>
/// The box over the game while it saves ("Autosaving", or "Saving" for F5): a title, a progress bar and the save's name,
/// centred. The world waits meanwhile (Main.Saving); the box takes the mouse so nothing under it is clicked, and orders
/// given by key wait for the save to finish (DesignationTool.Issue).
/// </summary>
public partial class SaveBox : Control
{
    private readonly GlyphPanel _panel = new();
    private readonly VBoxContainer _box = new();
    private GlyphSection _title = new("Autosaving");
    private string _shownTitle = "Autosaving";
    private readonly GlyphBar _bar = new(0, 0, "accent", "  0%");
    private readonly Label _name = G.Text("", "Faint", align: HorizontalAlignment.Center);

    public SaveBox()
    {
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_panel);
        _box.MouseFilter = MouseFilterEnum.Ignore;
        _panel.AddChild(_box);
        _box.AddChild(_title);
        _box.AddChild(G.Gap(0.5f));
        _box.AddChild(_bar);
        _box.AddChild(G.Gap(0.25f));
        _box.AddChild(_name);
        GlyphTheme.Changed += Layout;
    }

    public override void _ExitTree() => GlyphTheme.Changed -= Layout;

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton) AcceptEvent(); // the world under it waits too
    }

    /// <summary>Shows the box (or moves its bar on): <paramref name="progress"/> 0 to 1.</summary>
    public void Show(string title, string name, float progress)
    {
        if (_shownTitle != title)
        {
            // (a section draws the title it was made with)
            var section = new GlyphSection(title);
            _box.AddChild(section);
            _box.MoveChild(section, _title.GetIndex());
            _title.QueueFree();
            _title = section;
            _shownTitle = title;
        }
        _name.Text = name;
        _name.Visible = name.Length > 0; // (the autosave needs no name under its title)
        _bar.Set(progress, $"{progress * 100,3:0}%", "accent");
        if (Visible) return;
        Visible = true;
        Layout();
    }

    public void Close() => Visible = false;

    private void Layout()
    {
        if (!IsInsideTree()) return;
        float cw = GlyphTheme.Cw, ch = GlyphTheme.Ch;
        float width = 34 * cw;
        _box.CustomMinimumSize = new Vector2(width, 0);
        var inner = _box.GetCombinedMinimumSize();
        var size = new Vector2(width + 6 * cw, inner.Y + 2 * ch);
        _panel.Size = size;
        _panel.Position = ((GetViewportRect().Size - size) / 2).Floor();
        _box.Position = new Vector2(3 * cw, ch);
        _box.Size = new Vector2(width, inner.Y);
    }
}
