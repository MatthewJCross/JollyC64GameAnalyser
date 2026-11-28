using System.IO;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using JollyC64GameAnalyser.Commands;
using JollyC64GameAnalyser.Core.Tracing;
using JollyC64GameAnalyser.Services;
namespace JollyC64GameAnalyser.ViewModels;
public sealed partial class MainViewModel
{
    RuntimeTrace? runtime;
    public bool RuntimeEnabled {get;
        set;} = true;
    public string RuntimeReport {get;
        private set;}="Run or unpack a program to collect runtime evidence.";
    public ImageSource? RuntimeImage {get;
        private set;}
    public ICommand ClearRuntimeCommand {get;
        private set;}=null!;
    public ICommand ExportRuntimeCommand {get;
        private set;}=null!;
    void InitialiseRuntime(DialogService dialogs)
    {
        ClearRuntimeCommand=new RelayCommand(()=>{if(!IsRunning)ClearRuntime();});
        ExportRuntimeCommand=new RelayCommand(()=>{
            if(IsRunning||runtime is not RuntimeTrace t)return;
            try {if(dialogs.Save("CSV (*.csv)|*.csv","runtime.csv") is string path){
                using var writer=new StreamWriter(path);writer.WriteLine("Address,Reads,Writes,Executions,Code,ModifiedCode,Before,After");
                for(int i=0;i<65536;i++)writer.WriteLine($"{i:X4},{t.Reads[i]},{t.Writes[i]},{t.Executions[i]},{t.Code[i]},{t.ModifiedCode[i]},{t.Baseline[i]:X2},{Memory[i]:X2}");
                using var refs=new StreamWriter(Path.ChangeExtension(path,"references.csv"));refs.WriteLine("PC,Address,Kind,Count");foreach(var r in t.References)refs.WriteLine($"{r.Key.Pc:X4},{r.Key.Address:X4},{r.Key.Kind},{r.Value}");
                File.WriteAllLines(Path.ChangeExtension(path,"banks.csv"),new[]{"PC,PCBank,Address,Bank,Kind,Count"}.Concat(t.BankReferences.Select(r=>$"{r.Key.Pc:X4},{r.Key.PcBank},{r.Key.Address:X4},{r.Key.Bank},{r.Key.Kind},{r.Value}")));
                File.WriteAllLines(Path.ChangeExtension(path,"trace.csv"),new[]{"PC,Opcode,Mnemonic"}.Concat(t.Recent));Status="Runtime CSV files exported.";
            }}catch(Exception ex){Status=ex.Message;}
        });
    }
    void PrepareRuntime(){if(bus==null)return;
        if(RuntimeEnabled)runtime??=new RuntimeTrace(Memory);
        bus.Runtime=RuntimeEnabled?runtime:null;}
    void ClearRuntime(){runtime=null;
        ClearNativeAnalysis();
        if(bus!=null)bus.Runtime=null;
        RefreshRuntime();}
    void RefreshRuntime()
    {
        if(runtime is not RuntimeTrace t){RuntimeImage=null;
            RuntimeReport="No runtime capture.";}
        else {
            var pixels=new byte[65536*4];
            int changed=0;
            for(int i=0;i<65536;i++){
                byte Intensity(long n)=>n==0?(byte)0:(byte)Math.Min(255,65+Math.Log2(n+1)*24);
                pixels[i*4]=Intensity(t.Reads[i]);
                pixels[i*4+1]=Intensity(t.Executions[i]);
                pixels[i*4+2]=Intensity(t.Writes[i]);
                pixels[i*4+3]=255;
                if(t.Baseline[i]!=Memory[i])changed++;
            }
            RuntimeImage=BitmapSource.Create(256,256,96,96,PixelFormats.Bgra32,null,pixels,1024);
            RuntimeReport=$"Instructions attempted: {t.Executions.Sum():N0} | Reads: {t.Reads.Sum():N0} | Writes: {t.Writes.Sum():N0}\nObserved code bytes: {t.Code.Count(x=>x):N0} | Modified observed code: {t.ModifiedCode.Count(x=>x):N0} | Net changed bytes: {changed:N0}\nReferences: {t.References.Count:N0} | Unrecorded reference events: {t.DroppedReferences:N0}\nAddress-level I/O range accesses (see banks CSV for actual mapping):\n"+string.Join("\n",Enumerable.Range(0xD000,0x1000).Where(i=>t.Reads[i]+t.Writes[i]>0).Select(i=>$"${i:X4} R={t.Reads[i]} W={t.Writes[i]}"))+"\nObserved calls:\n"+string.Join("\n",t.References.Where(r=>r.Key.Kind=="Call").OrderByDescending(r=>r.Value).Take(200).Select(r=>$"${r.Key.Pc:X4} -> ${r.Key.Address:X4} ({r.Value})"));
        }
        Notify(nameof(RuntimeImage));
        Notify(nameof(RuntimeReport));
    }
}
