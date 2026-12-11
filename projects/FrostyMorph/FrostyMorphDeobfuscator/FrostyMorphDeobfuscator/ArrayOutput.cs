using System.Buffers.Binary;
using dnlib.DotNet;
using dnlib.DotNet.Emit;

namespace FrostyMorphDeobfuscator;

internal static class ArrayOutput
{
    public static List<Instruction> Create(ModuleDefMD module, MethodDef method, int start, byte[] bytes)
    {
        var body = method.Body;
        var element = DestinationType(method, start) is SZArraySig array ? array.Next : null;
        var definition = element?.ToTypeDefOrRef()?.ResolveTypeDef();
        bool isEnum = definition?.IsEnum == true;
        // Enum storage width comes from its underlying integer type.
        var underlying = isEnum ? definition.GetEnumUnderlyingType() : element;
        int size = underlying?.ElementType switch
        {
            ElementType.Boolean or ElementType.I1 or ElementType.U1 => 1,
            ElementType.Char or ElementType.I2 or ElementType.U2 => 2,
            ElementType.I4 or ElementType.U4 or ElementType.R4 => 4,
            ElementType.I8 or ElementType.U8 or ElementType.R8 => 8,
            _ => 0
        };
        if (size == 0) throw new NotSupportedException("Destination must be a known one-dimensional primitive or enum array.");

        var arrayType = module.CorLibTypes.GetTypeRef("System", "Array");
        var destination = new Local(arrayType.ToTypeSig());
        var result = new List<Instruction> { Instruction.Create(OpCodes.Stloc, destination) };
        if (isEnum)
        {
            // Enum elements beyond the plaintext must also be reset to zero.
            var length = new MemberRefUser(module, "get_Length", MethodSig.CreateInstance(module.CorLibTypes.Int32), arrayType);
            var clear = new MemberRefUser(module, "Clear", MethodSig.CreateStatic(module.CorLibTypes.Void,
                arrayType.ToTypeSig(), module.CorLibTypes.Int32, module.CorLibTypes.Int32), arrayType);
            var valid = Instruction.Create(OpCodes.Nop);
            var error = new MemberRefUser(module, ".ctor", MethodSig.CreateInstance(module.CorLibTypes.Void),
                module.CorLibTypes.GetTypeRef("System", "ArgumentException"));
            // Check capacity before changing the destination, as BlockCopy does.
            result.AddRange(new[] { Instruction.Create(OpCodes.Ldloc, destination), Instruction.Create(OpCodes.Callvirt, length),
                Instruction.CreateLdcI4((int)(((long)bytes.Length + size - 1) / size)), Instruction.Create(OpCodes.Bge, valid),
                Instruction.Create(OpCodes.Newobj, error), Instruction.Create(OpCodes.Throw), valid });
            result.AddRange(new[] { Instruction.Create(OpCodes.Ldloc, destination), Instruction.CreateLdcI4(0),
                Instruction.Create(OpCodes.Ldloc, destination), Instruction.Create(OpCodes.Callvirt, length),
                Instruction.Create(OpCodes.Call, clear), Instruction.Create(OpCodes.Ldloc, destination),
                Instruction.Create(OpCodes.Castclass, new SZArraySig(element).ToTypeDefOrRef()) });
            for (int offset = 0; offset < bytes.Length; offset += size)
            {
                var value = new byte[8];
                bytes.AsSpan(offset, Math.Min(size, bytes.Length - offset)).CopyTo(value);
                result.Add(Instruction.Create(OpCodes.Dup));
                result.Add(Instruction.CreateLdcI4(offset / size));
                result.Add(size == 8 ? Instruction.Create(OpCodes.Ldc_I8, BinaryPrimitives.ReadInt64LittleEndian(value))
                    : Instruction.CreateLdcI4(BinaryPrimitives.ReadInt32LittleEndian(value)));
                result.Add(Instruction.Create(OpCodes.Stelem, element.ToTypeDefOrRef()));
            }
            result.Add(Instruction.Create(OpCodes.Pop));
        }
        else
        {
            // Copy raw bytes to preserve partial elements and the untouched tail.
            result.Add(Instruction.CreateLdcI4(bytes.Length));
            result.Add(Instruction.Create(OpCodes.Newarr, module.CorLibTypes.Byte.TypeDefOrRef));
            for (int i = 0; i < bytes.Length; i++)
            {
                if (bytes[i] == 0) continue;
                result.Add(Instruction.Create(OpCodes.Dup));
                result.Add(Instruction.CreateLdcI4(i));
                result.Add(Instruction.CreateLdcI4(bytes[i]));
                result.Add(Instruction.Create(OpCodes.Stelem_I1));
            }
            var copy = new MemberRefUser(module, "BlockCopy", MethodSig.CreateStatic(module.CorLibTypes.Void,
                arrayType.ToTypeSig(), module.CorLibTypes.Int32, arrayType.ToTypeSig(),
                module.CorLibTypes.Int32, module.CorLibTypes.Int32), module.CorLibTypes.GetTypeRef("System", "Buffer"));
            result.AddRange(new[] { Instruction.CreateLdcI4(0), Instruction.Create(OpCodes.Ldloc, destination),
                Instruction.CreateLdcI4(0), Instruction.CreateLdcI4(bytes.Length), Instruction.Create(OpCodes.Call, copy) });
        }
        body.Variables.Add(destination);
        return result;
    }

    private static TypeSig DestinationType(MethodDef method, int start)
    {
        var body = method.Body;
        var il = body.Instructions;
        int position = start;
        // Read the destination type from its load or allocation.
        while (--position >= 0)
        {
            var instruction = il[position];
            if (instruction.OpCode == OpCodes.Nop || instruction.OpCode == OpCodes.Dup) continue;
            if (instruction.OpCode == OpCodes.Newarr && instruction.Operand is ITypeDefOrRef type)
                return new SZArraySig(type.ToTypeSig());
            if (instruction.IsLdloc()) return instruction.GetLocal(body.Variables)?.Type;
            if (instruction.IsLdarg()) return instruction.GetParameter(method.Parameters)?.Type;
            if ((instruction.OpCode == OpCodes.Ldfld || instruction.OpCode == OpCodes.Ldsfld) &&
                instruction.Operand is IField field) return field.FieldSig?.Type;
            if (instruction.OpCode == OpCodes.Castclass && instruction.Operand is ITypeDefOrRef cast) return cast.ToTypeSig();
            if ((instruction.OpCode == OpCodes.Call || instruction.OpCode == OpCodes.Callvirt) &&
                instruction.Operand is IMethod called) return called.MethodSig?.RetType;
            break;
        }
        return null;
    }
}
