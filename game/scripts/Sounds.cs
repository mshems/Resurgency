using Godot;

namespace Resurgency.Game;

/// <summary>Placeholder sounds made from noise, so timing can be felt before there is real audio.</summary>
public partial class Sounds : Node
{
    const int Rate = 22050;
    readonly Dictionary<string, (AudioStreamPlayer Player, float Volume)> _players = [];

    public override void _Ready()
    {
        Make("shot", 0.28f, -8, t => Noise() * Mathf.Exp(-t * 26) * 0.8f + Mathf.Sin(t * 520 * Mathf.Exp(-t * 9)) * Mathf.Exp(-t * 18) * 0.7f);
        Make("pistol", 0.2f, -10, t => Noise() * Mathf.Exp(-t * 38) * 0.8f + Mathf.Sin(t * 760 * Mathf.Exp(-t * 9)) * Mathf.Exp(-t * 26) * 0.6f);
        Make("draw", 0.16f, -18, t => Noise() * Mathf.Exp(-t * 34) * Mathf.Min(1, t * 60) * 0.6f);
        Make("muffled", 0.16f, -14, t => Noise() * Mathf.Exp(-t * 48) * 0.5f + Mathf.Sin(t * 300) * Mathf.Exp(-t * 40) * 0.5f);
        Make("hit", 0.07f, -12, t => Mathf.Sin(t * 5200) * Mathf.Exp(-t * 70) * 0.6f);
        Make("hurt", 0.16f, -8, t => Noise() * Mathf.Exp(-t * 45) * 0.4f + Mathf.Sin(t * 520) * Mathf.Exp(-t * 28) * 0.8f);
        Make("thud", 0.1f, -14, t => Noise() * Mathf.Exp(-t * 70) * 0.7f);
        Make("step", 0.09f, -24, t => Noise() * Mathf.Exp(-t * 60) * 0.5f + Mathf.Sin(t * 420) * Mathf.Exp(-t * 55) * 0.6f);
        Make("land", 0.2f, -14, t => Noise() * Mathf.Exp(-t * 30) * 0.4f + Mathf.Sin(t * 330) * Mathf.Exp(-t * 24) * 0.8f);
        Make("click", 0.04f, -16, t => Noise() * Mathf.Exp(-t * 160));
        Make("magout", 0.09f, -15, t => Noise() * Mathf.Exp(-t * 70) * 0.7f + Mathf.Sin(t * 2600) * Mathf.Exp(-t * 80) * 0.3f);
        Make("magin", 0.12f, -11, t => Noise() * Mathf.Exp(-t * 90) * 0.8f + Mathf.Sin(t * 900) * Mathf.Exp(-t * 50) * 0.6f);
        Make("bolt", 0.12f, -12, t => (Noise() * 0.8f + Mathf.Sin(t * 3400) * 0.4f) * (Mathf.Exp(-t * 120) + (t > 0.045f ? Mathf.Exp(-(t - 0.045f) * 90) : 0)));
        Make("blast", 1.3f, 0, t => Noise() * Mathf.Exp(-t * 7) * 0.8f + Mathf.Sin(t * 260 * Mathf.Exp(-t * 3)) * Mathf.Exp(-t * 5) * 0.9f);
        Make("hiss", 2.2f, -20, t => Noise() * Mathf.Min(1, t * 12) * Mathf.Exp(-t * 1.6f) * 0.6f);
        Make("clink", 0.09f, -14, t => Mathf.Sin(t * 6900) * Mathf.Exp(-t * 60) * 0.4f + Noise() * Mathf.Exp(-t * 110) * 0.5f);
        Make("pin", 0.12f, -16, t => Mathf.Sin(t * 9800) * Mathf.Exp(-t * 50) * 0.35f + (t > 0.05f ? Noise() * Mathf.Exp(-(t - 0.05f) * 120) * 0.5f : 0));
        Make("throw", 0.2f, -18, t => Noise() * Mathf.Sin(Mathf.Min(1, t * 5) * Mathf.Pi) * 0.35f);
        Make("crack", 0.09f, -9, t => Noise() * Mathf.Exp(-t * 130) + Mathf.Sin(t * 15000) * Mathf.Exp(-t * 170) * 0.5f);
        Make("whiz", 0.22f, -15, t => (Noise() * 0.5f + Mathf.Sin(t * (5200 - t * 11000))) * Mathf.Sin(Mathf.Min(1, t / 0.22f) * Mathf.Pi) * 0.4f);
        Make("steel", 0.5f, -16, t => (Mathf.Sin(t * 8200) + Mathf.Sin(t * 12900) * 0.6f) * Mathf.Exp(-t * 11) * 0.5f);
    }

    readonly Random _random = new(7);
    float Noise() => (float)_random.NextDouble() * 2 - 1;

    void Make(string name, float seconds, float volume, Func<float, float> wave)
    {
        var data = new byte[(int)(seconds * Rate) * 2];
        for (int i = 0; i < data.Length / 2; i++)
            BitConverter.TryWriteBytes(data.AsSpan(i * 2), (short)(Mathf.Clamp(wave(i / (float)Rate), -1, 1) * 32000));
        var stream = new AudioStreamWav { Data = data, Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = Rate };
        var player = new AudioStreamPlayer { Stream = stream, VolumeDb = volume, MaxPolyphony = 6 };
        AddChild(player);
        _players[name] = (player, volume);
    }

    /// <summary>Plays from a place in the world. Reach is roughly how far it stays clear, in metres.</summary>
    public void PlayAt(string name, Vector3 at, float reach)
    {
        var (source, volume) = _players[name];
        var player = new AudioStreamPlayer3D
        {
            Stream = source.Stream, VolumeDb = volume + 6, UnitSize = reach, MaxDb = volume + 8, PitchScale = 0.95f + (float)_random.NextDouble() * 0.1f,
        };
        AddChild(player);
        player.GlobalPosition = at;
        player.Finished += player.QueueFree;
        player.Play();
    }

    public void Play(string name)
    {
        var (player, volume) = _players[name];
        player.PitchScale = 0.95f + (float)_random.NextDouble() * 0.1f;
        player.VolumeDb = volume;
        player.Play();
    }
}
