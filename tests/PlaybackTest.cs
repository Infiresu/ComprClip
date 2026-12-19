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
