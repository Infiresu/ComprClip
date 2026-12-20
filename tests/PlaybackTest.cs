using System;
using System.IO;
using System.Threading;
using System.Linq;
using GameClips;
class PlaybackTest{
 static void Require(bool ok,string message){if(!ok)throw new Exception(message);}
 static void Wait(Func<bool> ready,string message){
  var until=DateTime.UtcNow.AddSeconds(12);
  while(DateTime.UtcNow<until){if(ready())return;Thread.Sleep(100);}
  throw new Exception(message);
 }
 static void Main(string[] args){
  Core.Tools();
  var ct=CancellationToken.None;
  PreviewWindow.Mix(args[0],"testmix.mkv",2,ct);
  var mix=Core.Probe("testmix.mkv",ct);
  Require(mix.Audio.Count==3,"Missing mix");
  PreviewWindow.Cut(args[0],"testcut.mp4",1100,3500,ct);
  Require(Core.Probe("testcut.mp4",ct).Audio.Count==2,"Trim lost tracks");
  Core.Run(Core.FFmpeg,new[]{"-nostdin","-v","error","-xerror","-f","lavfi","-i","testsrc2=size=128x96:rate=30:duration=2","-vf","setpts='if(eq(N,10),PTS-1,PTS)',"+Core.ClockFilter,"-enc_time_base:v","1:90000","-fps_mode","passthrough","-c:v","libx264","testclock.mp4"},ct);
  Require(Core.S(Core.Probe("testclock.mp4",ct,true).Video,"nb_read_frames")=="60","Timestamp repair lost frames");
  Console.WriteLine("Passed: duplicate timestamps, mix and cut");
  using(var p=new VlcPlayer(args[0],IntPtr.Zero,true)){
   p.Play();Wait(()=>p.State==3&&p.Duration>0&&p.Tracks().Count(x=>x.Id>=0)==2,"Failed to start playing two-track clip");
   var tracks=p.Tracks().Where(x=>x.Id>=0).ToArray();
   Require(p.Seekable,"Video is not seekable");
   p.Seek(6000);Wait(()=>p.Time>=5500,"Seek failed");
   Require(p.SetTrack(tracks[1].Id),"Cannot select second audio track");
   Wait(()=>p.AudioTrack==tracks[1].Id,"Audio track did not change");
   p.Pause(true);Wait(()=>p.State==4,"Pause failed");
   p.SetVolume(40);p.Mute(false);
   p.Pause(false);Wait(()=>p.State==3,"Resume failed");
   Console.WriteLine("Passed: playback, seek, pause/resume, two audio tracks and track change");
  }
  using(var f=new FileStream(args[0],FileMode.Open,FileAccess.ReadWrite,FileShare.None)){}
  Console.WriteLine("Passed: player releases clip after closing");
 }
}
