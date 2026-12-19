using System;
using System.IO;
using System.IO.Compression;
using System.Diagnostics;
using System.Reflection;
using System.Windows.Forms;
using System.Threading;
using Microsoft.Win32;
[assembly:AssemblyVersion("0.4.0.0")]
class Setup {
 static string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","ComprClip");
 static string app=Path.Combine(root,"app");
 static string link=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"ComprClip.lnk");
 const string key=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\ComprClip";
 static bool Ask(string text){return MessageBox.Show(text,"ComprClip 0.4.0",MessageBoxButtons.YesNo,MessageBoxIcon.Question)==DialogResult.Yes;}
 [STAThread] static void Main(string[] args){
  try{
   bool update=args.Length==2&&args[0]=="/update";
   if(update){try{if(!Process.GetProcessById(int.Parse(args[1])).WaitForExit(30000))throw new Exception("Закройте ComprClip.");}catch(ArgumentException){}}
   bool fresh;
   using(var guard=new Mutex(true,@"Local\ComprClip",out fresh)){
    if(!fresh)throw new Exception("Закройте ComprClip перед установкой или удалением.");
#if REMOVE
    if(!Ask("Удалить ComprClip? Очередь, настройки, клипы и системный кодек сохранятся."))return;
    if(File.Exists(link))File.Delete(link);
    Registry.CurrentUser.DeleteSubKeyTree(key,false);
    if(File.Exists(Path.Combine(app,"installed.txt"))){
     foreach(var p in File.ReadAllLines(Path.Combine(app,"installed.txt"))){
      string path=Path.GetFullPath(Path.Combine(app,p));
      if(path.StartsWith(app+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)&&File.Exists(path)&&path!=Application.ExecutablePath)File.Delete(path);
     }
    }
    Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"),"/d /c timeout /t 2 /nobreak >nul & del /q Uninstall.exe installed.txt & rd bin fonts & cd .. & rd app"){WorkingDirectory=app,UseShellExecute=false,CreateNoWindow=true});
    return;
#else
    if(!update&&!Ask("Установить ComprClip и FFmpeg для текущего пользователя?\n\n"+app+"\n\nЯрлык появится в меню «Пуск»."))return;
    Directory.CreateDirectory(root);
    string stage=Path.Combine(root,Guid.NewGuid().ToString("N")),prev=stage+".old";
    Directory.CreateDirectory(stage);
    try{
     using(var data=Assembly.GetExecutingAssembly().GetManifestResourceStream("payload"))
     using(var zip=new ZipArchive(data,ZipArchiveMode.Read))
     using(var list=new StreamWriter(Path.Combine(stage,"installed.txt"))){
      foreach(var entry in zip.Entries){
       if(entry.Name=="")continue;
       string dst=Path.GetFullPath(Path.Combine(stage,entry.FullName));
       if(!dst.StartsWith(stage+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
       Directory.CreateDirectory(Path.GetDirectoryName(dst));
       using(var input=entry.Open())using(var output=File.Create(dst))input.CopyTo(output);
       list.WriteLine(entry.FullName);
      }
     }
     if(Directory.Exists(app)){
      if(!File.Exists(Path.Combine(app,"installed.txt")))throw new Exception("Папка уже занята: "+app);
      Directory.Move(app,prev);
     }
     try{Directory.Move(stage,app);}catch{if(Directory.Exists(prev))Directory.Move(prev,app);throw;}
     if(Directory.Exists(prev)){
      foreach(string p in File.ReadAllLines(Path.Combine(prev,"installed.txt"))){
       string path=Path.GetFullPath(Path.Combine(prev,p));
       if(path.StartsWith(prev+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)&&File.Exists(path))File.Delete(path);
      }
      File.Delete(Path.Combine(prev,"installed.txt"));
      foreach(string dir in new[]{"bin","fonts",""})try{Directory.Delete(Path.Combine(prev,dir));}catch(IOException){}
     }
    }finally{if(Directory.Exists(stage))Directory.Delete(stage,true);}
    string exe=Path.Combine(app,"ComprClip.exe");
    using(var reg=Registry.CurrentUser.CreateSubKey(key)){
     reg.SetValue("DisplayName","ComprClip");reg.SetValue("DisplayVersion","0.4.0");
     reg.SetValue("DisplayIcon",exe);reg.SetValue("InstallLocation",app);
     reg.SetValue("UninstallString","\""+Path.Combine(app,"Uninstall.exe")+"\"");
    }
    dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
    dynamic shortcut=shell.CreateShortcut(link);shortcut.TargetPath=exe;shortcut.WorkingDirectory=app;shortcut.IconLocation=exe+",0";shortcut.Save();
    if(!update&&Ask("Открыть страницу HEVC Video Extensions в Microsoft Store? Для сжатия достаточно FFmpeg и NVENC.")){
     try{Process.Start(new ProcessStartInfo("https://apps.microsoft.com/detail/9nmzlz57r3t7"){UseShellExecute=true});}catch(Exception e){MessageBox.Show(e.Message);}
    }
#endif
   }
#if !REMOVE
   Process.Start(Path.Combine(app,"ComprClip.exe"));
#endif
  }catch(Exception e){MessageBox.Show(e.Message,"ComprClip",MessageBoxButtons.OK,MessageBoxIcon.Error);}
 }
}
