using System.IO;
using System.Windows.Input;
using JollyC64GameAnalyser.Commands;
using JollyC64GameAnalyser.Core.Unpacking;
using JollyC64GameAnalyser.Services;
namespace JollyC64GameAnalyser.ViewModels;
public sealed partial class MainViewModel
{
    byte[]? beforeUnpack, afterUnpack;
    public string UnpackEntry {get;
        set;}="0820";
    public string UnpackStop {get;
        set;}="";
    public string UnpackLimit {get;
        set;}="3000000";
    public bool ContinueUnpack {get;
        set;}
    public string UnpackReport {get;
        private set;}="Load a PRG, verify the entry address, then run. A stop address is recommended.";
    public ICommand UnpackCommand {get;
        private set;}=null!;
    public ICommand SaveBeforeCommand {get;
        private set;}=null!;
    public ICommand SaveAfterCommand {get;
        private set;}=null!;
    void InitialiseUnpacking(DialogService dialogs)
    {
        UnpackCommand=new RelayCommand(RunUnpack);
        SaveBeforeCommand=new RelayCommand(()=>SaveSnapshot(beforeUnpack,"before.bin"));
        SaveAfterCommand=new RelayCommand(()=>SaveSnapshot(afterUnpack,"after.bin"));
        void SaveSnapshot(byte[]? data,string name)
        {
            if(IsRunning||data==null)return;
            try {if(dialogs.Save("Binary (*.bin)|*.bin",name) is string path)File.WriteAllBytes(path,data);}
            catch(Exception ex){Status=ex.Message;}
        }
    }
    async void RunUnpack()
    {
        if(IsRunning)return;
        try
        {
            int limit=int.Parse(UnpackLimit);
            if(limit<1||limit>100000000)throw new ArgumentOutOfRangeException(nameof(limit),"Use 1–100,000,000 instructions.");
            var stop=Optional(UnpackStop);
            if(!ContinueUnpack)StartCpu(Parse(UnpackEntry));
            var active=cpu??throw new InvalidOperationException("Initialise CPU first.");
            PrepareRuntime();
            beforeUnpack=(byte[])Memory.Clone();
             afterUnpack=null;
            using var cts=new CancellationTokenSource();
             cancellation=cts;
             IsRunning=true;
            Notify(nameof(IsRunning));
            string reason;
            try {reason=await Task.Run(()=>ExecutableUnpacker.Run(active,bus!,limit,stop,cts.Token));}
            catch(Exception ex){reason="Execution error: "+ex.Message;}
            afterUnpack=(byte[])Memory.Clone();
            UnpackReport=$"{reason}\nPC=${active.PC:X4}\n"+ExecutableUnpacker.Compare(beforeUnpack,afterUnpack);
            Notify(nameof(UnpackReport));
            RefreshCpu();
            RefreshDebugger();
            Disassembly.Navigate(active.PC);
            Status=reason;
        }
        catch(Exception ex){Status=ex.Message;}
        finally{cancellation=null;
            IsRunning=false;
            Notify(nameof(IsRunning));
            RefreshRuntime();}
    }
}
