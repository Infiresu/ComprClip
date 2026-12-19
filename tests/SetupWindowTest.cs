using System;
using System.Reflection;
using System.Windows;
class SetupWindowTest {
 [STAThread] static void Main(){
  var app=new Application();
  var type=Assembly.LoadFrom("ComprClip-Setup.exe").GetType("Setup",true);
  var w=(Window)Activator.CreateInstance(type,BindingFlags.NonPublic|BindingFlags.Instance,null,new object[]{new string[0]},null);
  w.ContentRendered+=(s,e)=>{CaptionTest.Verify(w);w.Close();};
  app.Run(w);
 }
}
