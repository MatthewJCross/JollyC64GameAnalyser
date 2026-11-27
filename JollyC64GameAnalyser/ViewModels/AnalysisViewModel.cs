using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows.Input;
using JollyC64GameAnalyser.Commands;
using JollyC64GameAnalyser.Core.Analysis;
using JollyC64GameAnalyser.Models.Analysis;
using JollyC64GameAnalyser.Services;
namespace JollyC64GameAnalyser.ViewModels;
public sealed class AnalysisViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Start {get;
        set;}="0800";
     public string End {get;
        set;}="FFFF";
    public string Query {get;
        set;}="42 41 54 48";
     public string Mode {get;
        set;}="Hex";
    public string[] Modes {get;}=["Hex","ASCII","PETSCII uppercase"];
    public string Target {get;
        set;}="9807";
     public string PointerLow {get;
        set;}="8000";
     public string PointerHigh {get;
        set;}="BFFF";
    public string Minimum {get;
        set;}="4";
    public string Label {get;
        set;}="";
     public string Note {get;
        set;}="";
     public string Kind {get;
        set;}="Bookmark";
    public string[] Kinds {get;}=["Bookmark","Code","Data"];
    public ObservableCollection<AnalysisHit> Results {get;}=new();
    public ObservableCollection<Annotation> Annotations {get;}=new();
    public AnalysisHit? Selected {get;
        set;} public Annotation? SelectedAnnotation {get;
        set;}
    public ICommand SearchCommand {get;} public ICommand ReferencesCommand {get;} public ICommand CallersCommand {get;} public ICommand PointersCommand {get;} public ICommand RegionsCommand {get;} public ICommand NavigateCommand {get;} public ICommand AddCommand {get;} public ICommand RemoveCommand {get;} public ICommand NavigateAnnotationCommand {get;} public ICommand SaveCommand {get;} public ICommand LoadCommand {get;}
    static ushort Parse(string s)=>Convert.ToUInt16(s.Trim().TrimStart('$'),16);
    public AnalysisViewModel(Func<byte[]> memory,Func<bool> busy,Action<int> navigate,Action<byte[]> load,DialogService dialogs,Action<string> status)
    {
        ICommand Guard(Action a)=>new RelayCommand(()=>{try{if(busy()){status("Pause CPU execution first.");return;}a();}catch(Exception ex){status(ex.Message);}});
        void Scan(Func<byte[],int,int,IEnumerable<AnalysisHit>> scan){int s=Parse(Start),e=Parse(End);
            if(s>e)throw new FormatException("Start must not exceed end.");
            var hits=scan(memory(),s,e).Take(10001).ToArray();
            Results.Clear();
            foreach(var hit in hits.Take(10000))Results.Add(hit);
            status(hits.Length>10000?"Showing first 10,000 results.":$"{hits.Length:N0} results.");}
        SearchCommand=Guard(()=>Scan((m,s,e)=>MemoryAnalyser.Search(m,s,e,MemoryAnalyser.Pattern(Query,Mode))));
        ReferencesCommand=Guard(()=>Scan((m,s,e)=>MemoryAnalyser.References(m,s,e,Parse(Target),false)));
        CallersCommand=Guard(()=>Scan((m,s,e)=>MemoryAnalyser.References(m,s,e,Parse(Target),true)));
        PointersCommand=Guard(()=>{int lo=Parse(PointerLow),hi=Parse(PointerHigh),n=int.Parse(Minimum);if(lo>hi||n<2)throw new FormatException("Invalid pointer range or minimum.");Scan((m,s,e)=>MemoryAnalyser.Pointers(m,s,e,lo,hi,n));});
        RegionsCommand=Guard(()=>Scan(MemoryAnalyser.Regions));
        NavigateCommand=Guard(()=>navigate(Selected?.Address??throw new InvalidOperationException("Select a result.")));
        NavigateAnnotationCommand=Guard(()=>navigate(SelectedAnnotation?.Address??throw new InvalidOperationException("Select an annotation.")));
        AddCommand=Guard(()=>{ushort a=Parse(Target);var old=Annotations.FirstOrDefault(x=>x.Address==a);if(old!=null)Annotations.Remove(old);Annotations.Add(new(a,Label,Kind,Note));});
        RemoveCommand=Guard(()=>{if(SelectedAnnotation!=null)Annotations.Remove(SelectedAnnotation);});
        SaveCommand=Guard(()=>{if(dialogs.Save("Analysis session (*.json)|*.json","analysis.json") is string p)File.WriteAllText(p,JsonSerializer.Serialize(new AnalysisSession(1,memory(),Annotations.ToArray()),new JsonSerializerOptions{WriteIndented=true}));});
        LoadCommand=Guard(()=>{if(dialogs.Open("Analysis session (*.json)|*.json") is not string p)return;var session=JsonSerializer.Deserialize<AnalysisSession>(File.ReadAllText(p));if(session is null||session.Version!=1||session.Memory?.Length!=65536||session.Annotations is null||session.Annotations.Any(a=>a is null))throw new InvalidDataException("Invalid analysis session.");load(session.Memory);Annotations.Clear();foreach(var a in session.Annotations)Annotations.Add(a);Results.Clear();status("Analysis session loaded.");});
    }
    public void Clear(){Results.Clear();
        Annotations.Clear();}
}
