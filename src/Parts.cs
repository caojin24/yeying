using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using NAudio.Wave;

// The original filename is always part 1. Older single-file meetings need no migration.
internal static class Parts {
 public const int Seconds=30*60;
 public const int BatchSeconds=15;
 public static string Name(string path,int number){
   return number==1?path:Path.ChangeExtension(path,"part"+number.ToString("D6",CultureInfo.InvariantCulture)+".wav");
 }
 public static IEnumerable<string> Files(string path){
   for(int i=1;;i++){
     string part=Name(path,i);
     if(!File.Exists(part))yield break;
     yield return part;
   }
 }
 public static string Stamp(TimeSpan t){
   return ((long)t.TotalHours).ToString("00",CultureInfo.InvariantCulture)+t.ToString(@"\:mm\:ss");
 }
 public static double ParseSeconds(string value){
   long h; int m,s;var p=value.Split(':');
   if(p.Length!=3||!long.TryParse(p[0],out h)||!int.TryParse(p[1],out m)||!int.TryParse(p[2],out s))return 0;
   return h*3600.0+m*60.0+s;
 }
}

internal sealed class PartWriter : IDisposable {
 readonly string path;
 readonly WaveFormat format;
 readonly long capacity;
 WaveFileWriter output;
 long used;
 int index;
 byte[] pcm=new byte[65536];
 bool closed;
 public PartWriter(string file,WaveFormat fmt,int seconds=Parts.Seconds){
   if(fmt.BitsPerSample!=16||seconds<1)throw new ArgumentException("需要 16 位 PCM 音频和有效的分段时长。");
   path=file;format=fmt;
   capacity=Math.Min((long)fmt.SampleRate*seconds, (1900000000L/fmt.BlockAlign))*fmt.BlockAlign;
   OpenNext();
 }
 void OpenNext(){
   // Background recognition reads flushed bytes without blocking the recorder.
   var file=new FileStream(Parts.Name(path,++index),FileMode.Create,FileAccess.Write,FileShare.Read);
   try{output=new WaveFileWriter(file,format);}catch{file.Dispose();throw;}
   used=0;
 }
 public void Write(byte[] data,int offset,int count){
   if(closed)throw new ObjectDisposedException("PartWriter");
   if(count%format.BlockAlign!=0)throw new ArgumentException("音频帧不完整。");
   while(count>0){
     if(output==null)OpenNext();
     int n=(int)Math.Min(capacity-used,count);
     output.Write(data,offset,n);
     used+=n;offset+=n;count-=n;
     if(used==capacity){output.Dispose();output=null;}
   }
 }
 public void WriteSamples(float[] data,int count){
   int pos=0;
   while(pos<count){
     int n=Math.Min(count-pos,pcm.Length/2);
     for(int i=0;i<n;i++){
       short x=(short)Math.Max(-32768,Math.Min(32767,Math.Round(data[pos+i]*32768.0)));
       pcm[i*2]=(byte)x;pcm[i*2+1]=(byte)(x>>8);
     }
     Write(pcm,0,2*n);pos+=n;
   }
 }
 public void Flush(){if(output!=null)output.Flush();}
 public void Dispose(){closed=true;if(output!=null){output.Dispose();output=null;}}
}

// A seekable PCM stream with one open WAV at a time and 64-bit offsets.
internal sealed class PartReader : WaveStream {
 readonly object gate=new object();
 readonly List<string> files=new List<string>();
 readonly List<long> ends=new List<long>();
 readonly WaveFormat format;
 WaveFileReader active;
 FileStream activeFile;
 static FileStream OpenFile(string path){
   return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);
 }
 int index=-1;
 long position;
 public PartReader(string file,long requiredSeconds=0):this(Parts.Files(file),requiredSeconds){}
 internal PartReader(IEnumerable<string> inputs,long requiredSeconds=0){
   foreach(string p in inputs){
     using(var file=OpenFile(p))
     using(var r=new WaveFileReader(file)){
       if(format==null)format=r.WaveFormat;
       if(r.WaveFormat.SampleRate!=format.SampleRate||r.WaveFormat.Channels!=format.Channels||
          r.WaveFormat.BitsPerSample!=format.BitsPerSample||r.WaveFormat.Encoding!=format.Encoding)
         throw new InvalidDataException("分段的音频格式不一致。");
       if(r.Length==0)continue;
       ends.Add(Length+r.Length);files.Add(p);
       if(requiredSeconds>0&&Length>=requiredSeconds*format.AverageBytesPerSecond)break;
     }
   }
   if(format==null)throw new FileNotFoundException("没有找到录音");
   if(requiredSeconds>0&&Length<requiredSeconds*format.AverageBytesPerSecond)
     throw new EndOfStreamException("录音尚未写满本批次。");
 }
 public override WaveFormat WaveFormat{get{return format;}}
 public override long Length{get{return ends.Count==0?0:ends[ends.Count-1];}}
 public override long Position{
   get{lock(gate)return position;}
   set{lock(gate){
     long v=Math.Min(Length,Math.Max(0,value));
     position=v-v%format.BlockAlign;
   }}
 }
 public override int Read(byte[] buffer,int offset,int count){
   lock(gate){
     int total=0;
     while(count>=format.BlockAlign&&position<Length){
       int target=ends.BinarySearch(position);
       target=target<0?~target:target+1;
       if(index!=target){
         if(active!=null)active.Dispose();
         if(activeFile!=null)activeFile.Dispose();
         activeFile=OpenFile(files[target]);
         active=new WaveFileReader(activeFile);index=target;
       }
       long local=position-(target==0?0:ends[target-1]);
       if(active.Position!=local)active.Position=local;
       int n=(int)Math.Min(count-count%format.BlockAlign,ends[target]-position);
       int got=active.Read(buffer,offset,n);
       if(got<=0)throw new EndOfStreamException("录音分段提前结束。");
       position+=got;total+=got;count-=got;offset+=got;
     }
     return total;
   }
 }
 protected override void Dispose(bool disposing){
   if(disposing)lock(gate){
     if(active!=null)active.Dispose();active=null;
     if(activeFile!=null)activeFile.Dispose();activeFile=null;
   }
   base.Dispose(disposing);
 }
}
