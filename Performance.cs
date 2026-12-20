using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace GameClips {
 public enum WorkMode { Maximum, Balanced, Gaming, IdleOnly }
 public static class PerformancePolicy {
  public static readonly string[] Names={"Максимальная производительность","Сбалансированный","Игровой","Только в простое"};
  public static WorkMode Effective(WorkMode configured,bool automatic,bool game){
   return configured!=WorkMode.IdleOnly&&automatic&&game?WorkMode.Gaming:configured;
  }
  public static bool Waiting(WorkMode mode,bool game,uint idleMs){return mode==WorkMode.IdleOnly&&(game||idleMs<120000);}
  public static int SpeedGroup(WorkMode mode){return mode==WorkMode.IdleOnly?0:(int)mode;}
  // Readrate is an input option which cannot change on a running FFmpeg instance.
  // Switching either direction requires a new process; idle wait also cancels it.
  public static bool NeedsRestart(WorkMode attempt,WorkMode requested,bool waiting){return waiting||SpeedGroup(attempt)!=SpeedGroup(requested);}
  public static int Rate(WorkMode mode){return mode==WorkMode.Balanced?2:mode==WorkMode.Gaming?1:0;}
  public static List<string> PaceArgs(IEnumerable<string> args,WorkMode mode){
   var result=args.ToList();int rate=Rate(mode),input=result.IndexOf("-i");
   if(rate>0&&input>=0)result.InsertRange(input,new[]{"-readrate",rate.ToString(System.Globalization.CultureInfo.InvariantCulture)});
   return result;
  }
  public static string[] GameNames(string value){
   return (value??"").Split(new[]{';','\r','\n'},StringSplitOptions.RemoveEmptyEntries)
    .Select(x=>x.Trim().Trim('"')).Select(x=>{try{return Path.GetFileName(x);}catch{return "";}})
    .Where(x=>!String.IsNullOrWhiteSpace(x)).Select(x=>x.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)?x.Substring(0,x.Length-4):x)
    .Where(x=>x.Length>0&&x.Length<=255&&x.IndexOfAny(Path.GetInvalidFileNameChars())<0)
    .Distinct(StringComparer.OrdinalIgnoreCase).Take(128).ToArray();
  }
  [ThreadStatic] static WorkMode current;
  public static WorkMode Current {get{return current;}}
  public static IDisposable Enter(WorkMode mode){return new Scope(mode);}
  sealed class Scope:IDisposable {
   readonly WorkMode previous;readonly ThreadPriority priority;readonly bool background;
   public Scope(WorkMode mode){
    previous=current;current=mode;priority=Thread.CurrentThread.Priority;
    if(Rate(mode)>0){
     try{Thread.CurrentThread.Priority=ThreadPriority.BelowNormal;}catch{}
     if(mode==WorkMode.Gaming)try{background=SetThreadPriority(GetCurrentThread(),0x10000);}catch{}
    }
   }
   public void Dispose(){
    if(background)try{SetThreadPriority(GetCurrentThread(),0x20000);}catch{}
    try{Thread.CurrentThread.Priority=priority;}catch{}current=previous;
   }
  }
  [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
  [DllImport("kernel32.dll")] static extern bool SetThreadPriority(IntPtr thread,int priority);
  public static void ApplyPriority(Process process){
   try{if(current==WorkMode.Gaming)process.PriorityClass=ProcessPriorityClass.Idle;
    else if(current==WorkMode.Balanced)process.PriorityClass=ProcessPriorityClass.BelowNormal;
    else process.PriorityClass=ProcessPriorityClass.Normal;}catch{}
  }
 }
 public sealed class ActivitySample {
  public bool Game; public uint Idle; public int GamePid; public long GameStarted;
 }
 // Only local Windows session information; no network requests or game injection.
 public static class GameMonitor {
  [StructLayout(LayoutKind.Sequential)] struct LastInput {public uint size,time;}
  [StructLayout(LayoutKind.Sequential)] struct Rect {public int left,top,right,bottom;}
  [StructLayout(LayoutKind.Sequential)] struct MonitorInfo {public int size;public Rect monitor,work;public uint flags;}
  [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput info);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window,out Rect rect);
  [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr window);
  [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window,uint flags);
  [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr monitor,ref MonitorInfo info);
  static readonly HashSet<string> NotGames=new HashSet<string>(new[]{"ComprClip","ffmpeg","ffprobe","ffplay","conhost","OpenConsole","explorer","dwm","SearchHost","ShellExperienceHost","StartMenuExperienceHost","chrome","msedge","firefox","opera","opera_gx","browser","brave","vivaldi","vlc","mpv","wmplayer","Video.UI","ApplicationFrameHost","Photos","Microsoft.Photos","obs64","discord","steam","steamwebhelper","EpicGamesLauncher","Cavey","Cavey Player"},StringComparer.OrdinalIgnoreCase);
  public static ActivitySample Sample(string[] names,int previousPid=0,long previousStarted=0){
   var result=new ActivitySample();
   try{
    var input=new LastInput{size=(uint)Marshal.SizeOf(typeof(LastInput))};
    if(GetLastInputInfo(ref input))result.Idle=unchecked((uint)Environment.TickCount-input.time);
   }catch{}
   try{
    if(names.Length>0){
     var wanted=new HashSet<string>(names,StringComparer.OrdinalIgnoreCase);
     int session;using(var current=Process.GetCurrentProcess())session=current.SessionId;
     foreach(var p in Process.GetProcesses()){
      using(p)try{if(!result.Game&&wanted.Contains(p.ProcessName)&&p.SessionId==session)result.Game=true;}catch{}
     }
    }
    if(result.Game)return result;
    if(previousPid>0&&previousStarted>0)try{
     using(var previous=Process.GetProcessById(previousPid)){
      if(!previous.HasExited&&previous.StartTime.Ticks==previousStarted){result.Game=true;result.GamePid=previousPid;result.GameStarted=previousStarted;return result;}
     }
    }catch{}
    var window=GetForegroundWindow();uint pid;if(window==IntPtr.Zero||GetWindowThreadProcessId(window,out pid)==0||pid==0)return result;
    using(var p=Process.GetProcessById((int)pid)){
     if(NotGames.Contains(p.ProcessName))return result;
     try{
      string file=p.MainModule.FileName;
      if(file.IndexOf(@"\steamapps\common\",StringComparison.OrdinalIgnoreCase)>=0||file.IndexOf(@"\Epic Games\",StringComparison.OrdinalIgnoreCase)>=0){result.Game=true;result.GamePid=p.Id;result.GameStarted=p.StartTime.Ticks;return result;}
     }catch{}
     Rect rect;var info=new MonitorInfo{size=Marshal.SizeOf(typeof(MonitorInfo))};
     if(!IsZoomed(window)&&GetWindowRect(window,out rect)&&GetMonitorInfo(MonitorFromWindow(window,2),ref info)){
      var m=info.monitor;result.Game=Math.Abs(rect.left-m.left)<=8&&Math.Abs(rect.top-m.top)<=8&&Math.Abs(rect.right-m.right)<=8&&Math.Abs(rect.bottom-m.bottom)<=8;
     }
     if(result.Game){result.GamePid=p.Id;result.GameStarted=p.StartTime.Ticks;}
    }
   }catch{}
   return result;
  }
 }
}
