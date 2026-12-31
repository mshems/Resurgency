using Godot;
using Resurgency.Net;
using Resurgency.Sim;

namespace Resurgency.Game;

public partial class Hud : CanvasLayer
{
    static readonly Color Ink = new("f6f3ea"), Shade = new(0.1f, 0.11f, 0.12f, 0.78f);
    Label _status = null!, _ammo = null!, _message = null!, _details = null!, _caption = null!;
    ColorRect _stamina = null!, _dot = null!;
    PanelContainer _panel = null!;
    float _messageLeft;

    public override void _Ready()
    {
        _status = Text(18, Control.LayoutPreset.BottomLeft, new(28, -86));
        _ammo = Text(30, Control.LayoutPreset.BottomRight, new(-330, -74));
        _ammo.GrowHorizontal = Control.GrowDirection.Begin;
        _ammo.OffsetRight = -28;
        _ammo.HorizontalAlignment = HorizontalAlignment.Right;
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

        _chat = Text(17, Control.LayoutPreset.BottomLeft, new(28, -330));
        _chat.OffsetBottom = -176;
        _chat.CustomMinimumSize = new(560, 0);
        _chat.VerticalAlignment = VerticalAlignment.Bottom;
        _chat.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _typing = new LineEdit { MaxLength = Protocol.MaxLine, Visible = false, CustomMinimumSize = new(560, 34) };
        Place(_typing, Control.LayoutPreset.BottomLeft, new(28, -172));
        AddChild(_typing);
        _typing.TextSubmitted += text => { if (text.Trim() != "") Typed?.Invoke(text, _toTeam); StopTyping(); };
        _typing.GuiInput += e => { if (e is InputEventKey { Pressed: true, PhysicalKeycode: Key.Escape }) { _typing.AcceptEvent(); StopTyping(); } };

        _health = Text(30, Control.LayoutPreset.BottomLeft, new(28, -130));
        _feed = Text(17, Control.LayoutPreset.CenterRight, new(-430, -120));
        _feed.GrowHorizontal = Control.GrowDirection.Begin;
        _feed.OffsetRight = -28;
        _feed.HorizontalAlignment = HorizontalAlignment.Right;
        _big = Text(26, Control.LayoutPreset.CenterTop, new(-300, 210));
        _big.CustomMinimumSize = new(600, 0);
        _big.HorizontalAlignment = HorizontalAlignment.Center;
        _round = Text(19, Control.LayoutPreset.TopWide, new(0, 18));
        _round.HorizontalAlignment = HorizontalAlignment.Center;
        _news = Text(28, Control.LayoutPreset.TopWide, new(0, 130));
        _news.HorizontalAlignment = HorizontalAlignment.Center;
        _grenades = Text(17, Control.LayoutPreset.BottomRight, new(-330, -106));
        _grenades.OffsetRight = -28;
        _grenades.HorizontalAlignment = HorizontalAlignment.Right;
        _fog = new ColorRect { Color = new(0.73f, 0.75f, 0.76f, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
        _fog.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_fog);
        MoveChild(_fog, 0);
        // Dark edges that close in while rounds pass close by.
        _edges = new TextureRect
        {
            Texture = new GradientTexture2D
            {
                Width = 256, Height = 256, Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new(0.5f, 0.5f), FillTo = new(1, 0.95f),
                Gradient = new Gradient { Offsets = [0.35f, 1], Colors = [new(0.03f, 0.03f, 0.04f, 0), new(0.03f, 0.03f, 0.04f, 0.95f)] },
            },
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = Control.MouseFilterEnum.Ignore, Modulate = new(1, 1, 1, 0),
        };
        _edges.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_edges);
        MoveChild(_edges, 0);
        _hit = Text(26, Control.LayoutPreset.Center, new(-30, -20));
        _hit.CustomMinimumSize = new(60, 40);
        (_hit.HorizontalAlignment, _hit.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
        _pain = new ColorRect { Color = new(0.55f, 0.06f, 0.04f, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
        _pain.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_pain);
        MoveChild(_pain, 0);
        _resultPanel = Panel(out _results, 20);
        _resultPanel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center);
        _resultPanel.GrowHorizontal = _resultPanel.GrowVertical = Control.GrowDirection.Both;
        _resultPanel.Visible = false;
        var scores = Panel(out _scores, 18);
        scores.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center);
        scores.GrowHorizontal = scores.GrowVertical = Control.GrowDirection.Both;
        scores.Visible = false;
        _scorePanel = scores;
    }

    Label _health = null!, _feed = null!, _big = null!, _hit = null!, _scores = null!;
    PanelContainer _scorePanel = null!;
    ColorRect _pain = null!;
    readonly List<(string Text, float Left)> _lines = [];
    float _hitLeft;

