using System.IO;
using System.Windows.Input;
using JollyC64GameAnalyser.Core.Disassembly;
using JollyC64GameAnalyser.Services;
namespace JollyC64GameAnalyser.ViewModels;
public sealed record FlowEdge(ushort From,ushort To,string Kind);
public sealed record FlowBlock(ushort Address,string Text,long Hits){public string Location=>$"${Address:X4}";}
public sealed partial class MainViewModel
{
    public List<FlowBlock> GraphBlocks {get;
        private set;}=new();
    public List<FlowEdge> GraphEdges {get;
        private set;}=new();
    private FlowBlock? graphSelected;
    public FlowBlock? GraphSelected {get=>graphSelected;
        set{graphSelected=value;
            Notify(nameof(GraphSelected));}}
    public ICommand BuildGraphCommand {get;
        private set;}=null!;
    public ICommand GraphNavigateCommand {get;
        private set;}=null!;
    public ICommand GraphExportCommand {get;
        private set;}=null!;
    void InitialiseGraph(DialogService dialogs){
        BuildGraphCommand=Guard(()=>{
            var mem=bus?.Visible()??Memory;var entries=(string.IsNullOrWhiteSpace(DiscoveryEntries)?UnpackEntry:DiscoveryEntries).Split(new[]{',',' ',';'},StringSplitOptions.RemoveEmptyEntries).Select(Parse).ToArray();
            var rows=Core.Analysis.CodeDiscovery.Scan(mem,Parse(DiscoveryStart),Parse(DiscoveryEnd),entries,DiscoveryRuntime?runtime:null,Analysis.Annotations.Where(a=>a.Kind=="Data").Select(a=>a.Address),Analysis.Annotations.Where(a=>a.Kind=="Code").Select(a=>a.Address)).Where(r=>r.Kind=="Code").ToDictionary(r=>r.Address);
            var edges=new List<FlowEdge>();var leaders=entries.ToHashSet();
            foreach(var r in rows.Values){var d=Disassembler.Decode(mem,r.Address);var next=unchecked((ushort)(r.Address+r.Length));bool branch=d.Target.HasValue;bool stop=d.Mnemonic is "JMP" or "RTS" or "RTI" or "BRK" or "KIL";if(d.Target is ushort t){edges.Add(new(r.Address,t,d.Mnemonic=="JSR"?"Call":d.Mnemonic=="JMP"?"Jump":"Taken"));leaders.Add(t);}if(branch||stop)leaders.Add(next);if(!stop&&rows.ContainsKey(next))edges.Add(new(r.Address,next,branch?"Continuation":"Next"));}
            var blocks=new List<FlowBlock>();var owner=new Dictionary<ushort,ushort>();ushort root=0;int expected=-1;var lines=new List<string>();long hits=0;
            void Flush(){if(lines.Count>0)blocks.Add(new(root,string.Join("\n",lines),hits));lines.Clear();hits=0;}
            foreach(var r in rows.Values.OrderBy(r=>r.Address)){if(r.Address!=expected||leaders.Contains(r.Address)){Flush();root=r.Address;}owner[r.Address]=root;var note=Analysis.Annotations.FirstOrDefault(a=>a.Address==r.Address);if(note!=null)lines.Add($"{note.Label}: {note.Note}");lines.Add($"{r.Address:X4} {r.Detail}");hits+=runtime?.Executions[r.Address]??0;expected=r.Address+r.Length;}Flush();
            GraphBlocks=blocks;GraphEdges=edges.Where(e=>owner.ContainsKey(e.From)).Select(e=>new FlowEdge(owner[e.From],owner.GetValueOrDefault(e.To,e.To),e.Kind)).Where(e=>e.Kind!="Next"||e.From!=e.To).Distinct().ToList();Notify(nameof(GraphBlocks));Notify(nameof(GraphEdges));Status=$"{blocks.Count} blocks, {GraphEdges.Count} edges (current memory mapping).";
        });
        GraphNavigateCommand=Guard(()=>{if(GraphSelected is not null){ShowPage(GraphSelected.Address);Disassembly.Navigate(GraphSelected.Address);}});
        GraphExportCommand=Guard(()=>{if(dialogs.Save("Graphviz (*.dot)|*.dot","flow.dot") is string p){var lines=new List<string>{"digraph flow {"};foreach(var b in GraphBlocks)lines.Add($"n{b.Address:X4} [label=\"${b.Address:X4}\\n{b.Text.Replace("\\","\\\\").Replace("\"","\\\"").Replace("\n","\\n")}\"];" );
            foreach(var e in GraphEdges)lines.Add($"n{e.From:X4} -> n{e.To:X4} [label=\"{e.Kind}\"];" );
            lines.Add("}");
            File.WriteAllLines(p,lines);}});
    }
}
