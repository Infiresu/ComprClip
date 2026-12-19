using System;
using System.Windows;
using System.Windows.Interop;
using System.Runtime.InteropServices;
class CaptionTest {
 [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr wp,IntPtr lp);
 internal static void Verify(Window w){
  Point screen=w.PointToScreen(new Point(200,24));
  int lp=(unchecked((int)screen.X)&0xffff)|((unchecked((int)screen.Y)&0xffff)<<16);
  IntPtr caption=SendMessage(new WindowInteropHelper(w).Handle,0x84,IntPtr.Zero,new IntPtr(lp));
  if(caption.ToInt64()!=2)throw new Exception("Native title bar is not draggable; WM_NCHITTEST="+caption);
  Console.WriteLine("Passed: native title hit test (HTCAPTION) for "+w.Title);
 }
}
