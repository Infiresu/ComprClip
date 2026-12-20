using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Markup;
using System.Windows.Input;
using System.Windows.Shell;
using System.Reflection;
namespace GameClips {
 public class Ui:Window {
  public static Stream Resource(string key){return Assembly.GetExecutingAssembly().GetManifestResourceStream(key);}
  public static Brush Paint(string s){return (Brush)new BrushConverter().ConvertFromString(s);}
  [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h,int flags);
  [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetMonitorInfoW(IntPtr m,ref MonitorData data);
  [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
  struct MonitorData{public int size,left,top,right,bottom,x,y,r,b,flags;}
  IntPtr BoundsHook(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled){
   if(msg==0x24&&ResizeMode!=ResizeMode.NoResize){
    var m=new MonitorData{size=40};
    if(GetMonitorInfoW(MonitorFromWindow(h,2),ref m)){
     System.Runtime.InteropServices.Marshal.WriteInt32(l,8,m.r-m.x);
     System.Runtime.InteropServices.Marshal.WriteInt32(l,12,m.b-m.y);
     System.Runtime.InteropServices.Marshal.WriteInt32(l,16,m.x-m.left);
     System.Runtime.InteropServices.Marshal.WriteInt32(l,20,m.y-m.top);
     handled=true;
    }
   }return IntPtr.Zero;
  }
  public Ui(){
   SourceInitialized+=(s,e)=>((System.Windows.Interop.HwndSource)PresentationSource.FromVisual(this)).AddHook(BoundsHook);
   using(var stream=Resource("Theme")) Resources=(ResourceDictionary)XamlReader.Load(stream);
   Background=(Brush)Resources["base"];Foreground=Paint("#F4F2ED");FontFamily=new FontFamily("Segoe UI");FontSize=14;
   Icon=System.Windows.Media.Imaging.BitmapFrame.Create(Resource("Icon"),System.Windows.Media.Imaging.BitmapCreateOptions.None,System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
   WindowStartupLocation=WindowStartupLocation.CenterScreen;WindowStyle=WindowStyle.None;
   WindowChrome.SetWindowChrome(this,new WindowChrome {CaptionHeight=0,ResizeBorderThickness=new Thickness(6),GlassFrameThickness=new Thickness(0),CornerRadius=new CornerRadius(0)});
   Loaded+=(s,e)=>BeginAnimation(OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(230)));
  }
  protected static void Follow(Slider slider){
   Action update=()=>{
    double f=(Mouse.GetPosition(slider).X-8)/Math.Max(1,slider.ActualWidth-16);
    double v=slider.Minimum+Math.Max(0,Math.Min(1,f))*(slider.Maximum-slider.Minimum);
    slider.Value=slider.IsSnapToTickEnabled?Math.Round(v):v;
   };
   slider.PreviewMouseLeftButtonDown+=(s,e)=>{e.Handled=true;slider.Focus();if(slider.CaptureMouse())update();};
   slider.PreviewMouseMove+=(s,e)=>{if(slider.IsMouseCaptured&&e.LeftButton==MouseButtonState.Pressed)update();};
   slider.PreviewMouseLeftButtonUp+=(s,e)=>{if(slider.IsMouseCaptured){update();slider.ReleaseMouseCapture();e.Handled=true;}};
  }
  public Button Btn(string label,Action action,bool prime=false){
   var b=new Button{Content=label};if(prime){b.Background=(Brush)Resources["gold"];b.Foreground=Paint("#171722");}
   b.Click+=(s,e)=>action();return b;
  }
  // WindowChrome lets Windows handle mouse dragging, double-click, snap and Alt+Space.
  public void Caption(double height,params UIElement[] controls){
   var chrome=WindowChrome.GetWindowChrome(this);
   chrome.ResizeBorderThickness=new Thickness(ResizeMode==ResizeMode.NoResize?0:6);
   chrome.CaptionHeight=height;
   foreach(var control in controls)WindowChrome.SetIsHitTestVisibleInChrome(control,true);
  }
  public void Drag(UIElement area){
   area.AddHandler(Mouse.PreviewMouseDownEvent,new MouseButtonEventHandler((s,e)=>{
    if(e.ChangedButton!=MouseButton.Left||e.LeftButton!=MouseButtonState.Pressed)return;
    e.Handled=true;
    if(e.ClickCount==2&&ResizeMode!=ResizeMode.NoResize)Maximize();else DragMove();
   }),true);
  }
  public void Maximize(){WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;}
  public static T Child<T>(DependencyObject obj) where T:DependencyObject{
   if(obj==null)return null;
   for(int i=0;i<VisualTreeHelper.GetChildrenCount(obj);i++){var c=VisualTreeHelper.GetChild(obj,i);var t=c as T??Child<T>(c);if(t!=null)return t;}return null;
  }
 }
}
