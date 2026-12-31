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
    [Limits(0, 1)] public required float LandingSpeedLoss { get; init; }
    [Limits(0.01, 3)] public required float LandingRecoverS { get; init; }
    [Limits(0, 20)] public required float LandingMinFallSpeed { get; init; }

    [Limits(0.1, 1)] public required float HullHalfWidth { get; init; }
    [Limits(1, 2.5)] public required float StandHeight { get; init; }
    [Limits(0.6, 2)] public required float CrouchHeight { get; init; }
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

/// <summary>How the placeholder model is drawn. Changes nothing about how the weapon works.</summary>
public sealed class LookStats
{
    public Shape Shape { get; init; }
    [Limits(0, 600)] public float GuardMm { get; init; } = 230;
    [Limits(0, 400)] public float StockMm { get; init; } = 160;
    [Limits(20, 400)] public float MagazineMm { get; init; } = 140;
    /// <summary>Color of the furniture, such as 6d7258.</summary>
    public string Tint { get; init; } = "6d7258";
}

public enum Fitting { Plain, Suppressor, Grip, Dot, Scope }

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
}

public sealed class LoadoutStats
{
    public required string Name { get; init; }
    public required string Movement { get; init; }
    public required GunChoice Primary { get; init; }
    public GunChoice? Sidearm { get; init; }
    public required string Armor { get; init; }
    [Limits(0, 60)] public required float GearWeightKg { get; init; }
}

public sealed class ArmorStats
{
    public required string Name { get; init; }
    [Limits(0, 500)] public required float Rating { get; init; }
    public required Zone[] Zones { get; init; }
    [Limits(0, 40)] public required float WeightKg { get; init; }
}

public sealed class MaterialStats
{
    public required string Name { get; init; }
    /// <summary>Rating per centimetre of path through it.</summary>
    [Limits(0, 1000)] public required float RatingPerCm { get; init; }
}

public enum Zone { Head, Chest, Stomach, Arms, Legs }

public sealed class BodyStats
{
    [Limits(1, 1000)] public required float Health { get; init; }
    [Limits(0, 1000)] public required float RatingPerCm { get; init; }
    /// <summary>Share of base damage that still hurts when armor stops the round.</summary>
    [Limits(0, 1)] public required float BluntFraction { get; init; }
    public required Dictionary<Zone, float> Zones { get; init; }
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

public sealed class MatchStats
{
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
    string Id, string Name, string WeaponId, MovementStats Movement, WeaponStats Weapon, AmmoStats Ammo, ArmorStats Armor,
    IReadOnlyList<AttachmentStats> Attachments, float CarriedKg)
{
    public Kit? Sidearm { get; init; }

    /// <param name="slot">0 for the primary, 1 for the sidearm.</param>
    public Kit Held(int slot) => slot == 1 && Sidearm is not null ? Sidearm : this;

    public float MuzzleSpeed => Ammo.MuzzleSpeed(Weapon.BarrelMm);
}
