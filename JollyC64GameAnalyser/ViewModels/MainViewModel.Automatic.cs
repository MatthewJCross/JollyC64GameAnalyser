using JollyC64GameAnalyser.Core.Bus;
using System.IO;
using System.Text.Json;
using System.Windows.Input;
using JollyC64GameAnalyser.Commands;
using JollyC64GameAnalyser.Core.Analysis;
using JollyC64GameAnalyser.Core.Export;
using JollyC64GameAnalyser.Core.Tracing;
using JollyC64GameAnalyser.Core.Unpacking;
using JollyC64GameAnalyser.Services;

namespace JollyC64GameAnalyser.ViewModels
{
    public sealed partial class MainViewModel
    {
        private byte[]? automaticPrg;
        private string automaticName = "";
        public bool AutomaticTranslate { get; set; } = true;
        public bool AutomaticExplore { get; set; } = true;
        public string AutomaticEntry { get; set; } = "";
        public string AutomaticLimit { get; set; } = "1000000";
        public string AutomaticReport { get; private set; } = "Load a PRG to begin.";
        public ICommand AutomaticCommand { get; private set; } = null!;

        private void InitialiseAutomatic(DialogService dialogs)
        {
            AutomaticCommand = new RelayCommand(() => RunAutomatic(dialogs));
            RunGameCommand = new RelayCommand(() => RunGeneratedGame());
        }

