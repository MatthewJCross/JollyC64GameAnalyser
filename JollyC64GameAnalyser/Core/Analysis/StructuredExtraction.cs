namespace JollyC64GameAnalyser.Core.Analysis
{
    public sealed record FieldDefinition(string Name, int Offset, string Type, int Length = 1, int ElementStride = 0);
    public sealed record ExtractionTemplate(int Start, int Count, int Stride, FieldDefinition[] Fields);
    public static class StructuredExtraction
    {
        public static List<Dictionary<string, object>> Extract(byte[] memory, ExtractionTemplate t)
        {
            if (t.Start < 0 || t.Count < 1 || t.Stride < 1 || (long)t.Start + (long)t.Count * t.Stride > memory.Length || t.Fields.Length == 0)
                throw new ArgumentException("Invalid record range.");

            var names = new HashSet<string>
            {
                "Address"
            };

            foreach (var f in t.Fields)
            {
                int n = Size(f);
                if (f.Offset < 0 || n < 1 || (long)(long)f.Offset + n > t.Stride && f.ElementStride == 0 || f.ElementStride < 0 || (long)t.Start + f.Offset + (long)(t.Count - 1) * (f.ElementStride == 0 ? t.Stride : f.ElementStride) + n > memory.Length || string.IsNullOrWhiteSpace(f.Name) || !names.Add(f.Name))
                    throw new ArgumentException("Invalid or duplicate field: " + f.Name);
            }

            var rows = new List<Dictionary<string, object>>();
            for (int i = 0; i < t.Count; i++)
            {
                int a = t.Start + i * t.Stride;
                var row = new Dictionary<string, object>
                {

                    {
                        "Address",
                        a
                    }
                };

                foreach (var f in t.Fields)
                {
                    int p = checked(t.Start + i * (f.ElementStride == 0 ? t.Stride : f.ElementStride) + f.Offset);
                    row[f.Name] = f.Type.ToLowerInvariant() switch 
                    {
                        "u8" => memory[p], 
                        "s8" => (sbyte)memory[p],
                        "u16le" => memory[p] | memory[p + 1] << 8, 
                        "u16be" => memory[p] << 8 | memory[p + 1],
                        "ascii" => System.Text.Encoding.ASCII.GetString(memory, p, f.Length),
                        "screen" => Decode(memory.AsSpan(p, f.Length), true),
                        "petscii" => Decode(memory.AsSpan(p, f.Length), false), 
                        "bytes" => Convert.ToHexString(memory.AsSpan(p, f.Length)),
                        _ => throw new ArgumentException("Unknown field type") };
                }

                rows.Add(row);
            }

            return rows;
        }

        static string Decode(ReadOnlySpan<byte> bytes, bool screen)
        {
            var text = new System.Text.StringBuilder();
            foreach (byte raw in bytes)
            {
                int b = screen ? raw & 127 : raw;
                if (screen && b < 32) 
                    b += 64;

                text.Append(b >= 32 && b <= 126 ? (char)b : '�');
            }
            return text.ToString();
        }

        static int Size(FieldDefinition f) => f.Type.ToLowerInvariant() switch
        { 
            "u8" or "s8" => 1,
            "u16le" or "u16be" => 2,
            "ascii" or "bytes" or "screen" or "petscii" => f.Length,
            _ => throw new ArgumentException("Unknown field type: " + f.Type)
        };
    }
}
