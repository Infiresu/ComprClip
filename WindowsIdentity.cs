using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace GameClips {
 // The application and its installed Start menu shortcut use one stable ID,
 // independent of versions or the paths/names of FFmpeg worker processes.
 public static class WindowsIdentity {
  public const string AppId="Infiresu.ComprClip";
  [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern int SetCurrentProcessExplicitAppUserModelID(string id);
  [DllImport("shell32.dll")] static extern int GetCurrentProcessExplicitAppUserModelID(out IntPtr id);
  public static void Initialize(){Marshal.ThrowExceptionForHR(SetCurrentProcessExplicitAppUserModelID(AppId));}
  public static string Current(){
   IntPtr value;Marshal.ThrowExceptionForHR(GetCurrentProcessExplicitAppUserModelID(out value));
   try{return Marshal.PtrToStringUni(value);}finally{Marshal.FreeCoTaskMem(value);}
  }
  [StructLayout(LayoutKind.Sequential,Pack=4)] struct PropertyKey {public Guid Format;public uint Id;}
  // PROPVARIANT: four shorts + its union, which is 16 bytes on x64.
  [StructLayout(LayoutKind.Sequential)] struct PropertyValue {public ushort Type,R1,R2,R3;public IntPtr Pointer,Padding;}
  [ComImport,Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IPropertyStore {
   [PreserveSig] int GetCount(out uint count);
   [PreserveSig] int GetAt(uint index,out PropertyKey key);
   [PreserveSig] int GetValue(ref PropertyKey key,out PropertyValue value);
   [PreserveSig] int SetValue(ref PropertyKey key,ref PropertyValue value);
   [PreserveSig] int Commit();
  }
  public static void SetShortcutId(string link){
   object shellLink=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046")));
   try{
    var file=(IPersistFile)shellLink;file.Load(link,2);
    var store=(IPropertyStore)shellLink;
    var key=new PropertyKey{Format=new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),Id=5};
    var value=new PropertyValue{Type=31,Pointer=Marshal.StringToCoTaskMemUni(AppId)};
    try{Marshal.ThrowExceptionForHR(store.SetValue(ref key,ref value));Marshal.ThrowExceptionForHR(store.Commit());file.Save(link,true);}
    finally{Marshal.FreeCoTaskMem(value.Pointer);}
   }finally{Marshal.FinalReleaseComObject(shellLink);}
  }
 }
}
