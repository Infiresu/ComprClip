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
[assembly:System.Reflection.AssemblyVersion("0.6.3.0")]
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
   int c=codec,p=preset,theme=ThemeMode;
   string accent=Accent;
   var checkRelease=d.Btn("Проверить обновления",()=>{d.Close();CheckRelease(false);},true);checkRelease.Margin=new Thickness(0,0,0,12);panel.Children.Add(checkRelease);
   Action<string,string[],int,Action<int>> select=(label,items,index,set)=>{
    var b=d.Btn("",()=>{});DropLabel(b,label+"     "+items[index]);b.Margin=new Thickness(0,4,0,4);
    var menu=Menu();menu.PlacementTarget=b;menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
    for(int i=0;i<items.Length;i++){int n=i;Item(menu,items[n],()=>{set(n);DropLabel(b,label+"     "+items[n]);});}
    BindDropDown(b,()=>menu);panel.Children.Add(b);
   };
   select("Тема",new[]{"Как в Windows","Тёмная","Светлая"},theme,x=>theme=x);
   var colorRow=new DockPanel{Margin=new Thickness(0,4,0,10)};
   var defaultColor=d.Btn("Как в Windows",()=>{});defaultColor.Margin=new Thickness(0);DockPanel.SetDock(defaultColor,Dock.Right);colorRow.Children.Add(defaultColor);
   var colorButton=d.Btn("",()=>{});
   Action showColor=()=>{
    var swatch=new Border{Width=19,Height=19,CornerRadius=new CornerRadius(5),Background=new System.Windows.Media.SolidColorBrush(AccentColor(accent)),Margin=new Thickness(0,0,9,0)};
    var content=new StackPanel{Orientation=Orientation.Horizontal};content.Children.Add(swatch);content.Children.Add(new TextBlock{Text=accent=="Windows"?"Акцент Windows":"Акцент "+accent,VerticalAlignment=VerticalAlignment.Center});colorButton.Content=content;
   };
   colorButton.Click+=(s,e)=>{
    using(var picker=new System.Windows.Forms.ColorDialog{FullOpen=true}){
     var color=AccentColor(accent);picker.Color=System.Drawing.Color.FromArgb(color.R,color.G,color.B);
     if(picker.ShowDialog()==System.Windows.Forms.DialogResult.OK){accent=String.Format("#{0:X2}{1:X2}{2:X2}",picker.Color.R,picker.Color.G,picker.Color.B);showColor();}
    }
   };
   defaultColor.Click+=(s,e)=>{accent="Windows";showColor();};showColor();colorRow.Children.Add(colorButton);panel.Children.Add(colorRow);
   select("Кодек",new[]{"HEVC","AV1"},c,x=>c=x);
   select("Пресет NVENC",new[]{"p1","p2","p3","p4","p5","p6","p7"},p,x=>p=x);
   Func<string,int,int,int,Slider> slide=(label,low,high,val)=>{
    var text=new TextBlock{Text=label+val,Margin=new Thickness(0,10,0,4)};panel.Children.Add(text);
    var slider=new Slider{Minimum=low,Maximum=high,Value=val,TickFrequency=1,IsSnapToTickEnabled=true};
    Follow(slider);slider.ValueChanged+=(s,e)=>text.Text=label+slider.Value;panel.Children.Add(slider);return slider;
   };
   var quality=slide("Качество CQ     ",1,35,cq);var saving=slide("Минимальная экономия, %     ",15,95,min);
   Func<string,bool,CheckBox> check=(s,x)=>{var b=new CheckBox{Content=s,IsChecked=x,Margin=new Thickness(0,10,0,5)};b.SetResourceReference(CheckBox.ForegroundProperty,"fg");panel.Children.Add(b);return b;};
   var fast=check("Быстрый NVENC  •  один проход",Core.Fast);var updates=check("Проверять обновления при запуске",auto);
   var apply=check("Применить к выделенным ожидающим клипам",false);
   var line=new WrapPanel{Margin=new Thickness(0,18,0,12)};panel.Children.Add(line);
   line.Children.Add(d.Btn("Журнал",()=>Process.Start("explorer.exe",Core.Quote(Core.Data))));
   line=new WrapPanel();panel.Children.Add(line);
   line.Children.Add(d.Btn("Сохранить",()=>{
    try{
     SetAppearance(theme,accent);
     codec=c;preset=p;cq=(int)quality.Value;min=(int)saving.Value;auto=updates.IsChecked==true;Core.Fast=fast.IsChecked==true;
     File.WriteAllLines(prefs,new[]{repo,auto.ToString(),Core.Fast.ToString(),codec.ToString(),cq.ToString(),preset.ToString(),min.ToString()});
     if(apply.IsChecked==true)foreach(var j in Files().Where(j=>Eligible(j)&&j!=activeJob))Apply(j);
     Save();Render();d.Close();
    }catch(Exception ex){MessageBox.Show(this,ex.Message);}
   },true));line.Children.Add(d.Btn("Отмена",d.Close));
   d.Content=null;
   var overlay=new Grid{Background=Paint("#73050914")};
   var card=new Border{CornerRadius=new CornerRadius(19),Width=510,MaxHeight=Math.Max(200,ActualHeight-50),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Child=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
   card.SetResourceReference(Border.BackgroundProperty,"card");
   overlay.Children.Add(card);var shell=(Grid)root.Parent;shell.Children.Add(overlay);System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(overlay,true);
   root.Effect=new System.Windows.Media.Effects.BlurEffect{Radius=6};root.IsEnabled=false;
   System.Windows.Input.KeyEventHandler escape=null;
   escape=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape)d.Close();};
   PreviewKeyDown+=escape;
   d.Closed+=(s,e)=>{PreviewKeyDown-=escape;root.Effect=null;root.IsEnabled=true;shell.Children.Remove(overlay);};
   overlay.MouseLeftButtonDown+=(s,e)=>{if(e.OriginalSource==overlay)d.Close();};
  }
  async void CheckRelease(bool silent){
   if(checking||playingPreview)return;
   if(busy){if(!silent)MessageBox.Show(this,"Дождитесь окончания обработки, чтобы установить обновление.");return;}
   string source=repo;
   if(source==""){Error("Сначала укажите репозиторий GitHub.");return;}
   checking=true;
   string file=null;
   try{
    if(!busy)feedback.Text="Проверяю GitHub Releases…";
    ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
    using(var web=new WebClient()){
     web.Headers["User-Agent"]="ComprClip/0.6.3";
     var json=await web.DownloadStringTaskAsync(new Uri("https://api.github.com/repos/"+source+"/releases/latest"));
     if(!IsVisible||busy||playingPreview)return;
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
     if(busy||playingPreview)return;downloading=true;Buttons();progress.Set(0,true);
     file=Path.Combine(Path.GetTempPath(),"ComprClip-"+Guid.NewGuid().ToString("N")+".exe");
     web.DownloadProgressChanged+=(s,e)=>{if(IsVisible&&downloading){feedback.Text="Загрузка "+e.ProgressPercentage+"%";progress.Set(e.ProgressPercentage*.95);}};
     web.Headers["User-Agent"]="ComprClip/0.6.3";
     await web.DownloadFileTaskAsync(new Uri("https://github.com/"+source+"/releases/download/"+Uri.EscapeDataString(tag)+"/ComprClip-Setup.exe"),file);
     feedback.Text="Проверка загруженного обновления…";progress.Set(97);
     string hash=await Task.Run(()=>Core.Hash(file,CancellationToken.None));
     if(!IsVisible)return;
     if(!digest.Equals("sha256:"+hash,StringComparison.OrdinalIgnoreCase))throw new Exception("Ошибка проверки SHA-256");
     if(busy||playingPreview){Error("Дождитесь окончания обработки или закройте предпросмотр и повторите обновление.");return;}
     progress.Set(100);feedback.Text="Запуск установщика…";await Task.Delay(350);
     if(!IsVisible)return;Save();
     if(preview!=null)preview.Cancel();
     Process.Start(new ProcessStartInfo(file,"/update "+Process.GetCurrentProcess().Id){UseShellExecute=false,WorkingDirectory=Path.GetTempPath()});
     file=null;Close();
    }
   }catch(Exception e){Core.Log(e.ToString());if(IsVisible&&!busy){feedback.Text="Обновление недоступно. Подробности в журнале.";if(!silent)Error(e.Message);}}
   finally{if(file!=null)try{File.Delete(file);}catch{}checking=false;if(downloading){downloading=false;if(IsVisible){progress.Set(0,true);Buttons();Previews();}}}
  }
 }
}
