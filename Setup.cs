using System;
using System.IO;
using System.IO.Compression;
using System.Diagnostics;
using System.Reflection;
using GameClips;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;
using System.Threading;
using Microsoft.Win32;
[assembly:AssemblyVersion("0.5.0.0")]
class Setup:Ui {
 static string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","ComprClip");
 static string app=Path.Combine(root,"app");
 static string link=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"ComprClip.lnk");
 const string key=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\ComprClip";
 [STAThread] static void Main(string[] args){
  try{new Application().Run(new Setup(args));}catch(Exception e){MessageBox.Show(e.ToString(),"ComprClip");}
 }
 bool running;
 Setup(string[] args){
  Width=535;SizeToContent=SizeToContent.Height;ResizeMode=ResizeMode.NoResize;Title="ComprClip 0.5.0";
  var panel=new StackPanel{Margin=new Thickness(34)};Content=panel;
  var head=new DockPanel{Background=Paint("Transparent")};panel.Children.Add(head);Drag(head);
  head.Children.Add(new Image{Source=Icon,Width=72,Height=72});
  head.Children.Add(new TextBlock{Text="ComprClip",FontSize=32,FontWeight=FontWeights.SemiBold,Margin=new Thickness(16,0,0,0),VerticalAlignment=VerticalAlignment.Center});
  var message=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,22,0,18),Foreground=Paint("#DADBE9"),LineHeight=23};panel.Children.Add(message);
#if REMOVE
  string label="Удалить";
  message.Text="Удалить ComprClip? Клипы, очередь, настройки и системные кодеки сохранятся.";
#else
  string label="Установить";
  message.Text="Версия 0.5.0    /    Windows x64    /    NVIDIA NVENC\n\nFFmpeg входит в комплект. Ярлык появится в меню «Пуск».\n"+app;
  var launch=new CheckBox{Content="Запустить после установки",IsChecked=true,Foreground=Paint("White"),Margin=new Thickness(0,0,0,13)};
  var store=new CheckBox{Content="Открыть HEVC в Microsoft Store для системного плеера",Foreground=Paint("White")};
  panel.Children.Add(launch);panel.Children.Add(store);
#endif
  var track=new Border{Background=Paint("#22FFFFFF"),CornerRadius=new CornerRadius(3),Height=5,Margin=new Thickness(0,22,0,22)};
  var pulse=new Border{Width=0,HorizontalAlignment=HorizontalAlignment.Left,Background=Paint("#FFDA62"),CornerRadius=new CornerRadius(3)};track.Child=pulse;panel.Children.Add(track);
  var actions=new StackPanel{Orientation=Orientation.Horizontal};panel.Children.Add(actions);
  var go=Btn(label,()=>{},true);var back=Btn("Отмена",Close);actions.Children.Add(go);actions.Children.Add(back);
  Closing+=(s,e)=>e.Cancel=running;
  go.Click+=async(s,e)=>{
   running=true;actions.IsEnabled=false;
   var anim=new System.Windows.Media.Animation.DoubleAnimation(0,track.ActualWidth,TimeSpan.FromSeconds(1.2)){AutoReverse=true,RepeatBehavior=System.Windows.Media.Animation.RepeatBehavior.Forever};
   pulse.BeginAnimation(WidthProperty,anim);
   try{
#if REMOVE
    message.Text="Удаление ComprClip…";
#else
    launch.IsEnabled=store.IsEnabled=false;message.Text="Устанавливаем ComprClip и FFmpeg…";
#endif
    await Task.Run(()=>Install(args));
    pulse.BeginAnimation(WidthProperty,null);pulse.Width=track.ActualWidth;message.Text="Готово";
    await Task.Delay(480);
#if !REMOVE
    if(launch.IsChecked==true)Process.Start(Path.Combine(app,"ComprClip.exe"));
    if(store.IsChecked==true)Process.Start(new ProcessStartInfo("https://apps.microsoft.com/detail/9nmzlz57r3t7"){UseShellExecute=true});
#endif
    running=false;Close();
   }catch(Exception ex){running=false;pulse.BeginAnimation(WidthProperty,null);message.Text=ex.Message;actions.IsEnabled=true;back.Content="Закрыть";}
  };
  if(args.Length==2&&args[0]=="/update")ContentRendered+=(s,e)=>go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
 }
 static void Install(string[] args){
   bool update=args.Length==2&&args[0]=="/update";
   if(update){try{if(!Process.GetProcessById(int.Parse(args[1])).WaitForExit(30000))throw new Exception("Закройте ComprClip.");}catch(ArgumentException){}}
   bool fresh;
   using(var guard=new Mutex(true,@"Local\ComprClip",out fresh)){
    if(!fresh)throw new Exception("Закройте ComprClip перед установкой или удалением.");
#if REMOVE
    if(File.Exists(link))File.Delete(link);
    Registry.CurrentUser.DeleteSubKeyTree(key,false);
    if(File.Exists(Path.Combine(app,"installed.txt"))){
     foreach(var p in File.ReadAllLines(Path.Combine(app,"installed.txt"))){
      string path=Path.GetFullPath(Path.Combine(app,p));
      if(path.StartsWith(app+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)&&File.Exists(path)&&path!=Assembly.GetExecutingAssembly().Location)File.Delete(path);
     }
    }
    Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"),"/d /c timeout /t 2 /nobreak >nul & del /q Uninstall.exe installed.txt & rd bin fonts & cd .. & rd app"){WorkingDirectory=app,UseShellExecute=false,CreateNoWindow=true});
    return;
#else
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
     reg.SetValue("DisplayName","ComprClip");reg.SetValue("DisplayVersion","0.5.0");
     reg.SetValue("DisplayIcon",exe);reg.SetValue("InstallLocation",app);
     reg.SetValue("UninstallString","\""+Path.Combine(app,"Uninstall.exe")+"\"");
    }
    dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
    dynamic shortcut=shell.CreateShortcut(link);shortcut.TargetPath=exe;shortcut.WorkingDirectory=app;shortcut.IconLocation=exe+",0";shortcut.Save();
#endif
   }
 }
}