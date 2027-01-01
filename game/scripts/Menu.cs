using Godot;
using Resurgency.Net;

namespace Resurgency.Game;

/// <summary>Start, host, join and pause. Remembers what was typed.</summary>
public partial class Menu : CanvasLayer
{
    const string Saved = "user://settings.cfg";
    readonly LineEdit _name = new(), _address = new(), _password = new() { Secret = true };
    readonly Label _note = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new(560, 0) };
    readonly Button _resume = new() { Text = "Resume" }, _leave = new() { Text = "Leave match" };
    readonly VBoxContainer _start = new();
    readonly LoadoutScreen _loadouts = new();

    public event Action? Solo, Host, Join, Resume, Leave;
    public event Action<string>? Deploy;
    /// <summary>A look and whether its quality is high.</summary>
    public event Action<string, bool>? LookChanged;

    public string PlayerName => _name.Text.Trim() is { Length: > 0 } n ? n : "Player";
    public string Password => _password.Text;

    /// <summary>Host and port from what was typed, such as 203.0.113.5 or home.example.com:7000.</summary>
    public (string Host, int Port) Address
    {
        get
        {
            var text = _address.Text.Trim();
            var colon = text.LastIndexOf(':');
            // More than one colon means a bare IPv6 address, which has no port on the end.
            if (colon > 0 && text.IndexOf(':') == colon && int.TryParse(text[(colon + 1)..], out var port)) return (text[..colon], port);
            return (text.Length == 0 ? "127.0.0.1" : text, Protocol.DefaultPort);
        }
    }

    public override void _Ready()
    {
        Layer = 5;
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new(0.1f, 0.11f, 0.12f, 0.96f), ContentMarginLeft = 32, ContentMarginRight = 32, ContentMarginTop = 26, ContentMarginBottom = 26,
        });
        AddChild(panel);
        panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center);
        panel.GrowHorizontal = panel.GrowVertical = Control.GrowDirection.Both;
        var all = new VBoxContainer();
        all.AddThemeConstantOverride("separation", 12);
        panel.AddChild(all);

        var title = _title = new Label { Text = "RESURGENCY" };
        title.AddThemeFontSizeOverride("font_size", 34);
        var heading = new HBoxContainer();
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        heading.AddChild(title);
        var release = new Label { Text = $"Version {Protocol.Release}", VerticalAlignment = VerticalAlignment.Center };
        release.AddThemeColorOverride("font_color", new("c9ccc6"));
        heading.AddChild(release);
        all.AddChild(heading);
        _note.AddThemeColorOverride("font_color", new("ffb59f"));
        all.AddChild(_note);

        _start.AddThemeConstantOverride("separation", 10);
        all.AddChild(_start);
        Row("Your name", _name);
        Row("Server address", _address);
        Row("Password", _password);
        _address.PlaceholderText = "for example 203.0.113.5 or 203.0.113.5:7777";
        _name.MaxLength = Protocol.MaxName;
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = "Match to play", CustomMinimumSize = new(150, 0) });
        _matches.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(_matches);
        _start.AddChild(row);
        Choice("Bots", _levels);
        Choice("How many at once", _counts);
        foreach (var n in Counts) _counts.AddItem(n == 0 ? "As the match says" : $"{n}");
        Choice("Your side in co-op", _teams);
        foreach (var n in Teams) _teams.AddItem(n < 0 ? "As the match says" : n == 0 ? "Players only" : $"{n}, with bots in empty places");
        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 10);
        _start.AddChild(buttons);
        Press(buttons, "Play alone", () => Solo?.Invoke());
        Press(buttons, "Join server", () => Join?.Invoke());
        Press(buttons, "Host from this PC", () => Host?.Invoke());

        // Outside the start page, so it can be changed in the middle of a match and seen at once.
        // Side by side, because the loadout screen needs the height.
        var picture = new HBoxContainer();
        picture.AddThemeConstantOverride("separation", 24);
        all.AddChild(picture);
        Choice("Look", _looks, picture);
        Choice("Picture quality", _quality, picture);
        Choice("View motion", _sway, picture);
        foreach (var (_, label) in Style.Offered) _looks.AddItem(label);
        foreach (var label in new[] { "High", "Low, for a higher frame rate" }) _quality.AddItem(label);
        _loadouts.Deploy += id => Deploy?.Invoke(id);
        all.AddChild(_loadouts);
        var playing = new HBoxContainer();
        playing.AddThemeConstantOverride("separation", 10);
        all.AddChild(playing);
        _resume.Pressed += () => Resume?.Invoke();
        _leave.Pressed += () => Leave?.Invoke();
        playing.AddChild(_resume);
        playing.AddChild(_leave);

        var sound = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        sound.AddChild(new Label { Text = "Volume", CustomMinimumSize = new(80, 0) });
        sound.AddChild(_volume);
        playing.AddChild(sound);
        _volume.ValueChanged += _ => VolumeChanged?.Invoke(Volume);
        _volume.DragEnded += _ => Save();

        var help = new Label
        {
            Text = """
                W A S D  move      Shift  sprint      Space  jump      C or Ctrl  crouch      Z  prone
                Q / E  lean      Right mouse  aim      Left mouse  fire      R  reload
                1 / 2 or wheel  switch weapon      G / F  frag, smoke (hold, let go)      L  loadout      T  redeploy
                Tab  scores      1 to 9, 0, -  vote for the next match      F5 to F8  vote for the bots      Esc  menu
                F1  details and bullet trails      F2  trails only      F3  bots from above
                """,
        };
        help.AddThemeFontSizeOverride("font_size", 15);
        help.AddThemeColorOverride("font_color", new("c9ccc6"));
        all.AddChild(help);

        var file = new ConfigFile();
        file.Load(Saved);
        _name.Text = file.GetValue("player", "name", "").AsString();
        _address.Text = file.GetValue("server", "address", "").AsString();
        _kit = file.GetValue("player", "kit", "").AsString();
        _volume.Value = file.GetValue("sound", "volume", 100).AsDouble();
        var (look, high) = SavedLook();
        (_looks.Selected, _quality.Selected) = (Array.FindIndex(Style.Offered, o => o.Id == look), high ? 0 : 1);
        foreach (var choice in new[] { _looks, _quality }) choice.ItemSelected += _ => { Save(); LookChanged?.Invoke(Look, High); };
        foreach (var (name, _) in Sways) _sway.AddItem(name);
        _sway.Selected = Mathf.Clamp(file.GetValue("picture", "view_motion", 0).AsInt32(), 0, Sways.Length - 1);
        GunView.Sway = Sways[_sway.Selected].Share;
        _sway.ItemSelected += i => { GunView.Sway = Sways[i].Share; Save(); };
        Open(false);
    }

    static readonly (string Name, float Share)[] Sways = [("Full", 1), ("Less", 0.4f), ("None", 0)];
    readonly OptionButton _sway = new();
    readonly OptionButton _looks = new(), _quality = new();
    string Look => Style.Offered[Math.Max(0, _looks.Selected)].Id;
    bool High => _quality.Selected != 1;

    /// <summary>What was chosen last time, or day in high quality.</summary>
    public static (string Look, bool High) SavedLook()
    {
        var file = new ConfigFile();
        file.Load(Saved);
        var look = file.GetValue("picture", "look", "day").AsString();
        return (Style.Offered.Any(o => o.Id == look) ? look : "day", file.GetValue("picture", "high", true).AsBool());
    }

    readonly HSlider _volume = new() { MinValue = 0, MaxValue = 100, Step = 1, Value = 100, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    /// <summary>How loud everything is, 0 to 1. Only for this player, and remembered.</summary>
    public float Volume => (float)_volume.Value / 100;
    public event Action<float>? VolumeChanged;

    void Choice(string text, OptionButton from, Container? into = null)
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        row.AddChild(new Label { Text = text, CustomMinimumSize = new(150, 0) });
        from.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(from);
        (into ?? _start).AddChild(row);
    }

    static readonly int[] Counts = [0, 8, 16, 24, 32, 48];
    static readonly int[] Teams = [-1, 0, 2, 3, 4, 6, 8];
    readonly OptionButton _levels = new(), _counts = new(), _teams = new();
    readonly List<string> _levelIds = [];
    /// <summary>The chosen bot difficulty, and how many bots at once, 0 for what the match file says.</summary>
    public string Level => _levels.Selected >= 0 && _levels.Selected < _levelIds.Count ? _levelIds[_levels.Selected] : "";
    public int Bots => Counts[Math.Max(0, _counts.Selected)];

    /// <summary>People on the players' side in co-op, bots included. 0 for no bots there, below 0 for what the match file says.</summary>
    public int Team => Teams[Math.Max(0, _teams.Selected)];

    void Row(string text, LineEdit edit)
    {
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = text, CustomMinimumSize = new(150, 0) });
        edit.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(edit);
        _start.AddChild(row);
    }

    void Press(Container into, string text, Action action)
    {
        var button = new Button { Text = text };
        button.Pressed += () => { Save(); action(); };
        into.AddChild(button);
    }

    void Save()
    {
        var file = new ConfigFile();
        file.SetValue("player", "name", _name.Text);
        file.SetValue("server", "address", _address.Text);
        file.SetValue("player", "kit", _kit);
        file.SetValue("bots", "level", Level);
        file.SetValue("bots", "count", Bots);
        file.SetValue("picture", "look", Look);
        file.SetValue("picture", "high", High);
        file.SetValue("picture", "view_motion", _sway.Selected);
        file.SetValue("sound", "volume", _volume.Value);
        file.SetValue("bots", "team", Team);
        file.Save(Saved);
    }

    public string Note { set { _note.Text = value; _note.Visible = value != ""; } }

    readonly OptionButton _matches = new();
    readonly List<string> _matchIds = [];

    /// <summary>The match chosen for playing alone or hosting. Someone else's server decides its own.</summary>
    public string Match => _matches.Selected >= 0 && _matches.Selected < _matchIds.Count ? _matchIds[_matches.Selected] : "";

    public void OfferMatches(string folder)
    {
        try
        {
            var store = Sim.ConfigStore.Load(folder);
            var file = new ConfigFile();
            file.Load(Saved);
            var level = file.GetValue("bots", "level", "bot.regular").AsString();
            foreach (var (id, name) in Sim.Rules.Levels(store))
            {
                _levelIds.Add(id);
                _levels.AddItem(name);
                if (id == level) _levels.Selected = _levelIds.Count - 1;
            }
            _counts.Selected = Math.Max(0, Array.IndexOf(Counts, file.GetValue("bots", "count", 0).AsInt32()));
            _teams.Selected = Math.Max(0, Array.IndexOf(Teams, file.GetValue("bots", "team", -1).AsInt32()));
            foreach (var id in store.Ids("match"))
            {
                _matchIds.Add(id);
                _matches.AddItem(store.Build<Sim.MatchStats>(id).Name);
            }
        }
        catch (Sim.ConfigException e) { Note = e.Message; }
    }

    Label _title = null!;
    string _kit = "";

    /// <summary>The last kit deployed with, remembered between sessions.</summary>
    public string SavedKit { get => _kit; set { if (_kit != value) { _kit = value; Save(); } } }

    public LoadoutScreen Loadouts => _loadouts;

    public void Offer(Sim.Rules rules, string current) => _loadouts.Offer(rules, current);

    public void Open(bool playing, string note = "")
    {
        Visible = true;
        Note = note;
        _note.Visible = note != "";
        _start.Visible = _title.Visible = !playing;
        _loadouts.Visible = _resume.Visible = _leave.Visible = playing;
    }
}
