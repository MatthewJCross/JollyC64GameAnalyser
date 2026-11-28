using System.Text;
using System.Text.RegularExpressions;

namespace JollyC64GameAnalyser.Core.NativeConversion;

public sealed record NativeSymbol(int Address, int Length, int Reads, int Writes, string Name)
{
    public string Location => $"${Address:X4}";
    public string Kind => Length == 1 ? "Byte" : "Indexed window (extent unknown)";
    public string Access => Writes == 0 ? "Read only in discovered code" : "Mutable";
}

public static class NativeSymbols
{
    public static IReadOnlyList<NativeSymbol> Discover(IEnumerable<RoutineCandidate> candidates)
    {
        var accesses = new Dictionary<(int Address, int Length), (int Reads, int Writes)>();
        void Add(Operand? operand, bool read, bool write)
        {
            if (operand == null || operand.Kind is not (OperandKind.Memory or OperandKind.IndexedMemory)) return;
            int length = operand.Kind == OperandKind.Memory ? 1 : 256;
            if (operand.Value < 2 || operand.Value + length > 0x10000 || (operand.Value < 0xE000 && operand.Value + length > 0xD000) || (operand.Value < 0x0200 && (operand.Value + length > 0x0100))) return;
            var key = (operand.Value, length);
            var counts = accesses.GetValueOrDefault(key);
            accesses[key] = (counts.Reads + (read ? 1 : 0), counts.Writes + (write ? 1 : 0));
        }
        foreach (var i in candidates.SelectMany(c => c.Instructions).Distinct())
        {
            Add(i.Source, true, false);
            Add(i.Destination, i.Operation != Operation.Assign, i.Operation is not (Operation.Compare or Operation.BitTest));
        }
        return accesses.OrderBy(p => p.Key.Address).ThenBy(p => p.Key.Length).Select(p => new NativeSymbol(p.Key.Address, p.Key.Length, p.Value.Reads, p.Value.Writes, $"{(p.Key.Length == 1 ? "Byte" : "Table")}_{p.Key.Address:X4}")).ToArray();
    }

    public static string Apply(string source, IReadOnlyList<NativeSymbol> symbols)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in symbols)
            if (!Regex.IsMatch(s.Name, @"^[A-Za-z_][A-Za-z0-9_]*$") || !names.Add(s.Name)) throw new InvalidOperationException("Symbol names must be unique ASCII identifiers.");
        var used = new List<NativeSymbol>();
        foreach (var s in symbols)
        {
            string pattern = s.Length == 1 ? $@"ram\[0x{s.Address:X4}\]" : $@"ram\[0x{s.Address:X4} \+ ([xy])\]";
            if (!Regex.IsMatch(source, pattern)) continue;
            used.Add(s);
            source = Regex.Replace(source, pattern, m => s.Length == 1 ? $"ram[NativeAddress.@{s.Name}]" : $"ram[NativeAddress.@{s.Name} + {m.Groups[1].Value}]");
        }
        if (used.Count == 0) return source;
        var output = new StringBuilder(source);
        output.AppendLine().AppendLine("internal static class NativeAddress").AppendLine("{");
        foreach (var s in used) output.AppendLine($"    public const int @{s.Name} = 0x{s.Address:X4};");
        return output.AppendLine("}").ToString();
    }
}
