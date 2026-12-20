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
 [STAThread] static void Main(){
  if(File.Exists(Core.StatePath)||File.Exists(Path.Combine(Core.Data,"settings.ini")))throw new Exception("Use a clean test profile");
  File.WriteAllLines(Path.Combine(Core.Data,"settings.ini"),new[]{"Infiresu/ComprClip","False","True","0","22","6","15"});
  var q=new QueueData();q.Roots.Add(Core.Data);
  q.Jobs.Add(new Job{Id="test",Source=Path.Combine(Core.Data,"clip.mp4"),State="Ожидает",Before=10,Codec="HEVC",CQ=22});Core.Save(q);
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
   if(list.Columns.Count!=8||list.Items.Count!=2)throw new Exception("Tree failed");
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
   var bar=(StackPanel)((Grid)((Grid)w.Content).Children[0]).FindName("WindowButtons");
   if(bar.Children.Count!=4||bar.Children.Cast<Button>().Any(b=>b.Width!=42||b.Height!=36))throw new Exception("Title controls uneven");
   Ui.SetAppearance(2,"#0078D4");w.UpdateLayout();
   var light=((SolidColorBrush)w.Background).Color;
   if(light.R<220||Ui.ThemeMode!=2)throw new Exception("Light appearance not applied");
   Ui.SetAppearance(1,"#DA62EE");w.UpdateLayout();
   var dark=((SolidColorBrush)w.Background).Color;
   if(dark.R>60||Ui.Accent!="#DA62EE")throw new Exception("Dark appearance not applied");
   Ui.SetAppearance(0,"Windows");
   Console.WriteLine("Passed: live light/dark palette and accent preference");
   Console.WriteLine("Passed: cell hit area, sorting indicator and equal title controls");
   w.Close();
  };app.Run(w);
 }
}
