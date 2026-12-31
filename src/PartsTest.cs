using System;
using System.Linq;
using System.IO;
using NAudio.Wave;

class PartsTest {
 static void Require(bool ok,string name){if(!ok)throw new Exception(name);}
 static void Split(string src,string dst,int seconds){
   using(var r=new WaveFileReader(src))
   using(var w=new PartWriter(dst,r.WaveFormat,seconds)){
     byte[] data=new byte[11030];int n;
     while((n=r.Read(data,0,data.Length))>0)w.Write(data,0,n);
   }
   using(var r=new WaveFileReader(src))
   using(var joined=new PartReader(dst)){
     Require(joined.Length==r.Length,"length");
     var a=new byte[16382];var b=new byte[a.Length];int n;
     while((n=r.Read(a,0,a.Length))>0){
       Require(joined.Read(b,0,n)==n,"read");
       for(int i=0;i<n;i++)Require(a[i]==b[i],"lost audio");
     }
   }
 }
 static void Pattern(byte[] data,long offset,int count){
   for(int i=0;i<count;i++)data[i]=(byte)(((i+offset)*17+(i+offset)/113)%251);
 }
 static void Verify(PartReader r,long pos,int n){
   var b=new byte[n];var expected=new byte[n]; Pattern(expected,pos,n);
   r.Position=pos;
   Require(r.Read(b,0,n)==n&&b.SequenceEqual(expected),"seek across "+pos);
 }
 static int Main(string[] args){
   try{Run(args);return 0;}catch(Exception e){Console.WriteLine(e.GetType().Name+" "+e.Message);return 1;}
 }
 static void Run(string[] args){
   var root=args[0];Directory.CreateDirectory(root);
   if(args.Length>1){
     string src=Path.Combine(args[1],"本地.wav");
     Split(src,Path.Combine(root,"本地.wav"),7);
     Split(Path.Combine(args[1],"远程.wav"),Path.Combine(root,"远程.wav"),2);
     Console.WriteLine("Both speech inputs byte-identical after segmentation.");
     return;
   }
   string file=Path.Combine(root,"测试.wav");
   const int halfHour=8000*2*1800;
   const long bytes=halfHour*8L+12346;
   byte[] data=new byte[65522];
   using(var w=new PartWriter(file,new WaveFormat(8000,16,1))){
     for(long pos=0;pos<bytes;pos+=data.Length){
       int n=(int)Math.Min(data.Length,bytes-pos);Pattern(data,pos,n);w.Write(data,0,n);
     }
   }
   Require(Parts.Files(file).Count()==9,"part count");
   using(var r=new PartReader(file)){
     Require(r.Length==bytes,"4-hour length");
     for(int i=8;i>0;i--)Verify(r,(long)i*halfHour-2048,4096);
     Verify(r,bytes-4096,4096);
   }
   Console.WriteLine("4h 8kHz recording + tail: 9 parts, 8 boundaries, backward seeks, final bytes OK");
   using(var r=new PartReader(Enumerable.Repeat(file,160))){
     Require(r.Length==160L*halfHour,"64-bit length");
     r.CurrentTime=TimeSpan.FromHours(79);
     Require(r.Position==158L*halfHour,"64-bit playback time");
     byte[] b=new byte[4096];var expected=new byte[4096];Pattern(expected,0,4096);
     Require(r.Read(b,0,4096)==4096&&b.SequenceEqual(expected),"64-bit read");
     Require(Parts.Stamp(r.TotalTime)=="80:00:00","timer");
     Require(Parts.ParseSeconds("123:45:56")==445556,"timestamp parse");
   }
   Console.WriteLine("80h virtual recording: >4 GiB playback seek, 80/123h time labels OK");
   string stereo=Path.Combine(root,"立体声.wav");
   using(var w=new PartWriter(stereo,new WaveFormat(48000,16,2),1)){
     var a=new byte[192000*3];Pattern(a,0,a.Length);w.Write(a,0,a.Length);
   }
   Require(Parts.Files(stereo).Count()==3,"no empty tail");
   using(var r=new PartReader(stereo))Verify(r,192000-4,192000+8);
   Console.WriteLine("Stereo 48kHz exact end and multi-boundary packet OK");
 }
}
