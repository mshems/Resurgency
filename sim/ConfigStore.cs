using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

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

    static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    static readonly HashSet<string> Reserved = ["id", "extends"];

    readonly Dictionary<string, Source> _sources = [];

    public static ConfigStore Load(string folder)
    {
        if (!Directory.Exists(folder)) throw new ConfigException($"Config folder not found: {folder}");
        var store = new ConfigStore();
        foreach (var path in Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            store.Add(Path.GetRelativePath(folder, path).Replace('\\', '/'), File.ReadAllText(path));
        return store;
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
    }

    public Kit BuildKit(string loadoutId) => BuildKit(loadoutId, out _);

    /// <summary>Builds a loadout. <paramref name="origins"/> maps each weapon stat to the places that set it.</summary>
    public Kit BuildKit(string loadoutId, out IReadOnlyDictionary<string, List<string>> origins)
    {
        var loadoutFile = Get(loadoutId, null);
        var loadout = Finish<LoadoutStats>(Merge(loadoutId, null, []));
        var weapon = Merge(loadout.Weapon, loadoutFile.At("weapon"), []);
        var plain = Finish<WeaponStats>(weapon);

        var names = new List<string>();
        var modifiers = new List<(Modifier Mod, string From)>();
        var usedSlots = new HashSet<string>();
        foreach (var id in loadout.Attachments)
        {
            var from = loadoutFile.At("attachments");
            var attachment = Finish<AttachmentStats>(Merge(id, from, []));
            var slot = plain.Slots.FirstOrDefault(s => s.Value.Contains(attachment.Fits) && !usedSlots.Contains(s.Key)).Key
                ?? throw new ConfigException($"{from}: {id} needs a free \"{attachment.Fits}\" slot, and {loadout.Weapon} has none");
            usedSlots.Add(slot);
            names.Add(attachment.Name);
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
        var ammo = Finish<AmmoStats>(Merge(loadout.Ammo, loadoutFile.At("ammo"), []));
        if (ammo.Caliber != stats.Caliber)
            throw new ConfigException($"{loadoutFile.At("ammo")}: {loadout.Ammo} is {ammo.Caliber}, but the weapon takes {stats.Caliber}");
        var movement = Finish<MovementStats>(Merge(loadout.Movement, loadoutFile.At("movement"), []));
        origins = weapon.Origins;
        return new Kit(movement, stats, ammo, names, loadout.GearWeightKg + stats.WeightKg);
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
            var where = merged.Origins.TryGetValue(path, out var o) ? o[^1] : merged.Origins.Values.FirstOrDefault()?[^1] ?? "config";
            throw new ConfigException($"{where}: \"{path}\" has the wrong type");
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
