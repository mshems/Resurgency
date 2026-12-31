using System.Numerics;

namespace Resurgency.Sim;

/// <summary>All settings for a match, checked together so a broken file is caught before anyone plays with it.</summary>
public sealed class Rules
{
    public required ConfigStore Store { get; init; }
    public required IReadOnlyDictionary<string, Kit> Kits { get; init; }
    public required IReadOnlyDictionary<string, MaterialStats> Materials { get; init; }
    public required BodyStats Body { get; init; }
    public required MatchStats Match { get; init; }
    public required Catalog Catalog { get; init; }
    public required SoundStats Sound { get; init; }
    readonly Dictionary<string, Kit?> _made = [];

    public required string MatchId { get; init; }
    public MapStats? Map { get; private init; }
    public BotStats? Bot { get; private init; }

    /// <param name="match">Which match file to play; empty picks the test yard.</param>
    (string Id, string Name)[]? _rounds;
    /// <summary>The matches with rounds that can be played next, in a fixed order.</summary>
    public IReadOnlyList<(string Id, string Name)> Rounds => _rounds ??=
        Store.Ids("match").Select(id => (Id: id, Stats: Store.Build<MatchStats>(id))).Where(m => m.Stats.HasRounds).OrderBy(m => m.Stats.Skirmish is not null).Select(m => (m.Id, m.Stats.Name)).ToArray();

    /// <summary>The bot difficulties on offer, easiest first.</summary>
    public static IReadOnlyList<(string Id, string Name)> Levels(ConfigStore store) =>
        store.Ids("bot").Select(id => (Id: id, Stats: store.Build<BotStats>(id))).Where(b => b.Stats.Level > 0).OrderBy(b => b.Stats.Level).Select(b => (b.Id, b.Stats.Name)).ToArray();

    public static Rules Build(ConfigStore store, string match = "")
    {
        if (match == "") match = store.Ids("match").LastOrDefault() ?? throw new ConfigException("no match file found");
        if (!match.StartsWith("match.")) match = "match." + match;
        var chosen = store.Build<MatchStats>(match);
        var rules = new Rules
        {
            Store = store,
            Catalog = new Catalog(store),
            Sound = SoundStats.Of(store),
            Kits = store.Ids("loadout").ToDictionary(id => id, store.BuildKit),
            Materials = store.Ids("material").ToDictionary(id => id, store.Build<MaterialStats>),
            Body = store.Build<BodyStats>("body.human"),
            MatchId = match,
            Match = chosen,
            Map = chosen.Map == "" ? null : store.Build<MapStats>(chosen.Map).With(chosen.Assault?.Points.SelectMany(p => p.Supplies) ?? []),
            Bot = (chosen.Assault?.Bot ?? chosen.Skirmish?.Bot) is { } bot ? store.Build<BotStats>(bot) : null,
        };
        if (rules.Kits.Count == 0) throw new ConfigException("no loadout files found");
        foreach (var zone in Enum.GetValues<Zone>())
            if (!rules.Body.Zones.ContainsKey(zone)) throw new ConfigException($"body.human: zones is missing \"{zone.ToString().ToLowerInvariant()}\"");
        if (rules.Match.SpawnPoints.Length == 0 || rules.Match.SpawnPoints.Concat(rules.Match.Dummies.Select(d => d.At)).Any(p => p.Length != 4))
            throw new ConfigException("match: every position needs four numbers: x, y, z and facing");
        foreach (var dummy in rules.Match.Dummies)
            if (!rules.Kits.ContainsKey(dummy.Loadout)) throw new ConfigException($"match: {dummy.Name} uses unknown loadout \"{dummy.Loadout}\"");
        if (rules.Match.Assault is { } assault)
        {
            if (assault.Points.Length == 0) throw new ConfigException($"{match}: an assault needs at least one point");
            foreach (var p in assault.Points)
                if (p.At.Length != 3 || p.From.Length == 0 || p.Spawn.Length == 0 || p.From.Concat(p.Spawn).Any(a => a.Length != 4))
                    throw new ConfigException($"{match}: point {p.Name} needs \"at\" with three numbers, and \"from\" and \"spawn\" lists with four each");
        }
        if (rules.Match.Skirmish is { } skirmish)
        {
            if (rules.Match.Assault is not null) throw new ConfigException($"{match}: a match is an assault or a skirmish, not both");
            if (skirmish.Points.Length == 0 || skirmish.Points.Any(p => p.At.Length != 3)) throw new ConfigException($"{match}: a skirmish needs points, each with three numbers in \"at\"");
            if (skirmish.Sides.Length != 2 || skirmish.Sides.Any(s => s.Spawn.Length == 0 || s.Spawn.Any(a => a.Length != 4)))
                throw new ConfigException($"{match}: a skirmish needs two sides, each with a \"spawn\" list of four numbers each");
        }
        if (rules.Match.HasRounds)
        {
            if (rules.Map is null) throw new ConfigException($"{match}: rounds need a map file, because bots have to know the walls");
            if (rules.Bot!.Loadouts.Length == 0) throw new ConfigException($"{rules.Bot.Name}: needs at least one loadout");
            foreach (var id in rules.Bot.Loadouts)
                if (!rules.Kits.ContainsKey(id)) throw new ConfigException($"{rules.Bot.Name}: unknown loadout \"{id}\"");
        }
        foreach (var box in rules.Map?.Boxes ?? [])
            if (box.From.Length != 3 || box.To.Length != 3 || !rules.Materials.ContainsKey(box.Material))
                throw new ConfigException($"{rules.Match.Map}: every box needs two corners of three numbers and a known material ({box.Material})");
        if (rules.Match.CustomFrom != "" && !rules.Kits.ContainsKey(rules.Match.CustomFrom))
            throw new ConfigException($"match: custom_from uses unknown loadout \"{rules.Match.CustomFrom}\"");
        return rules;
    }

