using System.IO;
using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows.Input;
using JollyC64GameAnalyser.Analysers;
using JollyC64GameAnalyser.Services;
namespace JollyC64GameAnalyser.ViewModels;
public sealed partial class MainViewModel
{
    public ObservableCollection<IAssetAnalyser> Modules {get;}=new(){new AssetRegistry.RawRange()};
    public IAssetAnalyser? SelectedModule {get;
        set;}
    public string ModuleStart {get;
        set;}="0800";
    public string ModuleEnd {get;
        set;}="FFFF";
    public string ModuleResult {get;
        private set;}="";
    public ICommand DetectModulesCommand {get;
        private set;}=null!;
    public ICommand LoadModuleCommand {get;
        private set;}=null!;
    public ICommand RunModuleCommand {get;
        private set;}=null!;
    public ICommand SaveModuleCommand {get;
        private set;}=null!;
    public ICommand SaveProfileCommand {get;
        private set;}=null!;
    public ICommand LoadProfileCommand {get;
        private set;}=null!;
    public sealed record AnalysisProfile(int Version,string Start,string End,string Entries,string Template);
    void InitialiseModules(DialogService dialogs)
    {
        SelectedModule=Modules[0];
        DetectModulesCommand=Guard(()=>{var snapshot=Memory.ToArray();var matches=Modules.Where(m=>m is not AssetRegistry.RawRange && m.Detect(snapshot)).ToList();SelectedModule=matches.FirstOrDefault()??Modules[0];Notify(nameof(SelectedModule));Status=matches.Count==0?"No specific module matched; raw extraction available.":string.Join(", ",matches.Select(m=>m.Name));});
        IReadOnlyList<ExtractedAsset> Extract(){int start=Convert.ToUInt16(ModuleStart.Trim().TrimStart('$'),16),end=Convert.ToUInt16(ModuleEnd.Trim().TrimStart('$'),16);
            if(end<start)throw new ArgumentException("Invalid range.");
            var m=SelectedModule??throw new InvalidOperationException("Select a module.");
            var snapshot=Memory.ToArray();
            return m.Extract(snapshot,start,end);}
        LoadModuleCommand=Guard(()=>{if(dialogs.Open("Trusted analyser DLL|*.dll") is string p){foreach(var m in AssetRegistry.LoadTrusted(p))Modules.Add(m);Status="Module discovery complete.";}});
        RunModuleCommand=Guard(()=>{var rows=Extract();ModuleResult=string.Join(Environment.NewLine,rows.Select(r=>$"{r.Name} | {r.Kind} | ${r.Address:X4} | {r.Data.Length} bytes"));Notify(nameof(ModuleResult));});
        SaveModuleCommand=Guard(()=>{var rows=Extract();if(dialogs.Save("JSON|*.json","assets.json") is string p)File.WriteAllText(p,JsonSerializer.Serialize(rows,new JsonSerializerOptions{WriteIndented=true}));});
        SaveProfileCommand=Guard(()=>{if(dialogs.Save("JSON|*.json","profile.json") is string p)File.WriteAllText(p,JsonSerializer.Serialize(new AnalysisProfile(1,DiscoveryStart,DiscoveryEnd,DiscoveryEntries,ExtractionDefinition)));});
        LoadProfileCommand=Guard(()=>{if(dialogs.Open("JSON|*.json") is string p){var v=JsonSerializer.Deserialize<AnalysisProfile>(File.ReadAllText(p))??throw new InvalidDataException("Invalid profile.");if(v.Version!=1)throw new InvalidDataException("Unsupported profile version.");DiscoveryStart=v.Start;DiscoveryEnd=v.End;DiscoveryEntries=v.Entries;ExtractionDefinition=v.Template;Notify(nameof(DiscoveryStart));Notify(nameof(DiscoveryEnd));Notify(nameof(DiscoveryEntries));Notify(nameof(ExtractionDefinition));}});
    }
}
