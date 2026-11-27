using JollyC64GameAnalyser.Core.Bus;
using JollyC64GameAnalyser.Core.CPU;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using JollyC64GameAnalyser.Core.Disk;
using JollyC64GameAnalyser.Models.Disk;
using JollyC64GameAnalyser.Commands;
using JollyC64GameAnalyser.Services;
using System.Windows.Input;
namespace JollyC64GameAnalyser.ViewModels;
public sealed partial class MainViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    void Notify([CallerMemberName]string? name=null)=>PropertyChanged?.Invoke(this,new(name));
    private byte[]? openedD64;
    private byte[]? automaticD64;
    JollyC64GameAnalyser.Core.Media.IProgramContainer? disk;
    public ObservableCollection<DiskEntry> Entries {get;}=new();
    public DiskEntry? Selected {get;
        set;}
    public byte[] Memory {get;
        private set;}=new byte[65536];
    public int Page {get;
        private set;}
    string status="Open a D64, T64 or PRG to begin.",hex="";
    public string Status {get=>status;
        set{status=value;
            Notify();}}
    public string Hex {get=>hex;
        private set{hex=value;
            Notify();}}
    Cpu6502? cpu;
    public void StartCpu(ushort address)
    {
        bus = new AnalysisBus(Memory) { Hardware = CreateHardware() };
        cpu = new Cpu6502(bus);
        session = new(Memory,cpu,bus);
        foreach(var breakpoint in pendingBreakpoints)session.Breakpoints.Add(breakpoint);
        pendingBreakpoints=[];
        cpu.Reset();
         cpu.PC = address;
        RefreshCpu();
        RefreshDebugger();
    }
    public void StepCpu(int count)
    {
        var c = cpu ?? throw new InvalidOperationException("Set CPU PC first.");
        for(int i=0;i<count && !c.IsHalted;i++) bus!.Execute(c);
        RefreshCpu();
    }
    void RefreshCpu()
    {
        var c=cpu!;
        ShowPage(Page);
        if(Graphics.AutoRefresh)Graphics.Refresh(true);
        Status=$"PC=${c.PC:X4} A={c.A:X2} X={c.X:X2} Y={c.Y:X2} SP={c.SP:X2} P={c.P:X2} Instructions={c.Instructions:N0} {(c.IsHalted?"HALTED":"Ready")} ";
    }
    public DisassemblyViewModel Disassembly { get; }
    public GraphicsViewModel Graphics { get; }
    public AnalysisViewModel Analysis { get; }
    public GameAnalyserViewModel Games { get; }
    public string Address {get;
        set;}="0800";
    public string CpuAddress {get;
        set;}="0820";
    public ICommand OpenDiskCommand {get;}
    public ICommand OpenPrgCommand {get;}
    public ICommand LoadSelectedCommand {get;}
    public ICommand ExtractCommand {get;}
    public ICommand SaveMemoryCommand {get;}
    public ICommand OpenMemoryCommand {get;}
    public ICommand GoCommand {get;}
    public ICommand PreviousCommand {get;}
    public ICommand NextCommand {get;}
    public ICommand SetCpuCommand {get;}
    public ICommand StepCpuCommand {get;}
    public ICommand RunCpuCommand {get;}
    ICommand Guard(Action action)=>new RelayCommand(()=>{try{if(IsRunning)return;action();}catch(Exception ex){Status=ex.Message;}});
    public MainViewModel(DialogService dialogs)
    {
        Graphics=new GraphicsViewModel(()=>Memory,()=>IsRunning,dialogs);
        Disassembly=new DisassemblyViewModel(()=>VisibleDisassembly?(bus?.Visible()??Memory):Memory,()=>cpu?.PC,dialogs, message=>Status=message);
        Analysis=new AnalysisViewModel(()=>Memory,()=>IsRunning,a=>{ShowPage(a);Disassembly.Navigate((ushort)a);},LoadMemory,dialogs,message=>Status=message);
        Games=new GameAnalyserViewModel(()=>Memory,()=>IsRunning,a=>{ShowPage(a);Disassembly.Navigate((ushort)a);},dialogs,message=>Status=message);

        OpenDiskCommand=Guard(()=>{if(dialogs.Open("C64 media|*.d64;*.d71;*.d81;*.t64;*.p00;*.prg;*.crt;*.tap|All files|*.*") is string p)OpenDisk(p);});
        OpenPrgCommand=Guard(()=>{if(dialogs.Open("C64 program (*.prg)|*.prg") is string p)LoadPrg(File.ReadAllBytes(p),Path.GetFileName(p));});
        LoadSelectedCommand=Guard(LoadSelected);
        ExtractCommand=Guard(()=>{var data=Extract();if(dialogs.Save("PRG (*.prg)|*.prg","program.prg") is string p)File.WriteAllBytes(p,data);});
        SaveMemoryCommand=Guard(()=>{if(dialogs.Save("Binary (*.bin)|*.bin","memory.bin") is string p)File.WriteAllBytes(p,Memory);});
        OpenMemoryCommand=Guard(()=>{if(dialogs.Open("Binary (*.bin)|*.bin") is string p)LoadMemory(File.ReadAllBytes(p));});
        GoCommand=Guard(()=>ShowPage(Convert.ToUInt16(Address.Trim().TrimStart('$'),16)));
        PreviousCommand=Guard(()=>ShowPage(Page-512));
         NextCommand=Guard(()=>ShowPage(Page+512));
        SetCpuCommand=Guard(()=>StartCpu(Convert.ToUInt16(CpuAddress.Trim().TrimStart('$'),16)));
        StepCpuCommand=new RelayCommand(()=>ExecuteDebug(1,true));
         RunCpuCommand=new RelayCommand(()=>ExecuteDebug(10000));
        InitialiseExtraction(dialogs);
        InitialiseAssets(dialogs);
        InitialiseModules(dialogs);
        InitialiseHardware(dialogs);
        InitialiseGraph(dialogs);
        InitialiseRuntime(dialogs);
        InitialiseDiscovery(dialogs);
        InitialiseDebugger();
        InitialiseUnpacking(dialogs);
        InitialiseWorkspace(dialogs);
        InitialiseProject(dialogs);
        InitialiseAutomatic(dialogs);
        ShowPage(0x800);
        Graphics.Refresh();
    }
    public void OpenDisk(string path){var candidate=Core.Media.MediaFactory.Open(path);
        var entries=candidate.Directory();
        disk=candidate;
        openedD64 = Path.GetExtension(path).Equals(".d64", StringComparison.OrdinalIgnoreCase) ? File.ReadAllBytes(path) : null;
        Entries.Clear();
        Selected=null;
        foreach(var entry in entries)Entries.Add(entry);
        Status=$"{Path.GetFileName(path)} — {Entries.Count} directory entries.";}
    public byte[] Extract()=>disk?.Extract(Selected??throw new InvalidOperationException("Select a PRG first."))??throw new InvalidOperationException("Open a disk or tape first.");
    public void LoadSelected()
    {
        LoadPrg(Extract(), Selected!.Name);
        automaticD64 = openedD64;
    }
    public void LoadPrg(byte[] data,string name){if(data.Length<2)throw new InvalidDataException("Missing PRG load address.");
        int start=data[0]+256*data[1];
        if(data.Length-2>65536-start)throw new InvalidDataException("PRG exceeds address space.");
        automaticD64 = null;
        automaticPrg = (byte[])data.Clone();
        automaticName = name;
        ClearRuntime();
        ClearDiscovery();
        ClearAssets();
        GraphBlocks=new();
        GraphEdges=new();
        GraphSelected=null;
        Notify(nameof(GraphBlocks));
        Notify(nameof(GraphEdges));
        beforeUnpack=null;
        afterUnpack=null;
        StackText="";
        TraceText="";
        Notify(nameof(StackText));
        Notify(nameof(TraceText));
        pendingBreakpoints=[];
        BreakpointsText="";
        Notify(nameof(BreakpointsText));
        cpu=null;
        session=null;
        bus=null;
        Memory=new byte[65536];
        Analysis.Clear();
        Games.Clear();
        if (start == 0x0801)
        {
            int end = start + data.Length - 2;
            if (end <= 0xA000)
            {
                InitialiseBasicWorkspace(Memory, start, end);
            }
        }
        Array.Copy(data,2,Memory,start,data.Length-2);
        UnpackEntry=Core.Unpacking.ExecutableUnpacker.DetectEntry(Memory,start,data.Length-2).ToString("X4");
        Notify(nameof(UnpackEntry));
        ShowPage(start);
        if(Graphics.AutoRefresh)Graphics.Refresh();
        Status=$"{name}: {data.Length-2:N0} bytes loaded at ${start:X4}. Not executed.";}
    private static void InitialiseBasicWorkspace(byte[] memory, int start, int end)
    {
        void SetWord(int address, int value)
        {
            memory[address] = (byte)(value & 0xFF);
            memory[address + 1] = (byte)(value >> 8);
        }

        SetWord(0x2B, start);
        SetWord(0x2D, end);
        SetWord(0x2F, end);
        SetWord(0x31, end);
        SetWord(0x33, 0xA000);
        SetWord(0x37, 0xA000);
        SetWord(0x7A, start - 1);
    }

    public void LoadMemory(byte[] data){if(data.Length!=65536)throw new InvalidDataException("Expected exactly 65536 bytes.");
        automaticPrg = null;
        ClearRuntime();
        ClearDiscovery();
        ClearAssets();
        GraphBlocks=new();
        GraphEdges=new();
        GraphSelected=null;
        Notify(nameof(GraphBlocks));
        Notify(nameof(GraphEdges));
        beforeUnpack=null;
        afterUnpack=null;
        StackText="";
        TraceText="";
        Notify(nameof(StackText));
        Notify(nameof(TraceText));
        pendingBreakpoints=[];
        BreakpointsText="";
        Notify(nameof(BreakpointsText));
        cpu=null;
        session=null;
        bus=null;
        Memory=data;
        Analysis.Clear();
        Games.Clear();
        ShowPage(Page);
        if(Graphics.AutoRefresh)Graphics.Refresh();
        Status="64 KB memory snapshot loaded.";}
    public void ShowPage(int address){Page=Math.Clamp(address,0,65536-512)&~15;
        var b=new StringBuilder();
        b.AppendLine("ADDR  00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F  ASCII");
        for(int p=Page;p<Page+512;p+=16){b.Append($"{p:X4}  ");
            for(int i=0;i<16;i++)b.Append($"{Memory[p+i]:X2} ");
            b.Append(' ');
            for(int i=0;i<16;i++){byte v=Memory[p+i];
                b.Append(v>=32&&v<127?(char)v:'.');}b.AppendLine();}Hex=b.ToString();
        Address=Page.ToString("X4");
        Notify(nameof(Address));
        Disassembly.Refresh();}
}