        private async void RunAutomatic(DialogService dialogs)
        {
            if (IsRunning)
                return;

            string? temporaryAudio = null;
            try
            {
                var original = automaticPrg ?? throw new InvalidOperationException("Load a PRG first.");
                if (automaticD64 is not null && string.IsNullOrWhiteSpace(AutomaticEntry) && original.Length >= 8 && (original[0] != 1 || original[1] != 8))
                {
                    var relocated = (byte[])original.Clone();
                    relocated[0] = 1;
                    relocated[1] = 8;
                    if (relocated.Length - 2 <= 0xA000 - 0x0801 && C64Startup.TryGetBasicEnd(relocated, out _) && C64Startup.TryGetSimpleSys(relocated, out _))
                    {
                        original = relocated;
                    }
                }

                if (!int.TryParse(AutomaticLimit, out int limit) || limit < 1 || limit > 10000000)
                    throw new ArgumentException("Instruction limit must be an integer from 1 to 10000000.");

                bool explore = AutomaticExplore;
                bool translate = AutomaticTranslate;
                string name = ProjectName;
                if (!int.TryParse(ProjectScale, out int scale) || scale < 1)
                    throw new ArgumentException("Project scale must be a positive integer.");

                int loadAddress = original[0] | original[1] << 8;
                var initialMemory = new byte[65536];
                Array.Copy(original, 2, initialMemory, loadAddress, original.Length - 2);
                ushort entry = string.IsNullOrWhiteSpace(AutomaticEntry) ? (C64Startup.TryGetSimpleSys(original, out ushort literalEntry) ? literalEntry : ExecutableUnpacker.DetectEntry(initialMemory, loadAddress, original.Length - 2)) : Parse(AutomaticEntry);
                if (basicRom is null || kernalRom is null || charRom is null)
                {
                    if (!TryLoadLocalRoms(out string romError))
                        throw new InvalidOperationException("Automatic analysis requires C64 ROMs. " + romError);
                }

                HardwareMode = true;
                string engine = BundledEngine.Resolve();
                var missing = RuntimeProject.MissingTemplates();
                if (translate && missing.Length > 0)
                    throw new InvalidOperationException("Missing runtime templates: " + string.Join(", ", missing) + ". Rebuild the analyser or disable translation to export graphics only.");

                var folder = new Microsoft.Win32.OpenFolderDialog
                {
                    Title = "Choose parent directory for generated project"
                };

                if (folder.ShowDialog() != true)
                    return;

                string destination = folder.FolderName;
                var sourceDisk = automaticD64;
                LoadPrg(original, automaticName);
                automaticD64 = sourceDisk;
                StartCpu(entry);
                var activeCpu = cpu!;
                var activeBus = bus!;
                bool basicStartup = string.IsNullOrWhiteSpace(AutomaticEntry) && (C64Startup.TryGetBasicEnd(original, out _) || C64Startup.TryGetSimpleSys(original, out _) || C64Startup.HasSysExpressionLoader(original));
                if (basicStartup && loadAddress + original.Length - 2 > 0xA000)
                {
                    if (!C64Startup.TryGetSimpleSys(original, out ushort target) || target != entry)
                        throw new InvalidOperationException("BASIC program extends beyond BASIC RAM and has no simple SYS entry. Specify a machine-code entry explicitly.");
                }

                var seed = translate && HardwareMode && basicRom is not null && kernalRom is not null && charRom is not null ? new RuntimeSeed((byte[])Memory.Clone(), entry, basicRom, kernalRom, charRom, basicStartup ? original : null, sourceDisk) : null;
                if (sourceDisk is not null)
                    activeBus.Disk = new VirtualDisk(sourceDisk);

                if (basicStartup && activeBus.Hardware is not null)
                    Status = C64Startup.Launch(activeCpu, activeBus.Hardware, Memory, original, entry);

                var trace = new RuntimeTrace(Memory);
                runtime = trace;
                activeBus.Runtime = trace;
                var hardware = activeBus.Hardware;
                hardware?.StartCapture();
                using var cts = new CancellationTokenSource();
                cancellation = cts;
                IsRunning = true;
                Notify(nameof(IsRunning));
                AutomaticReport = $"Execution mode: {(hardware is null ? "Flat RAM (no VIC-II/SID/CIA)" : "C64 hardware")}\nExecuting from ${entry:X4} (limit {limit:N0})...";
                Notify(nameof(AutomaticReport));
                var result = await Task.Run(() => AutomaticExplorer.Run(activeCpu, activeBus, Memory, trace, limit, explore, cts.Token));
                var capture = hardware?.StopCapture();
                cts.Token.ThrowIfCancellationRequested();
                AutomaticReport += "\n" + result.Reason;
                if (activeCpu.IsHalted)
                {
                    AutomaticReport += $"\nHalt: ${activeCpu.lastPC:X4} {activeCpu.CurrentInstruction.Mnemonic} (opcode ${activeCpu.CurrentInstruction.Opcode:X2}); PC=${activeCpu.PC:X4} A=${activeCpu.A:X2} X=${activeCpu.X:X2} Y=${activeCpu.Y:X2} SP=${activeCpu.SP:X2} P=${activeCpu.P:X2}\nRecent instructions:\n" + string.Join("\n", trace.Recent.TakeLast(100));
                }

                AutomaticReport += "\nScanning asset evidence...";
                Notify(nameof(AutomaticReport));
                var candidates = await Task.Run(() => AssetEvidenceScanner.Scan(Memory, 0, 65535, trace, hardware));
                cts.Token.ThrowIfCancellationRequested();
                AssetCandidates = candidates;
                Notify(nameof(AssetCandidates));
                var ranges = candidates.Where(x => x.Confidence == "VIC configured" && x.CodeBytes == 0 && x.Kind == "VIC character set").Select(x => AssetEvidenceScanner.ToRange(x.Candidate)).DistinctBy(x => x.Name).ToList();
                ranges.AddRange(result.Sprites);
                int hardwareRangeCount = ranges.Count;
                var seen = new HashSet<(int Address, string Kind, string Bytes)>();
                foreach (var r in result.Sprites)
                    seen.Add((r.Address, r.Kind, Convert.ToHexString(r.Snapshot!.AsSpan(0, 63))));

                void AddStatic(byte[] source, int start, int end, string label)
                {
                    foreach (var candidate in AssetDiscovery.Scan(source, start, end).Where(c => c.Kind == "Sprite candidate"))
                    {
                        var snapshot = source.AsSpan(candidate.Address, 64).ToArray();
                        foreach (string kind in new[]
                        {
                        "sprite",
                        "multisprite"
                    })
                        {
                            if (!seen.Add((candidate.Address, kind, Convert.ToHexString(snapshot.AsSpan(0, 63)))))
                                continue;

                            ranges.Add(new AssetRange($"{label}_{kind}_{candidate.Address:X4}", kind, candidate.Address, 1, Snapshot: snapshot));
                        }
                    }
                }

                AddStatic(initialMemory, loadAddress, loadAddress + original.Length - 3, "original");
                AddStatic(Memory, 0, 65535, "final");
                AutomaticReport += $"\n{result.Observations:N0} VIC observations; {result.ChangedExecutedBytes:N0} executed bytes differ from initial memory (possible unpacking or self-modification).";
                var maps = new List<ScreenMap>();
                if (hardware is not null && (hardware.Vic[17] & 32) == 0 && (hardware.Vic[22] & 16) == 0 && (hardware.Vic[17] & 64) == 0)
                {
                    var screen = candidates.FirstOrDefault(x => x.Kind == "VIC screen");
                    var chars = candidates.FirstOrDefault(x => x.Kind == "VIC character set");
                    if (screen is not null && chars is not null)
                        maps.Add(MapExport.Extract(Memory, screen.Candidate.Address, 40, 25, chars.Candidate.Address, hardware.Colour));
                }

                var profile = new ExportProfile(ranges.ToArray(), Maps: maps.ToArray());
                ProjectExporter.ValidateProfile(Memory, profile);
                UpdateExportProfile(profile);
                if (capture is not null && capture.Writes.Count > 0 && capture.Duration >= 23)
                {
                    temporaryAudio = Directory.CreateTempSubdirectory("jolly-auto-").FullName;
                    capture.SaveWave(Path.Combine(temporaryAudio, "CapturedSid.wav"));
                    lastCapture = capture;
                }

                AutomaticReport += $"\n{hardwareRangeCount} hardware-backed ranges; {ranges.Count - hardwareRangeCount} static sprite candidates (unverified colours); {maps.Count} screen maps; {capture?.Writes.Count ?? 0} SID writes.\nGenerating starter project...";
                Notify(nameof(AutomaticReport));
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                cts.Token.ThrowIfCancellationRequested();
                ProjectExporter.Generate(Memory, profile, name, destination, engine, scale, temporaryAudio, false, translate ? trace : null, seed);
                lastGeneratedProject = Path.Combine(destination, name, name + ".csproj");
                AutomaticReport += $"\nGenerated {Path.Combine(destination, name)}.\nReview asset colours and candidates. Unpacking is not confirmed.";
                if (translate)
                    AutomaticReport += $"\nTranslation report: {trace.ObservedInstructions.Count:N0} observed RAM instruction addresses; see Assets/Data/translation.json for coverage.";

                AutomaticReport += seed is null ? "\nAsset preview only: enable hardware mode, load ROMs and enable translation for runtime generation." : "\nExperimental runtime generated (local ROM copies included).";
                AutomaticReport += "\nBuilding generated project...";
                Notify(nameof(AutomaticReport));
                bool built = await RuntimeProject.BuildAsync(Path.Combine(destination, name), name, cts.Token);
                AutomaticReport += built ? "\nBuild passed; startup not tested." : "\nBuild failed; see build.log.";
                Status = built ? "Automatic project build passed." : "Generated project build failed.";
                if (built && seed is not null && System.Windows.MessageBox.Show("Launch the generated game for a bounded startup test?", "Startup validation", System.Windows.MessageBoxButton.YesNo) == System.Windows.MessageBoxResult.Yes)
                {
                    AutomaticReport += "\nTesting first runtime frame...";
                    Notify(nameof(AutomaticReport));
                    bool started = await RuntimeProject.SmokeAsync(Path.Combine(destination, name), name, cts.Token);
                    AutomaticReport += started ? "\nFirst runtime frame submitted." : "\nStartup not confirmed; inspect runtime-error.log in the game output directory if present.";
                }
            }
            catch (OperationCanceledException)
            {
                AutomaticReport += "\nCancelled; no further stages executed.";
            }
            catch (Exception ex)
            {
                AutomaticReport += "\nStopped: " + ex;
                Status = ex.Message;
            }
            finally
            {
                if (temporaryAudio is not null)
                {
                    try
                    {
                        Directory.Delete(temporaryAudio, true);
                    }
                    catch (IOException)
                    {
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                }

                if (bus?.Hardware?.Capture is not null)
                    bus.Hardware.StopCapture();

                cancellation = null;
                IsRunning = false;
                Notify(nameof(IsRunning));
                Notify(nameof(AutomaticReport));
                if (cpu is not null)
                {
                    RefreshDebugger();
                    ShowPage(Page);
                }

                RefreshRuntime();
            }
        }
    }
}