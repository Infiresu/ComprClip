using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Media.Imaging;

namespace GameClips {
 public sealed class ThumbnailResult {
  public BitmapImage Frame;
  public double Duration;
  public bool FromCache;
  public string CacheKey;
 }
 public static class ThumbnailCache {
  static readonly string Folder=Path.Combine(Core.Data,"thumbnails-v1");
  // No full-file hashing: a path, length and modification time identify the version.
  public static string Key(string file) {
   var info=new FileInfo(file);
   if(!info.Exists)throw new FileNotFoundException("Клип не найден",file);
   string version=Path.GetFullPath(file).ToUpperInvariant()+"|"+info.Length.ToString(CultureInfo.InvariantCulture)+"|"+info.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture);
   using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(version))).Replace("-","").ToLowerInvariant();
  }
  static readonly Regex CacheName=new Regex(@"^[0-9a-f]{64}\.jpg$|^[0-9a-f]{32}\.tmp\.jpg$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
  public static string TryKey(string file){try{return Key(file);}catch{return null;}}
  static IEnumerable<string> Entries(){
   if(!Directory.Exists(Folder)||(File.GetAttributes(Folder)&FileAttributes.ReparsePoint)!=0)yield break;
   foreach(string file in Directory.EnumerateFiles(Folder,"*.jpg",SearchOption.TopDirectoryOnly)){
    if(CacheName.IsMatch(Path.GetFileName(file)))yield return file;
   }
  }
  public static long Size(){
   long total=0;foreach(string file in Entries())try{total+=new FileInfo(file).Length;}catch(IOException){}
   return total;
  }
  public static void DeleteKey(string key){
   if(String.IsNullOrEmpty(key)||!Regex.IsMatch(key,@"^[0-9a-f]{64}$"))return;
   try{if(Directory.Exists(Folder)&&(File.GetAttributes(Folder)&FileAttributes.ReparsePoint)==0)File.Delete(Path.Combine(Folder,key+".jpg"));}
   catch(Exception e){Core.Log("Очистка миниатюры: "+e.Message);}
  }
  // Run only when no thumbnail extraction is in progress. Never traverse subdirectories.
  public static HashSet<string> Prune(IEnumerable<string> paths){
   var keep=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   foreach(string path in paths.Distinct(StringComparer.OrdinalIgnoreCase)){
    string key=TryKey(path);if(key!=null)keep.Add(key);
   }
   foreach(string file in Entries().ToArray()){
    if(keep.Contains(Path.GetFileNameWithoutExtension(file)))continue;
    try{File.Delete(file);}catch(Exception e){Core.Log("Очистка миниатюр: "+e.Message);}
   }
   return keep;
  }
  public static void Clear(){
   foreach(string file in Entries().ToArray())File.Delete(file);
  }
  static BitmapImage ReadImage(string file){
   using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
    var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=stream;image.EndInit();image.Freeze();return image;
   }
  }
  public static ThumbnailResult Load(string file,double seconds,CancellationToken cancel){
   var result=new ThumbnailResult{Duration=seconds};
   using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel)){
    deadline.CancelAfter(TimeSpan.FromSeconds(15));var ct=deadline.Token;ct.ThrowIfCancellationRequested();
    string key=Key(file),cache=Path.Combine(Folder,key+".jpg");result.CacheKey=key;
    if(File.Exists(cache)){
     try{result.Frame=ReadImage(cache);result.FromCache=true;}
     catch(Exception){try{File.Delete(cache);}catch{}}
    }
    if(seconds<=0){
     try{result.Duration=Core.Probe(file,ct).Duration;}catch(OperationCanceledException){if(cancel.IsCancellationRequested||result.Frame==null)throw;}catch(Exception e){Core.Log("Длительность миниатюры: "+e.Message);}
    }
    cancel.ThrowIfCancellationRequested();
    if(result.Frame!=null){if(Key(file)!=key)throw new IOException("Клип изменился при загрузке миниатюры");return result;}
    ct.ThrowIfCancellationRequested();
    string temp=null;
    try{
     try{Directory.CreateDirectory(Folder);temp=Path.Combine(Folder,Guid.NewGuid().ToString("N")+".tmp.jpg");}
     catch{temp=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".jpg");}
     Action<string> extract=position=>Core.Run(Core.FFmpeg,new[]{"-nostdin","-v","error","-n","-threads","1","-ss",position,"-i",file,"-map","0:v:0","-an","-sn","-dn","-frames:v","1","-filter_threads","1","-vf","scale=128:72:force_original_aspect_ratio=decrease","-threads","1","-q:v","4",temp},ct,null,false);
     try{extract(result.Duration>=2?"1":"0");}
     catch(IOException){if(result.Duration<2)throw;if(File.Exists(temp))File.Delete(temp);extract("0");}
     if(!File.Exists(temp)&&result.Duration>=2)extract("0");
     ct.ThrowIfCancellationRequested();
     if(!String.Equals(key,Key(file),StringComparison.Ordinal))throw new IOException("Клип изменился при создании миниатюры");
     result.Frame=ReadImage(temp);
     try{ct.ThrowIfCancellationRequested();if(!File.Exists(cache)){if(Path.GetDirectoryName(temp)==Folder)File.Move(temp,cache);else File.Copy(temp,cache,false);}}
     catch(Exception e){Core.Log("Кэш миниатюр: "+e.Message);}
     return result;
    }finally{if(temp!=null)try{File.Delete(temp);}catch{}}
   }
  }
 }
}
