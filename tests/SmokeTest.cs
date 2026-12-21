using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Reflection;
using System.Linq;
using System.ComponentModel;
using GameClips;
class SmokeTest {
 static System.Collections.Generic.IEnumerable<DataGridColumnHeader> FindHeaders(DependencyObject d){
  var h=d as DataGridColumnHeader;if(h!=null&&h.Column!=null)yield return h;
  for(int i=0;i<VisualTreeHelper.GetChildrenCount(d);i++)foreach(var item in FindHeaders(VisualTreeHelper.GetChild(d,i)))yield return item;
 }
 static System.Collections.Generic.IEnumerable<Border> Choices(DependencyObject d){
  var border=d as Border;if(border!=null&&border.Tag as string=="choose")yield return border;
  for(int i=0;i<VisualTreeHelper.GetChildrenCount(d);i++)foreach(var item in Choices(VisualTreeHelper.GetChild(d,i)))yield return item;
 }
 [STAThread] static void Main(){
  if(File.Exists(Core.StatePath)||File.Exists(Path.Combine(Core.Data,"settings.ini")))throw new Exception("Use a clean test profile");
  File.WriteAllLines(Path.Combine(Core.Data,"settings.ini"),new[]{"Infiresu/ComprClip","False","True","0","22","6","15"});
  var q=new QueueData();q.Roots.Add(Core.Data);
  for(int i=1;i<=3;i++)q.Jobs.Add(new Job{Id="test"+i,Source=Path.Combine(Core.Data,"clip"+i+".mp4"),State="Ожидает",Before=10*i,Duration=i,Codec="HEVC",CQ=22});Core.Save(q);
  WindowsIdentity.Initialize();if(WindowsIdentity.Current()!=WindowsIdentity.AppId)throw new Exception("Taskbar application identity missing");
  var app=new Application();var w=new MainForm();
  w.ContentRendered+=(s,e)=>{
   var range=new TrimTimeline();range.Reset(10000,5000);range.SetBoundary(true,2500);range.SetBoundary(false,7500);
   if(range.Start!=2500||range.End!=7500||range.Position!=5000)throw new Exception("Unified trim selection failed");
   range.SetBoundary(true,9000);if(range.Start!=7400||range.End!=7500)throw new Exception("Trim handles crossed");
   range.SetBoundary(false,0);if(range.End!=7500)throw new Exception("Trim handles crossed");
   range.SetPosition(20000);if(range.Position!=10000)throw new Exception("Trim playhead not bounded");
   Console.WriteLine("Passed: unified trim boundaries and playhead");
   CaptionTest.Verify(w);
   var list=(DataGrid)((Grid)((Grid)w.Content).Children[0]).FindName("List");
   if(list.Columns.Count!=9||list.Items.Count!=4)throw new Exception("Tree failed");
   list.SelectedIndex=0;list.UpdateLayout();
   if(!((Row)list.SelectedItem).Folder)throw new Exception("Selection failed");
   var row=(DataGridRow)list.ItemContainerGenerator.ContainerFromIndex(0);
   if(row==null)throw new Exception("No row container");
   var hit=VisualTreeHelper.HitTest(row,new Point(20,row.ActualHeight-3));
   if(hit==null)throw new Exception("Row blank area not hit-testable");
   var hit2=VisualTreeHelper.HitTest(row,new Point(120,row.ActualHeight-3));
   DependencyObject cell=hit2==null?null:hit2.VisualHit;
   while(cell!=null&&!(cell is DataGridCell))cell=VisualTreeHelper.GetParent(cell);
   if(cell==null)throw new Exception("Cell blank area not hit-testable");
   var flags=BindingFlags.Instance|BindingFlags.NonPublic;
   var select=typeof(MainForm).GetMethod("SelectRow",flags);
   var mode=typeof(MainForm).GetMethod("SetMultiSelect",flags);
   var busy=typeof(MainForm).GetField("busy",flags);
   var active=typeof(MainForm).GetField("activeJob",flags);
   var canMutate=typeof(MainForm).GetMethod("CanMutate",flags);
   var files=list.Items.Cast<Row>().Where(r=>!r.Folder).ToArray();
   var thumbnailRows=list.Items.Cast<Row>().ToList();
   var thumbnailAll=files.Select(r=>r.J).ToArray();
   var prioritized=MainForm.ThumbnailOrder(thumbnailRows,3,1,thumbnailAll,true).ToArray();
   if(prioritized.Length!=3||prioritized[0]!=files[2].J||prioritized.Distinct().Count()!=3)throw new Exception("Thumbnail viewport priority failed");
   if(!MainForm.ThumbnailOrder(thumbnailRows,3,1,thumbnailAll,false).SequenceEqual(new[]{files[2].J}))throw new Exception("Thumbnail busy viewport failed");
   Console.WriteLine("Passed: thumbnail viewport first, no duplicate jobs, visible-only during encoding");

   select.Invoke(w,new object[]{files[0],false,false});
   select.Invoke(w,new object[]{files[2],true,false});
   if(list.SelectedItems.Count!=2||!list.SelectedItems.Contains(files[0])||!list.SelectedItems.Contains(files[2]))throw new Exception("Ctrl point selection failed");
   select.Invoke(w,new object[]{files[0],true,false});
   if(list.SelectedItems.Count!=1||!list.SelectedItems.Contains(files[2]))throw new Exception("Ctrl deselection failed");
   if(Choices(list).Any(x=>x.Visibility==Visibility.Visible))throw new Exception("Checkbox visible outside choice mode");
   mode.Invoke(w,new object[]{true});list.UpdateLayout();
   if(!Choices(list).Any(x=>x.Visibility==Visibility.Visible))throw new Exception("Checkboxes not shown in choice mode");
   select.Invoke(w,new object[]{files[0],false,false});
   if(list.SelectedItems.Count!=2)throw new Exception("Persistent multiselect failed");
   select.Invoke(w,new object[]{files[0],false,false});mode.Invoke(w,new object[]{false});
   if(list.SelectedItems.Count!=1)throw new Exception("Persistent deselection failed");
   list.UpdateLayout();if(Choices(list).Any(x=>x.Visibility==Visibility.Visible))throw new Exception("Checkboxes did not disappear");
   var drag=typeof(MainForm).GetMethod("SelectDragRange",flags);
   drag.Invoke(w,new object[]{files[0],files[1],new Row[]{files[2]}});
   if(list.SelectedItems.Count!=3)throw new Exception("Ctrl drag did not preserve earlier selection");
   drag.Invoke(w,new object[]{files[0],files[1],new Row[0]});
   if(list.SelectedItems.Count!=2||list.SelectedItems.Contains(files[2]))throw new Exception("Plain drag selected wrong range");
   select.Invoke(w,new object[]{files[2],false,false});
   Console.WriteLine("Passed: conditional checkboxes and drag range with Ctrl preservation");

   busy.SetValue(w,true);active.SetValue(w,files[0].J);
   typeof(MainForm).GetMethod("Buttons",flags).Invoke(w,null);
   if(!(bool)canMutate.Invoke(w,new object[]{files[2].J})||(bool)canMutate.Invoke(w,new object[]{files[0].J}))throw new Exception("Active source protection failed");
   foreach(string field in new[]{"settings","del"})if(!((Button)typeof(MainForm).GetField(field,flags).GetValue(w)).IsEnabled)throw new Exception(field+" disabled during compression");
   Console.WriteLine("Passed: Ctrl, persistent selection, active job locks and edit controls");
   var header=FindHeaders(list).First(h=>h.Column==list.Columns[1]);
   var click=typeof(DataGridColumnHeader).GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic);
   click.Invoke(header,null);list.UpdateLayout();
   header=FindHeaders(list).First(h=>h.Column==list.Columns[1]);
   var arrow=(TextBlock)header.Template.FindName("SortArrow",header);
   if(list.Columns[1].SortDirection!=ListSortDirection.Ascending||arrow==null||arrow.Visibility!=Visibility.Visible||arrow.Text!="▲")throw new Exception("Ascending indicator missing");
   click.Invoke(header,null);list.UpdateLayout();
   header=FindHeaders(list).First(h=>h.Column==list.Columns[1]);arrow=(TextBlock)header.Template.FindName("SortArrow",header);
   if(list.Columns[1].SortDirection!=ListSortDirection.Descending||arrow.Visibility!=Visibility.Visible||arrow.Text!="▼")throw new Exception("Descending indicator missing");
   click.Invoke(header,null);list.UpdateLayout();
   if(list.Columns.Any(x=>x.SortDirection.HasValue))throw new Exception("Sort reset failed");
   if(list.SelectedItems.Count!=1||((Row)list.SelectedItem).J!=files[2].J)throw new Exception("Selection lost after busy sort");
   active.SetValue(w,null);busy.SetValue(w,false);
   var bar=(StackPanel)((Grid)((Grid)w.Content).Children[0]).FindName("WindowButtons");
   if(bar.Children.Count!=4||bar.Children.Cast<Button>().Any(b=>b.Width!=42||b.Height!=36))throw new Exception("Title controls uneven");
   if(!list.CanUserReorderColumns||!list.Columns.Any(c=>c.SortMemberPath=="Estimate"))throw new Exception("Missing column controls");
   var first=list.Columns[0];first.DisplayIndex=2;if(first.DisplayIndex!=2)throw new Exception("Column reorder failed");first.DisplayIndex=0;
   var filterQueue=new QueueData();filterQueue.Roots.Add(Core.Data);
   filterQueue.Jobs.Add(new Job{Id="f1",Source=Path.Combine(Core.Data,"one.mp4"),Output=Path.Combine(Core.Data,"one.mp4"),State="Заменён"});
   filterQueue.Jobs.Add(new Job{Id="f2",Source=Path.Combine(Core.Data,"two.mp4"),State="Ошибка"});
   filterQueue.Jobs.Add(new Job{Id="f3",Source=Path.Combine(Core.Data,"three.mp4"),State="Пропуск"});
   var filterFolded=new System.Collections.Generic.HashSet<string>();
   var filterTree=Row.Build(filterQueue,filterFolded,"Name",false);
   foreach(string state in new[]{"Заменён","Ошибки","Пропуск"}){
    var visible=filterTree.SelectMany(r=>r.Visible(state,filterFolded)).ToList();
    if(visible.Count!=2||visible.Count(r=>!r.Folder)!=1||!Row.Matches(visible[1].J,state))throw new Exception("State filter failed: "+state);
   }
   if(filterTree.SelectMany(r=>r.Walk(true)).Count(r=>!r.Folder)!=3)throw new Exception("Filter changed queue");
   Console.WriteLine("Passed: status filters and reorderable ETA column");
   var estimateQueue=new QueueData();
   estimateQueue.Jobs.Add(new Job{Id="sample",Source=@"C:\clips\sample.mp4",Codec="HEVC",CQ=22,Preset="p7",Before=1000,After=500,Duration=10,State="Заменён"});
   var logCommand="2026-12-19 17:00:00 ffmpeg.exe "+Core.Args(new[]{"-i",estimateQueue.Jobs[0].Source,"-c:v","hevc_nvenc","-preset","p7","-cq","22","-multipass","disabled",@"C:\clips\sample.__gcc_HEVC_CQ22_sample.mp4.partial.mp4"});
   var lines=new[]{logCommand,"2026-12-19 17:00:20 Время задания: 00:00:20.0000000 / Ошибка",logCommand,"2026-12-19 17:00:20 Время задания: 00:00:20.0000000 / Готов"};
   if(LogHistory.Import(estimateQueue,lines)!=1||estimateQueue.History.Count!=1||LogHistory.Import(estimateQueue,lines)!=0||estimateQueue.History[0].Seconds!=20)throw new Exception("Legacy log import failed");
   Console.WriteLine("Passed: exact legacy log pairing, failed job rejection and deduplication");
   estimateQueue.Jobs.Add(new Job{Id="pending",Codec="HEVC",CQ=22,Preset="p7",Before=3000,Duration=15,State="Ожидает",MinSaving=15});
   var projection=QueueEstimate.Calculate(estimateQueue,true);
   if(!projection.TimeKnown||!projection.SizeKnown||projection.Seconds!=30||projection.Bytes!=2000||projection.OriginalBytes!=4000||projection.TimeByJob[estimateQueue.Jobs[1]]!=30||projection.Remaining!=1)throw new Exception("Queue estimate incorrect");
   var gamingSample=CompressionSample.From(estimateQueue.Jobs[0],40,true,2);
   estimateQueue.History.Add(gamingSample);
   var gaming=QueueEstimate.Calculate(estimateQueue,true,null,0,0,0,2);
   if(!gaming.TimeKnown||gaming.Seconds!=60||gaming.Bytes!=projection.Bytes||QueueEstimate.Calculate(estimateQueue,true).Seconds!=30)throw new Exception("Performance mode timing polluted legacy statistics");
   estimateQueue.History.Remove(gamingSample);
   estimateQueue.Jobs[1].Engine="amf";
   if(QueueEstimate.Calculate(estimateQueue,true).TimeKnown)throw new Exception("Mixed encoder statistics");
   estimateQueue.Jobs[1].Engine=null;
   estimateQueue.History.Clear();projection=QueueEstimate.Calculate(estimateQueue,true);
   if(projection.TimeKnown||!projection.SizeKnown||projection.Bytes!=2000)throw new Exception("Old queue estimate fallback incorrect");
   var wheel=new AccentWheel();wheel.SetColor(Color.FromRgb(64,128,255));var rgb=wheel.SelectedColor;
   if(rgb.R!=64||rgb.G!=128||rgb.B!=255)throw new Exception("HSV round trip failed");
   Ui.PreviewAppearance(2,"#0078D4");w.UpdateLayout();
   var light=((SolidColorBrush)w.Background).Color;
   if(light.R<220||Ui.ThemeMode!=2)throw new Exception("Light appearance not applied");
   Ui.SetAppearance(1,"#DA62EE");w.UpdateLayout();
   var dark=((SolidColorBrush)w.Background).Color;
   if(dark.R>60||Ui.Accent!="#DA62EE")throw new Exception("Dark appearance not applied");
   Ui.SetAppearance(0,"Windows");
   Console.WriteLine("Passed: live light/dark palette and accent preference");
   Console.WriteLine("Passed: cell hit area, sorting indicator and equal title controls");
   // Exercise the same label and command used by the folder context menu.
   var toggle=typeof(MainForm).GetMethod("ToggleAllFolders",flags);
   var toggleLabel=typeof(MainForm).GetMethod("FolderToggleLabel",flags);
   var liveQueue=(QueueData)typeof(MainForm).GetField("q",flags).GetValue(w);
   liveQueue.Jobs.Add(new Job{Id="nested",Source=Path.Combine(Core.Data,"sub","inner","clip.mp4"),State="Ошибка",Codec="HEVC",CQ=22});
   typeof(MainForm).GetMethod("Render",flags|BindingFlags.DeclaredOnly).Invoke(w,null);
   int expandedCount=list.Items.Count;
   if(expandedCount!=7||(string)toggleLabel.Invoke(w,null)!="Свернуть все папки")throw new Exception("Expanded folder label incorrect");
   toggle.Invoke(w,null);
   if(list.Items.Count!=1||(string)toggleLabel.Invoke(w,null)!="Развернуть все папки")throw new Exception("Collapse all failed");
   toggle.Invoke(w,null);
   if(list.Items.Count!=expandedCount||(string)toggleLabel.Invoke(w,null)!="Свернуть все папки")throw new Exception("Expand all failed");
   var folded=(System.Collections.Generic.HashSet<string>)typeof(MainForm).GetField("folded",flags).GetValue(w);
   folded.Add(Path.Combine(Core.Data,"sub"));typeof(MainForm).GetMethod("Render",flags|BindingFlags.DeclaredOnly).Invoke(w,null);
   if((string)toggleLabel.Invoke(w,null)!="Развернуть все папки")throw new Exception("Partial expansion label incorrect");
   toggle.Invoke(w,null);
   if(list.Items.Count!=expandedCount)throw new Exception("Partial expansion failed");
   toggle.Invoke(w,null);
   var setFilter=typeof(MainForm).GetMethod("SetFilter",flags);
   setFilter.Invoke(w,new object[]{"Ошибки","Ошибки"});
   if(list.Items.Count!=4)throw new Exception("Filtered folder view failed");
   toggle.Invoke(w,null);
   if(list.Items.Count!=1)throw new Exception("Filtered collapse failed");
   toggle.Invoke(w,null);
   if(list.Items.Count!=4)throw new Exception("Filtered expand failed");
   setFilter.Invoke(w,new object[]{null,"Все клипы"});
   if(list.Items.Count!=1)throw new Exception("Filter changed main folder expansion");
   toggle.Invoke(w,null);
   Console.WriteLine("Passed: expand and collapse all, nested directories, mixed state and independent filtered view");
   // Toggle the actual button while folders are collapsed; every clip must
   // appear exactly once, with global sort, filters and original fold state.
   var groupButton=(Button)typeof(MainForm).GetField("folderViewButton",flags).GetValue(w);
   var sizeColumn=list.Columns.First(c=>c.SortMemberPath=="Before");
   liveQueue.Jobs.Single(j=>j.Id=="nested").Before=5;
   toggle.Invoke(w,null);
   groupButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));list.UpdateLayout();
   if(list.Items.Count!=4||list.Items.Cast<Row>().Any(r=>r.Folder||r.Level!=0)||!((string)groupButton.Content).EndsWith("Выкл"))throw new Exception("Flat list did not ignore collapsed folders");
   header=FindHeaders(list).First(h=>h.Column==sizeColumn);click.Invoke(header,null);list.UpdateLayout();
   if(!list.Items.Cast<Row>().Select(r=>r.Bytes).SequenceEqual(new long[]{5,10,20,30}))throw new Exception("Global ascending sort failed");
   header=FindHeaders(list).First(h=>h.Column==sizeColumn);click.Invoke(header,null);list.UpdateLayout();
   if(!list.Items.Cast<Row>().Select(r=>r.Bytes).SequenceEqual(new long[]{30,20,10,5}))throw new Exception("Global descending sort failed");
   var globalOrder=(System.Collections.Generic.IEnumerable<Job>)typeof(MainForm).GetMethod("Ordered",flags).Invoke(w,null);
   if(!globalOrder.Select(j=>j.Before).SequenceEqual(new long[]{30,20,10,5}))throw new Exception("Flat queue encoding order failed");
   setFilter.Invoke(w,new object[]{"Ошибки","Ошибки"});
   if(list.Items.Count!=1||((Row)list.Items[0]).J.Id!="nested")throw new Exception("Flat filter added folder rows");
   setFilter.Invoke(w,new object[]{null,"Все клипы"});
   list.SelectedIndex=0;var selectedFlat=((Row)list.SelectedItem).J;
   groupButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   if(list.Items.Count!=1||!((string)groupButton.Content).EndsWith("Вкл"))throw new Exception("Tree folding not retained");
   toggle.Invoke(w,null);
   if(list.Items.Count!=expandedCount||File.ReadAllText(Path.Combine(Core.Data,"queue-view.ini"))!="True")throw new Exception("Folder view preference not saved");
   Console.WriteLine("Passed: flat global sort, filter, batch order and restored folder tree");


   // Inspect the actual settings overlay and verify order and footer alignment.
   var shell=(Grid)w.Content;
   typeof(MainForm).GetMethod("Preferences",flags).Invoke(w,null);
   var overlay=(Grid)shell.Children[shell.Children.Count-1];
   var card=(Border)overlay.Children[0];
   w.UpdateLayout();
   var layout=(Grid)card.Child;
   var scroll=layout.Children.OfType<ScrollViewer>().Single();
   var columns=(Grid)scroll.Content;
   var panel=columns.Children.OfType<StackPanel>().Single(x=>Grid.GetColumn(x)==0);
   var right=columns.Children.OfType<StackPanel>().Single(x=>Grid.GetColumn(x)==2);
   var children=panel.Children.Cast<UIElement>().ToArray();
   if(!(children[0] is Button)||(string)((Button)children[0]).Content!="Проверить обновления"||!(children[1] is CheckBox)||(string)((CheckBox)children[1]).Content!="Проверять обновления при запуске")throw new Exception("Update controls not grouped");
   var headings=children.OfType<TextBlock>().Where(t=>t.Text=="Внешний вид"||t.Text=="Кодировка").ToArray();
   if(headings.Length!=2||headings[0].Text!="Внешний вид"||headings[1].Text!="Кодировка"||Array.IndexOf(children,headings[0])!=2)throw new Exception("Settings headings missing");
   if(!children.OfType<Slider>().Any(sl=>sl.Minimum==1&&sl.Maximum==95)||!right.Children.OfType<Slider>().Any(sl=>sl.Minimum==1&&sl.Maximum==95)||!right.Children.OfType<CheckBox>().Any(b=>Equals(b.Content,"Пропускать по прогнозу экономии")))throw new Exception("Forecast settings or actual minimum 1% missing");
   if(children.OfType<CheckBox>().Any(b=>Equals(b.Content,"Применить к выделенным ожидающим клипам"))||!children.OfType<TextBlock>().Any(t=>t.Text.Contains("автоматически применяются ко всей")))throw new Exception("Old selected-only apply control still exists");
   if(((TextBlock)right.Children[0]).Text!="Производительность")throw new Exception("Performance category not in right column");
   var autoGameRow=right.Children.OfType<DockPanel>().Single();
   var mark=autoGameRow.Children.OfType<Border>().Single();
   var tip=mark.ToolTip as ToolTip;
   if(((TextBlock)mark.Child).Text!="?"||tip==null||!((TextBlock)tip.Content).Text.Contains("Steam/Epic")||autoGameRow.Children.OfType<CheckBox>().Count()!=1)throw new Exception("Game mode tooltip missing");
   if(right.Children.OfType<TextBlock>().Any(x=>x.Text.Contains("Steam/Epic")))throw new Exception("Long game description still visible");
   var footer=layout.Children.OfType<DockPanel>().Single();
   if(footer==null||footer.Children.Count!=2||Grid.GetRow(footer)!=2||layout.RowDefinitions[2].Height!=GridLength.Auto)throw new Exception("Settings footer is not fixed outside scroll area");
   if(card.ActualWidth<=card.ActualHeight||footer.TranslatePoint(new Point(0,footer.ActualHeight),card).Y>card.ActualHeight+1)throw new Exception("Settings card or footer clipped");
   var journal=footer.Children[0] as Button;var actions=footer.Children[1] as StackPanel;
   if(journal==null||(string)journal.Content!="Журнал"||DockPanel.GetDock(journal)!=Dock.Right||actions==null||actions.Children.Count!=2||DockPanel.GetDock(actions)!=Dock.Left)throw new Exception("Journal and save/cancel not on same row");
   if((string)((Button)actions.Children[0]).Content!="Сохранить"||(string)((Button)actions.Children[1]).Content!="Отмена"||!w.ShowInTaskbar)throw new Exception("Settings actions or main taskbar identity missing");
   // Save in the real dialog while a job is busy, with no row selection.
   // Completed outputs must retain the old profile even when global settings change.
   var activeJob=liveQueue.Jobs.First();active.SetValue(w,activeJob);busy.SetValue(w,true);
   var ready=new Job{Id="ready",Source=Path.Combine(Core.Data,"ready.mp4"),State="Готов",Codec="HEVC",Engine="nvenc",Preset="p7",CQ=22,MinSaving=15};
   var replaced=new Job{Id="replaced",Source=Path.Combine(Core.Data,"replaced.mp4"),Output=Path.Combine(Core.Data,"replaced.mp4"),State="Заменён",Codec="HEVC",Engine="nvenc",Preset="p7",CQ=22,MinSaving=15};
   liveQueue.Jobs.Add(ready);liveQueue.Jobs.Add(replaced);
   list.UnselectAll();
   children.OfType<Slider>().Single(sl=>sl.Minimum==1&&sl.Maximum==35).Value=19;
   children.OfType<Slider>().Single(sl=>sl.Minimum==1&&sl.Maximum==95).Value=1;
   ((Button)actions.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   if(shell.Children.Count!=1)throw new Exception("Settings overlay not closed");
   if(liveQueue.Jobs.Where(j=>j!=activeJob&&j!=ready&&j!=replaced).Any(j=>j.CQ!=19||j.MinSaving!=1)||activeJob.CQ!=22||ready.CQ!=22||replaced.CQ!=22)throw new Exception("Global automatic settings application or active/output protection failed");
   active.SetValue(w,null);busy.SetValue(w,false);
   var profile=new Job{Engine="amf",Codec="AV1",Preset="quality",CQ=18,MinSaving=1,ProfileFast=true};
   var skipped=new Job{State="Пропуск",Engine="nvenc",Codec="HEVC",Preset="p7",CQ=22,Before=1000,After=980,MinSaving=15,Note="Экономия ниже порога"};
   MainForm.ApplyPendingProfile(skipped,profile,true,15);
   if(skipped.State!="Ожидает"||skipped.Engine!="amf"||skipped.Codec!="AV1"||skipped.Preset!="quality"||skipped.CQ!=18||skipped.MinSaving!=1)throw new Exception("Skipped clip not requeued after global profile change");
   var already=new Job{State="Пропуск",Note="Уже HEVC или AV1"};MainForm.ApplyPendingProfile(already,profile,true,15);
   if(already.State!="Пропуск")throw new Exception("Already encoded source requeued");
   var predicted=new Job{State="Пропуск",ForecastSkipped=true,Engine="amf",Codec="AV1",Preset="quality",CQ=18,MinSaving=1,ProfileFast=true,Before=1000,ForecastSamples=new[]{.995,.995,.995,.995,.995},ForecastKey="test"};
   MainForm.ApplyPendingProfile(predicted,profile,true,15);
   if(predicted.State!="Пропуск"||!predicted.ForecastSkipped)throw new Exception("Unchanged forecast was discarded");
   MainForm.ApplyPendingProfile(predicted,profile,true,1);
   if(predicted.State!="Ожидает"||predicted.ForecastSkipped||predicted.ForecastSamples.Length!=5)throw new Exception("Threshold change lost saved forecast");
   // Restore active job only after it stops, preserving finished profile.
   typeof(MainForm).GetMethod("ApplyQueueProfile",flags).Invoke(w,new object[]{typeof(MainForm).GetMethod("CurrentProfile",flags).Invoke(w,null)});
   if(activeJob.CQ!=19||activeJob.MinSaving!=1||ready.CQ!=22)throw new Exception("Stopped job not updated");
   Console.WriteLine("Passed: global settings application, active and completed job protection, and selective requeue");
   Console.WriteLine("Passed: two-column settings, game help on hover, fixed footer, main window taskbar");
   // Exercise the real automatic-switch controller, not only the pure policy.
   var attemptField=typeof(MainForm).GetField("performanceAttempt",flags);
   var modeField=typeof(MainForm).GetField("performance",flags);
   var attemptModeField=typeof(MainForm).GetField("attemptMode",flags);
   var applyPerformance=typeof(MainForm).GetMethod("ApplyPerformance",flags);
   var liveField=typeof(MainForm).GetField("livePerformance",flags);
   var activeProgressField=typeof(MainForm).GetField("activeProgress",flags);
   foreach(var pair in new[]{Tuple.Create(WorkMode.Gaming,WorkMode.Maximum),Tuple.Create(WorkMode.Maximum,WorkMode.Gaming),Tuple.Create(WorkMode.Gaming,WorkMode.Balanced),Tuple.Create(WorkMode.Balanced,WorkMode.Maximum),Tuple.Create(WorkMode.Maximum,WorkMode.Maximum)}){
    using(var attempt=new System.Threading.CancellationTokenSource()){
     var live=new LivePerformance(pair.Item1);liveField.SetValue(w,live);activeProgressField.SetValue(w,65.0);
     attemptField.SetValue(w,attempt);attemptModeField.SetValue(w,pair.Item1);modeField.SetValue(w,pair.Item2);
     applyPerformance.Invoke(w,null);
     if(attempt.IsCancellationRequested||live.Mode!=pair.Item2||live.Mixed!=(pair.Item1!=pair.Item2)||(double)activeProgressField.GetValue(w)!=65.0)throw new Exception("Live mode switch reset active attempt: "+pair);
     attemptField.SetValue(w,null);liveField.SetValue(w,null);
    }
   }
   modeField.SetValue(w,WorkMode.Maximum);applyPerformance.Invoke(w,null);
   Console.WriteLine("Passed: current attempt live switches in both directions without resetting progress");
   w.Close();
  };app.Run(w);
 }
}
