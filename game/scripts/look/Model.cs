using Godot;

namespace Resurgency.Game;

/// <summary>A mesh from people.bin, which tools/make_people.py writes: points at rest, where each lies in its picture, and the hit boxes it follows.</summary>
public sealed class Model
{
    public Vector3[] At = [], Out = [];
    public Vector2[] Lay = [];
    public byte[] Bones = [], Shares = [];
    public int[] Order = [];

    static Dictionary<string, Model>? _all;

    public static Model Of(string name) => (_all ??= Read())[name];

    static Dictionary<string, Model> Read()
    {
        using var file = Godot.FileAccess.Open("res://look/people.bin", Godot.FileAccess.ModeFlags.Read);
        using var data = new BinaryReader(new MemoryStream(file.GetBuffer((long)file.GetLength())));
        var all = new Dictionary<string, Model>();
        for (uint left = data.ReadUInt32(); left > 0; left--)
        {
            var name = new string(data.ReadChars(data.ReadByte()));
            int points = data.ReadInt32(), corners = data.ReadInt32();
            var m = all[name] = new() { At = new Vector3[points], Out = new Vector3[points], Lay = new Vector2[points], Order = new int[corners] };
            for (int i = 0; i < points; i++) m.At[i] = new(data.ReadSingle(), data.ReadSingle(), data.ReadSingle());
            for (int i = 0; i < points; i++) m.Out[i] = new Vector3(data.ReadSByte(), data.ReadSByte(), data.ReadSByte()).Normalized();
            for (int i = 0; i < points; i++) m.Lay[i] = new Vector2(data.ReadUInt16(), data.ReadUInt16()) / 65535;
            m.Bones = data.ReadBytes(points * 4);
            m.Shares = data.ReadBytes(points * 4);
            for (int i = 0; i < corners; i++) m.Order[i] = data.ReadUInt16();
        }
        return all;
    }
}
