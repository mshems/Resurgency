using System.Numerics;

namespace Resurgency.Sim;

/// <summary>Allowed range for a number in a config file. Values outside it are clamped after modifiers.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class LimitsAttribute(double min, double max) : Attribute
{
    public double Min { get; } = min;
    public double Max { get; } = max;
}

public sealed class MovementStats
{
    [Limits(0.5, 12)] public required float RunSpeed { get; init; }
    [Limits(0.5, 15)] public required float SprintSpeed { get; init; }
    [Limits(0.2, 10)] public required float AimSpeed { get; init; }
    [Limits(0.2, 10)] public required float CrouchSpeed { get; init; }
    [Limits(0.1, 5)] public required float ProneSpeed { get; init; }
    [Limits(0.1, 1)] public required float BackwardFactor { get; init; }
    [Limits(0.1, 1)] public required float StrafeFactor { get; init; }

    /// <summary>Push toward the wanted speed, per second, as a multiple of that speed.</summary>
    [Limits(0.5, 60)] public required float GroundAccel { get; init; }
    [Limits(0.1, 40)] public required float GroundFriction { get; init; }
    /// <summary>Below this share of the stance speed, friction stops fading. Higher gives a crisper stop.</summary>
    [Limits(0, 1)] public required float StopSpeedFraction { get; init; }
    [Limits(0, 1)] public required float AirControl { get; init; }
    [Limits(0, 3)] public required float SprintRampS { get; init; }

    [Limits(1, 40)] public required float Gravity { get; init; }
    [Limits(0, 2)] public required float JumpHeight { get; init; }
    /// <summary>The tallest wall or crate that jumping at it gets someone over or onto. At or below the step height, nobody vaults.</summary>
    [Limits(0, 1.6)] public required float VaultMaxHeight { get; init; }
    /// <summary>A wall thinner than this is vaulted over; anything deeper is climbed onto.</summary>
    [Limits(0, 2)] public required float VaultMaxDepth { get; init; }
    /// <summary>How close the wall has to be.</summary>
    [Limits(0.05, 2)] public required float VaultReachM { get; init; }
    /// <summary>The furthest down the far side may be from the top of the wall.</summary>
    [Limits(0, 4)] public required float VaultMaxDrop { get; init; }
    [Limits(0.2, 3)] public required float VaultTimeS { get; init; }
    [Limits(0, 1)] public required float VaultStaminaCost { get; init; }
    [Limits(0, 1)] public required float LandingSpeedLoss { get; init; }
    [Limits(0.01, 3)] public required float LandingRecoverS { get; init; }
    [Limits(0, 20)] public required float LandingMinFallSpeed { get; init; }

    [Limits(0.1, 1)] public required float HullHalfWidth { get; init; }
    [Limits(1, 2.5)] public required float StandHeight { get; init; }
    [Limits(0.6, 2)] public required float CrouchHeight { get; init; }
    [Limits(0.6, 2)] public required float CrouchWalkHeight { get; init; }
    [Limits(0.3, 1)] public required float ProneHeight { get; init; }
    [Limits(0, 0.5)] public required float EyeBelowTop { get; init; }
    [Limits(0.02, 3)] public required float CrouchTimeS { get; init; }
    [Limits(0.02, 4)] public required float ProneTimeS { get; init; }
    [Limits(0, 0.8)] public required float StepHeight { get; init; }
    [Limits(10, 80)] public required float MaxSlopeDeg { get; init; }

    [Limits(0, 45)] public required float LeanDeg { get; init; }
    [Limits(0, 1)] public required float LeanOffsetM { get; init; }
    [Limits(0.02, 2)] public required float LeanTimeS { get; init; }

    [Limits(1, 120)] public required float SprintSeconds { get; init; }
    [Limits(1, 120)] public required float StaminaRegenS { get; init; }
    [Limits(0, 10)] public required float StaminaRegenDelayS { get; init; }
    [Limits(0, 1)] public required float JumpStaminaCost { get; init; }

    [Limits(1, 100)] public required float HeavyWeightKg { get; init; }
    [Limits(0, 0.8)] public required float HeavySpeedLoss { get; init; }
    [Limits(0, 0.9)] public required float HeavyStaminaLoss { get; init; }
}

public sealed class RecoilStats
{
    [Limits(0, 10)] public required float PitchDeg { get; init; }
    [Limits(0, 10)] public required float YawDeg { get; init; }
    /// <summary>Share of the climb that settles back by itself.</summary>
    [Limits(0, 1)] public required float ReturnFraction { get; init; }
    [Limits(0.02, 3)] public required float ReturnTimeS { get; init; }
    [Limits(0, 0.3)] public required float KickBackM { get; init; }
}

