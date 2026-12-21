using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading;
using System.Threading.Tasks;
using System.ComponentModel;
using Microsoft.VisualBasic.FileIO;
namespace GameClips {
 public partial class MainForm:Ui {
  [STAThread] public static void Main(){
   try{
    try{WindowsIdentity.Initialize();}catch(Exception e){Core.Log("AppUserModelID: "+e.Message);}
    using(var guard=new Mutex(false,@"Local\ComprClip")){
     bool acquired;
     try{acquired=guard.WaitOne(0);}catch(AbandonedMutexException){acquired=true;}
     if(!acquired){MessageBox.Show("ComprClip уже открыт или обновляется.");return;}
     try{new Application{ShutdownMode=ShutdownMode.OnMainWindowClose}.Run(new MainForm());}finally{guard.ReleaseMutex();}
    }
   }catch(Exception e){Core.Log(e.ToString());MessageBox.Show(e.ToString(),"ComprClip");}
  }
  Grid root;
  T Get<T>(string name) where T:class{return root.FindName(name) as T;}
  QueueData q=Core.Load();
  DataGrid grid;
  TextBlock feedback;
  SmoothProgress progress;
  DispatcherTimer estimateTimer;
  Stopwatch activeClock;
  WorkMode performance=WorkMode.Maximum,effectivePerformance=WorkMode.Maximum,attemptMode;
  bool automaticGaming,performanceWaiting,checkingActivity;
  string[] games=new string[0];
  ActivitySample activity=new ActivitySample();
  DateTime lastGame=DateTime.MinValue;
  int activityVersion;
  DispatcherTimer performanceTimer;
  CancellationTokenSource performanceAttempt;
  LivePerformance livePerformance;
  void ApplyPerformance(){
   bool game=activity.Game||(DateTime.UtcNow-lastGame).TotalSeconds<15;
   effectivePerformance=PerformancePolicy.Effective(performance,automaticGaming,game);
   bool waiting=PerformancePolicy.Waiting(effectivePerformance,game,activity.Idle);
   performanceWaiting=waiting;
   if(livePerformance!=null)livePerformance.SetMode(effectivePerformance);
   if(performanceAttempt!=null&&!performanceAttempt.IsCancellationRequested&&PerformancePolicy.NeedsRestart(attemptMode,effectivePerformance,waiting)){
    Core.Log("Ожидание простоя; повтор текущего задания");
    performanceAttempt.Cancel();
   }
   if((waiting||effectivePerformance==WorkMode.Gaming)&&preview!=null)preview.Cancel();
   var status=Get<TextBlock>("PerformanceStatus");
   if(status!=null){
    string label=effectivePerformance==WorkMode.Maximum?"Максимум":effectivePerformance==WorkMode.Balanced?"Баланс":effectivePerformance==WorkMode.Gaming?"Игровой":"Простой";
    status.Text="Режим: "+label+(waiting?" (ожидание)":automaticGaming&&effectivePerformance==WorkMode.Gaming&&performance!=WorkMode.Gaming?" (авто)":"")+(livePerformance!=null&&livePerformance.Switching&&!waiting?" (переключение)":"");
    status.ToolTip=performanceAttempt!=null&&performanceAttempt.IsCancellationRequested?"Режим простоя: незавершённый клип будет повторён.":"Скорость меняется без перезапуска клипа. Параметры качества не изменяются.";
   }
  }
  async void RefreshPerformance(){
   if(closingPreviews||checkingActivity)return;
   if(!automaticGaming&&performance!=WorkMode.IdleOnly){activity=new ActivitySample();lastGame=DateTime.MinValue;ApplyPerformance();return;}
   checkingActivity=true;int version=activityVersion;var namesSnapshot=games;int previousPid=activity.GamePid;long previousStarted=activity.GameStarted;
   try{
    var sample=await Task.Run(()=>GameMonitor.Sample(namesSnapshot,previousPid,previousStarted));
    if(closingPreviews||version!=activityVersion)return;
    activity=sample;if(sample.Game)lastGame=DateTime.UtcNow;
    ApplyPerformance();
   }catch(Exception e){Core.Log("Режим производительности: "+e.Message);}
   finally{checkingActivity=false;}
  }
  async Task WaitForPerformance(string prefix,CancellationToken ct){
   while(performanceWaiting){
    feedback.Text=prefix+"Ожидание простоя Windows (2 минуты без ввода и без игр)";
    await Task.Delay(500,ct);
   }
   ct.ThrowIfCancellationRequested();
  }
  double activeProgress;
  long activeBytes;

  Button add,folder,all,run,free,del,stop,settings,scan,filterButton,folderViewButton;
  bool groupFolders=true;
  readonly string viewPath=Path.Combine(Core.Data,"queue-view.ini");
  string stateFilter;
  readonly HashSet<string> filterFolded=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  bool filterRefresh;
  bool busy,scanning,downloading,available,desc,multiSelect;
  string sort;
  CancellationTokenSource cancel,preview;
  Task<ThumbnailResult> previewTask;
  Job previewJob;
  string previewPath;
  DispatcherTimer previewTimer;
  bool closingPreviews,durationDirty,cacheSweepPending=true,cachePaused,cacheClearing;
  Task<HashSet<string>> cacheSweepTask;
  readonly Dictionary<Job,string> pictureKeys=new Dictionary<Job,string>();
  DateTime lastDurationSort=DateTime.MinValue;
  readonly Dictionary<Job,DateTime> previewRetry=new Dictionary<Job,DateTime>();
  List<Row> tree;
  Dictionary<Job,Row> jobRows=new Dictionary<Job,Row>();
  Dictionary<string,Row> dirRows=new Dictionary<string,Row>(StringComparer.OrdinalIgnoreCase);
  Row selectionAnchor,dragStart;
  HashSet<Row> dragBase;
  Point dragPoint;
  bool dragging,selectionBatch;
  DispatcherTimer dragTimer;

