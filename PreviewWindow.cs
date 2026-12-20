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

namespace GameClips {
 public sealed class PreviewWindow:Ui {
  readonly string path;
  readonly WindowsFormsHost host;
  readonly System.Windows.Forms.Panel video;
  readonly Slider timeline,volume;
  readonly TextBlock time,status,volumeLabel;
  readonly Button play,track;
  readonly DispatcherTimer timer;
  VlcPlayer player;
  bool updating,scrubbing,volumeApplied,closed;
  int tick,selectedTrack=Int32.MinValue;
  string trackSignature="";
  static int lastVolume=80;
  readonly System.Threading.CancellationTokenSource lifetime=new System.Threading.CancellationTokenSource();
  string temporary;
  bool mixed,exporting;
  StackPanel editor;
  Slider left,right;
  TextBlock estimate;
  Button trim,save;
  long size;
  DateTime lastSeek;
  Button Glyph(string code,string hint,Action action){
   var b=Btn(code,action);b.ToolTip=hint;b.FontFamily=new System.Windows.Media.FontFamily("Segoe MDL2 Assets");b.FontSize=19;b.Padding=new Thickness(10);b.Width=44;b.Height=42;b.Background=Paint("#10FFFFFF");return b;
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
   if(player.State==6){player.Stop();player.Play();pending=ms;return;}
   player.Seek(Math.Max(0,Math.Min(player.Duration-1,ms)));
  }
  long pending=-1;
  static string Sec(double ms){return (ms/1000).ToString("0.000",System.Globalization.CultureInfo.InvariantCulture);}
  public static void Mix(string source,string output,int n,System.Threading.CancellationToken ct){
   string inputs=String.Concat(Enumerable.Range(0,n).Select(i=>"[0:a:"+i+"]"));
   Core.Run(Core.FFmpeg,new[]{"-nostdin","-v","error","-n","-i",source,"-filter_complex",inputs+"amix=inputs="+n+":duration=longest:normalize=1[m]","-map","0:v:0","-map","[m]","-map","0:a","-c:v","copy","-c:a","copy","-c:a:0","aac","-b:a:0","256k","-disposition:a","0","-disposition:a:0","default","-metadata:s:a:0","title=Mix",output},ct);
  }
  public static void Cut(string source,string output,double start,double end,System.Threading.CancellationToken ct){
   var m=Core.Probe(source,ct);
   if(end<=start||start<0)throw new IOException("Проверьте границы фрагмента");
   Core.Run(Core.FFmpeg,new[]{"-nostdin","-v","error","-xerror","-n","-ss",Sec(start),"-i",source,"-t",Sec(end-start),"-map","0:v:0","-map","0:a?","-vf",Core.ClockFilter,"-c:v","libx264","-preset","veryfast","-crf","18","-pix_fmt","yuv420p","-c:a","aac","-b:a","192k","-movflags","+faststart",output},ct);
   var result=Core.Probe(output,ct);
   if(result.Audio.Count!=m.Audio.Count||result.Duration<=0||Math.Abs(result.Duration-(end-start)/1000)>.3)throw new IOException("Проверка фрагмента не пройдена");
  }
  void Edit(){
   if(exporting||player==null||player.Duration<=0)return;
   if(editor.IsVisible){editor.Visibility=Visibility.Collapsed;return;}
   player.Pause(true);editor.Visibility=Visibility.Visible;
   left.Maximum=right.Maximum=player.Duration;right.Value=player.Duration;left.Value=0;Range(null);
  }
  void Range(Slider changed){
   if(!editor.IsVisible||player==null)return;
   double d=right.Maximum,gap=Math.Min(100,d);
   if(changed==left&&left.Value>right.Value-gap)left.Value=Math.Max(0,right.Value-gap);
   if(changed==right&&right.Value<left.Value+gap)right.Value=Math.Min(d,left.Value+gap);
   double span=right.Value-left.Value;
   estimate.Text=Sec(left.Value)+" – "+Sec(right.Value)+" с     •     "+Sec(span)+" с     •     ≈ "+Row.Size((long)(size*span/d));
   if(changed!=null){player.Pause(true);SeekTo((long)Math.Max(0,changed.Value-(changed==right?40:0)));}
  }
  async void Export(){
   if(exporting)return;
   var dialog=new Microsoft.Win32.SaveFileDialog{FileName=Path.GetFileNameWithoutExtension(path)+" - фрагмент.mp4",InitialDirectory=Path.GetDirectoryName(path),Filter="MP4|*.mp4",DefaultExt=".mp4"};
   if(dialog.ShowDialog(this)!=true)return;
   string dst=dialog.FileName;
   if(File.Exists(dst)){MessageBox.Show(this,"Выберите новое имя. Существующие файлы сохраняются.");return;}
   string tmp=Path.Combine(Path.GetDirectoryName(dst),Guid.NewGuid().ToString("N")+".__gcc_trim.mp4");
   double a=left.Value,b=right.Value;var ct=lifetime.Token;
   exporting=true;editor.IsEnabled=false;save.Content="Сохранение…";
   try{
    await System.Threading.Tasks.Task.Run(()=>Cut(path,tmp,a,b,ct));
    ct.ThrowIfCancellationRequested();File.Move(tmp,dst);
    MessageBox.Show(this,"Сохранено в "+dst);
   }catch(OperationCanceledException){}catch(Exception e){if(!closed)MessageBox.Show(this,e.Message);}
   finally{try{File.Delete(tmp);}catch{}exporting=false;editor.IsEnabled=true;save.Content="Сохранить копию";}
  }
  void Clean(){try{if(temporary!=null)File.Delete(temporary);}catch(Exception e){Core.Log(e.Message);}}
  public PreviewWindow(string file){
   path=file;Title=Path.GetFileName(file);
   Width=Math.Min(1100,SystemParameters.WorkArea.Width*.88);Height=Math.Min(760,SystemParameters.WorkArea.Height*.88);
   MinWidth=710;MinHeight=490;WindowStartupLocation=WindowStartupLocation.CenterOwner;
   var layout=new Grid{Margin=new Thickness(16,6,16,14)};
   layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(42)});
   layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
   layout.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
   Content=layout;
   var header=new DockPanel{LastChildFill=true};
   var close=Btn("✕",Close);close.Width=42;close.Height=34;close.Padding=new Thickness(0);DockPanel.SetDock(close,Dock.Right);header.Children.Add(close);
   header.Children.Add(new TextBlock{Text=Title,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,ToolTip=file});
   layout.Children.Add(header);Caption(42,close);
   host=new WindowsFormsHost{Margin=new Thickness(0,6,0,10)};
   video=new System.Windows.Forms.Panel{BackColor=System.Drawing.Color.Black};
   host.Child=video;Grid.SetRow(host,1);layout.Children.Add(host);
   var panel=new StackPanel();Grid.SetRow(panel,2);layout.Children.Add(panel);
   status=new TextBlock{Text="Открываем видео…",Foreground=Paint("#A6A9B9"),Margin=new Thickness(0,0,0,4)};
   panel.Children.Add(status);
   var times=new DockPanel();
   time=new TextBlock{Text="00:00 / 00:00",Foreground=Paint("#D7D8E2"),Margin=new Thickness(0,0,0,4)};
   times.Children.Add(time);panel.Children.Add(times);
   timeline=new Slider{Minimum=0,Maximum=1,IsMoveToPointEnabled=true,IsEnabled=false,Margin=new Thickness(0,0,0,10)};
   panel.Children.Add(timeline);
   timeline.PreviewMouseLeftButtonDown+=(s,e)=>scrubbing=true;
   timeline.PreviewMouseLeftButtonUp+=(s,e)=>FinishSeek();
   timeline.LostMouseCapture+=(s,e)=>FinishSeek();
   timeline.ValueChanged+=(s,e)=>{
    if(updating||player==null)return;
    time.Text=Stamp((long)timeline.Value)+" / "+Stamp(player.Duration);
    if(!scrubbing||(DateTime.UtcNow-lastSeek).TotalMilliseconds>=55){SeekTo((long)timeline.Value);lastSeek=DateTime.UtcNow;}
   };
   var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
   play=Glyph("\uE769","Пуск / пауза",Toggle);play.Background=Paint("#584673");buttons.Children.Add(Jump(-10));play.IsEnabled=false;DockPanel.SetDock(play,Dock.Left);buttons.Children.Add(play);buttons.Children.Add(Jump(30));
   track=Btn("Аудиодорожка  ⌄",AudioMenu);track.MinWidth=145;track.IsEnabled=false;DockPanel.SetDock(track,Dock.Right);
   var vol=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
   var mute=Glyph("\uE767","Громкость",()=>{volume.Value=volume.Value>0?0:Math.Max(1,lastVolume);});mute.ToolTip="Выключить или включить звук";vol.Children.Add(mute);
   volume=new Slider{Minimum=0,Maximum=100,Value=lastVolume,Width=112,IsMoveToPointEnabled=true,VerticalAlignment=VerticalAlignment.Center};
   vol.Children.Add(volume);volumeLabel=new TextBlock{Text=lastVolume+"%",MinWidth=44,Margin=new Thickness(7,0,12,0),VerticalAlignment=VerticalAlignment.Center};vol.Children.Add(volumeLabel);
   volume.ValueChanged+=(s,e)=>{int v=(int)volume.Value;mute.Content=v==0?"\uE74F":"\uE767";if(v>0)lastVolume=v;volumeLabel.Text=v+"%";if(player!=null){player.SetVolume(v);player.Mute(v==0);}};
   buttons.Children.Add(vol);buttons.Children.Add(track);
   trim=Glyph("\uE8C6","Обрезать",Edit);buttons.Children.Add(trim);panel.Children.Add(buttons);
   editor=new StackPanel{Visibility=Visibility.Collapsed,Margin=new Thickness(0,8,0,0)};
   panel.Children.Add(editor);
   estimate=new TextBlock{HorizontalAlignment=HorizontalAlignment.Center};editor.Children.Add(estimate);
   left=new Slider{ToolTip="Начало"};right=new Slider{ToolTip="Конец"};
   foreach(var slider in new[]{left,right}){
    var line=new DockPanel();line.Children.Add(new TextBlock{Text=(string)slider.ToolTip,Width=68,VerticalAlignment=VerticalAlignment.Center});line.Children.Add(slider);editor.Children.Add(line);
    Follow(slider);slider.ValueChanged+=(s,e)=>Range(slider);
   }
   var tools=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
   tools.Children.Add(Btn("Начало здесь",()=>left.Value=player.Time));tools.Children.Add(Btn("Конец здесь",()=>right.Value=player.Time));
   tools.Children.Add(save=Btn("Сохранить копию",Export,true));tools.Children.Add(Btn("Отмена",Edit));editor.Children.Add(tools);
   Follow(timeline);Follow(volume);
   timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};timer.Tick+=(s,e)=>Tick();
   ContentRendered+=(s,e)=>{if(player==null&&!closed)Start();};
   PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){e.Handled=true;Close();}else if(e.Key==Key.Space&&!(Keyboard.FocusedElement is Button)&&!(Keyboard.FocusedElement is Slider)){e.Handled=true;Toggle();}};
   Closing+=(s,e)=>{closed=true;lifetime.Cancel();timer.Stop();if(player!=null){player.Dispose();player=null;}Clean();};
  }
  async void Start(){
   var ct=lifetime.Token;string input=path;
   try{
    size=new FileInfo(path).Length;
    var media=await System.Threading.Tasks.Task.Run(()=>Core.Probe(path,ct));
    if(closed)return;
    if(media.Audio.Count>1){
     status.Text="Сводим звуковые дорожки для просмотра…";
     temporary=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".mkv");
     try{await System.Threading.Tasks.Task.Run(()=>Mix(path,temporary,media.Audio.Count,ct));mixed=true;input=temporary;}
     catch(OperationCanceledException){throw;}
     catch(Exception err){Core.Log(err.ToString());Clean();if(!closed)MessageBox.Show(this,"Не удалось свести звук. Дорожки доступны отдельно.");}
    }
    if(closed){Clean();return;}
    player=new VlcPlayer(input,video.Handle);player.Play();play.IsEnabled=true;timer.Start();
   }catch(Exception e){Clean();if(!closed){Core.Log(e.ToString());status.Text=e.Message;}}
  }
  void FinishSeek(){
   if(!scrubbing)return;scrubbing=false;
   if(player!=null&&timeline.IsEnabled)player.Seek((long)timeline.Value);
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
   timeline.IsEnabled=length>0&&player.Seekable;
   if(!scrubbing){updating=true;try{
    if(length>0)timeline.Maximum=length;
    timeline.Value=state==6?timeline.Maximum:Math.Min(timeline.Maximum,Math.Max(0,player.Time));
    time.Text=Stamp((long)timeline.Value)+" / "+Stamp(length);
   }finally{updating=false;}}
   if(tick++%5==0||state==6)RefreshTracks();
  }
  void RefreshTracks(){
   var tracks=AudioList();
   var current=tracks.FirstOrDefault(x=>x.Id==player.AudioTrack);
   string signature=String.Join("|",tracks.Select(x=>x.Id+":"+x.Name));
   if(trackSignature!=signature||current==null||current.Id!=selectedTrack){
    trackSignature=signature;selectedTrack=current==null?Int32.MinValue:current.Id;
    track.Content=current==null?"Аудиодорожка  ⌄":current.Name+"  ⌄";
    track.ToolTip=current==null?"Выбор аудиодорожки":current.Name;
   }
   track.IsEnabled=tracks.Any(x=>x.Id>=0);
  }
  System.Collections.Generic.List<VlcPlayer.Track> AudioList(){
   var list=player.Tracks().Where(t=>t.Id>=0).ToList();
   for(int i=0;i<list.Count;i++)list[i].Name=mixed&&i==0?"Все дорожки":"Дорожка "+(mixed?i:i+1);
   return list;
  }
  void AudioMenu(){
   if(player==null)return;
   var menu=new ContextMenu{Style=(Style)Resources[typeof(ContextMenu)],PlacementTarget=track,Placement=PlacementMode.Top};
   foreach(var item in AudioList()){
    var choice=item;
    var m=new MenuItem{Header=(choice.Id==player.AudioTrack?"✓  ":"    ")+choice.Name,Style=(Style)Resources[typeof(MenuItem)]};
    m.Click+=(s,e)=>{if(!player.SetTrack(choice.Id))status.Text="Не удалось переключить дорожку.";else RefreshTracks();};
    menu.Items.Add(m);
   }
   menu.IsOpen=true;
  }
 }
}
