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
using Microsoft.Win32;
using System.Collections.Generic;
namespace GameClips {
 // One lightweight animated progress surface shared by the queue and installer.
 public sealed class SmoothProgress:FrameworkElement {
  double target,shown,phase;TimeSpan last;
  public static readonly DependencyProperty TrackBrushProperty=DependencyProperty.Register("TrackBrush",typeof(Brush),typeof(SmoothProgress),new FrameworkPropertyMetadata(Brushes.DimGray,FrameworkPropertyMetadataOptions.AffectsRender));
  public static readonly DependencyProperty FillBrushProperty=DependencyProperty.Register("FillBrush",typeof(Brush),typeof(SmoothProgress),new FrameworkPropertyMetadata(Brushes.Gold,FrameworkPropertyMetadataOptions.AffectsRender));
  readonly System.Windows.Threading.DispatcherTimer timer;
  public SmoothProgress(){
   Height=6;SnapsToDevicePixels=true;SetResourceReference(TrackBrushProperty,"line");SetResourceReference(FillBrushProperty,"gold");
   timer=new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(16)};
   timer.Tick+=(s,e)=>Frame();
   Loaded+=(s,e)=>Wake();Unloaded+=(s,e)=>timer.Stop();
   IsVisibleChanged+=(s,e)=>{if(IsVisible)Wake();else timer.Stop();};
  }
  public void Set(double value,bool reset=false){
   target=Math.Max(0,Math.Min(100,value));
   if(reset){shown=target;last=TimeSpan.Zero;phase=0;}
   InvalidateVisual();Wake();
  }
  void Wake(){if(IsLoaded&&IsVisible&&!timer.IsEnabled&&(Math.Abs(target-shown)>.01||(target>0&&target<100))){last=TimeSpan.Zero;timer.Start();}}
  void Frame(){
   var now=TimeSpan.FromTicks(DateTime.UtcNow.Ticks);
   double dt=last==TimeSpan.Zero?.016:Math.Max(0,Math.Min(.1,(now-last).TotalSeconds));last=now;
   shown+=(target-shown)*(1-Math.Exp(-dt/.13));phase=(phase+dt/1.65)%1;
   if(Math.Abs(target-shown)<.2)shown=target;
   InvalidateVisual();if(shown==target&&(target==0||target==100))timer.Stop();
  }
  protected override void OnRender(DrawingContext dc){
   base.OnRender(dc);double w=ActualWidth,h=ActualHeight;
   if(w<=0||h<=0)return;double r=h/2;
   var track=GetValue(TrackBrushProperty) as Brush??Brushes.DimGray;
   var fill=GetValue(FillBrushProperty) as Brush??Brushes.Gold;
   dc.DrawRoundedRectangle(track,null,new Rect(0,0,w,h),r,r);
   double end=w*shown/100;if(end<=0)return;
   var rect=new Rect(0,0,end,h);
   dc.PushClip(new RectangleGeometry(rect,r,r));dc.DrawRectangle(fill,null,rect);
   if(target>0&&target<100){
    double span=Math.Min(110,Math.Max(24,end*.4)),x=-span+(end+span)*phase;
    var glow=new LinearGradientBrush{StartPoint=new Point(0,.5),EndPoint=new Point(1,.5)};
    glow.GradientStops.Add(new GradientStop(Color.FromArgb(0,255,255,255),0));glow.GradientStops.Add(new GradientStop(Color.FromArgb(105,255,255,255),.5));glow.GradientStops.Add(new GradientStop(Color.FromArgb(0,255,255,255),1));
    dc.DrawRectangle(glow,null,new Rect(x,0,span,h));
   }
   dc.Pop();
  }
 }
 // HSV wheel: hue is the angle (red at the top), saturation is the radius.
 public sealed class AccentWheel:FrameworkElement {
  const int Pixels=256;
  static System.Windows.Media.Imaging.BitmapSource image;
  public double Hue{get;private set;}
  public double Saturation{get;private set;}
  public double Value{get;private set;}
  public event Action Changed;
  public AccentWheel(){Width=216;Height=216;Focusable=true;Cursor=Cursors.Hand;HorizontalAlignment=HorizontalAlignment.Center;Value=1;}
  static double Clamp(double x){return Math.Max(0,Math.Min(1,x));}
  public static Color Hsv(double h,double s,double v){
   h=(h%360+360)%360;s=Clamp(s);v=Clamp(v);
   double c=v*s,x=c*(1-Math.Abs((h/60)%2-1)),m=v-c,r=0,g=0,b=0;
   if(h<60){r=c;g=x;}else if(h<120){r=x;g=c;}else if(h<180){g=c;b=x;}
   else if(h<240){g=x;b=c;}else if(h<300){r=x;b=c;}else{r=c;b=x;}
   return Color.FromRgb((byte)Math.Round((r+m)*255),(byte)Math.Round((g+m)*255),(byte)Math.Round((b+m)*255));
  }
  public Color SelectedColor{get{return Hsv(Hue,Saturation,Value);}}
  public void SetColor(Color color){
   double r=color.R/255.0,g=color.G/255.0,b=color.B/255.0;
   double max=Math.Max(r,Math.Max(g,b)),min=Math.Min(r,Math.Min(g,b)),d=max-min;
   Value=max;Saturation=max<=0?0:d/max;
   if(d>0){Hue=60*(max==r?(g-b)/d:max==g?2+(b-r)/d:4+(r-g)/d);Hue=(Hue+360)%360;}
   InvalidateVisual();
  }
  public void Adjust(double saturation,double value){Saturation=Clamp(saturation);Value=Clamp(value);Notify();}
  void Notify(){InvalidateVisual();var handler=Changed;if(handler!=null)handler();}
  static System.Windows.Media.Imaging.BitmapSource WheelImage(){
   if(image!=null)return image;
   var pixels=new byte[Pixels*Pixels*4];double radius=Pixels/2.0;
   for(int y=0;y<Pixels;y++)for(int x=0;x<Pixels;x++){
    double dx=x+.5-radius,dy=y+.5-radius,dist=Math.Sqrt(dx*dx+dy*dy);
    if(dist>radius+.5)continue;
    var c=Hsv(Math.Atan2(dx,-dy)*180/Math.PI,dist/radius,1);
    int i=(y*Pixels+x)*4;pixels[i]=c.B;pixels[i+1]=c.G;pixels[i+2]=c.R;pixels[i+3]=(byte)Math.Round(255*Clamp(radius+.5-dist));
   }
   image=System.Windows.Media.Imaging.BitmapSource.Create(Pixels,Pixels,96,96,PixelFormats.Bgra32,null,pixels,Pixels*4);image.Freeze();return image;
  }
  protected override void OnRender(DrawingContext dc){
   base.OnRender(dc);double radius=Math.Min(ActualWidth,ActualHeight)/2-5;
   if(radius<=0)return;var center=new Point(ActualWidth/2,ActualHeight/2);
   dc.DrawImage(WheelImage(),new Rect(center.X-radius,center.Y-radius,2*radius,2*radius));
   double angle=Hue*Math.PI/180;var marker=new Point(center.X+Math.Sin(angle)*radius*Saturation,center.Y-Math.Cos(angle)*radius*Saturation);
   dc.DrawEllipse(new SolidColorBrush(SelectedColor),new Pen(Brushes.Black,3),marker,7,7);
   dc.DrawEllipse(null,new Pen(Brushes.White,1.5),marker,7,7);
  }
  void Update(Point point){
   double x=point.X-ActualWidth/2,y=point.Y-ActualHeight/2,radius=Math.Min(ActualWidth,ActualHeight)/2-5;
   if(radius<=0)return;
   double distance=Math.Sqrt(x*x+y*y);Saturation=Clamp(distance/radius);
   if(distance>.01)Hue=(Math.Atan2(x,-y)*180/Math.PI+360)%360;
   Notify();
  }
  protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e){base.OnMouseLeftButtonDown(e);Focus();if(CaptureMouse()){Update(e.GetPosition(this));e.Handled=true;}}
  protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(IsMouseCaptured&&e.LeftButton==MouseButtonState.Pressed){Update(e.GetPosition(this));e.Handled=true;}}
  protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e){base.OnMouseLeftButtonUp(e);if(IsMouseCaptured){Update(e.GetPosition(this));ReleaseMouseCapture();e.Handled=true;}}
 }
 public class Ui:Window {
  public static Stream Resource(string key){return Assembly.GetExecutingAssembly().GetManifestResourceStream(key);}
  public static Brush Paint(string s){return (Brush)new BrushConverter().ConvertFromString(s);}
  static readonly string appearance=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ComprClip","appearance.ini");
  static readonly List<WeakReference> windows=new List<WeakReference>();
  public static int ThemeMode{get;private set;}
  public static string Accent{get;private set;}
  static Ui(){
   Accent="Windows";
   try{
    if(File.Exists(appearance)){
     var lines=File.ReadAllLines(appearance);int mode;
     if(lines.Length>=1&&int.TryParse(lines[0],out mode)&&mode>=0&&mode<=2)ThemeMode=mode;
     if(lines.Length>=2&&ValidAccent(lines[1]))Accent=lines[1];
    }
   }catch{}
   SystemEvents.UserPreferenceChanged+=(s,e)=>RefreshWindows();
   SystemParameters.StaticPropertyChanged+=(s,e)=>RefreshWindows();
  }
  static bool ValidAccent(string value){return value=="Windows"||(value!=null&&System.Text.RegularExpressions.Regex.IsMatch(value,"^#[0-9A-Fa-f]{6}$"));}
  public static void SetAppearance(int mode,string accent){
   if(mode<0||mode>2||!ValidAccent(accent))throw new ArgumentException("Неверная палитра");
   Directory.CreateDirectory(Path.GetDirectoryName(appearance));
   File.WriteAllLines(appearance,new[]{mode.ToString(),accent});
   PreviewAppearance(mode,accent);
  }
  public static void PreviewAppearance(int mode,string accent){
   if(mode<0||mode>2||!ValidAccent(accent))throw new ArgumentException("Неверная палитра");
   if(ThemeMode==mode&&Accent==accent)return;
   ThemeMode=mode;Accent=accent;RefreshWindows();
  }
  static void RefreshWindows(){
   var ui=Application.Current;
   if(ui==null)return;
   if(!ui.Dispatcher.CheckAccess()){ui.Dispatcher.BeginInvoke(new Action(RefreshWindows));return;}
   for(int i=windows.Count-1;i>=0;i--){
    var w=windows[i].Target as Ui;
    if(w==null)windows.RemoveAt(i);else w.ApplyPalette();
   }
  }
  static bool Light(){
   if(ThemeMode!=0)return ThemeMode==2;
   try{using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")){
    return key!=null&&Convert.ToInt32(key.GetValue("AppsUseLightTheme",0))!=0;
   }}catch{return false;}
  }
  public static Color AccentColor(string value){
   if(value!="Windows"&&ValidAccent(value))return (Color)ColorConverter.ConvertFromString(value);
   var color=SystemParameters.WindowGlassColor;
   try{using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM")){
    if(key!=null){var v=key.GetValue("AccentColor");if(v is int){uint abgr=unchecked((uint)(int)v);return Color.FromRgb((byte)abgr,(byte)(abgr>>8),(byte)(abgr>>16));}}
   }}catch{}
   return Color.FromRgb(color.R,color.G,color.B);
  }
  static Color Blend(Color a,Color b,double f){return Color.FromRgb((byte)(a.R+(b.R-a.R)*f),(byte)(a.G+(b.G-a.G)*f),(byte)(a.B+(b.B-a.B)*f));}
  static double Lum(Color c){
   Func<byte,double> linear=x=>{double s=x/255.0;return s<=.04045?s/12.92:Math.Pow((s+.055)/1.055,2.4);};
   return .2126*linear(c.R)+.7152*linear(c.G)+.0722*linear(c.B);
  }
  void ApplyPalette(){
   bool light=Light();Color accent=AccentColor(Accent);
   Color bg=light?Color.FromRgb(244,244,248):Color.FromRgb(20,21,28);
   Color fg=light?Color.FromRgb(23,25,32):Color.FromRgb(245,245,249);
   Color card=light?Colors.White:Color.FromRgb(34,35,44);
   Color soft=Blend(card,fg,light?.07:.085);
   Color strong=accent;
   double ratio=(Math.Max(Lum(accent),Lum(bg))+.05)/(Math.Min(Lum(accent),Lum(bg))+.05);
   if(ratio<3){for(double t=.1;t<=1;t+=.1){strong=Blend(accent,fg,t);if((Math.Max(Lum(strong),Lum(bg))+.05)/(Math.Min(Lum(strong),Lum(bg))+.05)>=3)break;}}
   Action<string,Color> put=(key,c)=>Resources[key]=new SolidColorBrush(c);
   put("base",bg);put("fg",fg);put("muted",Blend(bg,fg,.66));put("card",card);
   put("surface",Blend(bg,card,.7));put("button",soft);put("hover",Blend(card,fg,.13));put("line",Blend(card,fg,.15));
   put("selection",Blend(card,strong,light?.22:.30));put("gold",strong);put("onAccent",Lum(strong)>.179?Colors.Black:Colors.White);
   put("thumb",light?Colors.White:Color.FromRgb(245,245,248));put("scroll",Blend(card,fg,.4));
   put("danger",light?Color.FromRgb(165,30,40):Color.FromRgb(255,155,150));
  }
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
   ApplyPalette();windows.Add(new WeakReference(this));SetResourceReference(BackgroundProperty,"base");SetResourceReference(ForegroundProperty,"fg");FontFamily=new FontFamily("Segoe UI");FontSize=14;
   Icon=System.Windows.Media.Imaging.BitmapFrame.Create(Resource("Icon"),System.Windows.Media.Imaging.BitmapCreateOptions.None,System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
   WindowStartupLocation=WindowStartupLocation.CenterScreen;WindowStyle=WindowStyle.None;
   WindowChrome.SetWindowChrome(this,new WindowChrome {CaptionHeight=0,ResizeBorderThickness=new Thickness(6),GlassFrameThickness=new Thickness(0),CornerRadius=new CornerRadius(0)});
   Loaded+=(s,e)=>BeginAnimation(OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(230)));
  }
  protected static void Follow(Slider slider,Action<bool> drag=null){
   bool held=false;
   Action<Point> update=pos=>{
    double f=(pos.X-8)/Math.Max(1,slider.ActualWidth-16);
    double v=slider.Minimum+Math.Max(0,Math.Min(1,f))*(slider.Maximum-slider.Minimum);
    slider.Value=slider.IsSnapToTickEnabled?Math.Round(v):v;
   };
   Action finish=()=>{
    if(!held)return;held=false;if(drag!=null)drag(false);
   };
   slider.AddHandler(Mouse.PreviewMouseDownEvent,new MouseButtonEventHandler((s,e)=>{
    if(e.ChangedButton!=MouseButton.Left||!slider.IsEnabled)return;
    e.Handled=true;slider.Focus();
    if(Mouse.Capture(slider,CaptureMode.Element)){held=true;if(drag!=null)drag(true);update(e.GetPosition(slider));}
   }),true);
   slider.AddHandler(Mouse.PreviewMouseMoveEvent,new MouseEventHandler((s,e)=>{
    if(held&&slider.IsMouseCaptured&&e.LeftButton==MouseButtonState.Pressed){e.Handled=true;update(e.GetPosition(slider));}
   }),true);
   slider.AddHandler(Mouse.PreviewMouseUpEvent,new MouseButtonEventHandler((s,e)=>{
    if(held&&e.ChangedButton==MouseButton.Left){e.Handled=true;update(e.GetPosition(slider));finish();slider.ReleaseMouseCapture();}
   }),true);
   slider.LostMouseCapture+=(s,e)=>finish();
  }
  public Button Btn(string label,Action action,bool prime=false){
   var b=new Button{Content=label};if(prime){b.SetResourceReference(Button.BackgroundProperty,"gold");b.SetResourceReference(Button.ForegroundProperty,"onAccent");}
   b.Click+=(s,e)=>action();return b;
  }
  protected static void DropLabel(Button button,string text){
   var line=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
   line.Children.Add(new TextBlock{Text=text,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis});
   line.Children.Add(new TextBlock{Text="\uE70D",FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=14,FontWeight=FontWeights.Normal,Margin=new Thickness(9,0,0,0),VerticalAlignment=VerticalAlignment.Center});
   button.Content=line;
  }
  // Popup dismissal is triggered on mouse-down. Consume that same anchor
  // press so its later Button.Click cannot immediately open the popup again.
  protected static void BindDropDown(Button button,Func<ContextMenu> factory){
   ContextMenu open=null;
   DateTime dismissed=DateTime.MinValue;
   bool skip=false;
   Func<bool> over=()=>{
    try{var p=System.Windows.Forms.Cursor.Position;var v=button.PointFromScreen(new Point(p.X,p.Y));
     return v.X>=0&&v.Y>=0&&v.X<=button.ActualWidth&&v.Y<=button.ActualHeight;
    }catch{return false;}
   };
   button.PreviewMouseLeftButtonDown+=(s,e)=>{
    skip=false;
    if(open!=null&&open.IsOpen){skip=true;open.IsOpen=false;e.Handled=true;}
    else if((DateTime.UtcNow-dismissed).TotalMilliseconds<180){skip=true;e.Handled=true;}
   };
   button.Click+=(s,e)=>{
    if(skip){skip=false;return;}
    if(open!=null&&open.IsOpen){open.IsOpen=false;return;}
    if((DateTime.UtcNow-dismissed).TotalMilliseconds<220&&over())return;
    var menu=factory();if(menu==null)return;
    open=menu;menu.PlacementTarget=button;menu.StaysOpen=false;
    RoutedEventHandler onClosed=null;onClosed=(a,b)=>{menu.Closed-=onClosed;if(Mouse.LeftButton==MouseButtonState.Pressed&&over())dismissed=DateTime.UtcNow;if(open==menu)open=null;};menu.Closed+=onClosed;
    menu.IsOpen=true;
   };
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
