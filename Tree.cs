using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.ComponentModel;
namespace GameClips {
 public class Row:INotifyPropertyChanged {
  public Job J;
  public string Dir;
  public int Level;
  public bool Closed,Root;
  public List<Row> Children=new List<Row>();
  public List<Job> Jobs=new List<Job>();
  public bool Folder{get{return J==null;}}
  public string FileName{get{return Folder?Dir:Current(J);}}
  public static string Current(Job j){return j.State=="Заменён"?j.Output:j.Source;}
  public string Name{get{return Root?Dir:Path.GetFileName(FileName);}}
  public string Indent{get{return (18*Level)+",0,0,0";}}
  public string Arrow{get{return Folder?(Closed?"\uE76C":"\uE70D"):"";}}
  public string Symbol{get{return Folder?"\uE8B7":"\uE768";}}
  public object Thumb{get;set;}
  public double Seconds{get{return Folder?Jobs.Sum(x=>x.Duration):J.Duration;}}
  public string Duration{get{var t=TimeSpan.FromSeconds(Seconds);return t.TotalSeconds>0?string.Format("{0:00}:{1:00}:{2:00}",(int)t.TotalHours,t.Minutes,t.Seconds):"—";}}
  public string Codec{get{return Folder?Jobs.Count+" шт.":J.Codec+" / "+Core.Metric(J)+J.CQ+(J.Test?" • тест":"");}}
  public static string Size(long n){return n<=0?"—":n>=1073741824?(n/1073741824d).ToString("0.##")+" ГБ":(n/1048576d).ToString("0.##")+" МБ";}
  public long Bytes{get{return Folder?Jobs.Sum(j=>j.Before):J.Before;}}
  public long Result{get{return Folder?Jobs.Where(Done).Sum(j=>j.After):Done(J)?J.After:0;}}
  static bool Done(Job j){return j.State=="Готов"||j.State=="Заменён"||j.State=="Тест готов";}
  public string Before{get{return Size(Bytes);}}
  public string After{get{return Size(Result);}}
  public double Percent{get{long b=Folder?Jobs.Where(Done).Sum(j=>j.Before):Bytes;return Result<=0||b<=0?-1:100.0*(b-Result)/b;}}
  public string Saving{get{return Result==0?"—":Percent.ToString("0.#")+" %";}}
  public string State{get{return Folder?Jobs.Count(Done)+" / "+Jobs.Count:J.State;}}
  public string Note{get{return Folder?Dir:J.Note;}}
  double eta=-2;
  public string Estimate{get{
   if(eta==-2)return "—";if(eta<0)return "нет данных";if(eta<60)return "< 1 мин";
   long mins=(long)Math.Ceiling(Math.Min(1e9,eta)/60);
   return mins>=60?(mins/60)+" ч "+(mins%60)+" мин":mins+" мин";
  }}
  public void SetEstimate(Dictionary<Job,double> times){
   var pending=Folder?Jobs.Where(times.ContainsKey).Select(j=>times[j]).ToArray():times.ContainsKey(J)?new[]{times[J]}:new double[0];
   double next=pending.Length==0?-2:pending.Any(x=>x<0)?-1:pending.Sum();
   string old=Estimate;eta=next;if(old!=Estimate&&PropertyChanged!=null)PropertyChanged(this,new PropertyChangedEventArgs("Estimate"));
  }
  public static bool Matches(Job j,string filter){
   return filter==null||filter=="Заменён"&&j.State=="Заменён"||filter=="Ошибки"&&(j.State=="Ошибка"||j.State=="Проверить замену")||filter=="Пропуск"&&j.State=="Пропуск";
  }
  public IEnumerable<Row> Visible(string filter,HashSet<string> filterFolded){
   if(!Folder){if(Matches(J,filter))yield return this;yield break;}
   if(filter!=null&&!Jobs.Any(j=>Matches(j,filter)))yield break;
   yield return this;
   if(filter==null?!Closed:!filterFolded.Contains(Dir))foreach(var row in Children)foreach(var sub in row.Visible(filter,filterFolded))yield return sub;
  }
  public event PropertyChangedEventHandler PropertyChanged;
  public void Refresh(){if(PropertyChanged!=null)PropertyChanged(this,new PropertyChangedEventArgs(""));}
  public void RefreshPreview(){if(PropertyChanged!=null){PropertyChanged(this,new PropertyChangedEventArgs("Duration"));if(!Folder)PropertyChanged(this,new PropertyChangedEventArgs("Thumb"));}}
  IComparable Key(string key){
   switch(key){
    case "Estimate":return eta;case "Duration":return Seconds;case "Before":return Bytes;case "After":return Result;case "Saving":return Percent;
    case "Codec":return Folder?Jobs.Count.ToString("D9"):J.Codec+J.CQ.ToString("D2");
    case "State":return Folder?Jobs.Count(Done).ToString("D9"):State;
    case "Note":return Note;default:return Name;
   }
  }
  public IEnumerable<Row> Walk(bool hidden){
   yield return this;
   if(hidden||!Closed)foreach(var row in Children)foreach(var sub in row.Walk(hidden))yield return sub;
  }
  public static bool Under(string path,string dir){
   return path.StartsWith(dir.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
  }
  public static List<Row> BuildFlat(QueueData q,string key,bool desc,Dictionary<Job,double> times=null){
   var rows=q.Jobs.Select(j=>new Row{J=j,Level=0}).ToList();
   if(times!=null)foreach(var row in rows)row.SetEstimate(times);
   var keys=rows.ToDictionary(r=>r,r=>r.Key(key??"Name"));
   rows.Sort((a,b)=>{
    int order=Comparer<IComparable>.Default.Compare(keys[a],keys[b]);
    if(order!=0)return desc?-order:order;
    order=StringComparer.OrdinalIgnoreCase.Compare(a.FileName,b.FileName);
    return order!=0?order:StringComparer.Ordinal.Compare(a.J.Id,b.J.Id);
   });
   return rows;
  }
  public static List<Row> Build(QueueData q,HashSet<string> folded,string key,bool desc,Dictionary<Job,double> times=null){
   var roots=new List<Row>();var dirs=new Dictionary<string,Row>(StringComparer.OrdinalIgnoreCase);
   foreach(var d in q.Roots.OrderBy(x=>x.Length)){
    if(!roots.Any(r=>Under(d,r.Dir))&&!dirs.ContainsKey(d)){
     var r=new Row{Dir=d,Root=true,Closed=folded.Contains(d)};roots.Add(r);dirs[d]=r;
    }
   }
   foreach(var j in q.Jobs){
    var r=roots.FirstOrDefault(x=>Under(j.Source,x.Dir));
    if(r==null){string d=Path.GetDirectoryName(j.Source);r=new Row{Dir=d,Root=true,Closed=folded.Contains(d)};roots.Add(r);dirs[d]=r;}
    r.Jobs.Add(j);
    var parts=j.Source.Substring(r.Dir.Length).Split(new[]{Path.DirectorySeparatorChar},StringSplitOptions.RemoveEmptyEntries);
    for(int i=0;i<parts.Length-1;i++){
     string d=Path.Combine(r.Dir,parts[i]);Row sub;
     if(!dirs.TryGetValue(d,out sub)){sub=new Row{Dir=d,Level=r.Level+1,Closed=folded.Contains(d)};dirs.Add(d,sub);r.Children.Add(sub);}
     r=sub;r.Jobs.Add(j);
    }
    r.Children.Add(new Row{J=j,Level=r.Level+1});
   }
   if(times!=null)foreach(var row in roots.SelectMany(r=>r.Walk(true)))row.SetEstimate(times);
   // Cache the sort keys: encoding can update a Job while an interactive sort runs.
   var keys=key==null?null:roots.SelectMany(r=>r.Walk(true)).ToDictionary(r=>r,r=>r.Key(key));
   Comparison<Row> cmp=(a,b)=>a.Folder!=b.Folder?(a.Folder?-1:1):(desc?-1:1)*Comparer<IComparable>.Default.Compare(keys[a],keys[b]);
   if(key!=null){roots.Sort(cmp);foreach(var r in dirs.Values)r.Children.Sort(cmp);}
   else foreach(var r in dirs.Values)r.Children=r.Children.OrderByDescending(x=>x.Folder).ToList();
   return roots;
  }
 }
}
