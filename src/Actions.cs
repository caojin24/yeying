using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Interop;
using Timer=System.Windows.Threading.DispatcherTimer;
using NAudio.Wave;

partial class Night{
 sealed class LiveWorker : IDisposable {
   readonly Process proc;
   readonly StreamWriter input;
   readonly StreamReader output;
   public bool IsReady{get;private set;}
   public bool IsAlive{get{try{return proc!=null&&!proc.HasExited;}catch{return false;}}}
   LiveWorker(Process p){
     proc=p;
     input=p.StandardInput;
     output=p.StandardOutput;
   }
   public static LiveWorker Launch(string dir){
     var info=new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"处理器.exe"),"\""+dir+"\" --live"){
       UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true
     };
     return new LiveWorker(Process.Start(info));
   }
   public Task<int> WaitReadyAsync(){
     return Task.Run(()=>{
       try{
         string line;
         while((line=output.ReadLine())!=null){
           if(line.Trim()=="ready"){IsReady=true;return 0;}
         }
         return 1;
       }catch{return 1;}
     });
   }
   public Task<int> BatchAsync(int number){
     return Task.Run(()=>{
       try{
         input.WriteLine("batch "+number);input.Flush();
         string expect="ok "+number;
         string line;
         while((line=output.ReadLine())!=null){
           if(line.Trim()==expect)return 0;
         }
         return 1;
       }catch{return 1;}
     });
   }
   public Task<int> FinishAsync(){
     return Task.Run(()=>{
       try{
         input.WriteLine("finish");input.Flush();
         bool sawDone=false;
         string line;
         while((line=output.ReadLine())!=null){
           if(line.Trim()=="done")sawDone=true;
         }
         proc.WaitForExit();
         return (sawDone&&proc.ExitCode==0)?0:1;
       }catch{return 1;}
     });
   }
   public void Dispose(){
     try{
       if(IsAlive){
         try{input.WriteLine("quit");input.Flush();}catch{}
         if(!proc.WaitForExit(1500))try{proc.Kill();}catch{}
       }
     }catch{}
     try{input.Dispose();}catch{}
     try{output.Dispose();}catch{}
     try{proc.Dispose();}catch{}
   }
 }

 LiveWorker liveWorker;
 Task<int> liveJob;
 bool liveWarmup;
 int readyBatches;
 bool deferBatches;
 Task<int> encodeJob;
 string encodingDir;

 static Task<int> StartWorker(string dir,string mode){
   return Task.Run(()=>{
     try{
       var info=new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"处理器.exe"),"\""+dir+"\" "+mode){
         UseShellExecute=false,CreateNoWindow=true
       };
       using(var p=Process.Start(info)){p.WaitForExit();return p.ExitCode;}
     }catch(Exception e){
       try{File.WriteAllText(Path.Combine(dir,"启动处理器.log"),e.ToString());}catch{}
       return -1;
     }
   });
 }
 void DisposeLiveWorker(){
   if(liveWorker!=null){liveWorker.Dispose();liveWorker=null;}
   liveWarmup=false;
 }
 void StartBackgroundEncode(string dir){
   encodingDir=dir;
   encodeJob=StartWorker(dir,"--encode-bg");
 }
 bool IsEncoding(string dir){
   return encodeJob!=null&&!encodeJob.IsCompleted&&dir!=null&&encodingDir!=null&&
     string.Equals(Path.GetFullPath(dir),Path.GetFullPath(encodingDir),StringComparison.OrdinalIgnoreCase);
 }
 static string FormatTranscribed(int seconds){
   if(seconds<60)return seconds+" 秒";
   int m=seconds/60,s=seconds%60;
   return s==0?(m+" 分钟"):(m+" 分 "+s+" 秒");
 }
 void PumpRecognition(){
   // Keep one warm model process during recording and feed 30s rolling chunks.
   if(liveJob!=null&&liveJob.IsCompleted){
     if(liveJob.Result==0){
       if(!liveWarmup)readyBatches++;
       liveWarmup=false;
     }else{
       deferBatches=true;
       DisposeLiveWorker();
     }
     liveJob=null;
   }
   if(!timer.IsRunning)return;
   if(!deferBatches&&liveWorker==null&&liveJob==null&&!string.IsNullOrEmpty(current)&&tracks.Any(t=>t!=null)){
     try{
       liveWorker=LiveWorker.Launch(current);
       liveWarmup=true;
       liveJob=liveWorker.WaitReadyAsync();
     }catch{
       deferBatches=true;
       DisposeLiveWorker();
     }
   }
   long boundary=(readyBatches+1L)*Parts.BatchSeconds;
   var activeTracks=tracks.Where(t=>t!=null).ToArray();
   if(!deferBatches&&liveWorker!=null&&liveWorker.IsReady&&liveJob==null&&activeTracks.Length>0&&activeTracks.All(t=>t.SavedSeconds>=boundary)){
     liveWarmup=false;
     liveJob=liveWorker.BatchAsync(readyBatches+1);
   }
   string label=deferBatches?"录音中 · 会后补转":(liveJob!=null&&!liveWarmup)?"录音中 · 后台转写中":
     readyBatches>0?"录音中 · 已转写约 "+FormatTranscribed(readyBatches*Parts.BatchSeconds):"录音中";
   if(Txt("status").Text!=label)Txt("status").Text=label;
 }
 double nextSpaceCheck;
 bool spaceWarning;
 void CheckSpace(){
   double elapsed=timer.Elapsed.TotalSeconds;
   if(elapsed<nextSpaceCheck||spaceWarning)return;
   nextSpaceCheck=elapsed+30;
   try {
     var drive=new DriveInfo(Path.GetPathRoot(current));
     if(drive.AvailableFreeSpace<2L*1024*1024*1024){
       spaceWarning=true;
       Note("录音磁盘剩余空间不足 2 GB，请及时腾出空间。磁盘写满会中断录音。");
     }
   }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}
 }
 void Toggle(){
   if(recording){Stop(true);return;}
   if(busy){Alert("上一场录音正在处理，完成后即可新建录音。");return;}
   Halt();
   current=Path.Combine(root,DateTime.Now.ToString("yyyy-MM-dd HH时mm分ss秒"));
   if(Directory.Exists(current))current+="-"+DateTime.Now.Millisecond;
   Directory.CreateDirectory(current);timer.Reset();nextSpaceCheck=0;spaceWarning=false;
   readyBatches=0;deferBatches=false;liveJob=null;DisposeLiveWorker();
   try{
     for(int i=0;i<tracks.Length;i++){
       if(i==0&&ids[0]==Input.DisabledId){tracks[i]=null;continue;}
       tracks[i]=new Capture(i==1,ids[i],Path.Combine(current,i==0?"本地.wav":"远程.wav"),timer);
     }
     foreach(var cap in tracks)if(cap!=null)cap.Begin();
     timer.Start();recording=true;Look();Refresh();Tick();
     if(!pop.IsVisible&&library==null)Note("正在录音 · Ctrl + Alt + R 停止");
   }catch(Exception e){
     foreach(var cap in tracks)if(cap!=null)cap.Dispose();
     tracks=new Capture[2];current=null;DisposeLiveWorker();
     Alert("未能开始录音。请检查麦克风权限，并在设置里选择可用的麦克风和播放设备。\n"+e.Message);
   }
 }
 void Look(){
   bool paused=recording&&!timer.IsRunning;
   Btn("settings").IsEnabled=!recording;
   Btn("pause").Visibility=recording?Visibility.Visible:Visibility.Collapsed;
   Btn("pause").Content=paused?"继续":"暂停";
   Btn("rec").Background=ColorOf(recording?"#162039":"#F43D61");
   Btn("rec").IsEnabled=!busy;
   Txt("action").Text=recording?"结束录音":busy?"正在处理录音":"开始录音";
   Txt("key").Visibility=busy?Visibility.Collapsed:Visibility.Visible;
   Txt("status").Text=recording?(paused?"已暂停":"录音中"):"准备就绪";
   Get<System.Windows.Shapes.Ellipse>("dot").Fill=ColorOf(recording?"#F43D61":"#C4CFE1");
   Get<Border>("center").CornerRadius=new CornerRadius(recording?1:5);
   SyncControls();if(library==null)DrawWave(0);tray.Icon=recording?live:normal;
   tray.Text=recording?Txt("status").Text:"夜莺 · 单击打开录音";
 }
 void Pause(){if(!recording)return;if(timer.IsRunning)timer.Stop();else timer.Start();Look();}
 void Stop(bool process){
   timer.Stop();recording=false;
   foreach(var cap in tracks)if(cap!=null)cap.Dispose();
   string err=tracks.Where(x=>x!=null&&x.Failure!=null).Select(x=>x.Failure).FirstOrDefault();
   tracks=new Capture[2];string dir=current;current=null;
   if(err!=null)Alert("录音设备异常，已保留可用部分。\n"+err);
   if(process)ProcessFile(dir,true);
   else DisposeLiveWorker();
 }
 void Tick(){
   if(recording){
     CheckSpace();
     Txt("clock").Text=Parts.Stamp(timer.Elapsed);
     tray.Text="夜莺 · "+Txt("status").Text+" "+Txt("clock").Text;
     if(tracks.Any(x=>x!=null&&x.Failure!=null)){
       Stop(true);return;
     }
     PumpRecognition();
   }
   if(busy&&liveJob==null)try{Txt("status").Text=File.ReadAllText(Path.Combine(pending,"progress"));}catch(IOException){}
   LibraryTick();if((!pop.IsVisible&&library==null)||(!recording&&!metersOn))return;
   metersOn=recording;
   for(int i=0;i<2;i++){
     float val=tracks[i]==null||!timer.IsRunning?0:tracks[i].Peak;
     if(tracks[i]!=null)tracks[i].Peak=0;
     int n=0;
     foreach(Border b in Get<StackPanel>(labels[i]+"Meter").Children)
       b.Background=ColorOf(n++<Math.Sqrt(val)*12?(i==0?"#5249ED":"#397ADB"):"#CCD6E7");
   }
 }
 bool metersOn;
 async void ProcessFile(string dir,bool resume=false){
   if(busy||recording)return;
   Halt();pending=dir;busy=true;Look();Refresh();Reload();
   try{
     if(IsEncoding(dir))await encodeJob;
     int code=-1;
     bool usedLive=false;
     if(resume&&liveWorker!=null){
       if(liveJob!=null){
         Txt("status").Text=liveWarmup?"正在准备转写":"正在完成本批转写";
         int r=await liveJob;
         if(r==0){if(!liveWarmup)readyBatches++;}
         else deferBatches=true;
         liveJob=null;liveWarmup=false;
       }
       if(!deferBatches&&liveWorker.IsReady&&liveWorker.IsAlive){
         Txt("status").Text="正在收尾转写";
         code=await liveWorker.FinishAsync();
         usedLive=code==0;
       }
       DisposeLiveWorker();
     }else{
       DisposeLiveWorker();
     }
     if(!usedLive){
       code=await StartWorker(dir,resume?"--finish "+readyBatches:"");
     }
     if(code!=0)Alert("转写或编码未完成，录音保留在录音库。可从主窗口重新处理。");
     else{
       if(usedLive)StartBackgroundEncode(dir);
       Note("录音已保存 · "+File.ReadAllText(Path.Combine(dir,"progress")));
     }
   }catch(Exception ex){DisposeLiveWorker();Alert(ex.Message);}
   finally{busy=false;pending=null;Look();Refresh();Reload();}
 }
 async void Export(string dir){
   if(dir==null||exporting||dir==pending||dir==current)return;
   if(dir==selected&&!SaveText())return;
   exporting=true;Refresh();SyncControls();
   try{
     if(IsEncoding(dir))await encodeJob;
     var dest=await Task.Run(()=>ExportFiles.Run(dir,Path.GetFullPath("导出")));
     Process.Start("explorer.exe","\""+dest+"\"");
   }catch(Exception ex){Alert("导出未完成\n"+ex.Message);}
   finally{exporting=false;Refresh();SyncControls();}
 }
}
