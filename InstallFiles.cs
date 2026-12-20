using System;
using System.IO;
using System.IO.Compression;
using System.Diagnostics;
using System.Threading;
using System.Linq;
using System.Collections.Generic;

namespace GameClips {
 internal static class InstallFiles {
  internal static void Log(string text){
   try{
    string dir=Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ComprClip")).FullName;
    File.AppendAllText(Path.Combine(dir,"installer.log"),DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+" "+text+Environment.NewLine);
   }catch{}
  }
  internal static bool IsInside(string path,string folder){
   return Path.GetFullPath(path).StartsWith(Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
  }
  static string SafePath(string folder,string relative){
   string path=Path.GetFullPath(Path.Combine(folder,relative));
   if(!IsInside(path,folder))throw new InvalidDataException("Недопустимый путь: "+relative);
   return path;
  }
  static string[] Manifest(string folder){
   string manifest=Path.Combine(folder,"installed.txt");
   if(!File.Exists(manifest))throw new IOException("Папка не принадлежит установщику ComprClip: "+folder);
   return File.ReadAllLines(manifest).Where(x=>!String.IsNullOrWhiteSpace(x)).Select(x=>SafePath(folder,x)).Concat(new[]{manifest}).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
  }
  internal static void RemoveTracked(string folder,string except=null){
   var paths=Manifest(folder);var dirs=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   foreach(var path in paths){
    if(except!=null&&(path.Equals(except,StringComparison.OrdinalIgnoreCase)||path.Equals(Path.Combine(folder,"installed.txt"),StringComparison.OrdinalIgnoreCase)))continue;
    if(File.Exists(path))File.Delete(path);
    for(string dir=Path.GetDirectoryName(path);dir!=null&&IsInside(dir,folder);dir=Path.GetDirectoryName(dir))dirs.Add(dir);
   }
   foreach(var dir in dirs.OrderByDescending(x=>x.Length))
    try{if(Directory.Exists(dir))Directory.Delete(dir);}catch(IOException){}
   if(except==null)try{Directory.Delete(folder);}catch(IOException){}
  }
  internal static void WaitForParent(string[] args,Action<string> status){
   int id;
   if(args.Length!=2||args[0]!="/update"||!Int32.TryParse(args[1],out id)||id<=0)return;
   try{
    using(var parent=Process.GetProcessById(id)){
     if(parent.ProcessName.Equals("ComprClip",StringComparison.OrdinalIgnoreCase)){
      status("Ожидаем закрытия ComprClip…");
      if(!parent.WaitForExit(30000))throw new IOException("Закройте ComprClip из панели задач, затем нажмите «Повторить».");
     }
    }
   }catch(ArgumentException){}catch(InvalidOperationException){}
  }
  internal static void WaitForWorkers(string folder,Action<string> status,int timeout=30000){
   var elapsed=Stopwatch.StartNew();
   while(true){
    var running=new List<string>();
    foreach(var name in new[]{"ComprClip","ffmpeg","ffprobe","ffplay"})
     foreach(var p in Process.GetProcessesByName(name)){
      using(p){
       try{if(IsInside(p.MainModule.FileName,folder)&&!p.HasExited)running.Add(p.MainModule.FileName+" (PID "+p.Id+")");}
       catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
      }
     }
    if(running.Count==0)return;
    if(elapsed.ElapsedMilliseconds>=timeout)throw new IOException("Закройте следующие процессы и нажмите «Повторить»:\n"+String.Join("\n",running));
    status("Ожидаем завершения ComprClip и FFmpeg…");Thread.Sleep(250);
   }
  }
  static void Retry(Action act,string path,Action<string> status,int timeout){
   var elapsed=Stopwatch.StartNew();
   while(true){
    try{act();return;}
    catch(Exception e){
     if(!(e is IOException)&&!(e is UnauthorizedAccessException))throw;
     if(elapsed.ElapsedMilliseconds>=timeout)throw new IOException("Не удалось получить доступ:\n"+path+"\n"+e.Message+"\nЗакройте окно программы, просмотр видео и проводник, если он удерживает эту папку. Нажмите «Повторить».",e);
     status("Ожидаем освобождения файлов…");Thread.Sleep(250);
    }
   }
  }
  internal static void Replace(string folder,Stream payload,Action<string> status,int timeout=15000,Action<double> progress=null){
   string root=Path.GetDirectoryName(folder);
   Directory.CreateDirectory(root);
   string stage=Path.Combine(root,Guid.NewGuid().ToString("N")),prev=stage+".old";
   Directory.CreateDirectory(stage);
   try{
    status("Распаковываем ComprClip и FFmpeg…");
    using(var zip=new ZipArchive(payload,ZipArchiveMode.Read,true))
    using(var list=new StreamWriter(Path.Combine(stage,"installed.txt"))){
     long total=zip.Entries.Where(x=>x.Name!="").Sum(x=>x.Length),done=0;
     byte[] buffer=new byte[256*1024];var clock=Stopwatch.StartNew();
     foreach(var entry in zip.Entries){
      if(entry.Name=="")continue;
      string dst=SafePath(stage,entry.FullName);
      Directory.CreateDirectory(Path.GetDirectoryName(dst));
      using(var input=entry.Open())using(var output=File.Create(dst)){
       int count;while((count=input.Read(buffer,0,buffer.Length))>0){
        output.Write(buffer,0,count);done+=count;
        if(progress!=null&&clock.ElapsedMilliseconds>=80){progress(5+80.0*done/Math.Max(1L,total));clock.Restart();}
       }
      }
      list.WriteLine(entry.FullName);
     }
    }
    if(progress!=null)progress(85);
    if(Directory.Exists(folder)){
     var paths=Manifest(folder);
     foreach(var path in paths){
      if(!File.Exists(path))continue;
      Retry(()=>{using(var f=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){}},path,status,timeout);
     }
     if(progress!=null)progress(92);status("Обновляем файлы программы…");
     Retry(()=>Directory.Move(folder,prev),folder,status,timeout);
    }
    try{Retry(()=>Directory.Move(stage,folder),folder,status,timeout);}
    catch(Exception installError){
     if(Directory.Exists(prev)){
      try{Directory.Move(prev,folder);}
      catch(Exception rollbackError){throw new IOException("Не удалось вернуть предыдущую установку. Она сохранена в:\n"+prev+"\n"+rollbackError.Message,installError);}
     }
     throw;
    }
    if(progress!=null)progress(97);
    if(Directory.Exists(prev)){
     // Installation is already committed. Old files may still be locked by antivirus.
     // A cleanup error must not report the new installation as failed.
     try{
      RemoveTracked(prev);
     }catch(Exception e){Log("Не удалось очистить предыдущую установку "+prev+": "+e);}
    }
   }finally{
    try{if(Directory.Exists(stage))Directory.Delete(stage,true);}
    catch(Exception e){Log("Не удалось очистить временную папку "+stage+": "+e);}
   }
  }
 }
}
