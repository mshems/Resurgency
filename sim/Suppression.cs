using System.Numerics;

namespace Resurgency.Sim;

/// <summary>How rounds passing close by unsettle someone.</summary>
public sealed class SuppressionStats
{
    /// <summary>A round this close to the head counts, and counts for more the closer it is.</summary>
    [Limits(0, 10)] public required float NearM { get; init; }
    /// <summary>How much the closest miss adds. Fully shaken is 1.</summary>
    [Limits(0, 1)] public required float PerRound { get; init; }
    /// <summary>What a blast right beside you adds, falling to nothing at one and a half times its reach.</summary>
    [Limits(0, 1)] public required float PerBlast { get; init; }
    /// <summary>It lasts this long after the last miss, then takes this long to go from full to nothing.</summary>
    [Limits(0, 10)] public required float HoldS { get; init; }
    [Limits(0.1, 30)] public required float RecoverS { get; init; }
    /// <summary>When fully shaken: how much wider the weapon sways, and how much longer aiming takes. 1 is twice.</summary>
    [Limits(0, 10)] public required float Sway { get; init; }
    [Limits(0, 5)] public required float SlowAim { get; init; }
    /// <summary>How far the closest miss knocks the view.</summary>
    [Limits(0, 10)] public required float FlinchDeg { get; init; }
}

/// <summary>How shaken someone is by near misses, from 0 to 1.</summary>
public struct Suppression
{
    public float Level;
    float _hold;
    int _misses;

    /// <summary>A round went past this far from the head. Returns how the view flinches.</summary>
    public Vector2 Miss(SuppressionStats s, float distance)
    {
        var near = 1 - 0.7f * Math.Clamp(distance / MathF.Max(s.NearM, 0.01f), 0, 1);
        Add(s, s.PerRound * near);
        var turn = ++_misses * 2.4f;
        return new Vector2(MathF.Cos(turn), MathF.Sin(turn) * 0.6f) * (s.FlinchDeg * MathF.PI / 180 * near);
    }

    public void Blast(SuppressionStats s, float distance, float radius) => Add(s, s.PerBlast * Math.Clamp(1 - distance / (radius * 1.5f), 0, 1));

    void Add(SuppressionStats s, float amount)
    {
        if (amount <= 0) return;
        (Level, _hold) = (MathF.Min(1, Level + amount), s.HoldS);
    }

    /// <summary>Call every tick, before the weapon moves.</summary>
    public void Step(SuppressionStats s, ref PlayerState p, float dt)
    {
        if (_hold > 0) _hold -= dt;
        else Level = MathF.Max(0, Level - dt / s.RecoverS);
        (p.ExtraSway, p.SlowAim) = (Level * s.Sway, Level * s.SlowAim);
    }
}
