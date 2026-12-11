using System.Text.Json;
using System.Text.Json.Serialization;

namespace Axiom.Bytecode;

// Explicit metadata for the artifact and the possible boxed scalar values.
// Preserve the existing AXBC JSON shape without reflection-based discovery.
[JsonSourceGenerationOptions(WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(BytecodeModuleArtifact))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(double))]
[JsonSerializable(typeof(decimal))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(JsonElement))]
internal partial class BytecodeJsonContext : JsonSerializerContext;
