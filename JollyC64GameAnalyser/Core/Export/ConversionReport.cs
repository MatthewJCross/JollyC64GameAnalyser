using System.IO;
using System.Text.Json;

namespace JollyC64GameAnalyser.Core.Export
{
    internal static class ConversionReport
    {
        public static void Write(string root, byte[] memory)
        {
            string data = Path.Combine(root, "Assets", "Data");
            using var translation = JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "translation.json")));
            var coverage = new byte[65536];
            var instructions = new List<object>();
            long attempts = 0;
            long translatedAttempts = 0;
            int translated = 0;
            foreach (var row in translation.RootElement.EnumerateArray())
            {
                int address = row.GetProperty("Address").GetInt32();
                byte[] bytes = Convert.FromHexString(row.GetProperty("Bytes").GetString()!);
                bool supported = row.GetProperty("Translated").GetBoolean();
                long executions = row.GetProperty("Executions").GetInt64();
                bool matches = true;
                for (int i = 0; i < bytes.Length; i++)
                {
                    int location = (address + i) & 65535;
                    coverage[location] |= (byte)(supported ? 1 : 2);
                    if (memory[location] != bytes[i])
                        matches = false;
                }
                attempts += executions;
                if (supported)
                {
                    translated++;
                    translatedAttempts += executions;
                }
                if (!supported || !matches)
                    instructions.Add(new { Address = address, Executions = executions, Translated = supported, SeedMatches = matches, Reason = row.GetProperty("Reason").GetString() });
            }
            var ranges = new List<object>();
            for (int start = 0; start < coverage.Length;)
            {
                int end = start + 1;
                while (end < coverage.Length && coverage[end] == coverage[start])
                    end++;
                string kind = coverage[start] switch
                {
                    1 => "Translated candidate",
                    2 => "Fallback candidate",
                    3 => "Overlapping evidence",
                    _ => "Unclassified"
                };
                ranges.Add(new { Start = start, Length = end - start, Kind = kind });
                start = end;
            }
            var result = new { Note = "Observed instruction evidence only; unclassified bytes are not proven data. Seed mismatch does not prove self-modification. Counts are attempts, not successful native execution.", Instructions = translation.RootElement.GetArrayLength(), Translated = translated, Attempts = attempts, TranslatedAttempts = translatedAttempts, Review = instructions, Ranges = ranges };
            File.WriteAllText(Path.Combine(data, "conversion-review.json"), JsonSerializer.Serialize(result, ProjectExporter.JsonOptions));
        }
    }
}