  bool playingPreview;Job watching,replacing,activeJob;
  readonly HashSet<Job> deleteLocks=new HashSet<Job>();
  HashSet<string> folded=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  Dictionary<Job,object> pictures=new Dictionary<Job,object>();
  List<Row> Selected(){return grid.SelectedItems.Cast<Row>().ToList();}
  List<Job> Files(){return Selected().Where(r=>!r.Folder).Select(r=>r.J).ToList();}
  Row DirectoryRow(){var rows=Selected();return rows.Count==1&&rows[0].Folder?rows[0]:null;}
  IEnumerable<Job> Ordered(){return tree.SelectMany(r=>r.Walk(true)).Where(r=>!r.Folder).Select(r=>r.J);}
  static bool Eligible(Job j){return !j.Test&&(j.State=="Ожидает"||j.State=="Ошибка"||j.State=="Пропуск");}
  static bool Batch(Job j){return !j.Test&&(j.State=="Ожидает"||j.State=="Готов"||j.State=="Ошибка");}
  void Error(string s){MessageBox.Show(this,s,"ComprClip",MessageBoxButton.OK,MessageBoxImage.Warning);}
  void Save(){Core.Save(q);}
  public MainForm(){
   Title="ComprClip 0.7.7";ShowInTaskbar=true;Width=Math.Min(1440,SystemParameters.WorkArea.Width);Height=Math.Min(850,SystemParameters.WorkArea.Height);MinWidth=860;MinHeight=520;
   SourceInitialized+=(s,e)=>ApplyMinimumSize();LocationChanged+=(s,e)=>ApplyMinimumSize();
   using(var stream=Resource("Main"))root=(Grid)XamlReader.Load(stream);var shell=new Grid();shell.Children.Add(root);Content=shell;
   Get<Image>("Logo").Source=Icon;
   var w=Get<StackPanel>("WindowButtons").Children;
   w.Add(settings=TitleButton("\uE713","Настройки",Preferences));
   w.Add(TitleButton("\uE921","Свернуть",()=>WindowState=WindowState.Minimized));
   var max=TitleButton("\uE922","Развернуть",Maximize);w.Add(max);
   StateChanged+=(s,e)=>{max.Content=WindowState==WindowState.Maximized?"\uE923":"\uE922";max.ToolTip=WindowState==WindowState.Maximized?"Восстановить":"Развернуть";};
   w.Add(TitleButton("\uE8BB","Закрыть",Close));
   Caption(42,Get<StackPanel>("WindowButtons"));
   grid=Get<DataGrid>("List");feedback=Get<TextBlock>("Status");progress=new SmoothProgress();Get<Border>("ProgressSlot").Child=progress;
   available=Core.Tools();LoadPrefs();ApplyPerformance();
   foreach(var j in q.Jobs){
    if(j.State=="Обработка")j.State="Ожидает";
    if(j.State=="Замена"){j.State="Проверить замену";j.Note="Проверьте "+j.Backup+" и "+j.Target;}
   }
   ApplyQueueProfile(CurrentProfile());
   Forecast.Prune(q.Jobs);
   try{if(File.Exists(viewPath))groupFolders=File.ReadAllText(viewPath).Trim()!="False";}catch(Exception e){Core.Log("Вид очереди: "+e.Message);}
   var t=Get<StackPanel>("Tools").Children;
   t.Add(scan=Btn("↻  Обновить",()=>Scan(q.Roots.ToArray())));
   t.Add(add=Btn("+  Папка",Pick,true));
   var a=Get<WrapPanel>("Actions").Children;
   a.Add(run=Btn("Сжать клип",()=>Work(Files(),false,false)));
   a.Add(folder=Btn("Сжать всю папку",()=>Work(DirectoryRow().Walk(true).Where(x=>!x.Folder).Select(x=>x.J),true,false)));
   a.Add(all=Btn("Сжать всё в очереди",()=>Work(Ordered(),true,false),true));
   a.Add(free=Btn("Освободить место",()=>Work(Files(),true,true)));
   a.Add(del=Btn("Удалить",()=>Delete(Files())));del.SetResourceReference(Button.ForegroundProperty,"danger");
   a.Add(stop=Btn("Стоп",()=>cancel.Cancel()));
   var filterSlot=Get<StackPanel>("FilterSlot");
   filterSlot.Children.Add(folderViewButton=Btn("",ToggleFolderView));
   folderViewButton.Margin=new Thickness(0,0,7,0);folderViewButton.ToolTip="Включено: дерево папок. Выключено: единый список и общая сортировка всех клипов.";
   UpdateFolderViewLabel();
   filterSlot.Children.Add(filterButton=Btn("",()=>{}));DropLabel(filterButton,"Все клипы");
   BindDropDown(filterButton,()=>{
    var menu=Menu();
    Item(menu,"Все клипы",()=>SetFilter(null,"Все клипы"));
    Item(menu,"Заменён",()=>SetFilter("Заменён","Заменён"));
    Item(menu,"Ошибки",()=>SetFilter("Ошибки","Ошибки"));
    Item(menu,"Пропущен",()=>SetFilter("Пропуск","Пропущен"));return menu;
   });
   filterButton.ToolTip="Фильтр отображения. Общая очередь и её обработка не меняются.";
   grid.Tag=false;
   foreach(Button b in a)b.Margin=new Thickness(0,0,7,8);
   Column("Длительность","Duration",105);Column("Время сжатия","Estimate",117);Column("Кодек","Codec",130);Column("До","Before",85);Column("После","After",85);
   Column("Экономия","Saving",90);Column("Состояние","State",115);Column("Детали","Note",140);
   ConfigureColumnResize();LoadColumnLayout();
   grid.Sorting+=(s,e)=>{e.Handled=true;
    if(sort==e.Column.SortMemberPath&&desc){sort=null;desc=false;}
    else{desc=sort==e.Column.SortMemberPath;sort=e.Column.SortMemberPath;}
    Render();
   };
   grid.SelectionChanged+=(s,e)=>{if(!selectionBatch)Buttons();};
   grid.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){FinishDragSelection();if(multiSelect){SetMultiSelect(false);e.Handled=true;}}};
   grid.PreviewMouseLeftButtonDown+=(s,e)=>{
    var source=e.OriginalSource as DependencyObject;
    if(e.ClickCount==2&&Ancestor<System.Windows.Controls.Primitives.DataGridColumnHeader>(source)!=null&&Ancestor<System.Windows.Controls.Primitives.Thumb>(source)==null){
     e.Handled=true;sort=null;desc=false;Render();return;
    }
    var r=Hit(e);if(r==null)return;
    bool ctrl=(Keyboard.Modifiers&ModifierKeys.Control)!=0,shift=(Keyboard.Modifiers&ModifierKeys.Shift)!=0;
    bool fold=Tagged(source,"fold"),choose=Tagged(source,"choose");
    e.Handled=true;
    if(r.Folder&&(fold||e.ClickCount==2)){
     if(e.ClickCount==2&&fold)return;
     var closing=stateFilter==null?folded:filterFolded;if(!closing.Add(r.Dir))closing.Remove(r.Dir);Render();
    }else if(!r.Folder&&choose){
     if(e.ClickCount==2)return;
     if(multiSelect)SelectRow(r,true,false);
    }else if(!r.Folder&&e.ClickCount==2&&!multiSelect&&!ctrl&&!shift){
     if(r.J!=replacing&&!deleteLocks.Contains(r.J))Open(r.J,false);
    }else if(e.ClickCount==1){
     var previous=new HashSet<Row>(Selected().Where(x=>!x.Folder));
     Row anchor=selectionAnchor??grid.SelectedItem as Row;
     SelectRow(r,ctrl,shift);
     if(!r.Folder)BeginDragSelection(shift&&anchor!=null&&!anchor.Folder?anchor:r,e.GetPosition(grid),ctrl||multiSelect?previous:new HashSet<Row>());
    }
   };
   grid.PreviewMouseMove+=(s,e)=>{if(dragStart!=null){if(e.LeftButton!=MouseButtonState.Pressed){FinishDragSelection();return;}DragSelectionAt(e.GetPosition(grid));e.Handled=true;}};
   grid.PreviewMouseLeftButtonUp+=(s,e)=>{if(dragStart!=null){DragSelectionAt(e.GetPosition(grid));FinishDragSelection();e.Handled=true;}};
   grid.LostMouseCapture+=(s,e)=>{if(!grid.IsMouseCaptured)FinishDragSelection();};
   grid.PreviewMouseRightButtonDown+=(s,e)=>{
    FinishDragSelection();
    e.Handled=true;var r=Hit(e);if(r==null)return;
    if(!grid.SelectedItems.Contains(r)){if(!multiSelect||r.Folder)grid.UnselectAll();grid.SelectedItems.Add(r);selectionAnchor=r;}
    var jobs=Files();var m=Menu();
    if(r.Folder){
     if(Selected().Any(x=>!x.Folder))return;
     var dirs=Selected().Select(x=>x.Dir).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
     Item(m,"Показать в проводнике",()=>RevealFolders(dirs));
     Item(m,FolderToggleLabel(),ToggleAllFolders);
     if(!busy&&!downloading&&DirectoryRow()!=null&&stateFilter==null)Item(m,"Убрать из очереди",()=>Remove(r.Jobs,r));
    }
    else{
     if(jobs.Count!=Selected().Count)return;
     Item(m,"Воспроизвести",()=>Open(jobs[0],false),jobs.Count==1&&!downloading&&jobs[0]!=replacing&&!deleteLocks.Contains(jobs[0]));
     Item(m,"Показать в проводнике",()=>Open(jobs[0],true),jobs.Count==1);
     Item(m,multiSelect?"Завершить выбор":"Выбрать",()=>SetMultiSelect(!multiSelect));
     if(!busy&&!downloading){
      Item(m,jobs.Count==1?"Сжать клип":"Сжать клипы",()=>Work(jobs,false,false),jobs.Any(Eligible));
      Item(m,"Сжать без предварительного прогноза",()=>Work(jobs,false,false,true),jobs.Any(Eligible));
     }
     if(!busy&&!downloading)Item(m,"Убрать из очереди",()=>Remove(jobs,null));
     Item(m,jobs.Count==1?"Удалить клип":"Удалить клипы",()=>Delete(jobs),jobs.All(CanDelete));
    }
    m.PlacementTarget=grid;m.IsOpen=true;
   };
   AllowDrop=true;Drop+=(s,e)=>{if(!busy&&!downloading&&e.Data.GetDataPresent(DataFormats.FileDrop))Scan(((string[])e.Data.GetData(DataFormats.FileDrop)).Where(Directory.Exists).ToArray());};
   previewTimer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(120)};
   previewTimer.Tick+=(s,e)=>Previews();
   Loaded+=(s,e)=>{Smooth();Render();previewTimer.Start();Previews();if(auto)CheckRelease(true);};
   estimateTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};estimateTimer.Tick+=(s,e)=>{if(filterRefresh&&dragStart==null){filterRefresh=false;Render();}else RefreshEstimate();};
   performanceTimer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromSeconds(2)};
   performanceTimer.Tick+=(s,e)=>RefreshPerformance();
   Loaded+=(s,e)=>{estimateTimer.Start();performanceTimer.Start();RefreshPerformance();};
   Closed+=(s,e)=>{closingPreviews=true;previewTimer.Stop();estimateTimer.Stop();performanceTimer.Stop();FinishDragSelection();};
   Closing+=(s,e)=>{if(busy){e.Cancel=true;cancel.Cancel();feedback.Text="Остановка… После завершения закройте окно.";return;}closingPreviews=true;previewTimer.Stop();if(preview!=null)preview.Cancel();SaveColumnLayout();try{Save();}catch(Exception ex){Error(ex.Message);}};
   feedback.Text=available?"Выберите клипы или папку. Для нескольких клипов используйте Ctrl или Shift.":"Не найдены FFmpeg и FFprobe. Переустановите программу.";
  }
  Button TitleButton(string glyph,string tooltip,Action action){
   var b=Btn(glyph,action);b.ToolTip=tooltip;b.Width=42;b.Height=36;b.Padding=new Thickness(0);
   b.FontFamily=new FontFamily("Segoe MDL2 Assets");b.FontSize=13;b.FontWeight=FontWeights.Normal;
   b.VerticalAlignment=VerticalAlignment.Center;b.Margin=new Thickness(0,0,6,0);return b;
  }
  static T Ancestor<T>(DependencyObject source) where T:DependencyObject{
   while(source!=null){
    var match=source as T;if(match!=null)return match;
    var element=source as FrameworkContentElement;source=element!=null?element.Parent:source is Visual?VisualTreeHelper.GetParent(source):null;
   }
   return null;
  }
  Row Hit(MouseEventArgs e){var row=Ancestor<DataGridRow>(e.OriginalSource as DependencyObject);return row==null?null:row.Item as Row;}
  static bool Tagged(DependencyObject source,string tag){
   while(source!=null&&!(source is DataGridRow)){
    var el=source as FrameworkElement;if(el!=null&&el.Tag as string==tag)return true;
    source=source is FrameworkContentElement?((FrameworkContentElement)source).Parent:source is Visual?VisualTreeHelper.GetParent(source):null;
   }return false;
  }
  void SetMultiSelect(bool value){
   multiSelect=value;
   if(value)foreach(var row in Selected().Where(x=>x.Folder))grid.SelectedItems.Remove(row);
   grid.Tag=value;
   Buttons();
  }
  void SelectRow(Row row,bool ctrl,bool shift){
   var anchor=selectionAnchor??grid.SelectedItem as Row;
   grid.Focus();
   if(multiSelect&&row.Folder){SetMultiSelect(false);ctrl=false;shift=false;}
   if(multiSelect){foreach(var folderRow in Selected().Where(x=>x.Folder))grid.SelectedItems.Remove(folderRow);}
   if(shift&&anchor!=null&&grid.Items.Contains(anchor)){
    int a=grid.Items.IndexOf(anchor),b=grid.Items.IndexOf(row);if(!ctrl&&!multiSelect)grid.UnselectAll();
    for(int i=Math.Min(a,b);i<=Math.Max(a,b);i++){
     var item=(Row)grid.Items[i];if(item.Folder!=row.Folder)continue;
     if(!grid.SelectedItems.Contains(item))grid.SelectedItems.Add(item);
    }
   }else if(ctrl||multiSelect){
    foreach(var item in Selected().Where(x=>x.Folder!=row.Folder))grid.SelectedItems.Remove(item);
    if(grid.SelectedItems.Contains(row))grid.SelectedItems.Remove(row);else grid.SelectedItems.Add(row);selectionAnchor=row;
   }else{grid.UnselectAll();grid.SelectedItems.Add(row);selectionAnchor=row;}
  }
  void BeginDragSelection(Row start,Point point,HashSet<Row> previous){
   if(!grid.Items.Contains(start))return;
   dragStart=start;dragPoint=point;dragBase=previous;dragging=false;
   if(!Mouse.Capture(grid,CaptureMode.SubTree)){dragStart=null;dragBase=null;return;}
   if(dragTimer==null){dragTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(45)};dragTimer.Tick+=(s,e)=>DragScroll();}
   dragTimer.Start();
  }
  void FinishDragSelection(){
   if(dragStart==null)return;
   dragStart=null;dragBase=null;dragging=false;if(dragTimer!=null)dragTimer.Stop();
   if(grid.IsMouseCaptured)grid.ReleaseMouseCapture();
  }
  void SelectDragRange(Row start,Row end,IEnumerable<Row> previous){
   int a=grid.Items.IndexOf(start),b=grid.Items.IndexOf(end);if(a<0||b<0)return;
   var selected=new HashSet<Row>(previous.Where(r=>!r.Folder&&grid.Items.Contains(r)));
   for(int i=Math.Min(a,b);i<=Math.Max(a,b);i++){var row=(Row)grid.Items[i];if(!row.Folder)selected.Add(row);}
   selectionBatch=true;
   try{
    foreach(var row in Selected())if(!selected.Contains(row))grid.SelectedItems.Remove(row);
    foreach(var row in selected)if(!grid.SelectedItems.Contains(row))grid.SelectedItems.Add(row);
   }finally{selectionBatch=false;Buttons();}
   selectionAnchor=start;
  }
  void DragSelectionAt(Point p){
   if(dragStart==null)return;
   if(!dragging&&Math.Abs(p.X-dragPoint.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(p.Y-dragPoint.Y)<SystemParameters.MinimumVerticalDragDistance)return;
   dragging=true;
   var viewer=Child<ScrollViewer>(grid);if(viewer==null)return;
   // Hit-test a row at its actual Y rather than the captured control. Clamp to
   // the visible content so dragging outside the table continues selecting.
   double top=grid.ColumnHeaderHeight+2,bottom=Math.Max(top,grid.ActualHeight-20);
   double x=Math.Max(4,Math.Min(grid.ActualWidth-24,p.X)),y=Math.Max(top,Math.Min(bottom,p.Y));
   var hit=Ancestor<DataGridRow>(grid.InputHitTest(new Point(x,y)) as DependencyObject);
   if(hit==null){
    // When the last row is followed by whitespace, clamp to a realized row.
    var realized=grid.Items.Cast<Row>().Select(r=>grid.ItemContainerGenerator.ContainerFromItem(r) as DataGridRow).Where(r=>r!=null).ToList();
    hit=realized.Where(r=>{var t=r.TranslatePoint(new Point(0,0),grid).Y;return t<bottom&&t+r.ActualHeight>top;}).OrderBy(r=>Math.Abs(r.TranslatePoint(new Point(0,r.ActualHeight/2),grid).Y-y)).FirstOrDefault();
   }
   if(hit!=null&&hit.Item is Row)SelectDragRange(dragStart,(Row)hit.Item,dragBase);
  }
  void DragScroll(){
   if(dragStart==null)return;
   if(Mouse.LeftButton!=MouseButtonState.Pressed){FinishDragSelection();return;}
   if(!dragging)return;
   var p=Mouse.GetPosition(grid);var viewer=Child<ScrollViewer>(grid);if(viewer==null)return;
   if(p.Y<grid.ColumnHeaderHeight+10)viewer.ScrollToVerticalOffset(Math.Max(0,viewer.VerticalOffset-42));
   else if(p.Y>grid.ActualHeight-26)viewer.ScrollToVerticalOffset(Math.Min(viewer.ScrollableHeight,viewer.VerticalOffset+42));
   else return;
   grid.UpdateLayout();DragSelectionAt(p);
  }
  void RevealFolders(IEnumerable<string> paths){
   try{foreach(var p in paths){if(!Directory.Exists(p))throw new IOException("Папка не найдена: "+p);Process.Start("explorer.exe",Core.Quote(p));}}
   catch(Exception e){Error(e.Message);}
  }
  ContextMenu Menu(){return new ContextMenu{Style=(Style)Resources[typeof(ContextMenu)]};}
  void Item(ContextMenu m,string label,Action act,bool enabled=true){
   var i=new MenuItem{Header=label,Style=(Style)Resources[typeof(MenuItem)],IsEnabled=enabled};i.Click+=(s,e)=>act();m.Items.Add(i);
  }
  void UpdateFolderViewLabel(){
   folderViewButton.Content="Учитывать папки: "+(groupFolders?"Вкл":"Выкл");
   folderViewButton.SetResourceReference(Button.BackgroundProperty,groupFolders?"gold":"button");
   folderViewButton.SetResourceReference(Button.ForegroundProperty,groupFolders?"onAccent":"fg");
   System.Windows.Automation.AutomationProperties.SetName(folderViewButton,(string)folderViewButton.Content);
  }
  void ToggleFolderView(){
   groupFolders=!groupFolders;UpdateFolderViewLabel();
   try{File.WriteAllText(viewPath,groupFolders.ToString());}catch(Exception e){Core.Log("Сохранение вида очереди: "+e.Message);}
   Render();Previews();
  }
  IEnumerable<Row> ExpandableFolders(){
   return tree.SelectMany(r=>r.Walk(true)).Where(r=>r.Folder&&r.Children.Count>0&&(stateFilter==null||r.Jobs.Any(j=>Row.Matches(j,stateFilter))));
  }
  string FolderToggleLabel(){
   var closing=stateFilter==null?folded:filterFolded;
   return ExpandableFolders().Any(r=>closing.Contains(r.Dir))?"Развернуть все папки":"Свернуть все папки";
  }
  void ToggleAllFolders(){
   var closing=stateFilter==null?folded:filterFolded;
   var dirs=ExpandableFolders().Select(r=>r.Dir).ToArray();
   if(dirs.Any(closing.Contains))foreach(var dir in dirs)closing.Remove(dir);
   else foreach(var dir in dirs)closing.Add(dir);
   Render();
  }
  void SetFilter(string value,string label){
   if(stateFilter!=value){stateFilter=value;filterFolded.Clear();}
   DropLabel(filterButton,label);Render();
  }
  void ApplyMinimumSize(){
   var source=PresentationSource.FromVisual(this);if(source==null||source.CompositionTarget==null)return;
   var transform=source.CompositionTarget.TransformFromDevice;
   var work=System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea;
   double w=Math.Min(1336,work.Width)*transform.M11,h=Math.Min(829,work.Height)*transform.M22;
   if(Math.Abs(MinWidth-w)>.1)MinWidth=w;if(Math.Abs(MinHeight-h)>.1)MinHeight=h;
  }
  readonly string columnLayout=Path.Combine(Core.Data,"table-layout-v2.ini");
  void LoadColumnLayout(){
   try{
    if(!File.Exists(columnLayout))return;
    var lines=File.ReadAllLines(columnLayout);
    foreach(var line in lines){
     var parts=line.Split('|');if(parts.Length!=3)continue;
     var col=grid.Columns.FirstOrDefault(c=>c.SortMemberPath==parts[0]);double width;
     if(col!=null&&Double.TryParse(parts[2],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out width)&&width>=col.MinWidth&&width<=5000)col.Width=new DataGridLength(width);
    }
    foreach(var line in lines.OrderBy(l=>{int i;var parts=l.Split('|');return parts.Length==3&&Int32.TryParse(parts[1],out i)?i:Int32.MaxValue;})){
     var parts=line.Split('|');int index;
     if(parts.Length==3&&Int32.TryParse(parts[1],out index)&&index>=0&&index<grid.Columns.Count){var col=grid.Columns.FirstOrDefault(c=>c.SortMemberPath==parts[0]);if(col!=null)col.DisplayIndex=index;}
    }
   }catch(Exception e){Core.Log(e.Message);}
  }
  void SaveColumnLayout(){
   try{File.WriteAllLines(columnLayout,grid.Columns.OrderBy(c=>c.DisplayIndex).Select(c=>c.SortMemberPath+"|"+c.DisplayIndex+"|"+c.ActualWidth.ToString(System.Globalization.CultureInfo.InvariantCulture)));}catch(Exception e){Core.Log(e.Message);}
  }
  void ConfigureColumnResize(){
   DataGridColumn target=null;DataGridColumn[] ordered=null;double[] widths=null;double start=0,offset=0,scale=1;
   grid.AddHandler(Thumb.DragStartedEvent,new DragStartedEventHandler((s,e)=>{
    var thumb=e.OriginalSource as Thumb;if(thumb==null||thumb.Name!="LeftResizeHandle")return;
    var header=Ancestor<DataGridColumnHeader>(thumb);if(header==null||header.Column==null)return;
    target=header.Column;ordered=grid.Columns.OrderBy(c=>c.DisplayIndex).ToArray();widths=ordered.Select(c=>c.ActualWidth).ToArray();
    for(int i=0;i<ordered.Length;i++)ordered[i].Width=new DataGridLength(widths[i]);
    var viewer=Child<ScrollViewer>(grid);offset=viewer==null?0:viewer.HorizontalOffset;
    var source=PresentationSource.FromVisual(grid);scale=source==null?1:source.CompositionTarget.TransformFromDevice.M11;
    start=System.Windows.Forms.Cursor.Position.X;e.Handled=true;
   }),true);
   grid.AddHandler(Thumb.DragDeltaEvent,new DragDeltaEventHandler((s,e)=>{
    var thumb=e.OriginalSource as Thumb;if(target==null||thumb==null||thumb.Name!="LeftResizeHandle")return;
    int index=Array.IndexOf(ordered,target);if(index<0)return;
    double change=Math.Max(target.MinWidth-widths[index],Math.Min(4000-widths[index],(start-System.Windows.Forms.Cursor.Position.X)*scale));
    var desired=(double[])widths.Clone();desired[index]+=change;
    double remaining=change;
    // Keep the right boundary stable by borrowing space from preceding columns.
    // Once a neighbor reaches its minimum, continue with the next one.
    if(change>0){for(int i=index-1;i>=0&&remaining>0;i--){double take=Math.Min(remaining,Math.Max(0,desired[i]-ordered[i].MinWidth));desired[i]-=take;remaining-=take;}}
    else if(index>0){desired[index-1]-=change;remaining=0;}
    for(int i=0;i<ordered.Length;i++)ordered[i].Width=new DataGridLength(desired[i]);
    var viewer=Child<ScrollViewer>(grid);if(viewer!=null){grid.UpdateLayout();viewer.ScrollToHorizontalOffset(Math.Max(0,offset+remaining));}
    e.Handled=true;
   }),true);
   grid.AddHandler(Thumb.DragCompletedEvent,new DragCompletedEventHandler((s,e)=>{if(target!=null){target=null;ordered=null;widths=null;e.Handled=true;}}),true);
  }
  void Column(string label,string name,int width){
   var st=new Style(typeof(TextBlock));st.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));
   st.Setters.Add(new Setter(ToolTipProperty,new Binding(name)));
   grid.Columns.Add(new DataGridTextColumn{Header=label,Binding=new Binding(name),SortMemberPath=name,Width=width,MinWidth=65,ElementStyle=st});
  }
  void Smooth(){
   var viewer=Child<ScrollViewer>(grid);if(viewer==null)return;
   double goal=0,position=0;TimeSpan last=TimeSpan.Zero;bool moving=false;
   EventHandler frame=null;
   Action stopScroll=()=>{if(moving)CompositionTarget.Rendering-=frame;moving=false;last=TimeSpan.Zero;};
   frame=(s,e)=>{
    var now=((RenderingEventArgs)e).RenderingTime;if(now==last)return;
    double dt=last==TimeSpan.Zero?1.0/60:Math.Min(.07,(now-last).TotalSeconds);last=now;
    goal=Math.Max(0,Math.Min(goal,viewer.ScrollableHeight));
    if(Math.Abs(goal-position)<.6){viewer.ScrollToVerticalOffset(goal);stopScroll();return;}
    position+=(goal-position)*(1-Math.Exp(-dt/.065));
    viewer.ScrollToVerticalOffset(position);
   };
   grid.PreviewMouseDown+=(s,e)=>stopScroll();grid.PreviewKeyDown+=(s,e)=>stopScroll();
   grid.PreviewMouseWheel+=(s,e)=>{
    if(!moving){position=goal=viewer.VerticalOffset;moving=true;CompositionTarget.Rendering+=frame;}
    goal=Math.Max(0,Math.Min(viewer.ScrollableHeight,goal-e.Delta*1.35));e.Handled=true;
   };
   grid.Unloaded+=(s,e)=>stopScroll();
  }
  void Render(){
   FinishDragSelection();
   var chosen=new HashSet<Job>(Files());var dirs=new HashSet<string>(Selected().Where(x=>x.Folder).Select(x=>x.Dir),StringComparer.OrdinalIgnoreCase);var anchor=selectionAnchor;
   var estimates=CurrentEstimate();tree=groupFolders?Row.Build(q,stateFilter==null?folded:filterFolded,sort??"Name",desc,estimates.TimeByJob):Row.BuildFlat(q,sort??"Name",desc,estimates.TimeByJob);var rows=tree.SelectMany(x=>x.Visible(stateFilter,filterFolded)).ToList();
   jobRows.Clear();dirRows.Clear();selectionAnchor=null;
   foreach(var r in tree.SelectMany(x=>x.Walk(true))){
    if(r.Folder)dirRows[r.Dir]=r;
    else{jobRows[r.J]=r;if(pictures.ContainsKey(r.J))r.Thumb=pictures[r.J];}
   }
   grid.ItemsSource=rows;
   var nameColumn=grid.Columns.FirstOrDefault(c=>c.SortMemberPath=="Name");if(nameColumn!=null)nameColumn.Header=groupFolders?"Папка / клип":"Клип";
   foreach(var column in grid.Columns)column.SortDirection=column.SortMemberPath==sort?(ListSortDirection?)(desc?ListSortDirection.Descending:ListSortDirection.Ascending):null;
   foreach(var r in rows)if(r.Folder?dirs.Contains(r.Dir):chosen.Contains(r.J))grid.SelectedItems.Add(r);
   if(anchor!=null)selectionAnchor=rows.FirstOrDefault(r=>r.Folder==anchor.Folder&&(r.Folder?r.Dir==anchor.Dir:r.J==anchor.J));
   Get<StackPanel>("Empty").Visibility=rows.Count==0?Visibility.Visible:Visibility.Collapsed;
   Get<TextBlock>("EmptyTitle").Text=stateFilter==null?"Добавьте папку с клипами":"Нет клипов с таким состоянием";
   Get<TextBlock>("EmptyHint").Text=stateFilter==null?"Перетащите её сюда или нажмите «+ Папка»":"Выберите другой фильтр или «Все клипы»";
   Stats();Buttons();RefreshEstimate();
  }
  void Stats(){
   Get<TextBlock>("Summary").Text=string.Format("{0} клипов    •    Ожидают   {1}    •    К освобождению   {2}    •    Освобождено   {3}    •    Ошибки   {4}",q.Jobs.Count,q.Jobs.Count(j=>j.State=="Ожидает"),Savings("Готов"),Savings("Заменён"),q.Jobs.Count(j=>j.State=="Ошибка"||j.State=="Проверить замену"));
  }
  QueueEstimate CurrentEstimate(){return QueueEstimate.Calculate(q,Core.Fast,activeJob,activeProgress,activeClock==null?0:activeClock.Elapsed.TotalSeconds,activeBytes,PerformancePolicy.EstimateGroup(effectivePerformance),livePerformance==null?PerformancePolicy.EstimateGroup(effectivePerformance):PerformancePolicy.EstimateGroup(livePerformance.Mode),livePerformance!=null&&livePerformance.Mixed);}
  void RefreshEstimate(){
   var estimate=CurrentEstimate();
   if(tree!=null)foreach(var row in tree.SelectMany(r=>r.Walk(true)))row.SetEstimate(estimate.TimeByJob);
   var eta=Get<TextBlock>("Eta");var projected=Get<TextBlock>("ProjectedSize");
   eta.Text="Время: "+(estimate.Remaining==0?"—":estimate.TimeKnown?"≈ "+EstimateTime(estimate.Seconds):"нет данных");
   projected.Text="Итог: "+(q.Jobs.Count==0?"—":(estimate.OriginalKnown?Row.Size((long)Math.Min(long.MaxValue/2.0,estimate.OriginalBytes)):"—")+" → "+(estimate.SizeKnown?"≈ "+Row.Size((long)Math.Min(long.MaxValue/2.0,estimate.Bytes)):"нет данных"));
  }
  static string EstimateTime(double seconds){
   if(seconds<60)return "< 1 мин";
   long minutes=(long)Math.Ceiling(Math.Min(1e9,Math.Max(0,seconds))/60);
   return minutes>=60?(minutes/60)+" ч "+(minutes%60)+" мин":minutes+" мин";
  }
  string Savings(string state){return Row.Size(q.Jobs.Where(j=>!j.Test&&j.State==state).Sum(j=>Math.Max(0,j.Before-j.After)));}
  static bool SafeDelete(Job j){return !j.Test&&j.State!="Проверить замену"&&j.State!="Замена"&&j.State!="Обработка";}
  bool CanMutate(Job j){
   if(scanning||downloading||j==activeJob||j==replacing||!SafeDelete(j)||!q.Jobs.Contains(j))return false;
   string path=Row.Current(j);
   return activeJob==null||!new[]{activeJob.Source,activeJob.Output,activeJob.Target}.Any(x=>String.Equals(x,path,StringComparison.OrdinalIgnoreCase));
  }
  bool CanDelete(Job j){return CanMutate(j)&&j!=watching&&!deleteLocks.Contains(j);}
  void Buttons(){
   var jobs=Files();bool files=jobs.Count>0&&jobs.Count==grid.SelectedItems.Count, idle=!busy&&!downloading;
   add.IsEnabled=idle;settings.IsEnabled=!downloading;scan.IsEnabled=idle&&q.Roots.Count>0;stop.IsEnabled=busy;
   run.IsEnabled=idle&&files&&available&&jobs.Any(Eligible);del.IsEnabled=files&&jobs.All(CanDelete);
   free.IsEnabled=idle&&files&&jobs.Any(j=>j.State=="Готов"&&!j.Test);
   var f=DirectoryRow();folder.IsEnabled=idle&&available&&f!=null&&f.Jobs.Any(Batch);
   all.IsEnabled=idle&&available&&q.Jobs.Any(Batch);
  }
  void Pick(){
   using(var p=new System.Windows.Forms.FolderBrowserDialog{Description="Папка с клипами и вложенными папками",ShowNewFolderButton=false}){
    if(p.ShowDialog()==System.Windows.Forms.DialogResult.OK)Scan(new[]{p.SelectedPath});
   }
  }
  void Start(){busy=true;if(preview!=null)preview.Cancel();cancel=new CancellationTokenSource();Buttons();progress.Set(0,true);}
  void End(){busy=false;scanning=false;activeJob=null;ApplyQueueProfile(CurrentProfile());progress.Set(0,true);try{Save();}catch(Exception e){Error(e.Message);}Render();Previews();}
  async void Scan(string[] paths){
   if(busy||downloading||paths.Length==0)return;scanning=true;Start();feedback.Text="Поиск клипов…";var ct=cancel.Token;
   try{
    feedback.Text="Проверка энкодера…";
    var profile=await ResolveProfile(ct);
    feedback.Text="Поиск клипов…";
    var known=new HashSet<string>(q.Jobs.Where(j=>!j.Test).Select(Row.Current),StringComparer.OrdinalIgnoreCase);
    var found=await Task.Run(()=>paths.SelectMany(d=>Core.Scan(d,ct)).Where(known.Add).Select(p=>{
     var j=new Job{Source=p,Id=Guid.NewGuid().ToString("N"),State="Ожидает"};Assign(j,profile);try{j.Before=new FileInfo(p).Length;}catch{}return j;
    }).ToList());
    foreach(string p in paths)if(!q.Roots.Contains(p,StringComparer.OrdinalIgnoreCase))q.Roots.Add(p);
    q.Jobs.AddRange(found);ApplyQueueProfile(CurrentProfile());feedback.Text="Добавлено клипов: "+found.Count;
   }catch(OperationCanceledException){feedback.Text="Поиск остановлен";}catch(Exception e){Error(e.Message);}finally{RequestCacheSweep();End();}
  }
  void Remove(List<Job> jobs,Row r){
   foreach(var j in jobs.ToArray()){q.Jobs.Remove(j);Forecast.Forget(j);ForgetPicture(j);}
   RequestCacheSweep();
   if(r!=null)q.Roots.RemoveAll(p=>string.Equals(r.Dir,p,StringComparison.OrdinalIgnoreCase)||Row.Under(p,r.Dir));
   try{Save();}catch(Exception e){Error(e.Message);}Render();Previews();
  }
  void Open(Job j,bool show){
   try{string p=Row.Current(j);if(!File.Exists(p))throw new IOException("Файл не найден");
    if(show)Process.Start("explorer.exe","/select,"+Core.Quote(p));
    else{
     if(replacing==j||deleteLocks.Contains(j)||playingPreview||downloading)return;watching=j;playingPreview=true;if(previewJob==j&&preview!=null)preview.Cancel();Buttons();
     bool trimmed=false;
     try{
      new PreviewWindow(p,()=>CanMutate(j)&&!deleteLocks.Contains(j)&&(previewJob!=j||previewTask==null||previewTask.IsCompleted),(dst,duration,bytes)=>{
       if(preview!=null)preview.Cancel();
       // Any pre-trim compression result is no longer valid for this source.
       // Retain that file on disk and give the new job a unique output name.
       Forecast.Forget(j);j.Id=Guid.NewGuid().ToString("N");j.Source=dst;j.Output=null;j.SourceHash=null;j.OutputHash=null;j.Before=bytes;j.After=0;j.Backup=null;j.Target=null;j.Duration=duration;j.State="Ожидает";j.Note="Клип обрезан";ApplyPendingProfile(j,CurrentProfile(),forecastEnabled,forecastMinimum);ForgetPicture(j);RequestCacheSweep();trimmed=true;
       Save();
      }){Owner=this,ShowInTaskbar=false}.ShowDialog();
     }finally{watching=null;playingPreview=false;Buttons();if(trimmed){Render();Previews();}}
    }
   }catch(Exception e){Error(e.Message);}
  }
  // Prefer the actual viewport, not the order in which the directories were scanned.
  public static IEnumerable<Job> ThumbnailOrder(IList<Row> rows,int first,int count,IEnumerable<Job> all,bool includeBackground){
   var used=new HashSet<Job>();
   first=Math.Max(0,Math.Min(rows.Count,first));int end=Math.Min(rows.Count,first+Math.Max(0,count));
   for(int i=first;i<end;i++){var r=rows[i];if(!r.Folder&&used.Add(r.J))yield return r.J;}
   if(!includeBackground)yield break;
   foreach(var row in rows)if(!row.Folder&&used.Add(row.J))yield return row.J;
   foreach(var j in all)if(used.Add(j))yield return j;
  }
  bool MayPreview(Job j){
   DateTime retry;
   return j!=activeJob&&j!=replacing&&j!=watching&&!deleteLocks.Contains(j)&&!pictures.ContainsKey(j)&&(!previewRetry.TryGetValue(j,out retry)||retry<=DateTime.UtcNow);
  }
  async Task ReleaseThumbnail(Job j){
   if(previewTask==null||preview==null)return;
   if(previewJob!=j&&!String.Equals(previewPath,Row.Current(j),StringComparison.OrdinalIgnoreCase))return;
   var task=previewTask;preview.Cancel();try{await task;}catch{}
  }
  void ForgetPicture(Job j){
   pictures.Remove(j);pictureKeys.Remove(j);previewRetry.Remove(j);
   Row row;if(jobRows.TryGetValue(j,out row)){row.Thumb=null;row.RefreshPreview();}
  }
  void RequestCacheSweep(){
   cacheSweepPending=true;if(preview!=null)preview.Cancel();
  }
  async Task SweepCache(){
   cacheSweepPending=false;
   var paths=q.Jobs.Select(Row.Current).ToArray();
   try{
    cacheSweepTask=Task.Run(()=>ThumbnailCache.Prune(paths));
    var keep=await cacheSweepTask;
    foreach(var item in pictureKeys.ToArray())if(!keep.Contains(item.Value))ForgetPicture(item.Key);
   }catch(Exception e){Core.Log("Очистка кэша: "+e.Message);}
   finally{cacheSweepTask=null;}
  }
  async Task ClearThumbnailCache(){
   if(cacheClearing)return;
   cacheClearing=true;cachePaused=true;
   try{
    if(preview!=null)preview.Cancel();
    if(previewTask!=null)try{await previewTask;}catch{}
    if(cacheSweepTask!=null)try{await cacheSweepTask;}catch{}
    await Task.Run(()=>ThumbnailCache.Clear());
    foreach(var j in pictures.Keys.ToArray())ForgetPicture(j);
    previewRetry.Clear();
   }finally{cacheClearing=false;}
  }
  async void Previews(){
   if(closingPreviews||performanceWaiting||effectivePerformance==WorkMode.Gaming||scanning||downloading||previewTask!=null||cacheSweepTask!=null||cachePaused||cacheClearing||tree==null)return;
   if(cacheSweepPending){await SweepCache();return;}
   if(!available)return;
   // Re-evaluate the viewport for every image, including while encoding.
   var viewer=Child<ScrollViewer>(grid);int first=0,count=20;
   if(viewer!=null){first=(int)Math.Max(0,Math.Floor(viewer.VerticalOffset/Math.Max(1,grid.RowHeight)));count=Math.Max(3,(int)Math.Ceiling(viewer.ViewportHeight/Math.Max(1,grid.RowHeight))+3);}
   var rows=grid.Items.Cast<Row>().ToList();
   var j=ThumbnailOrder(rows,first,count,q.Jobs,!busy).FirstOrDefault(MayPreview);
   if(j==null){
    if(durationDirty&&sort=="Duration"&&dragStart==null){durationDirty=false;lastDurationSort=DateTime.UtcNow;Render();}
    return;
   }
   string file=Row.Current(j);double seconds=j.Duration;
   var cts=new CancellationTokenSource();preview=cts;previewJob=j;previewPath=file;
   var ct=cts.Token;
   try{
    previewTask=Task.Run(()=>ThumbnailCache.Load(file,seconds,ct),ct);
    ThumbnailResult result=await previewTask;
    if(ct.IsCancellationRequested||closingPreviews||!q.Jobs.Contains(j)||!String.Equals(file,Row.Current(j),StringComparison.OrdinalIgnoreCase))return;
    if(result.Frame!=null){
     if(j.Duration!=result.Duration){j.Duration=result.Duration;durationDirty=true;}
     pictures[j]=result.Frame;pictureKeys[j]=result.CacheKey;previewRetry.Remove(j);
     Row row;if(jobRows.TryGetValue(j,out row)){row.Thumb=result.Frame;row.RefreshPreview();}
     string dir=Path.GetDirectoryName(j.Source);
     while(dir!=null&&dirRows.TryGetValue(dir,out row)){row.RefreshPreview();dir=Path.GetDirectoryName(dir);}
    }else previewRetry[j]=DateTime.UtcNow.AddSeconds(60);
   }catch(OperationCanceledException){if(!ct.IsCancellationRequested)previewRetry[j]=DateTime.UtcNow.AddSeconds(60);}
   catch(Exception e){previewRetry[j]=DateTime.UtcNow.AddSeconds(60);Core.Log("Миниатюра "+file+": "+e.Message);}
   finally{
    previewTask=null;previewJob=null;previewPath=null;preview=null;cts.Dispose();
    if(!closingPreviews&&!scanning&&!downloading){
     if(durationDirty&&sort=="Duration"&&dragStart==null&&(DateTime.UtcNow-lastDurationSort).TotalSeconds>5){durationDirty=false;lastDurationSort=DateTime.UtcNow;Render();}
     // Allow input/scrolling before choosing the next clip.
     Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(Previews));
    }
   }
  }
  async void Work(IEnumerable<Job> input,bool replace,bool ready,bool forceForecast=false){
   if(busy||downloading)return;
   var jobs=input.Where(j=>ready?j.State=="Готов"&&!j.Test:replace?Batch(j):Eligible(j)).Distinct().ToList();
   if(jobs.Count==0)return;
   if(replace&&!Confirm("Заменить оригиналы?", "Клипов: "+jobs.Count+". "+(ready?"":"После сжатия каждого клипа программа сразу заменит оригинал и перейдёт к следующему. Уже готовые копии тоже будут использованы. ")+"После проверки исходники будут удалены без корзины. Сделайте резервные копии. Остановка не отменяет завершённые замены.","Продолжить",false))return;
   Start();var ct=cancel.Token;int i=0;
   try{
    foreach(var j in jobs){
     ct.ThrowIfCancellationRequested();i++;
     if(!q.Jobs.Contains(j))continue;
     string prefix=i+" / "+jobs.Count+"   •   "+Path.GetFileName(j.Source)+"   •   ";
     await WaitForPerformance(prefix,ct);
     // A preview or deletion confirmation reserves the source before any destructive operation.
     while(watching==j||deleteLocks.Contains(j)){feedback.Text=prefix+"Ожидаем закрытия просмотра или подтверждения";await Task.Delay(150,ct);}
     if(!q.Jobs.Contains(j)||!(ready?j.State=="Готов"&&!j.Test:replace?Batch(j):Eligible(j)))continue;
     activeJob=j;activeBytes=j.Before;activeProgress=0;Buttons();progress.Set(0,true);
     try{
      await ReleaseThumbnail(j);ct.ThrowIfCancellationRequested();
      if(j.State!="Готов"){
       bool overrideOnce=forceForecast||(!replace&&j.ForecastSkipped);
       while(true){
        await WaitForPerformance(prefix,ct);
        var profile=await ResolveProfile(ct);Assign(j,profile);
        bool fast=profile.ProfileFast??Core.Fast;int forecastLimit=forecastEnabled?forecastMinimum:0;bool overrideForecast=overrideOnce;var workMode=effectivePerformance;attemptMode=workMode;
        using(var attempt=CancellationTokenSource.CreateLinkedTokenSource(ct)){
         var controller=new LivePerformance(workMode);livePerformance=controller;performanceAttempt=attempt;activeClock=Stopwatch.StartNew();activeProgress=0;progress.Set(0,true);
         j.State="Обработка";Save();UpdateRow(j);
         var report=new Progress<Tuple<string,double>>(x=>{if(activeJob==j&&performanceAttempt==attempt){feedback.Text=prefix+x.Item1;activeProgress=x.Item2;progress.Set(x.Item2);if(j.State=="Обработка"&&x.Item1.StartsWith("Предварительный анализ")&&j.Note!=x.Item1){j.Note=x.Item1;UpdateRow(j);}}});
         try{
          await Task.Run(()=>Core.ProcessJob(j,attempt.Token,(s,p)=>((IProgress<Tuple<string,double>>)report).Report(Tuple.Create(s,p)),fast,controller,forecastLimit,overrideForecast));
          activeClock.Stop();
          if(j.State=="Готов"&&j.Before>0&&j.After>0){
           if(q.History==null)q.History=new List<CompressionSample>();
           int groupId=PerformancePolicy.EstimateGroup(workMode);
           q.History.Add(CompressionSample.From(j,controller.Mixed?0:activeClock.Elapsed.TotalSeconds,fast,groupId));
           var group=q.History.Where(h=>(h.Engine??"nvenc")== (j.Engine??"nvenc")&&h.Performance==groupId&&(h.Seconds>0)==(!controller.Mixed)).ToList();foreach(var old in group.Take(group.Count-150))q.History.Remove(old);
          }
          Save();UpdateRow(j);break;
         }catch(OperationCanceledException){
          if(ct.IsCancellationRequested)throw;
          feedback.Text=prefix+"Ожидание простоя — текущий клип будет повторён";
          activeProgress=0;progress.Set(0,true);Save();UpdateRow(j);
         }finally{livePerformance=null;performanceAttempt=null;activeClock=null;ApplyPerformance();RefreshEstimate();}
        }
       }
      }
      if(replace&&j.State=="Готов"){
       feedback.Text=prefix+"Проверка и замена";
       while(watching==j){feedback.Text=prefix+"Закройте просмотр для замены";await Task.Delay(150,ct);}
       await WaitForPerformance(prefix,ct);
       while(watching==j){feedback.Text=prefix+"Закройте просмотр для замены";await Task.Delay(150,ct);await WaitForPerformance(prefix,ct);}
       string oldKey=ThumbnailCache.TryKey(Row.Current(j));string loadedKey;pictureKeys.TryGetValue(j,out loadedKey);
       replacing=j;var replacementController=new LivePerformance(effectivePerformance);livePerformance=replacementController;try{await Task.Run(()=>Core.ReplaceOriginal(j,ct,()=>Dispatcher.Invoke(new Action(Save)),replacementController));}
       finally{livePerformance=null;replacing=null;}if(j.State=="Заменён"){Forecast.Forget(j);ForgetPicture(j);ThumbnailCache.DeleteKey(oldKey);if(loadedKey!=oldKey)ThumbnailCache.DeleteKey(loadedKey);}UpdateRow(j);
      }
     }finally{activeJob=null;activeClock=null;activeProgress=0;activeBytes=0;ApplyPendingProfile(j,CurrentProfile(),forecastEnabled,forecastMinimum);Save();UpdateRow(j);Buttons();RefreshEstimate();}
    }
    feedback.Text="Завершено   •   "+string.Join("    ",jobs.Where(q.Jobs.Contains).GroupBy(j=>j.State).Select(g=>g.Key+"  "+g.Count()));
   }catch(OperationCanceledException){feedback.Text="Остановлено";}catch(Exception e){Core.Log(e.ToString());feedback.Text="Обработка остановлена";Error(e.Message);}finally{End();}
  }
  void UpdateRow(Job j){
   if(stateFilter!=null){if(dragStart==null)Render();else filterRefresh=true;}else{foreach(var r in tree.SelectMany(x=>x.Walk(false)))if(r.J==j||r.Folder)r.Refresh();Stats();}
  }
  Ui Dialog(string title,out StackPanel panel){
   var d=new Ui{Title=title,Owner=this,ShowInTaskbar=false,Width=510,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner};
   d.Content=panel=new StackPanel{Margin=new Thickness(26)};
   var head=new TextBlock{Text=title,FontSize=23,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,16)};panel.Children.Add(head);if(title!="Настройки")d.Drag(head);
   d.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape)d.Close();};return d;
  }
  bool Confirm(string title,string text,string label,bool hold){
   StackPanel panel;var d=Dialog(title,out panel);
   panel.Children.Add(new ScrollViewer{MaxHeight=235,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap}});
   var bar=new ProgressBar{Maximum=3000,Height=5,BorderThickness=new Thickness(0),Foreground=Paint("#FF7777"),Margin=new Thickness(0,17,0,17),Opacity=hold?1:0};
   bar.SetResourceReference(ProgressBar.BackgroundProperty,"line");panel.Children.Add(bar);
   var line=new StackPanel{Orientation=Orientation.Horizontal};panel.Children.Add(line);
   var yes=d.Btn(label,()=>{if(!hold)d.DialogResult=true;},true);line.Children.Add(yes);line.Children.Add(d.Btn("Отмена",d.Close));
   if(hold){
    yes.Background=Paint("#FF8981");yes.Foreground=Paint("#171722");var clock=new Stopwatch();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(20)};
    Action reset=()=>{timer.Stop();clock.Reset();bar.Value=0;if(yes.IsMouseCaptured)yes.ReleaseMouseCapture();};
    yes.PreviewMouseLeftButtonDown+=(s,e)=>{e.Handled=true;if(yes.CaptureMouse()){clock.Restart();timer.Start();}};
    yes.PreviewMouseLeftButtonUp+=(s,e)=>reset();yes.MouseLeave+=(s,e)=>reset();yes.LostMouseCapture+=(s,e)=>reset();d.Deactivated+=(s,e)=>reset();d.Closed+=(s,e)=>reset();
    timer.Tick+=(s,e)=>{
     var p=Mouse.GetPosition(yes);
     if(!yes.IsMouseCaptured||Mouse.LeftButton!=MouseButtonState.Pressed||p.X<0||p.Y<0||p.X>=yes.ActualWidth||p.Y>=yes.ActualHeight){reset();return;}
     bar.Value=clock.ElapsedMilliseconds;if(clock.ElapsedMilliseconds>=3000){reset();d.DialogResult=true;}
    };
   }
   return d.ShowDialog()==true;
  }
  void Delete(List<Job> jobs){
   if(jobs.Count==0||!jobs.All(CanDelete))return;
   var files=jobs.Select(Row.Current).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
   foreach(var j in jobs)deleteLocks.Add(j);Buttons();
   try{
    if(!Confirm("Удалить клипы с диска?", "Удерживайте левую кнопку мыши 3 секунды. Windows отправит файлы в корзину, если она доступна. Возможна потеря без восстановления. Отдельные сжатые копии останутся.\n\n"+string.Join("\n",files),"Удалить   •   3 с",true))return;
    if(!jobs.All(j=>CanMutate(j)&&j!=watching))return;
    if(preview!=null&&files.Contains(previewPath,StringComparer.OrdinalIgnoreCase)){
     var task=previewTask;preview.Cancel();
     if(task!=null){try{if(!task.Wait(2000))throw new IOException("Миниатюра ещё загружает файл. Повторите удаление через несколько секунд.");}catch(AggregateException){}}
    }
    foreach(string file in files){
     if(!Core.IsCandidate(file)||!File.Exists(file)||(File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)throw new IOException("Проверьте файл: "+file);
     FileSystem.DeleteFile(file,UIOption.OnlyErrorDialogs,RecycleOption.SendToRecycleBin,UICancelOption.ThrowException);
     if(!File.Exists(file))foreach(var j in jobs.Where(x=>String.Equals(Row.Current(x),file,StringComparison.OrdinalIgnoreCase))){q.Jobs.Remove(j);Forecast.Forget(j);ForgetPicture(j);RequestCacheSweep();}
    }
    if(!busy)feedback.Text="Удалено клипов: "+files.Length;
   }catch(Exception e){Error(e.Message);}finally{
    foreach(var j in jobs)deleteLocks.Remove(j);
    try{Save();}catch(Exception e){Error(e.Message);}Render();Previews();
   }
  }
 }
}
