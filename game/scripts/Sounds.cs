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
        Make("step", 0.09f, -24, t => Noise() * Mathf.Exp(-t * 60) * 0.5f + Mathf.Sin(t * 420) * Mathf.Exp(-t * 55) * 0.6f);
        Make("land", 0.2f, -14, t => Noise() * Mathf.Exp(-t * 30) * 0.4f + Mathf.Sin(t * 330) * Mathf.Exp(-t * 24) * 0.8f);
        Make("click", 0.04f, -16, t => Noise() * Mathf.Exp(-t * 160));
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

    public void Play(string name)
    {
        var (player, volume) = _players[name];
        player.PitchScale = 0.95f + (float)_random.NextDouble() * 0.1f;
        player.VolumeDb = volume;
        player.Play();
    }
}
