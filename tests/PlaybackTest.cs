using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.Diagnostics;
using GameClips;
class PlaybackTest{
 static void Require(bool ok,string message){if(!ok)throw new Exception(message);}
 static void Wait(Func<bool> ready,string message){
  var until=DateTime.UtcNow.AddSeconds(12);
  while(DateTime.UtcNow<until){if(ready())return;Thread.Sleep(100);}
  throw new Exception(message);
 }
 static void TestPacing(System.Collections.Generic.List<string> command){
  foreach(WorkMode m in Enum.GetValues(typeof(WorkMode))){
   var result=LivePacer.AddFilter(command,m,55555);
   int pos=result.IndexOf("-vf"),original=command.IndexOf("-vf");
   string filter=LivePacer.Filter(m,55555);
   Require(filter.Contains("127.0.0.1")&&filter.EndsWith("speed="+LivePacer.Speed(m).ToString(System.Globalization.CultureInfo.InvariantCulture))&&result.IndexOf("-readrate")==-1,"Invalid live pacing");
   if(original>=0){Require(result[pos+1]==command[original+1]+","+filter,"Missing filter");result[pos+1]=command[original+1];}
   else result.RemoveRange(pos,2);
   Require(result.SequenceEqual(command),"Quality flags changed with performance mode");
   var sample=Forecast.SampleArgs(command,3.2,3);
   int seek=sample.IndexOf("-ss");Require(seek>=0&&sample[seek+1]=="3.2"&&sample[seek+2]=="-i"&&sample[sample.IndexOf("-t")+1]=="3","Invalid probe seek or duration");
   sample.RemoveRange(seek,2);sample.RemoveRange(sample.IndexOf("-t"),2);
   int map=sample.IndexOf("-map");sample.RemoveRange(map,4);sample.InsertRange(map,new[]{"-map","0"});
   sample[sample.IndexOf("-map_metadata")+1]="0";sample[sample.IndexOf("-map_chapters")+1]="0";
   Require(sample.SequenceEqual(command),"Sample changed codec quality flags");
  }
 }
 static string Streams(string file,string map){
  return Core.Run(Core.FFmpeg,new[]{"-nostdin","-v","error","-i",file,"-map",map,"-c","copy","-f","streamhash","-hash","sha256","-"},CancellationToken.None);
 }
 static void TestAudioTail(){
  var ct=CancellationToken.None;
  Core.Run(Core.FFmpeg,new[]{"-nostdin","-v","error","-y","-f","lavfi","-i","testsrc2=size=128x96:rate=30:duration=3","-f","lavfi","-i","sine=frequency=440:sample_rate=48000:duration=2","-f","lavfi","-i","sine=frequency=880:sample_rate=48000:duration=2","-map","0:v","-map","1:a","-map","2:a","-c:v","libx264","-preset","ultrafast","-c:a","aac","audio-tail-base.mp4"},ct);
  var baseMedia=Core.Probe("audio-tail-base.mp4",ct);
  string last=(Int32.Parse(Core.S(baseMedia.Audio[0],"nb_frames"))-1).ToString(System.Globalization.CultureInfo.InvariantCulture);
  foreach(var pair in new[]{new[]{"audio-tail-base.mp4","audio-tail-long.mp4","12000"},new[]{"audio-tail-long.mp4","audio-tail-normal.mp4","1024"}})
   Core.Run(Core.FFmpeg,new[]{"-nostdin","-v","error","-y","-i",pair[0],"-map","0","-c","copy","-bsf:a","setts=duration='if(eq(N,"+last+"),"+pair[2]+",DURATION)'",pair[1]},ct);
  var a=Core.Probe("audio-tail-long.mp4",ct,true);
  var b=Core.Probe("audio-tail-normal.mp4",ct,true);
  Require(Core.Num(Core.S(a.Audio[0],"duration"))-Core.Num(Core.S(b.Audio[0],"duration"))>.10,"Audio regression fixture did not reproduce duration mismatch");
  a.Video["codec_name"]="hevc";b.Video["codec_name"]="hevc"; // video packet data is unchanged by these remuxes
  bool rejected=false;try{Core.Validate(a,b,"HEVC");}catch(IOException){rejected=true;}
  Require(rejected,"Old strict verifier must reject this fixture");
  Core.Validate(a,b,"HEVC",i=>Core.AudioTailMatches("audio-tail-long.mp4","audio-tail-normal.mp4",a,b,i,ct));
  Require(Streams("audio-tail-long.mp4","0:a")==Streams("audio-tail-normal.mp4","0:a"),"AAC payload not identical");
  Core.Run(Core.FFmpeg,new[]{"-nostdin","-v","error","-y","-i","audio-tail-normal.mp4","-map","0","-c","copy","-bsf:a","setts=pts=PTS+240:dts=DTS+240","audio-tail-shifted.mp4"},ct);
  var shifted=Core.Probe("audio-tail-shifted.mp4",ct);
  Require(!Core.AudioTailMatches("audio-tail-long.mp4","audio-tail-shifted.mp4",a,shifted,1,ct),"Shifted AAC timeline accepted");
  Core.Run(Core.FFmpeg,new[]{"-nostdin","-v","error","-y","-i","audio-tail-normal.mp4","-map","0:v","-map","0:a:1","-map","0:a:0","-c","copy","audio-tail-swapped.mp4"},ct);
  var swapped=Core.Probe("audio-tail-swapped.mp4",ct);
  Require(!Core.AudioTailMatches("audio-tail-long.mp4","audio-tail-swapped.mp4",a,swapped,1,ct),"Different AAC content accepted");
  Console.WriteLine("Passed: AAC last-packet duration normalization, unchanged packet/PCM hashes and sync, rejection of shifted/swapped tracks");
  foreach(string path in new[]{"audio-tail-base.mp4","audio-tail-long.mp4","audio-tail-normal.mp4","audio-tail-shifted.mp4","audio-tail-swapped.mp4"})File.Delete(path);
 }
 static void TestLiveSwitch(string input){
  // One running process, two directions plus balanced mode. A slower software
  // encode ensures enough decoded frames remain to observe each acknowledgement.
  var ct=CancellationToken.None;
  var cmd=new[]{"-nostdin","-v","error","-xerror","-i",input,"-map","0:v:0","-map","0:a","-c:v","libx264","-preset","slow","-crf","22","-threads:v","1","-c:a","copy","-vf","scale=960:540,"+Core.ClockFilter,"-fps_mode","passthrough","-enc_time_base:v","1:90000","-video_track_timescale","90000","-progress","pipe:1","-stats_period","0.1","-nostats","-y","live-base.mp4"};
  Core.Run(Core.FFmpeg,cmd,ct);
  cmd[cmd.Length-1]="live-switch.mp4";
  var live=new LivePerformance(WorkMode.Maximum);
  int frame=0,regressed=0,started=0;
  using(var deadline=new CancellationTokenSource(90000)){
   var task=Task.Run(()=>Core.Run(Core.FFmpeg,cmd,deadline.Token,line=>{
    int n;if(line.StartsWith("frame=")&&Int32.TryParse(line.Substring(6).Trim(),out n)){
     if(n<Interlocked.Exchange(ref frame,n))Interlocked.Exchange(ref regressed,1);
     if(n>0&&Interlocked.CompareExchange(ref started,1,0)==0)live.SetMode(WorkMode.Gaming);
    }
   },true,live,true));
   try{
    Action<int> ack=group=>{
     Wait(()=>live.AppliedGroup==group||task.IsCompleted,"FFmpeg live command not acknowledged: "+group);
     if(task.IsFaulted)task.GetAwaiter().GetResult();
     Require(live.AppliedGroup==group&&!task.IsCompleted,"Encoder ended before live command "+group);
    };
    ack(2);
    int first=Volatile.Read(ref frame);
    Wait(()=>Volatile.Read(ref frame)>=first+15||task.IsCompleted,"No progress in gaming mode");
    Require(!task.IsCompleted,"Encoder exited in gaming mode");
    live.SetMode(WorkMode.Balanced);ack(1);
    first=Volatile.Read(ref frame);
    Wait(()=>Volatile.Read(ref frame)>=first+15||task.IsCompleted,"No progress in balanced mode");
    Require(!task.IsCompleted,"Encoder exited in balanced mode");
    live.SetMode(WorkMode.Maximum);
    Wait(()=>live.AppliedGroup==0||task.IsCompleted,"Maximum mode not restored");
    task.GetAwaiter().GetResult();
    Require(live.AppliedGroup==0&&live.Mixed&&regressed==0,"Live mode or frame progress regressed");
   }finally{if(!task.IsCompleted){deadline.Cancel();try{task.GetAwaiter().GetResult();}catch{}}}
  }
  var a=Core.Probe("live-base.mp4",ct,true);var b=Core.Probe("live-switch.mp4",ct,true);
  Require(Core.S(a.Video,"nb_read_frames")==Core.S(b.Video,"nb_read_frames")&&a.Audio.Count==2&&b.Audio.Count==2&&Math.Abs(a.Duration-b.Duration)<.01,"Live switch altered duration, frames or tracks");
  Require(Streams("live-base.mp4","0")==Streams("live-switch.mp4","0")&&Streams(input,"0:a")==Streams("live-switch.mp4","0:a"),"Live switch altered encoded packets or audio");
  File.Delete("live-base.mp4");File.Delete("live-switch.mp4");
  Console.WriteLine("Passed: real FFmpeg live maximum -> gaming -> balanced -> maximum; continuous frames and identical video/audio packet hashes");
 }
 static void TestForecast(string input){
  var j=new Job{Before=1000000};int reads=0;
  Func<int,double> bad=i=>{reads++;return .995;};
  var low=Forecast.Measure(j,"a",15,bad,(done,total)=>{});
  Require(low.ShouldSkip(15)&&!low.ShouldSkip(1)&&Math.Abs(low.Saving-.5)<.001&&reads==5,"Low-saving clip prediction");
  var cached=Forecast.Measure(j,"a",15,bad,(done,total)=>{});
  Require(cached.ShouldSkip(15)&&reads==5,"Forecast cache not reused");
  var borderline=Forecast.Measure(j,"b",15,i=>{reads++;return .875;},(done,total)=>{});
  Require(!borderline.ShouldSkip(15)&&reads==13&&j.ForecastSamples.Length==8,"Borderline prediction not extended");
  // Checkpoint each fragment independent of queue.json. Simulate loss of
  // all in-memory state mid-analysis, and retry after a normal restart.
  var checkpoint=new Job{Id="forecast-"+Guid.NewGuid().ToString("N"),Before=1000000};
  try{
   Forecast.Measure(checkpoint,"checkpoint",15,i=>{if(i==2)throw new OperationCanceledException();return .995;},(done,total)=>{},()=>Forecast.Persist(checkpoint));
   throw new Exception("Expected interrupted analysis");
  }catch(OperationCanceledException){}
  var restored=new Job{Id=checkpoint.Id,Before=checkpoint.Before};Forecast.Restore(restored,"checkpoint");
  Require(restored.ForecastSamples!=null&&restored.ForecastSamples.Length==2,"Interrupted forecast checkpoint not restored");
  int resumed=0;var finished=Forecast.Measure(restored,"checkpoint",15,i=>{resumed++;return .995;},(done,total)=>{},()=>Forecast.Persist(restored));
  Require(resumed==3&&finished.ShouldSkip(15),"Repeated already-measured samples");
  var restarted=new Job{Id=checkpoint.Id,Before=checkpoint.Before};Forecast.Restore(restarted,"checkpoint");
  var reused=Forecast.Measure(restarted,"checkpoint",10,i=>{throw new Exception("Cached fragment re-encoded");},(done,total)=>{});
  Require(reused.FromCache&&reused.ShouldSkip(10),"Completed checkpoint not reused after threshold change");
  Forecast.Restore(restarted,"changed-profile");
  Require(restarted.ForecastSamples==null,"Stale profile cache reused");Forecast.Forget(restarted);
  var migrationOld=@"forecast-v1|C:\clips\test.mp4|123|456|99264000|789|nvenc|HEVC|p7|22|True";
  var migrationNew=@"forecast-v2|C:\clips\test.mp4|123|456|99264000|5AF82A0D4FE2B9EAE211B967332EA97EDFC51C6B328CA35B827E73EAC560DC0D|nvenc|HEVC|p7|22|True";
  Require(Forecast.Compatible(migrationOld,migrationNew)&&!Forecast.Compatible(migrationOld,migrationNew.Replace("|22|","|18|"))&&!Forecast.Compatible(migrationOld,migrationNew.Replace("|456|","|457|")),"Legacy cache migration or invalidation failed");
  var good=Forecast.Measure(j,"c",15,i=>.40,(done,total)=>{});
  Require(!good.ShouldSkip(15)&&Math.Abs(good.Saving-60)<.01,"Good candidate skipped");
  var varied=Forecast.Evaluate(new[]{.5,1.1,.95,1.05,1.0},1000000);
  Require(!varied.ShouldSkip(15),"Variable clip skipped too aggressively");
  var ct=CancellationToken.None;
  var before=Core.Hash(input,ct);
  var args=new[]{"-nostdin","-v","error","-i",input,"-map","0","-map_metadata","0","-map_chapters","0","-c","copy","-c:v","libx264","-preset","fast","-crf","22","-vf",Core.ClockFilter,"-enc_time_base:v","1:90000","-video_track_timescale","90000","-fps_mode","passthrough","-f","mp4","forecast-test.mp4"};
  Core.Run(Core.FFmpeg,Forecast.SampleArgs(args,8.5,3),ct,null,true,new LivePerformance(WorkMode.Maximum),true);
  var media=Core.Probe("forecast-test.mp4",ct,true);
  double seconds=Core.Num(Core.S(media.Video,"duration")),frames=Core.Num(Core.S(media.Video,"nb_read_frames"));
  Require(media.Audio.Count==2&&Math.Abs(seconds-3)<.15&&Math.Abs(frames-90)<=2&&Core.Num(Core.S(media.Video,"bit_rate"))>0,"Actual preflight sample did not preserve streams or duration: audio="+media.Audio.Count+", duration="+seconds+", frames="+frames);
  Require(Core.Hash(input,ct)==before,"Forecast changed source");
  File.Delete("forecast-test.mp4");
  Console.WriteLine("Passed: adaptive forecast, skip guard, threshold, cache, real sample and original file preservation");
 }
 static void TestWorkerParent(string source,string pidfile){
  Core.Tools();
  using(var lifetime=new WorkerLifetime())
  using(var child=Process.Start(new ProcessStartInfo(Core.FFmpeg,Core.Args(new[]{"-nostdin","-v","error","-readrate","1","-i",source,"-f","null","-" })){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden})){
   lifetime.Attach(child);
   File.WriteAllText(pidfile+".tmp",child.Id.ToString());File.Move(pidfile+".tmp",pidfile);
   child.WaitForExit();
  }
 }
 static void TestCrashCleanup(string source){
  string pidfile=Path.GetFullPath("worker-"+Guid.NewGuid().ToString("N")+".pid");
  using(var parent=Process.Start(new ProcessStartInfo(typeof(PlaybackTest).Assembly.Location,Core.Args(new[]{"--worker-parent",source,pidfile})){UseShellExecute=false,CreateNoWindow=true})){
   try{
    Wait(()=>File.Exists(pidfile)||parent.HasExited,"Child worker not started");
    Require(File.Exists(pidfile),"Job object parent failed before creating child");
    using(var child=Process.GetProcessById(Int32.Parse(File.ReadAllText(pidfile)))){
     Require(!child.HasExited&&child.MainWindowHandle==IntPtr.Zero,"Worker is not running invisibly");
     parent.Kill();Require(parent.WaitForExit(5000),"Test parent not terminated");
     Require(child.WaitForExit(7000),"FFmpeg survived parent process termination");
    }
   }finally{
    try{if(!parent.HasExited)parent.Kill();}catch{}
    File.Delete(pidfile);File.Delete(pidfile+".tmp");
   }
  }
  Console.WriteLine("Passed: hidden FFmpeg terminated by Windows when owning process was killed");
 }
 [STAThread] static void Main(string[] args){
  if(args.Length==3&&args[0]=="--worker-parent"){TestWorkerParent(args[1],args[2]);return;}
  Core.Tools();
  TestAudioTail();
  var ct=CancellationToken.None;
  var media=Core.Probe(args[0],ct);
  var job=new Job{Source=args[0],Codec="HEVC",CQ=22,Preset="p7"};
  var legacy=Core.EncodeArgs(job,media,"test.mp4",true);
  job.Engine="nvenc";
  Require(legacy.SequenceEqual(Core.EncodeArgs(job,media,"test.mp4",true))&&legacy.Contains("hevc_nvenc")&&legacy.Contains("p7")&&legacy.Contains("22"),"Legacy profile changed");
  foreach(string engine in new[]{"amf","qsv"})foreach(string format in new[]{"HEVC","AV1"}){
   job.Engine=engine;job.Codec=format;job.Preset=engine=="amf"?"quality":"veryslow";
   var cmd=Core.EncodeArgs(job,media,"test.mp4");
   Require(cmd.Contains(format.ToLowerInvariant()+"_"+engine)&&cmd.Contains(engine=="amf"?"-qp_i":"-global_quality")&&!cmd.Contains("-multipass")&&!cmd.Contains("-cq"),"Wrong engine flags");
   TestPacing(cmd);
   var help=Core.Run(Core.FFmpeg,new[]{"-hide_banner","-h","encoder="+format.ToLowerInvariant()+"_"+engine},ct);
   Require(help.Contains("-preset")&&(engine!="amf"||help.Contains("-qp_i")),"Missing encoder options for "+engine+format);
  }
  TestPacing(legacy);
  job.Engine="nvenc";job.Codec="AV1";job.Preset="p7";TestPacing(Core.EncodeArgs(job,media,"test.mp4",true));
  foreach(WorkMode from in new[]{WorkMode.Gaming,WorkMode.Maximum,WorkMode.Balanced})foreach(WorkMode to in new[]{WorkMode.Gaming,WorkMode.Maximum,WorkMode.Balanced})Require(!PerformancePolicy.NeedsRestart(from,to,false),"Mode switch restarted job");
  Require(PerformancePolicy.NeedsRestart(WorkMode.Maximum,WorkMode.IdleOnly,true),"Idle-only waiting policy");
  TestCrashCleanup(Path.GetFullPath(args[0]));
  Require(PerformancePolicy.Effective(WorkMode.Maximum,true,true)==WorkMode.Gaming&&PerformancePolicy.Effective(WorkMode.Balanced,true,false)==WorkMode.Balanced&&PerformancePolicy.Effective(WorkMode.IdleOnly,true,true)==WorkMode.IdleOnly,"Automatic mode selection");
  Require(PerformancePolicy.Waiting(WorkMode.IdleOnly,false,119999)&&!PerformancePolicy.Waiting(WorkMode.IdleOnly,false,120000)&&PerformancePolicy.Waiting(WorkMode.IdleOnly,true,999999)&&!PerformancePolicy.Waiting(WorkMode.Gaming,true,0),"Idle policy");
  Require(PerformancePolicy.GameNames("Game.exe;game; second.exe").SequenceEqual(new[]{"Game","second"}),"Executable parsing");
  // Exercise actual FFmpeg file pacing without GPU hardware.
  var paceCmd=new[]{"-nostdin","-v","error","-i",args[0],"-t","1.5","-map","0:v:0","-f","framemd5","-"};
  string unpaced=Core.Run(Core.FFmpeg,paceCmd,ct);
  var clock=System.Diagnostics.Stopwatch.StartNew();
  string paced=Core.Run(Core.FFmpeg,paceCmd,ct,null,true,new LivePerformance(WorkMode.Gaming),true);
  Require(unpaced==paced&&clock.Elapsed.TotalSeconds>=2.0,"Pacing lost frames or did not limit reading");
  using(var cancellation=new CancellationTokenSource(250)){
   bool interrupted=false;try{using(PerformancePolicy.Enter(WorkMode.Gaming))Core.Run(Core.FFmpeg,paceCmd,cancellation.Token,null,true,new LivePerformance(WorkMode.Gaming),true);}catch(OperationCanceledException){interrupted=true;}
   Require(interrupted&&PerformancePolicy.Current==WorkMode.Maximum,"Paced process cancellation and scope cleanup");
  }
  TestLiveSwitch(args[0]);
  TestForecast(args[0]);
  Require(LivePacer.Speed(WorkMode.Gaming)==.5&&LivePacer.Speed(WorkMode.Balanced)==2&&PerformancePolicy.EstimateGroup(WorkMode.Gaming)==3,"Gaming throttle or new timing group missing");
  Console.WriteLine("Passed: performance policy, argument integrity, real FFmpeg pacing and cancellation");
  Console.WriteLine("Passed: NVENC compatibility and FFmpeg AMF/QSV options");
  string thumbFile="thumb-fixture.mp4";
  File.Copy(args[0],thumbFile);
  var key=ThumbnailCache.Key(thumbFile);
  var first=ThumbnailCache.Load(thumbFile,0,ct);
  Require(first.Frame!=null&&!first.FromCache&&first.Duration>0&&first.Frame.PixelWidth<=128&&first.Frame.PixelHeight<=72,"Thumbnail extraction failed");
  var cached=ThumbnailCache.Load(thumbFile,first.Duration,ct);
  Require(cached.Frame!=null&&cached.FromCache,"Persistent thumbnail cache not used");
  File.SetLastWriteTimeUtc(thumbFile,File.GetLastWriteTimeUtc(thumbFile).AddSeconds(10));
  Require(ThumbnailCache.Key(thumbFile)!=key,"Changed clip reused cache key");
  var updated=ThumbnailCache.Load(thumbFile,first.Duration,ct);
  Require(updated.Frame!=null&&!updated.FromCache,"Changed clip did not regenerate thumbnail");
  using(var cancelled=new CancellationTokenSource()){cancelled.Cancel();bool cancelledOk=false;try{ThumbnailCache.Load(thumbFile,0,cancelled.Token);}catch(OperationCanceledException){cancelledOk=true;}Require(cancelledOk,"Cancelled thumbnail was loaded");}
  Require(Core.Hash(thumbFile,ct)==Core.Hash(args[0],ct),"Thumbnail changed source bytes");
  string cacheDir=Path.Combine(Core.Data,"thumbnails-v1");
  string oldCache=Path.Combine(cacheDir,key+".jpg"),newCache=Path.Combine(cacheDir,updated.CacheKey+".jpg");
  Require(File.Exists(oldCache)&&File.Exists(newCache),"Missing cache files");
  string otherFile="thumb-other.mp4";File.Copy(args[0],otherFile);
  var other=ThumbnailCache.Load(otherFile,first.Duration,ct);
  string otherCache=Path.Combine(cacheDir,other.CacheKey+".jpg");
  string tempCache=Path.Combine(cacheDir,Guid.NewGuid().ToString("N")+".tmp.jpg");
  string unrelated=Path.Combine(cacheDir,"user-file.jpg");
  File.WriteAllText(tempCache,"stale");File.WriteAllText(unrelated,"do not delete");
  ThumbnailCache.Prune(new[]{thumbFile,thumbFile,otherFile});
  Require(!File.Exists(oldCache)&&!File.Exists(tempCache)&&File.Exists(newCache)&&File.Exists(otherCache)&&File.Exists(unrelated),"Cache pruning lost shared or unrelated files");
  ThumbnailCache.Prune(new[]{thumbFile,thumbFile});
  Require(!File.Exists(otherCache)&&File.Exists(newCache),"Removed clip cache not cleaned");
  Require(ThumbnailCache.Size()==new FileInfo(newCache).Length,"Cache size not accurate");
  ThumbnailCache.DeleteKey(updated.CacheKey);Require(!File.Exists(newCache),"Targeted cache invalidation failed");
  ThumbnailCache.Load(thumbFile,first.Duration,ct);
  ThumbnailCache.Clear();Require(ThumbnailCache.Size()==0&&!File.Exists(newCache)&&File.Exists(unrelated)&&File.Exists(thumbFile),"Cache clear was incomplete or unsafe");
  File.Delete(unrelated);File.Delete(thumbFile);File.Delete(otherFile);
  Console.WriteLine("Passed: thumbnail extraction, persistent cache, changed-file invalidation, cancellation, source integrity, orphan cleanup, shared cache retention, size and safe clear");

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
