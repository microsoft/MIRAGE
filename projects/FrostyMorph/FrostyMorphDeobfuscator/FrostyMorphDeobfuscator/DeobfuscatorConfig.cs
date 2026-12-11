using System.Globalization;
using dnlib.DotNet;

namespace FrostyMorphDeobfuscator;

public enum DecryptionKind { String, Float, Int32, Int64, Double, Array }

public sealed class DeobfuscatorConfig
{
    public Dictionary<string, DecryptionKind> Functions { get; } = new(StringComparer.Ordinal);
    public uint Squ1 { get; private set; }
    public uint Squ2 { get; private set; }
    public uint Squ3 { get; private set; }
    public uint Seed { get; private set; }
    public uint GuidIndex { get; private set; }
    public bool NeedsExtraction { get; private set; }

    public void ResolveConstants(ModuleDefMD module)
    {
        // A complete manual set bypasses extraction.
        if (!NeedsExtraction) return;
        var values = SeedExtractor.Extract(module, this);
        Seed = values.Seed;
        Squ1 = values.Squ1;
        Squ2 = values.Squ2;
        Squ3 = values.Squ3;
        NeedsExtraction = false;
    }

    public static DeobfuscatorConfig Load(string path)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';')) continue;
            var parts = line.Split('=', 2, StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || parts[1].Length == 0 || !values.TryAdd(parts[0], parts[1]))
                throw new FormatException($"Invalid or duplicate config entry: {line}");
        }

        // Use all four manual constants or extract them together.
        var constantNames = new[] { "seed", "squ_ui1", "squ_ui2", "squ_ui3" };
        int constantCount = constantNames.Count(values.ContainsKey);
        if (constantCount is not (0 or 4))
            throw new FormatException("Provide seed, squ_ui1, squ_ui2, and squ_ui3 together, or omit all four for automatic extraction.");
        var config = new DeobfuscatorConfig
        {
            NeedsExtraction = constantCount == 0,
            GuidIndex = values.ContainsKey("guidIndex") ? Number("guidIndex") : 0
        };
        if (constantCount == 4)
        {
            config.Seed = Number("seed");
            config.Squ1 = Number("squ_ui1");
            config.Squ2 = Number("squ_ui2");
            config.Squ3 = Number("squ_ui3");
        }
        // Map configured method names to the type of value they decrypt.
        var names = new[] { "decryptStringName", "decryptFloatName", "decryptIntName",
            "decryptInt64Name", "decryptDoubleName", "decryptArrayName" };
        for (int i = 0; i < names.Length; i++)
            if (values.TryGetValue(names[i], out var name) && !config.Functions.TryAdd(name, (DecryptionKind)i))
                throw new FormatException($"Duplicate decryptor name: {name}");
        var known = names.Concat(new[] { "squ_ui1", "squ_ui2", "squ_ui3", "seed", "guidIndex" });
        var unknown = values.Keys.Except(known).ToArray();
        if (unknown.Length != 0) throw new FormatException($"Unknown config entries: {string.Join(", ", unknown)}");
        if (config.Functions.Count == 0) throw new FormatException("Configure at least one decryptor function name.");
        return config;

        uint Number(string key)
        {
            if (!values.TryGetValue(key, out var text)) throw new FormatException($"Missing config entry: {key}");
            if (text.EndsWith('u') || text.EndsWith('U')) text = text[..^1];
            bool hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
            if (uint.TryParse(hex ? text[2..] : text, hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None,
                CultureInfo.InvariantCulture, out uint value)) return value;
            throw new FormatException($"Invalid unsigned 32-bit value for {key}.");
        }
    }
}
