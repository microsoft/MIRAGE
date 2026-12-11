using System.Buffers.Binary;
using dnlib.DotNet;
using dnlib.DotNet.Emit;
using dnlib.DotNet.Writer;
using static FrostyMorphDeobfuscator.Utils;

namespace FrostyMorphDeobfuscator;

internal static class Deobfuscator
{
    public static int Main(string[] args)
    {
        if (args.Length == 0 || args is ["--help"])
        {
            Console.WriteLine(SimpleCmdlineParser.Help);
            return args.Length == 0 ? 1 : 0;
        }
        try
        {
            // Resolve the cipher parameters before scanning call sites.
            var options = new SimpleCmdlineParser(args);
            var config = DeobfuscatorConfig.Load(options.ConfigPath);
            using var module = ModuleDefMD.Load(options.BinaryPath);
            config.ResolveConstants(module);
            Console.WriteLine($"Cipher constants: seed={config.Seed}, squ_ui1={config.Squ1}, squ_ui2={config.Squ2}, squ_ui3={config.Squ3}.");
            var cipher = new InjectedSeedCipher(config, module);
            int patched = 0, skipped = 0;
            // Loop over each function, search for decryption calls
            foreach (var method in module.GetTypes().SelectMany(type => type.Methods).Where(method => method.HasBody))
            {
                var instructions = method.Body.Instructions;
                for (int i = 0; i < instructions.Count; i++)
                {
                    if (instructions[i].OpCode != OpCodes.Call || instructions[i].Operand is not IMethod called) continue;
                    // Prefer full method names when short names are ambiguous.
                    if (!config.Functions.TryGetValue(called.FullName, out var kind) &&
                        !config.Functions.TryGetValue(called.Name.String, out kind)) continue;
                    try
                    {
                        if (!ValidSignature(called, kind) || !TryReadArray(instructions, i, kind, out int start,
                            out var words, out int length))
                            throw new NotSupportedException("Unsupported decryptor signature or array initialization.");
                        if (HasEntryInside(method.Body, start, i))
                            throw new NotSupportedException("A branch or exception boundary enters the argument instructions.");
                        var bytes = cipher.Decrypt(words, length);
                        var replacement = kind == DecryptionKind.Array
                            ? ArrayOutput.Create(module, method, start, bytes)
                            : new List<Instruction> { Constant(kind, bytes) };
                        // Keep instruction objects intact so existing targets remain valid.
                        for (int j = start; j < i; j++)
                        {
                            instructions[j].OpCode = OpCodes.Nop;
                            instructions[j].Operand = null;
                        }
                        instructions[i].OpCode = replacement[0].OpCode;
                        instructions[i].Operand = replacement[0].Operand;
                        for (int j = 1; j < replacement.Count; j++) instructions.Insert(i + j, replacement[j]);
                        i += replacement.Count - 1;
                        if (kind == DecryptionKind.Array) method.Body.SimplifyBranches();
                        patched++;
                    }
                    catch (Exception ex) when (ex is NotSupportedException or InvalidDataException)
                    {
                        Console.Error.WriteLine($"Skipped {method.FullName} IL_{instructions[i].Offset:X4}: {ex.Message}");
                        skipped++;
                    }
                }
            }
            Console.WriteLine($"Patched: {patched}; skipped: {skipped}.");
            if (patched == 0) throw new InvalidDataException("No calls were patched. Check the config and input binary.");
            // Preserve metadata tokens used by the original code.
            var writer = new ModuleWriterOptions(module);
            writer.MetadataOptions.Flags = MetadataFlags.PreserveAll |
                MetadataFlags.AlwaysCreateGuidHeap | MetadataFlags.PreserveExtraSignatureData;
            // Let dnlib reject invalid IL.
            WriteOutput(module, writer, options.OutputPath);
            Console.WriteLine($"Saved: {options.OutputPath}");
            return skipped == 0 ? 0 : 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
    }

    private static bool TryReadArray(IList<Instruction> il, int call, DecryptionKind kind,
        out int start, out int[] words, out int length)
    {
        start = -1;
        words = null;
        length = kind is DecryptionKind.Double or DecryptionKind.Int64 ? 8 : 4;
        int end = call;
        // Strings and arrays pass their byte length as the last argument.
        if (kind is DecryptionKind.String or DecryptionKind.Array)
        {
            end = Previous(il, call);
            if (end < 0 || !il[end].IsLdcI4()) return false;
            length = il[end].GetLdcI4Value();
        }
        // Accept only a complete, contiguous int[] expression directly feeding this call.
        for (int array = end - 1; array > 0; array--)
        {
            if (il[array].OpCode != OpCodes.Newarr || il[array].Operand is not ITypeDefOrRef type ||
                type.FullName != "System.Int32") continue;
            start = Previous(il, array);
            if (start < 0 || !il[start].IsLdcI4()) return false;
            int count = il[start].GetLdcI4Value();
            if (count < 1 || (long)count * 4 > int.MaxValue) return false;
            int pos = Next(il, array + 1, end);
            if (pos < end && il[pos].OpCode == OpCodes.Dup)
            {
                int token = Next(il, pos + 1, end);
                int init = Next(il, token + 1, end);
                if (token < end && init < end && il[token].OpCode == OpCodes.Ldtoken &&
                    il[token].Operand is IField field && il[init].OpCode == OpCodes.Call &&
                    il[init].Operand is IMethod initialize &&
                    initialize.FullName == "System.Void System.Runtime.CompilerServices.RuntimeHelpers::InitializeArray(System.Array,System.RuntimeFieldHandle)")
                {
                    // Read encrypted words from the field's RVA data.
                    var data = field.ResolveFieldDef()?.InitialValue;
                    if (data == null || data.Length < (long)count * 4 || Next(il, init + 1, end) != end) return false;
                    words = new int[count];
                    for (int j = 0; j < count; j++) words[j] = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(j * 4, 4));
                    return true;
                }
            }
            // Unassigned elements stay zero; later stores replace earlier ones.
            var assignments = new Dictionary<int, int>();
            while (pos < end)
            {
                if (il[pos].OpCode != OpCodes.Dup) return false;
                int index = Next(il, pos + 1, end), value = Next(il, index + 1, end);
                int store = Next(il, value + 1, end);
                if (store >= end || !il[index].IsLdcI4() || !il[value].IsLdcI4() || il[store].OpCode != OpCodes.Stelem_I4) return false;
                int element = il[index].GetLdcI4Value();
                if (element < 0 || element >= count) return false;
                assignments[element] = il[value].GetLdcI4Value();
                pos = Next(il, store + 1, end);
            }
            if ((long)length > ((long)count - 1) * 4 || length < 0) return false;
            // Only words used by Decrypt need to be materialized.
            words = new int[1 + (int)(((long)length + 3) / 4)];
            foreach (var pair in assignments)
                if (pair.Key < words.Length) words[pair.Key] = pair.Value;
            return true;
        }
        return false;
    }
}
