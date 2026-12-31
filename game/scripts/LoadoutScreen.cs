using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>
/// Puts a kit together from whatever the server's files offer. Choices on the left, the weapon and its numbers on the right,
/// each compared with the standard kit. Pointing at a number shows which files set it.
/// </summary>
public partial class LoadoutScreen : HBoxContainer
{
    static readonly Color Better = new("8fd3a6"), Worse = new("ff9d85"), Quiet = new("c9ccc6");
    readonly HBoxContainer _presets = new();
    readonly GridContainer _choices = new() { Columns = 4 }, _numbers = new() { Columns = 3 };
    readonly Label _hits = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new(430, 0) };
    readonly Node3D _stand = new();
    readonly SubViewport _view = new() { Size = new(860, 300), OwnWorld3D = true, TransparentBg = true, Msaa3D = Viewport.Msaa.Msaa4X };
    readonly Camera3D _eye = new() { Projection = Camera3D.ProjectionType.Orthogonal, Size = 0.36f };
    Rules? _rules;
    Pick? _pick;
    bool _sidearmShown;
    float _turn;
    /// <summary>How many grenades the screen lets someone pick.</summary>
    const int Slots = 2;

    /// <summary>Asks for this kit, as text the server understands.</summary>
    public event Action<string>? Deploy;
    public Pick? Current => _pick;

    public override void _Ready()
    {
        AddThemeConstantOverride("separation", 36);
        var left = Column(this);
        left.AddChild(Heading("Start from"));
        _presets.AddThemeConstantOverride("separation", 8);
        left.AddChild(_presets);
        left.AddChild(Heading("Your kit"));
        _choices.AddThemeConstantOverride("h_separation", 14);
        _choices.AddThemeConstantOverride("v_separation", 7);
        left.AddChild(_choices);
        var deploy = new Button { Text = "Deploy with this kit", CustomMinimumSize = new(0, 40) };
        deploy.Pressed += () => { if (_pick is not null) Deploy?.Invoke(_pick.ToString()); };
        left.AddChild(deploy);

        var right = Column(this);
        var frame = new SubViewportContainer { CustomMinimumSize = new(430, 150), Stretch = true };
        frame.AddChild(_view);
        _view.AddChild(_stand);
        _view.AddChild(_eye);
        _eye.Position = new(-2, 0.35f, 0);
        _eye.LookAtFromPosition(_eye.Position, new(0, 0, 0));
        _view.AddChild(new DirectionalLight3D { RotationDegrees = new(-40, -60, 0), LightEnergy = 1.1f });
        _view.AddChild(new WorldEnvironment
        {
            Environment = new() { BackgroundMode = Godot.Environment.BGMode.ClearColor, AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new("dfe6ea"), AmbientLightEnergy = 0.7f },
        });
        right.AddChild(frame);
        _numbers.AddThemeConstantOverride("h_separation", 22);
        _numbers.AddThemeConstantOverride("v_separation", 2);
        right.AddChild(_numbers);
        _hits.AddThemeFontSizeOverride("font_size", 15);
        _hits.AddThemeColorOverride("font_color", Quiet);
        right.AddChild(_hits);
    }

    static VBoxContainer Column(Container into)
    {
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 9);
        into.AddChild(column);
        return column;
    }

    static Label Heading(string text)
    {
        var label = new Label { Text = text };
        label.AddThemeFontSizeOverride("font_size", 19);
        return label;
    }

    /// <summary>New files arrived. Keeps the current choices as far as they still exist.</summary>
    public void Offer(Rules rules, string current)
    {
        _rules = rules;
        Empty(_presets);
        foreach (var kit in rules.Kits.Values.OrderBy(k => k.Id == rules.Match.CustomFrom ? 0 : 1))
        {
            var button = new Button { Text = kit.Name };
            button.Pressed += () => Take(kit.Id);
            _presets.AddChild(button);
        }
        if (!Take(current)) Take(rules.KitOrFirst("").Id);
    }

    /// <summary>Loads a listed loadout, or a kit's text, into the choices.</summary>
    public bool Take(string id)
    {
        Pick pick;
        if (_rules!.Kits.ContainsKey(id))
        {
            var from = _rules.Store.Build<LoadoutStats>(id);
            pick = new(from.Primary, from.Sidearm, from.Armor) { Grenades = from.Grenades };
        }
        else if (!Pick.TryParse(id, out pick)) return false;
        var c = _rules.Catalog;
        if (!c.Weapons.ContainsKey(pick.Primary.Weapon) || !c.Armor.ContainsKey(pick.Armor) || (pick.Sidearm is { } s && !c.Weapons.ContainsKey(s.Weapon))) return false;
        _sidearmShown = false;
        Change(pick);
        return true;
    }

    /// <summary>Applies a change, drops parts that no longer fit, and redraws.</summary>
    public void Change(Pick pick)
    {
        var c = _rules!.Catalog;
        _pick = pick with { Primary = c.Settle(pick.Primary), Sidearm = pick.Sidearm is null ? null : c.Settle(pick.Sidearm), Grenades = [.. pick.Grenades.Where(c.Grenades.ContainsKey).Take(Slots)] };
        ShowChoices();
        ShowNumbers();
    }

    void ShowChoices()
    {
        Empty(_choices);
        var (c, p) = (_rules!.Catalog, _pick!);
        GunRows("Weapon", p.Primary, false, gun => Change(_pick! with { Primary = gun! }));
        NewLine();
        GunRows("Sidearm", p.Sidearm, true, gun => Change(_pick! with { Sidearm = gun }));
        NewLine();
        Row("Armor", c.Armor.OrderBy(a => a.Value.WeightKg).Select(a => (a.Key, a.Value.Name)), p.Armor, id => Change(_pick! with { Armor = id }));
        NewLine();
        for (int i = 0; i < Slots; i++)
        {
            int slot = i;
            Row($"Grenade {i + 1}", c.Grenades.Select(g => (g.Key, g.Value.Name)).Prepend(("", "None")), p.Grenades.ElementAtOrDefault(i) ?? "", id =>
            {
                var all = Enumerable.Range(0, Slots).Select(n => n == slot ? id : _pick!.Grenades.ElementAtOrDefault(n) ?? "");
                Change(_pick! with { Grenades = [.. all.Where(g => g != "")] });
            });
        }
    }

    void GunRows(string title, GunChoice? gun, bool sidearm, Action<GunChoice?> changed)
    {
        var c = _rules!.Catalog;
        var weapons = c.WeaponIds(sidearm).Select(id => (id, c.Weapons[id].Name));
        if (sidearm) weapons = weapons.Prepend(("", "None"));
        Row(title, weapons, gun?.Weapon ?? "", id =>
        {
            _sidearmShown = sidearm && id != "";
            changed(id == "" ? null : new() { Weapon = id, Ammo = gun?.Ammo ?? "", Attachments = gun?.Attachments ?? [], Magazines = gun?.Magazines });
        });
        if (gun is null) return;
        GunChoice With(string? ammo = null, string[]? parts = null) => new() { Weapon = gun.Weapon, Ammo = ammo ?? gun.Ammo, Attachments = parts ?? gun.Attachments, Magazines = gun.Magazines };
        var usual = (int)c.Weapons[gun.Weapon].SpareMagazines;
        var counts = (sidearm ? new[] { 0, 1, 2, 3, 4 } : [2, 3, 4, 5, 6, 7, 8, 10, 12]).Append(usual).Append((int)(gun.Magazines ?? usual)).Distinct().Order();
        Row("    Spare magazines", counts.Select(n => ($"{n}", $"{n}")), $"{gun.Magazines ?? usual:0}", n =>
        {
            _sidearmShown = sidearm;
            changed(new() { Weapon = gun.Weapon, Ammo = gun.Ammo, Attachments = gun.Attachments, Magazines = int.Parse(n) == usual ? null : int.Parse(n) });
        });
        Row("    Ammo", c.AmmoFor(gun.Weapon).Select(id => (id, c.Ammo[id].Name)), gun.Ammo, id => { _sidearmShown = sidearm; changed(With(ammo: id)); });
        foreach (var slot in c.Weapons[gun.Weapon].Slots.Keys)
        {
            var fits = c.Fitting(gun.Weapon, slot).ToList();
            if (fits.Count == 0) continue;
            var fitted = gun.Attachments.FirstOrDefault(fits.Contains) ?? "";
            Row($"    {slot.Capitalize()}", fits.Select(id => (id, c.Attachments[id].Name)).Prepend(("", "Nothing")), fitted, id =>
            {
                _sidearmShown = sidearm;
                changed(With(parts: [.. gun.Attachments.Where(a => a != fitted), .. id == "" ? Array.Empty<string>() : [id]]));
            });
        }
    }

    /// <summary>Two choices share a line. This leaves the rest of the line empty.</summary>
    void NewLine() { while (_choices.GetChildCount() % _choices.Columns != 0) _choices.AddChild(new Control()); }

    void Row(string title, IEnumerable<(string Id, string Name)> options, string chosen, Action<string> changed)
    {
        _choices.AddChild(new Label { Text = title.Trim() });
        var list = options.ToList();
        var button = new OptionButton { CustomMinimumSize = new(215, 0) };
        foreach (var (_, name) in list) button.AddItem(name);
        button.Selected = list.FindIndex(o => o.Id == chosen);
        // The rows are rebuilt by a change, so let the button finish first.
        button.ItemSelected += i => Callable.From(() => changed(list[(int)i].Id)).CallDeferred();
        _choices.AddChild(button);
    }

    void ShowNumbers()
    {
        Empty(_numbers);
        var rules = _rules!;
        IReadOnlyDictionary<string, List<string>> origins;
        Kit kit;
        try { kit = rules.Store.BuildKit(_pick!, rules.Match.CustomFrom, out origins); }
        catch (ConfigException e) { _hits.Text = e.Message; return; }
        int slot = _sidearmShown && kit.Sidearm is not null ? 1 : 0;
        var standard = rules.KitOrFirst("");
        var lines = KitReport.Measure(kit.Held(slot));
        var usual = KitReport.Measure(standard.Held(slot), KitReport.Range(kit.Held(slot)));
        _numbers.AddChild(Heading(kit.Held(slot).Weapon.Name));
        _numbers.AddChild(new Control());
        _numbers.AddChild(Small($"against {standard.Name}", Quiet));
        for (int i = 0; i < lines.Count; i++)
        {
            var (line, was) = (lines[i], usual[i].Value);
            var name = Small(line.Name, Quiet);
            if (slot == 0 && origins.TryGetValue(line.Stat, out var from))
            {
                name.TooltipText = "Set by\n" + string.Join("\n", from);
                name.MouseFilter = MouseFilterEnum.Stop;
            }
            _numbers.AddChild(name);
            _numbers.AddChild(Small($"{line.Value.ToString(line.Format)} {line.Unit}", new("f6f3ea")));
            var change = line.Value - was;
            bool same = line.Value.ToString(line.Format) == was.ToString(line.Format);
            _numbers.AddChild(Small(same ? "same" : change.ToString($"+{line.Format};-{line.Format}"), same ? Quiet : change > 0 == line.MoreIsBetter ? Better : Worse));
        }
string Hits(Zone zone) => string.Join(", ", KitReport.HitsNeeded(kit.Held(slot), rules, zone).Select(h => $"{(h.Armor.StartsWith("No ") ? "none" : h.Armor.Replace(" armor", "").ToLowerInvariant())} {(h.Hits > 20 ? "20+" : h.Hits)}"));
        string Covers(PieceStats p) => $"{p.Name} ({string.Join(", ", p.Covers).ToLowerInvariant()}: {p.Rating:0})";
        _hits.Text = $"{(kit.Held(slot).Ammo.Pellets > 1 ? $"Pellets to kill at 10 m, of {kit.Held(slot).Ammo.Pellets:0} a shot" : "Hits to kill at 50 m")}, by armor\n   Chest: {Hits(Zone.Chest)}\n   Head: {Hits(Zone.Head)}\n"
            + $"You wear: {(kit.Armor.Pieces.Count == 0 ? "nothing" : string.Join(", ", kit.Armor.Pieces.Select(Covers)))}";

        foreach (var old in _stand.GetChildren()) { _stand.RemoveChild(old); old.QueueFree(); }
        var model = new GunModel(kit.Held(slot));
        // Centered, muzzle to the left.
        model.Position = new(0, 0.07f, -(model.Muzzle + model.Butt) / 2);
        _stand.AddChild(model);
        _eye.Size = Mathf.Clamp((model.Butt - model.Muzzle) * 0.4f, 0.2f, 0.5f);
    }

    static Label Small(string text, Color color)
    {
        var label = new Label { Text = text };
        label.AddThemeFontSizeOverride("font_size", 16);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }

    static void Empty(Node box)
    {
        foreach (var old in box.GetChildren()) { box.RemoveChild(old); old.QueueFree(); }
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree()) return;
        _turn += (float)delta;
        _stand.Rotation = new(0, Mathf.Sin(_turn * 0.7f) * 0.45f, 0);
    }
}
