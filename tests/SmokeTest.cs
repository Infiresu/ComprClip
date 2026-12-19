using System;
using System.Windows.Forms;
using System.Reflection;
namespace GameClips {
 static class SmokeTest {
 [STAThread] static void Main(){
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);UiFont.Load();
  using(var f=new MainForm()){
    var method=typeof(MainForm).GetMethod("ShowPage",BindingFlags.NonPublic|BindingFlags.Instance);
    f.Shown+=(s,e)=>{try{
      foreach(int i in new[]{0,1,2,0}){method.Invoke(f,new object[]{i});Application.DoEvents();}
      var grid=(DataGridView)typeof(MainForm).GetField("grid",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(f);
      if(grid.ContextMenuStrip.Items.Count!=4)throw new Exception("Menu items missing");
      var q=(QueueData)typeof(MainForm).GetField("q",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(f);
      var job=new Job{Id=Guid.NewGuid().ToString("N"),Source="smoke-test.mp4",Codec="AV1",CQ=19,MinSaving=25,Preset="p3",State="Ожидает"};
      q.Jobs.Add(job);typeof(MainForm).GetMethod("RefreshRows",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(f,null);
      grid.Rows[grid.Rows.Count-1].Selected=true;
      grid.ContextMenuStrip.Items[1].PerformClick();
      if(job.Codec!="HEVC"||job.CQ!=22||job.Preset!="p7"||job.MinSaving!=15)throw new Exception("Apply settings failed");
      Console.WriteLine("MainForm shown; all pages opened; queue menu applied HEVC/CQ22/p7/15%.");

      f.Close();
    }catch(Exception ex){Console.Error.WriteLine(ex);Environment.Exit(1);}};
    Application.Run(f);
  }
 }
 }
}