public sealed class WeaponStats
{
    public required string Name { get; init; }
    public required string Caliber { get; init; }
    [Limits(0.2, 25)] public required float WeightKg { get; init; }
    [Limits(50, 1200)] public required float BarrelMm { get; init; }
    [Limits(0.1, 2)] public required float LengthM { get; init; }
    [Limits(30, 1500)] public required float RoundsPerMinute { get; init; }
    public required bool Automatic { get; init; }
    [Limits(1, 200)] public required float MagazineRounds { get; init; }
    /// <summary>Loaded magazines carried besides the one in the weapon, unless the kit says otherwise, and what each weighs.</summary>
    [Limits(0, 12)] public required float SpareMagazines { get; init; }
    [Limits(0, 10)] public required float MagazineKg { get; init; }
    [Limits(0.2, 12)] public required float ReloadTimeS { get; init; }
    [Limits(0.03, 2)] public required float AimTimeS { get; init; }
    [Limits(0.03, 2)] public required float AimOutTimeS { get; init; }
    [Limits(0.03, 2)] public required float SprintOutTimeS { get; init; }
    /// <summary>Time to bring it up after switching to it.</summary>
    [Limits(0.05, 3)] public required float DrawTimeS { get; init; }
    [Limits(1, 10)] public required float Zoom { get; init; }
    [Limits(0, 15)] public required float FreeAimDeg { get; init; }
    [Limits(0.02, 2)] public required float FreeAimReturnS { get; init; }
    [Limits(0, 5)] public required float SwayDeg { get; init; }
    [Limits(0, 10)] public required float HipSpreadDeg { get; init; }
    [Limits(0, 2)] public required float AimSpreadDeg { get; init; }
    /// <summary>1 is a bare muzzle. Scales how far the shot carries.</summary>
    [Limits(0.02, 2)] public required float Loudness { get; init; }
    public required RecoilStats Recoil { get; init; }
    public bool Sidearm { get; init; }
    public LookStats Look { get; init; } = new();
    public Dictionary<string, string[]> Slots { get; init; } = [];
}

public enum Shape { Rifle, Pistol }

/// <summary>Which family a long weapon looks like.</summary>
public enum Make { Carbine, Battle, Marksman, Shotgun, Compact, Belt }

/// <summary>How the placeholder model is drawn. Changes nothing about how the weapon works.</summary>
public sealed class LookStats
{
    public Shape Shape { get; init; }
    public Make Make { get; init; }
    [Limits(0, 600)] public float GuardMm { get; init; } = 230;
    [Limits(0, 400)] public float StockMm { get; init; } = 160;
    [Limits(20, 400)] public float MagazineMm { get; init; } = 140;
    /// <summary>Color of the furniture, such as 6d7258.</summary>
    public string Tint { get; init; } = "6d7258";
}

public enum Fitting { Plain, Suppressor, Grip, Dot, Scope, Brake }

public sealed class AmmoStats
{
    public required string Name { get; init; }
    public required string Caliber { get; init; }
    [Limits(50, 2000)] public required float ReferenceSpeed { get; init; }
    [Limits(50, 1200)] public required float ReferenceBarrelMm { get; init; }
    [Limits(0, 5)] public required float SpeedPerBarrelMm { get; init; }
    /// <summary>Drag deceleration = drag_per_m x speed squared.</summary>
    [Limits(0, 0.05)] public required float DragPerM { get; init; }
    /// <summary>Rating this round defeats at its reference speed. Falls with speed squared.</summary>
    [Limits(0, 500)] public required float Penetration { get; init; }
    /// <summary>Damage to a zone with multiplier 1 at the reference speed. Falls with speed.</summary>
    [Limits(0, 500)] public required float Damage { get; init; }

    /// <summary>How many projectiles leave at once. Penetration and damage are for each of them.</summary>
    [Limits(1, 24)] public float Pellets { get; init; } = 1;
    /// <summary>How far from the middle the outermost pellets go.</summary>
    [Limits(0, 15)] public float PelletSpreadDeg { get; init; }

    public float MuzzleSpeed(float barrelMm) =>
        MathF.Max(50, ReferenceSpeed + (barrelMm - ReferenceBarrelMm) * SpeedPerBarrelMm);
}

public sealed class Modifier
{
    public required string Stat { get; init; }
    public required string Op { get; init; }
    public required float Value { get; init; }
}

