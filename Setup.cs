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
[assembly:AssemblyVersion("0.7.7.0")]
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
  bool updating=args.Length==2&&args[0]=="/update";
  Width=535;SizeToContent=SizeToContent.Height;ResizeMode=ResizeMode.NoResize;Title="ComprClip 0.7.7";
  var panel=new StackPanel{Margin=new Thickness(34,16,34,34)};Content=panel;
  var head=new DockPanel{Background=Paint("Transparent"),Height=76};panel.Children.Add(head);
  var close=Btn("✕",Close);close.VerticalAlignment=VerticalAlignment.Top;close.Margin=new Thickness(0);
  DockPanel.SetDock(close,Dock.Right);head.Children.Add(close);
  Caption(92,close);
  head.Children.Add(new Image{Source=Icon,Width=72,Height=72});
  head.Children.Add(new TextBlock{Text="ComprClip",FontSize=32,FontWeight=FontWeights.SemiBold,Margin=new Thickness(16,0,0,0),VerticalAlignment=VerticalAlignment.Center});
  var message=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,22,0,18),LineHeight=23};panel.Children.Add(message);
#if REMOVE
  string label="Удалить";
  message.Text="Удалить ComprClip? Клипы, очередь, настройки и системные кодеки сохранятся.";
#else
  string label=updating?"Обновить":"Установить";
  message.Text="Версия 0.7.7    /    Windows x64    /    NVIDIA · AMD · Intel\n\nFFmpeg и видеоплеер входят в комплект. Ярлык появится в меню «Пуск».\n"+app;
  var launch=new CheckBox{Content="Запустить после установки",IsChecked=true,Margin=new Thickness(0,0,0,13)};
  var store=new CheckBox{Content="Открыть HEVC в Microsoft Store для системного плеера"};
  launch.SetResourceReference(CheckBox.ForegroundProperty,"fg");store.SetResourceReference(CheckBox.ForegroundProperty,"fg");if(!updating){panel.Children.Add(launch);panel.Children.Add(store);}else message.Text="Обновление ComprClip до версии 0.7.7.\nОчередь, клипы и настройки сохранятся.";
#endif
  var track=new SmoothProgress{Margin=new Thickness(0,22,0,22)};panel.Children.Add(track);
  var actions=new StackPanel{Orientation=Orientation.Horizontal};panel.Children.Add(actions);
  var go=Btn(label,()=>{},true);var back=Btn("Отмена",Close);actions.Children.Add(go);actions.Children.Add(back);
  Closing+=(s,e)=>e.Cancel=running;
  go.Click+=async(s,e)=>{
   if(running)return;running=true;actions.IsEnabled=false;close.IsEnabled=false;
   track.Set(0,true);
   try{
#if REMOVE
    message.Text="Удаление ComprClip…";
#else
    launch.IsEnabled=store.IsEnabled=false;message.Text=updating?"Обновляем ComprClip…":"Устанавливаем ComprClip и FFmpeg…";
#endif
    await Task.Run(()=>Install(args,text=>Dispatcher.BeginInvoke(new Action(()=>message.Text=text)),value=>Dispatcher.BeginInvoke(new Action(()=>track.Set(value)))));
    track.Set(100);message.Text="Готово";
    await Task.Delay(480);
#if !REMOVE
    if(updating||launch.IsChecked==true)Process.Start(new ProcessStartInfo(Path.Combine(app,"ComprClip.exe")){WorkingDirectory=Path.GetTempPath()});
    if(!updating&&store.IsChecked==true)try{Process.Start(new ProcessStartInfo("https://apps.microsoft.com/detail/9nmzlz57r3t7"){UseShellExecute=true});}catch(Exception ex){InstallFiles.Log(ex.ToString());}
#endif
    running=false;Close();
   }catch(Exception ex){
    InstallFiles.Log(ex.ToString());running=false;track.Set(0,true);
    message.Text=ex.Message;actions.IsEnabled=true;close.IsEnabled=true;go.Content="Повторить";back.Content="Закрыть";
#if !REMOVE
    launch.IsEnabled=store.IsEnabled=true;
#endif
   }
  };
  if(updating)ContentRendered+=(s,e)=>go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
 }
 static void Install(string[] args,Action<string> status,Action<double> progress){
   progress(2);InstallFiles.WaitForParent(args,status);
   using(var guard=new Mutex(false,@"Local\ComprClip")){
    status("Ожидаем закрытия программы…");
    bool acquired;
    try{acquired=guard.WaitOne(30000);}catch(AbandonedMutexException){acquired=true;}
    if(!acquired)throw new IOException("Закройте ComprClip и нажмите «Повторить».");
    try{
    InstallFiles.WaitForWorkers(app,status);progress(5);
#if REMOVE
    if(File.Exists(link))File.Delete(link);
    Registry.CurrentUser.DeleteSubKeyTree(key,false);
    if(File.Exists(Path.Combine(app,"installed.txt")))InstallFiles.RemoveTracked(app,Assembly.GetExecutingAssembly().Location);
    Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"),"/d /c timeout /t 2 /nobreak >nul & del /q Uninstall.exe installed.txt & rd bin fonts & cd .. & rd app"){WorkingDirectory=app,UseShellExecute=false,CreateNoWindow=true});
    progress(100);return;
#else
    using(var data=Assembly.GetExecutingAssembly().GetManifestResourceStream("payload"))InstallFiles.Replace(app,data,status,progress:progress);
    string exe=Path.Combine(app,"ComprClip.exe");
    using(var reg=Registry.CurrentUser.CreateSubKey(key)){
     reg.SetValue("DisplayName","ComprClip");reg.SetValue("DisplayVersion","0.7.7");
     reg.SetValue("DisplayIcon",exe);reg.SetValue("InstallLocation",app);
     reg.SetValue("UninstallString","\""+Path.Combine(app,"Uninstall.exe")+"\"");
    }
    Directory.CreateDirectory(Path.GetDirectoryName(link));
    dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
    dynamic shortcut=shell.CreateShortcut(link);shortcut.TargetPath=exe;shortcut.WorkingDirectory=app;shortcut.IconLocation=exe+",0";shortcut.Save();
    try{WindowsIdentity.SetShortcutId(link);}catch(Exception ex){InstallFiles.Log("AppUserModelID ярлыка: "+ex.Message);}
    progress(100);
#endif
    }finally{guard.ReleaseMutex();}
   }
 }
}