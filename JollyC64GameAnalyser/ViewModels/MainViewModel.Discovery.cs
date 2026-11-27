using System.IO;
using System.Windows.Input;
using JollyC64GameAnalyser.Commands;
using JollyC64GameAnalyser.Core.Analysis;
using JollyC64GameAnalyser.Services;
namespace JollyC64GameAnalyser.ViewModels;
public sealed partial class MainViewModel
{
    public string DiscoveryStart {get;
        set;}="0800";
    public string DiscoveryEnd {get;
        set;}="FFFF";
    public string DiscoveryEntries {get;
        set;}="";
    public bool DiscoveryRuntime {get;
        set;}=true;
    public List<DiscoveryRow> DiscoveryRows {get;
        private set;}=new();
    public DiscoveryRow? DiscoverySelected {get;
        set;}
    public ICommand DiscoverCommand {get;
        private set;}=null!;
    public ICommand DiscoveryNavigateCommand {get;
        private set;}=null!;
    public ICommand DiscoveryExportCommand {get;
        private set;}=null!;
    void ClearDiscovery(){DiscoveryRows=new();
        DiscoverySelected=null;
        Notify(nameof(DiscoveryRows));
        Notify(nameof(DiscoverySelected));}
    void InitialiseDiscovery(DialogService dialogs)
    {
        ushort Parse(string s)=>Convert.ToUInt16(s.Trim().TrimStart('$'),16);
        DiscoverCommand=Guard(()=>{
            var entries=(string.IsNullOrWhiteSpace(DiscoveryEntries)?UnpackEntry:DiscoveryEntries).Split(new[]{',',' ',';'},StringSplitOptions.RemoveEmptyEntries).Select(Parse).ToArray();
            DiscoveryRows=CodeDiscovery.Scan(Memory,Parse(DiscoveryStart),Parse(DiscoveryEnd),entries,DiscoveryRuntime?runtime:null,Analysis.Annotations.Where(a=>a.Kind=="Data").Select(a=>a.Address),Analysis.Annotations.Where(a=>a.Kind=="Code").Select(a=>a.Address));
            DiscoverySelected=null;Notify(nameof(DiscoveryRows));Notify(nameof(DiscoverySelected));Status=$"Discovery: {DiscoveryRows.Count:N0} rows. Results reflect current RAM.";
        });
        DiscoveryNavigateCommand=Guard(()=>{if(DiscoverySelected is not null){ShowPage(DiscoverySelected.Address);Disassembly.Navigate(DiscoverySelected.Address);}});
        DiscoveryExportCommand=Guard(()=>{if(dialogs.Save("JSON (*.json)|*.json","discovery.json") is string path)File.WriteAllText(path,System.Text.Json.JsonSerializer.Serialize(DiscoveryRows,new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));});
    }
}
