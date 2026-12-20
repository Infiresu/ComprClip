using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace GameClips {
 // Shared between the UI and one processing attempt. No codec parameters are
 // stored here. A mixed-mode job is excluded from speed-specific ETA training.
 public sealed class LivePerformance {
  int mode,mixed,active,applied=-1;
  public LivePerformance(WorkMode initial){mode=(int)initial;}
  public WorkMode Mode{get{return (WorkMode)Volatile.Read(ref mode);}}
  public bool Mixed{get{return Volatile.Read(ref mixed)!=0;}}
  public bool PacingActive{get{return Volatile.Read(ref active)!=0;}}
  public int AppliedGroup{get{return Volatile.Read(ref applied);}}
  public bool Switching{get{return PacingActive&&AppliedGroup!=PerformancePolicy.SpeedGroup(Mode);}}
  public void SetMode(WorkMode next){
   int previous=Interlocked.Exchange(ref mode,(int)next);
   if(PerformancePolicy.SpeedGroup((WorkMode)previous)!=PerformancePolicy.SpeedGroup(next))Interlocked.Exchange(ref mixed,1);
  }
  internal void Begin(WorkMode initial){Acknowledge(initial);Interlocked.Exchange(ref active,1);}
  internal void Acknowledge(WorkMode value){Interlocked.Exchange(ref applied,PerformancePolicy.SpeedGroup(value));}
  internal void MarkUnknown(){Interlocked.Exchange(ref applied,-1);}
  internal void End(){Interlocked.Exchange(ref active,0);}
 }

 // Minimal ZMTP 3.0 NULL/REQ transport for FFmpeg's local zmq filter.
 // RFC 23 (ZMTP) and RFC 28 (REQ/REP). No external dependency, shell, or
 // remotely reachable listener. We only send fixed numeric speed commands.
 sealed class LocalZmtp:IDisposable {
  readonly TcpClient client;
  readonly NetworkStream stream;
  static readonly byte[] Ready={5,82,69,65,68,89,11,83,111,99,107,101,116,45,84,121,112,101,0,0,0,3,82,69,81};
  public LocalZmtp(int port){
   client=new TcpClient(AddressFamily.InterNetwork);
   try{
    client.NoDelay=true;client.ReceiveTimeout=600;client.SendTimeout=600;
    var connect=client.BeginConnect(IPAddress.Loopback,port,null,null);
    using(var handle=connect.AsyncWaitHandle){if(!handle.WaitOne(250))throw new IOException("Ожидание локального FFmpeg");client.EndConnect(connect);}
    stream=client.GetStream();
    var greeting=new byte[64];greeting[0]=255;greeting[8]=1;greeting[9]=127;greeting[10]=3;
    Array.Copy(Encoding.ASCII.GetBytes("NULL"),0,greeting,12,4);
    stream.Write(greeting,0,greeting.Length);
    var peer=ReadExact(64);
    if(peer[0]!=255||peer[9]!=127||peer[10]!=3||Encoding.ASCII.GetString(peer,12,4)!="NULL")throw new IOException("Несовместимый локальный протокол FFmpeg");
    SendFrame(4,Ready);
    byte flags;var remote=ReadFrame(out flags);
    if((flags&4)==0||remote.Length<6||remote[0]!=5||Encoding.ASCII.GetString(remote,1,5)!="READY")throw new IOException("FFmpeg не подтвердил локальное соединение");
   }catch{client.Close();throw;}
  }
  byte[] ReadExact(int size){
   var bytes=new byte[size];int at=0;
   while(at<size){int n=stream.Read(bytes,at,size-at);if(n==0)throw new EndOfStreamException();at+=n;}
   return bytes;
  }
  byte[] ReadFrame(out byte flags){
   var header=ReadExact(2);flags=header[0];ulong size=header[1];
   if((flags&2)!=0)foreach(byte b in ReadExact(7))size=(size<<8)|b;
   if(size>65536)throw new IOException("Слишком длинный ответ локального FFmpeg");
   return ReadExact((int)size);
  }
  void SendFrame(byte flags,byte[] content){
   if(content.Length>255)throw new ArgumentException("Слишком длинная команда");
   var frame=new byte[2+content.Length];frame[0]=flags;frame[1]=(byte)content.Length;
   Buffer.BlockCopy(content,0,frame,2,content.Length);stream.Write(frame,0,frame.Length);
  }
  public void Request(string command){SendFrame(1,new byte[0]);SendFrame(0,Encoding.ASCII.GetBytes(command));}
  public bool TryReply(out string reply){
   reply=null;
   // Do not wait for a decoded frame to reach the command filter; poll instead.
   if(!client.Client.Poll(0,SelectMode.SelectRead))return false;
   byte flags;var empty=ReadFrame(out flags);
   if(flags!=1||empty.Length!=0)throw new IOException("Некорректный ответ FFmpeg (REQ delimiter)");
   var body=ReadFrame(out flags);
   if((flags&5)!=0)throw new IOException("Некорректный ответ FFmpeg (REQ body)");
   reply=Encoding.UTF8.GetString(body);return true;
  }
  public void Dispose(){client.Close();}
 }

 public sealed class LivePacer:IDisposable {
  // 10000x means a normal hardware encoder is effectively unrestricted. The
  // filter only waits, never changes PTS, pixels or the encoder configuration.
  public const int UnlimitedSpeed=10000;
  public const string Target="realtime@comprclip";
  readonly LivePerformance live;
  readonly int port;
  LocalZmtp channel;
  WorkMode applied,pending;
  bool inFlight,reported,uncertain;
  DateTime retryAt=DateTime.MinValue,requestTime;
  public LivePacer(LivePerformance performance){
   live=performance;applied=live.Mode;
   // Let Windows select an unused port. Bind explicitly to IPv4 loopback.
   var listener=new TcpListener(IPAddress.Loopback,0);
   try{listener.Start();port=((IPEndPoint)listener.LocalEndpoint).Port;}finally{listener.Stop();}
   live.Begin(applied);
  }
  public static double Speed(WorkMode mode){return mode==WorkMode.Gaming?0.5:mode==WorkMode.Balanced?2:UnlimitedSpeed;}
  public static string Filter(WorkMode mode,int port){
   return "zmq=bind_address='tcp\\://127.0.0.1\\:"+port.ToString(CultureInfo.InvariantCulture)+"',"+Target+"=speed="+Speed(mode).ToString(CultureInfo.InvariantCulture);
  }
  public static List<string> AddFilter(IEnumerable<string> arguments,WorkMode mode,int port){
   var args=arguments.ToList();string filter=Filter(mode,port);int at=args.IndexOf("-vf");
   if(at>=0)args[at+1]+=","+filter;
   else args.InsertRange(args.Count-1,new[]{"-vf",filter});
   return args;
  }
  public List<string> Arguments(IEnumerable<string> arguments){return AddFilter(arguments,applied,port);}
  void ResetChannel(){if(channel!=null){channel.Dispose();channel=null;}inFlight=false;}
  public void Tick(){
   WorkMode requested=live.Mode;
   if(!inFlight&&!uncertain&&PerformancePolicy.SpeedGroup(requested)==PerformancePolicy.SpeedGroup(applied))return;
   if(DateTime.UtcNow<retryAt)return;
   try{
    if(inFlight){
     string reply;
     if(!channel.TryReply(out reply)){
      if(!reported&&(DateTime.UtcNow-requestTime).TotalSeconds>3){Core.Log("Ожидание команды скорости FFmpeg");reported=true;}
      return;
     }
     inFlight=false;
     if(reply!="0"&&!reply.StartsWith("0 ",StringComparison.Ordinal))throw new IOException("Ответ FFmpeg: "+reply);
     applied=pending;live.Acknowledge(applied);reported=false;uncertain=false;
     Core.Log("Скорость FFmpeg изменена на лету: "+applied);
    }
    requested=live.Mode;
    if(!uncertain&&PerformancePolicy.SpeedGroup(requested)==PerformancePolicy.SpeedGroup(applied))return;
    if(channel==null)channel=new LocalZmtp(port);
    pending=requested;
    channel.Request(Target+" speed "+Speed(pending).ToString(CultureInfo.InvariantCulture));
    inFlight=true;requestTime=DateTime.UtcNow;
   }catch(Exception e){
    // No restart and no modification of the partial result. Reconnect if the
    // filter was still starting or the local connection was interrupted.
    uncertain=true;live.MarkUnknown();ResetChannel();retryAt=DateTime.UtcNow.AddMilliseconds(350);
    if(!reported){Core.Log("Канал управления скоростью FFmpeg: "+e.Message);reported=true;}
   }
  }
  public void Finish(){if(inFlight)Tick();}
  public void Dispose(){ResetChannel();live.End();}
 }
}
