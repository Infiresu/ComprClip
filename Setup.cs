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
[assembly:AssemblyVersion("0.5.1.0")]
class Setup:Ui {
 static string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","ComprClip");
 static string app=Path.Combine(root,"app");
 static string link=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"ComprClip.lnk");
 const string key=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\ComprClip";
 [STAThread] static void Main(string[] args){
  try{
   // Old updaters may start us with the installed application as the working directory.
   // Release that directory before attempting to rename it.
   Directory.SetCurrentDirectory(Path.GetTempPath());
   new Application().Run(new Setup(args));
  }catch(Exception e){MessageBox.Show(e.ToString(),"ComprClip");}
 }
 bool running;
 Setup(string[] args){
  Width=535;SizeToContent=SizeToContent.Height;ResizeMode=ResizeMode.NoResize;Title="ComprClip 0.5.1";
  var panel=new StackPanel{Margin=new Thickness(34,16,34,34)};Content=panel;
  var head=new DockPanel{Background=Paint("Transparent"),Height=76};panel.Children.Add(head);
  var close=Btn("✕",Close);close.VerticalAlignment=VerticalAlignment.Top;close.Margin=new Thickness(0);
  DockPanel.SetDock(close,Dock.Right);head.Children.Add(close);
  Caption(92,close);
  head.Children.Add(new Image{Source=Icon,Width=72,Height=72});
  head.Children.Add(new TextBlock{Text="ComprClip",FontSize=32,FontWeight=FontWeights.SemiBold,Margin=new Thickness(16,0,0,0),VerticalAlignment=VerticalAlignment.Center});
  var message=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,22,0,18),Foreground=Paint("#DADBE9"),LineHeight=23};panel.Children.Add(message);
#if REMOVE
  string label="Удалить";
  message.Text="Удалить ComprClip? Клипы, очередь, настройки и системные кодеки сохранятся.";
#else
  string label="Установить";
  message.Text="Версия 0.5.1    /    Windows x64    /    NVIDIA NVENC\n\nFFmpeg входит в комплект. Ярлык появится в меню «Пуск».\n"+app;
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
   if(running)return;running=true;actions.IsEnabled=false;close.IsEnabled=false;
   var anim=new System.Windows.Media.Animation.DoubleAnimation(0,track.ActualWidth,TimeSpan.FromSeconds(1.2)){AutoReverse=true,RepeatBehavior=System.Windows.Media.Animation.RepeatBehavior.Forever};
   pulse.BeginAnimation(WidthProperty,anim);
   try{
#if REMOVE
    message.Text="Удаление ComprClip…";
#else
    launch.IsEnabled=store.IsEnabled=false;message.Text="Устанавливаем ComprClip и FFmpeg…";
#endif
    await Task.Run(()=>Install(args,text=>Dispatcher.BeginInvoke(new Action(()=>message.Text=text))));
    pulse.BeginAnimation(WidthProperty,null);pulse.Width=track.ActualWidth;message.Text="Готово";
    await Task.Delay(480);
#if !REMOVE
    if(launch.IsChecked==true)Process.Start(new ProcessStartInfo(Path.Combine(app,"ComprClip.exe")){WorkingDirectory=Path.GetTempPath()});
    if(store.IsChecked==true)try{Process.Start(new ProcessStartInfo("https://apps.microsoft.com/detail/9nmzlz57r3t7"){UseShellExecute=true});}catch(Exception ex){InstallFiles.Log(ex.ToString());}
#endif
    running=false;Close();
   }catch(Exception ex){
    InstallFiles.Log(ex.ToString());running=false;pulse.BeginAnimation(WidthProperty,null);pulse.Width=0;
    message.Text=ex.Message;actions.IsEnabled=true;close.IsEnabled=true;go.Content="Повторить";back.Content="Закрыть";
#if !REMOVE
    launch.IsEnabled=store.IsEnabled=true;
#endif
   }
  };
  if(args.Length==2&&args[0]=="/update")ContentRendered+=(s,e)=>go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
 }
 static void Install(string[] args,Action<string> status){
   InstallFiles.WaitForParent(args,status);
   using(var guard=new Mutex(false,@"Local\ComprClip")){
    status("Ожидаем закрытия программы…");
    bool acquired;
    try{acquired=guard.WaitOne(30000);}catch(AbandonedMutexException){acquired=true;}
    if(!acquired)throw new IOException("Закройте ComprClip и нажмите «Повторить».");
    try{
    InstallFiles.WaitForWorkers(app,status);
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
    using(var data=Assembly.GetExecutingAssembly().GetManifestResourceStream("payload"))InstallFiles.Replace(app,data,status);
    string exe=Path.Combine(app,"ComprClip.exe");
    using(var reg=Registry.CurrentUser.CreateSubKey(key)){
     reg.SetValue("DisplayName","ComprClip");reg.SetValue("DisplayVersion","0.5.1");
     reg.SetValue("DisplayIcon",exe);reg.SetValue("InstallLocation",app);
     reg.SetValue("UninstallString","\""+Path.Combine(app,"Uninstall.exe")+"\"");
    }
    Directory.CreateDirectory(Path.GetDirectoryName(link));
    dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
    dynamic shortcut=shell.CreateShortcut(link);shortcut.TargetPath=exe;shortcut.WorkingDirectory=app;shortcut.IconLocation=exe+",0";shortcut.Save();
#endif
    }finally{guard.ReleaseMutex();}
   }
 }
}