    /// <summary>The kit for a loadout id or a self-made kit's text. Anything unusable becomes the standard kit.</summary>
    public Kit KitOrFirst(string id)
    {
        if (Kits.TryGetValue(id, out var kit)) return kit;
        if (!_made.TryGetValue(id, out var made))
        {
            // Everyone's kits are remembered, but not without end.
            if (_made.Count > 200) _made.Clear();
            _made[id] = made = Make(id);
        }
        return made ?? Kits.GetValueOrDefault(Match.CustomFrom) ?? Kits.Values.First();
    }

    Kit? Make(string id)
    {
        if (Match.CustomFrom == "" || !Pick.TryParse(id, out var pick)) return null;
        try { return Store.BuildKit(pick, Match.CustomFrom, out _); }
        catch (ConfigException) { return null; }
    }

    /// <summary>Which files set each number of a kit's primary weapon.</summary>
    public IReadOnlyDictionary<string, List<string>> Origins(string id)
    {
        IReadOnlyDictionary<string, List<string>> origins;
        if (Kits.ContainsKey(id) || !Pick.TryParse(id, out var pick)) Store.BuildKit(KitOrFirst(id).Id, out origins);
        else Store.BuildKit(pick, Match.CustomFrom, out origins);
        return origins;
    }

    /// <summary>Rating of a stretch of material. Unknown materials cannot be shot through.</summary>
    public float Rating(string material, float metres) =>
        Materials.TryGetValue(material, out var m) ? m.RatingPerCm * metres * 100 : float.PositiveInfinity;
}

public readonly record struct Wound(float Damage, bool Stopped, float SpeedAfter);

/// <summary>The three formulas in the plan: penetration, speed left after a barrier, and damage.</summary>
public static class Ballistics
{
    public static float Penetration(AmmoStats ammo, float speed)
    {
        var share = speed / ammo.ReferenceSpeed;
        return ammo.Penetration * share * share;
    }

    /// <summary>Speed left after a barrier, or 0 if it stops the round.</summary>
    public static float SpeedAfter(AmmoStats ammo, float speed, float rating)
    {
        if (rating <= 0) return speed;
        var power = Penetration(ammo, speed);
        return power <= rating ? 0 : speed * MathF.Sqrt(1 - rating / power);
    }

    public static Wound Hit(AmmoStats ammo, Armor armor, BodyStats body, Zone zone, float speed)
    {
        var after = SpeedAfter(ammo, speed, armor.Rating(zone));
        if (after <= 0) return new(ammo.Damage * body.BluntFraction * speed / ammo.ReferenceSpeed, true, 0);
        return new(ammo.Damage * after / ammo.ReferenceSpeed * body.Zones[zone], false, after);
    }
}

/// <summary>Someone a round can hit.</summary>
public readonly record struct Body(int Id, Pose Pose, Kit Kit);

public readonly record struct WallHit(Vector3 Point, Vector3 Normal, string Material, float ThicknessM, float SpeedIn, float SpeedOut, Vector3 Exit);

public readonly record struct BodyHit(int Id, Zone Zone, Vector3 Point, float Speed, Wound Wound);

/// <summary>
/// A round in flight. Each tick applies gravity and drag, then checks the whole stretch travelled,
/// so a fast round cannot skip a wall. It carries on through anything it can defeat.
/// </summary>
public sealed class Round(Vector3 from, Vector3 direction, Kit kit)
{
    /// <summary>False for all but the first of several pellets, so that a shot disturbs people and sounds only once.</summary>
    public bool Lead { get; private init; } = true;

