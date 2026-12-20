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
  var crop=new CropViewport();
  crop.ZoomAt(2.5,.8,.2);
  Require(Math.Abs(crop.X+.8/crop.Zoom-.8)<.00001&&Math.Abs(crop.Y+.2/crop.Zoom-.2)<.00001,"Cursor anchor moved");
  var bounds=crop.SurfaceBounds(1000,600);
  Require(bounds.Width==2500&&bounds.Height==1500&&Math.Abs((800-bounds.X)/(double)bounds.Width-.8)<.001&&Math.Abs((120-bounds.Y)/(double)bounds.Height-.2)<.001,"Scaled native surface lost cursor anchor");
  crop.Pan(-10,10);
  Require(crop.X<=.60001&&crop.Y==0&&crop.Geometry(1920,1080)=="768x432+1152+0","Crop pan/clamp invalid");
  bounds=crop.SurfaceBounds(1000,600);Require(bounds.X==-1500&&bounds.Y==0,"Native surface pan not clamped");
  crop.ZoomAt(100,.5,.5);Require(crop.Zoom==2.5,"Zoom limit not enforced");
  crop.ZoomAt(1,.5,.5);Require(crop.X==0&&crop.Y==0&&crop.Geometry(1920,1080)=="","Zoom reset invalid");
  Console.WriteLine("Passed: cursor anchored zoom, 250% limit, pan and reset");
  Core.Tools();
  var ct=CancellationToken.None;
  PreviewWindow.Cut(args[0],"testcut.mp4",1100,3500,ct);
  Require(Core.Probe("testcut.mp4",ct).Audio.Count==2,"Trim lost tracks");
  string replaceSource="replace-fixture.mp4",replaceOutput="replace-fragment.mp4";
  File.Copy(args[0],replaceSource);
  File.Copy("testcut.mp4",replaceOutput);
  var hash=Core.Hash(replaceSource,ct);
  bool rejected=false;try{PreviewWindow.ReplaceTrim(replaceSource,replaceOutput,replaceSource,"wrong",ct);}catch(IOException){rejected=true;}
  Require(rejected&&Core.Hash(replaceSource,ct)==hash&&File.Exists(replaceOutput),"Changed source was overwritten");
  var backup=PreviewWindow.ReplaceTrim(replaceSource,replaceOutput,replaceSource,hash,ct);
  Require(Core.Hash(backup,ct)==hash&&Math.Abs(Core.Probe(replaceSource,ct).Duration-2.4)<.3&&Core.Probe(replaceSource,ct).Audio.Count==2,"Trim replacement not verified");
  File.Delete(backup);File.Delete(replaceSource);
  File.Copy(args[0],"replace-fixture.mkv");File.Copy("testcut.mp4",replaceOutput);
  File.Copy(args[0],replaceSource);
  rejected=false;try{PreviewWindow.ReplaceTrim("replace-fixture.mkv",replaceOutput,replaceSource,hash,ct);}catch(IOException){rejected=true;}
  Require(rejected&&File.Exists("replace-fixture.mkv")&&Core.Hash(replaceSource,ct)==hash,"Existing target was overwritten");
  File.Delete("replace-fixture.mkv");File.Delete(replaceSource);File.Delete(replaceOutput);
  Console.WriteLine("Passed: validated atomic trim replacement, original backup, changed and existing target protection");
  Core.Run(Core.FFmpeg,new[]{"-nostdin","-v","error","-xerror","-f","lavfi","-i","testsrc2=size=128x96:rate=30:duration=2","-vf","setpts='if(eq(N,10),PTS-1,PTS)',"+Core.ClockFilter,"-enc_time_base:v","1:90000","-fps_mode","passthrough","-c:v","libx264","testclock.mp4"},ct);
  Require(Core.S(Core.Probe("testclock.mp4",ct,true).Video,"nb_read_frames")=="60","Timestamp repair lost frames");
  Console.WriteLine("Passed: duplicate timestamps and cut");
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
  var before=Core.Hash(args[0],ct);
  using(var p=new LivePlayer(args[0],IntPtr.Zero,2,true)){
   p.Play();
   try{Wait(()=>{p.Sync();return p.State==3&&p.AudioTrack==LivePlayer.AllTracks&&p.ActiveMixChannels==2;},"Both live audio tracks did not start");}catch{Console.WriteLine(p.Diagnostic);throw;}
   p.Seek(6000);
   try{Wait(()=>{p.Sync();return p.Time>=5500&&p.ActiveMixChannels==2;},"Live audio did not synchronize after seek");}catch{Console.WriteLine(p.Diagnostic);throw;}
   p.Pause(true);
   Wait(()=>{p.Sync();return p.State==4;},"Live pause failed");
   p.Pause(false);
   Wait(()=>{p.Sync();return p.State==3;},"Live resume failed");
   var tracks=p.Tracks().Where(t=>t.Id>=0).ToArray();
   Require(p.SetTrack(tracks[1].Id),"Live individual track failed");
   Wait(()=>p.AudioTrack==tracks[1].Id&&p.ActiveMixChannels==0,"Live individual track not selected");
   Require(p.SetTrack(LivePlayer.AllTracks),"Cannot return to all tracks");
   try{Wait(()=>{p.Sync();return p.ActiveMixChannels==2;},"Could not restore live mix");}catch{Console.WriteLine(p.Diagnostic);throw;}
   var until=DateTime.UtcNow.AddSeconds(4);
   while(DateTime.UtcNow<until){p.Sync();Thread.Sleep(100);}
   Require(p.ActiveMixChannels==2&&p.DriftResyncs==0,"Live mix became unstable: "+p.Diagnostic);

  }
  Require(Core.Hash(args[0],ct)==before,"The original was modified");
  Console.WriteLine("Passed: live multi-track playback, seek, pause, track selection, original intact");
  using(var f=new FileStream(args[0],FileMode.Open,FileAccess.ReadWrite,FileShare.None)){}
  Console.WriteLine("Passed: player releases clip after closing");
 }
}
