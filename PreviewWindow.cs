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
  public PreviewWindow(string file){
   path=file;Title=Path.GetFileName(file);
   Width=Math.Min(1100,SystemParameters.WorkArea.Width*.88);Height=Math.Min(760,SystemParameters.WorkArea.Height*.88);
   MinWidth=560;MinHeight=350;WindowStartupLocation=WindowStartupLocation.CenterOwner;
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
    if(!scrubbing)player.Seek((long)timeline.Value);
   };
   var buttons=new DockPanel{LastChildFill=true};
   play=Btn("Пауза",Toggle,true);play.Width=100;play.IsEnabled=false;DockPanel.SetDock(play,Dock.Left);buttons.Children.Add(play);
   track=Btn("Аудиодорожка  ⌄",AudioMenu);track.MinWidth=145;track.IsEnabled=false;DockPanel.SetDock(track,Dock.Right);buttons.Children.Add(track);
   var vol=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
   var mute=Btn("Звук",()=>{volume.Value=volume.Value>0?0:Math.Max(1,lastVolume);});mute.ToolTip="Выключить или включить звук";vol.Children.Add(mute);
   volume=new Slider{Minimum=0,Maximum=100,Value=lastVolume,Width=112,IsMoveToPointEnabled=true,VerticalAlignment=VerticalAlignment.Center};
   vol.Children.Add(volume);volumeLabel=new TextBlock{Text=lastVolume+"%",MinWidth=44,Margin=new Thickness(7,0,12,0),VerticalAlignment=VerticalAlignment.Center};vol.Children.Add(volumeLabel);
   volume.ValueChanged+=(s,e)=>{int v=(int)volume.Value;if(v>0)lastVolume=v;volumeLabel.Text=v+"%";if(player!=null){player.SetVolume(v);player.Mute(v==0);}};
   buttons.Children.Add(vol);panel.Children.Add(buttons);
   timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};timer.Tick+=(s,e)=>Tick();
   ContentRendered+=(s,e)=>{if(player==null&&!closed)Start();};
   PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){e.Handled=true;Close();}else if(e.Key==Key.Space&&!(Keyboard.FocusedElement is Button)&&!(Keyboard.FocusedElement is Slider)){e.Handled=true;Toggle();}};
   Closing+=(s,e)=>{closed=true;timer.Stop();if(player!=null){player.Dispose();player=null;}};
  }
  void Start(){
   try{player=new VlcPlayer(path,video.Handle);player.Play();play.IsEnabled=true;timer.Start();}
   catch(Exception e){Core.Log(e.ToString());status.Text=e.Message;if(player!=null){player.Dispose();player=null;}}
  }
  void FinishSeek(){
   if(!scrubbing)return;scrubbing=false;
   if(player!=null&&timeline.IsEnabled)player.Seek((long)timeline.Value);
  }
  void Toggle(){
   if(player==null)return;
   try{
    int state=player.State;
    if(state==3||state==1||state==2){player.Pause(true);play.Content="Пуск";}
    else if(state==4){player.Pause(false);play.Content="Пауза";}
    else {player.Stop();player.Play();volumeApplied=false;play.Content="Пауза";}
   }catch(Exception e){status.Text=e.Message;Core.Log(e.ToString());}
  }
  static string Stamp(long milliseconds){
   var t=TimeSpan.FromMilliseconds(Math.Max(0,milliseconds));
   return t.TotalHours>=1?string.Format("{0:00}:{1:00}:{2:00}",(int)t.TotalHours,t.Minutes,t.Seconds):string.Format("{0:00}:{1:00}",t.Minutes,t.Seconds);
  }
  void Tick(){
   if(player==null)return;int state=player.State;
   if(state==7){status.Text="Не удалось воспроизвести файл.";timer.Stop();play.IsEnabled=false;return;}
   if(state==3&&!volumeApplied){player.SetVolume((int)volume.Value);player.Mute(volume.Value==0);volumeApplied=true;}
   play.Content=state==3||state==1||state==2?"Пауза":"Пуск";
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
   var tracks=player.Tracks();
   var current=tracks.FirstOrDefault(x=>x.Id==player.AudioTrack);
   string signature=String.Join("|",tracks.Select(x=>x.Id+":"+x.Name));
   if(trackSignature!=signature||current==null||current.Id!=selectedTrack){
    trackSignature=signature;selectedTrack=current==null?Int32.MinValue:current.Id;
    track.Content=current==null?"Аудиодорожка  ⌄":current.Id<0?"Без звука  ⌄": "Дорожка "+(tracks.Where(x=>x.Id>=0).ToList().FindIndex(x=>x.Id==current.Id)+1)+"  ⌄";
    track.ToolTip=current==null?"Выбор аудиодорожки":current.Name;
   }
   track.IsEnabled=tracks.Any(x=>x.Id>=0);
  }
  void AudioMenu(){
   if(player==null)return;
   var menu=new ContextMenu{Style=(Style)Resources[typeof(ContextMenu)],PlacementTarget=track,Placement=PlacementMode.Top};
   foreach(var item in player.Tracks()){
    var choice=item;
    var m=new MenuItem{Header=(choice.Id==player.AudioTrack?"✓  ":"    ")+choice.Name,Style=(Style)Resources[typeof(MenuItem)]};
    m.Click+=(s,e)=>{if(!player.SetTrack(choice.Id))status.Text="Не удалось переключить дорожку.";else RefreshTracks();};
    menu.Items.Add(m);
   }
   menu.IsOpen=true;
  }
 }
}
