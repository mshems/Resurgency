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

    /// <summary>
    /// The body in the file has short legs under a long back: hip joints at 0.86 m of 1.75. A man's are a little over half way up.
    /// This is how high a point of it is once the legs are as long as they should be and the back as short, with shoulders where they were.
    /// </summary>
    public static float Raised(float y)
    {
        ReadOnlySpan<(float From, float To)> marks = [(0, 0), (0.075f, 0.072f), (0.466f, 0.491f), (0.86f, 0.91f), (1.3f, 1.3f)];
        for (int i = 1; i < marks.Length; i++)
            if (y < marks[i].From) return Mathf.Lerp(marks[i - 1].To, marks[i].To, (y - marks[i - 1].From) / (marks[i].From - marks[i - 1].From));
        return y;
    }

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
            // Arms hang beside the back and keep their length.
            if (name is "jacket" or "trousers" or "boots")
                for (int i = 0; i < points; i++)
                {
                    var p = m.At[i];
                    m.At[i] = p with { Y = Mathf.Lerp(Raised(p.Y), p.Y, p.Y > 0.86f ? Mathf.SmoothStep(0.2f, 0.26f, Mathf.Abs(p.X)) : 0) };
                }
            for (int i = 0; i < points; i++) m.Out[i] = new Vector3(data.ReadSByte(), data.ReadSByte(), data.ReadSByte()).Normalized();
            for (int i = 0; i < points; i++) m.Lay[i] = new Vector2(data.ReadUInt16(), data.ReadUInt16()) / 65535;
            m.Bones = data.ReadBytes(points * 4);
            m.Shares = data.ReadBytes(points * 4);
            // Boots crease across the ball of the foot: from there on they follow the toes.
            if (name == "boots")
                for (int i = 0; i < points; i++)
                {
                    float toes = Mathf.SmoothStep(-People.Crease.Z - 0.015f, -People.Crease.Z + 0.015f, -m.At[i].Z);
                    if (toes <= 0) continue;
                    int side = m.At[i].X > 0 ? 0 : 1, share = Mathf.RoundToInt(toes * 255);
                    (m.Bones[i * 4], m.Bones[i * 4 + 1], m.Bones[i * 4 + 2], m.Bones[i * 4 + 3]) = ((byte)(12 + side * 3), (byte)(People.Toes + side), 0, 0);
                    (m.Shares[i * 4], m.Shares[i * 4 + 1], m.Shares[i * 4 + 2], m.Shares[i * 4 + 3]) = ((byte)(255 - share), (byte)share, 0, 0);
                }
            for (int i = 0; i < corners; i++) m.Order[i] = data.ReadUInt16();
        }
        return all;
    }
}
