using System.IO;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using JollyC64GameAnalyser.Core.CPU;
using JollyC64GameAnalyser.Core.Bus;

namespace JollyC64GameAnalyser.Core.NativeConversion;

public static class NativeValidation
{
    private sealed class FlatBus(byte[] data) : IBus
    {
        public byte Read(ushort address) => data[address];
        public void Write(ushort address, byte value) => data[address] = value;
    }

    public static string Validate(string source, byte[] snapshot, int entry, IReadOnlySet<int> allowed, int cases = 32)
    {
        if (snapshot.Length != 65536 || entry < 0 || entry > 65535) return "Not tested: invalid snapshot or entry.";
        // Only straight-line leaf methods: no unbounded native execution on the UI thread.
        var tree = CSharpSyntaxTree.ParseText(source);
        var root = tree.GetRoot();
        if (root.DescendantNodes().Any(n => n is Microsoft.CodeAnalysis.CSharp.Syntax.WhileStatementSyntax or Microsoft.CodeAnalysis.CSharp.Syntax.DoStatementSyntax or Microsoft.CodeAnalysis.CSharp.Syntax.ForStatementSyntax or Microsoft.CodeAnalysis.CSharp.Syntax.GotoStatementSyntax)) return "Not tested: loop or goto present.";
        if (source.Contains("INativeGraphics") || source.Contains("INativeAudio") || source.Contains("INativeTiming")) return "Not tested: hardware dependencies.";
        var paths = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))?.Split(Path.PathSeparator) ?? [];
        var compilation = CSharpCompilation.Create("NativeValidation_" + Guid.NewGuid().ToString("N"), [tree], paths.Select(p => MetadataReference.CreateFromFile(p)), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        if (!emit.Success) return "Compilation failed: " + string.Join(Environment.NewLine, emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        var context = new System.Runtime.Loader.AssemblyLoadContext(null, isCollectible: true);
        try
        {
            stream.Position = 0;
            var method = context.LoadFromStream(stream).GetType("NativeRoutines")?.GetMethod($"Routine_{entry:X4}");
            if (method == null || method.GetParameters().Length != 9) return "Not tested: unsupported method contract.";
            var random = new Random(6502);
            for (int test = 0; test < cases; test++)
            {
                var original = (byte[])snapshot.Clone();
                var native = (byte[])snapshot.Clone();
                var cpu = new Cpu6502(new FlatBus(original));
                cpu.PC = (ushort)entry; cpu.SP = 0xFD;
                byte[] edges = [0, 1, 0x7F, 0x80, 0xFE, 0xFF];
                cpu.A = test < edges.Length ? edges[test] : (byte)random.Next(256);
                cpu.X = test < edges.Length ? edges[(test + 2) % edges.Length] : (byte)random.Next(256);
                cpu.Y = test < edges.Length ? edges[(test + 4) % edges.Length] : (byte)random.Next(256);
                cpu.P = (byte)(0x24 | (random.Next(256) & 0xCB));
                bool F(int bit) => (cpu.P & bit) != 0;
                object[] args = [native, cpu.A, cpu.X, cpu.Y, F(1), F(2), F(128), F(64), F(8)];
                int steps = 0;
                while (allowed.Contains(cpu.PC) && original[cpu.PC] != 0x60 && steps++ < 512 && !cpu.IsHalted) cpu.ExecuteInstruction();
                if (!allowed.Contains(cpu.PC) || original[cpu.PC] != 0x60 || cpu.SP != 0xFD || cpu.IsHalted) return $"Not tested: original did not reach a leaf RTS (case {test}).";
                var result = method.Invoke(null, args);
                if (result is not ValueTuple<byte, byte, byte, bool, bool, bool, bool, ValueTuple<bool>> r) return "Not tested: unexpected return contract.";
                if (r.Item1 != cpu.A || r.Item2 != cpu.X || r.Item3 != cpu.Y || r.Item4 != F(1) || r.Item5 != F(2) || r.Item6 != F(128) || r.Item7 != F(64) || r.Rest.Item1 != F(8)) return $"Mismatch: register or flag state, case {test}, seed 6502.";
                for (int i = 0; i < 65536; i++) if (original[i] != native[i]) return $"Mismatch: RAM ${i:X4}, case {test}, seed 6502.";
            }
            return $"Passed {cases} sampled flat-RAM cases (seed 6502); not proof of equivalence.";
        }
        catch (Exception ex) { return "Validation error: " + ex.GetBaseException().Message; }
        finally { context.Unload(); }
    }
}
