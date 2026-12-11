# FrostyMorphDeobfuscator

A .NET constant and array deobfuscator for `FrostyMorph`.
It attempts to extract cipher constants from constructors, reads the decryption key from the 
binary's `#GUID` stream and replaces the encrypted data types with the corresponding
decrypted values.

The deobfuscator uses dnlib under hood. This is a deobfuscator tool. Use with caution and always execute inside a sandbox. Never execute on your production system.

## Requirements

- .NET 10 SDK to build; .NET 10 runtime to run a published distribution.
- NuGet access for restoring dnlib 4.5.0.
- Visual Studio users need a version that supports .NET 10.

## Build

From the repository root:

```powershell
dotnet build .\FrostyMorphDeobfuscator.sln -c Release
```

## Run

On Windows, run the generated EXE directly:

```powershell
.\FrostyMorphDeobfuscator\bin\Release\net10.0\FrostyMorphDeobfuscator.exe --binary "input.exe" --config ".\frostymorph.example.conf" --output "input.patched.exe"
```

The standard build requires the .NET 10 runtime. Keep the EXE alongside its
DLL, runtime configuration, and other generated dependencies.

All three arguments are required:

- `--binary`: input managed PE file; an executable extension is not required.
- `--config`: cipher configuration described below.
- `--output`: a new output file in an existing directory.
- `--help`: display command-line help.


## Configuration

In the current state, the deobfuscator still requires a .conf file as input.
The config file includes the following information:

### Target Decryption Functions

The included `frostymorph.example.conf` contains method names for sample
`45bb8d1ab2c13bf4354294e13d3c9be15de625d807301905b98462f43f93e893`:

```ini
decryptStringName=DecryptStringSimple
decryptFloatName=DecryptFloatSimple
decryptIntName=DecryptIntSimple
decryptInt64Name=DecryptLongSimple
decryptDoubleName=DecryptDoubleSimple
decryptArrayName=DecryptArraySimple
guidIndex=0
```

To distinguish methods with the same short name, use a full dnlib method name:

```ini
decryptIntName=System.Int32 K1.Morpher.InjectedSeedCipher::DecryptIntSimple(System.Int32[])
```

### Seeds

A `SeedExtractor` attempts to auto extract the corresponding values from the IL code.
If the `SeedExtractor` fails, users can alternatively also provide the constants manually:

```ini
seed=2702175842
squ_ui1=338072623
squ_ui2=3387749318
squ_ui3=3126405771
```

### GUID selection

FrostyMorph uses a decryption key hidden as a #GUID stream.
Setting `guidIndex=0` orders the program to attempt to extract the decryption key from the metadata.
Alternatively, the value can also be set manually.

## License

Project code is licensed under MIT; see [LICENSE](LICENSE). dnlib is a separate
MIT-licensed dependency; see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
