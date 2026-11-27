using System.IO;
using System.Text.Json;
using System.Windows.Input;
using JollyC64GameAnalyser.Models.Analysis;
using JollyC64GameAnalyser.Services;
using JollyC64GameAnalyser.Core.Analysis;
using JollyC64GameAnalyser.Core.Hardware;
using JollyC64GameAnalyser.Core.Media;
namespace JollyC64GameAnalyser.ViewModels;
public sealed partial class MainViewModel
{
    public ICommand SaveWorkspaceCommand {get;
        private set;}=null!;
    public ICommand LoadWorkspaceCommand {get;
        private set;}=null!;
    public ICommand SelfTestCommand {get;
        private set;}=null!;
    public string SelfTestReport {get;
        private set;}="Run checks to validate core analysis functions.";
    public sealed record Workspace(int Version, byte[] Memory, Annotation[] Annotations, int Page, Dictionary<string,JsonElement> Settings, ushort[] Breakpoints);
    static readonly string[] WorkspaceSettings = [nameof(DiscoveryStart),nameof(DiscoveryEnd),nameof(DiscoveryEntries),nameof(DiscoveryRuntime),nameof(ExtractionDefinition),nameof(AssetStart),nameof(AssetEnd),nameof(TileWidth),nameof(TileHeight),nameof(TileStride),nameof(TileBits),nameof(TileLowFirst),nameof(RunMarker),nameof(RunLimit),nameof(SymbolicAssembly),nameof(KickAssembler),nameof(UnpackStop),nameof(UnpackLimit),nameof(ContinueUnpack),nameof(ModuleStart),nameof(ModuleEnd),nameof(UnpackEntry),nameof(CpuAddress),nameof(ReadAddress),nameof(WriteAddress),nameof(BreakAddress),nameof(TraceEnabled),nameof(RuntimeEnabled),nameof(VisibleDisassembly),nameof(HardwareMode)];
    ushort[] pendingBreakpoints=[];
    void InitialiseWorkspace(DialogService dialogs)
    {
        SaveWorkspaceCommand=Guard(()=>{
            if(dialogs.Save("C64 workspace (*.json)|*.json","workspace.json") is not string path)return;
            var settings=WorkspaceSettings.ToDictionary(n=>n,n=>JsonSerializer.SerializeToElement(GetType().GetProperty(n)!.GetValue(this)));
            var workspace=new Workspace(1,Memory,Analysis.Annotations.ToArray(),Page,settings,session?.Breakpoints.ToArray()??pendingBreakpoints);
            File.WriteAllText(path,JsonSerializer.Serialize(workspace,new JsonSerializerOptions{WriteIndented=true}));Status="Workspace saved (RAM, annotations and settings; not live CPU state).";
        });
        LoadWorkspaceCommand=Guard(()=>{
            if(dialogs.Open("C64 workspace (*.json)|*.json") is not string path)return;
            var w=JsonSerializer.Deserialize<Workspace>(File.ReadAllText(path));
            if(w is null||w.Version!=1||w.Memory?.Length!=65536||w.Annotations is null||w.Annotations.Any(a=>a is null||a.Label is null||a.Note is null||a.Kind is null)||w.Settings is null||w.Breakpoints is null||w.Page<0||w.Page>65535)throw new InvalidDataException("Invalid workspace.");
            var settings=new List<(System.Reflection.PropertyInfo Property,object Value)>();
            foreach(string n in WorkspaceSettings)if(w.Settings.TryGetValue(n,out var v)){var p=GetType().GetProperty(n)!;var value=v.Deserialize(p.PropertyType)??throw new InvalidDataException("Null setting: "+n);settings.Add((p,value));}
            LoadMemory(w.Memory);foreach(var a in w.Annotations)Analysis.Annotations.Add(a);
            foreach(var (p,value) in settings){p.SetValue(this,value);Notify(p.Name);}
            pendingBreakpoints=w.Breakpoints.Distinct().ToArray();BreakpointsText=string.Join(", ",pendingBreakpoints.Select(a=>$"${a:X4}"));Notify(nameof(BreakpointsText));ShowPage(w.Page);Status="Workspace restored. Set PC to start a new CPU session; ROMs must be loaded separately.";
        });
        SelfTestCommand=Guard(()=>{var results=new List<string>();void Check(string name,Action test){try{test();results.Add("PASS  "+name);}catch(Exception ex){results.Add("FAIL  "+name+": "+ex.Message);}}void Require(bool ok){if(!ok)throw new InvalidOperationException("Unexpected result.");}
            Check("ROM banking and RAM under ROM",()=>{var ram=new byte[65536];var basic=new byte[8192];basic[0]=42;var h=new C64Hardware(ram,basic,new byte[8192],new byte[4096]);Require(h.Bank(0xa000)=="BASIC"&&h.Read(0xa000)==42);h.Write(0xa000,99);Require(ram[0xa000]==99&&h.Bank(0xa000,true)=="RAM");h.Write(1,0);Require(h.Read(0xa000)==99);});
            Check("CIA timer interrupt and peek",()=>{var c=new C64Hardware.Cia();c.Write(4,1);c.Write(5,0);c.Write(13,0x81);c.Write(14,1);c.Tick(2);Require(c.Irq&&c.Read(13,true)==0x81&&c.Irq);c.Read(13,false);Require(!c.Irq);});
            Check("Packed tile ordering",()=>{Require(AssetDiscovery.Tiles([0x1b],0,4,1,1,2,false)[0].SequenceEqual(new[]{0,1,2,3}));Require(AssetDiscovery.Tiles([0x1b],0,4,1,1,2,true)[0].SequenceEqual(new[]{3,2,1,0}));});
            Check("RLE decoding",()=>Require(AssetDiscovery.DecodeRuns([1,0xcf,3,2],0,4,0xcf,8).SequenceEqual(new byte[]{1,2,2,2})));
            Check("Structured extraction",()=>Require((int)StructuredExtraction.Extract([0x34,0x12],new(0,1,2,[new("word",0,"u16le")]))[0]["word"]==0x1234));
            Check("TAP v0 pulses",()=>{var b=new byte[22];"C64-TAPE-RAW"u8.CopyTo(b);b[16]=2;b[20]=10;Require(RawMedia.TapePulses(b).SequenceEqual(new[]{80,2048}));});
            SelfTestReport=string.Join(Environment.NewLine,results);Notify(nameof(SelfTestReport));Status=$"{results.Count(r=>r.StartsWith("PASS"))}/{results.Count} checks passed.";
        });
    }
}
