using System.IO;
using System.Text;
using System.Text.Json;

namespace JollyC64GameAnalyser.Core.Export;

internal static class RecordCode
{
    public static void Write(string root, string project, ExportProfile profile)
    {
        var code = new StringBuilder("using System.Text.Json.Serialization;\nnamespace " + project + ";\n");
        int index = 0;
        foreach (var record in profile.Records ?? [])
        {
            code.AppendLine($"public sealed class Record{index++}\n{{");
            code.AppendLine("    public int Address { get; set; }");
            int fieldIndex = 0;
            foreach (var field in record.Fields)
            {
                string type = field.Type.ToLowerInvariant() switch { "u8" => "byte", "s8" => "sbyte", "u16le" or "u16be" => "int", _ => "string" };
                code.AppendLine("    [JsonPropertyName(" + JsonSerializer.Serialize(field.Name) + ")]");
                code.AppendLine($"    public {type} Field{fieldIndex++} {{ get; set; }}" + (type == "string" ? " = string.Empty;" : ""));
            }
            code.AppendLine("}");
        }
        File.WriteAllText(Path.Combine(root, "Game", "ExtractedRecords.cs"), code.ToString());
    }
}
