using System;
using System.IO;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Markup;
using Forms=System.Windows.Forms;
using D=System.Drawing;
using Timer=System.Windows.Threading.DispatcherTimer;
using NAudio.Wave;

partial class Night {
 [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h,int id,uint mod,uint key);
 [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h,int id);
 Window pop;
 Forms.NotifyIcon tray;
 IntPtr handle;
 D.Icon normal,live;
 Stopwatch timer=new Stopwatch();
 Capture[] tracks=new Capture[2];
 string[] ids={"",""},labels={"mic","sys"};
 string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"录音库"), current, pending;
 bool recording,busy,exporting,pinned,quitting,dialog;
 DateTime hidden=DateTime.MinValue;
 Timer ticker=new Timer{Interval=TimeSpan.FromMilliseconds(180)};
 T Get<T>(string n)where T:class{return pop.FindName(n) as T;}
 Button Btn(string n){return Get<Button>(n);}
 TextBlock Txt(string n){return Get<TextBlock>(n);}
 static Brush ColorOf(string c){return (Brush)new BrushConverter().ConvertFromString(c);}
 static object Xaml(string name){using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))return XamlReader.Load(s);}
 static void Render(FrameworkElement el,string file,int size,int ht,int scale){
   el.Measure(new Size(size,ht));el.Arrange(new Rect(0,0,size,ht));el.UpdateLayout();
   var image=new RenderTargetBitmap(size*scale,ht*scale,96*scale,96*scale,PixelFormats.Pbgra32);
   image.Render(el);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
   using(var s=File.Create(file))encoder.Save(s);
 }
 static D.Icon Bird(bool red){
   var canvas=new Grid();
   canvas.Children.Add((Viewbox)Xaml("bird"));
   if(red)canvas.Children.Add(new Border{Width=43,Height=43,CornerRadius=new CornerRadius(24),Background=Brushes.OrangeRed,BorderThickness=new Thickness(4),BorderBrush=Brushes.White,VerticalAlignment=VerticalAlignment.Bottom,HorizontalAlignment=HorizontalAlignment.Right});
   canvas.Measure(new Size(100,100));canvas.Arrange(new Rect(0,0,100,100));canvas.UpdateLayout();
   var mem=new MemoryStream();var writer=new BinaryWriter(mem);
   writer.Write((short)0);writer.Write((short)1);writer.Write((short)5);
   int pos=6+5*16;
   foreach(int size in new[]{16,24,32,48,100}){
     var bmp=new RenderTargetBitmap(size,size,96.0*size/100,96.0*size/100,PixelFormats.Pbgra32);bmp.Render(canvas);
     var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));var buf=new MemoryStream();encoder.Save(buf);var bytes=buf.ToArray();
     writer.Write((byte)size);writer.Write((byte)size);writer.Write((short)0);writer.Write((short)1);writer.Write((short)32);
     writer.Write(bytes.Length);writer.Write(pos);long tmp=mem.Position;mem.Position=pos;writer.Write(bytes);pos+=bytes.Length;mem.Position=tmp;
   }
   mem.Position=0;return new D.Icon(mem,32,32);
 }
 [STAThread] static void Main(string[] args){
   Directory.SetCurrentDirectory(AppDomain.CurrentDomain.BaseDirectory);
   if(args.Length>0 && args[0]=="--export"){Console.WriteLine(ExportFiles.Run(args[1],args[2]));return;}
   if(args.Length>0 && args[0]=="--preview"){
     var n=new Night();n.Init(false);
     using(var icon=Bird(false))using(var f=File.Create("../deps/bird.ico"))icon.Save(f);
     Render((FrameworkElement)n.pop.Content,"../夜莺小窗.png",422,433,1);
     Render((Viewbox)Xaml("bird"),"../夜莺标志.png",160,160,2);
     return;
   }
   bool first;
   using(var ev=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\YeyingRecorder_v1",out first)){
     if(!first){ev.Set();return;}
     var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
     var n=new Night();
     app.DispatcherUnhandledException+=(s,e)=>{e.Handled=true;MessageBox.Show(e.Exception.Message,"夜莺");};
     n.Init(true);
     var reg=ThreadPool.RegisterWaitForSingleObject(ev,(o,t)=>n.pop.Dispatcher.BeginInvoke(new Action(n.Show)),null,-1,false);
     app.SessionEnding+=(s,e)=>{if(n.recording)n.Stop(false);n.Quit();};
     app.Run();reg.Unregister(null);
   }
 }
 void Init(bool run){
   pop=(Window)Xaml("pop");
   Get<ContentControl>("bird").Content=Xaml("bird");
   if(run)Directory.CreateDirectory(root);
   string cfg=Path.Combine(root,"devices");
   if(File.Exists(cfg)&&File.ReadAllLines(cfg).Length==2)ids=File.ReadAllLines(cfg);
   for(int i=0;i<2;i++){
     var m=Get<StackPanel>(labels[i]+"Meter");
     foreach(int h in new[]{5,11,17,9,21,14,8,15,6})
       m.Children.Add(new Border{Width=3,Height=h,Margin=new Thickness(0,0,3,0),CornerRadius=new CornerRadius(2),Background=ColorOf("#CCD6E7")});
   }
   DrawWave(0);Btn("export").IsEnabled=false;
   if(!run)return;
   UpdateDevices();
   normal=Bird(false);live=Bird(true);
   tray=new Forms.NotifyIcon{Icon=normal,Text="夜莺 · 单击打开录音",Visible=true};
   var menu=new Forms.ContextMenu();
   menu.MenuItems.Add("打开录音小窗",(s,e)=>Show());
   menu.MenuItems.Add("打开主窗口",(s,e)=>Library());
   menu.MenuItems.Add("退出夜莺",(s,e)=>Quit());
   tray.ContextMenu=menu;
   tray.MouseClick+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left){if(pop.IsVisible)pop.Hide();else if((DateTime.Now-hidden).TotalMilliseconds>260)Show();}};
   pop.Closing+=(s,e)=>{if(!quitting){e.Cancel=true;pop.Hide();}};
   pop.Deactivated+=(s,e)=>{if(!pinned&&!dialog){pop.Hide();hidden=DateTime.Now;}};
   pop.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape)pop.Hide();};
   Get<Grid>("head").MouseLeftButtonDown+=(s,e)=>{if(e.ButtonState==MouseButtonState.Pressed)pop.DragMove();};
   Btn("hide").Click+=(s,e)=>pop.Hide();
   Btn("pin").Click+=(s,e)=>{pinned=!pinned;Btn("pin").Background=pinned?ColorOf("#E8EAFF"):Brushes.Transparent;Btn("pin").ToolTip=pinned?"取消置顶":"置顶小窗";};
   Btn("settings").Click+=(s,e)=>Settings();
   Btn("rec").Click+=(s,e)=>Toggle();
   Btn("pause").Click+=(s,e)=>Pause();
   Btn("last").Click+=(s,e)=>Library();
   Btn("library").Click+=(s,e)=>Library();
   Btn("exit").Click+=(s,e)=>Quit();
   Btn("export").Click+=(s,e)=>Export(Latest());
   handle=new WindowInteropHelper(pop).EnsureHandle();HwndSource.FromHwnd(handle).AddHook(Hot);
   if(!RegisterHotKey(handle,1,0x4003,0x52))Txt("key").Text="";
   RegisterHotKey(handle,2,0x4003,0x50);
   ticker.Tick+=(s,e)=>Tick();ticker.Start();
   Refresh();Show();
 }
 IntPtr Hot(IntPtr h,int msg,IntPtr wp,IntPtr lp,ref bool handled){
   if(msg==0x312&&!dialog){handled=true;if(wp.ToInt32()==1)Toggle();else if(recording)Pause();}
   return IntPtr.Zero;
 }
 void Show(){
   if(dialog)return;
   var pt=Forms.Cursor.Position;var area=Forms.Screen.FromPoint(pt).WorkingArea;
   var matrix=HwndSource.FromHwnd(handle).CompositionTarget.TransformFromDevice;
   var rc=matrix.Transform(new Point(area.Right,area.Bottom));var lt=matrix.Transform(new Point(area.Left,area.Top));
   pop.Left=Math.Max(lt.X-6,Math.Min(rc.X-pop.Width+2,pt.X*matrix.M11-pop.Width/2));
   pop.Top=Math.Max(lt.Y-6,rc.Y-pop.Height+2);
   pop.Topmost=true;pop.Show();pop.Activate();Refresh();
 }
 void UpdateDevices(){
   for(int i=0;i<2;i++){
     var label=Txt(labels[i]+"Name");
     try{
       if(i==0&&ids[0]==Input.DisabledId){
         label.Text="麦克风已关";label.ToolTip="当前仅录电脑声音，可在设置中重新开启麦克风";continue;
       }
       var d=Input.All(i==1).FirstOrDefault(x=>x.Id==ids[i]);
       label.Text=d==null?"设备断开":i==0?"麦克风":"电脑声音";
       label.ToolTip=d==null?"请在设置中重新选择设备":d.Name;
     }catch{label.Text="设备不可用";}
   }
 }
 void Settings(){
   dialog=true;
   try{
     var win=new Window{Owner=pop.IsVisible?pop:library,Title="录音设备",Width=390,Height=326,WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,FontFamily=pop.FontFamily,Background=ColorOf("#F7F9FC")};
     var stack=new StackPanel{Margin=new Thickness(20)};win.Content=stack;
     var box=new ComboBox[2];
     for(int i=0;i<2;i++){
       stack.Children.Add(new TextBlock{Text=i==0?"麦克风 · 你和身边的人":"电脑声音 · 选择通话时使用的扬声器或耳机",Margin=new Thickness(0,0,0,7),FontSize=13});
       var list=Input.All(i==1);
       box[i]=new ComboBox{ItemsSource=list,SelectedIndex=Math.Max(0,list.FindIndex(x=>x.Id==ids[i])),Height=32,Margin=new Thickness(0,0,0,14)};
       stack.Children.Add(box[i]);
     }
     stack.Children.Add(new TextBlock{Text="电脑声音包含该设备播放的通知和音乐。在通话软件里静音后，夜莺仍能录到麦克风。请先告知参会人。",TextWrapping=TextWrapping.Wrap,Foreground=ColorOf("#566D75"),Margin=new Thickness(0,0,0,12)});
     var ok=new Button{Content="保存设备",Height=36,Style=(Style)pop.FindResource(typeof(Button)),Background=ColorOf("#5149EA"),Foreground=Brushes.White};
     stack.Children.Add(ok);ok.Click+=(s,e)=>{for(int i=0;i<2;i++)ids[i]=((Input)box[i].SelectedItem).Id;File.WriteAllLines(Path.Combine(root,"devices"),ids);UpdateDevices();win.Close();};win.ShowDialog();
   }finally{dialog=false;}
 }
 void Quit(){
   if(dialog){Note("请先关闭打开的对话框，再退出夜莺。");return;}
   if(recording||busy||exporting){Alert("请先停止录音并等待处理和导出完成。可按右上角的横线收起。");return;}
   if(encodeJob!=null&&!encodeJob.IsCompleted){encodeJob.Wait(8000);}
   DisposeLiveWorker();
   if(library!=null){library.Close();if(library!=null)return;}
   quitting=true;ticker.Stop();tray.Dispose();UnregisterHotKey(handle,1);UnregisterHotKey(handle,2);Application.Current.Shutdown();
 }
 void Alert(string msg){dialog=true;try{MessageBox.Show(msg,"夜莺",MessageBoxButton.OK,MessageBoxImage.Information,MessageBoxResult.OK,MessageBoxOptions.DefaultDesktopOnly);}finally{dialog=false;}}
 void Note(string msg){tray.ShowBalloonTip(3000,"夜莺",msg,Forms.ToolTipIcon.Info);}
 string[] Sessions(){return Directory.GetDirectories(root).Where(x=>File.Exists(Path.Combine(x,"本地.wav"))||File.Exists(Path.Combine(x,"远程.wav"))).OrderByDescending(x=>x).ToArray();}
 string Latest(){return Sessions().FirstOrDefault(x=>x!=current&&x!=pending);}
 void Refresh(){
   string latest=Latest();Txt("recent").Text=latest==null?"暂无已完成录音":"最近  "+Path.GetFileName(latest).Replace("时",":").Replace("分",":").Replace("秒","");
   Btn("export").IsEnabled=latest!=null&&!exporting&&!busy&&!recording;Txt("exportText").Text=exporting?"正在导出…":"一键导出";
   if(!recording)Txt("status").Text=busy?"正在处理上一场录音":"准备就绪";
 }
}




