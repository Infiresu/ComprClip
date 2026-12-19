using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using GameClips;
class SmokeTest {
 [STAThread] static void Main(){
  if(File.Exists(Core.StatePath)||File.Exists(Path.Combine(Core.Data,"settings.ini")))throw new Exception("Use a clean test profile");
  File.WriteAllLines(Path.Combine(Core.Data,"settings.ini"),new[]{"Infiresu/ComprClip","False","True","0","22","6","15"});
  var q=new QueueData();q.Roots.Add(Core.Data);
  q.Jobs.Add(new Job{Id="test",Source=Path.Combine(Core.Data,"clip.mp4"),State="Ожидает",Before=10,Codec="HEVC",CQ=22});Core.Save(q);
  var app=new Application();var w=new MainForm();
  w.ContentRendered+=(s,e)=>{
   CaptionTest.Verify(w);
   var list=(DataGrid)((Grid)w.Content).FindName("List");
   if(list.Columns.Count!=8||list.Items.Count!=2)throw new Exception("Tree failed");
   list.SelectedIndex=0;list.UpdateLayout();
   if(!((Row)list.SelectedItem).Folder)throw new Exception("Selection failed");
   w.Close();
  };app.Run(w);
 }
}
