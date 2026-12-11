using dnlib.DotNet;
using dnlib.DotNet.Emit;

namespace FrostyMorphDeobfuscator;

public readonly record struct SeedValues(uint Seed, uint Squ1, uint Squ2, uint Squ3);

public static class SeedExtractor
{
    public static SeedValues Extract(ModuleDefMD module, DeobfuscatorConfig config)
    {
        // Locate the cipher type through the configured decryptors.
        var candidates = module.GetTypes().Where(type => type.Methods.Any(method =>
            config.Functions.ContainsKey(method.FullName) || config.Functions.ContainsKey(method.Name.String))).ToArray();
        if (candidates.Length != 1)
            throw new InvalidDataException("Seed extraction requires configured decryptors in exactly one type. Use full method names to resolve ambiguity.");
        var type = candidates[0];
        var names = new[] { "Seed", "_squ_ui1", "_squ_ui2", "_squ_ui3" };
        var fields = new FieldDef[4];
        for (int i = 0; i < names.Length; i++)
        {
            var matches = type.Fields.Where(field => field.Name == names[i]).ToArray();
            if (matches.Length != 1 || !matches[0].IsStatic || matches[0].FieldSig?.Type.FullName != "System.UInt32")
                throw new InvalidDataException($"Seed extraction requires a unique static UInt32 field named {names[i]}.");
            fields[i] = matches[0];
        }
        var constructors = type.Methods.Where(method => method.IsStaticConstructor).ToArray();
        if (constructors.Length != 1 || !constructors[0].HasBody || constructors[0].Body.ExceptionHandlers.Count != 0)
            throw new InvalidDataException("Seed extraction requires a simple static constructor.");
        var constructor = constructors[0];
        var il = constructor.Body.Instructions.Where(ins => ins.OpCode != OpCodes.Nop).ToArray();
        // Expect one seed store, three literal/seed XOR stores, then ret.
        if (il.Length != 15 || il[^1].OpCode != OpCodes.Ret || !il[0].IsLdcI4() ||
            il[1].OpCode != OpCodes.Stsfld || Field(il[1]) != fields[0])
            throw new InvalidDataException("Unsupported seed initializer. Supply all four constants manually.");
        // Match by field so store order can vary, but duplicate assignments fail.
        var constants = new Dictionary<FieldDef, uint>();
        for (int i = 2; i < 14; i += 4)
        {
            var target = Field(il[i + 3]);
            if (!il[i].IsLdcI4() || il[i + 1].OpCode != OpCodes.Ldsfld || Field(il[i + 1]) != fields[0] ||
                il[i + 2].OpCode != OpCodes.Xor || il[i + 3].OpCode != OpCodes.Stsfld ||
                target == null || !fields.Skip(1).Contains(target) || !constants.TryAdd(target, unchecked((uint)il[i].GetLdcI4Value())))
                throw new InvalidDataException("Unsupported or duplicate Squirrel initializer. Supply all four constants manually.");
        }
        // The decryptor expects the literals before their XOR with Seed.
        return new SeedValues(unchecked((uint)il[0].GetLdcI4Value()), constants[fields[1]], constants[fields[2]], constants[fields[3]]);
    }

    private static FieldDef Field(Instruction instruction) => (instruction.Operand as IField)?.ResolveFieldDef();
}