public sealed class AttachmentStats
{
    public required string Name { get; init; }
    public required string Fits { get; init; }
    public Fitting Look { get; init; }
    public required Modifier[] Modifiers { get; init; }
}

public sealed class GunChoice
{
    public required string Weapon { get; init; }
    public required string Ammo { get; init; }
    public string[] Attachments { get; init; } = [];
    /// <summary>Spare magazines, from 0 to 12. Left out, the weapon file decides.</summary>
    [Limits(0, 12)] public float? Magazines { get; init; }
}

public sealed class LoadoutStats
{
    public required string Name { get; init; }
    public required string Movement { get; init; }
    public required GunChoice Primary { get; init; }
    public GunChoice? Sidearm { get; init; }
    public required string Armor { get; init; }
    /// <summary>Grenades, one entry each. The same one can be listed twice.</summary>
    public string[] Grenades { get; init; } = [];
    [Limits(0, 60)] public required float GearWeightKg { get; init; }
}

public sealed class PieceLook
{
    [Limits(0, 200)] public float PadMm { get; init; } = 40;
    public string Tint { get; init; } = "3a4036";
}

/// <summary>One thing that is worn, such as a vest or a helmet.</summary>
public sealed class PieceStats
{
    public required string Name { get; init; }
    public required Zone[] Covers { get; init; }
    [Limits(0, 500)] public required float Rating { get; init; }
    [Limits(0, 40)] public required float WeightKg { get; init; }
    public PieceLook Look { get; init; } = new();
}

/// <summary>An armor file: a name and the pieces it is made of.</summary>
public sealed class ArmorStats
{
    public required string Name { get; init; }
    public required string[] Pieces { get; init; }
}

/// <summary>Armor with its pieces filled in.</summary>
public sealed class Armor(string name, IReadOnlyList<PieceStats> pieces)
{
    public string Name { get; } = name;
    public IReadOnlyList<PieceStats> Pieces { get; } = pieces;
    public float WeightKg { get; } = pieces.Sum(p => p.WeightKg);

    /// <summary>What covers a part of the body, or null when it is bare. Where pieces overlap, the stronger one counts.</summary>
    public PieceStats? Over(Zone zone) => Pieces.Where(p => p.Covers.Contains(zone)).MaxBy(p => p.Rating);
    public float Rating(Zone zone) => Over(zone)?.Rating ?? 0;
}

public sealed class MaterialStats
{
    public required string Name { get; init; }
    /// <summary>Rating per centimetre of path through it.</summary>
    [Limits(0, 1000)] public required float RatingPerCm { get; init; }
}

public enum Zone { Head, Chest, Stomach, Pelvis, Shoulders, Arms, Legs }

public sealed class BodyStats
{
    [Limits(1, 1000)] public required float Health { get; init; }
    [Limits(0, 1000)] public required float RatingPerCm { get; init; }
    /// <summary>Share of base damage that still hurts when armor stops the round.</summary>
    [Limits(0, 1)] public required float BluntFraction { get; init; }
    public required Dictionary<Zone, float> Zones { get; init; }
    public required SuppressionStats Suppression { get; init; }
}

public sealed class DummyStats
{
    public required string Name { get; init; }
    public required string Loadout { get; init; }
    /// <summary>x, y, z and facing in degrees.</summary>
    public required float[] At { get; init; }
    /// <summary>Metres walked to each side.</summary>
    public float WalkM { get; init; }
}

