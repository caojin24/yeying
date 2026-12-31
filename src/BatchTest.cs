using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using NAudio.Wave;

class BatchTest {
 static string folder;
 static void Run(string args){
   var t=Stopwatch.StartNew();
   using(var p=Process.Start(new ProcessStartInfo(Path.GetFullPath("yeying/处理器.exe"),"\""+folder+"\" "+args){
     UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true
   })){
     string log=p.StandardOutput.ReadToEnd();p.WaitForExit();
     Console.WriteLine(args+" seconds="+t.Elapsed.TotalSeconds);
     Console.WriteLine(log);
     if(p.ExitCode!=0)throw new Exception("worker failed");
     if(args=="--finish 1"&&!log.Contains("reused=1"))throw new Exception("cache not used");
   }
 }
 static void Feed(PartWriter writer,WaveFileReader r,long seconds){
   var buf=new byte[16384];
   long bytes=seconds*r.WaveFormat.AverageBytesPerSecond;
   while(bytes>0){
     int n=r.Read(buf,0,(int)Math.Min(bytes,buf.Length));
     if(n==0){r.Position=0;continue;}
     writer.Write(buf,0,n);bytes-=n;
   }
   writer.Flush();
 }
 static int Main(string[] args){
   folder=Path.GetFullPath(args[1]);
   Directory.CreateDirectory(folder);
   try{
     using(var a=new WaveFileReader(Path.Combine(args[0],"本地.wav")))
     using(var b=new WaveFileReader(Path.Combine(args[0],"远程.wav")))
     using(var wa=new PartWriter(Path.Combine(folder,"本地.wav"),a.WaveFormat))
     using(var wb=new PartWriter(Path.Combine(folder,"远程.wav"),b.WaveFormat)){
       Feed(wa,a,Parts.BatchSeconds+2);Feed(wb,b,Parts.BatchSeconds+2);
       Run("--batch 1");
       Feed(wa,a,10);Feed(wb,b,10);
     }
     Run("--finish 1");
     var lines=File.ReadAllLines(Path.Combine(folder,"逐字稿.txt")).Where(l=>l.StartsWith("[")).ToList();
     if(!lines.Any(l=>Parts.ParseSeconds(l.Substring(1,8))>=Parts.BatchSeconds-2)||!lines.Any(l=>Parts.ParseSeconds(l.Substring(1,8))<Parts.BatchSeconds)||!lines.SequenceEqual(lines.OrderBy(l=>l.Substring(1,8))))throw new Exception("timestamp check");
     Console.WriteLine("total="+lines.Count+" first="+lines.First()+" last="+lines.Last());
     return 0;
   }catch(Exception e){Console.WriteLine(e.Message);return 1;}
 }
}