    TextureRect _edges = null!;
    /// <summary>How shaken the player is by near misses, 0 to 1.</summary>
    public float Shaken { set => _edges.Modulate = new(1, 1, 1, value); }
    ColorRect _fog = null!;
    Label _grenades = null!;
    /// <summary>How deep in smoke the player stands, 0 to 1.</summary>
    public float Fog { set => _fog.Color = _fog.Color with { A = value * 0.97f }; }
    public string Grenades { set => _grenades.Text = value; }

    Label _round = null!, _news = null!;
    float _newsLeft;
    /// <summary>The co-op objective line.</summary>
    public string Round { set => _round.Text = value; }

    public void Announce(string text, float seconds = 5) => (_news.Text, _newsLeft) = (text, seconds);

    public string Big { set => _big.Text = value; }
    public string? Scores { set { _scorePanel.Visible = value is not null; if (value is not null) _scores.Text = value; } }

    Label _results = null!;
    PanelContainer _resultPanel = null!;
    /// <summary>The screen between rounds, or null to put it away.</summary>
    public string? Results { set { _resultPanel.Visible = value is not null; if (value is not null) _results.Text = value; } }

    public void Feed(string line)
    {
        _lines.Add((line, 6));
        if (_lines.Count > 6) _lines.RemoveAt(0);
    }

    /// <summary>A small mark when a round of yours connects: x for a wound, o when armor stopped it.</summary>
    public void Connected(bool stopped, bool died)
    {
        _hit.Text = stopped ? "o" : "x";
        _hit.AddThemeColorOverride("font_color", died ? new("ff7a5c") : Ink);
        _hitLeft = died ? 0.5f : 0.18f;
    }

    public void Hurt(float amount) => _pain.Color = _pain.Color with { A = Mathf.Min(0.5f, _pain.Color.A + 0.12f + amount / 150) };

    Label _chat = null!;
    LineEdit _typing = null!;
    readonly List<(string Text, float Left)> _talk = [];
    bool _toTeam;
    /// <summary>A chat line was entered. True when it is for the player's own side.</summary>
    public event Action<string, bool>? Typed;
    public bool Typing => _typing.Visible;

    public void StartTyping(bool toTeam)
    {
        _toTeam = toTeam;
        _typing.PlaceholderText = toTeam ? "Say to your team" : "Say to everyone";
        _typing.Text = "";
        _typing.Visible = true;
        _typing.GrabFocus();
    }

    public void StopTyping() { _typing.ReleaseFocus(); _typing.Visible = false; }

    public void Talk(string line)
    {
        _talk.Add((line, 12));
        if (_talk.Count > 6) _talk.RemoveAt(0);
    }

    public string Caption { set => _caption.Text = value; }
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

    public void Show(in PlayerState p, in GunState g, Kit kit, Stance stance, float health, float dt)
    {
        _health.Text = $"{Mathf.Ceil(health):0}   {kit.Armor.Name}";
        _pain.Color = _pain.Color with { A = Mathf.Max(0, _pain.Color.A - dt * 0.5f) };
        if ((_hitLeft -= dt) <= 0) _hit.Text = "";
        for (int i = _lines.Count - 1; i >= 0; i--)
        {
            _lines[i] = (_lines[i].Text, _lines[i].Left - dt);
            if (_lines[i].Left <= 0) _lines.RemoveAt(i);
        }
        _feed.Text = string.Join("\n", _lines.Select(l => l.Text));
        for (int i = _talk.Count - 1; i >= 0; i--)
        {
            _talk[i] = (_talk[i].Text, _talk[i].Left - dt);
            if (_talk[i].Left <= 0) _talk.RemoveAt(i);
        }
        _chat.Text = string.Join("\n", _talk.Select(l => l.Text));
        if ((_newsLeft -= dt) <= 0) _news.Text = "";
        if ((_messageLeft -= dt) <= 0) _message.Text = "";
        var doing = !p.Grounded ? "Airborne" : p.Sprinting ? "Sprint" : stance.ToString();
        _status.Text = $"{doing}   {p.Speed:0.0} m/s   {kit.CarriedKg:0.0} kg";
        _ammo.Text = g.Away > 0 ? kit.Weapon.Name : g.ReloadLeft > 0 ? "Reloading" : $"{g.Rounds} / {kit.Weapon.MagazineRounds:0}  +{g.Spare.Count}  {kit.Ammo.Name}";
        _stamina.OffsetRight = _stamina.OffsetLeft + 220 * p.Stamina;
        _stamina.Color = p.Winded ? new("d9674a") : new("8fc7a8");
    }
}
