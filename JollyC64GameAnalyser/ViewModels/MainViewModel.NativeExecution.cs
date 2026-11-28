using System.Windows.Input;
using JollyC64GameAnalyser.Commands;
using JollyC64GameAnalyser.Core.Analysis;
using JollyC64GameAnalyser.Core.Bus;
using JollyC64GameAnalyser.Core.Tracing;
using JollyC64GameAnalyser.Core.Unpacking;

namespace JollyC64GameAnalyser.ViewModels;

public sealed partial class MainViewModel
{
    public string NativeExecutionLimit { get; set; } = "50000000";
    public string NativeStartupEntry { get; set; } = "";
    public bool NativeExploreInput { get; set; } = true;
    public ICommand NativeExecuteCommand => new RelayCommand(RunNativeExecution);

    private async void RunNativeExecution()
    {
        if (IsRunning) return;
        try
        {
            ClearNativeAnalysis();
            var original = automaticPrg ?? throw new InvalidOperationException("Load a PRG first.");
            if (original.Length < 3) throw new InvalidOperationException("Empty PRG.");
            if (!int.TryParse(NativeExecutionLimit, out int limit) || limit < 1 || limit > 100000000)
                throw new ArgumentException("Use 1–100,000,000 instructions.");
            var disk = automaticD64;
            var initial = new byte[65536];
            int load = original[0] | original[1] << 8;
            Array.Copy(original, 2, initial, load, original.Length - 2);
            bool automatic = string.IsNullOrWhiteSpace(NativeStartupEntry);
            ushort entry = automatic ? (C64Startup.TryGetSimpleSys(original, out ushort sys) ? sys : ExecutableUnpacker.DetectEntry(initial, load, original.Length - 2)) : Parse(NativeStartupEntry);
            bool basic = automatic && (C64Startup.TryGetBasicEnd(original, out _) || C64Startup.TryGetSimpleSys(original, out _) || C64Startup.HasSysExpressionLoader(original));
            if ((basicRom is null || kernalRom is null || charRom is null) && !TryLoadLocalRoms(out string error))
                throw new InvalidOperationException(error);
            HardwareMode = true;
            LoadPrg(original, automaticName);
            automaticD64 = disk;
            StartCpu(entry);
            var active = cpu!;
            var activeBus = bus!;
            if (disk != null) activeBus.Disk = new VirtualDisk(disk);
            var hardware = activeBus.Hardware!;
            bool explore = NativeExploreInput;
            using var cts = new CancellationTokenSource();
            cancellation = cts;
            IsRunning = true;
            Notify(nameof(IsRunning));
            Status = "Native analysis: initialising and executing original program...";
            var result = await Task.Run(() =>
            {
                string startup = basic ? C64Startup.Launch(active, hardware, Memory, original, entry) : $"Direct machine-code entry ${entry:X4}; no BASIC startup.";
                cts.Token.ThrowIfCancellationRequested();
                var trace = new RuntimeTrace(Memory);
                activeBus.Runtime = trace;
                var exploration = AutomaticExplorer.Run(active, activeBus, Memory, trace, limit, explore, cts.Token, extendedNative: true);
                return (trace, startup, exploration);
            });
            runtime = result.trace;
            cts.Token.ThrowIfCancellationRequested();
            afterUnpack = (byte[])Memory.Clone();
            AnalyseNative(true, $"{result.startup}\n{result.exploration.Reason}; final PC=${active.PC:X4}.\n{runtime.ObservedInstructions.Count:N0} observed RAM instruction addresses; {result.exploration.ChangedExecutedBytes:N0} changed executed bytes.\nExecution banks: {string.Join(", ", runtime.ExecutionBanks.OrderByDescending(p => p.Value).Select(p => $"{p.Key}={p.Value:N0}"))}.\nMost executed RAM addresses: {string.Join(", ", runtime.NativeRamExecutions.OrderByDescending(p => p.Value).Take(12).Select(p => $"${p.Key:X4}={p.Value:N0}"))}.\nOnly stable observed RAM instruction bytes matching final RAM are accepted; historical unpacking writes alone do not reject them. Unpacking and behavioural equivalence are not proven.", entry);
        }
        catch (OperationCanceledException) { Status = "Native execution cancelled; no new conversion exported."; }
        catch (Exception ex)
        {
            nativeResult = new("", "", "", "Native execution failed:" + Environment.NewLine + ex, false);
            RefreshNative();
            Status = "Native execution stopped: " + ex.Message;
        }
        finally
        {
            cancellation = null;
            IsRunning = false;
            Notify(nameof(IsRunning));
            if (bus != null) bus.Runtime = runtime;
            if (cpu != null) { RefreshDebugger(); ShowPage(Page); }
            RefreshRuntime();
        }
    }
}
