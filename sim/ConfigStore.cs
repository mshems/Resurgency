using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Resurgency.Sim;

public sealed class ConfigException(string message) : Exception(message);

/// <summary>
/// Loads a folder of JSON files and builds finished stats from them.
/// Order: "extends" left to right, then the file's own values, then attachment modifiers
/// (every set, then add, then mul), then limits. Anything unexpected stops the load and names the file and line.
/// </summary>
public sealed class ConfigStore
{
    sealed record Source(string File, JsonObject Root, Dictionary<string, int> Lines)
    {
        public string At(string path) => $"{File}:{(Lines.TryGetValue(path, out var n) ? n : 1)}";
    }

    /// <summary>A merged file, plus which places set each value, oldest first.</summary>
    sealed record Merged(JsonObject Root, Dictionary<string, List<string>> Origins);

    static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false) },
    };
    static readonly HashSet<string> Reserved = ["id", "extends"];

    readonly Dictionary<string, Source> _sources = [];
    readonly SortedDictionary<string, string> _texts = new(StringComparer.Ordinal);

    public static ConfigStore Load(string folder)
    {
        if (!Directory.Exists(folder)) throw new ConfigException($"Config folder not found: {folder}");
        var store = new ConfigStore();
        foreach (var path in Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            store.Add(Path.GetRelativePath(folder, path).Replace('\\', '/'), File.ReadAllText(path));
        return store;
    }

    /// <summary>Changes whenever any file in the folder is edited, added or removed.</summary>
    public static long Stamp(string folder)
    {
        try
        {
            return Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
                .Aggregate(17L, (sum, f) => unchecked((sum * 31 + File.GetLastWriteTimeUtc(f).Ticks) * 31 + f.GetHashCode()));
        }
        catch (IOException) { return 0; }
    }

    public void Add(string file, string text)
    {
        JsonObject root;
        Dictionary<string, int> lines;
        try
        {
            lines = IndexLines(text, file);
            root = JsonNode.Parse(text, documentOptions: new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })
                as JsonObject ?? throw new ConfigException($"{file}:1: the file must hold one {{ }} object");
        }
        catch (JsonException e)
        {
            throw new ConfigException($"{file}:{(e.LineNumber ?? 0) + 1}: not valid JSON");
        }
        if (root["id"] is not JsonValue v || !v.TryGetValue(out string? id))
            throw new ConfigException($"{file}:1: missing \"id\"");
        var source = new Source(file, root, lines);
        if (_sources.TryGetValue(id, out var other))
            throw new ConfigException($"{source.At("id")}: \"{id}\" is already defined in {other.File}");
        _sources[id] = source;
        _texts[file] = text;
    }

    public IEnumerable<string> Ids(string kind) => _sources.Keys.Where(id => id.StartsWith(kind + ".")).Order(StringComparer.Ordinal);

    /// <summary>All files as one compressed block, so a server can hand its settings to clients.</summary>
    public byte[] Pack()
    {
        using var memory = new MemoryStream();
        using (var zip = new BrotliStream(memory, CompressionLevel.Optimal)) JsonSerializer.Serialize(zip, _texts);
        return memory.ToArray();
    }

    public static ConfigStore Unpack(byte[] data)
    {
        const int limit = 8 * 1024 * 1024;
        using var zip = new BrotliStream(new MemoryStream(data), CompressionMode.Decompress);
        var text = new MemoryStream();
        var buffer = new byte[65536];
        for (int n; (n = zip.Read(buffer)) > 0;)
        {
            text.Write(buffer, 0, n);
            if (text.Length > limit) throw new ConfigException("The server's settings are too large");
        }
        var store = new ConfigStore();
        foreach (var (file, body) in JsonSerializer.Deserialize<Dictionary<string, string>>(text.ToArray())!) store.Add(file, body);
        return store;
    }

    /// <summary>Builds any single stats object by id.</summary>
    public T Build<T>(string id) => Finish<T>(Merge(id, null, []));

    public Armor BuildArmor(string id, string? askedFrom = null)
    {
        var armor = Finish<ArmorStats>(Merge(id, askedFrom, []));
        var from = _sources[id].At("pieces");
        return new(armor.Name, [.. armor.Pieces.Select(p => Finish<PieceStats>(Merge(p, from, [])))]);
    }

    public Kit BuildKit(string loadoutId) => BuildKit(loadoutId, out _);

    /// <summary>Builds a loadout. <paramref name="origins"/> maps each stat of the primary weapon to the places that set it.</summary>
    public Kit BuildKit(string loadoutId, out IReadOnlyDictionary<string, List<string>> origins)
    {
        var file = Get(loadoutId, null);
        return Assemble(loadoutId, Finish<LoadoutStats>(Merge(loadoutId, null, [])), file.At, out origins);
    }

    /// <summary>Builds a kit a player put together. Movement and gear weight come from the given loadout.</summary>
    public Kit BuildKit(Pick pick, string from, out IReadOnlyDictionary<string, List<string>> origins)
    {
        var basis = Finish<LoadoutStats>(Merge(from, null, []));
        var made = new LoadoutStats
        {
            Name = "My kit", Movement = basis.Movement, GearWeightKg = basis.GearWeightKg, Armor = pick.Armor, Primary = pick.Primary, Sidearm = pick.Sidearm, Grenades = pick.Grenades,
        };
        return Assemble(pick.ToString(), made, part => $"My kit, {part}", out origins);
    }

    public const int MaxGrenades = 4;

    public GrenadeStats BuildGrenade(string id, string? askedFrom = null)
    {
        var grenade = Finish<GrenadeStats>(Merge(id, askedFrom, []));
        if (grenade.Blast is null && grenade.Smoke is null) throw new ConfigException($"{_sources[id].File}: a grenade needs \"blast\", \"smoke\" or both");
        return grenade;
    }

    Kit Assemble(string id, LoadoutStats loadout, Func<string, string> at, out IReadOnlyDictionary<string, List<string>> origins)
    {
        var first = Arm(loadout.Primary, "primary", at, sidearm: false);
        var second = loadout.Sidearm is null ? default : Arm(loadout.Sidearm, "sidearm", at, sidearm: true);
        var movement = Finish<MovementStats>(Merge(loadout.Movement, at("movement"), []));
        var armor = BuildArmor(loadout.Armor, at("armor"));
        if (loadout.Grenades.Length > MaxGrenades) throw new ConfigException($"{at("grenades")}: at most {MaxGrenades} grenades can be carried");
        var grenades = loadout.Grenades.Select(g => new Carried(g, BuildGrenade(g, at("grenades")))).ToList();
        var carried = grenades.Sum(g => g.Stats.WeightKg) + loadout.GearWeightKg + armor.WeightKg + first.Stats.WeightKg + (second.Stats?.WeightKg ?? 0);
        int spares = (int)(loadout.Primary.Magazines ?? first.Stats.SpareMagazines), others = (int)(loadout.Sidearm?.Magazines ?? second.Stats?.SpareMagazines ?? 0);
        carried += spares * first.Stats.MagazineKg + others * (second.Stats?.MagazineKg ?? 0);
        origins = first.Origins;
        return new Kit(id, loadout.Name, loadout.Primary.Weapon, movement, first.Stats, first.Ammo, armor, first.Attachments, carried)
        {
            Grenades = grenades, Spares = spares,
            Sidearm = loadout.Sidearm is null ? null
                : new Kit(id, loadout.Name, loadout.Sidearm.Weapon, movement, second.Stats!, second.Ammo, armor, second.Attachments, carried) { Grenades = grenades, Spares = others },
        };
    }

    (WeaponStats Stats, AmmoStats Ammo, List<AttachmentStats> Attachments, IReadOnlyDictionary<string, List<string>> Origins) Arm(
        GunChoice choice, string part, Func<string, string> at, bool sidearm)
    {
        var weapon = Merge(choice.Weapon, at(part + ".weapon"), []);
        var plain = Finish<WeaponStats>(weapon);
        if (plain.Sidearm != sidearm)
            throw new ConfigException($"{at(part + ".weapon")}: {choice.Weapon} is {(sidearm ? "not a sidearm" : "a sidearm")}");

        var fitted = new List<AttachmentStats>();
        var modifiers = new List<(Modifier Mod, string From)>();
        var usedSlots = new HashSet<string>();
        foreach (var id in choice.Attachments)
        {
            var from = at(part + ".attachments");
            var attachment = Finish<AttachmentStats>(Merge(id, from, []));
            var slot = plain.Slots.FirstOrDefault(s => s.Value.Contains(attachment.Fits) && !usedSlots.Contains(s.Key)).Key
                ?? throw new ConfigException($"{from}: {id} needs a free \"{attachment.Fits}\" slot, and {choice.Weapon} has none");
            usedSlots.Add(slot);
            fitted.Add(attachment);
            var file = _sources[id].File;
            modifiers.AddRange(attachment.Modifiers.Select(m => (m, file)));
        }
        foreach (var (mod, from) in modifiers)
            if (mod.Op is not ("set" or "add" or "mul"))
                throw new ConfigException($"{from}: \"{mod.Op}\" is not a modifier; use set, add or mul");
        foreach (var op in new[] { "set", "add", "mul" })
            foreach (var (mod, from) in modifiers.Where(m => m.Mod.Op == op))
                Apply(weapon, mod, from);

        var stats = Finish<WeaponStats>(weapon);
        var ammo = Finish<AmmoStats>(Merge(choice.Ammo, at(part + ".ammo"), []));
        if (ammo.Caliber != stats.Caliber)
            throw new ConfigException($"{at(part + ".ammo")}: {choice.Ammo} is {ammo.Caliber}, but the weapon takes {stats.Caliber}");
        return (stats, ammo, fitted, weapon.Origins);
    }

    Source Get(string id, string? askedFrom) => _sources.TryGetValue(id, out var s) ? s
        : throw new ConfigException($"{(askedFrom is null ? "" : askedFrom + ": ")}nothing has the id \"{id}\"");

    Merged Merge(string id, string? askedFrom, List<string> chain)
    {
        var source = Get(id, askedFrom);
        if (chain.Contains(id))
            throw new ConfigException($"{askedFrom}: \"extends\" goes in a circle: {string.Join(" > ", chain)} > {id}");
        chain.Add(id);
        var result = new Merged([], []);
        if (source.Root["extends"] is { } extends)
        {
            if (extends is not JsonArray parents) throw new ConfigException($"{source.At("extends")}: \"extends\" must be a list of ids");
            foreach (var parent in parents)
            {
                var from = Merge(parent!.GetValue<string>(), source.At("extends"), chain);
                Overlay(result.Root, from.Root, "", (path) => AddOrigins(result, path, from.Origins[path]));
            }
        }
        Overlay(result.Root, source.Root, "", path => AddOrigins(result, path, [source.At(path)]));
        chain.RemoveAt(chain.Count - 1);
        return result;
    }

    static void AddOrigins(Merged m, string path, List<string> from)
    {
        if (!m.Origins.TryGetValue(path, out var list)) m.Origins[path] = list = [];
        list.AddRange(from);
    }

    static void Overlay(JsonObject target, JsonObject from, string prefix, Action<string> touched)
    {
        foreach (var (key, value) in from)
        {
            if (prefix == "" && Reserved.Contains(key)) continue;
            var path = prefix + key;
            touched(path);
            if (value is JsonObject child)
            {
                if (target[key] is not JsonObject into) target[key] = into = [];
                Overlay(into, child, path + ".", touched);
            }
            else target[key] = value?.DeepClone();
        }
    }

    static void Apply(Merged weapon, Modifier mod, string from)
    {
        var parts = mod.Stat.Split('.');
        JsonObject? at = weapon.Root;
        foreach (var part in parts[..^1]) at = at?[part] as JsonObject;
        if (at?[parts[^1]] is not JsonValue current || current.GetValueKind() != JsonValueKind.Number)
            throw new ConfigException($"{from}: the weapon has no number called \"{mod.Stat}\"");
        var old = current.Deserialize<float>();
        var next = mod.Op switch { "set" => mod.Value, "add" => old + mod.Value, _ => old * mod.Value };
        at[parts[^1]] = next;
        AddOrigins(weapon, mod.Stat, [$"{from} ({mod.Op} {mod.Value})"]);
    }

    T Finish<T>(Merged merged)
    {
        var root = (JsonObject)merged.Root.DeepClone();
        Check(typeof(T), root, "", merged);
        try { return root.Deserialize<T>(Options)!; }
        catch (JsonException e)
        {
            var path = (e.Path ?? "").TrimStart('$', '.');
            var top = path.Split('[')[0];
            var where = merged.Origins.TryGetValue(path, out var o) || merged.Origins.TryGetValue(top, out o) ? o[^1] : merged.Origins.Values.FirstOrDefault()?[^1] ?? "config";
            throw new ConfigException($"{where}: \"{path}\" is an unknown field or has the wrong kind of value");
        }
    }

    static void Check(Type type, JsonObject node, string prefix, Merged merged)
    {
        var fields = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .ToDictionary(p => JsonNamingPolicy.SnakeCaseLower.ConvertName(p.Name));
        string Last(string path) => merged.Origins.TryGetValue(path, out var o) ? o[^1] : "config";
        foreach (var key in node.Select(p => p.Key).ToList())
        {
            var path = prefix + key;
            if (!fields.TryGetValue(key, out var field)) throw new ConfigException($"{Last(path)}: unknown field \"{path}\"");
            if (field.GetCustomAttribute<LimitsAttribute>() is { } limits && node[key] is JsonValue v && v.GetValueKind() == JsonValueKind.Number)
                node[key] = Math.Clamp(v.Deserialize<double>(), limits.Min, limits.Max);
            if (field.PropertyType.Namespace == typeof(ConfigStore).Namespace && node[key] is JsonObject child)
                Check(field.PropertyType, child, path + ".", merged);
        }
        foreach (var (key, field) in fields)
            if (!node.ContainsKey(key) && field.GetCustomAttribute<System.Runtime.CompilerServices.RequiredMemberAttribute>() is not null)
            {
                var near = merged.Origins.Values.LastOrDefault()?[^1].Split(':')[0] ?? "config";
                throw new ConfigException($"{near}: missing field \"{prefix}{key}\"");
            }
    }

    /// <summary>Maps each dotted path to its line, so errors can point at it. Also rejects duplicate keys.</summary>
    static Dictionary<string, int> IndexLines(string text, string file)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var lines = new Dictionary<string, int>();
        var path = new Stack<string>();
        string? key = null;
        int line = 1, scanned = 0;
        while (reader.Read())
        {
            for (; scanned < reader.TokenStartIndex; scanned++) if (bytes[scanned] == '\n') line++;
            switch (reader.TokenType)
            {
                case JsonTokenType.PropertyName:
                    key = reader.GetString()!;
                    var full = string.Concat(path.Reverse()) + key;
                    if (path.All(p => p != "[]") && !lines.TryAdd(full, line))
                        throw new ConfigException($"{file}:{line}: \"{full}\" appears twice");
                    break;
                case JsonTokenType.StartObject: path.Push(path.Count == 0 ? "" : key is null ? "[]" : key + "."); key = null; break;
                case JsonTokenType.StartArray: path.Push("[]"); key = null; break;
                case JsonTokenType.EndObject or JsonTokenType.EndArray: path.Pop(); key = null; break;
            }
        }
        return lines;
    }
}
