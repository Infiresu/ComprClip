using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace GameClips {
 public sealed class CropViewport {
  public const double MaxZoom=2.5;
  public double Zoom{get;private set;}
  public double X{get;private set;}
  public double Y{get;private set;}
  public CropViewport(){Zoom=1;}
  static double Clamp(double x,double low,double high){return Math.Max(low,Math.Min(high,x));}
  void Limit(){double max=1-1/Zoom;X=Clamp(X,0,max);Y=Clamp(Y,0,max);}
  public void ZoomAt(double level,double x,double y){
   x=Clamp(x,0,1);y=Clamp(y,0,1);level=Clamp(level,1,MaxZoom);
   X+=x/Zoom-x/level;Y+=y/Zoom-y/level;Zoom=level;Limit();
  }
  public void Pan(double dx,double dy){X-=dx/Zoom;Y-=dy/Zoom;Limit();}
  // The native renderer is scaled as a whole; the parent HWND clips it.
  public System.Drawing.Rectangle SurfaceBounds(int width,int height){
   int w=Math.Max(width,(int)Math.Round(width*Zoom)),h=Math.Max(height,(int)Math.Round(height*Zoom));
   int x=Math.Max(width-w,Math.Min(0,-(int)Math.Round(X*w))),y=Math.Max(height-h,Math.Min(0,-(int)Math.Round(Y*h)));
   return new System.Drawing.Rectangle(x,y,w,h);
  }
  public string Geometry(uint width,uint height){
   if(Zoom<=1||width<2||height<2)return "";
   int w=Math.Max(2,((int)(width/Zoom)/2)*2),h=Math.Max(2,((int)(height/Zoom)/2)*2);
   int x=Math.Max(0,Math.Min((int)width-w,((int)Math.Round(X*width)/2)*2));
   int y=Math.Max(0,Math.Min((int)height-h,((int)Math.Round(Y*height)/2)*2));
   return w+"x"+h+"+"+x+"+"+y;
  }
 }
 // Shared clip timeline: two trim handles plus an independent playback head.
 public sealed class TrimTimeline:FrameworkElement {
  public double Total{get;private set;}
  public double Start{get;private set;}
  public double End{get;private set;}
  public double Position{get;private set;}
  public event Action<int,double,bool> Dragged;
  int active=-1;
  const double Pad=14;
  public TrimTimeline(){Height=46;Focusable=true;Cursor=Cursors.Hand;SnapsToDevicePixels=true;}
  static double Clamp(double v,double min,double max){return Math.Max(min,Math.Min(max,v));}
  public void Reset(double total,double position){Total=Math.Max(1,total);Start=0;End=Total;SetPosition(position);}
  public void SetPosition(double position){Position=Clamp(position,0,Total);InvalidateVisual();}
  public void SetBoundary(bool start,double value){
   double gap=Math.Min(100,Total);
   if(start)Start=Clamp(value,0,Math.Max(0,End-gap));else End=Clamp(value,Math.Min(Total,Start+gap),Total);
   InvalidateVisual();
  }
  double X(double value){return Pad+Math.Max(0,ActualWidth-2*Pad)*value/Math.Max(1,Total);}
  double Value(double x){return Clamp((x-Pad)/Math.Max(1,ActualWidth-2*Pad),0,1)*Total;}
  Brush Brush(string key,Brush fallback){return TryFindResource(key) as Brush??fallback;}
  protected override void OnRender(DrawingContext dc){
   base.OnRender(dc);
   var accent=Brush("gold",Brushes.MediumPurple);var line=Brush("line",Brushes.Gray);var fg=Brush("fg",Brushes.White);var contrast=Brush("onAccent",Brushes.Black);
   double y=Height/2, a=X(Start),b=X(End),p=X(Position);
   dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,ActualWidth,ActualHeight));
   dc.DrawRoundedRectangle(line,null,new Rect(Pad,y-3,Math.Max(1,ActualWidth-2*Pad),6),3,3);
   dc.DrawRoundedRectangle(accent,null,new Rect(a,y-3,Math.Max(1,b-a),6),3,3);
   foreach(double x in new[]{a,b}){
    dc.DrawRoundedRectangle(accent,null,new Rect(x-7,y-13,14,26),5,5);
    dc.DrawRoundedRectangle(contrast,null,new Rect(x-1,y-6,2,12),1,1);
   }
   dc.DrawLine(new Pen(fg,1.5),new Point(p,3),new Point(p,y+16));
   dc.DrawEllipse(fg,null,new Point(p,5),4,4);
  }
  protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e){
   base.OnMouseLeftButtonDown(e);if(!IsEnabled||Total<=0)return;
   double x=e.GetPosition(this).X,da=Math.Abs(x-X(Start)),db=Math.Abs(x-X(End));
   active=Math.Min(da,db)<=15?(da<=db?0:1):2;Focus();
   if(CaptureMouse()){Update(x,false);e.Handled=true;}else active=-1;
  }
  protected override void OnMouseMove(MouseEventArgs e){
   base.OnMouseMove(e);double x=e.GetPosition(this).X;
   Cursor=active==0||active==1||Math.Min(Math.Abs(x-X(Start)),Math.Abs(x-X(End)))<=15?Cursors.SizeWE:Cursors.Hand;
   if(active>=0&&IsMouseCaptured&&e.LeftButton==MouseButtonState.Pressed){Update(x,false);e.Handled=true;}
  }
  protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e){
   base.OnMouseLeftButtonUp(e);if(active<0)return;Update(e.GetPosition(this).X,true);active=-1;ReleaseMouseCapture();e.Handled=true;
  }
  protected override void OnLostMouseCapture(MouseEventArgs e){
   base.OnLostMouseCapture(e);if(active>=0){int k=active;active=-1;var action=Dragged;if(action!=null)action(k,k==0?Start:k==1?End:Position,true);}
  }
  void Update(double x,bool final){
   double v=Value(x);
   if(active==0){SetBoundary(true,v);v=Start;SetPosition(v);}
   else if(active==1){SetBoundary(false,v);v=End;SetPosition(v);}
   else SetPosition(v);
   var action=Dragged;if(action!=null)action(active,v,final);
  }
 }
}
