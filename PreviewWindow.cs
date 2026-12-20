using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Forms.Integration;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Windows.Media;

namespace GameClips {
 public sealed class PreviewWindow:Ui {
  readonly string path;
  readonly WindowsFormsHost host;
  readonly System.Windows.Forms.Panel video;
  readonly Slider timeline,volume;
  readonly Grid layout;
  bool resizing,rememberSize,fitDone;
  double videoAspect;
  readonly Image freezeFrame;
  readonly Grid viewport;
  readonly string sizePrefs=Path.Combine(Core.Data,"preview-size.ini");
  readonly Func<bool> canReplace;
  readonly Action<string,double,long> replaced;
  long holdUntil;
  bool canSeek;
  readonly TextBlock time,status,volumeLabel;
  readonly Button play,track;
  readonly DispatcherTimer timer;
  LivePlayer player;
  bool updating,scrubbing,volumeApplied,closed;
  int tick,selectedTrack=Int32.MinValue;
  string trackSignature="";
  static int lastVolume=80;
  readonly System.Threading.CancellationTokenSource lifetime=new System.Threading.CancellationTokenSource();
  bool exporting;
  StackPanel editor;
  TrimTimeline range;
  TextBlock estimate;
  Button trim,save;
  bool editing,committed;
  long size;
  DateTime lastSeek;
  Button Glyph(string code,string hint,Action action){
   var b=Btn(code,action);b.ToolTip=hint;b.FontFamily=new System.Windows.Media.FontFamily("Segoe MDL2 Assets");b.FontSize=19;b.Padding=new Thickness(10);b.Width=44;b.Height=42;b.Margin=new Thickness(0);return b;
  }
  Button Jump(int delta){
   var b=Glyph(delta<0?"\uE7A7":"\uE7A6",delta<0?"Назад на 10 секунд":"Вперёд на 30 секунд",()=>{if(player!=null)SeekTo(player.Time+delta*1000);});
   var box=new Grid();
   box.Children.Add(new TextBlock{Text=delta<0?"↶":"↷",FontFamily=new System.Windows.Media.FontFamily("Segoe UI Symbol"),FontSize=26,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,-7,0,0)});
   box.Children.Add(new TextBlock{Text=Math.Abs(delta).ToString(),FontFamily=new System.Windows.Media.FontFamily("Segoe UI"),FontSize=11,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,15,0,0)});
   b.Content=box;b.Padding=new Thickness(0);return b;
  }
  void SeekTo(long ms){
   if(player==null)return;
   holdUntil=DateTime.UtcNow.Ticks+TimeSpan.FromMilliseconds(450).Ticks;
   if(player.State==6){player.Stop();player.Play();pending=ms;return;}
   player.Seek(Math.Max(0,Math.Min(player.Duration-1,ms)));
  }
  long pending=-1;
  static string Sec(double ms){return (ms/1000).ToString("0.000",System.Globalization.CultureInfo.InvariantCulture);}
  public static void Cut(string source,string output,double start,double end,System.Threading.CancellationToken ct){
   var m=Core.Probe(source,ct);
   if(end<=start||start<0)throw new IOException("Проверьте границы фрагмента");
   Core.Run(Core.FFmpeg,new[]{"-nostdin","-v","error","-xerror","-n","-ss",Sec(start),"-i",source,"-t",Sec(end-start),"-map","0:v:0","-map","0:a?","-vf",Core.ClockFilter,"-c:v","libx264","-preset","veryfast","-crf","18","-pix_fmt","yuv420p","-c:a","aac","-b:a","192k","-movflags","+faststart",output},ct);
   var result=Core.Probe(output,ct);
   if(result.Audio.Count!=m.Audio.Count||result.Duration<=0||Math.Abs(result.Duration-(end-start)/1000)>.3)throw new IOException("Проверка фрагмента не пройдена");
  }
  static string StampTrim(double ms){
   var t=TimeSpan.FromMilliseconds(Math.Max(0,ms));
   return String.Format("{0:00}:{1:00}.{2:00}",(int)t.TotalMinutes,t.Seconds,t.Milliseconds/10);
  }
  void Edit(){
   if(exporting||player==null||player.Duration<=0)return;
   editing=!editing;editor.Visibility=editing?Visibility.Visible:Visibility.Collapsed;
   timeline.Visibility=editing?Visibility.Collapsed:Visibility.Visible;
   if(editing){player.Pause(true);range.Reset(player.Duration,player.Time);UpdateEstimate();}
  }
  void UpdateEstimate(){
   double d=range.Total,span=range.End-range.Start;
   estimate.Text=StampTrim(range.Start)+" – "+StampTrim(range.End)+"    •    "+StampTrim(span)+"    •    ≈ "+Row.Size((long)(size*span/Math.Max(1,d)));
  }
  void RangeDrag(int part,double value,bool final){
   if(player==null||!editing)return;
   if(part!=2){player.Pause(true);UpdateEstimate();}
   scrubbing=!final;
   if(final||(DateTime.UtcNow-lastSeek).TotalMilliseconds>=65){
    SeekTo((long)Math.Max(0,value-(part==1?40:0)));lastSeek=DateTime.UtcNow;
   }
   time.Text=Stamp((long)value)+" / "+Stamp(player.Duration);
  }
  void Boundary(bool start){
   if(player==null)return;range.SetBoundary(start,range.Position);UpdateEstimate();
  }
  ContextMenu SaveMenu(){
   var menu=new ContextMenu{Style=(Style)Resources[typeof(ContextMenu)],Placement=PlacementMode.Bottom};
   var replace=new MenuItem{Header="Сохранить вместо оригинала",Style=(Style)Resources[typeof(MenuItem)],IsEnabled=canReplace!=null&&canReplace()};
   replace.Click+=(s,e)=>Export(true);
   var copy=new MenuItem{Header="Сохранить как копию",Style=(Style)Resources[typeof(MenuItem)]};copy.Click+=(s,e)=>Export(false);
   menu.Items.Add(replace);menu.Items.Add(copy);return menu;
  }
  public static string ReplaceTrim(string source,string prepared,string target,string expectedHash,System.Threading.CancellationToken ct){
   if(!File.Exists(source)||!File.Exists(prepared)||Core.Hash(source,ct)!=expectedHash)throw new IOException("Исходный файл изменился. Замена отменена.");
   bool same=String.Equals(source,target,StringComparison.OrdinalIgnoreCase);
   if(!same&&File.Exists(target))throw new IOException("Файл с целевым именем уже существует.");
   var backup=source+".__gcc_trim_backup_"+Guid.NewGuid().ToString("N");
   var info=new FileInfo(source);var created=info.CreationTimeUtc;
   ct.ThrowIfCancellationRequested();
   // Only the validated output is installed. On failure keep the original or its backup.
   if(same)File.Replace(prepared,source,backup,true);
   else {
    File.Move(source,backup);
    try{File.Move(prepared,target);}catch{if(!File.Exists(source))File.Move(backup,source);throw;}
   }
   if(Core.Hash(backup,System.Threading.CancellationToken.None)!=expectedHash)
    throw new IOException("Исходник изменился во время замены. Исходная версия сохранена: "+backup+"; фрагмент: "+target);
   try{File.SetCreationTimeUtc(target,created);}catch(Exception e){Core.Log(e.ToString());}
   return backup;
  }
  async void Export(bool replace){
   if(exporting||player==null)return;
   string dst;
   if(replace){
    if(canReplace==null||!canReplace())return;
    dst=Path.ChangeExtension(path,".mp4");
    if(!String.Equals(dst,path,StringComparison.OrdinalIgnoreCase)&&File.Exists(dst)){MessageBox.Show(this,"Файл "+dst+" уже существует. Выберите сохранение копии.");return;}
    string notice="Заменить исходный клип выбранным фрагментом? Участки за границами обрезки будут удалены.";
    if(!String.Equals(dst,path,StringComparison.OrdinalIgnoreCase))notice+="\nКлип будет сохранён в MP4: "+dst;
    if(MessageBox.Show(this,notice,"Подтверждение замены",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
   }else{
    var dialog=new Microsoft.Win32.SaveFileDialog{FileName=Path.GetFileNameWithoutExtension(path)+" - фрагмент.mp4",InitialDirectory=Path.GetDirectoryName(path),Filter="MP4|*.mp4",DefaultExt=".mp4",AddExtension=true};
    if(dialog.ShowDialog(this)!=true)return;dst=Path.ChangeExtension(dialog.FileName,".mp4");
    if(File.Exists(dst)){MessageBox.Show(this,"Выберите новое имя. Существующие файлы сохраняются.");return;}
   }
   string tmp=Path.Combine(Path.GetDirectoryName(dst),Guid.NewGuid().ToString("N")+".__gcc_trim.mp4");
   double a=range.Start,b=range.End;var ct=lifetime.Token;
   exporting=true;editor.IsEnabled=false;save.Content="Сохранение…";player.Pause(true);
   string backup=null;bool released=false;
   try{
    string sourceHash=await System.Threading.Tasks.Task.Run(()=>replace?Core.Hash(path,ct):null);
    await System.Threading.Tasks.Task.Run(()=>Cut(path,tmp,a,b,ct));
    ct.ThrowIfCancellationRequested();
    if(replace){
     if(!canReplace())throw new IOException("Этот клип сейчас занят. Дождитесь окончания его обработки.");
     // Decode the entire output as a safety check before closing the original.
     await System.Threading.Tasks.Task.Run(()=>Core.Run(Core.FFmpeg,new[]{"-nostdin","-v","error","-xerror","-i",tmp,"-map","0:v:0","-map","0:a?","-f","null","-"},ct));
     ct.ThrowIfCancellationRequested();
     if(!canReplace())throw new IOException("Этот клип сейчас занят. Дождитесь окончания его обработки.");
     timer.Stop();player.Dispose();player=null;released=true;
     backup=await System.Threading.Tasks.Task.Run(()=>ReplaceTrim(path,tmp,dst,sourceHash,ct));
     committed=true;
     replaced(dst,(b-a)/1000,new FileInfo(dst).Length);
     try{File.Delete(backup);backup=null;}catch(Exception e){Core.Log(e.ToString());}
     MessageBox.Show(this,"Фрагмент сохранён вместо оригинала."+(backup==null?"":" Резервная копия: "+backup));
    }else{
     File.Move(tmp,dst);MessageBox.Show(this,"Сохранено в "+dst);
    }
   }catch(OperationCanceledException){}catch(Exception e){if(!closed)MessageBox.Show(this,e.Message+(backup==null?"":"\nРезервная копия: "+backup));}
   finally{
    try{File.Delete(tmp);}catch{}
    exporting=false;editor.IsEnabled=true;DropLabel(save,"Сохранить");
    if(committed&&!closed)Close();
    else if(released&&!closed)Start();
   }
  }
  [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr handle);
  void BeginResize(){
   if(resizing)return;resizing=true;rememberSize=true;
   if(player==null||video.ClientSize.Width<2||video.ClientSize.Height<2)return;
   // Native VLC has its own HWND. Hold a single frame during the sizing loop
   // rather than exposing the owner and repainting the D3D surface repeatedly.
   try{
    var r=video.RectangleToScreen(video.ClientRectangle);
    using(var bitmap=new System.Drawing.Bitmap(r.Width,r.Height)){
     using(var g=System.Drawing.Graphics.FromImage(bitmap))g.CopyFromScreen(r.Location,System.Drawing.Point.Empty,r.Size);
     IntPtr h=bitmap.GetHbitmap();
     try{var frame=Imaging.CreateBitmapSourceFromHBitmap(h,IntPtr.Zero,Int32Rect.Empty,System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());frame.Freeze();freezeFrame.Source=frame;}
     finally{DeleteObject(h);}
    }
   }catch(Exception e){Core.Log(e.Message);}
   freezeFrame.Visibility=Visibility.Visible;host.Visibility=Visibility.Hidden;video.Visible=false;
  }
  void EndResize(){
   if(!resizing)return;resizing=false;
   Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
    if(closed)return;FitSurface();video.Visible=true;host.Visibility=Visibility.Visible;freezeFrame.Visibility=Visibility.Collapsed;freezeFrame.Source=null;
   }));
  }
  IntPtr ResizeMessage(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled){
   if(msg==0x214)BeginResize(); // WM_SIZING
   else if(msg==0x232)EndResize(); // WM_EXITSIZEMOVE
   return IntPtr.Zero;
  }
  void StoreSize(){
   if(!rememberSize)return;
   try{
    double w=WindowState==WindowState.Normal?ActualWidth:RestoreBounds.Width;
    double h=WindowState==WindowState.Normal?ActualHeight:RestoreBounds.Height;
    if(w>0&&h>0&&!Double.IsInfinity(w)&&!Double.IsInfinity(h))File.WriteAllLines(sizePrefs,new[]{w.ToString(System.Globalization.CultureInfo.InvariantCulture),h.ToString(System.Globalization.CultureInfo.InvariantCulture)});
   }catch(Exception e){Core.Log(e.Message);}
  }
  void Fit(Core.Media media){
   double w=Core.Num(Core.S(media.Video,"width")),h=Core.Num(Core.S(media.Video,"height"));
   if(w<=0||h<=0)return;
   var ratio=Core.S(media.Video,"display_aspect_ratio").Split(':');
   double aspect=ratio.Length==2&&Core.Num(ratio[1])>0?Core.Num(ratio[0])/Core.Num(ratio[1]):w/h;
   if(aspect<=0||double.IsNaN(aspect)||double.IsInfinity(aspect))aspect=w/h;
   // Metadata rotation is exposed by ffprobe via the display matrix.
   var data=Core.Get(media.Video,"side_data_list") as object[];
   if(data!=null)foreach(var item in data){
    double rot=Core.Num(Core.S(Core.Dict(item),"rotation"));
    if(Math.Abs(rot)%180==90){aspect=1/aspect;break;}
   }
   var screen=System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea;
   var transform=PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice;
   var origin=transform.Transform(new Point(screen.Left,screen.Top));
   var max=transform.Transform(new Point(screen.Width,screen.Height));
   UpdateLayout();
   double chromeW=ActualWidth-host.ActualWidth,chromeH=ActualHeight-host.ActualHeight;
   double vw=Math.Min(max.X*.94-chromeW,(max.Y*.92-chromeH)*aspect);
   vw=Math.Max(100,vw);
   double ww=vw+chromeW,hh=vw/aspect+chromeH;
   try{var saved=File.ReadAllLines(sizePrefs);double sw,sh;
    if(saved.Length==2&&Double.TryParse(saved[0],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out sw)&&Double.TryParse(saved[1],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out sh)&&sw>0&&sh>0&&!Double.IsInfinity(sw)&&!Double.IsInfinity(sh)){
     ww=sw;hh=sh;rememberSize=true;
    }
   }catch{}
   Width=Math.Max(MinWidth,Math.Min(max.X,ww));Height=Math.Max(MinHeight,Math.Min(max.Y,hh));
   Left=origin.X+(max.X-Width)/2;Top=origin.Y+(max.Y-Height)/2;
   videoAspect=aspect;UpdateLayout();FitSurface();fitDone=true;
  }
  void FitSurface(){
   if(videoAspect<=0||resizing)return;
   double aw=Math.Max(1,viewport.ActualWidth),ah=Math.Max(1,viewport.ActualHeight);
   double w=Math.Min(aw,ah*videoAspect),h=w/videoAspect;
   host.HorizontalAlignment=HorizontalAlignment.Center;host.VerticalAlignment=VerticalAlignment.Center;
   if(Math.Abs(host.Width-w)>.5||double.IsNaN(host.Width))host.Width=w;
   if(Math.Abs(host.Height-h)>.5||double.IsNaN(host.Height))host.Height=h;
  }
  public PreviewWindow(string file,Func<bool> mayReplace=null,Action<string,double,long> onReplaced=null){
   canReplace=mayReplace;replaced=onReplaced;path=file;Title=Path.GetFileName(file);
   Width=Math.Min(1100,SystemParameters.WorkArea.Width*.88);Height=Math.Min(760,SystemParameters.WorkArea.Height*.88);
   MinWidth=850;MinHeight=340;WindowStartupLocation=WindowStartupLocation.CenterOwner;
   layout=new Grid{Margin=new Thickness(16,6,16,14)};
   layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(42)});
   layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
   layout.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
   Content=layout;
   var header=new DockPanel{LastChildFill=true};
   var close=Btn("✕",Close);close.Width=42;close.Height=34;close.Padding=new Thickness(0);DockPanel.SetDock(close,Dock.Right);header.Children.Add(close);
   header.Children.Add(new TextBlock{Text=Title,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,ToolTip=file});
   layout.Children.Add(header);Caption(42,close);
   viewport=new Grid{Margin=new Thickness(0,6,0,10)};
   Grid.SetRow(viewport,1);layout.Children.Add(viewport);
   host=new WindowsFormsHost();
   video=new System.Windows.Forms.Panel{BackColor=System.Drawing.Color.Black};
   host.Child=video;viewport.Children.Add(host);
   freezeFrame=new Image{Stretch=Stretch.Uniform,Visibility=Visibility.Collapsed};viewport.Children.Add(freezeFrame);
   viewport.SizeChanged+=(s,e)=>FitSurface();
   SourceInitialized+=(s,e)=>((HwndSource)PresentationSource.FromVisual(this)).AddHook(ResizeMessage);
   SizeChanged+=(s,e)=>{if(fitDone&&WindowState==WindowState.Normal&&!resizing)rememberSize=true;};
   var panel=new StackPanel();Grid.SetRow(panel,2);layout.Children.Add(panel);
   status=new TextBlock{Text="Открываем видео…",Margin=new Thickness(0,0,0,4)};
   status.SetResourceReference(TextBlock.ForegroundProperty,"muted");status.Height=21;panel.Children.Add(status);
   var times=new DockPanel();
   time=new TextBlock{Text="00:00 / 00:00",Margin=new Thickness(0,0,0,4)};
   times.Children.Add(time);panel.Children.Add(times);
   timeline=new Slider{Minimum=0,Maximum=1,IsMoveToPointEnabled=true,IsEnabled=false,Margin=new Thickness(0,0,0,10)};
   panel.Children.Add(timeline);
   timeline.ValueChanged+=(s,e)=>{
    if(updating||player==null)return;
    time.Text=Stamp((long)timeline.Value)+" / "+Stamp(player.Duration);
    if(!scrubbing||(DateTime.UtcNow-lastSeek).TotalMilliseconds>=55){SeekTo((long)timeline.Value);lastSeek=DateTime.UtcNow;}
   };
   var buttons=new Grid{Margin=new Thickness(0,0,0,0)};
   buttons.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
   buttons.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
   buttons.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
   var center=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
   Grid.SetColumn(center,1);buttons.Children.Add(center);
   play=Glyph("\uE768","Пуск / пауза",Toggle);play.SetResourceReference(Button.BackgroundProperty,"gold");play.SetResourceReference(Button.ForegroundProperty,"onAccent");play.Margin=new Thickness(7,0,7,0);
   center.Children.Add(Jump(-10));play.IsEnabled=false;center.Children.Add(play);center.Children.Add(Jump(30));
   var vol=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center};
   buttons.Children.Add(vol);
   track=Btn("",()=>{});DropLabel(track,"Аудио");BindDropDown(track,AudioMenu);track.Width=132;track.Height=42;track.Padding=new Thickness(5,0,5,0);track.IsEnabled=false;track.Margin=new Thickness(0,0,5,0);vol.Children.Add(track);
   var mute=Glyph("\uE767","Выключить или включить звук",()=>{volume.Value=volume.Value>0?0:Math.Max(1,lastVolume);});vol.Children.Add(mute);
   volume=new Slider{Minimum=0,Maximum=100,Value=lastVolume,Width=102,IsMoveToPointEnabled=true,VerticalAlignment=VerticalAlignment.Center};
   vol.Children.Add(volume);volumeLabel=new TextBlock{Text=lastVolume+"%",MinWidth=32,Margin=new Thickness(3,0,0,0),VerticalAlignment=VerticalAlignment.Center};vol.Children.Add(volumeLabel);
   volume.ValueChanged+=(s,e)=>{int v=(int)volume.Value;mute.Content=v==0?"\uE74F":"\uE767";if(v>0)lastVolume=v;volumeLabel.Text=v+"%";if(player!=null){player.SetVolume(v);player.Mute(v==0);}};
   var rightGroup=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
   Grid.SetColumn(rightGroup,2);buttons.Children.Add(rightGroup);
   trim=Glyph("\uE8C6","Обрезать клип",Edit);rightGroup.Children.Add(trim);
   editor=new StackPanel{Visibility=Visibility.Collapsed,Margin=new Thickness(0,2,0,7)};
   panel.Children.Add(editor);
   var trimTools=new Grid{Margin=new Thickness(0,0,0,4)};
   trimTools.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
   trimTools.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
   trimTools.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
   var editButtons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};Grid.SetColumn(editButtons,1);trimTools.Children.Add(editButtons);
   editButtons.Children.Add(Btn("Начало здесь",()=>Boundary(true)));editButtons.Children.Add(Btn("Конец здесь",()=>Boundary(false)));
   save=Btn("",()=>{},true);DropLabel(save,"Сохранить");save.HorizontalAlignment=HorizontalAlignment.Right;save.Margin=new Thickness(0);Grid.SetColumn(save,2);trimTools.Children.Add(save);
   BindDropDown(save,SaveMenu);editor.Children.Add(trimTools);
   estimate=new TextBlock{HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,4,0,0)};editor.Children.Add(estimate);
   range=new TrimTimeline{ToolTip="Перетащите края выделения, чтобы задать фрагмент. Нажмите на полосу для перемотки."};
   range.Dragged+=RangeDrag;editor.Children.Add(range);
   panel.Children.Add(buttons);
   Follow(timeline,drag=>{if(drag)scrubbing=true;else FinishSeek();});Follow(volume);
   timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};timer.Tick+=(s,e)=>Tick();
   ContentRendered+=(s,e)=>{if(player==null&&!closed)Start();};
   PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){e.Handled=true;if(exporting)return;if(editing)Edit();else Close();}else if(e.Key==Key.Space&&!(Keyboard.FocusedElement is Button)&&!(Keyboard.FocusedElement is Slider)){e.Handled=true;Toggle();}};
   Closing+=(s,e)=>{if(exporting){e.Cancel=true;return;}StoreSize();closed=true;lifetime.Cancel();timer.Stop();if(player!=null){player.Dispose();player=null;}};
  }
  async void Start(){
   var ct=lifetime.Token;
   try{
    size=new FileInfo(path).Length;
    var media=await System.Threading.Tasks.Task.Run(()=>Core.Probe(path,ct));
    if(closed)return;
    if(!fitDone)Fit(media);
    player=new LivePlayer(path,video.Handle,media.Audio.Count);player.SetVolume((int)volume.Value);player.Play();volumeApplied=false;play.IsEnabled=true;timer.Start();
   }catch(Exception e){if(!closed){Core.Log(e.ToString());status.Text=e.Message;}}
  }
  void FinishSeek(){
   if(!scrubbing)return;scrubbing=false;
   if(player!=null)SeekTo((long)timeline.Value);
  }
  void Toggle(){
   if(player==null)return;
   try{
    int state=player.State;
    if(state==3||state==1||state==2){player.Pause(true);play.Content="\uE768";}
    else if(state==4){player.Pause(false);play.Content="\uE769";}
    else {player.Stop();player.Play();volumeApplied=false;play.Content="\uE769";}
   }catch(Exception e){status.Text=e.Message;Core.Log(e.ToString());}
  }
  static string Stamp(long milliseconds){
   var t=TimeSpan.FromMilliseconds(Math.Max(0,milliseconds));
   return t.TotalHours>=1?string.Format("{0:00}:{1:00}:{2:00}",(int)t.TotalHours,t.Minutes,t.Seconds):string.Format("{0:00}:{1:00}",t.Minutes,t.Seconds);
  }
  void Tick(){
   if(player==null)return;int state=player.State;
   if(pending>=0&&state==3&&player.Seekable){player.Seek(pending);pending=-1;}
   if(state==7){status.Text="Не удалось воспроизвести файл.";timer.Stop();play.IsEnabled=false;return;}
   if(state==3&&!volumeApplied){player.SetVolume((int)volume.Value);player.Mute(volume.Value==0);volumeApplied=true;}
   play.Content=state==3||state==1||state==2?"\uE769":"\uE768";
   status.Text=state==1||state==2?"Загрузка…":state==6?"Воспроизведение завершено":"";
   long length=player.Duration;
   // Once seekability is known, do not disable the slider during transient buffering.
   if(length>0&&player.Seekable)canSeek=true;
   if(!scrubbing)timeline.IsEnabled=canSeek;
   try{player.Sync();}catch(Exception e){Core.Log(e.ToString());}
   if(!scrubbing&&DateTime.UtcNow.Ticks>=holdUntil){updating=true;try{
    if(length>0)timeline.Maximum=length;
    timeline.Value=state==6?timeline.Maximum:Math.Min(timeline.Maximum,Math.Max(0,player.Time));
    time.Text=Stamp((long)timeline.Value)+" / "+Stamp(length);if(editing)range.SetPosition(timeline.Value);
   }finally{updating=false;}}
   if(tick++%5==0||state==6)RefreshTracks();
  }
  void RefreshTracks(){
   var tracks=AudioList();
   var current=tracks.FirstOrDefault(x=>x.Id==player.AudioTrack);
   string signature=String.Join("|",tracks.Select(x=>x.Id+":"+x.Name));
   if(trackSignature!=signature||current==null||current.Id!=selectedTrack){
    trackSignature=signature;selectedTrack=current==null?Int32.MinValue:current.Id;
    DropLabel(track,current==null?"Аудио":current.Name);
    track.ToolTip=current==null?"Выбор аудиодорожки":current.Name;
   }
   track.IsEnabled=tracks.Count>0;
  }
  System.Collections.Generic.List<VlcPlayer.Track> AudioList(){
   var list=player.Tracks().Where(t=>t.Id>=0).ToList();
   for(int i=0;i<list.Count;i++)list[i].Name="Дорожка "+(i+1);
   if(list.Count>1)list.Insert(0,new VlcPlayer.Track{Id=LivePlayer.AllTracks,Name="Все дорожки"});
   return list;
  }
  ContextMenu AudioMenu(){
   if(player==null)return null;
   var menu=new ContextMenu{Style=(Style)Resources[typeof(ContextMenu)],PlacementTarget=track,Placement=PlacementMode.Top};
   foreach(var item in AudioList()){
    var choice=item;
    var m=new MenuItem{Header=(choice.Id==player.AudioTrack?"✓  ":"    ")+choice.Name,Style=(Style)Resources[typeof(MenuItem)]};
    m.Click+=(s,e)=>{if(!player.SetTrack(choice.Id))status.Text="Не удалось переключить дорожку.";else RefreshTracks();};
    menu.Items.Add(m);
   }
   return menu;
  }
 }
}
