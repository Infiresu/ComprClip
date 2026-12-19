using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using GameClips;
class TreeTest {
 static void Check(bool b){if(!b)throw new Exception("Test failed");}
 static void Main(){
  var tmp=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"))).FullName;
  try{
   var q=new QueueData();var a=Path.Combine(tmp,"A");var sub=Path.Combine(a,"Sub");var b=Path.Combine(tmp,"B");
   Directory.CreateDirectory(sub);Directory.CreateDirectory(b);
   q.Roots.AddRange(new[]{a,b,sub});
   foreach(var f in new[]{Path.Combine(sub,"b.mp4"),Path.Combine(sub,"a.mp4"),Path.Combine(a,"1.mkv"),Path.Combine(b,"2.mp4")}){
    File.WriteAllBytes(f,new byte[100]);q.Jobs.Add(new Job{Id=Guid.NewGuid().ToString("N"),Before=100,Source=f,Duration=q.Jobs.Count+1,Codec="HEVC",CQ=22,State="Ожидает"});
   }
   var folded=new HashSet<string>{sub};
   var t=Row.Build(q,folded,"Name",false);
   Check(t.Count==2&&t[0].Seconds==6&&t[0].Walk(false).Count()==3);
   Check(t.SelectMany(r=>r.Walk(true)).Where(r=>!r.Folder).Select(r=>r.Name).SequenceEqual(new[]{"a.mp4","b.mp4","1.mkv","2.mp4"}));
   foreach(var key in new[]{"Name","Duration","Before","After","Saving","Codec","State","Note"})foreach(bool desc in new[]{false,true})
    Check(Row.Build(q,folded,key,desc).SelectMany(r=>r.Walk(true)).Count(r=>!r.Folder)==4);
   Check(Row.Build(q,folded,"Duration",true)[0].Walk(true).First(r=>!r.Folder).Seconds==2);
   var ct=CancellationToken.None;
   foreach(var j in q.Jobs){
    j.Output=Core.OutputName(j);File.WriteAllBytes(j.Output,new byte[50]);j.After=50;j.MinSaving=15;
    j.State="Готов";j.Created=j.Modified=DateTime.UtcNow.Ticks;
    j.SourceHash=Core.Hash(j.Source,ct);j.OutputHash=Core.Hash(j.Output,ct);
    var changed=new byte[100];changed[0]=1;File.WriteAllBytes(j.Source,changed);
    try{Core.ReplaceOriginal(j,ct,()=>{});throw new Exception("Unsafe replacement");}catch(IOException){}
    Check(File.ReadAllBytes(j.Source)[0]==1);File.WriteAllBytes(j.Source,new byte[100]);
    Core.ReplaceOriginal(j,ct,()=>{});Check(j.State=="Заменён"&&new FileInfo(j.Output).Length==50&&j.Backup==null);
   }
   Check(Core.Scan(tmp,ct).Count()==4);
   Console.WriteLine("Passed: nested roots, collapsed folders, sorting, changed sources, MP4/MKV replacement, rescan");
  }finally{Directory.Delete(tmp,true);}
 }
}
