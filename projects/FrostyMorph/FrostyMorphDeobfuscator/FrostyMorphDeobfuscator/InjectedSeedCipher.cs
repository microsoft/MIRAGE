using System.Buffers.Binary;
using dnlib.DotNet;

namespace FrostyMorphDeobfuscator;

public sealed class InjectedSeedCipher
{
    private readonly DeobfuscatorConfig config;
    private readonly uint key;

    public InjectedSeedCipher(DeobfuscatorConfig config, ModuleDefMD module)
    {
        config.ResolveConstants(module);
        this.config = config;
        // Read the GUID in metadata byte order.
        var reader = module.Metadata.GuidStream.CreateReader();
        uint index = config.GuidIndex;
        if (index == 0 && module.Metadata.TablesStream.TryReadModuleRow(1, out var row)) index = row.Mvid;
        if (index == 0) throw new InvalidDataException("Module metadata does not reference an MVID GUID.");
        ulong offset = ((ulong)index - 1) * 16;
        if (offset + 16 > reader.Length) throw new InvalidDataException("Selected GUID is absent from the #GUID stream.");
        reader.Position = (uint)offset;
        var bytes = reader.ReadBytes(16);
        // Fold the GUID's four words into the cipher key.
        for (int i = 0; i < 16; i += 4)
            key ^= BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i, 4));
    }

    public byte[] Decrypt(int[] words, int length)
    {
        if (words.Length < 1 || length < 0 || (long)length > ((long)words.Length - 1) * 4)
            throw new InvalidDataException("Encrypted array does not contain the requested number of bytes.");
        // The first array word supplies the per-value seed.
        uint seed = (uint)words[0] ^ config.Seed ^ key;
        var result = new byte[length];
        Span<byte> word = stackalloc byte[4];
        // Decrypt payload words, trimming the last one to the requested length.
        for (int i = 1, offset = 0; offset < length; i++, offset += 4)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(word, (uint)words[i] ^ Squirrel3(seed, i));
            word[..Math.Min(4, length - offset)].CopyTo(result.AsSpan(offset));
        }
        return result;
    }

    private uint Squirrel3(uint seed, int position)
    {
        // Squirrel3 arithmetic wraps at 32 bits.
        unchecked
        {
            uint value = (uint)position * (config.Squ1 ^ config.Seed);
            value += seed;
            value ^= value >> 8;
            value += config.Squ2 ^ config.Seed;
            value ^= value << 8;
            value *= config.Squ3 ^ config.Seed;
            return value ^ (value >> 8);
        }
    }
}
