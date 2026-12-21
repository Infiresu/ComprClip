using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Text;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

namespace GameClips {
 public sealed class SizeForecast {
  public double Bytes,Saving,OptimisticSaving;
  public bool FromCache;
  public bool ShouldSkip(int minimum){return OptimisticSaving<minimum;}
 }
 public static class Forecast {
  // Short clips are cheaper to encode once. Samples include the same video
  // codec settings and copied audio, but never touch the user's original.
  public const double MinimumDuration=60;
  public const double SampleSeconds=3;
  static readonly double[] Positions={.1,.3,.5,.7,.9,.2,.4,.8};
  public static SizeForecast Evaluate(IEnumerable<double> ratios,long original){
   var values=ratios.ToArray();
   if(values.Length<5||original<=0||values.Any(x=>x<=0||Double.IsNaN(x)||Double.IsInfinity(x)))return null;
   // Conservative heuristic, not a statistical guarantee: at least five
   // percentage points of margin, widened for varying sample complexity.
   double ratio=values.Average();
   double deviation=Math.Sqrt(values.Average(x=>(x-ratio)*(x-ratio)));
   double margin=Math.Max(5,2+200*deviation/Math.Sqrt(values.Length));
   return new SizeForecast{Bytes=original*ratio,Saving=100*(1-ratio),OptimisticSaving=100*(1-ratio)+margin};
  }
  // The installer rewrites mtimes even when FFmpeg is byte-for-byte identical.
  // Cache its content hash once per binary in this process.
  const string BundledHash="5AF82A0D4FE2B9EAE211B967332EA97EDFC51C6B328CA35B827E73EAC560DC0D";
  static string fingerprintPath,fingerprint;
  static long fingerprintLength,fingerprintModified;
  public static string Key(Job j,bool fast,CancellationToken c,LivePerformance live=null){
   var source=new FileInfo(j.Source);var ffmpeg=new FileInfo(Core.FFmpeg);
   if(fingerprint==null||fingerprintPath!=ffmpeg.FullName||fingerprintLength!=ffmpeg.Length||fingerprintModified!=ffmpeg.LastWriteTimeUtc.Ticks){
    fingerprint=Core.Hash(ffmpeg.FullName,c,live);fingerprintPath=ffmpeg.FullName;fingerprintLength=ffmpeg.Length;fingerprintModified=ffmpeg.LastWriteTimeUtc.Ticks;
   }
   return String.Join("|",new[]{"forecast-v2",source.FullName,source.Length.ToString(),source.LastWriteTimeUtc.Ticks.ToString(),ffmpeg.Length.ToString(),fingerprint,j.Engine??"nvenc",j.Codec,j.Preset,j.CQ.ToString(),fast.ToString()});
  }
  public static bool Compatible(string oldKey,string key){
   if(oldKey==key)return true;if(oldKey==null||key==null)return false;
   var old=oldKey.Split('|');var now=key.Split('|');
   // v0.7.5 used the timestamp of the bundled 8.0.1 binary. Reuse its
   // measurements for the same source/profile and verified bundled binary.
   if(old.Length!=11||now.Length!=11||old[0]!="forecast-v1"||now[0]!="forecast-v2"||now[5]!=BundledHash||now[4]!="99264000")return false;
   return Enumerable.Range(1,10).Where(i=>i!=5).All(i=>old[i]==now[i]);
  }
  static bool Valid(double[] ratios){return ratios!=null&&ratios.Length<=Positions.Length&&ratios.All(x=>x>0&&!Double.IsNaN(x)&&!Double.IsInfinity(x));}
  public sealed class Checkpoint {public string Key{get;set;}public double[] Samples{get;set;}}
  static string StoreDir{get{return Path.Combine(Core.Data,"forecast-cache-v2");}}
  static string StoreName(Job j){
   using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(j.Id??j.Source??""))).Replace("-","")+".json";
  }
  public static void Restore(Job j,string key){
   if(!Compatible(j.ForecastKey,key)||!Valid(j.ForecastSamples)){j.ForecastSamples=null;}
   j.ForecastKey=key;
   try{
    string path=Path.Combine(StoreDir,StoreName(j));if(!File.Exists(path))return;
    var cached=new JavaScriptSerializer().Deserialize<Checkpoint>(File.ReadAllText(path));
    if(cached!=null&&Compatible(cached.Key,key)&&Valid(cached.Samples)&&(j.ForecastSamples==null||cached.Samples.Length>j.ForecastSamples.Length))j.ForecastSamples=cached.Samples;
   }catch(Exception e){Core.Log("Кэш прогноза: "+e.Message);}
  }
  public static void Persist(Job j){
   if(j.ForecastKey==null||!Valid(j.ForecastSamples)||j.ForecastSamples.Length==0)return;
   try{
    Directory.CreateDirectory(StoreDir);string path=Path.Combine(StoreDir,StoreName(j)),tmp=path+".tmp";
    File.WriteAllText(tmp,new JavaScriptSerializer().Serialize(new Checkpoint{Key=j.ForecastKey,Samples=j.ForecastSamples}),new UTF8Encoding(false));
    if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
   }catch(Exception e){Core.Log("Сохранение прогноза: "+e.Message);}
  }
  public static void Forget(Job j){
   try{if(Directory.Exists(StoreDir)){string path=Path.Combine(StoreDir,StoreName(j));File.Delete(path);File.Delete(path+".tmp");}}catch(Exception e){Core.Log("Очистка прогноза: "+e.Message);}
   j.ForecastKey=null;j.ForecastSamples=null;j.ForecastSkipped=false;
  }
  public static void Prune(IEnumerable<Job> jobs){
   try{
    if(!Directory.Exists(StoreDir))return;
    var keep=new HashSet<string>(jobs.Select(StoreName),StringComparer.OrdinalIgnoreCase);
    foreach(var file in Directory.GetFiles(StoreDir)){
     string name=Path.GetFileName(file);
     if(System.Text.RegularExpressions.Regex.IsMatch(name,@"^[A-Fa-f0-9]{64}\.json(\.tmp)?$")&&(!keep.Contains(name)||name.EndsWith(".tmp")))File.Delete(file);
    }
   }catch(Exception e){Core.Log("Очистка кэша прогноза: "+e.Message);}
  }
  public static List<string> SampleArgs(IEnumerable<string> original,double start,double seconds){
   var a=original.ToList();int input=a.IndexOf("-i");
   a.InsertRange(input,new[]{"-ss",start.ToString("0.###",CultureInfo.InvariantCulture)});
   // Avoid copied attachments, chapter lists, etc. in short sample containers.
   int map=a.IndexOf("-map");a.RemoveRange(map,2);a.InsertRange(map,new[]{"-map","0:v:0","-map","0:a?"});
   a[a.IndexOf("-map_metadata")+1]="-1";a[a.IndexOf("-map_chapters")+1]="-1";
   a.InsertRange(a.Count-1,new[]{"-t",seconds.ToString("0.###",CultureInfo.InvariantCulture)});
   return a;
  }
  public static SizeForecast Measure(Job j,string key,int minimum,Func<int,double> sample,Action<int,int> progress,Action checkpoint=null){
   var ratios=Compatible(j.ForecastKey,key)&&Valid(j.ForecastSamples)?j.ForecastSamples.ToList():new List<double>();
   j.ForecastKey=key;j.ForecastSamples=ratios.ToArray();
   int initial=ratios.Count;
   Action<int,int> take=(i,total)=>{
    progress(i,total);double value=sample(i);
    if(value<=0||Double.IsNaN(value)||Double.IsInfinity(value))throw new IOException("Некорректный прогноз");
    ratios.Add(value);j.ForecastSamples=ratios.ToArray();
    if(checkpoint!=null)checkpoint();
   };
   for(int i=ratios.Count;i<5;i++)take(i,5);
   var result=Evaluate(ratios,j.Before);
   // Threshold changes can reuse all saved measurements. Only collect extra
   // samples when a five-fragment result becomes ambiguous at the new limit.
   if(result!=null&&!result.ShouldSkip(minimum)&&result.Saving<minimum+5){
    for(int i=ratios.Count;i<Positions.Length;i++)take(i,Positions.Length);
    result=Evaluate(ratios,j.Before);
   }
   if(result!=null)result.FromCache=initial==ratios.Count;
   if(initial!=ratios.Count)progress(ratios.Count,ratios.Count);
   return result;
  }
  public static SizeForecast Check(Job j,Core.Media media,bool fast,int minimum,CancellationToken c,LivePerformance live,Action<int,int> progress){
   string key=Key(j,fast,c,live);Restore(j,key);
   var forecast=Measure(j,key,minimum,i=>{
    c.ThrowIfCancellationRequested();
    string path=Path.Combine(Core.Data,".__gcc_forecast-"+Guid.NewGuid().ToString("N")+".mp4");
    try{
     double start=(media.Duration-SampleSeconds)*Positions[i];
     var args=SampleArgs(Core.EncodeArgs(j,media,path,fast),start,SampleSeconds);
     Core.Run(Core.FFmpeg,args,c,null,false,live,true);
     var output=Core.Probe(path,c,false,live);
     double duration=Core.Num(Core.S(output.Video,"duration"));
     double frames=Core.Num(Core.S(output.Video,"nb_frames"));
     if(duration<SampleSeconds*.8||duration>SampleSeconds*1.2||frames<media.Rate*SampleSeconds*.7||output.Audio.Count!=media.Audio.Count)throw new IOException("Неполный пробный фрагмент");
     // Estimate from video packet bitrate, not the short MP4's total file
     // size: copied audio can contain seek preroll and headers. Audio is
     // copied in the real job; use its source bitrate and duration when
     // known. Missing rates conservatively underestimate the final size.
     double videoRate=Core.Num(Core.S(output.Video,"bit_rate"));
     if(videoRate<=0)throw new IOException("Не удалось определить битрейт пробного видео");
     double audioBytes=0;
     foreach(var audio in media.Audio){
      double rate=Core.Num(Core.S(audio,"bit_rate")),length=Core.Num(Core.S(audio,"duration"));
      if(rate>0)audioBytes+=rate*(length>0?length:media.Duration)/8;
     }
     double ratio=(videoRate/8*media.Duration+audioBytes)/j.Before;
     if(ratio<=0||Double.IsNaN(ratio)||Double.IsInfinity(ratio))throw new IOException("Некорректный прогноз");
     if(Key(j,fast,c,live)!=key)throw new IOException("Исходник изменился во время анализа");
     return ratio;
    }finally{try{File.Delete(path);}catch(Exception e){Core.Log("Удаление пробного фрагмента: "+e.Message);}}
   },progress,()=>Persist(j));
   if(forecast!=null&&forecast.FromCache)Persist(j);
   return forecast;
  }
 }
}