public sealed class BotStats
{
    public required string Name { get; init; }
    /// <summary>Its place in the list of difficulties to choose from, easiest first. 0 leaves it out.</summary>
    [Limits(0, 100)] public float Level { get; init; }
    public required string[] Loadouts { get; init; }
    [Limits(5, 300)] public required float SightM { get; init; }
    [Limits(20, 360)] public required float ViewDeg { get; init; }
    [Limits(0.05, 5)] public required float ReactionS { get; init; }
    [Limits(0, 300)] public required float HearingM { get; init; }
    [Limits(30, 1500)] public required float TurnDegS { get; init; }
    [Limits(0, 20)] public required float AimErrorDeg { get; init; }
    /// <summary>How many times larger the error is on a new target.</summary>
    [Limits(1, 20)] public required float FirstShotError { get; init; }
    [Limits(0.05, 10)] public required float SettleS { get; init; }
    [Limits(1, 30)] public required float BurstRounds { get; init; }
    [Limits(0.05, 5)] public required float BurstPauseS { get; init; }
    [Limits(0, 1000)] public required float CarefulBelowHealth { get; init; }
    [Limits(0, 1)] public required float Bravery { get; init; }
    /// <summary>Teamwork: how long before a sighting is passed on, and how far it carries.</summary>
    [Limits(0, 30)] public required float CalloutS { get; init; }
    [Limits(0, 300)] public required float CalloutM { get; init; }
    /// <summary>Before going for a held point, attackers gather on different sides of it and wait up to this long to go in together. 0 means each runs straight in.</summary>
    [Limits(0, 60)] public float GatherS { get; init; }
    /// <summary>How far outside the ring the defenders spread.</summary>
    [Limits(0, 60)] public required float SpreadM { get; init; }
    /// <summary>In co-op, defenders pull back to the next point once no more are coming and this share of them is left. 0 means they stay to the last.</summary>
    [Limits(0, 1)] public float FallBackShare { get; init; }
    /// <summary>The share of the group sent around a contact, and how long the others keep firing at where it was.</summary>
    [Limits(0, 1)] public required float FlankShare { get; init; }
    [Limits(0, 30)] public required float PinS { get; init; }
    /// <summary>How often a chance to throw a grenade at someone out of sight is taken, 0 to 1.</summary>
    [Limits(0, 1)] public required float GrenadeChance { get; init; }
    /// <summary>How often a chance to hide a friend with smoke is taken, 0 to 1.</summary>
    [Limits(0, 1)] public required float SmokeChance { get; init; }
    /// <summary>How much larger the aim error is when fully shaken by near misses, and how shaken it must be to duck.</summary>
    [Limits(0, 10)] public required float ShakenError { get; init; }
    [Limits(0, 2)] public required float DuckWhenShaken { get; init; }
}

public sealed class PointStats
{
    public required string Name { get; init; }
    public required string Title { get; init; }
    public required float[] At { get; init; }
    public required float RadiusM { get; init; }
    public required float TakeS { get; init; }
    /// <summary>Where its defenders arrive.</summary>
    public float[][] From { get; init; } = [];
    /// <summary>Where players come back once they hold it.</summary>
    public float[][] Spawn { get; init; } = [];
    /// <summary>In a round between two sides: who holds it at the start, 1 or 2, or 0 for nobody.</summary>
    [Limits(0, 2)] public float Owner { get; init; }
    /// <summary>In co-op, crates that stand here on top of the map. With any, the point is won by destroying them: with a frag that goes off this near, or by setting a charge, which takes take_s inside the ring.</summary>
    public MapBox[] Supplies { get; init; } = [];
    [Limits(0, 20)] public float BlastM { get; init; } = 2.5f;
    [System.Text.Json.Serialization.JsonIgnore] public bool IsSupplies => Supplies.Length > 0;
    /// <summary>The nearest place on the crates.</summary>
    public Vector3 OnSupplies(Vector3 from) => Supplies.Select(b => Vector3.Clamp(from, b.Min, b.Max)).MinBy(p => Vector3.Distance(p, from));
}

/// <summary>Co-op rules: players take points in order from bots.</summary>
public sealed class AssaultStats
{
    [Limits(30, 7200)] public required float TimeLimitS { get; init; }
    [Limits(0, 200)] public required float Respawns { get; init; }
    [Limits(0, 50)] public float RespawnsPerPlayer { get; init; }
    [Limits(0, 50)] public float RespawnsPerPoint { get; init; }
    /// <summary>Players wait this long at the start, while the bots take their places.</summary>
    [Limits(0, 60)] public float StartS { get; init; }
    /// <summary>How long the results stay up. Shorter once everyone has voted for the next match.</summary>
    [Limits(1, 120)] public required float RestartS { get; init; }
    [Limits(0, 64)] public required float Bots { get; init; }
    [Limits(0, 10)] public float BotsPerExtraPlayer { get; init; }
    [Limits(0, 100)] public required float Reinforcements { get; init; }
    [Limits(0, 50)] public float ReinforcementsPerExtraPlayer { get; init; }
    [Limits(0, 120)] public required float BotRespawnS { get; init; }
    /// <summary>How long the bots try to take a point back once it has fallen. 0 means they never do.</summary>
    [Limits(0, 600)] public float CounterS { get; init; }
    /// <summary>Seconds of quiet before they set out.</summary>
    [Limits(0, 120)] public float CounterDelayS { get; init; }
    /// <summary>How likely they are to try, 0 to 1, for each point but the last.</summary>
    [Limits(0, 1)] public float CounterChance { get; init; } = 1;
    /// <summary>How many come, as a share of those who defend a point.</summary>
    [Limits(0, 3)] public float CounterShare { get; init; } = 1;
    /// <summary>Above 0 this is a holdout: players start in the first point and keep it against this many waves. The counter settings shape each wave.</summary>
    [Limits(0, 50)] public float Waves { get; init; }
    /// <summary>How much larger each wave is than the one before, as a share of the bots of the match.</summary>
    [Limits(0, 2)] public float WaveGrowth { get; init; }
    /// <summary>Respawns earned by keeping a point they came back for.</summary>
    [Limits(0, 50)] public float RespawnsPerHold { get; init; }
    /// <summary>People on the players' side. Bots fill the places that players do not take. 0 leaves them out.</summary>
    [Limits(0, 16)] public float TeamSize { get; init; }
    /// <summary>Those bots return this long after they fall, at no cost, or sooner when a point is won.</summary>
    [Limits(1, 600)] public float TeamRespawnS { get; init; } = 25;
    /// <summary>How good those bots are.</summary>
    public string TeamBot { get; init; } = "bot.teammate";
    public required string Bot { get; init; }
    public required PointStats[] Points { get; init; }
}

