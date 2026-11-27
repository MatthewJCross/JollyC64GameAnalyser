using JollyC64GameAnalyser.Core.Hardware;
using System.IO;
using System.Windows.Input;
using JollyC64GameAnalyser.Services;
namespace JollyC64GameAnalyser.ViewModels;
public sealed partial class MainViewModel
{
    bool visibleDisassembly;
    public bool VisibleDisassembly {get=>visibleDisassembly;
        set{if(IsRunning)return;
            visibleDisassembly=value;
            Notify();
            Disassembly.Refresh();}}
    public ICommand ImportCrtCommand {get;
        private set;}=null!;
    public ICommand ExportTapCommand {get;
        private set;}=null!;
    byte[]? basicRom,kernalRom,charRom;
    private bool hardwareMode;
    public bool HardwareMode
    {
        get => hardwareMode;
        set
        {
            if (hardwareMode == value) return;
            hardwareMode = value;
            Notify();
        }
    }
    public ICommand LoadRomsCommand {get;
        private set;}=null!;
    public ICommand VisibleDumpCommand {get;
        private set;}=null!;
    public ICommand HardwareInspectCommand {get;
        private set;}=null!;
    public string HardwareReport {get;
        private set;}="Flat RAM is the default. Load ROMs and set CPU PC to start hardware mode.";
    C64Hardware? CreateHardware(){if(!HardwareMode)return null;
        if(basicRom==null||kernalRom==null||charRom==null)throw new InvalidOperationException("Load all three ROMs first.");
        return new(Memory,basicRom,kernalRom,charRom);}
    private bool TryLoadLocalRoms(out string error)
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "ROMs");
        try
        {
            byte[] Read(string name, int size)
            {
                string path = Path.Combine(directory, name);
                byte[] data = File.ReadAllBytes(path);
                if (data.Length != size) throw new InvalidDataException($"{path}: expected {size} bytes, found {data.Length}.");
                return data;
            }
            var b = Read("Basic.ROM", 8192);
            var k = Read("Kernal.ROM", 8192);
            var c = Read("Char.ROM", 4096);
            basicRom = b;
            kernalRom = k;
            charRom = c;
            HardwareReport = $"ROMs loaded from {directory}. C64 hardware is available on the next CPU reset.";
            Notify(nameof(HardwareReport));
            error = "";
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return false;
        }
    }

    void InitialiseHardware(DialogService dialogs){
        if (TryLoadLocalRoms(out string error)) HardwareMode = true;
        else
        {
            HardwareReport = "Local ROMs unavailable: " + error;
            Notify(nameof(HardwareReport));
        }

        ImportCrtCommand=Guard(()=>{if(dialogs.Open("CRT (*.crt)|*.crt") is string p){LoadMemory(Core.Media.RawMedia.Cartridge(File.ReadAllBytes(p)));Status="Normal CRT CHIP data imported into physical RAM; not cartridge emulation.";}});
        ExportTapCommand=Guard(()=>{if(dialogs.Open("TAP (*.tap)|*.tap") is string p){var pulses=Core.Media.RawMedia.TapePulses(File.ReadAllBytes(p));if(dialogs.Save("CSV (*.csv)|*.csv","pulses.csv") is string dest){File.WriteAllLines(dest,new[]{"Cycles"}.Concat(pulses.Select(n=>n.ToString())));Status="TAP pulse durations exported; no program decoding.";}}});
        LoadRomsCommand=Guard(()=>{byte[]? Load(string name,int size){Status="Select "+name;if(dialogs.Open("ROM (*.rom;*.bin)|*.rom;*.bin|All files (*.*)|*.*") is not string p)return null;var b=File.ReadAllBytes(p);if(b.Length!=size)throw new InvalidDataException(name+" ROM size incorrect");return b;}var b=Load("BASIC",8192);if(b==null)return;var k=Load("KERNAL",8192);if(k==null)return;var c=Load("character",4096);if(c==null)return;basicRom=b;kernalRom=k;charRom=c;HardwareMode=true;HardwareReport="Manual ROMs loaded. Set CPU PC to apply hardware mode.";Notify(nameof(HardwareReport));Status=HardwareReport;});
        VisibleDumpCommand=Guard(()=>{if(dialogs.Save("Binary (*.bin)|*.bin","visible.bin") is string p)File.WriteAllBytes(p,bus?.Visible()??Memory);});
        HardwareInspectCommand=Guard(()=>{var h=bus?.Hardware;HardwareReport=h==null?"Flat RAM active.":$"DDR={h.Ddr:X2} PORT={h.Port:X2} Raster={h.Raster} IRQ={h.Irq} NMI={h.Nmi}\nVIC: {Convert.ToHexString(h.Vic)}\nSID: {Convert.ToHexString(h.Sid)}\nCIA1: {string.Join(" ",Enumerable.Range(0,16).Select(i=>h.Cia1.Read(i,true).ToString("X2")))}\nCIA2: {string.Join(" ",Enumerable.Range(0,16).Select(i=>h.Cia2.Read(i,true).ToString("X2")))}";Notify(nameof(HardwareReport));});
    }
}
