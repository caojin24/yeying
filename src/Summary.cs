using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Diagnostics;
using System.Windows.Media.Animation;
using System.Windows.Threading;

partial class Night {
 void OpenSummary(){
   if(dialog||busy||recording||exporting||selected==null||!SaveText())return;
   dialog=true;
   try{
     string whole=String.Join("\r\n\r\n",rows.Where(r=>!String.IsNullOrWhiteSpace(r.Body)).Select(r=>r.AsText()));
     string stars=String.Join("\r\n\r\n",rows.Where(r=>r.Star&&!String.IsNullOrWhiteSpace(r.Body)).Select(r=>r.AsText()));
     var window=new SummaryView(library,selected,whole,stars,filtered);
     window.View.ShowDialog();
   }finally{dialog=false;}
 }
 sealed class SummaryView {
   public readonly Window View;
   readonly string dir,whole,stars,exe;
   string saved;
   bool starsOnly,preview,editingPrompt;
   readonly Stopwatch watch=new Stopwatch();
   readonly DispatcherTimer elapsedTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
   readonly ScaleTransform[] pulses=new ScaleTransform[34];
   readonly RotateTransform orbit;
   CancellationTokenSource job;
   T Get<T>(string name) where T:class{return View.FindName(name) as T;}
   Button Btn(string name){return Get<Button>(name);}
   TextBlock Label(string name){return Get<TextBlock>(name);}
   string Material{get{return starsOnly?stars:whole;}}
   public SummaryView(Window owner,string folder,string full,string highlights,bool startStars){
     View=(Window)Xaml("summary");View.Owner=owner;View.Icon=owner.Icon;
     View.Width=Math.Min(View.Width,SystemParameters.WorkArea.Width-10);
     View.Height=Math.Min(View.Height,SystemParameters.WorkArea.Height-10);
     dir=folder;whole=full;stars=highlights;starsOnly=startStars&&stars.Length>0;
     orbit=Get<RotateTransform>("orbit");
     BuildMotion();
     elapsedTimer.Tick+=(s,e)=>Label("elapsed").Text="已用时 "+TimeLabel(watch.Elapsed);
     exe=ClaudeNotes.Find();
     string path=Path.Combine(dir,ClaudeNotes.FileName);
     saved=File.Exists(path)?File.ReadAllText(path):"";
     Label("name").Text=Path.GetFileName(dir);
     Get<TextBox>("focus").TextChanged+=(s,e)=>Label("placeholder").Visibility=Get<TextBox>("focus").Text.Length==0?Visibility.Visible:Visibility.Collapsed;
     Btn("all").Click+=(s,e)=>{starsOnly=false;Update();};
     Btn("stars").Click+=(s,e)=>{starsOnly=true;Update();};
     Btn("switch").Click+=(s,e)=>{preview=!preview;Update();};
     Get<TextBox>("prompt").Text=ClaudeNotes.DefaultPrompt;
     Btn("promptToggle").Click+=(s,e)=>{
       editingPrompt=!editingPrompt;preview=false;Update();
       if(editingPrompt)Get<TextBox>("prompt").Focus();
     };
     Btn("reset").Click+=(s,e)=>{Get<TextBox>("prompt").Text=ClaudeNotes.DefaultPrompt;Get<TextBox>("prompt").ScrollToHome();};
     Btn("generate").Click+=(s,e)=>Generate();
     Btn("stop").Click+=(s,e)=>{if(job!=null)Cancel();else View.Close();};
     Btn("copy").Click+=(s,e)=>{Clipboard.SetText(saved);Btn("copy").Content="已复制";};
     View.Closing+=(s,e)=>{if(job!=null){e.Cancel=true;Cancel();}};
     View.Closed+=(s,e)=>EndMotion();
     View.PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape){View.Close();e.Handled=true;}};
     Update();
     if(exe==null)Status("未找到 Claude CLI，请安装 Claude Code 并登录后重试。",true);
     else if(saved.Length==0)Status("使用本机 Claude CLI，点击发送后才联网。");
     else if(File.GetLastWriteTimeUtc(Path.Combine(dir,"逐字稿.txt"))>File.GetLastWriteTimeUtc(path))
       Status("逐字稿已更新，当前显示的是之前生成的总结。",true);
     else Status("已保存于本场录音目录，重新生成时会备份原总结。");
   }
   void BuildMotion(){
     var bars=Get<StackPanel>("bars");
     var rays=Get<Canvas>("burst");
     for(int i=0;i<12;i++){
       double a=Math.PI*i/6;
       rays.Children.Add(new System.Windows.Shapes.Line{
         Stroke=ColorOf("#CE5F35"),StrokeThickness=3.2,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
         X1=20+3*Math.Cos(a),Y1=20+3*Math.Sin(a),X2=20+17*Math.Cos(a),Y2=20+17*Math.Sin(a)});
     }
     for(int i=0;i<pulses.Length;i++){
       if(i==17)bars.Children.Add(new Border{Width=114});
       int d=i<17?16-i:i-17;
       pulses[i]=new ScaleTransform(1,.4+.35*Math.Cos(d*.95));
       bars.Children.Add(new Border{Width=4,Height=14+(16-d)*2.3,CornerRadius=new CornerRadius(2),
         Margin=new Thickness(2.5,0,2.5,0),Background=ColorOf(d<5?"#E1815B":d<10?"#9B83ED":"#6155E7"),
         Opacity=1-d*.042,RenderTransformOrigin=new Point(.5,.5),RenderTransform=pulses[i]});
     }
   }
   void BeginMotion(){
     watch.Restart();Label("elapsed").Text="已用时 00:00";elapsedTimer.Start();
     Label("phase").Text="正在启动 Claude Code";Label("runningTitle").Text="Claude Code 正在总结";
     if(!SystemParameters.ClientAreaAnimation)return;
     var spin=new DoubleAnimation(0,360,TimeSpan.FromSeconds(2.4)){RepeatBehavior=RepeatBehavior.Forever};
     Timeline.SetDesiredFrameRate(spin,24);
     orbit.BeginAnimation(RotateTransform.AngleProperty,spin);
     for(int i=0;i<pulses.Length;i++){
       int d=i<17?16-i:i-17;
       var pulse=new DoubleAnimation(.18,1,TimeSpan.FromSeconds(.5)){
         AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,BeginTime=TimeSpan.FromMilliseconds(d*57),
         EasingFunction=new SineEase{EasingMode=EasingMode.EaseInOut}};
       Timeline.SetDesiredFrameRate(pulse,24);
       pulses[i].BeginAnimation(ScaleTransform.ScaleYProperty,pulse);
     }
   }
   void EndMotion(){
     watch.Stop();elapsedTimer.Stop();
     orbit.BeginAnimation(RotateTransform.AngleProperty,null);
     foreach(var pulse in pulses)pulse.BeginAnimation(ScaleTransform.ScaleYProperty,null);
   }
   void Cancel(){
     if(job==null||job.IsCancellationRequested)return;
     Btn("stop").IsEnabled=false;Label("runningTitle").Text="正在取消分析";
     Label("phase").Text="等待 Claude Code 退出";job.Cancel();
   }
   void Status(string msg,bool error=false){
     Label("status").Text=msg;Label("status").Foreground=ColorOf(error?"#BD394B":"#536884");
   }
   void Update(){
     bool idle=job==null;
     Btn("all").IsEnabled=idle;Btn("stars").IsEnabled=idle&&stars.Length>0;
     Get<TextBox>("focus").IsEnabled=idle;
     Btn("stars").Background=Btn("all").Background=ColorOf("#EFF3F8");
     Btn("stars").Foreground=Btn("all").Foreground=ColorOf("#536884");
     var scope=Btn(starsOnly?"stars":"all");scope.Background=ColorOf("#E7E7FF");scope.Foreground=ColorOf("#453BD2");
     Label("count").Text=Material.Length.ToString("N0")+" 字符"+(Material.Length>36000?" · 分批处理":"");
     Label("heading").Text=!idle?"生成进度":editingPrompt?"总结提示词":preview?"待发送的逐字稿":saved.Length==0?"会议总结":"已保存的会议总结";
     Btn("promptToggle").IsEnabled=idle;
     Btn("promptToggle").Content=editingPrompt?"完成编辑":"总结提示词";
     Get<DockPanel>("prompts").Visibility=editingPrompt?Visibility.Visible:Visibility.Collapsed;
     Btn("reset").Visibility=editingPrompt?Visibility.Visible:Visibility.Collapsed;
     Btn("switch").Visibility=idle&&!editingPrompt?Visibility.Visible:Visibility.Collapsed;
     Get<Viewbox>("working").Visibility=idle?Visibility.Collapsed:Visibility.Visible;
     Get<Border>("timeChip").Visibility=idle?Visibility.Collapsed:Visibility.Visible;
     Btn("switch").Content=preview?"返回总结":"预览发送内容";
     Btn("copy").IsEnabled=idle&&saved.Length>0&&!preview&&!editingPrompt;
     Btn("generate").Content=!idle?"生成中…":saved.Length==0?"发送并生成":"发送并重新生成";
     Btn("generate").IsEnabled=idle&&exe!=null&&Material.Length>0;
     Btn("stop").Content=idle?"关闭":"取消分析";
     Btn("stop").IsEnabled=true;
     string value=preview?Material:saved;
     var viewer=Get<FlowDocumentScrollViewer>("result");
     if(!idle||editingPrompt){
       viewer.Visibility=Visibility.Collapsed;
       Get<StackPanel>("empty").Visibility=Visibility.Collapsed;
       return;
     }
     viewer.Visibility=value.Length==0?Visibility.Collapsed:Visibility.Visible;
     Get<StackPanel>("empty").Visibility=value.Length==0?Visibility.Visible:Visibility.Collapsed;
     if(value.Length==0)return;
     var doc=new FlowDocument{FontFamily=View.FontFamily,FontSize=14,Foreground=ColorOf("#314461"),PagePadding=new Thickness(1,0,12,5),ColumnWidth=9999};
     foreach(string raw in value.Split('\n')){
       string line=raw.TrimEnd('\r');if(String.IsNullOrWhiteSpace(line))continue;
       bool head=!preview&&line.StartsWith("#");
       if(head)line=line.TrimStart('#',' ');
       if(!preview&&line.StartsWith("- "))line="•  "+line.Substring(2);
       var par=new Paragraph{LineHeight=head?27:23,Margin=new Thickness(0,head?10:0,0,6)};
       if(head){par.FontSize=16;par.Foreground=ColorOf("#302E82");par.FontWeight=FontWeights.Bold;}
       var spans=preview?new[]{line}:line.Split(new[]{"**"},StringSplitOptions.None);
       for(int i=0;i<spans.Length;i++)par.Inlines.Add(new Run(spans[i]){FontWeight=(i%2==1||head)?FontWeights.Bold:FontWeights.Normal});
       doc.Blocks.Add(par);
     }
     viewer.Document=doc;
   }
   async void Generate(){
     if(job!=null||exe==null||Material.Length==0)return;
     await RunAnalysis((q,token)=>ClaudeNotes.Execute(ClaudeNotes.Command(exe),q,token));
   }
   public async Task RunAnalysis(Func<string,CancellationToken,string> ask){
     if(job!=null||Material.Length==0)return;
     string source=Material,focus=Get<TextBox>("focus").Text.Trim();
     string prompt=Get<TextBox>("prompt").Text.Trim();
     bool only=starsOnly;
     var mine=new CancellationTokenSource();job=mine;
     editingPrompt=false;preview=false;Update();BeginMotion();
     Status("完成后自动保存。你可以随时取消分析。");
     var progress=new Progress<string>(msg=>{if(job==mine&&!mine.IsCancellationRequested)Label("phase").Text=msg;});
     try{
       string answer=await Task.Run(()=>ClaudeNotes.Analyze(source,focus,only,
         msg=>((IProgress<string>)progress).Report(msg),mine.Token,
         q=>ask(q,mine.Token),prompt));
       mine.Token.ThrowIfCancellationRequested();
       string report="# 会议总结\r\n\r\n"+(only?"仅星标发言":"全部发言")+" · "+DateTime.Now.ToString("yyyy-MM-dd HH:mm")+" · Claude 生成，请核对原文\r\n\r\n"+answer+"\r\n";
       ClaudeNotes.Save(dir,report);
       saved=report;preview=false;Btn("copy").Content="复制总结";
       Status("生成完成 · 耗时 "+TimeLabel(watch.Elapsed)+" · 已保存为会议总结.md");
     }catch(OperationCanceledException){Status("分析已取消。已发出的内容无法撤回。");}
     catch(InvalidOperationException ex){Status(ex.Message,true);}
     catch(TimeoutException ex){Status(ex.Message,true);}
     catch(Exception){Status("未能启动 Claude 或保存结果，请检查 CLI 和录音目录的写入权限。",true);}
     finally{EndMotion();job=null;mine.Dispose();Update();}
   }
 }
}
