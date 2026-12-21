using System;
using System.IO;
using System.Net;
using System.Linq;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
[assembly:System.Reflection.AssemblyVersion("0.7.6.0")]
[assembly:System.Reflection.AssemblyFileVersion("0.7.6.0")]
[assembly:System.Reflection.AssemblyTitle("ComprClip")]
[assembly:System.Reflection.AssemblyProduct("ComprClip")]
[assembly:System.Reflection.AssemblyDescription("ComprClip — сжатие игровых клипов")]
namespace GameClips {
 public partial class MainForm {
  const string DefaultRepository = "Infiresu/ComprClip";
  string prefs=Path.Combine(Core.Data,"settings.ini");
  int codec=0,cq=22,preset=6,min=15;
  bool auto=true,checking,forecastEnabled=true;
  int forecastMinimum=15;
  string repo=DefaultRepository;
  void LoadPrefs(){
   if(!File.Exists(prefs))return;
   var a=File.ReadAllLines(prefs);if(a.Length<7)return;
   if(Regex.IsMatch(a[0],@"^[a-zA-Z0-9-]+/[a-zA-Z0-9_-][a-zA-Z0-9_.-]*$"))repo=a[0];
   auto=a[1]=="True";Core.Fast=a[2]=="True";int v;
   if(int.TryParse(a[3],out v)&&v>=0&&v<=1)codec=v;
   if(int.TryParse(a[4],out v)&&v>=1&&v<=35)cq=v;
   if(int.TryParse(a[5],out v)&&v>=0&&v<=6)preset=v;
   if(int.TryParse(a[6],out v)&&v>=1&&v<=95)min=v;
   if(a.Length>=12){
    int n;if(int.TryParse(a[7],out n)&&n>=0&&n<=3)mode=n;
    for(int i=1;i<=2;i++){
     if(int.TryParse(a[6+i*2],out n)&&n>=0&&n<options[i].Length)presets[i]=n;
     if(int.TryParse(a[7+i*2],out n)&&n>=1&&n<=35)levels[i]=n;
    }
   }
   if(a.Length>=15){
    if(int.TryParse(a[12],out v)&&v>=0&&v<=3)performance=(WorkMode)v;
    automaticGaming=a[13]=="True";games=PerformancePolicy.GameNames(a[14]);
   }
   if(a.Length>=17){forecastEnabled=a[15]=="True";if(int.TryParse(a[16],out v)&&v>=1&&v<=95)forecastMinimum=v;}
   int prior;if(a.Length>=18&&int.TryParse(a[17],out prior)&&prior>=0&&prior<engines.Length)detected=prior;
   else{
    var last=q.Jobs.Where(j=>!j.Test&&Eligible(j)).Select(j=>Array.IndexOf(engines,j.Engine??"nvenc")).FirstOrDefault(i=>i>=0);
    detected=last;
   }
  }
  int mode,detected;
  int[] presets={6,2,6},levels={22,22,22};
  static readonly string[] engines={"nvenc","amf","qsv"},names={"NVIDIA NVENC","AMD AMF","Intel Quick Sync"};
  static readonly string[][] options={new[]{"p1","p2","p3","p4","p5","p6","p7"},new[]{"speed","balanced","quality"},new[]{"veryfast","faster","fast","medium","slow","slower","veryslow"}};
  int profileRevision,resolvedRevision=-1;
  Job ProfileFor(int index){
   return new Job{Engine=engines[index],Codec=codec==0?"HEVC":"AV1",CQ=index==0?cq:levels[index],Preset=options[index][index==0?preset:presets[index]],MinSaving=min,ProfileFast=Core.Fast};
  }
  Job CurrentProfile(){return ProfileFor(mode==0?detected:mode-1);}
  static void Assign(Job j,Job profile){
   j.Engine=profile.Engine;j.Codec=profile.Codec;j.CQ=profile.CQ;j.Preset=profile.Preset;j.MinSaving=profile.MinSaving;j.ProfileFast=profile.ProfileFast;
  }
  // Apply only to work that still needs encoding. Keep verified outputs and
  // active jobs tied to the exact parameters used to generate them.
  public static bool ApplyPendingProfile(Job j,Job profile,bool forecastEnabled,int forecastMinimum){
   if(!Eligible(j))return false;
   bool encodingChanged=(j.Engine??"nvenc")!=profile.Engine||j.Codec!=profile.Codec||j.CQ!=profile.CQ||j.Preset!=profile.Preset||(j.ProfileFast.HasValue&&j.ProfileFast!=profile.ProfileFast);
   bool thresholdChanged=j.MinSaving!=profile.MinSaving;
   if(j.State=="Пропуск"&&j.Note!="Уже HEVC или AV1"){
    bool retry=encodingChanged;
    if(j.ForecastSkipped){
     var prediction=Forecast.Evaluate(j.ForecastSamples??new double[0],j.Before);
     retry|=!forecastEnabled||prediction==null||!prediction.ShouldSkip(forecastMinimum);
    }else if(thresholdChanged&&profile.MinSaving<j.MinSaving){
     retry|=j.Before<=0||j.After<=0||100.0*(1-(double)j.After/j.Before)>=profile.MinSaving;
    }
    if(retry){j.State="Ожидает";j.Note=null;j.ForecastSkipped=false;j.After=0;}
   }
   bool changed=encodingChanged||thresholdChanged||j.Engine!=profile.Engine||j.ProfileFast!=profile.ProfileFast;
   Assign(j,profile);return changed;
  }
  void ApplyQueueProfile(Job profile){
   foreach(var j in q.Jobs)if(j!=activeJob&&j!=replacing)ApplyPendingProfile(j,profile,forecastEnabled,forecastMinimum);
  }
  void SavePrefs(){
   File.WriteAllLines(prefs,new[]{repo,auto.ToString(),Core.Fast.ToString(),codec.ToString(),cq.ToString(),preset.ToString(),min.ToString(),mode.ToString(),presets[1].ToString(),levels[1].ToString(),presets[2].ToString(),levels[2].ToString(),((int)performance).ToString(),automaticGaming.ToString(),String.Join(";",games),forecastEnabled.ToString(),forecastMinimum.ToString(),detected.ToString()});
  }
  async Task<Job> ResolveProfile(CancellationToken ct){
   while(true){
    ct.ThrowIfCancellationRequested();
    int revision=profileRevision,choice=mode;
    if(resolvedRevision==revision)return CurrentProfile();
    var candidates=Enumerable.Range(0,3).Select(ProfileFor).ToArray();
    int found=-1;
    for(int i=0;i<3;i++){
     if(choice!=0&&choice!=i+1)continue;
     var candidate=candidates[i];
     if(await Task.Run(()=>Core.Supports(candidate,ct),ct)){found=i;break;}
     if(revision!=profileRevision)break;
    }
    if(revision!=profileRevision)continue;
    if(found<0)throw new IOException("Не удалось запустить энкодер для "+candidates[0].Codec+". Проверьте драйвер, кодек и журнал.");
    detected=found;resolvedRevision=revision;
    var current=CurrentProfile();ApplyQueueProfile(current);SavePrefs();Save();Render();return current;
   }
  }
  void Preferences(){
   StackPanel panel;var d=Dialog("Настройки",out panel);
   d.Content=null;var leftPanel=panel;leftPanel.Margin=new Thickness(0);
   var heading=(TextBlock)leftPanel.Children[0];leftPanel.Children.RemoveAt(0);heading.Margin=new Thickness(0,0,0,12);
   var rightPanel=new StackPanel();
   var layout=new Grid{Margin=new Thickness(22,18,22,18)};
   layout.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
   layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
   layout.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
   layout.Children.Add(heading);
   var columns=new Grid();
   columns.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
   columns.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(26)});
   columns.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
   columns.Children.Add(leftPanel);Grid.SetColumn(rightPanel,2);columns.Children.Add(rightPanel);
   var body=new ScrollViewer{Content=columns,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
   Grid.SetRow(body,1);layout.Children.Add(body);
   int c=codec,theme=ThemeMode;
   string accent=Accent;
   var appearanceTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(220)};
   bool appearanceDirty=false;
   Action persistAppearance=()=>{
    appearanceTimer.Stop();if(!appearanceDirty)return;
    try{SetAppearance(theme,accent);appearanceDirty=false;}catch(Exception ex){Core.Log(ex.ToString());}
   };
   appearanceTimer.Tick+=(s,e)=>persistAppearance();
   Action applyAppearance=()=>{PreviewAppearance(theme,accent);appearanceDirty=true;appearanceTimer.Stop();appearanceTimer.Start();};
   var checkRelease=d.Btn("Проверить обновления",()=>{d.Close();CheckRelease(false);},true);checkRelease.Padding=new Thickness(12,7,12,7);checkRelease.Margin=new Thickness(0,0,0,4);panel.Children.Add(checkRelease);
   Func<string,bool,CheckBox> check=(s,x)=>{var b=new CheckBox{Content=s,IsChecked=x,Margin=new Thickness(0,6,0,3)};b.SetResourceReference(CheckBox.ForegroundProperty,"fg");panel.Children.Add(b);return b;};
   var updates=check("Проверять обновления при запуске",auto);updates.Margin=new Thickness(0,6,0,4);
   Action<string> section=title=>{
    var head=new TextBlock{Text=title,FontSize=17,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,11,0,5)};
    head.SetResourceReference(TextBlock.ForegroundProperty,"fg");panel.Children.Add(head);
   };
   section("Внешний вид");
   Action<string,string[],int,Action<int>> select=(label,items,index,set)=>{
    var b=d.Btn("",()=>{});Func<int,string> labelText=n=>label+"     "+(label=="Кодек"?items[n].Split(new[]{" - "},StringSplitOptions.None)[0]:items[n]);DropLabel(b,labelText(index));if(label=="Кодек")b.ToolTip="Совместимость зависит от версии редактора, платформы и профиля кодека.";b.Margin=new Thickness(0,3,0,3);b.Padding=new Thickness(10,7,10,7);
    var menu=Menu();menu.PlacementTarget=b;menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
    for(int i=0;i<items.Length;i++){int n=i;Item(menu,items[n],()=>{set(n);DropLabel(b,labelText(n));});}
    BindDropDown(b,()=>menu);panel.Children.Add(b);
   };
   select("Тема",new[]{"Как в Windows","Тёмная","Светлая"},theme,x=>{theme=x;applyAppearance();});
   var colorRow=new DockPanel{Margin=new Thickness(0,3,0,6)};
   var defaultColor=d.Btn("Как в Windows",()=>{});defaultColor.Margin=new Thickness(0);defaultColor.Padding=new Thickness(10,7,10,7);DockPanel.SetDock(defaultColor,Dock.Right);colorRow.Children.Add(defaultColor);
   var colorButton=d.Btn("",()=>{});colorButton.Padding=new Thickness(10,7,10,7);
   var palette=new Border{CornerRadius=new CornerRadius(14),Padding=new Thickness(18,10,18,14),Margin=new Thickness(0,0,0,10),Visibility=Visibility.Collapsed};
   palette.SetResourceReference(Border.BackgroundProperty,"surface");
   var chooser=new StackPanel();palette.Child=chooser;
   var wheel=new AccentWheel();chooser.Children.Add(wheel);
   bool syncing=false;
   var sat=new Slider{Minimum=0,Maximum=100,Margin=new Thickness(0,1,0,8)};
   var brightnessSlider=new Slider{Minimum=0,Maximum=100,Margin=new Thickness(0,1,0,10)};
   Follow(sat);Follow(brightnessSlider);
   chooser.Children.Add(new TextBlock{Text="Насыщенность",FontSize=12});chooser.Children.Add(sat);
   chooser.Children.Add(new TextBlock{Text="Яркость",FontSize=12});chooser.Children.Add(brightnessSlider);
   var swatches=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Center};chooser.Children.Add(swatches);
   Action showColor=()=>{
    var swatch=new Border{Width=19,Height=19,CornerRadius=new CornerRadius(5),Background=new SolidColorBrush(AccentColor(accent)),Margin=new Thickness(0,0,9,0)};
    var content=new StackPanel{Orientation=Orientation.Horizontal};content.Children.Add(swatch);
    content.Children.Add(new TextBlock{Text="Акцентный цвет",VerticalAlignment=VerticalAlignment.Center});
    content.Children.Add(new TextBlock{Text=accent=="Windows"?"":"   "+accent,VerticalAlignment=VerticalAlignment.Center,Opacity=.65});
    content.Children.Add(new TextBlock{Text="  \uE70D",FontFamily=new FontFamily("Segoe MDL2 Assets"),VerticalAlignment=VerticalAlignment.Center});colorButton.Content=content;
   };
   Action sync=()=>{syncing=true;try{sat.Value=wheel.Saturation*100;brightnessSlider.Value=wheel.Value*100;}finally{syncing=false;}};
   Action selected=()=>{var col=wheel.SelectedColor;accent=String.Format("#{0:X2}{1:X2}{2:X2}",col.R,col.G,col.B);sync();showColor();applyAppearance();};
   wheel.SetColor(AccentColor(accent));sync();
   wheel.Changed+=selected;
   sat.ValueChanged+=(s,e)=>{if(!syncing)wheel.Adjust(sat.Value/100,brightnessSlider.Value/100);};
   brightnessSlider.ValueChanged+=(s,e)=>{if(!syncing)wheel.Adjust(sat.Value/100,brightnessSlider.Value/100);};
   foreach(var hex in new[]{"#5E90F3","#5BE3F2","#8CED74","#C96A48","#F04455","#C44072","#982DDA"}){
    string choice=hex;var swatch=d.Btn("",()=>{wheel.SetColor(AccentColor(choice));selected();});
    swatch.Width=34;swatch.Height=34;swatch.Padding=new Thickness(0);swatch.Margin=new Thickness(3);
    swatch.Background=new SolidColorBrush(AccentColor(choice));swatch.ToolTip=choice;swatches.Children.Add(swatch);
   }
   colorButton.Click+=(s,e)=>{palette.Visibility=palette.IsVisible?Visibility.Collapsed:Visibility.Visible;};
   defaultColor.Click+=(s,e)=>{accent="Windows";wheel.SetColor(AccentColor(accent));sync();showColor();applyAppearance();};
   showColor();colorRow.Children.Add(colorButton);panel.Children.Add(colorRow);panel.Children.Add(palette);
   section("Кодировка");
   select("Кодек",new[]{"HEVC - поддерживается Adobe","AV1 - не поддерживается Adobe (только DaVinci Resolve)"},c,x=>c=x);
   int engineChoice=mode,profileIndex=engineChoice==0?detected:engineChoice-1;
   var ps=(int[])presets.Clone();var qs=(int[])levels.Clone();ps[0]=preset;qs[0]=cq;
   Action refreshProfile=null;
   select("Энкодер",new[]{"Автоматически",names[0],names[1],names[2]},engineChoice,x=>{engineChoice=x;profileIndex=x==0?detected:x-1;refreshProfile();});
   var profileButton=d.Btn("",()=>{});profileButton.Padding=new Thickness(10,7,10,7);profileButton.Margin=new Thickness(0,2,0,2);panel.Children.Add(profileButton);
   BindDropDown(profileButton,()=>{
    var menu=Menu();menu.PlacementTarget=profileButton;menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
    for(int i=0;i<options[profileIndex].Length;i++){int n=i;Item(menu,options[profileIndex][i],()=>{ps[profileIndex]=n;refreshProfile();});}return menu;
   });
   Func<string,int,int,int,Slider> slide=(label,low,high,val)=>{
    var text=new TextBlock{Text=label+val,Margin=new Thickness(0,7,0,2)};panel.Children.Add(text);
    var slider=new Slider{Minimum=low,Maximum=high,Value=val,TickFrequency=1,IsSnapToTickEnabled=true,Height=23};
    Follow(slider);slider.ValueChanged+=(s,e)=>text.Text=label+slider.Value;panel.Children.Add(slider);return slider;
   };
   var qualityLabel=new TextBlock{Margin=new Thickness(0,6,0,2)};panel.Children.Add(qualityLabel);
   var quality=new Slider{Minimum=1,Maximum=35,TickFrequency=1,IsSnapToTickEnabled=true,Height=23};Follow(quality);panel.Children.Add(quality);
   Action showQuality=()=>qualityLabel.Text="Качество "+new[]{"CQ","QP","ICQ"}[profileIndex]+"     "+qs[profileIndex];
   quality.ValueChanged+=(sender,args)=>{qs[profileIndex]=(int)quality.Value;showQuality();};var saving=slide("Минимальная экономия, %     ",1,95,min);
   var fast=check("Быстрый NVENC  •  один проход",Core.Fast);
   refreshProfile=()=>{DropLabel(profileButton,names[profileIndex]+"   •   "+options[profileIndex][ps[profileIndex]]);quality.Value=qs[profileIndex];showQuality();fast.Visibility=profileIndex==0?Visibility.Visible:Visibility.Collapsed;};
   refreshProfile();
   var profileHint=new TextBlock{Text="Сохранённые настройки автоматически применяются ко всей необработанной очереди.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,0)};
   profileHint.SetResourceReference(TextBlock.ForegroundProperty,"muted");panel.Children.Add(profileHint);
   panel=rightPanel;section("Производительность");((TextBlock)rightPanel.Children[0]).Margin=new Thickness(0,0,0,5);
   int performanceChoice=(int)performance;
   string[] descriptions={
    "Максимальная скорость. Переключение без перезапуска клипа, качество не меняется.",
    "До 2× скорости видео, низкий приоритет. Переключение без перезапуска клипа.",
    "До 0,5× скорости видео, минимальный приоритет, ограничение чтения при проверке и пауза миниатюр. Качество не меняется.",
    "Сжатие только после 2 минут без ввода. При игре или активности текущий клип приостанавливается и позже начинается заново."
   };
   var performanceHint=new TextBlock{Text=descriptions[performanceChoice],TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,4)};
   performanceHint.SetResourceReference(TextBlock.ForegroundProperty,"muted");
   select("Режим",PerformancePolicy.Names,performanceChoice,x=>{performanceChoice=x;performanceHint.Text=descriptions[x];});
   panel.Children.Add(performanceHint);
   var gameAuto=check("Автоматически включать игровой режим",automaticGaming);
   panel.Children.Remove(gameAuto);
   var gameRow=new DockPanel{LastChildFill=true,Margin=new Thickness(0,8,0,8)};
   gameAuto.Margin=new Thickness(0);gameAuto.VerticalAlignment=VerticalAlignment.Center;
   gameAuto.Content=new TextBlock{Text="Автоматически включать игровой режим",TextWrapping=TextWrapping.Wrap};
   var gameHint=new TextBlock{Text="При обнаружении игры программа переключается на игровой режим и возвращает прежний режим после её завершения. Полноэкранные игры и игры Steam/Epic на переднем плане распознаются автоматически. Для надёжного обнаружения оконных игр добавьте их EXE. Режим простоя учитывает игры независимо от галочки.",TextWrapping=TextWrapping.Wrap,MaxWidth=320};
   var helpTip=new ToolTip{Content=gameHint,Padding=new Thickness(12)};
   helpTip.SetResourceReference(System.Windows.Controls.ToolTip.BackgroundProperty,"card");helpTip.SetResourceReference(System.Windows.Controls.ToolTip.ForegroundProperty,"fg");helpTip.SetResourceReference(System.Windows.Controls.ToolTip.BorderBrushProperty,"line");
   var helpMark=new TextBlock{Text="?",FontWeight=FontWeights.SemiBold,FontSize=12,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
   helpMark.SetResourceReference(TextBlock.ForegroundProperty,"muted");
   var help=new Border{Width=22,Height=22,CornerRadius=new CornerRadius(11),BorderThickness=new Thickness(1),Margin=new Thickness(8,0,0,0),VerticalAlignment=VerticalAlignment.Center,Background=Brushes.Transparent,Child=helpMark,ToolTip=helpTip};
   help.SetResourceReference(Border.BorderBrushProperty,"muted");ToolTipService.SetInitialShowDelay(help,250);ToolTipService.SetShowDuration(help,30000);
   System.Windows.Automation.AutomationProperties.SetName(help,"Описание автоматического игрового режима");
   DockPanel.SetDock(help,Dock.Right);gameRow.Children.Add(help);gameRow.Children.Add(gameAuto);panel.Children.Add(gameRow);
   var gameList=new TextBox{Text=String.Join("; ",games),AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MinHeight=46,MaxHeight=100,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(8),Margin=new Thickness(0,3,0,6),ToolTip="Имена процессов через точку с запятой (например FortniteClient-Win64-Shipping.exe)"};
   gameList.SetResourceReference(TextBox.ForegroundProperty,"fg");gameList.SetResourceReference(TextBox.BackgroundProperty,"button");gameList.SetResourceReference(TextBox.BorderBrushProperty,"line");
   panel.Children.Add(new TextBlock{Text="Дополнительные игры (.exe)",Margin=new Thickness(0,4,0,2)});
   panel.Children.Add(gameList);
   panel.Children.Add(d.Btn("Добавить EXE игры…",()=>{
    var picker=new Microsoft.Win32.OpenFileDialog{Filter="Исполняемые файлы (*.exe)|*.exe",Multiselect=true};
    if(picker.ShowDialog(this)==true)gameList.Text=String.Join("; ",PerformancePolicy.GameNames(gameList.Text+";"+String.Join(";",picker.FileNames)));
   }));
   section("Предварительный анализ");
   var forecastCheck=check("Пропускать по прогнозу экономии",forecastEnabled);
   forecastCheck.ToolTip="Пробное сжатие коротких фрагментов с текущим профилем. Исходник не меняется. Короткие клипы обрабатываются без прогноза.";
   var forecastLimit=slide("Минимальная экономия по прогнозу, %     ",1,95,forecastMinimum);
   forecastLimit.IsEnabled=forecastCheck.IsChecked==true;
   forecastCheck.Checked+=(s,e)=>forecastLimit.IsEnabled=true;forecastCheck.Unchecked+=(s,e)=>forecastLimit.IsEnabled=false;
   var forecastHint=new TextBlock{Text="Пропуск только при низкой экономии даже с запасом на погрешность. Фактический порог проверяется после полного сжатия.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,0)};
   forecastHint.SetResourceReference(TextBlock.ForegroundProperty,"muted");panel.Children.Add(forecastHint);
   panel=leftPanel;
   var cacheRow=new DockPanel{Margin=new Thickness(0,8,0,0)};
   var clearCache=d.Btn("Очистить кэш миниатюр",()=>{});clearCache.Margin=new Thickness(0);clearCache.Padding=new Thickness(10,7,10,7);DockPanel.SetDock(clearCache,Dock.Right);cacheRow.Children.Add(clearCache);
   var cacheSize=new TextBlock{Text="Кэш миниатюр: …",VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,8,0)};cacheRow.Children.Add(cacheSize);panel.Children.Add(cacheRow);
   bool settingsClosed=false,readingSize=false;
   Action updateCacheSize=async()=>{
    if(settingsClosed||readingSize||cacheClearing)return;readingSize=true;
    try{long bytes=await Task.Run(()=>ThumbnailCache.Size());if(!settingsClosed)cacheSize.Text="Кэш миниатюр: "+(bytes==0?"0 Б":bytes<1048576?(bytes/1024d).ToString("0.#")+" КБ":Row.Size(bytes));}
    catch(Exception){if(!settingsClosed)cacheSize.Text="Кэш миниатюр: недоступен";}
    finally{readingSize=false;}
   };
   var cacheSizeTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
   cacheSizeTimer.Tick+=(s,e)=>updateCacheSize();cacheSizeTimer.Start();updateCacheSize();
   clearCache.Click+=async(s,e)=>{
    if(cacheClearing)return;
    clearCache.IsEnabled=false;cacheSize.Text="Очистка…";
    try{await ClearThumbnailCache();if(!settingsClosed){cacheSize.Text="Кэш миниатюр: 0 Б";clearCache.ToolTip="Миниатюры будут созданы заново после закрытия настроек.";}}
    catch(Exception ex){if(!settingsClosed)cacheSize.Text="Не удалось очистить кэш";Core.Log("Очистка кэша: "+ex.Message);}
    finally{if(settingsClosed){cachePaused=false;Previews();}else{clearCache.IsEnabled=true;updateCacheSize();}}
   };
   var footer=new DockPanel{Margin=new Thickness(0,12,0,0),LastChildFill=false};Grid.SetRow(footer,2);layout.Children.Add(footer);
   var journal=d.Btn("Журнал",()=>Process.Start("explorer.exe",Core.Quote(Core.Data)));journal.Margin=new Thickness(0);
   DockPanel.SetDock(journal,Dock.Right);footer.Children.Add(journal);
   var line=new StackPanel{Orientation=Orientation.Horizontal};DockPanel.SetDock(line,Dock.Left);footer.Children.Add(line);
   line.Children.Add(d.Btn("Сохранить",()=>{
    try{
     persistAppearance();
     bool changed=mode!=engineChoice||codec!=c||preset!=ps[0]||cq!=qs[0]||!presets.SequenceEqual(ps)||!levels.SequenceEqual(qs)||Core.Fast!=(fast.IsChecked==true);
     mode=engineChoice;presets=ps;levels=qs;codec=c;preset=ps[0];cq=qs[0];min=(int)saving.Value;auto=updates.IsChecked==true;Core.Fast=fast.IsChecked==true;
     if(mode!=0)detected=mode-1;
     if(changed)profileRevision++;
     forecastEnabled=forecastCheck.IsChecked==true;forecastMinimum=(int)forecastLimit.Value;
     performance=(WorkMode)performanceChoice;automaticGaming=gameAuto.IsChecked==true;games=PerformancePolicy.GameNames(gameList.Text);activityVersion++;
     if(!automaticGaming&&performance!=WorkMode.IdleOnly){activity=new ActivitySample();lastGame=DateTime.MinValue;}else if(performance==WorkMode.IdleOnly)activity.Idle=0;
     ApplyQueueProfile(CurrentProfile());SavePrefs();
     ApplyPerformance();RefreshPerformance();
     Save();Render();d.Close();
    }catch(Exception ex){MessageBox.Show(this,ex.Message);}
   },true));line.Children.Add(d.Btn("Отмена",d.Close));
   var overlay=new Grid{Background=Paint("#73050914")};
   var card=new Border{CornerRadius=new CornerRadius(19),MaxWidth=1020,Margin=new Thickness(22),HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Center,Child=layout};
   card.SetResourceReference(Border.BackgroundProperty,"card");
   overlay.Children.Add(card);var shell=(Grid)root.Parent;shell.Children.Add(overlay);System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(overlay,true);
   root.Effect=new System.Windows.Media.Effects.BlurEffect{Radius=6};root.IsEnabled=false;
   System.Windows.Input.KeyEventHandler escape=null;
   escape=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape)d.Close();};
   PreviewKeyDown+=escape;
   d.Closed+=(s,e)=>{settingsClosed=true;cacheSizeTimer.Stop();if(!cacheClearing){cachePaused=false;Previews();}persistAppearance();PreviewKeyDown-=escape;root.Effect=null;root.IsEnabled=true;shell.Children.Remove(overlay);};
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
     web.Headers["User-Agent"]="ComprClip/0.7.6";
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
     web.Headers["User-Agent"]="ComprClip/0.7.6";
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
