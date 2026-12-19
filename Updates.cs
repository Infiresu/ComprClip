using System;
using System.IO;
using System.Net;
using System.Linq;
using System.Diagnostics;
using System.Windows.Forms;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
[assembly:System.Reflection.AssemblyVersion("0.4.0.0")]
namespace GameClips {
 public partial class MainForm {
  const string DefaultRepository = "Infiresu/ComprClip";
  TextBox repo;
  Button update;
  Label feedback;
  CheckBox fast,auto;
  string prefs=Path.Combine(Core.Data,"settings.ini");
  void InstallSettings(TableLayoutPanel layout,FlowLayoutPanel header){
   header.Controls.Add(openLog);
   var panel=Flow();layout.Controls.Add(panel,0,4);
   fast=new CheckBox{AutoSize=true,Text="Ускорить NVENC • один проход, анализ 16 кадров",Checked=true};
   panel.Controls.Add(fast);panel.SetFlowBreak(fast,true);
   auto=new CheckBox{AutoSize=true,Text="Проверять обновления при запуске",Checked=true};
   panel.Controls.Add(auto);panel.SetFlowBreak(auto,true);
   panel.Controls.Add(L("GitHub",10,true));repo=new TextBox{Text=DefaultRepository,Width=240,Margin=new Padding(5,9,5,0)};DarkInput(repo);panel.Controls.Add(repo);
   panel.Controls.Add(B("Сохранить",(s,e)=>{if(Store())feedback.Text="Настройки сохранены";}));
   update=B("Проверить обновления",(s,e)=>CheckRelease(false));panel.Controls.Add(update);panel.SetFlowBreak(update,true);
   feedback=L("Обновления ComprClip загружаются с GitHub Releases.",9);feedback.ForeColor=Muted;panel.Controls.Add(feedback);
   if(File.Exists(prefs)){
    var a=File.ReadAllLines(prefs);
    if(a.Length==7){
     repo.Text=string.IsNullOrWhiteSpace(a[0])?DefaultRepository:a[0];auto.Checked=a[1]=="True";fast.Checked=a[2]=="True";
     int v;
     if(int.TryParse(a[3],out v)&&v>=0&&v<=1)codec.SelectedIndex=v;
     if(int.TryParse(a[4],out v)&&v>=1&&v<=35)cq.Value=v;
     if(int.TryParse(a[5],out v)&&v>=0&&v<=6)preset.SelectedIndex=v;
     if(int.TryParse(a[6],out v)&&v>=15&&v<=95)min.Value=v;
    }
   }
   Core.Fast=fast.Checked;fast.CheckedChanged+=(s,e)=>Core.Fast=fast.Checked;
   Shown+=(s,e)=>{if(auto.Checked&&repo.Text.Length>0)CheckRelease(true);};
   FormClosing+=(s,e)=>{if(!busy)Store();};
  }
  bool Store(){
   try{
    if(repo.Text.Trim()!=""&&!Regex.IsMatch(repo.Text.Trim(),@"^[a-zA-Z0-9-]+/[a-zA-Z0-9_-][a-zA-Z0-9_.-]*$"))throw new Exception("Формат GitHub — владелец/проект");
    File.WriteAllLines(prefs,new[]{repo.Text.Trim(),auto.Checked.ToString(),fast.Checked.ToString(),codec.SelectedIndex.ToString(),cq.Value.ToString(),preset.SelectedIndex.ToString(),min.Value.ToString()});return true;
   }catch(Exception e){Error(e.Message);return false;}
  }
  async void CheckRelease(bool silent){
   if(!Store())return;
   string source=repo.Text.Trim();
   if(source==""){Info("Сначала укажите репозиторий GitHub.");return;}
   update.Enabled=repo.Enabled=false;
   string file=null;
   try{
    feedback.Text="Проверяю GitHub Releases…";
    ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
    using(var web=new WebClient()){
     web.Headers["User-Agent"]="ComprClip/0.4.0";
     var json=await web.DownloadStringTaskAsync(new Uri("https://api.github.com/repos/"+source+"/releases/latest"));
     if(IsDisposed)return;
     var release=Core.Dict(new JavaScriptSerializer().DeserializeObject(json));
     var tag=Core.S(release,"tag_name");Version v;
     if(!Version.TryParse(tag.TrimStart('v'),out v))throw new Exception("Неверная версия релиза");
     v=new Version(v.Major,v.Minor,Math.Max(0,v.Build),Math.Max(0,v.Revision));
     if(v<=typeof(MainForm).Assembly.GetName().Version){feedback.Text="Установлена актуальная версия";return;}
     var asset=((object[])release["assets"]).Select(Core.Dict).FirstOrDefault(x=>Core.S(x,"name")=="ComprClip-Setup.exe");
     if(asset==null)throw new Exception("В релизе отсутствует ComprClip-Setup.exe");
     string digest=Core.S(asset,"digest");
     if(!Regex.IsMatch(digest,"^sha256:[0-9a-fA-F]{64}$"))throw new Exception("Нет SHA-256 в GitHub Releases");
     feedback.Text="Доступна версия "+v;
     if(busy||MessageBox.Show(this,"Скачать и установить ComprClip "+v+" из "+source+"? Программа перезапустится.","Обновление",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
     file=Path.Combine(Path.GetTempPath(),"ComprClip-"+Guid.NewGuid().ToString("N")+".exe");
     web.DownloadProgressChanged+=(s,e)=>{if(!IsDisposed)feedback.Text="Загрузка "+e.ProgressPercentage+"%";};
     web.Headers["User-Agent"]="ComprClip/0.4.0";
     await web.DownloadFileTaskAsync(new Uri("https://github.com/"+source+"/releases/download/"+Uri.EscapeDataString(tag)+"/ComprClip-Setup.exe"),file);
     string hash=await Task.Run(()=>Core.Hash(file,CancellationToken.None));
     if(IsDisposed)return;
     if(!digest.Equals("sha256:"+hash,StringComparison.OrdinalIgnoreCase))throw new Exception("Ошибка проверки SHA-256");
     if(busy){Info("Дождитесь окончания обработки и повторите обновление.");return;}
     Save();Process.Start(file,"/update "+Process.GetCurrentProcess().Id);file=null;Close();
    }
   }catch(Exception e){Core.Log(e.ToString());if(!IsDisposed){feedback.Text="Обновление недоступно. Подробности в журнале.";if(!silent)Error(e.Message);}}
   finally{if(file!=null)try{File.Delete(file);}catch{}if(!IsDisposed)repo.Enabled=update.Enabled=true;}
  }
 }
}
