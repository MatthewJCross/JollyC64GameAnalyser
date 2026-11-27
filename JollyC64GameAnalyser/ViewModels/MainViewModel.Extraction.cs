using System.IO;
using System.Windows.Input;
using System.Text.Json;
using JollyC64GameAnalyser.Core.Analysis;
using JollyC64GameAnalyser.Services;
namespace JollyC64GameAnalyser.ViewModels;
public sealed partial class MainViewModel
{
    public string ExtractionDefinition {get;
        set;}="{\n  \"Start\": 2048, \"Count\": 16, \"Stride\": 2,\n  \"Fields\": [{\"Name\":\"Pointer\",\"Offset\":0,\"Type\":\"u16le\"}]\n}";
    public string ExtractionResult {get;
        private set;}="";
    public bool KickAssembler {get;
        set;}
    public ICommand ExtractRecordsCommand {get;
        private set;}=null!;
    public ICommand SaveRecordsCommand {get;
        private set;}=null!;
    public ICommand SaveRecordsCsvCommand {get;
        private set;}=null!;
    public ICommand SaveTemplateCommand {get;
        private set;}=null!;
    public ICommand LoadTemplateCommand {get;
        private set;}=null!;
    public ICommand SaveRawRecordsCommand {get;
        private set;}=null!;
    public ICommand SaveAssemblyCommand {get;
        private set;}=null!;
    void InitialiseExtraction(DialogService dialogs){
        var options=new JsonSerializerOptions{WriteIndented=true,PropertyNameCaseInsensitive=true};
        ExtractionTemplate Template()=>JsonSerializer.Deserialize<ExtractionTemplate>(ExtractionDefinition,options)??throw new ArgumentException("Missing template.");
        List<Dictionary<string,object>> Records()=>StructuredExtraction.Extract(Memory,Template());
        ExtractRecordsCommand=Guard(()=>{ExtractionResult=JsonSerializer.Serialize(Records(),options);Notify(nameof(ExtractionResult));});
        SaveRecordsCommand=Guard(()=>{var rows=Records();if(dialogs.Save("JSON|*.json","records.json") is string p)File.WriteAllText(p,JsonSerializer.Serialize(rows,options));});
        SaveRecordsCsvCommand=Guard(()=>{var rows=Records();string Quote(object x)=>"\""+x.ToString()!.Replace("\"","\"\"")+"\"";if(dialogs.Save("CSV|*.csv","records.csv") is string p)File.WriteAllLines(p,new[]{string.Join(",",rows[0].Keys.Select(Quote))}.Concat(rows.Select(r=>string.Join(",",r.Values.Select(Quote)))));});
        SaveTemplateCommand=Guard(()=>{var t=Template();if(dialogs.Save("JSON|*.json","template.json") is string p)File.WriteAllText(p,JsonSerializer.Serialize(t,options));});
        LoadTemplateCommand=Guard(()=>{if(dialogs.Open("JSON|*.json") is string p){ExtractionDefinition=File.ReadAllText(p);Notify(nameof(ExtractionDefinition));}});
        SaveRawRecordsCommand=Guard(()=>{var t=Template();StructuredExtraction.Extract(Memory,t);if(dialogs.Save("Binary|*.bin","records.bin") is string p)File.WriteAllBytes(p,Memory.AsSpan(t.Start,t.Count*t.Stride).ToArray());});
        SaveAssemblyCommand=Guard(()=>{ushort Parse(string s)=>Convert.ToUInt16(s.Trim().TrimStart('$'),16);var start=Parse(DiscoveryStart);var end=Parse(DiscoveryEnd);var entries=(string.IsNullOrWhiteSpace(DiscoveryEntries)?UnpackEntry:DiscoveryEntries).Split(new[]{',',' ',';'},StringSplitOptions.RemoveEmptyEntries).Select(Parse);var rows=CodeDiscovery.Scan(Memory,start,end,entries,DiscoveryRuntime?runtime:null,Analysis.Annotations.Where(a=>a.Kind=="Data").Select(a=>a.Address),Analysis.Annotations.Where(a=>a.Kind=="Code").Select(a=>a.Address));var text=AssemblyExport.Build(Memory,start,end,rows,KickAssembler,SymbolicAssembly,Analysis.Annotations);if(dialogs.Save("Assembly|*.asm","reconstructed.asm") is string p)File.WriteAllText(p,text);});
    }
}
