using System;
using System.Collections.Generic;
using System.Linq;

namespace GameClips {
 // Each secondary instance decodes just one audio stream from the original media.
 // Windows mixes these audio outputs; the primary video is the shared clock.
 public sealed class LivePlayer:IDisposable {
  public const int AllTracks=int.MinValue;
  readonly VlcPlayer main;
  readonly string path;
  readonly bool dummy;
  readonly int count;
  readonly List<Channel> channels=new List<Channel>();
  sealed class Channel { public VlcPlayer Player;public int Index;public bool Ready;public long LastSync,DriftSince,LastRate;public double Drift,Rate=1; }
  bool all,muted,paused;
  int volume=80,chosen=-1;
  long lastSeek,bufferedAt;
  public int DriftResyncs{get;private set;}
  public LivePlayer(string path,IntPtr hwnd,int count,bool dummy=false){
   this.path=path;this.count=count;this.dummy=dummy;all=count>1;
   main=new VlcPlayer(path,hwnd,dummy,false,count>0?0:-1);
  }
  public int State{get{return main.State;}}
  public long Time{get{return main.Time;}}
  public long Duration{get{return main.Duration;}}
  public bool Seekable{get{return main.Seekable;}}
  public int AudioTrack{get{return all?AllTracks:main.AudioTrack;}}
  public int ActiveMixChannels{get{return (all?1:0)+channels.Count(x=>x.Ready);}}
  public string Diagnostic {get{return "main="+main.State+"/"+main.Time+"/"+main.AudioTrack+" tracks="+main.Tracks().Count+"; "+String.Join("; ",channels.Select(c=>"audio"+c.Index+"="+c.Player.State+"/"+c.Player.Time+"/"+c.Player.AudioTrack+" tracks="+c.Player.Tracks().Count+" ready="+c.Ready));}}
  public List<VlcPlayer.Track> Tracks(){return main.Tracks();}
  public bool Zoom(CropViewport crop){return main.Zoom(crop);}
  static long Now{get{return DateTime.UtcNow.Ticks/TimeSpan.TicksPerMillisecond;}}
  void AddChannels(){
   if(!all||channels.Count>0)return;
   var tracks=main.Tracks().Where(t=>t.Id>=0).ToArray();
   if(tracks.Length<count)return;
   try{
    for(int i=1;i<count;i++){
     var p=new VlcPlayer(path,IntPtr.Zero,dummy,true,-1,main,tracks[i].Id);
     var c=new Channel{Player=p,Index=i};channels.Add(c);
     p.SetVolume(0);p.Mute(true);p.Play();p.Mute(true);
    }
   }catch{ClearChannels();all=false;throw;}
  }
  void ClearChannels(){
   foreach(var c in channels)c.Player.Dispose();channels.Clear();
  }
  public void Play(){paused=false;main.Play();ApplyVolume();}
  public void Stop(){main.Stop();ClearChannels();if(all)chosen=-1;}
  public void Pause(bool pause){
   paused=pause;main.Pause(pause);
   foreach(var c in channels)if(c.Ready){c.Player.Pause(pause);if(pause){SetRate(c,1);c.Drift=0;c.DriftSince=0;}}
  }
  public void Seek(long position){
   main.Seek(position);lastSeek=Now;
   foreach(var c in channels){
    c.Player.Mute(true);c.Ready=false;SetRate(c,1);c.Drift=0;c.DriftSince=0;
    if(c.Player.Seekable)c.Player.Seek(position);
    c.LastSync=lastSeek;
   }
  }
  public bool SetTrack(int id){
   var tracks=main.Tracks().Where(t=>t.Id>=0).ToArray();
   if(id==AllTracks){
    if(tracks.Length<2||!main.SetTrack(tracks[0].Id))return false;
    all=true;chosen=tracks[0].Id;ApplyVolume();return true;
   }
   if(!main.SetTrack(id))return false;
   chosen=id;all=false;ClearChannels();ApplyVolume();return true;
  }
  public void SetVolume(int value){volume=Math.Max(0,Math.Min(100,value));ApplyVolume();}
  public void Mute(bool value){muted=value;ApplyVolume();}
  void ApplyVolume(){
   int level=all?Math.Max(0,volume/Math.Max(1,count)):volume;
   main.SetVolume(level);main.Mute(muted||volume==0);
   foreach(var c in channels){c.Player.SetVolume(level);c.Player.Mute(muted||volume==0||!c.Ready);}
  }
  static void SetRate(Channel c,double rate){
   if(Math.Abs(c.Rate-rate)<.009)return;
   if(c.Player.SetRate(rate)){c.Rate=rate;c.LastRate=Now;}
  }
  // Native timestamps update in coarse steps; never hard-seek on a single sample.
  // Normal drift is recovered gradually via the secondary audio playback clock.
  void Adjust(Channel c,long time,long now){
   var p=c.Player;if(p.Time<0||now-lastSeek<1000||now-c.LastSync<900)return;
   double error=p.Time-time;
   c.Drift=c.Drift*.82+error*.18;
   if(Math.Abs(c.Drift)>1450){
    if(c.DriftSince==0)c.DriftSince=now;
    if(now-c.DriftSince>1800&&p.Seekable){
     p.Mute(true);SetRate(c,1);p.Seek(time);c.Ready=false;c.LastSync=now;c.Drift=0;c.DriftSince=0;DriftResyncs++;
    }
   }else c.DriftSince=0;
   if(c.Ready&&now-c.LastRate>800){
    double rate=Math.Abs(c.Drift)<90?1:Math.Max(.965,Math.Min(1.035,1-c.Drift/8500.0));
    SetRate(c,rate);
   }
  }
  public void Sync(){
   int state=main.State;
   if(state==5||state==6||state==7){if(channels.Count>0)ClearChannels();return;}
   if(state!=3&&state!=4){
    if(bufferedAt==0)bufferedAt=Now;
    if(Now-bufferedAt>600)foreach(var c in channels)if(c.Ready&&c.Player.State==3)c.Player.Pause(true);
    return;
   }
   bufferedAt=0;
   if(all&&chosen<0){
    var t=main.Tracks().FirstOrDefault(x=>x.Id>=0);
    if(t!=null&&main.SetTrack(t.Id)){chosen=t.Id;ApplyVolume();}
   }
   if(!all){if(chosen>=0&&main.AudioTrack!=chosen)main.SetTrack(chosen);return;}
   AddChannels();
   long time=main.Time,now=Now;
   if(time<0)return;
   foreach(var c in channels){
    var p=c.Player;
    if((p.State==6||p.State==5)&&now-c.LastSync>800){
     // An ended input is not ready: restart with default stream selection once,
     // then switch by the actual VLC track ID after opening.
     p.Dispose();p=new VlcPlayer(path,IntPtr.Zero,dummy,true,-1,main);c.Player=p;
     p.Play();p.Mute(true);c.Ready=false;c.LastSync=now;c.Rate=1;c.Drift=0;c.DriftSince=0;
    }
    if(p.State!=3&&p.State!=4)continue;
    var tracks=p.Tracks().Where(t=>t.Id>=0).ToArray();
    if(c.Index>=tracks.Length)continue;
    if(p.AudioTrack!=tracks[c.Index].Id){
     p.Mute(true);c.Ready=false;
     if(!p.SetTrack(tracks[c.Index].Id))continue;
    }
    if(!c.Ready){
     if(now-c.LastSync<350)continue;
     if(Math.Abs(p.Time-time)>350&&p.Seekable){p.Seek(time+100);c.LastSync=now;continue;}
     c.Ready=true;p.Pause(paused||state==4);c.Drift=0;c.DriftSince=0;ApplyVolume();
    }else{
     if((paused||state==4)&&p.State==3)p.Pause(true);
     else if(!paused&&state==3&&p.State==4)p.Pause(false);
     if(!paused&&state==3&&p.State==3)Adjust(c,time,now);
    }
   }
  }
  public void Dispose(){ClearChannels();main.Dispose();}
 }
}
