using JollyC64GameAnalyser.Core.Bus;
using System.Windows.Input;
using JollyC64GameAnalyser.Commands;
using JollyC64GameAnalyser.Core.Debugging;
namespace JollyC64GameAnalyser.ViewModels;
public sealed partial class MainViewModel
{
    AnalysisBus? bus;
    DebugSession? session;
    CancellationTokenSource? cancellation;
    public bool IsRunning {get;
        private set;}
    public string BreakAddress {get;
        set;}="0820";
    public string ReadAddress {get;
        set;}="";
    public string WriteAddress {get;
        set;}="";
    public string Registers {get;
        set;}="00 00 00 FD 24";
    public string StackText {get;
        private set;}="";
    public string TraceText {get;
        private set;}="";
    public string BreakpointsText {get;
        private set;}="";
    public bool TraceEnabled {get;
        set;}
    public ICommand RunCommand {get;
        private set;}=null!;
    public ICommand PauseCommand {get;
        private set;}=null!;
    public ICommand OverCommand {get;
        private set;}=null!;
    public ICommand OutCommand {get;
        private set;}=null!;
    public ICommand BreakCommand {get;
        private set;}=null!;
    public ICommand RegistersCommand {get;
        private set;}=null!;
    static ushort Parse(string s)=>Convert.ToUInt16(s.Trim().TrimStart('$'),16);
    static ushort? Optional(string s)=>string.IsNullOrWhiteSpace(s)?null:Parse(s);
    void InitialiseDebugger()
    {
        RunCommand=new RelayCommand(()=>ExecuteDebug(10000000));
        PauseCommand=new RelayCommand(()=>cancellation?.Cancel());
        OverCommand=new RelayCommand(()=>{if(IsRunning||cpu==null)return;if(bus?.Peek(cpu.PC)==0x20)ExecuteDebug(1000000,false,unchecked((ushort)(cpu.PC+3)));else ExecuteDebug(1,true);});
        OutCommand=new RelayCommand(()=>{if(IsRunning||cpu==null)return;ushort target=unchecked((ushort)(1+Memory[0x100|(byte)(cpu.SP+1)]+256*Memory[0x100|(byte)(cpu.SP+2)]));ExecuteDebug(1000000,false,target);});
        BreakCommand=new RelayCommand(()=>{if(IsRunning||session==null)return;try{var a=Parse(BreakAddress);if(!session.Breakpoints.Add(a))session.Breakpoints.Remove(a);RefreshDebugger();}catch(Exception ex){Status=ex.Message;}});
        RegistersCommand=new RelayCommand(()=>{if(IsRunning||cpu==null)return;try{var r=Registers.Split(' ',StringSplitOptions.RemoveEmptyEntries).Select(x=>Convert.ToByte(x,16)).ToArray();if(r.Length!=5)throw new FormatException("Enter A X Y SP P as five hex bytes.");cpu.A=r[0];cpu.X=r[1];cpu.Y=r[2];cpu.SP=r[3];cpu.P=(byte)(r[4]|0x20);cpu.PC=Parse(CpuAddress);RefreshCpu();RefreshDebugger();}catch(Exception ex){Status=ex.Message;}});
    }
    async void ExecuteDebug(int limit,bool single=false,ushort? target=null)
    {
        if(IsRunning)return;
        if(session==null||bus==null){Status="Set CPU PC first.";
            return;}
        try{
            PrepareRuntime();
            bus.ReadWatch=Optional(ReadAddress);
            bus.WriteWatch=Optional(WriteAddress);
            session.TraceEnabled=TraceEnabled;
            using var cts=new CancellationTokenSource();
            cancellation=cts;
            IsRunning=true;
            Notify(nameof(IsRunning));
            var active=session;
            var reason=await Task.Run(()=>active.Execute(limit,cts.Token,target,single));
            RefreshCpu();
            RefreshDebugger();
            Disassembly.Navigate(cpu!.PC);
            Status=reason+" | "+Status;
        }catch(Exception ex){Status=ex.Message;}
        finally{cancellation=null;
            IsRunning=false;
            Notify(nameof(IsRunning));
            RefreshRuntime();}
    }
    void RefreshDebugger()
    {
        if(cpu==null||session==null)return;
        Registers=$"{cpu.A:X2} {cpu.X:X2} {cpu.Y:X2} {cpu.SP:X2} {cpu.P:X2}";
        CpuAddress=cpu.PC.ToString("X4");
        StackText=string.Join(Environment.NewLine,Enumerable.Range(cpu.SP+1,255-cpu.SP).Select(i=>$"${0x100+i:X4}  {Memory[0x100+i]:X2}"));
        TraceText=string.Join(Environment.NewLine,session.Trace);
        BreakpointsText=string.Join(", ",session.Breakpoints.Order().Select(a=>$"${a:X4}"));
        Notify(nameof(Registers));
        Notify(nameof(CpuAddress));
        Notify(nameof(StackText));
        Notify(nameof(TraceText));
        Notify(nameof(BreakpointsText));
    }
}
