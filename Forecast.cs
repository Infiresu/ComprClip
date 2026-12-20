using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace GameClips {
 public sealed class SizeForecast {
  public double Bytes,Saving,OptimisticSaving;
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
  public static string Key(Job j,bool fast){
   var source=new FileInfo(j.Source);var ffmpeg=new FileInfo(Core.FFmpeg);
   return String.Join("|",new[]{"forecast-v1",source.FullName,source.Length.ToString(),source.LastWriteTimeUtc.Ticks.ToString(),ffmpeg.Length.ToString(),ffmpeg.LastWriteTimeUtc.Ticks.ToString(),j.Engine??"nvenc",j.Codec,j.Preset,j.CQ.ToString(),fast.ToString()});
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
  public static SizeForecast Measure(Job j,string key,int minimum,Func<int,double> sample,Action<int,int> progress){
   var ratios=j.ForecastKey==key&&j.ForecastSamples!=null&&j.ForecastSamples.Length<=Positions.Length&&j.ForecastSamples.All(x=>x>0&&!Double.IsNaN(x)&&!Double.IsInfinity(x))?j.ForecastSamples.ToList():new List<double>();
   j.ForecastKey=key;j.ForecastSamples=ratios.ToArray();
   for(int i=ratios.Count;i<5;i++){progress(i,5);ratios.Add(sample(i));j.ForecastSamples=ratios.ToArray();}
   var result=Evaluate(ratios,j.Before);
   // Extend the analysis if mean is below/near the selected threshold but
   // the optimistic bound cannot yet rule out a useful result.
   if(result!=null&&!result.ShouldSkip(minimum)&&result.Saving<minimum+5){
    for(int i=ratios.Count;i<Positions.Length;i++){progress(i,Positions.Length);ratios.Add(sample(i));j.ForecastSamples=ratios.ToArray();}
    result=Evaluate(ratios,j.Before);
   }
   progress(ratios.Count,ratios.Count);
   return result;
  }
  public static SizeForecast Check(Job j,Core.Media media,bool fast,int minimum,CancellationToken c,LivePerformance live,Action<int,int> progress){
   string key=Key(j,fast);
   return Measure(j,key,minimum,i=>{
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
     if(Key(j,fast)!=key)throw new IOException("Исходник изменился во время анализа");
     return ratio;
    }finally{try{File.Delete(path);}catch(Exception e){Core.Log("Удаление пробного фрагмента: "+e.Message);}}
   },progress);
  }
 }
}
