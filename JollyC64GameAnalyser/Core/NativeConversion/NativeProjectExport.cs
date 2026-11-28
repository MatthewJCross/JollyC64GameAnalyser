using System.IO;
using System.IO.Compression;
using System.Text;

namespace JollyC64GameAnalyser.Core.NativeConversion;

public static class NativeProjectExport
{
    public static void Save(string path, ConversionResult result, IReadOnlyList<NativeSymbol> symbols, IReadOnlyList<NativeRoutineRow> rows, NativeAssetSnapshot? assets = null, string projectName = "Jolly2DGame", byte[]? snapshot = null, IReadOnlyList<RoutineCandidate>? candidates = null, JollyC64GameAnalyser.Core.Tracing.RuntimeTrace? trace = null)
    {
        if (!NativeProjectName.IsValid(projectName)) throw new ArgumentException("Invalid project name.");
        if (!rows.Any(r => r.Status == "Linked candidate"))
            throw new InvalidOperationException("No linked native routines to export.");
        var source = NativeSymbols.Apply(result.CSharp, symbols);
        var report = result.Diagnostics + Environment.NewLine + string.Join(Environment.NewLine,
            rows.Select(r => $"{r.Address}: {r.Status}; {r.Validation}; Calls: {r.Calls}"));
        // Build the archive before replacing the destination.
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            void Add(string name, string content)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(content);
            }
            if (assets != null) NativeAssets.Write(archive, assets);
            // Export only RAM locations referenced by reconstructed routines, not the original executable.
            var initial = new Dictionary<int, byte>();
            var codeBytes = candidates?.SelectMany(c => c.Instructions).SelectMany(i => Enumerable.Range(i.Address, i.Size)).ToHashSet();
            if (snapshot is { Length: 65536 } && codeBytes != null)
            {
                var linked = rows.Where(r => r.Status == "Linked candidate").Select(r => Convert.ToInt32(r.Address.TrimStart('$'), 16)).ToHashSet();
                var instructions = candidates!.Where(c => linked.Contains(c.Entry)).SelectMany(c => c.Instructions);
                void Copy(int start, int length)
                {
                    for (int address = start; address < start + length && address < 65536; address++)
                        if (address >= 2 && address is not (>= 0x100 and <= 0x1FF or >= 0xD000 and < 0xE000) && !codeBytes.Contains(address))
                            initial[address] = snapshot[address];
                }
                foreach (var instruction in instructions)
                    foreach (var operand in new[] { instruction.Source, instruction.Destination })
                    {
                        if (operand == null) continue;
                        switch (operand.Kind)
                        {
                            case OperandKind.Memory: Copy(operand.Value, 1); break;
                            case OperandKind.IndexedMemory: Copy(operand.Value, 256); break;
                            case OperandKind.ZeroPageIndexed: Copy(2, 254); break;
                            case OperandKind.IndexedIndirect:
                            case OperandKind.IndirectIndexed:
                                Copy(2, 254);
                                // Seed observed pointer targets, not arbitrary future pointer values.
                                int count = operand.Kind == OperandKind.IndexedIndirect ? 256 : 1;
                                for (int index = 0; index < count; index++)
                                {
                                    int zp = (operand.Value + index) & 255;
                                    int hi = (zp + 1) & 255;
                                    if (zp < 2 || hi < 2) continue;
                                    int target = snapshot[zp] | snapshot[hi] << 8;
                                    int length = operand.Kind == OperandKind.IndirectIndexed ? 256 : 1;
                                    for (int offset = 0; offset < length; offset++)
                                    {
                                        int address = (target + offset) & 65535;
                                        if (address is >= 2 and < 256 or >= 512 and < 0xA000 or >= 0xC000 and < 0xD000) Copy(address, 1);
                                    }
                                }
                                break;
                        }
                    }
            }
            if (snapshot is { Length: 65536 } && codeBytes != null && trace != null)
            {
                foreach (var reference in trace.BankReferences.Keys.Where(k => k.Bank == "RAM" && k.Kind == "Read"))
                {
                    int address = reference.Address;
                    if (address is >= 2 and < 256 or >= 512 and < 0xA000 or >= 0xC000 and < 0xD000)
                        if (!codeBytes.Contains(address) && !trace.Code[address]) initial[address] = snapshot[address];
                }
                Add("Reports/InterruptBoundarySummary.json", System.Text.Json.JsonSerializer.Serialize(trace.NativeBoundaries.Select(b => new { b.Entry, b.Hardware, RamSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(b.Ram)) })));
                Add("Reports/InterruptRuns.json", System.Text.Json.JsonSerializer.Serialize(trace.NativeInterruptRuns.Select(r => new { Before = r.Before.Entry, After = r.After.Entry, Changed = Enumerable.Range(0, 65536).Where(a => r.Before.Ram[a] != r.After.Ram[a]).Select(a => new { Address = a, Before = r.Before.Ram[a], After = r.After.Ram[a] }) })));
                Add("Reports/InterruptEntries.json", System.Text.Json.JsonSerializer.Serialize(trace.NativeInterruptSamples));
                Add("Reports/GameplayCalls.json", System.Text.Json.JsonSerializer.Serialize(trace.NativeCallSamples));
            }
            Add("Reports/Coverage.json", System.Text.Json.JsonSerializer.Serialize(new { Discovered = rows.Count(r => r.Address.StartsWith('$')), Linked = rows.Count(r => r.Status == "Linked candidate"), Unresolved = rows.Count(r => r.Address.StartsWith('$') && r.Status != "Linked candidate") }));
            Add("Assets/InitialData.json", System.Text.Json.JsonSerializer.Serialize(initial));
            bool live = false;
            if (trace != null && candidates != null && trace.NativeFrameIntervals.Count > 0)
            {
                var linkedEntries = rows.Where(r => r.Status == "Linked candidate").Select(r => Convert.ToInt32(r.Address.TrimStart('$'), 16)).ToHashSet();
                var validation = NativeFrameValidation.Describe(result.CSharp, trace, candidates, linkedEntries, (boundary, count) =>
                {
                    live = count >= 500 && source.Contains(" RunContinuous(", StringComparison.Ordinal);
                    Add("Assets/ValidatedInitialState.json", System.Text.Json.JsonSerializer.Serialize(new
                    {
                        boundary.Entry, boundary.Hardware, IntervalsPassed = count,
                        RamSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(boundary.Ram)),
                        PalCyclesPerFrame = 19656, StandaloneActivation = live
                    }));
                    // Full physical RAM is needed for exact stack and data restoration. It may contain original code bytes.
                    using var state = archive.CreateEntry("Assets/ValidatedInitialRam.bin").Open();
                    state.Write(boundary.Ram);
                });
                Add("Reports/ContinuousValidation.txt", validation);
            }
            NativeExecutionHost.Write(Add, projectName, source, rows, live);
            bool timing = source.Contains("public interface INativeTiming", StringComparison.Ordinal);
            void AddHost(string name, string content) => Add(projectName + "/" + name["NativeHost/".Length..], content.Replace("namespace NativeHost;", "namespace " + projectName + ";").Replace("NativeHost.App", projectName + ".App").Replace("NativeHost.MainWindow", projectName + ".MainWindow").Replace("global::INative", "global::" + projectName + ".INative").Replace("Native graphics preview", projectName));
            NativeGraphicsHost.Write(archive, AddHost, source.Contains("public interface INativeGraphics", StringComparison.Ordinal), source.Contains("public interface INativeAudio", StringComparison.Ordinal), projectName);
            NativeAudioHost.Write(AddHost, source.Contains("public interface INativeAudio", StringComparison.Ordinal));
            NativeInputHost.Write(AddHost, timing);
            Add("Reports/Assets.txt", assets == null ? "No hardware snapshot available." : "Single VIC snapshot exported. See Assets/Manifest.json.");
            Add(projectName + "/Game/NativeRoutines.cs", "namespace " + projectName + ";\n" + source);
            Add(projectName + ".slnx", $"<Solution><Project Path=\"{projectName}/{projectName}.csproj\" /></Solution>");
            Add("Reports/Conversion.txt", (live ? "EXPERIMENTAL NATIVE GAMEPLAY — captured execution validated; live gameplay unverified.\n" : "INCOMPLETE NATIVE WORKSPACE — not a playable conversion.\n") + report);
            Add("README.md", ("""
                # Native reconstruction workspace

                Open the named .slnx in Visual Studio on Windows with .NET 10.
                Game/NativeRoutines.cs contains reconstructed methods and any required hardware interfaces. The host previews the exported graphics using Jolly2DEngine.
                The host also exposes a three-voice approximate SID synthesizer when an audio contract is present. No CPU emulator or ROM is included. Optional validation RAM snapshots may contain original code bytes; they are not executed by the preview host. Explicitly configured native routines can run on the game update thread.
                Input: choose keyboard or joystick port using the toolbar. Arrow keys and Space drive the selected joystick. Input is available to reconstructed routines.
                Review Reports/Conversion.txt. Even full discovered coverage is not whole-program coverage.
                When 500 continuous intervals pass, the experimental live continuation host is enabled automatically. Otherwise the preview stays disabled. Edit Assets/ExecutionPlan.json only after verifying routine entry, register contracts and initial data. InitialData.json contains sampled direct and indexed data and zero-page pointer bytes, not a complete startup state. Observed indirect target data is seeded; future pointer targets may be missing. Optional PAL line-based timer callbacks require explicitly verified linked routines; CPU interrupt semantics are not reconstructed.
                Assets contains graphics from one VIC snapshot when available. When execution is enabled, the renderer refreshes screen, glyph, bitmap and existing sprite data from native RAM. Fixed snapshot bank, colour RAM and sprite pointers remain limitations. FrameCallbacks can explicitly schedule linked ordinary subroutines after each frame; these are not CPU interrupt handlers. The renderer is not a complete VIC implementation. Review asset rights before redistribution.
                """).Replace("# Native reconstruction workspace", "# " + projectName));
        }
        File.WriteAllBytes(path, buffer.ToArray());
    }
}