    /// <summary>
    /// Everything that one shot sends out. Pellets are spread in a pattern that follows from the direction alone,
    /// so every copy of the game shows the same ones without being told.
    /// </summary>
    public static IEnumerable<Round> Shot(Vector3 from, Vector3 direction, Kit kit)
    {
        int count = (int)kit.Ammo.Pellets;
        if (count <= 1) { yield return new(from, direction, kit); yield break; }
        var ahead = Vector3.Normalize(direction);
        var right = Vector3.Normalize(Vector3.Cross(ahead, MathF.Abs(ahead.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY));
        var up = Vector3.Cross(right, ahead);
        var turn = (ahead.X * 7919 + ahead.Y * 104729 + ahead.Z * 1299709) % MathF.Tau;
        var most = MathF.Tan(kit.Ammo.PelletSpreadDeg * MathF.PI / 180);
        for (int i = 0; i < count; i++)
        {
            var angle = turn + i * 2.39996f;
            var away = most * MathF.Sqrt(i / (count - 1f));
            yield return new(from, ahead + (right * MathF.Cos(angle) + up * MathF.Sin(angle)) * away, kit) { Lead = i == 0 };
        }
    }

    const int MaxBarriers = 12;
    const float SlowestUseful = 30;
    readonly HashSet<int> _struck = [];
    readonly HashSet<int> _passed = [];
    Vector3 _start = from;

    public Kit Kit { get; } = kit;
    public Vector3 Position { get; private set; } = from;
    public Vector3 Velocity { get; private set; } = Vector3.Normalize(direction) * kit.Ammo.MuzzleSpeed(kit.Weapon.BarrelMm);
    public float Travelled { get; private set; }
    public float Age { get; private set; }
    public bool Done { get; private set; }

    public void Step(IWorld world, Rules rules, IReadOnlyList<Body> bodies, float gravity, float dt, Action<WallHit>? onWall = null, Action<BodyHit>? onBody = null)
    {
        _start = Position;
        var pull = new Vector3(0, -gravity, 0);
        var drag = Kit.Ammo.DragPerM;
        // Two half steps keep drag accurate at rifle speeds.
        var mid = Velocity + (pull - Velocity * Velocity.Length() * drag) * (dt / 2);
        Velocity += (pull - mid * mid.Length() * drag) * dt;
        var left = mid * dt;

        for (int i = 0; !Done && left.LengthSquared() > 1e-8f; i++)
        {
            var end = Position + left;
            var length = left.Length();
            var wall = world.Ray(Position, end);
            var wallAt = wall.Hit ? Vector3.Distance(Position, wall.Point) : float.PositiveInfinity;
            var body = Nearest(rules, bodies, end, length);
            if (body is null && !wall.Hit) { Advance(end); break; }
            if (i >= MaxBarriers) { Done = true; break; }

            var speed = Velocity.Length();
            var along = left / length;
            float passed, after;
            if (body is { } hit && hit.At <= wallAt)
            {
                _struck.Add(hit.Body.Id);
                var point = Position + along * hit.At;
                var wound = Ballistics.Hit(Kit.Ammo, hit.Body.Kit.Armor, rules.Body, hit.Zone, speed);
                onBody?.Invoke(new(hit.Body.Id, hit.Zone, point, speed, wound));
                after = Ballistics.SpeedAfter(Kit.Ammo, wound.SpeedAfter, rules.Body.RatingPerCm * hit.Depth * 100);
                if (wound.Stopped) after = 0;
                // Walls inside the body's space are still checked, so only step to the point of entry.
                passed = hit.At;
            }
            else
            {
                after = Ballistics.SpeedAfter(Kit.Ammo, speed, rules.Rating(wall.Material, wall.Thickness));
                var exit = wall.Point + along * (after > 0 ? wall.Thickness : 0);
                onWall?.Invoke(new(wall.Point, wall.Normal, wall.Material, wall.Thickness, speed, after, exit));
                passed = wallAt + (after > 0 ? wall.Thickness + 0.002f : 0);
            }
            Advance(Position + along * passed);
            if (after < SlowestUseful) { Done = true; break; }
            Velocity *= after / speed;
            // Whatever is left of this tick is flown at the new, lower speed.
            left = along * (MathF.Max(0, length - passed) * after / speed);
        }
        Age += dt;
        if (Age > 4) Done = true;
    }

    /// <summary>How close the last tick's flight came to someone it did not hit, once, at the closest moment.</summary>
    public float? Passed(int id, Vector3 head, float near)
    {
        var way = Position - _start;
        var length = way.LengthSquared();
        if (length < 1e-6f || _struck.Contains(id) || _passed.Contains(id)) return null;
        var share = Vector3.Dot(head - _start, way) / length;
        // Still coming closer: the next tick will tell.
        if (share > 1 && !Done) return null;
        var distance = Vector3.Distance(head, _start + way * Math.Clamp(share, 0, 1));
        if (distance > near) return null;
        _passed.Add(id);
        return distance;
    }

    void Advance(Vector3 to)
    {
        Travelled += Vector3.Distance(Position, to);
        Position = to;
    }

    (Body Body, Zone Zone, float At, float Depth)? Nearest(Rules rules, IReadOnlyList<Body> bodies, Vector3 end, float length)
    {
        (Body, Zone, float At, float)? best = null;
        foreach (var body in bodies)
        {
            if (_struck.Contains(body.Id)) continue;
            if (Hitbox.Ray(body.Pose, body.Kit.Movement, Position, end, rules.Body) is { } hit && (best is null || hit.At * length < best.Value.At))
                best = (body, hit.Zone, hit.At * length, hit.Depth * length);
        }
        return best;
    }
}
