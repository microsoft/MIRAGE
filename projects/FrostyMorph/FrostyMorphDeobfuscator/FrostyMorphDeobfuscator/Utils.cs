using System.Buffers.Binary;
using System.Text;
using dnlib.DotNet;
using dnlib.DotNet.Emit;
using dnlib.DotNet.Writer;

namespace FrostyMorphDeobfuscator;

internal static class Utils
{
    public static bool HasEntryInside(CilBody body, int start, int end)
    {
        // Reject branches and exception boundaries inside the IL being replaced.
        var interior = body.Instructions.Skip(start + 1).Take(end - start).ToHashSet();
        return body.Instructions.Any(ins => ins.Operand is Instruction target && interior.Contains(target) ||
            ins.Operand is Instruction[] targets && targets.Any(interior.Contains)) ||
            body.ExceptionHandlers.Any(handler => new[] { handler.TryStart, handler.TryEnd, handler.HandlerStart,
                handler.HandlerEnd, handler.FilterStart }.Any(target => target != null && interior.Contains(target)));
    }

    public static int Next(IList<Instruction> il, int position, int end)
    {
        while (position < end && il[position].OpCode == OpCodes.Nop) position++;
        return position;
    }

    public static int Previous(IList<Instruction> il, int position)
    {
        while (--position >= 0 && il[position].OpCode == OpCodes.Nop) { }
        return position;
    }

    public static void WriteOutput(ModuleDefMD module, ModuleWriterOptions writer, string output)
    {
        // Finish serialization before exposing the output file.
        string temporary = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite))
                module.Write(stream, writer);
            File.Move(temporary, output); // Refuses to replace an existing output.
        }
        finally { File.Delete(temporary); }
    }

    public static bool ValidSignature(IMethod method, DecryptionKind kind)
    {
        // A name match alone is not enough to safely replace a call.
        var signature = method.MethodSig;
        if (kind == DecryptionKind.Array)
            return signature != null && !signature.HasThis && signature.RetType.FullName == "System.Void" &&
                signature.Params.Count == 3 && signature.Params[0].FullName == "System.Array" &&
                signature.Params[1].FullName == "System.Int32[]" && signature.Params[2].FullName == "System.Int32";
        string result = kind switch
        {
            DecryptionKind.String => "System.String", DecryptionKind.Float => "System.Single",
            DecryptionKind.Int32 => "System.Int32", DecryptionKind.Int64 => "System.Int64",
            _ => "System.Double"
        };
        return signature != null && !signature.HasThis && signature.RetType.FullName == result &&
            signature.Params.Count == (kind == DecryptionKind.String ? 2 : 1) &&
            signature.Params[0].FullName == "System.Int32[]" &&
            (kind != DecryptionKind.String || signature.Params[1].FullName == "System.Int32");
    }

    // Use the matching IL constant, including the correct floating-point width.
    public static Instruction Constant(DecryptionKind kind, byte[] bytes) => kind switch
    {
        DecryptionKind.String => Instruction.Create(OpCodes.Ldstr, Encoding.UTF8.GetString(bytes)),
        DecryptionKind.Int32 => Instruction.Create(OpCodes.Ldc_I4, BinaryPrimitives.ReadInt32LittleEndian(bytes)),
        DecryptionKind.Int64 => Instruction.Create(OpCodes.Ldc_I8, BinaryPrimitives.ReadInt64LittleEndian(bytes)),
        DecryptionKind.Float => Instruction.Create(OpCodes.Ldc_R4, BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes))),
        _ => Instruction.Create(OpCodes.Ldc_R8, BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(bytes)))
    };
}
