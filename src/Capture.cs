using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;

class Input {
 public string Id, Name;
 public override string ToString(){return Name;}
 public const string DisabledId="__none__";
 public static List<Input> All(bool remote) {
   var list=new List<Input>{new Input{Id="",Name=remote?"系统默认播放设备":"系统默认麦克风"}};
   if(!remote)list.Add(new Input{Id=DisabledId,Name="不录麦克风（仅录电脑声音）"});
   using(var e=new MMDeviceEnumerator()){
     foreach(var d in e.EnumerateAudioEndPoints(remote?DataFlow.Render:DataFlow.Capture,DeviceState.Active))
       using(d)list.Add(new Input{Id=d.ID,Name=d.FriendlyName});
   }
   return list;
 }
}
sealed class Capture : IDisposable {
 WasapiCapture cap;
 MMDevice device;
 PartWriter output;
 Timer heartbeat;
 Stopwatch clock;
 WaveFormat fmt;
 object gate=new object();
 volatile bool closing;
 public volatile float Peak;
 public volatile string Failure;
 long frames, lastFlush;
 public long SavedSeconds {get{return Interlocked.Read(ref lastFlush)/rate;}}
 byte[] blank,temp=new byte[0];
 int channels,rate;
 public Capture(bool remote,string id,string file,Stopwatch timer) {
   clock=timer;
   try{
     using(var e=new MMDeviceEnumerator()) device=String.IsNullOrEmpty(id)?e.GetDefaultAudioEndpoint(remote?DataFlow.Render:DataFlow.Capture,Role.Multimedia):e.GetDevice(id);
     cap=remote?(WasapiCapture)new WasapiLoopbackCapture(device):new WasapiCapture(device);
     fmt=cap.WaveFormat;
     channels=Math.Min(2,fmt.Channels); rate=fmt.SampleRate;
     output=new PartWriter(file,new WaveFormat(rate,16,channels));
     blank=new byte[rate*channels*2];
     cap.DataAvailable+=Data;
     cap.RecordingStopped+=(s,e)=>{if(!closing)Failure=e.Exception==null?"设备已断开":e.Exception.Message;};
   }catch {Dispose();throw;}
 }
 public void Begin(){
   cap.StartRecording();
   // WASAPI loopback may send no buffers at all while the call is quiet.
   heartbeat=new Timer(_=>MaintainTimeline(),null,1000,1000);
 }
 void MaintainTimeline(){
   lock(gate)try{
     if(closing||!clock.IsRunning||Failure!=null)return;
     Fill((long)(clock.Elapsed.TotalSeconds*rate)-rate);
     FlushDue();
   }catch(Exception ex){Failure=ex.Message;}
 }
 void FlushDue(){
   if(frames-lastFlush>=rate*2){output.Flush();Interlocked.Exchange(ref lastFlush,frames);}
 }
 void Fill(long target){
   while(frames<target){
     int n=(int)Math.Min(target-frames,rate);output.Write(blank,0,n*channels*2);frames+=n;
   }
 }
 void Data(object sender,WaveInEventArgs e){
   lock(gate)try{
     if(closing||!clock.IsRunning||Failure!=null)return;
     int n=e.BytesRecorded/fmt.BlockAlign;
     long now=(long)(clock.Elapsed.TotalSeconds*rate);
     if(now-frames>n+rate/10)Fill(now-n);
     int skip=n-(int)Math.Min(n,Math.Max(0,now+rate/40-frames));
     int count=0;float peak=0;
     if(temp.Length<n*channels*2)temp=new byte[n*channels*2];
     for(int i=skip;i<n;i++)for(int j=0;j<channels;j++){
       int p=i*fmt.BlockAlign+j*(fmt.BitsPerSample/8);
       float x=fmt.BitsPerSample==32 ? BitConverter.ToSingle(e.Buffer,p) :
         fmt.BitsPerSample==24?BitConverter.ToInt16(e.Buffer,p+1)/32768f:BitConverter.ToInt16(e.Buffer,p)/32768f;
       peak=Math.Max(peak,Math.Abs(x));
       short sample=(short)Math.Max(-32768,Math.Min(32767,x*32768));
       temp[count++]=(byte)sample;temp[count++]=(byte)(sample>>8);
     }
     Peak=peak;
     output.Write(temp,0,count);frames+=count/(2*channels);
     FlushDue();
   }catch(Exception ex){Failure=ex.Message;}
 }
 public void Dispose(){
   closing=true;
   if(heartbeat!=null)heartbeat.Dispose();
   if(cap!=null)try{cap.StopRecording();cap.Dispose();}catch{}
   lock(gate)if(output!=null){
     try{if(Failure==null)Fill((long)(clock.Elapsed.TotalSeconds*rate));}catch(Exception e){Failure=e.Message;}
     try{output.Dispose();}catch(Exception e){Failure=e.Message;}output=null;
   }
   if(device!=null)device.Dispose();
 }
}
