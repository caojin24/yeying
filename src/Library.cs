using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NAudio.Wave;

public sealed class Speech : INotifyPropertyChanged {
 public event PropertyChangedEventHandler PropertyChanged;
 public Action Edited;
 public int Index;
 public string Stamp;
 public double Seconds;
 public string Time{get{return Stamp.StartsWith("00:")?Stamp.Substring(3):Stamp;}}
 public string Initial{get;set;}
 public string Ink{get;set;}
 public string Tint{get;set;}
 string who="",body="";
 bool star;
 public string Who{get{return who;}set{if(who!=value){who=value;if(Edited!=null)Edited();}}}
 public string Body{get{return body;}set{if(body!=value){body=value;if(Edited!=null)Edited();}}}
 public bool Star{get{return star;}set{star=value;if(PropertyChanged!=null)PropertyChanged(this,new PropertyChangedEventArgs("Star"));}}
 public string AsText(){return (Stamp.Length==0?"":"["+Stamp+"]  "+Who+"\r\n")+Body;}
}
partial class Night {
 Window library;
 ListBox list,cards;
 readonly List<Speech> rows=new List<Speech>();
 bool loading,changed,filtered,syncSeek;
 string selected,audioFile;
 WaveOutEvent player;
 PartReader sound;
 Slider seek;
 TimeSpan length;
 DispatcherTimer playTick;
 readonly float[] levels=new float[66];
 T L<T>(string key) where T:class {return library.FindName(key) as T;}
 TextBlock Text(string key){return L<TextBlock>(key);}
 Button B(string key){return L<Button>(key);}
 void Click(string key,Action run){B(key).Click+=(s,e)=>run();}
 static string TimeLabel(TimeSpan t){return t.TotalHours>=1?Parts.Stamp(t):t.ToString(@"mm\:ss");}
 void Change(){
   if(loading||library==null)return;
   changed=true;Text("saveText").Text="保存修改 *";Text("copyText").Text="复制全文";library.Title="夜莺 · 编辑中";
 }
 void CountSpeakers(){
   Text("people").Text=rows.Where(x=>x.Who.Length>0).Select(x=>x.Who).Distinct().Count()+" 个发言标签";
 }
 string FullText(){return String.Join("\r\n\r\n",rows.Select(x=>x.AsText()))+"\r\n";}
 bool SaveText(){
   if(selected==null||!changed)return true;
   try{
     string f=Path.Combine(selected,"逐字稿.txt");
     if(File.Exists(f)&&!File.Exists(f+".原稿"))File.Copy(f,f+".原稿");
     File.WriteAllText(f,FullText(),Encoding.UTF8);
     changed=false;Text("saveText").Text="已保存";library.Title="夜莺 · 录音库";
     CountSpeakers();return true;
   }catch(Exception e){Alert(e.Message);return false;}
 }
 void Reload(string keep=null){
   if(library==null||!SaveText())return;
   Halt();loading=true;
   var dirs=Sessions().Where(x=>x!=current&&x!=pending).ToArray();
   list.ItemsSource=dirs.Select(x=>Path.GetFileName(x)).ToList();
   list.SelectedIndex=dirs.Length>0?Math.Max(0,Array.IndexOf(dirs,keep)):-1;loading=false;Select();
 }
 void Parse(string raw){
   rows.Clear();
   var pal=new[]{"#5149EB","#05845B","#116DBC","#B04787","#B76013","#653DC3"};
   var tint=new[]{"#E1E5FF","#D1FAE8","#DBF1FF","#FDE4F0","#FFEDD6","#F0E5FF"};
   var speakers=new Dictionary<string,int>();
   var parts=Regex.Split(raw,@"(?m)(?=^\[\d{2,}:\d\d:\d\d\])");
   foreach(string p in parts){
     if(String.IsNullOrWhiteSpace(p))continue;
     var m=Regex.Match(p,@"^\[(\d{2,}:\d\d:\d\d)\][ \t]*([^\r\n]*)\r?\n?");
     string who=m.Groups[2].Value;
     
     
     if(!speakers.ContainsKey(who))speakers[who]=speakers.Count;
     int color=speakers[who]%pal.Length;
     var row=new Speech{Index=rows.Count,Who=who,Body=p.Substring(m.Length).TrimEnd('\r','\n'),Stamp=m.Groups[1].Value,Seconds=Parts.ParseSeconds(m.Groups[1].Value),
       Initial=who.Length==0?"文":who.Substring(0,1),Tint=tint[color],Ink=pal[color],Edited=Change};
     rows.Add(row);
   }
 }
 void Select(){
   if(loading||!SaveText())return;
   Halt();loading=true;filtered=false;
   selected=list.SelectedItem==null?null:Path.Combine(root,list.SelectedItem.ToString());
   string f=selected==null?"":Path.Combine(selected,"逐字稿.txt");
   Parse(File.Exists(f)?File.ReadAllText(f):"");
   string name=selected==null?"新录音":Path.GetFileName(selected);
   DateTime date=selected==null?DateTime.Now:Directory.GetCreationTime(selected);
   DateTime original;
   if(DateTime.TryParseExact(name,"yyyy-MM-dd HH时mm分ss秒",null,System.Globalization.DateTimeStyles.None,out original)){
     date=original; name=original.ToString("M月d日 HH:mm")+" 会议录音";
   }
   Text("title").Text=name;Text("title").ToolTip=name;
   Text("date").Text=date.ToString(date.Date==DateTime.Today?"今天 HH:mm":"MM月dd日 HH:mm");
   audioFile=selected==null?null:new[]{"完整录音","本地","远程"}.Select(s=>Path.Combine(selected,s+".wav")).FirstOrDefault(File.Exists);
   length=TimeSpan.Zero;
   if(audioFile!=null)try{using(var f0=new PartReader(audioFile))length=f0.TotalTime;}catch{audioFile=null;}
   seek.Maximum=Math.Max(.1,length.TotalSeconds);seek.Value=0;
   Text("duration").Text=TimeLabel(length);Text("position").Text="00:00 / "+TimeLabel(length);
   if(selected!=null){
     string bookmark=Path.Combine(selected,"星标.txt");
     if(File.Exists(bookmark))foreach(string s in File.ReadAllLines(bookmark)){
       int i;if(Int32.TryParse(s,out i)&&i>=0&&i<rows.Count)rows[i].Star=true;
     }
     string cues=Path.Combine(selected,"录音标记.txt");
     if(rows.Count>0&&File.Exists(cues)){
       foreach(string s in File.ReadAllLines(cues)){
         int sec;if(Int32.TryParse(s,out sec))At(sec).Star=true;
       }
       StoreStars();File.Move(cues,cues+"."+DateTime.Now.Ticks);
     }
   }
   CountSpeakers();Text("copyText").Text="复制全文";Text("saveText").Text="保存修改";
   changed=false;library.Title="夜莺 · 录音库";
   loading=false;ShowRows();SyncControls();DrawWave(0);
 }
 void ShowRows(){
   var view=rows.Where(x=>!filtered||x.Star).ToList();
   cards.ItemsSource=view;
   if(view.Count>0)cards.ScrollIntoView(view[0]);
   Text("blank").Text=view.Count>0?"":filtered?"还没有星标，点击“全部发言”返回。":busy?"正在本地处理，完成后显示逐字稿。":recording?"正在录音，结束后将自动转写。":selected==null?"点击上方麦克风开始录音，结束后自动生成逐字稿。":"暂无文字，可从右上角菜单重新转写。";
   Text("filterText").Text=filtered?"全部发言":"仅看重点";Text("filterIcon").Text=filtered?"\uE735":"\uE734";
   B("filter").Foreground=ColorOf(filtered?"#BF7004":"#586D90");
 }
 void StoreStars(){
   if(selected!=null)File.WriteAllLines(Path.Combine(selected,"星标.txt"),rows.Where(x=>x.Star).Select(x=>x.Index.ToString()),Encoding.UTF8);
 }
 Speech At(double sec){return rows.LastOrDefault(x=>x.Seconds<=sec)??rows.FirstOrDefault();}
 void Star(Speech row){
   if(row==null)return;
   row.Star=!row.Star;StoreStars();
   if(filtered)ShowRows();
 }
 void Mark(){
   if(recording){
     File.AppendAllText(Path.Combine(current,"录音标记.txt"),((int)timer.Elapsed.TotalSeconds).ToString()+"\r\n");
     Text("markText").Text="已标记";return;
   }
   var row=At(seek.Value);
   if(row!=null){if(!row.Star)Star(row);cards.ScrollIntoView(row);}
 }
 void Halt(){
   if(player!=null){player.Stop();player.Dispose();player=null;}
   if(sound!=null){sound.Dispose();sound=null;}
   if(library!=null&&seek!=null){Text("playIcon").Text="\uE768";seek.Value=0;}
 }
 void PlayAt(double? sec){
   if(audioFile==null||recording||library==null)return;
   try{
     if(player==null){sound=new PartReader(audioFile);player=new WaveOutEvent();player.Init(sound);sound.CurrentTime=TimeSpan.FromSeconds(seek.Value);}
     if(sec.HasValue){sound.CurrentTime=TimeSpan.FromSeconds(Math.Min(sec.Value,length.TotalSeconds));seek.Value=sec.Value;}
     if(!sec.HasValue&&player.PlaybackState==PlaybackState.Playing){player.Pause();Text("playIcon").Text="\uE768";}
     else{if(sound.Position>=sound.Length)sound.Position=0;player.Play();Text("playIcon").Text="\uE769";}
   }catch(Exception e){Halt();Alert("无法播放，请检查输出设备。\n"+e.Message);}
 }
 void DrawWave(float value){
   bool active=recording&&timer.IsRunning;
   if(active){Array.Copy(levels,1,levels,0,levels.Length-1);levels[levels.Length-1]=value;}
   else Array.Clear(levels,0,levels.Length);
   PaintWave(Get<System.Windows.Controls.Primitives.UniformGrid>("miniWave"),active,46);
   if(library!=null)PaintWave(L<System.Windows.Controls.Primitives.UniformGrid>("wave"),active,levels.Length);
 }
 void PaintWave(System.Windows.Controls.Primitives.UniformGrid panel,bool active,int bars){
   for(int i=0;i<bars;i++){
     if(panel.Children.Count<=i)panel.Children.Add(new Border{CornerRadius=new CornerRadius(2),VerticalAlignment=VerticalAlignment.Center,MaxWidth=4,Margin=new Thickness(1,0,1,0)});
     var b=(Border)panel.Children[i];
     float peak=levels[i+levels.Length-bars];
     b.Height=active?4+Math.Min(bars==46?27:36,Math.Sqrt(peak)*38):5+Math.Abs(7*Math.Sin(i*.54)*Math.Cos(i*.22))+i%4;
     b.Background=active&&peak>.001?waveInk:waveIdle;
   }
 }
 readonly Brush waveInk=ColorOf("#6255F3"),waveIdle=ColorOf("#CAD5E5");
 void SyncControls(){
   if(library==null)return;
   B("start").IsEnabled=!busy;B("start").ToolTip=recording?"结束录音":"开始录音";
   Text("micIcon").Text=recording?"\uE71A":"\uE720";
   B("device").IsEnabled=!recording;B("hold").Visibility=recording?Visibility.Visible:Visibility.Collapsed;
   B("hold").Content=timer.IsRunning?"暂停":"继续";
   B("play").IsEnabled=seek.IsEnabled=!recording&&audioFile!=null;
   B("copy").IsEnabled=B("save").IsEnabled=B("filter").IsEnabled=rows.Count>0;
   B("send").IsEnabled=selected!=null&&!exporting;
   B("summary").IsEnabled=!recording&&!busy&&!exporting&&selected!=null&&(rows.Count>0||File.Exists(Path.Combine(selected,ClaudeNotes.FileName)));
   Text("sendText").Text=exporting?"导出中…":"一键导出";
   B("mark").IsEnabled=recording||rows.Count>0;
   Text("markText").Text="标记重点";
   L<System.Windows.Shapes.Ellipse>("lamp").Fill=ColorOf(recording?"#FA3957":"#C9D4E5");
   Text("recState").Text=busy?"正在处理录音":recording?(timer.IsRunning?"录音中":"已暂停"):"准备就绪";
   Text("elapsed").Text=recording?Parts.Stamp(timer.Elapsed):"00:00:00";
   if(rows.Count==0)ShowRows();
   DrawWave(0);
 }
 void LibraryTick(){
   if(recording&&(pop.IsVisible||library!=null))
     DrawWave(Math.Max(tracks[0]==null?0:tracks[0].Peak,tracks[1]==null?0:tracks[1].Peak));
   if(library==null)return;
   if(recording){
     Text("recState").Text=Txt("status").Text;
     Text("elapsed").Text=Parts.Stamp(timer.Elapsed);
   }else if(busy)Text("recState").Text=Txt("status").Text;
 }
 void Library(){
   pop.Hide();
   if(library!=null){library.WindowState=WindowState.Normal;library.Activate();return;}
   library=(Window)Xaml("library");
   library.Width=Math.Min(library.Width,SystemParameters.WorkArea.Width-12);
   library.Height=Math.Min(library.Height,SystemParameters.WorkArea.Height-8);
   library.Icon=Imaging.CreateBitmapSourceFromHIcon(normal.Handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
   L<ContentControl>("logo").Content=Xaml("bird");
   list=L<ListBox>("sessions");cards=L<ListBox>("cards");seek=L<Slider>("seek");
   var drawer=L<Grid>("drawer");
   Click("history",()=>drawer.Visibility=drawer.IsVisible?Visibility.Collapsed:Visibility.Visible);
   Click("closeMenu",()=>drawer.Visibility=Visibility.Collapsed);
   drawer.MouseDown+=(s,e)=>{if(e.OriginalSource==drawer)drawer.Visibility=Visibility.Collapsed;};
   list.SelectionChanged+=(s,e)=>{if(!loading)Select();};
   list.AddHandler(Button.ClickEvent,new RoutedEventHandler((s,e)=>{
     var button=e.OriginalSource as Button;
     if(button==null||(string)button.Tag!="remove")return;
     e.Handled=true;
     var name=button.DataContext as string;
     if(!String.IsNullOrEmpty(name))RemoveRecording(Path.Combine(root,name),ConfirmRemove);
   }));
   list.KeyDown+=(s,e)=>{if(e.Key==Key.Enter)drawer.Visibility=Visibility.Collapsed;};
   list.MouseUp+=(s,e)=>drawer.Visibility=Visibility.Collapsed;
   Click("small",Show);Click("start",Toggle);Click("hold",Pause);Click("device",Settings);
   Click("summary",OpenSummary);
   Click("copy",()=>{Clipboard.SetText(FullText());Text("copyText").Text="已复制";});
   Click("send",()=>Export(selected));
   Click("save",()=>{if(SaveText())Text("saveText").Text="已保存";});
   Click("mark",Mark);Click("filter",()=>{filtered=!filtered;ShowRows();});
   Click("play",()=>PlayAt(null));
   Action open=()=>Process.Start("explorer.exe","\""+(selected??root)+"\"");
   Click("folder",open);
   Click("more",()=>{
     var menu=new ContextMenu();
     var a=new MenuItem{Header="打开录音文件夹"};a.Click+=(s,e)=>open();menu.Items.Add(a);
     var b=new MenuItem{Header="重新转写",IsEnabled=selected!=null&&!busy&&!recording&&!exporting};
     b.Click+=(s,e)=>{if(SaveText()&&MessageBox.Show(library,"原稿会备份。重新生成逐字稿？","夜莺",MessageBoxButton.OKCancel)==MessageBoxResult.OK)ProcessFile(selected);};
     menu.Items.Add(b);menu.Items.Add(new Separator());
     string target=selected;
     var remove=new MenuItem{Header="删除录音…",Foreground=ColorOf("#C72F4A"),IsEnabled=CanRemove(target)};
     remove.Click+=(s,e)=>RemoveRecording(target,ConfirmRemove);
     menu.Items.Add(remove);menu.PlacementTarget=B("more");menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;menu.IsOpen=true;
   });
   cards.AddHandler(Button.ClickEvent,new RoutedEventHandler((s,e)=>{
     var b=e.OriginalSource as Button;if(b==null)return;
     var row=b.DataContext as Speech;if(row==null)return;
     if((string)b.Tag=="star")Star(row);else if((string)b.Tag=="time")PlayAt(row.Seconds);
   }));
   cards.AddHandler(Control.PreviewMouseDoubleClickEvent,new MouseButtonEventHandler((s,e)=>{
     var el=e.OriginalSource as DependencyObject;
     while(el!=null&&el!=cards){
       var tb=el as TextBox;
       if(tb!=null){if((string)tb.Tag=="body")PlayAt(((Speech)tb.DataContext).Seconds);break;}
       el=VisualTreeHelper.GetParent(el);
     }
   }),true);
   library.PreviewKeyDown+=(s,e)=>{
     if(Keyboard.Modifiers==ModifierKeys.Control&&e.Key==Key.S){SaveText();e.Handled=true;}
     if(e.Key==Key.Escape)drawer.Visibility=Visibility.Collapsed;
   };
   library.SizeChanged+=(s,e)=>{
     L<Border>("dateBox").Visibility=library.ActualWidth<885?Visibility.Collapsed:Visibility.Visible;
     Text("smallLabel").Visibility=library.ActualWidth<860?Visibility.Collapsed:Visibility.Visible;
     Text("deviceText").Text=library.ActualWidth<900?"录音设备":"麦克风 + 电脑声音";
   };
   seek.ValueChanged+=(s,e)=>{
     Text("position").Text=TimeLabel(TimeSpan.FromSeconds(seek.Value))+" / "+TimeLabel(length);
     if(sound!=null&&!syncSeek)sound.CurrentTime=TimeSpan.FromSeconds(seek.Value);
   };
   playTick=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(300)};
   playTick.Tick+=(s,e)=>{
     if(sound==null||library==null)return;
     if(!seek.IsMouseCaptureWithin){syncSeek=true;seek.Value=sound.CurrentTime.TotalSeconds;syncSeek=false;}
     if(player.PlaybackState==PlaybackState.Stopped)Text("playIcon").Text="\uE768";
   };
   playTick.Start();
   library.Closing+=(s,e)=>{
     if(!SaveText()){e.Cancel=true;return;}
     playTick.Stop();Halt();library=null;selected=null;list=null;cards=null;seek=null;rows.Clear();
   };
   Reload();library.Show();
 }
}


