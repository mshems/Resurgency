namespace Resurgency.Sim;

/// <summary>
/// A kit someone put together on the loadout screen. As text it stands in for a loadout id everywhere,
/// for example "my:weapon.a,ammo.b,attachment.c;weapon.p,ammo.q;armor.soft;grenade.frag".
/// The second part is empty without a sidearm, and the last without grenades.
/// </summary>
public sealed record Pick(GunChoice Primary, GunChoice? Sidearm, string Armor)
{
    public string[] Grenades { get; init; } = [];
    public const string Prefix = "my:";
    public const int MaxLength = 600;

    public static bool TryParse(string text, out Pick pick)
    {
        pick = null!;
        if (!text.StartsWith(Prefix) || text.Length > MaxLength) return false;
        var parts = text[Prefix.Length..].Split(';');
        if (parts.Length is not (3 or 4) || Gun(parts[0]) is not { } primary || (parts[1] != "" && Gun(parts[1]) is null)) return false;
        pick = new(primary, Gun(parts[1]), parts[2]) { Grenades = parts.Length < 4 || parts[3] == "" ? [] : parts[3].Split(',') };
        return true;
    }

    static GunChoice? Gun(string text)
    {
        var ids = text.Split(',');
        if (ids.Length < 2) return null;
        // A last part such as x8 is the number of spare magazines.
        float? spares = ids.Length > 2 && ids[^1].StartsWith('x') && int.TryParse(ids[^1][1..], out var n) ? Math.Clamp(n, 0, 12) : null;
        return new() { Weapon = ids[0], Ammo = ids[1], Attachments = spares is null ? ids[2..] : ids[2..^1], Magazines = spares };
    }

    static string Text(GunChoice? gun) => gun is null ? "" : string.Join(',', gun.Attachments.Prepend(gun.Ammo).Prepend(gun.Weapon).Concat(gun.Magazines is { } n ? [$"x{n:0}"] : []));

    public override string ToString() => $"{Prefix}{Text(Primary)};{Text(Sidearm)};{Armor}{(Grenades.Length == 0 ? "" : ";" + string.Join(',', Grenades))}";
}

/// <summary>Everything the loadout screen can offer, checked when the files load.</summary>
public sealed class Catalog(ConfigStore store)
{
    static Dictionary<string, T> All<T>(ConfigStore store, string kind) => store.Ids(kind).ToDictionary(id => id, store.Build<T>);

    public IReadOnlyDictionary<string, WeaponStats> Weapons { get; } = All<WeaponStats>(store, "weapon");
    public IReadOnlyDictionary<string, AttachmentStats> Attachments { get; } = All<AttachmentStats>(store, "attachment");
    public IReadOnlyDictionary<string, AmmoStats> Ammo { get; } = All<AmmoStats>(store, "ammo");
    public IReadOnlyDictionary<string, Armor> Armor { get; } = store.Ids("armor").ToDictionary(id => id, id => store.BuildArmor(id));

    public IReadOnlyDictionary<string, GrenadeStats> Grenades { get; } = store.Ids("grenade").ToDictionary(id => id, id => store.BuildGrenade(id));

    public IEnumerable<string> WeaponIds(bool sidearm) => Weapons.Where(w => w.Value.Sidearm == sidearm).Select(w => w.Key);
    public IEnumerable<string> AmmoFor(string weapon) => Ammo.Where(a => a.Value.Caliber == Weapons[weapon].Caliber).Select(a => a.Key);
    public IEnumerable<string> Fitting(string weapon, string slot) =>
        Attachments.Where(a => Weapons[weapon].Slots[slot].Contains(a.Value.Fits)).Select(a => a.Key);

    /// <summary>Drops whatever does not suit the weapon, so changing weapon always leaves a kit that works.</summary>
    public GunChoice Settle(GunChoice choice)
    {
        var weapon = Weapons[choice.Weapon];
        var free = weapon.Slots.Values.ToList();
        var kept = new List<string>();
        foreach (var id in choice.Attachments)
        {
            if (!Attachments.TryGetValue(id, out var a) || free.FindIndex(s => s.Contains(a.Fits)) is not (>= 0 and var at)) continue;
            free.RemoveAt(at);
            kept.Add(id);
        }
        var ammo = AmmoFor(choice.Weapon).ToList();
        if (ammo.Count == 0) throw new ConfigException($"{choice.Weapon}: no ammo file has the caliber {weapon.Caliber}");
        // Prefer the plain load: the one that the others extend is also the one named ball.
        var load = ammo.Contains(choice.Ammo) ? choice.Ammo : ammo.FirstOrDefault(a => a.EndsWith("_ball")) ?? ammo[0];
        return new() { Weapon = choice.Weapon, Ammo = load, Attachments = [.. kept], Magazines = choice.Magazines };
    }
}

public sealed record KitLine(string Name, float Value, string Unit, string Format, bool MoreIsBetter, string Stat = "");

/// <summary>The numbers shown on the loadout screen.</summary>
public static class KitReport
{
    /// <summary>Compared at 50 m, or at 10 m for pellets, which are of no use further out.</summary>
    public static float Range(Kit kit) => kit.Ammo.Pellets > 1 ? 10 : 50;

    public static List<KitLine> Measure(Kit kit, float? range = null)
    {
        var at = range ?? Range(kit);
        var w = kit.Weapon;
        var slowed = 1 - kit.Movement.HeavySpeedLoss * Movement.Load(kit.Movement, kit.CarriedKg);
        return
        [
            new("Carried weight", kit.CarriedKg, "kg", "0.0", false, "weight_kg"),
            new("Sprint speed", kit.Movement.SprintSpeed * slowed, "m/s", "0.00", true),
            new("Raise the sights", w.AimTimeS, "s", "0.00", false, "aim_time_s"),
            new("Reload", w.ReloadTimeS, "s", "0.0", false, "reload_time_s"),
            new("Magazine", w.MagazineRounds, "rounds", "0", true, "magazine_rounds"),
            new("Rounds carried", w.MagazineRounds * (1 + kit.Spares), "", "0", true, "spare_magazines"),
            new("Climb per shot", w.Recoil.PitchDeg, "deg", "0.00", false, "recoil.pitch_deg"),
            new("Sight zoom", w.Zoom, "x", "0.00", true, "zoom"),
            new("Muzzle speed", kit.MuzzleSpeed, "m/s", "0", true, "barrel_mm"),
            new($"Penetration at {at:0} m", Ballistics.Penetration(kit.Ammo, SpeedAt(kit, at)), "", "0", true),
            new("Loudness", w.Loudness * 100, "%", "0", false, "loudness"),
        ];
    }

    static float SpeedAt(Kit kit, float metres) => kit.MuzzleSpeed * MathF.Exp(-kit.Ammo.DragPerM * metres);

    /// <summary>Hits needed to put someone down, for each armor.</summary>
    public static List<(string Armor, int Hits)> HitsNeeded(Kit kit, Rules rules, Zone zone) =>
        [.. rules.Catalog.Armor.Values.OrderBy(a => a.WeightKg).Select(a =>
            (a.Name, (int)MathF.Ceiling((rules.Body.Health - 0.5f) / MathF.Max(0.01f, Ballistics.Hit(kit.Ammo, a, rules.Body, zone, SpeedAt(kit, Range(kit))).Damage))))];
}
