using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using System.Text.RegularExpressions;

namespace GameClips {
 public class Job {
  public string Engine{get;set;}
  public string Id {get;set;} public string Source {get;set;} public string Output {get;set;}
  public string Codec {get;set;} public string Preset {get;set;} public int CQ {get;set;} public int MinSaving {get;set;}
  public bool Test {get;set;} public string State {get;set;} public string Note {get;set;}
  public long Before {get;set;} public long After {get;set;} public string SourceHash {get;set;} public string OutputHash {get;set;}
  public string Backup {get;set;} public string Target {get;set;}
  public long Created {get;set;} public long Modified {get;set;}
  public double Duration {get;set;}
  public bool? ProfileFast{get;set;}
  public string ForecastKey{get;set;} public double[] ForecastSamples{get;set;} public bool ForecastSkipped{get;set;}
 }
 public class CompressionSample {
  public string Engine{get;set;}
  public string Id{get;set;} public string Codec{get;set;} public string Preset{get;set;}
  public int CQ{get;set;} public bool Fast{get;set;} public int Performance{get;set;}
  public long Before{get;set;} public long After{get;set;}
  public double Duration{get;set;} public double Seconds{get;set;}
  public static CompressionSample From(Job j,double seconds,bool fast,int performance=0){
   return new CompressionSample{Engine=j.Engine,Id=j.Id,Codec=j.Codec,Preset=j.Preset,CQ=j.CQ,Fast=fast,Performance=performance,Before=j.Before,After=j.After,Duration=j.Duration,Seconds=seconds};
  }
 }
 public class QueueData { public List<string> Roots {get;set;} public List<Job> Jobs {get;set;}
  public List<CompressionSample> History{get;set;}
  public bool LogHistoryImported{get;set;}
  public QueueData(){Roots=new List<string>();Jobs=new List<Job>();History=new List<CompressionSample>();}
 }
 public static class LogHistory {
  // The legacy logger writes a fully quoted NVENC command and, at the end of
  // each job, elapsed wall time and final state. A command alone is not proof of success.
  public static int Import(QueueData q,IEnumerable<string> lines){
   if(q.History==null)q.History=new List<CompressionSample>();
   var existing=new HashSet<string>(q.History.Select(x=>x.Id),StringComparer.OrdinalIgnoreCase);
   var jobs=q.Jobs.Where(j=>!j.Test&&(j.State=="Готов"||j.State=="Заменён")&&j.Before>0&&j.After>0).ToList();
   var byId=jobs.Where(j=>!String.IsNullOrEmpty(j.Id)).GroupBy(j=>j.Id,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.First(),StringComparer.OrdinalIgnoreCase);
   string id=null,source=null,codec=null,preset=null;int cq=0;bool fast=false;DateTime started=DateTime.MinValue;
   var imported=new Dictionary<string,CompressionSample>(StringComparer.OrdinalIgnoreCase);
   foreach(string line in lines){
    if(line.Length<21)continue;
    DateTime stamp;if(!DateTime.TryParseExact(line.Substring(0,19),"yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture,DateTimeStyles.None,out stamp))continue;
    string message=line.Substring(20);
    if(message.StartsWith("ffmpeg.exe ",StringComparison.OrdinalIgnoreCase)){
     var args=Regex.Matches(message,@"\x22([^\x22]*)\x22").Cast<Match>().Select(m=>m.Groups[1].Value).ToArray();
     Func<string,string> arg=key=>{int i=Array.IndexOf(args,key);return i>=0&&i+1<args.Length?args[i+1]:null;};
     string encoder=arg("-c:v");
     if(encoder!="hevc_nvenc"&&encoder!="av1_nvenc")continue;
     // Exclude the NVENC self-test and trim jobs.
     var target=Regex.Match(args.LastOrDefault()??"",@"\.__gcc_(HEVC|AV1)_CQ\d+_([a-zA-Z0-9-]+)\.mp4(?:\.partial\.mp4)?$",RegexOptions.IgnoreCase);
     if(!target.Success)continue;
     id=target.Groups[2].Value;source=arg("-i");codec=encoder=="hevc_nvenc"?"HEVC":"AV1";preset=arg("-preset");Int32.TryParse(arg("-cq"),out cq);fast=arg("-multipass")=="disabled";started=stamp;
    }else if(message.StartsWith("Время задания: ")){
     var finish=Regex.Match(message,@"^Время задания: (.+?) / (.+?)\s*$");
     TimeSpan elapsed;Job job;
     if(id!=null&&finish.Success&&finish.Groups[2].Value=="Готов"&&TimeSpan.TryParse(finish.Groups[1].Value,CultureInfo.InvariantCulture,out elapsed)&&elapsed.TotalSeconds>0&&elapsed.TotalHours<48&&stamp>=started&&(stamp-started).TotalSeconds<=elapsed.TotalSeconds+3&&byId.TryGetValue(id,out job)&&!existing.Contains(id)&&String.Equals(job.Source,source,StringComparison.OrdinalIgnoreCase)&&job.Codec==codec&&job.CQ==cq){
      var sample=CompressionSample.From(job,elapsed.TotalSeconds,fast);sample.Preset=preset??job.Preset;
      imported[id]=sample;
     }
     id=null;source=null;started=DateTime.MinValue;
    }
   }
   // Existing measured samples have precedence. Import at most the newest 150
   // available legacy samples, then retain existing measurements.
   var combined=imported.Values.Concat(q.History).ToList();
   q.History=combined.Skip(Math.Max(0,combined.Count-150)).ToList();
   return imported.Count;
  }
 }
 public sealed class QueueEstimate {
  public double Seconds,Bytes,OriginalBytes;
  public bool OriginalKnown=true;
  public Dictionary<Job,double> TimeByJob=new Dictionary<Job,double>();
  public bool TimeKnown=true,SizeKnown=true;
  public int Remaining;
  static bool Pending(Job j){return j.State=="Ожидает"||j.State=="Ошибка"||j.State=="Обработка";}
  static List<CompressionSample> Comparable(IEnumerable<CompressionSample> history,Job j,bool fast){
   var same=history.Where(x=>(x.Engine??"nvenc")==(j.Engine??"nvenc")&&x.Codec==j.Codec).ToList();
   var exact=same.Where(x=>x.CQ==j.CQ&&x.Preset==j.Preset&&x.Fast==fast).ToList();
   var quality=same.Where(x=>x.CQ==j.CQ).ToList();
   return exact.Count>0?exact:quality.Count>0?quality:same;
  }
  public static QueueEstimate Calculate(QueueData q,bool fast,Job active=null,double progress=0,double elapsed=0,long activeBytes=0,int performance=0,int activePerformance=-1,bool activeMixed=false){
   var result=new QueueEstimate();
   var history=(q.History??new List<CompressionSample>()).Where(x=>x!=null&&x.Before>0&&x.After>0).ToList();
   // Earlier versions stored verified sizes but not wall-clock seconds.
   var recorded=new HashSet<string>(history.Select(x=>x.Id));
   var sizes=history.Concat(q.Jobs.Where(j=>!j.Test&&(j.State=="Готов"||j.State=="Заменён")&&j.Before>0&&j.After>0&&!recorded.Contains(j.Id)).Select(j=>CompressionSample.From(j,0,fast))).ToList();
   var timing=history.Where(x=>x.Seconds>0&&!Double.IsInfinity(x.Seconds)&&!Double.IsNaN(x.Seconds)).ToList();
   var ratioCache=new Dictionary<string,List<CompressionSample>>();var timingCache=new Dictionary<string,List<CompressionSample>>();
   foreach(var j in q.Jobs.Where(j=>!j.Test)){
    long before=j==active?Math.Max(j.Before,activeBytes):j.Before;
    if(before<=0)result.OriginalKnown=false;else result.OriginalBytes+=before;
    if(!Pending(j)){
     long known=(j.State=="Готов"||j.State=="Заменён")&&j.After>0?j.After:before;
     if(known<=0)result.SizeKnown=false;else result.Bytes+=known;continue;
    }
    result.Remaining++;
    string key=(j.Engine??"nvenc")+"|"+j.Codec+"|"+j.CQ+"|"+j.Preset+"|"+fast;
    List<CompressionSample> ratios;if(!ratioCache.TryGetValue(key,out ratios))ratioCache[key]=ratios=Comparable(sizes,j,fast);
    if(before<=0||ratios.Count==0)result.SizeKnown=false;
    else{
     double ratio=ratios.Sum(x=>(double)x.After)/ratios.Sum(x=>(double)x.Before);
     result.Bytes+=before*(ratio<=1-j.MinSaving/100.0?Math.Min(1,ratio):1);
    }
    int speed=j==active&&activePerformance>=0?activePerformance:performance;
    string timeKey=key+"|"+speed;
    List<CompressionSample> samples;if(!timingCache.TryGetValue(timeKey,out samples))timingCache[timeKey]=samples=Comparable(timing.Where(x=>x.Performance==speed),j,fast);
    bool fallback=speed>0&&samples.Count==0;
    if(fallback)samples=Comparable(timing.Where(x=>x.Performance==0),j,fast);
    double seconds=-1;
    var durationSamples=samples.Where(x=>x.Duration>0).ToList();
    if(j.Duration>0&&durationSamples.Count>0)seconds=j.Duration*durationSamples.Sum(x=>x.Seconds)/durationSamples.Sum(x=>x.Duration);
    else if(before>0&&samples.Count>0)seconds=before*samples.Sum(x=>x.Seconds)/samples.Sum(x=>(double)x.Before);
    if(fallback&&j.Duration>0&&seconds>=0)seconds=Math.Max(seconds,2*j.Duration/(speed==1?2:speed==3?0.5:1));
    else if(fallback)seconds=-1;
    if(j==active){
     double fraction=Math.Max(0,Math.Min(1,progress/100));
     if(activeMixed){if(seconds>=0)seconds*=1-fraction;}
     else if(fraction>=.1&&elapsed>=3){
      double observed=elapsed*(1-fraction)/fraction;
      seconds=seconds<0?observed:.5*Math.Max(0,seconds-elapsed)+.5*observed;
     }else if(seconds>=0)seconds=Math.Max(0,seconds-elapsed);
    }
    if(seconds<0||Double.IsNaN(seconds)||Double.IsInfinity(seconds)){result.TimeKnown=false;result.TimeByJob[j]=-1;}
    else {result.Seconds+=seconds;result.TimeByJob[j]=seconds;}
   }
   return result;
  }
 }
 public static class Core {
  public static readonly string Home=AppDomain.CurrentDomain.BaseDirectory;
  public static readonly string Data=Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ComprClip")).FullName;
  public static readonly string StatePath=Path.Combine(Data,"queue.json");
  public static readonly JavaScriptSerializer Json=new JavaScriptSerializer{MaxJsonLength=int.MaxValue,RecursionLimit=100};
  static readonly object LogLock=new object();
  public static string FFmpeg, FFprobe, FFplay;
  public static string Find(string tool) {
   foreach(string p in new[]{Path.Combine(Home,"bin",tool+".exe"),Path.Combine(Home,tool+".exe")})
    if(File.Exists(p))return p;
   foreach(string dir in (Environment.GetEnvironmentVariable("PATH")??"").Split(new[]{';'})){
    try{string p=Path.Combine(dir.Trim().Trim(new[]{'"'}),tool+".exe");if(File.Exists(p))return p;}catch{}
   }return null;
  }
  public static bool Tools(){FFmpeg=Find("ffmpeg");FFprobe=Find("ffprobe");FFplay=Find("ffplay");return FFmpeg!=null&&FFprobe!=null;}
  public static void Log(string s){lock(LogLock){try{File.AppendAllText(Path.Combine(Data,"compressor.log"),DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+" "+s+Environment.NewLine,new UTF8Encoding(false));}catch{}}}
  public static QueueData Load(){
   if(!File.Exists(StatePath))return new QueueData();
   var q=Json.Deserialize<QueueData>(File.ReadAllText(StatePath,Encoding.UTF8));
   if(!q.LogHistoryImported){
    try{
     string log=Path.Combine(Data,"compressor.log");
     if(File.Exists(log)){
      int count=LogHistory.Import(q,File.ReadLines(log,Encoding.UTF8));q.LogHistoryImported=true;
      Save(q);Log("Импорт времени из журнала: "+count+" заданий");
     }
    }catch(Exception e){Log("Импорт истории: "+e.Message);}
   }
   return q;
  }
  public static void Save(QueueData q){
   string tmp=StatePath+".tmp";
   File.WriteAllText(tmp,Json.Serialize(q),new UTF8Encoding(false));
   if(File.Exists(StatePath))File.Replace(tmp,StatePath,StatePath+".bak",true);else File.Move(tmp,StatePath);
  }
  // Windows CommandLineToArgvW-compatible quoting, including trailing backslashes.
  public static string Quote(string s){
   if(s==null)s=""; var b=new StringBuilder();b.Append('"');int sl=0;
   foreach(char c in s){if(c=='\\'){sl++;continue;}if(c=='"'){b.Append('\\',sl*2+1);b.Append('"');}else{b.Append('\\',sl);b.Append(c);}sl=0;}
   b.Append('\\',sl*2);b.Append('"');return b.ToString();
  }
  public static string Args(IEnumerable<string> a){return string.Join(" ",a.Select(Quote));}
  public static string Run(string exe,IEnumerable<string> args,CancellationToken cancel,Action<string> progress=null,bool logCommand=true,LivePerformance live=null,bool paced=false){
   cancel.ThrowIfCancellationRequested();
   if(paced&&live==null)live=new LivePerformance(PerformancePolicy.Current);
   using(var pacer=paced?new LivePacer(live):null){
   string cmd=Args(pacer==null?args:pacer.Arguments(args));if(logCommand)Log(Path.GetFileName(exe)+" "+cmd);
   var stdout=new StringBuilder();var stderr=new StringBuilder();
   using(var lifetime=new WorkerLifetime())
   using(var p=new Process()){
    p.StartInfo=new ProcessStartInfo(exe,cmd){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
    p.OutputDataReceived+=(s,e)=>{if(e.Data!=null){lock(stdout){stdout.AppendLine(e.Data);}if(progress!=null)progress(e.Data);}};
    p.ErrorDataReceived+=(s,e)=>{if(e.Data!=null){if(pacer!=null&&e.Data.StartsWith("[realtime@comprclip",StringComparison.Ordinal)&&e.Data.Contains("time discontinuity detected"))return;lock(stderr){if(stderr.Length<1000000)stderr.AppendLine(e.Data);}}};
    if(!p.Start())throw new IOException("Не удалось запустить "+exe);
    lifetime.Attach(p);var priority=live==null?PerformancePolicy.Current:live.Mode;PerformancePolicy.ApplyPriority(p,priority);try{p.StandardInput.Close();}catch(IOException){}p.BeginOutputReadLine();p.BeginErrorReadLine();
    using(cancel.Register(()=>lifetime.Stop(p))){
     if(live!=null){
      while(!p.WaitForExit(65)){
       var requested=live.Mode;if(requested!=priority){priority=requested;PerformancePolicy.ApplyPriority(p,priority);}
       if(pacer!=null)pacer.Tick();
      }
     }else p.WaitForExit();
     p.WaitForExit();
     // A very fast maximum-mode finish can race the last acknowledgement.
     if(pacer!=null)pacer.Finish();
    }
    cancel.ThrowIfCancellationRequested();
    if(stderr.Length>0&&logCommand)Log(stderr.ToString().Trim());
    if(p.ExitCode!=0)throw new IOException(Path.GetFileName(exe)+" завершился с кодом "+p.ExitCode+": "+stderr.ToString().Trim());
    return stdout.ToString();
   }
   }
  }
  public static Dictionary<string,object> Dict(object o){return o as Dictionary<string,object>??new Dictionary<string,object>();}
  public static object Get(Dictionary<string,object> d,string k){object o;return d.TryGetValue(k,out o)?o:null;}
  public static string S(Dictionary<string,object> d,string k){return Convert.ToString(Get(d,k),CultureInfo.InvariantCulture)??"";}
  public static double Num(string s){double n;return double.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out n)?n:0;}
  public static double Fps(string s){string[] a=s.Split(new[]{'/'});return a.Length==2&&Num(a[1])!=0?Num(a[0])/Num(a[1]):Num(s);}
  public class Media {
   public Dictionary<string,object> Format;
   public List<Dictionary<string,object>> Streams;
   public Dictionary<string,object> Video {get{return Streams.First(x=>S(x,"codec_type")=="video");}}
   public List<Dictionary<string,object>> Audio {get{return Streams.Where(x=>S(x,"codec_type")=="audio").ToList();}}
   public double Duration {get{return Num(S(Format,"duration"));}}
   public double Rate {get{return Fps(S(Video,"avg_frame_rate"));}}
  }
  public static Media Probe(string path,CancellationToken c,bool count=false,LivePerformance live=null){
   var a=new List<string>{"-v","error","-show_streams","-show_format","-of","json"};
   if(count)a.Add("-count_frames");a.Add("-i");a.Add(path);
   var root=Dict(Json.DeserializeObject(Run(FFprobe,a,c,null,true,live)));
   var streams=Get(root,"streams") as object[];
   if(streams==null||streams.Length==0)throw new IOException("Нет медиапотоков");
   return new Media{Format=Dict(Get(root,"format")),Streams=streams.Select(Dict).ToList()};
  }
  public static string Hash(string path,CancellationToken c,LivePerformance live=null){
   using(var fs=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
   using(var sha=SHA256.Create()){
    var buf=new byte[1024*1024];int n;
    while(true){
     c.ThrowIfCancellationRequested();var tick=Stopwatch.StartNew();
     n=fs.Read(buf,0,buf.Length);if(n==0)break;
     sha.TransformBlock(buf,0,n,buf,0);
     // Keep background integrity checks from monopolizing a disk while gaming.
     // Check the live mode every few milliseconds, without pausing or restarting the file.
     double ms=n/(32.0*1024*1024)*1000;
     while(live!=null&&live.Mode==WorkMode.Gaming&&tick.Elapsed.TotalMilliseconds<ms){
      if(c.WaitHandle.WaitOne(5))c.ThrowIfCancellationRequested();
     }
    }
    sha.TransformFinalBlock(new byte[0],0,0);return BitConverter.ToString(sha.Hash).Replace("-","");
   }
  }
  static string AudioHash(string p,Media m,CancellationToken c,LivePerformance live=null){
   if(m.Audio.Count==0)return "";
   return Run(FFmpeg,new[]{"-hide_banner","-v","error","-xerror","-nostdin","-i",p,"-map","0:a","-c","copy","-f","streamhash","-hash","sha256","-"},c,null,true,live).Trim().Replace("\r","");
  }
  // Some ShadowPlay MP4s assign the last AAC packet a duration much longer
  // than its decoded 1024 samples, extending the track to the video end.
  // A muxer may normalize this tail without changing any audible samples.
  sealed class AudioPacketClock{
   public double Pts,Dts,Duration;
   public long Size;
  }
  static List<AudioPacketClock> ReadAudioClock(string path,int index,CancellationToken c,LivePerformance live){
   string result=Run(FFprobe,new[]{"-v","error","-select_streams",index.ToString(CultureInfo.InvariantCulture),"-show_packets","-show_entries","packet=pts_time,dts_time,duration_time,size","-of","compact=p=0:nk=0","-i",path},c,null,true,live);
   var packets=new List<AudioPacketClock>();
   foreach(string line in result.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)){
    c.ThrowIfCancellationRequested();
    var fields=new Dictionary<string,string>();
    foreach(string field in line.Split('|')){
     int eq=field.IndexOf('=');if(eq>0)fields[field.Substring(0,eq)]=field.Substring(eq+1);
    }
    double pts,dts,duration;long size;string value;
    if(!fields.TryGetValue("pts_time",out value)||!Double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out pts)||
       !fields.TryGetValue("dts_time",out value)||!Double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out dts)||
       !fields.TryGetValue("duration_time",out value)||!Double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out duration)||
       !fields.TryGetValue("size",out value)||!Int64.TryParse(value,NumberStyles.Integer,CultureInfo.InvariantCulture,out size)||
       Double.IsNaN(pts)||Double.IsInfinity(pts)||Double.IsNaN(dts)||Double.IsInfinity(dts)||Double.IsNaN(duration)||Double.IsInfinity(duration)||duration<=0||size<=0)
     throw new IOException("Недоступны точные временные метки AAC");
    packets.Add(new AudioPacketClock{Pts=pts,Dts=dts,Duration=duration,Size=size});
   }
   return packets;
  }
  static string TrackHash(string file,int index,bool decoded,CancellationToken c,LivePerformance live){
   return Run(FFmpeg,new[]{"-hide_banner","-v","error","-xerror","-nostdin","-i",file,"-map","0:"+index.ToString(CultureInfo.InvariantCulture),"-c:a",decoded?"pcm_f32le":"copy","-f","streamhash","-hash","sha256","-"},c,null,true,live).Trim().Replace("\r","");
  }
  public static bool AudioTailMatches(string source,string output,Media a,Media b,int i,CancellationToken c,LivePerformance live=null){
   var x=a.Streams[i];var y=b.Streams[i];
   double da=Num(S(x,"duration")),db=Num(S(y,"duration")),rate=Num(S(x,"sample_rate"));
   const double epsilon=.001;
   // Narrow exception: AAC-LC, same sample rate, shorter output metadata only.
   if(S(x,"codec_name")!="aac"||S(y,"codec_name")!="aac"||S(x,"profile")!="LC"||S(y,"profile")!="LC"||rate<=0||rate!=Num(S(y,"sample_rate"))||da-db<=.10)return false;
   int ai,bi;
   if(!Int32.TryParse(S(x,"index"),out ai)||!Int32.TryParse(S(y,"index"),out bi))return false;
   var p=ReadAudioClock(source,ai,c,live);var q=ReadAudioClock(output,bi,c,live);
   if(p.Count==0||p.Count!=q.Count)return false;
   double av=Num(S(a.Video,"start_time")),bv=Num(S(b.Video,"start_time"));
   for(int k=0;k<p.Count;k++){
    var u=p[k];var v=q[k];
    if(u.Size!=v.Size||Math.Abs((u.Pts-av)-(v.Pts-bv))>epsilon||Math.Abs((u.Dts-av)-(v.Dts-bv))>epsilon)return false;
    if(k<p.Count-1&&Math.Abs(u.Duration-v.Duration)>epsilon)return false;
   }
   var last=p[p.Count-1];var end=q[q.Count-1];
   // The entire metadata discrepancy must be attributable to the final packet.
   if(Math.Abs(end.Duration-1024/rate)>epsilon||last.Duration-end.Duration<=.10||
      Math.Abs((da-db)-(last.Duration-end.Duration))>2*epsilon)return false;
   string raw=TrackHash(source,ai,false,c,live);
   if(raw.Length==0||raw!=TrackHash(output,bi,false,c,live))return false;
   string pcm=TrackHash(source,ai,true,c,live);
   if(pcm.Length==0||pcm!=TrackHash(output,bi,true,c,live))return false;
   Log("AAC: подтверждено только изменение длительности последнего пакета, дорожка "+i+"; "+
       da.ToString("F6",CultureInfo.InvariantCulture)+" -> "+db.ToString("F6",CultureInfo.InvariantCulture)+
       " с; "+p.Count+" пакетов, временные метки, SHA-256 AAC и декодированного PCM совпадают");
   return true;
  }
  public static bool IsCandidate(string p){
   string f=Path.GetFileName(p);if(f.IndexOf(".__gcc_",StringComparison.OrdinalIgnoreCase)>=0)return false;
   return new[]{".mp4",".mkv",".mov",".avi",".m4v",".ts",".webm"}.Contains(Path.GetExtension(p).ToLowerInvariant());
  }
  public static IEnumerable<string> Scan(string root,CancellationToken c){
   var dirs=new Stack<string>();dirs.Push(root);
   while(dirs.Count>0){
    c.ThrowIfCancellationRequested();string d=dirs.Pop();string[] files=new string[0],sub=new string[0];
    try{files=Directory.GetFiles(d);sub=Directory.GetDirectories(d);}catch(Exception e){Log("Пропуск папки "+d+": "+e.Message);}
    foreach(string f in files){c.ThrowIfCancellationRequested();if(IsCandidate(f)){bool link=true;try{link=(File.GetAttributes(f)&FileAttributes.ReparsePoint)!=0;}catch{}if(!link)yield return f;}}
    foreach(string s in sub){try{if((File.GetAttributes(s)&FileAttributes.ReparsePoint)==0)dirs.Push(s);}catch(Exception e){Log(e.Message);}}
   }
  }
  public static string OutputName(Job j){
   return Path.Combine(Path.GetDirectoryName(j.Source),Path.GetFileNameWithoutExtension(j.Source)+".__gcc_"+j.Codec+"_CQ"+j.CQ+"_"+j.Id+".mp4");
  }
  public const string ClockFilter="settb=1/90000,setpts='if(eq(N,0),PTS,max(PTS,PREV_OUTPTS+1))'";
  public static volatile bool Fast=true;
  public static string Metric(Job j){return j.Engine=="amf"?"QP":j.Engine=="qsv"?"ICQ":"CQ";}
  public static string[] Hardware(Job j,bool ten){
   string q=j.CQ.ToString(),pix=ten?"p010le":"nv12";
   string name=(j.Codec=="AV1"?"av1_":"hevc_")+j.Engine;
   if(j.Engine=="qsv")return new[]{"-c:v",name,"-preset",j.Preset,"-global_quality",q,"-pix_fmt",pix};
   if(j.Engine!="amf")throw new IOException("Неизвестный энкодер");
   var a=new List<string>{"-c:v",name,"-preset",j.Preset,"-rc","cqp","-qp_i",q,"-qp_p",q,"-pix_fmt",pix};
   if(j.Codec=="AV1")a.AddRange(new[]{"-qp_b",q});
   return a.ToArray();
  }
  static readonly System.Collections.Concurrent.ConcurrentDictionary<string,bool> verified=new System.Collections.Concurrent.ConcurrentDictionary<string,bool>();
  public static bool Supports(Job j,CancellationToken cancel){
   var opts=j.Engine=="nvenc"?new[]{"-c:v",j.Codec=="AV1"?"av1_nvenc":"hevc_nvenc","-preset",j.Preset,"-cq",j.CQ.ToString()}:Hardware(j,false);
   string key=Args(opts);if(verified.ContainsKey(key))return true;
   using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel)){
    deadline.CancelAfter(8000);
    try{
     Run(FFmpeg,new[]{"-nostdin","-v","error","-f","lavfi","-i","color=size=1280x720:rate=30:duration=0.2"}.Concat(opts).Concat(new[]{"-frames:v","3","-f","null","-"}),deadline.Token);
     verified[key]=true;return true;
    }catch(Exception e){cancel.ThrowIfCancellationRequested();Log("Проверка "+key+" "+e.Message);return false;}
   }
  }
  public static List<string> EncodeArgs(Job j,Media m,string dst,bool? fastOverride=null){
   bool fast=fastOverride??Fast;string pix=S(m.Video,"pix_fmt");bool ten=pix=="yuv420p10le"||pix=="p010le";
   var a=new List<string>{"-hide_banner","-v","warning","-xerror","-nostdin","-n","-noautorotate","-i",j.Source,
    "-map","0","-map_metadata","0","-map_chapters","0","-c","copy","-c:v",""+(j.Codec=="AV1"?"av1_nvenc":"hevc_nvenc"),
    "-preset",j.Preset,"-tune","hq","-rc","vbr","-cq",j.CQ.ToString(),"-b:v","0","-multipass",fast?"disabled":"fullres",
    "-rc-lookahead",fast?"16":"32","-spatial-aq","1","-temporal-aq","1","-bf","3","-pix_fmt",ten?"p010le":"yuv420p",
    "-vf",ClockFilter,"-enc_time_base:v","1:90000","-video_track_timescale","90000","-fps_mode","passthrough"};
   if((j.Engine??"nvenc")!="nvenc"){
    int start=a.IndexOf("-c:v");a.RemoveRange(start,a.IndexOf("-vf")-start);
    a.InsertRange(start,Hardware(j,ten));
   }
   if(j.Codec=="HEVC"){a.AddRange(new[]{"-profile:v",ten?"main10":"main","-tag:v","hvc1"});}
   if(m.Rate>0&&m.Rate<241)a.AddRange(new[]{"-g",Math.Max(1,(int)Math.Round(m.Rate*2)).ToString()});
   foreach(string k in new[]{"color_range","color_space","color_transfer","color_primaries"}){
    string v=S(m.Video,k);if(v!=""&&v!="unknown"&&v!="unspecified"){a.Add("-"+k.Replace("color_space","colorspace").Replace("color_transfer","color_trc"));a.Add(v);}
   }
   a.AddRange(new[]{"-movflags","+faststart","-progress","pipe:1","-nostats","-f","mp4",dst});return a;
  }
  public static void Validate(Media a,Media b,string codec,Func<int,bool> verifyAudioTail=null){
   if(S(b.Video,"codec_name")!=(codec=="AV1"?"av1":"hevc"))throw new IOException("Другой выходной кодек");
   if(a.Streams.Count!=b.Streams.Count)throw new IOException("Потеря медиапотоков");
   foreach(string k in new[]{"width","height","sample_aspect_ratio","color_range","color_space","color_transfer","color_primaries"}){
    string old=S(a.Video,k),nw=S(b.Video,k);
    if(k=="sample_aspect_ratio"&&(old==""||old=="N/A"||old=="0:1")&&nw=="1:1")continue;
    if(old!=""&&old!="unknown"&&old!="unspecified"&&old!=nw)throw new IOException("Не совпадает "+k+": "+old+" / "+nw);
   }
   bool t1=S(a.Video,"pix_fmt").Contains("10")||S(a.Video,"pix_fmt")=="p010le",t2=S(b.Video,"pix_fmt").Contains("10")||S(b.Video,"pix_fmt")=="p010le";
   if(t1!=t2)throw new IOException("Изменилась глубина цвета");
   if(a.Rate<=0||Math.Abs(a.Rate-b.Rate)>Math.Max(.02,a.Rate*.002))throw new IOException("Не совпадает средний FPS");
   string f1=S(a.Video,"nb_read_frames"),f2=S(b.Video,"nb_read_frames");
   if(Num(f1)<=0||f1!=f2)throw new IOException("Не совпадает число декодированных кадров: "+f1+" / "+f2);
   if(a.Duration<=0||b.Duration<=0||Math.Abs(a.Duration-b.Duration)>Math.Max(.10,2/a.Rate))throw new IOException("Не совпадает длительность");
   for(int i=0;i<a.Streams.Count;i++){
    var x=a.Streams[i];var y=b.Streams[i];if(S(x,"codec_type")!=S(y,"codec_type"))throw new IOException("Изменился порядок потоков");
    if(S(x,"codec_type")=="audio"){
     foreach(string k in new[]{"codec_name","sample_rate","channels","channel_layout"})if(S(x,k)!=S(y,k))throw new IOException("Аудиодорожка "+i+": не совпадает "+k);
     double da=Num(S(x,"duration")),db=Num(S(y,"duration"));
     if(da>0&&db>0&&Math.Abs(da-db)>.10&&(verifyAudioTail==null||!verifyAudioTail(i)))
      throw new IOException("Изменилась длительность аудиодорожки "+i+": "+da.ToString("F6",CultureInfo.InvariantCulture)+" -> "+db.ToString("F6",CultureInfo.InvariantCulture)+" с");
     double sa=Num(S(x,"start_time"))-Num(S(a.Video,"start_time")),sb=Num(S(y,"start_time"))-Num(S(b.Video,"start_time"));
     if(Math.Abs(sa-sb)>.10)throw new IOException("Изменилось относительное начало аудиодорожки "+i);
    }
    if(S(x,"codec_type")!="video"&&S(x,"codec_type")!="audio"&&S(x,"codec_name")!=S(y,"codec_name"))throw new IOException("Изменился дополнительный поток");
   }
  }
  static string FormatForecastSize(double bytes){return bytes>=1073741824?(bytes/1073741824).ToString("0.##")+" ГБ":(bytes/1048576).ToString("0.##")+" МБ";}
  public static void ProcessJob(Job j,CancellationToken c,Action<string,double> status,bool? fastOverride=null,LivePerformance live=null,int forecastMinimum=0,bool forceForecast=false){
   live=live??new LivePerformance(PerformancePolicy.Current);
   var elapsed=Stopwatch.StartNew();
   string partial=OutputName(j)+".partial.mp4";string output=OutputName(j);bool ownPartial=false;
   j.Before=0;j.After=0;j.SourceHash=null;j.OutputHash=null;j.Output=null;j.ForecastSkipped=false;j.ProfileFast=fastOverride??Fast;
   try{
    if(!File.Exists(j.Source))throw new IOException("Исходник не найден (проверьте диск)");
    var fi=new FileInfo(j.Source);j.Before=fi.Length;j.Created=fi.CreationTimeUtc.Ticks;j.Modified=fi.LastWriteTimeUtc.Ticks;
    status("Анализ исходника",0);
    var m=Probe(j.Source,c,false,live);
    if(m.Streams.Count(x=>S(x,"codec_type")=="video")!=1)throw new IOException("Нужен один видеопоток");
    string old=S(m.Video,"codec_name");if(!j.Test&&(old=="hevc"||old=="av1")){j.State="Пропуск";j.Note="Уже HEVC или AV1";return;}
    string pix=S(m.Video,"pix_fmt");if(!new[]{"yuv420p","nv12","yuv420p10le","p010le"}.Contains(pix))throw new IOException("Нестандартный формат пикселей: "+pix+"; исходник оставлен");
    if(new[]{"smpte2084","arib-std-b67"}.Contains(S(m.Video,"color_transfer")))throw new IOException("HDR: автоматическая замена не поддерживается");
    if(S(m.Video,"field_order")!=""&&S(m.Video,"field_order")!="unknown"&&S(m.Video,"field_order")!="progressive")throw new IOException("Чересстрочное видео не поддерживается");
    if(Get(m.Video,"side_data_list")!=null)throw new IOException("Специальные метаданные видеопотока (поворот/HDR и т.п.): оставляем оригинал");
    j.Duration=m.Duration;if(m.Duration<=0||m.Rate<=0)throw new IOException("Не удалось определить длительность / FPS");
    if(File.Exists(output))throw new IOException("Выходной файл уже существует. Проверьте его вручную: "+output);
    if(File.Exists(partial))throw new IOException("Остался временный файл предыдущего запуска: "+partial+". Удалите его вручную после проверки.");
    if(!j.Test&&!forceForecast&&forecastMinimum>0&&m.Duration>=Forecast.MinimumDuration){
     try{
      var forecast=Forecast.Check(j,m,fastOverride??Fast,forecastMinimum,c,live,(done,total)=>status("Предварительный анализ "+done+"/"+total,1+3.0*done/8));
      if(forecast!=null){
       if(forecast.FromCache)status("Прогноз из кэша",4);
       Log((forecast.FromCache?"Прогноз из кэша ":"Прогноз экономии ")+j.Source+": "+forecast.Saving.ToString("F1")+"%; оптимистичная оценка "+forecast.OptimisticSaving.ToString("F1")+"%");
       if(forecast.ShouldSkip(forecastMinimum)){
        var current=new FileInfo(j.Source);
        if(current.Length!=j.Before||current.LastWriteTimeUtc.Ticks!=j.Modified)throw new IOException("Исходник изменился во время анализа");
        j.ForecastSkipped=true;j.State="Пропуск";j.Note="По прогнозу: "+forecast.Saving.ToString("F1")+"% (≈ "+FormatForecastSize(forecast.Bytes)+"), порог "+forecastMinimum+"%";status("Пропуск по прогнозу",100);return;
       }
      }
     }catch(OperationCanceledException){throw;}
     catch(Exception e){Log("Предварительный анализ недоступен, обычное сжатие: "+e.Message);}
    }
    long free=new DriveInfo(Path.GetPathRoot(j.Source)).AvailableFreeSpace;
    if(free<Math.Max(64L*1024*1024,j.Before+16L*1024*1024))throw new IOException("Мало свободного места для временного файла (нужно примерно как размер оригинала)");
    status("Контрольная сумма исходника",4);j.SourceHash=Hash(j.Source,c,live);
    string expected=S(m.Video,"nb_frames");
    if(Num(expected)<=0){
     status("Подсчёт кадров исходника",4);
     int counted=0;
     Run(FFmpeg,new[]{"-hide_banner","-v","error","-xerror","-nostdin","-i",j.Source,"-map","0:v:0","-fps_mode","passthrough","-progress","pipe:1","-nostats","-f","null","-"},c,line=>{if(line.StartsWith("frame="))int.TryParse(line.Substring(6).Trim(),out counted);},true,live,true);
     expected=counted.ToString(CultureInfo.InvariantCulture);
    }
    int encoded=0,decoded=0;
    string ah=AudioHash(j.Source,m,c,live);
    status("Кодирование "+(j.Engine??"nvenc")+" "+j.Codec+" "+Metric(j)+" "+j.CQ,5);ownPartial=true;
    var args=EncodeArgs(j,m,partial,fastOverride);
    Action<string> report=line=>{
     if(line.StartsWith("frame="))int.TryParse(line.Substring(6).Trim(),out encoded);
     if(line.StartsWith("out_time_us=")){double t=Num(line.Substring(12))/1000000;status("Кодирование "+(j.Engine??"nvenc")+" "+j.Codec+" "+Metric(j)+" "+j.CQ,5+Math.Max(0,Math.Min(75,t/m.Duration*75)));}
    };
    try{Run(FFmpeg,args,c,report,true,live,true);}
    catch(IOException err){
     if(!args.Contains("-bf")||!err.Message.Contains("Non-monotonic DTS"))throw;
     c.ThrowIfCancellationRequested();File.Delete(partial);encoded=0;
     args[args.IndexOf("-bf")+1]="0";Log("Повтор без B-кадров после ошибки DTS");
     Run(FFmpeg,args,c,report,true,live,true);
    }
    j.After=new FileInfo(partial).Length;
    double saving=100.0*(1-(double)j.After/j.Before);
    if(!j.Test&&saving<j.MinSaving){j.State="Пропуск";j.Note="Экономия "+saving.ToString("F1")+"% ниже порога";return;}
    if(encoded<=0||encoded!=Num(expected))throw new IOException("Число кадров после кодирования отличается от исходника");
    m.Video["nb_read_frames"]=encoded.ToString();
    status("Проверка всех кадров",80);var n=Probe(partial,c,false,live);
    Run(FFmpeg,new[]{"-hide_banner","-v","error","-xerror","-err_detect","explode","-nostdin","-i",partial,"-map","0:v","-map","0:a?","-fps_mode","passthrough","-progress","pipe:1","-nostats","-f","null","-"},c,line=>{
     if(line.StartsWith("frame=")){int.TryParse(line.Substring(6).Trim(),out decoded);status("Проверка всех кадров",80+Math.Min(12,12.0*decoded/Math.Max(1,encoded)));}
    },true,live,true);
    n.Video["nb_read_frames"]=decoded.ToString();Validate(m,n,j.Codec,i=>{
     status("Проверка временных меток и содержимого аудиодорожки "+i,93);
     return AudioTailMatches(j.Source,partial,m,n,i,c,live);
    });
    status("Проверка неизменности аудио и исходника",94);
    if(AudioHash(partial,n,c,live)!=ah)throw new IOException("Контрольные суммы аудиопакетов различаются");
    if(Hash(j.Source,c,live)!=j.SourceHash||File.GetLastWriteTimeUtc(j.Source).Ticks!=j.Modified)throw new IOException("Исходник изменился");
    status("Фиксация результата",98);j.OutputHash=Hash(partial,c,live);
    File.SetCreationTimeUtc(partial,new DateTime(j.Created,DateTimeKind.Utc));File.SetLastWriteTimeUtc(partial,new DateTime(j.Modified,DateTimeKind.Utc));
    c.ThrowIfCancellationRequested();File.Move(partial,output);ownPartial=false;
    j.Output=output;j.State=j.Test?"Тест готов":"Готов";j.Note="Проверено. Оригинал сохранён.";status("Готово",100);
   }catch(OperationCanceledException){j.State="Ожидает";j.Note="Остановлено";throw;}
    catch(Exception e){j.State="Ошибка";j.Note=e.Message;Log("Ошибка "+j.Source+": "+e);}
   finally{Log("Время задания: "+elapsed.Elapsed+" / "+j.State);if(ownPartial){try{if(File.Exists(partial))File.Delete(partial);}catch(Exception ex){Log("Не удалён временный файл: "+ex.Message);}}}
  }
  // Removal is called only after explicit UI confirmation. Never overwrite another file.
  public static void ReplaceOriginal(Job j,CancellationToken c,Action persist,LivePerformance live=null){
   if(j.Test||j.State!="Готов"||string.IsNullOrEmpty(j.Output)||string.IsNullOrEmpty(j.SourceHash)||string.IsNullOrEmpty(j.OutputHash))throw new IOException("Нет проверенного основного результата");
   if(!File.Exists(j.Source)||!File.Exists(j.Output))throw new IOException("Исходник или результат отсутствует");
   if(new FileInfo(j.Source).Length!=j.Before||new FileInfo(j.Output).Length!=j.After||Hash(j.Source,c,live)!=j.SourceHash||Hash(j.Output,c,live)!=j.OutputHash)throw new IOException("Контрольная сумма изменилась: замена запрещена");
   if(j.After>=j.Before||100.0*(1-(double)j.After/j.Before)<j.MinSaving)throw new IOException("Экономия ниже порога");
   string target=Path.ChangeExtension(j.Source,".mp4");
   bool same=string.Equals(target,j.Source,StringComparison.OrdinalIgnoreCase);
   if(!same&&File.Exists(target))throw new IOException("Файл с целевым именем уже существует: "+target);
   string backup=j.Source+".__gcc_backup_"+j.Id;
   if(File.Exists(backup))throw new IOException("Обнаружена резервная копия: "+backup);
   c.ThrowIfCancellationRequested();
   j.Backup=backup;j.Target=target;j.State="Замена";persist();
   // After this point do not honor cancellation until the short transaction completes.
   try{
    File.Move(j.Source,backup);
    try{File.Move(j.Output,target);}catch{if(!File.Exists(j.Source)&&File.Exists(backup))File.Move(backup,j.Source);throw;}
    j.Output=target;persist();
    File.SetCreationTimeUtc(target,new DateTime(j.Created,DateTimeKind.Utc));
    File.SetLastWriteTimeUtc(target,new DateTime(j.Modified,DateTimeKind.Utc));
    using(var protect=new FileStream(target,FileMode.Open,FileAccess.Read,FileShare.Read)){
     if(Hash(target,CancellationToken.None,live)!=j.OutputHash)throw new IOException("Результат изменился, резервная копия сохранена");
     if(Hash(backup,CancellationToken.None,live)!=j.SourceHash)throw new IOException("Исходник изменился, резервная копия сохранена");
     File.Delete(backup);
    }
    j.Backup=null;j.State="Заменён";j.Note="Оригинал удалён после подтверждения";persist();
   }catch(Exception e){j.State="Проверить замену";j.Note=e.Message+"; проверьте "+backup+" и "+target;persist();throw;}
  }
 }
}
