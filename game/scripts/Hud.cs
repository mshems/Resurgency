using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

public partial class Hud : CanvasLayer
{
    static readonly Color Ink = new("f6f3ea"), Shade = new(0.1f, 0.11f, 0.12f, 0.78f);
    Label _status = null!, _ammo = null!, _message = null!, _details = null!, _help = null!, _caption = null!;
    ColorRect _stamina = null!, _dot = null!;
    PanelContainer _panel = null!;
    float _messageLeft;

    public override void _Ready()
    {
        _status = Text(18, Control.LayoutPreset.BottomLeft, new(28, -86));
        _ammo = Text(30, Control.LayoutPreset.BottomRight, new(-150, -74));
        _message = Text(18, Control.LayoutPreset.TopLeft, new(28, 24));
        _message.CustomMinimumSize = new(900, 0);
        _message.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        AddChild(Bar(new(0, 0, 0, 0.45f), new(28, -36), 220));
        AddChild(_stamina = Bar(new("8fc7a8"), new(28, -36), 220));
        _caption = Text(34, Control.LayoutPreset.TopWide, new(0, 40));
        _caption.HorizontalAlignment = HorizontalAlignment.Center;
        _dot = new ColorRect { Color = Ink, Size = new(3, 3), MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        _dot.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center, Control.LayoutPresetMode.KeepSize);
        AddChild(_dot);

        _panel = Panel(out _details, 14);
        _panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
        _panel.GrowHorizontal = Control.GrowDirection.Begin;
        _panel.OffsetRight = -24; _panel.OffsetTop = 24;
        _panel.Visible = false;

        var help = Panel(out _help, 18);
        help.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center);
        help.GrowHorizontal = help.GrowVertical = Control.GrowDirection.Both;
        _help.Text = """
            RESURGENCY  feel lab

            Click to start.  Esc frees the mouse.

            W A S D   move              Mouse   look
            Shift     sprint            Right   aim (hold)
            C or Ctrl crouch            Left    fire
            Z         prone             R       reload
            Q / E     lean (hold)       T       back to start
            Space     jump              F1      timings and stats

            Edit any file in the config folder and save: it applies at once.
            """;
    }

    public string Caption { set => _caption.Text = value; }
    public bool HelpVisible { set => _help.GetParent().GetParent<Control>().Visible = value; }
    public bool DetailsVisible { get => _panel.Visible; set { _panel.Visible = value; _dot.Visible = value; } }
    public string Details { set => _details.Text = value; }

    PanelContainer Panel(out Label label, int size)
    {
        var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = Shade });
        var margin = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        foreach (var side in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride($"margin_{side}", size);
        label = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontOverride("font", new SystemFont { FontNames = ["Menlo", "Consolas", "DejaVu Sans Mono", "monospace"] });
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", Ink);
        margin.AddChild(label);
        panel.AddChild(margin);
        AddChild(panel);
        return panel;
    }

    Label Text(int size, Control.LayoutPreset corner, Vector2 at)
    {
        var label = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", Ink);
        label.AddThemeColorOverride("font_outline_color", new(0.1f, 0.11f, 0.12f));
        label.AddThemeConstantOverride("outline_size", 5);
        Place(label, corner, at);
        AddChild(label);
        return label;
    }

    static ColorRect Bar(Color color, Vector2 at, float width)
    {
        var bar = new ColorRect { Color = color, Size = new(width, 6), MouseFilter = Control.MouseFilterEnum.Ignore };
        Place(bar, Control.LayoutPreset.BottomLeft, at);
        bar.OffsetRight = bar.OffsetLeft + width;
        bar.OffsetBottom = bar.OffsetTop + 6;
        return bar;
    }

    static void Place(Control c, Control.LayoutPreset corner, Vector2 at)
    {
        c.SetAnchorsAndOffsetsPreset(corner);
        c.OffsetLeft = at.X;
        c.OffsetTop = at.Y;
    }

    public void Say(string text, bool problem = false)
    {
        _message.Text = text;
        _message.AddThemeColorOverride("font_color", problem ? new("ff9d85") : Ink);
        _messageLeft = problem ? float.PositiveInfinity : 4;
    }

    public void Show(in PlayerState p, in GunState g, Kit kit, Stance stance, float dt)
    {
        if ((_messageLeft -= dt) <= 0) _message.Text = "";
        var doing = !p.Grounded ? "Airborne" : p.Sprinting ? "Sprint" : stance.ToString();
        _status.Text = $"{doing}   {p.Speed:0.0} m/s   {kit.CarriedKg:0.0} kg";
        _ammo.Text = g.ReloadLeft > 0 ? "Reloading" : $"{g.Rounds} / {kit.Weapon.MagazineRounds:0}";
        _stamina.OffsetRight = _stamina.OffsetLeft + 220 * p.Stamina;
        _stamina.Color = p.Winded ? new("d9674a") : new("8fc7a8");
    }
}
