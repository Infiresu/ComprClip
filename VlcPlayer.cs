using System;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.ComponentModel;

namespace GameClips {
 public sealed class VlcPlayer:IDisposable {
  const string Dll="libvlc.dll";
  const CallingConvention Call=CallingConvention.Cdecl;
  [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr LoadLibraryEx(string name,IntPtr file,uint flags);
  [DllImport(Dll,CallingConvention=Call)] static extern IntPtr libvlc_new(int argc,IntPtr argv);
  [DllImport(Dll,CallingConvention=Call)] static extern void libvlc_retain(IntPtr instance);
  [DllImport(Dll,CallingConvention=Call)] static extern void libvlc_media_add_option(IntPtr media,IntPtr option);
  [DllImport(Dll,CallingConvention=Call)] static extern void libvlc_release(IntPtr instance);
  [DllImport(Dll,CallingConvention=Call)] static extern IntPtr libvlc_media_new_path(IntPtr instance,IntPtr path);
  [DllImport(Dll,CallingConvention=Call)] static extern void libvlc_media_release(IntPtr media);
  [DllImport(Dll,CallingConvention=Call)] static extern IntPtr libvlc_media_player_new_from_media(IntPtr media);
  [DllImport(Dll,CallingConvention=Call)] static extern void libvlc_media_player_release(IntPtr player);
  [DllImport(Dll,CallingConvention=Call)] static extern void libvlc_media_player_set_hwnd(IntPtr player,IntPtr hwnd);
  [DllImport(Dll,CallingConvention=Call)] static extern void libvlc_video_set_mouse_input(IntPtr player,uint enable);
  [DllImport(Dll,CallingConvention=Call)] static extern void libvlc_video_set_crop_geometry(IntPtr player,IntPtr geometry);
  [DllImport(Dll,CallingConvention=Call)] static extern int libvlc_video_get_size(IntPtr player,uint output,out uint width,out uint height);
  [DllImport(Dll,CallingConvention=Call)] static extern void libvlc_video_set_key_input(IntPtr player,uint enable);
  [DllImport(Dll,CallingConvention=Call)] static extern int libvlc_media_player_play(IntPtr player);
  [DllImport(Dll,CallingConvention=Call)] static extern void libvlc_media_player_set_pause(IntPtr player,int pause);
  [DllImport(Dll,CallingConvention=Call)] static extern void libvlc_media_player_stop(IntPtr player);
  [DllImport(Dll,CallingConvention=Call)] static extern int libvlc_media_player_get_state(IntPtr player);
  [DllImport(Dll,CallingConvention=Call)] static extern long libvlc_media_player_get_length(IntPtr player);
  [DllImport(Dll,CallingConvention=Call)] static extern long libvlc_media_player_get_time(IntPtr player);
  [DllImport(Dll,CallingConvention=Call)] static extern void libvlc_media_player_set_time(IntPtr player,long time);
  [DllImport(Dll,CallingConvention=Call)] static extern int libvlc_media_player_set_rate(IntPtr player,float rate);
  [DllImport(Dll,CallingConvention=Call)] static extern int libvlc_media_player_is_seekable(IntPtr player);
  [DllImport(Dll,CallingConvention=Call)] static extern int libvlc_audio_set_volume(IntPtr player,int volume);
  [DllImport(Dll,CallingConvention=Call)] static extern int libvlc_audio_get_volume(IntPtr player);
  [DllImport(Dll,CallingConvention=Call)] static extern void libvlc_audio_set_mute(IntPtr player,int mute);
  [DllImport(Dll,CallingConvention=Call)] static extern int libvlc_audio_get_track(IntPtr player);
  [DllImport(Dll,CallingConvention=Call)] static extern int libvlc_audio_set_track(IntPtr player,int track);
  [DllImport(Dll,CallingConvention=Call)] static extern IntPtr libvlc_audio_get_track_description(IntPtr player);
  [DllImport(Dll,CallingConvention=Call)] static extern void libvlc_track_description_list_release(IntPtr list);
  [StructLayout(LayoutKind.Sequential)] struct TrackDescription {public int Id;public IntPtr Name,Next;}
  public sealed class Track {public int Id;public string Name;public override string ToString(){return Name;}}
  IntPtr instance,player;
  uint sourceWidth,sourceHeight;
  static readonly object gate=new object();
  static bool loaded;
  static void Load(){
   lock(gate){
    if(loaded)return;
    string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"bin","vlc");
    if(!File.Exists(Path.Combine(folder,"libvlc.dll"))||!Directory.Exists(Path.Combine(folder,"plugins")))
     throw new FileNotFoundException("Компоненты проигрывателя отсутствуют. Переустановите ComprClip из полного установщика.");
    Environment.SetEnvironmentVariable("VLC_PLUGIN_PATH",Path.Combine(folder,"plugins"),EnvironmentVariableTarget.Process);
    foreach(var name in new[]{"libvlccore.dll","libvlc.dll"})
     if(LoadLibraryEx(Path.Combine(folder,name),IntPtr.Zero,0x00000100|0x00001000)==IntPtr.Zero)
      throw new Win32Exception(Marshal.GetLastWin32Error(),"Не удалось загрузить "+name);
    loaded=true;
   }
  }
  static IntPtr Utf8(string s){
   byte[] bytes=Encoding.UTF8.GetBytes(s+"\0");var p=Marshal.AllocHGlobal(bytes.Length);Marshal.Copy(bytes,0,p,bytes.Length);return p;
  }
  static string ReadUtf8(IntPtr p){
   if(p==IntPtr.Zero)return "";
   int len=0;while(len<4096&&Marshal.ReadByte(p,len)!=0)len++;
   byte[] bytes=new byte[len];Marshal.Copy(p,bytes,0,len);return Encoding.UTF8.GetString(bytes);
  }
  static IntPtr CreateInstance(bool dummy){
   var options=new List<string>{"--ignore-config","--no-video-title-show","--no-osd","--no-sub-autodetect-file"};
   if(dummy)options.AddRange(new[]{"--vout=dummy","--aout=dummy","--avcodec-hw=none"});
   var ptrs=new List<IntPtr>();IntPtr argv=IntPtr.Zero;
   try{
    foreach(var opt in options)ptrs.Add(Utf8(opt));
    argv=Marshal.AllocHGlobal(ptrs.Count*IntPtr.Size);Marshal.Copy(ptrs.ToArray(),0,argv,ptrs.Count);
    return libvlc_new(ptrs.Count,argv);
   }finally{if(argv!=IntPtr.Zero)Marshal.FreeHGlobal(argv);foreach(var p in ptrs)Marshal.FreeHGlobal(p);}
  }
  public VlcPlayer(string path,IntPtr hwnd,bool dummy=false,bool audioOnly=false,int ordinal=-1,VlcPlayer shared=null,int trackId=-1){
   Load();
   try{
    instance=shared==null?CreateInstance(dummy):shared.instance;
    if(shared!=null&&instance!=IntPtr.Zero)libvlc_retain(instance);if(instance==IntPtr.Zero)throw new IOException("Не удалось запустить проигрыватель.");
    IntPtr pp=Utf8(Path.GetFullPath(path)),media=IntPtr.Zero;
    try{media=libvlc_media_new_path(instance,pp);if(media==IntPtr.Zero)throw new IOException("Не удалось открыть видео.");
     if(audioOnly){Option(media,":no-video");Option(media,":audio");}
     if(trackId>=0)Option(media,":audio-track-id="+trackId);
     else if(ordinal>=0)Option(media,":audio-track="+ordinal);
     if(dummy)Option(media,":avcodec-hw=none");
     player=libvlc_media_player_new_from_media(media);if(player==IntPtr.Zero)throw new IOException("Не удалось создать проигрыватель.");
    }finally{Marshal.FreeHGlobal(pp);if(media!=IntPtr.Zero)libvlc_media_release(media);}
    if(hwnd!=IntPtr.Zero)libvlc_media_player_set_hwnd(player,hwnd);
    libvlc_video_set_mouse_input(player,0);libvlc_video_set_key_input(player,0);
   }catch{Dispose();throw;}
  }
  static void Option(IntPtr media,string value){var ptr=Utf8(value);try{libvlc_media_add_option(media,ptr);}finally{Marshal.FreeHGlobal(ptr);}}
  public int State{get{return libvlc_media_player_get_state(player);}}
  public long Duration{get{return libvlc_media_player_get_length(player);}}
  public long Time{get{return libvlc_media_player_get_time(player);}}
  public bool Seekable{get{return libvlc_media_player_is_seekable(player)!=0;}}
  public int AudioTrack{get{return libvlc_audio_get_track(player);}}
  public int Volume{get{return libvlc_audio_get_volume(player);}}
  public void Play(){if(libvlc_media_player_play(player)!=0)throw new IOException("Не удалось воспроизвести видео.");}
  public void Pause(bool pause){libvlc_media_player_set_pause(player,pause?1:0);}
  public void Stop(){libvlc_media_player_stop(player);sourceWidth=sourceHeight=0;}
  public void Seek(long time){if(Seekable)libvlc_media_player_set_time(player,Math.Max(0,time));}
  public bool SetRate(double rate){return libvlc_media_player_set_rate(player,(float)rate)==0;}
  public void SetVolume(int volume){volume=Math.Max(0,Math.Min(100,volume));libvlc_audio_set_volume(player,volume);}
  public void Mute(bool mute){libvlc_audio_set_mute(player,mute?1:0);}
  public bool SetTrack(int id){return libvlc_audio_set_track(player,id)==0;}
  public List<Track> Tracks(){
   var list=new List<Track>();var first=libvlc_audio_get_track_description(player);
   try{
    var p=first;int index=0;
    while(p!=IntPtr.Zero&&index<256){
     var t=(TrackDescription)Marshal.PtrToStructure(p,typeof(TrackDescription));string name=ReadUtf8(t.Name);
     if(t.Id<0)name="Без звука";else{index++;name="Дорожка "+index+(String.IsNullOrWhiteSpace(name)?"":" — "+name);}
     list.Add(new Track{Id=t.Id,Name=name});p=t.Next;
    }
   }finally{if(first!=IntPtr.Zero)libvlc_track_description_list_release(first);}
   return list;
  }
  public bool Zoom(CropViewport crop){
   if(sourceWidth==0||sourceHeight==0){
    if(libvlc_video_get_size(player,0,out sourceWidth,out sourceHeight)!=0||sourceWidth==0||sourceHeight==0)return false;
   }
   var p=Utf8(crop.Geometry(sourceWidth,sourceHeight));
   try{libvlc_video_set_crop_geometry(player,p);}finally{Marshal.FreeHGlobal(p);}return true;
  }
  public void Dispose(){
   if(player!=IntPtr.Zero){libvlc_media_player_stop(player);libvlc_media_player_release(player);player=IntPtr.Zero;}
   if(instance!=IntPtr.Zero){libvlc_release(instance);instance=IntPtr.Zero;}
  }
 }
}
