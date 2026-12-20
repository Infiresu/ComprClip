using System;
using System.IO;
using System.Net;
using System.Linq;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
[assembly:System.Reflection.AssemblyVersion("0.6.0.0")]
namespace GameClips {
 public partial class MainForm {
  const string DefaultRepository = "Infiresu/ComprClip";
  string prefs=Path.Combine(Core.Data,"settings.ini");
  int codec=0,cq=22,preset=6,min=15;
  bool auto=true,checking;
  string repo=DefaultRepository;
  void LoadPrefs(){
   if(!File.Exists(prefs))return;
   var a=File.ReadAllLines(prefs);if(a.Length!=7)return;
   if(Regex.IsMatch(a[0],@"^[a-zA-Z0-9-]+/[a-zA-Z0-9_-][a-zA-Z0-9_.-]*$"))repo=a[0];
   auto=a[1]=="True";Core.Fast=a[2]=="True";int v;
   if(int.TryParse(a[3],out v)&&v>=0&&v<=1)codec=v;
   if(int.TryParse(a[4],out v)&&v>=1&&v<=35)cq=v;
   if(int.TryParse(a[5],out v)&&v>=0&&v<=6)preset=v;
   if(int.TryParse(a[6],out v)&&v>=15&&v<=95)min=v;
  }
  void Apply(Job j){j.Codec=codec==0?"HEVC":"AV1";j.CQ=cq;j.Preset="p"+(preset+1);j.MinSaving=min;}
  void Preferences(){
   StackPanel panel;var d=Dialog("Настройки",out panel);
   int c=codec,p=preset;
   Action<string,string[],int,Action<int>> select=(label,items,index,set)=>{
    var b=d.Btn(label+"     "+items[index]+"    ⌄",()=>{});b.Margin=new Thickness(0,4,0,4);
    var menu=Menu();menu.PlacementTarget=b;menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
    for(int i=0;i<items.Length;i++){int n=i;Item(menu,items[n],()=>{set(n);b.Content=label+"     "+items[n]+"    ⌄";});}
    b.Click+=(s,e)=>menu.IsOpen=true;panel.Children.Add(b);
   };
   select("Кодек",new[]{"HEVC","AV1"},c,x=>c=x);
   select("Пресет NVENC",new[]{"p1","p2","p3","p4","p5","p6","p7"},p,x=>p=x);
   Func<string,int,int,int,Slider> slide=(label,low,high,val)=>{
    var text=new TextBlock{Text=label+val,Margin=new Thickness(0,10,0,4)};panel.Children.Add(text);
    var slider=new Slider{Minimum=low,Maximum=high,Value=val,TickFrequency=1,IsSnapToTickEnabled=true};
    Follow(slider);slider.ValueChanged+=(s,e)=>text.Text=label+slider.Value;panel.Children.Add(slider);return slider;
   };
   var quality=slide("Качество CQ     ",1,35,cq);var saving=slide("Минимальная экономия, %     ",15,95,min);
   Func<string,bool,CheckBox> check=(s,x)=>{var b=new CheckBox{Content=s,IsChecked=x,Foreground=Paint("White"),Margin=new Thickness(0,10,0,5)};panel.Children.Add(b);return b;};
   var fast=check("Быстрый NVENC  •  один проход",Core.Fast);var updates=check("Проверять обновления при запуске",auto);
   var apply=check("Применить к выделенным ожидающим клипам",false);
   var line=new WrapPanel{Margin=new Thickness(0,18,0,12)};panel.Children.Add(line);
   line.Children.Add(d.Btn("Журнал",()=>Process.Start("explorer.exe",Core.Quote(Core.Data))));
   line.Children.Add(d.Btn("Обновления",()=>{d.Close();CheckRelease(false);}));
   line.Children.Add(d.Btn("Тест NVENC",()=>{d.Close();TestEncoder(c);}));
   line=new WrapPanel();panel.Children.Add(line);
   line.Children.Add(d.Btn("Сохранить",()=>{
    try{
     codec=c;preset=p;cq=(int)quality.Value;min=(int)saving.Value;auto=updates.IsChecked==true;Core.Fast=fast.IsChecked==true;
     File.WriteAllLines(prefs,new[]{repo,auto.ToString(),Core.Fast.ToString(),codec.ToString(),cq.ToString(),preset.ToString(),min.ToString()});
     if(apply.IsChecked==true)foreach(var j in Files().Where(Eligible))Apply(j);
     Save();Render();d.Close();
    }catch(Exception ex){MessageBox.Show(this,ex.Message);}
   },true));line.Children.Add(d.Btn("Отмена",d.Close));
   d.Content=null;
   var overlay=new Grid{Background=Paint("#73050914")};
   var card=new Border{Background=Paint("#25273A"),CornerRadius=new CornerRadius(19),Width=510,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Child=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
   overlay.Children.Add(card);var shell=(Grid)root.Parent;shell.Children.Add(overlay);System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(overlay,true);
   root.Effect=new System.Windows.Media.Effects.BlurEffect{Radius=6};root.IsEnabled=false;
   System.Windows.Input.KeyEventHandler escape=null;
   escape=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape)d.Close();};
   PreviewKeyDown+=escape;
   d.Closed+=(s,e)=>{PreviewKeyDown-=escape;root.Effect=null;root.IsEnabled=true;shell.Children.Remove(overlay);};
   overlay.MouseLeftButtonDown+=(s,e)=>{if(e.OriginalSource==overlay)d.Close();};
  }
  async void TestEncoder(int c){
   Start();var ct=cancel.Token;feedback.Text="Проверка NVENC…";
   try{await Task.Run(()=>Core.Run(Core.FFmpeg,new[]{"-nostdin","-v","error","-f","lavfi","-i","color=size=1920x1080:rate=30","-frames:v","5","-c:v",c==0?"hevc_nvenc":"av1_nvenc","-f","null","-"},ct));feedback.Text="NVENC готов";}
   catch(Exception e){feedback.Text="Тест прерван";Error(e.Message);}finally{End();}
  }
  async void CheckRelease(bool silent){
   if(checking||playingPreview)return;
   string source=repo;
   if(source==""){Error("Сначала укажите репозиторий GitHub.");return;}
   checking=true;
   string file=null;
   try{
    feedback.Text="Проверяю GitHub Releases…";
    ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
    using(var web=new WebClient()){
     web.Headers["User-Agent"]="ComprClip/0.6.0";
     var json=await web.DownloadStringTaskAsync(new Uri("https://api.github.com/repos/"+source+"/releases/latest"));
     if(!IsVisible)return;
     var release=Core.Dict(new JavaScriptSerializer().DeserializeObject(json));
     var tag=Core.S(release,"tag_name");Version v;
     if(!Version.TryParse(tag.TrimStart(new[]{'v'}),out v))throw new Exception("Неверная версия релиза");
     v=new Version(v.Major,v.Minor,Math.Max(0,v.Build),Math.Max(0,v.Revision));
     if(v<=typeof(MainForm).Assembly.GetName().Version){feedback.Text="Установлена актуальная версия";return;}
     var asset=((object[])release["assets"]).Select(Core.Dict).FirstOrDefault(x=>Core.S(x,"name")=="ComprClip-Setup.exe");
     if(asset==null)throw new Exception("В релизе отсутствует ComprClip-Setup.exe");
     string digest=Core.S(asset,"digest");
     if(!Regex.IsMatch(digest,"^sha256:[0-9a-fA-F]{64}$"))throw new Exception("Нет SHA-256 в GitHub Releases");
     feedback.Text="Доступна версия "+v;
     if(busy||playingPreview||MessageBox.Show(this,"Скачать и установить ComprClip "+v+" из "+source+"? Программа перезапустится.","Обновление",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
     file=Path.Combine(Path.GetTempPath(),"ComprClip-"+Guid.NewGuid().ToString("N")+".exe");
     web.DownloadProgressChanged+=(s,e)=>{if(IsVisible)feedback.Text="Загрузка "+e.ProgressPercentage+"%";};
     web.Headers["User-Agent"]="ComprClip/0.6.0";
     await web.DownloadFileTaskAsync(new Uri("https://github.com/"+source+"/releases/download/"+Uri.EscapeDataString(tag)+"/ComprClip-Setup.exe"),file);
     string hash=await Task.Run(()=>Core.Hash(file,CancellationToken.None));
     if(!IsVisible)return;
     if(!digest.Equals("sha256:"+hash,StringComparison.OrdinalIgnoreCase))throw new Exception("Ошибка проверки SHA-256");
     if(busy||playingPreview){Error("Дождитесь окончания обработки или закройте предпросмотр и повторите обновление.");return;}
     Save();
     if(preview!=null)preview.Cancel();
     Process.Start(new ProcessStartInfo(file,"/update "+Process.GetCurrentProcess().Id){UseShellExecute=false,WorkingDirectory=Path.GetTempPath()});
     file=null;Close();
    }
   }catch(Exception e){Core.Log(e.ToString());if(IsVisible){feedback.Text="Обновление недоступно. Подробности в журнале.";if(!silent)Error(e.Message);}}
   finally{if(file!=null)try{File.Delete(file);}catch{}checking=false;}
  }
 }
}
