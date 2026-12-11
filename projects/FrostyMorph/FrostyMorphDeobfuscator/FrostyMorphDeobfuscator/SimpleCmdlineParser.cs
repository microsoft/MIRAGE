namespace FrostyMorphDeobfuscator;

internal sealed class SimpleCmdlineParser
{
    public const string Help = """
        FrostyMorphDeobfuscator - static .NET deobfuscator
        Usage: FrostyMorphDeobfuscator --binary <file> --config <file> --output <file>
        The decryption key is read from the input binary's #GUID metadata stream.
        --help   Show this help message.
        """;

    public string BinaryPath { get; }
    public string ConfigPath { get; }
    public string OutputPath { get; }

    public SimpleCmdlineParser(string[] args)
    {
        var values = new Dictionary<string, string>();
        for (int i = 0; i < args.Length; i += 2)
        {
            if (args[i] is not ("--binary" or "--config" or "--output"))
                throw new ArgumentException($"Unknown argument: {args[i]}");
            if (i + 1 == args.Length || args[i + 1].StartsWith("--") || !values.TryAdd(args[i], args[i + 1]))
                throw new ArgumentException($"Missing value or duplicate argument: {args[i]}");
        }
        // Normalize paths before checking for input/output collisions.
        BinaryPath = Required("--binary");
        ConfigPath = Required("--config");
        OutputPath = Required("--output");
        if (!File.Exists(BinaryPath)) throw new FileNotFoundException("Input binary not found.", BinaryPath);
        if (!File.Exists(ConfigPath)) throw new FileNotFoundException("Config file not found.", ConfigPath);
        if (string.Equals(BinaryPath, OutputPath, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(ConfigPath, OutputPath, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Output must differ from the input binary and config.");
        if (File.Exists(OutputPath)) throw new IOException($"Output already exists: {OutputPath}");
        if (!Directory.Exists(Path.GetDirectoryName(OutputPath)))
            throw new DirectoryNotFoundException("Output directory does not exist.");

        string Required(string name) => values.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value)
            ? Path.GetFullPath(value) : throw new ArgumentException($"Missing required argument: {name}");
    }
}