public sealed class SideStats
{
    public required string Name { get; init; }
    /// <summary>Clothing color, as RRGGBB.</summary>
    public required string Color { get; init; }
    public required float[][] Spawn { get; init; }
}

/// <summary>Rules for two sides that fight over the same points. Bots fill the empty places on both.</summary>
public sealed class SkirmishStats
{
    [Limits(30, 7200)] public required float TimeLimitS { get; init; }
    [Limits(0, 60)] public float StartS { get; init; }
    [Limits(1, 120)] public required float RestartS { get; init; }
    /// <summary>People on each side, bots included.</summary>
    [Limits(1, 32)] public required float SideSize { get; init; }
    /// <summary>How many times the fallen of a side may come back together.</summary>
    [Limits(0, 200)] public required float Waves { get; init; }
    [Limits(0, 50)] public float WavesPerPoint { get; init; }
    /// <summary>Seconds from the first to fall until they return.</summary>
    [Limits(1, 120)] public required float WaveS { get; init; }
    /// <summary>Points must be taken in line: a side needs every one between its own end and the next.</summary>
    public bool InOrder { get; init; }
    public required string Bot { get; init; }
    /// <summary>Bots that move and fight as one group.</summary>
    [Limits(1, 16)] public required float GroupSize { get; init; }
    public required SideStats[] Sides { get; init; }
    public required PointStats[] Points { get; init; }
}

public sealed class MatchStats
{
    /// <summary>A map file, or empty for the built-in test yard.</summary>
    public string Map { get; init; } = "";
    public AssaultStats? Assault { get; init; }
    public SkirmishStats? Skirmish { get; init; }
    /// <summary>True when it is played in rounds, rather than an open practice area.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool HasRounds => Assault is not null || Skirmish is not null;
    [System.Text.Json.Serialization.JsonIgnore] public PointStats[] Points => Assault?.Points ?? Skirmish?.Points ?? [];
    public required string Name { get; init; }
    [Limits(0, 60)] public required float RespawnS { get; init; }
    public required float[][] SpawnPoints { get; init; }
    /// <summary>The loadout that self-made kits take their movement and gear weight from. Empty turns self-made kits off.</summary>
    public string CustomFrom { get; init; } = "";
    public DummyStats[] Dummies { get; init; } = [];
}

/// <summary>
/// Everything the simulation needs for one player, fully resolved. Weapon, Ammo and Attachments are for the weapon in hand;
/// Held gives the same kit with the other weapon in hand.
/// </summary>
public sealed record Kit(
    string Id, string Name, string WeaponId, MovementStats Movement, WeaponStats Weapon, AmmoStats Ammo, Armor Armor,
    IReadOnlyList<AttachmentStats> Attachments, float CarriedKg)
{
    public Kit? Sidearm { get; init; }
    /// <summary>Magazines carried besides the one in the weapon.</summary>
    public int Spares { get; init; }
    public IReadOnlyList<Carried> Grenades { get; init; } = [];

    /// <param name="slot">0 for the primary, 1 for the sidearm.</param>
    public Kit Held(int slot) => slot == 1 && Sidearm is not null ? Sidearm : this;

    public float MuzzleSpeed => Ammo.MuzzleSpeed(Weapon.BarrelMm);
}
