using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace GameClips {
 // Each worker is isolated in a non-inheritable Windows job. The OS ends its
 // whole process tree when the last handle closes (including GUI crashes).
 public sealed class WorkerLifetime:IDisposable {
  [StructLayout(LayoutKind.Sequential)] struct BasicLimits {
   public long ProcessTime,JobTime;
   public uint Flags;
   public UIntPtr MinWorkingSet,MaxWorkingSet;
   public uint ActiveProcesses;
   public UIntPtr Affinity;
   public uint PriorityClass,SchedulingClass;
  }
  [StructLayout(LayoutKind.Sequential)] struct IoCounters {public ulong ReadOps,WriteOps,OtherOps,ReadBytes,WriteBytes,OtherBytes;}
  [StructLayout(LayoutKind.Sequential)] struct ExtendedLimits {
   public BasicLimits Basic;
   public IoCounters Io;
   public UIntPtr ProcessMemory,JobMemory,PeakProcessMemory,PeakJobMemory;
  }
  [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern SafeFileHandle CreateJobObject(IntPtr attributes,string name);
  [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetInformationJobObject(SafeFileHandle job,int info,ref ExtendedLimits limits,uint size);
  [DllImport("kernel32.dll",SetLastError=true)] static extern bool AssignProcessToJobObject(SafeFileHandle job,IntPtr process);
  [DllImport("kernel32.dll",SetLastError=true)] static extern bool TerminateJobObject(SafeFileHandle job,uint code);
  const uint KillOnClose=0x2000;
  readonly SafeFileHandle job;
  public WorkerLifetime(){
   job=CreateJobObject(IntPtr.Zero,null);
   if(job.IsInvalid){var e=new Win32Exception(Marshal.GetLastWin32Error());job.Dispose();throw e;}
   var limits=new ExtendedLimits();limits.Basic.Flags=KillOnClose;
   if(!SetInformationJobObject(job,9,ref limits,(uint)Marshal.SizeOf(typeof(ExtendedLimits)))){
    var e=new Win32Exception(Marshal.GetLastWin32Error());job.Dispose();throw e;
   }
  }
  public void Attach(Process p){
   try{
    if(p.HasExited||AssignProcessToJobObject(job,p.Handle))return;
    int error=Marshal.GetLastWin32Error();
    if(p.HasExited)return;
    throw new Win32Exception(error,"Не удалось привязать фоновый процесс к ComprClip");
   }catch{
    // Do not continue encoding outside our lifetime protection.
    try{if(!p.HasExited){p.Kill();p.WaitForExit();}}catch{}
    throw;
   }
  }
  public void Stop(Process p){
   try{if(TerminateJobObject(job,1))return;}catch{}
   try{if(!p.HasExited)p.Kill();}catch{}
  }
  public void Dispose(){job.Dispose();}
 }
}
