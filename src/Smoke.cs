using System;
using System.Windows;
using System.Windows.Controls;
using System.IO;
using System.Diagnostics;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;
partial class Night{
 static void Pump(int ms){
   var frame=new DispatcherFrame();
   var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
   timer.Tick+=(s,e)=>{timer.Stop();frame.Continue=false;};
   timer.Start();Dispatcher.PushFrame(frame);
 }
 static void WaitFor(Task task){
   for(int i=0;!task.IsCompleted&&i<100;i++)Pump(20);
   if(!task.IsCompleted)throw new Exception("summary timeout");
   task.GetAwaiter().GetResult();
 }
 // Capture the running WPF panel for the release preview. No Claude requests.
 static void CaptureMotion(FrameworkElement panel){
   int w=(int)panel.ActualWidth,h=(int)panel.ActualHeight;
   var clock=Stopwatch.StartNew();
   using(var gif=new BinaryWriter(File.Create("../Claude总结动效.gif"))){
     for(int i=0;i<36;i++){
       Pump(Math.Max(1,(int)(i*67-clock.ElapsedMilliseconds)));
       var bmp=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);bmp.Render(panel);
       var section=new CroppedBitmap(bmp,new Int32Rect(26,254,w-52,261));
       var indexed=new FormatConvertedBitmap(section,PixelFormats.Indexed8,new BitmapPalette(section,256),0);
       var encoder=new GifBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(indexed));
       var memory=new MemoryStream();encoder.Save(memory);var data=memory.ToArray();
       int size=(data[10]&128)==0?0:6<<(data[10]&7);
       int p=13+size;
       while(data[p]==33){p+=2;while(data[p]!=0)p+=data[p]+1;p++;}
       if(data[p]!=44)throw new Exception("unexpected GIF frame");
       if(i==0){
         gif.Write(System.Text.Encoding.ASCII.GetBytes("GIF89a"));gif.Write(data,6,4);
         gif.Write(new byte[]{112,0,0,33,255,11});gif.Write(System.Text.Encoding.ASCII.GetBytes("NETSCAPE2.0"));
         gif.Write(new byte[]{3,1,0,0,0});
       }
       gif.Write(new byte[]{33,249,4,4,(byte)(i%3==0?6:7),0,0,0});
       gif.Write(data,p,9);
       if((data[p+9]&128)!=0)gif.Write(data,p+9,data.Length-p-10);
       else{
         gif.Write((byte)(data[p+9]|128|(data[10]&7)));gif.Write(data,13,size);
         gif.Write(data,p+10,data.Length-p-11);
       }
     }
     gif.Write((byte)59);
   }
 }
 static void SummaryCheck(SummaryView summary,FrameworkElement panel,string dir,Action<string> press){
   var view=summary.View;
   press("all");press("promptToggle");
   var editor=(TextBox)view.FindName("prompt");
   if(!editor.IsVisible||!editor.Text.Contains("未明确"))throw new Exception("prompt missing");
   editor.Text="只提取采购事项";press("reset");
   if(editor.Text!=ClaudeNotes.DefaultPrompt)throw new Exception("default prompt reset");
   view.UpdateLayout();
   Render(panel,"../总结提示词.png",(int)panel.ActualWidth,(int)panel.ActualHeight,1);
   editor.Text="只提取采购事项";press("promptToggle");
   var job=summary.RunAnalysis((q,token)=>{
     if(!q.Contains("只提取采购事项"))throw new Exception("custom prompt ignored");
     token.WaitHandle.WaitOne(9000);token.ThrowIfCancellationRequested();return "unexpected";
   });
   Pump(260);
   if(job.IsFaulted)job.GetAwaiter().GetResult();
   var work=(Viewbox)view.FindName("working");
   var orbit=(RotateTransform)view.FindName("orbit");
   var phase=(TextBlock)view.FindName("phase");
   if(!work.IsVisible||!phase.Text.Contains("逐字稿"))throw new Exception("no progress: "+phase.Text);
   var angle=orbit.Angle;
   Pump(350);
   if(SystemParameters.ClientAreaAnimation&&angle==orbit.Angle)throw new Exception("animation frozen");
   Render(panel,"../Claude总结中.png",(int)panel.ActualWidth,(int)panel.ActualHeight,1);
   Console.WriteLine("motion="+SystemParameters.ClientAreaAnimation+" angle="+angle+" -> "+orbit.Angle);
   Pump(600);
   if(Environment.GetEnvironmentVariable("YEYING_PREVIEW_GIF")=="1")CaptureMotion(panel);
   if(((TextBlock)view.FindName("elapsed")).Text=="已用时 00:00")throw new Exception("timer");
   press("stop");WaitFor(job);
   if(work.IsVisible||orbit.HasAnimatedProperties||File.Exists(Path.Combine(dir,ClaudeNotes.FileName)))throw new Exception("cancel");
   var ok=summary.RunAnalysis((q,token)=>"## 会议要点\n- 测试完成");
   WaitFor(ok);
   if(work.IsVisible||orbit.HasAnimatedProperties||!File.ReadAllText(Path.Combine(dir,ClaudeNotes.FileName)).Contains("测试完成"))throw new Exception("finish");
   var failed=summary.RunAnalysis((q,token)=>{throw new TimeoutException("模拟超时");});
   WaitFor(failed);
   if(work.IsVisible||orbit.HasAnimatedProperties||!((TextBlock)view.FindName("status")).Text.Contains("模拟超时"))throw new Exception("timeout");
   Console.WriteLine("custom prompt, stopwatch, cancel, success, failure OK");
 }
 static T Child<T>(DependencyObject parent,string tag)where T:FrameworkElement{
   if(parent==null)return null;
   var item=parent as T;if(item!=null&&(string)item.Tag==tag)return item;
   for(int i=0;i<System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);i++){
     var child=Child<T>(System.Windows.Media.VisualTreeHelper.GetChild(parent,i),tag);
     if(child!=null)return child;
   }
   return null;
 }
 [STAThread] public static int SmokeTest(){
  var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
  System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
  var n=new Night();
  try{
   Directory.SetCurrentDirectory(AppDomain.CurrentDomain.BaseDirectory);
   n.root=Path.GetFullPath("../deps/preview-"+Guid.NewGuid().ToString("N"));
   var test=Path.Combine(n.root,"中文多人转写测试");
   Directory.CreateDirectory(test);
   foreach(var name in new[]{"本地.wav","远程.wav","完整录音.wav","逐字稿.txt"})
     File.Copy(Path.Combine("../deps/sample",name),Path.Combine(test,name),true);
   n.Init(true);
   if(n.pop.FindName("mic")!=null || n.pop.FindName("sys")!=null)throw new Exception("source switches");
   Action<string> click=(name)=>n.Btn(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   click("hide");if(n.pop.IsVisible||!n.tray.Visible)throw new Exception("hide");
   n.Show();if(!n.pop.IsVisible)throw new Exception("show");
   click("pin"); if(!n.pinned)throw new Exception("pin");
   click("pin");n.recording=true;n.timer.Start();n.Look();
   n.liveJob=System.Threading.Tasks.Task.FromResult(0);
   n.PumpRecognition();
   if(n.readyBatches!=1||n.liveJob!=null||!n.Txt("status").Text.Contains("15 秒"))throw new Exception("background status");
   n.liveJob=System.Threading.Tasks.Task.FromResult(1);
   n.PumpRecognition();
   if(n.readyBatches!=1||!n.deferBatches||!n.recording)throw new Exception("background fallback");
   n.readyBatches=0;n.deferBatches=false;
   click("hide");if(!n.timer.IsRunning)throw new Exception("recording stopped");n.Show();
   click("pause");if(n.timer.IsRunning)throw new Exception("pause");click("pause");
   if(!n.timer.IsRunning)throw new Exception("resume");
   n.timer.Stop();n.recording=false;n.Look();
   click("library");if(!n.library.IsVisible)throw new Exception("library");
   n.library.UpdateLayout();
   if(n.selected!=test||n.rows.Count<4)throw new Exception("selection");
   n.rows[0].Star=false;
   var card=n.cards.ItemContainerGenerator.ContainerFromIndex(0);
   var star=Child<Button>(card,"star");
   if(star==null)throw new Exception("missing star");
   star.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   if(!n.rows[0].Star)throw new Exception("star click");
   n.library.UpdateLayout();
   var content=(FrameworkElement)n.library.Content;
   Render(content,"../夜莺主窗口.png",(int)content.ActualWidth,(int)content.ActualHeight,1);
   if(!n.B("summary").IsEnabled)throw new Exception("summary disabled");
   var summary=new SummaryView(n.library,test,n.FullText(),n.rows[0].AsText(),false);
   summary.View.Show();
   summary.View.UpdateLayout();
   var panel=(FrameworkElement)summary.View.Content;
   Render(panel,"../Claude总结.png",(int)panel.ActualWidth,(int)panel.ActualHeight,1);
   Action<string> press=k=>((Button)summary.View.FindName(k)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   press("stars");press("switch");
   var viewer=(FlowDocumentScrollViewer)summary.View.FindName("result");
   var preview=new System.Windows.Documents.TextRange(viewer.Document.ContentStart,viewer.Document.ContentEnd).Text;
   if(!preview.Contains(n.rows[0].Body)||preview.Contains(n.rows[1].Body))throw new Exception("star preview");
   if(File.Exists(Path.Combine(test,ClaudeNotes.FileName)))throw new Exception("unexpected generation");
   press("switch");
   SummaryCheck(summary,panel,test,press);
   summary.View.Close();
   ClaudeNotes.Save(test,"# 会议总结\n测试版本二");
   var exported=ExportFiles.Run(test,Path.Combine(n.root,"导出测试"));
   if(!File.ReadAllText(Path.Combine(exported,ClaudeNotes.FileName)).Contains("版本二")||
      Directory.GetFiles(test,"会议总结备份-*.md").Length!=1)throw new Exception("summary export");
   var reopened=new SummaryView(n.library,test,n.FullText(),n.rows[0].AsText(),false);
   reopened.View.Show();reopened.View.UpdateLayout();
   var saved=((FlowDocumentScrollViewer)reopened.View.FindName("result")).Document;
   if(!new System.Windows.Documents.TextRange(saved.ContentStart,saved.ContentEnd).Text.Contains("版本二"))throw new Exception("summary readback");
   reopened.View.Close();
   n.library.Width=760;n.library.Height=560;
   n.library.UpdateLayout();
   Render(content,"../deps/narrow.png",(int)content.ActualWidth,(int)content.ActualHeight,1);
   n.B("filter").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   if(n.cards.Items.Count!=1)throw new Exception("filter");
   n.B("filter").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   n.library.UpdateLayout();
   var edit=Child<TextBox>(n.cards.ItemContainerGenerator.ContainerFromIndex(0),"body");
   edit.SetCurrentValue(TextBox.TextProperty,"编辑测试");
   if(!n.changed||n.rows[0].Body!="编辑测试")throw new Exception("text binding");
   if(!n.SaveText())throw new Exception("save");
   n.Reload();
   if(n.rows[0].Body!="编辑测试"||!n.rows[0].Star)throw new Exception("readback");
   n.B("history").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   if(!n.L<Grid>("drawer").IsVisible)throw new Exception("history button");
   n.library.UpdateLayout();
   if(Child<Button>(n.list.ItemContainerGenerator.ContainerFromIndex(0),"remove")==null)throw new Exception("delete button missing");
   Render(content,"../夜莺删除录音.png",(int)content.ActualWidth,(int)content.ActualHeight,1);
   if(!n.CanRemove(test)||n.CanRemove(n.root)||n.CanRemove(Path.GetFullPath("../deps/sample")))throw new Exception("path check");
   n.exporting=true;if(n.CanRemove(test))throw new Exception("export guard");n.exporting=false;
   n.busy=true;if(n.CanRemove(test))throw new Exception("worker guard");n.busy=false;
   n.recording=true;if(n.CanRemove(test))throw new Exception("record guard");n.recording=false;
   bool asked=false;
   n.RemoveRecording(test,name=>{asked=true;return false;});
   if(!asked||!Directory.Exists(test))throw new Exception("cancel");
   n.B("closeMenu").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   n.recording=true;n.timer.Start();n.Look();n.LibraryTick();
   if(n.B("hold").Visibility!=Visibility.Visible)throw new Exception("pause hidden");
   n.timer.Stop();n.recording=false;n.Look();
   if(Environment.GetEnvironmentVariable("YEYING_TEST_RECYCLE")=="1"){
     var extra=Path.Combine(n.root,"夜莺删除测试-"+Guid.NewGuid().ToString("N"));
     Directory.CreateDirectory(extra);
     File.Copy(Path.Combine(test,"远程.wav"),Path.Combine(extra,"远程.wav"));
     File.WriteAllText(Path.Combine(extra,"逐字稿.txt"),"测试");
     n.Reload(test);
     Console.WriteLine("Testing recycle on a generated fixture");
     n.RemoveRecording(extra,name=>true);
     if(Directory.Exists(extra)||!Directory.Exists(test)||n.selected!=test||n.list.Items.Count!=1)throw new Exception("remove sibling");
     n.RemoveRecording(test,name=>true);
     if(Directory.Exists(test)||n.selected!=null||n.list.Items.Count!=0||n.rows.Count!=0||n.Btn("export").IsEnabled)throw new Exception("remove last");
     Console.WriteLine("Recycled generated fixtures. Empty library and recent list OK.");
   }
   n.library.Close();
   n.Show();
   Console.WriteLine("tray, hide, restore, pin, timer, pause, resume, library OK. "+Process.GetCurrentProcess().WorkingSet64);
   n.Quit();
   return 0;
  }catch(Exception ex){Console.Error.WriteLine(ex.GetType().Name+" "+ex.Message);return 1;}
 }
}
class RunSmoke{
 [STAThread] public static int Main(){return Night.SmokeTest();}
}

