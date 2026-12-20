using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;
using GameClips;
class InstallTest {
 static void Check(bool success){if(!success)throw new Exception("Install test failed");}
 static MemoryStream MakePayload(){
  var stream=new MemoryStream();
  using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true)){
   using(var text=new StreamWriter(zip.CreateEntry("ComprClip.exe").Open()))text.Write("new");
   using(var text=new StreamWriter(zip.CreateEntry("bin/ffmpeg.exe").Open()))text.Write("new ffmpeg");
  }
  stream.Position=0;return stream;
 }
 static void Main(){
  var root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"))).FullName;
  var app=Directory.CreateDirectory(Path.Combine(root,"app")).FullName;
  string exe=Path.Combine(app,"ComprClip.exe");
  try{
   File.WriteAllText(exe,"old");File.WriteAllText(Path.Combine(app,"installed.txt"),"ComprClip.exe");
   using(var locked=new FileStream(exe,FileMode.Open,FileAccess.Read,FileShare.None)){
    using(var payload=MakePayload()){
     bool failed=false;
     try{InstallFiles.Replace(app,payload,s=>{},500);}
     catch(IOException e){failed=e.Message.Contains(exe);}
     Check(failed&&File.Exists(exe));
    }
   }
   Check(File.ReadAllText(exe)=="old");
   var progress=new List<double>();
   using(var locked=new FileStream(exe,FileMode.Open,FileAccess.Read,FileShare.None)){
    var release=Task.Run(()=>{Thread.Sleep(1200);locked.Dispose();});
    using(var payload=MakePayload())InstallFiles.Replace(app,payload,s=>{},5000,progress.Add);
    release.Wait();
   }
   Check(File.ReadAllText(exe)=="new"&&File.Exists(Path.Combine(app,"bin","ffmpeg.exe")));
   Check(Directory.GetDirectories(root).Length==1);
   Check(progress.Count>=3&&progress.Last()==97&&progress.SequenceEqual(progress.OrderBy(x=>x)));
   Console.WriteLine("Passed: monotonic extraction and commit progress");
   Console.WriteLine("Passed: lock reports exact path, failed update preserves old install, retry succeeds after lock released.");
  }finally{Directory.Delete(root,true);}
 }
}

