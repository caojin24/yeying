using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using SherpaOnnx;

public static class Worker {
 class Turn {
   public double Start, End;
   public int Speaker;
   public string Side, Text;
 }
 sealed class SpeakerTracker {
   readonly List<float[]> centroids=new List<float[]>();
   readonly List<int> counts=new List<int>();
   const float MatchThreshold=0.55f;
   static float Cosine(float[] a,float[] b){
     double dot=0,na=0,nb=0;
     for(int i=0;i<a.Length;i++){dot+=a[i]*b[i];na+=a[i]*a[i];nb+=b[i]*b[i];}
     return (na>0&&nb>0)?(float)(dot/(Math.Sqrt(na)*Math.Sqrt(nb))):0f;
   }
   public int Assign(float[] emb,int fallback){
     if(emb==null||emb.Length==0)return fallback>0?fallback:1;
     int best=-1;float bestSim=-1f;
     for(int c=0;c<centroids.Count;c++){
       float sim=Cosine(emb,centroids[c]);
       if(sim>bestSim){bestSim=sim;best=c;}
     }
     if(best>=0&&bestSim>=MatchThreshold){
       int cnt=counts[best];
       float[] cen=centroids[best];
       for(int k=0;k<cen.Length;k++)cen[k]=(cen[k]*cnt+emb[k])/(cnt+1);
       counts[best]=cnt+1;
       return best+1;
     }
     centroids.Add((float[])emb.Clone());
     counts.Add(1);
     return centroids.Count;
   }
   public void WriteTo(BinaryWriter w){
     w.Write(centroids.Count);
     for(int i=0;i<centroids.Count;i++){
       w.Write(counts[i]);
       w.Write(centroids[i].Length);
       for(int k=0;k<centroids[i].Length;k++)w.Write(centroids[i][k]);
     }
   }
   public void ReadFrom(BinaryReader r){
     centroids.Clear();counts.Clear();
     int n=r.ReadInt32();
     if(n<0||n>200)throw new InvalidDataException();
     for(int i=0;i<n;i++){
       int cnt=r.ReadInt32();
       int dim=r.ReadInt32();
       if(cnt<1||dim<1||dim>4096)throw new InvalidDataException();
       var v=new float[dim];
       for(int k=0;k<dim;k++)v[k]=r.ReadSingle();
       centroids.Add(v);counts.Add(cnt);
     }
   }
 }

 static string folder;
 static bool liveMode;
 static readonly object stateLock=new object();
 static int Threads{get{return Math.Max(2,Math.Min(4,Environment.ProcessorCount));}}
 static void State(string msg){
   if(background)return;
   lock(stateLock){
     try{File.WriteAllText(Path.Combine(folder,"progress"),msg,Encoding.UTF8);}catch(IOException){}
     if(!liveMode)Console.WriteLine(msg);
   }
 }
 static ISampleProvider Mono(PartReader f,int rate){
   ISampleProvider s=f.ToSampleProvider();
   if(s.WaveFormat.Channels==2)s=new StereoToMonoSampleProvider(s);
   if(s.WaveFormat.SampleRate!=rate)s=new WdlResamplingSampleProvider(s,rate);
   return s;
 }
 static DateTime LatestPartWriteUtc(string path){
   DateTime latest=DateTime.MinValue;
   foreach(var p in Parts.Files(path)){
     DateTime t=File.GetLastWriteTimeUtc(p);
     if(t>latest)latest=t;
   }
   return latest;
 }
 static bool FlacUpToDate(string wavPath){
   var dest=Path.ChangeExtension(wavPath,"flac");
   if(!File.Exists(dest))return false;
   var info=new FileInfo(dest);
   if(info.Length<128)return false;
   return info.LastWriteTimeUtc>=LatestPartWriteUtc(wavPath);
 }
 static bool MixUpToDate(string[] paths){
   string mixPath=Path.Combine(folder,"完整录音.wav");
   if(!File.Exists(mixPath))return false;
   DateTime mixTime=LatestPartWriteUtc(mixPath);
   TimeSpan maxDur=TimeSpan.Zero;
   foreach(var p in paths){
     if(LatestPartWriteUtc(p)>mixTime)return false;
     using(var r=new PartReader(p))if(r.TotalTime>maxDur)maxDur=r.TotalTime;
   }
   try{
     using(var mr=new PartReader(mixPath))
       return mr.Length>0&&Math.Abs((mr.TotalTime-maxDur).TotalSeconds)<=1.5;
   }catch{return false;}
 }
 static void Encode(string path){
   if(FlacUpToDate(path))return;
   var dest=Path.ChangeExtension(path,"flac");
   string tmp=dest+"."+Guid.NewGuid().ToString("N")+".tmp";
   try{
     var partFiles=Parts.Files(path).ToList();
     if(partFiles.Count==0)throw new FileNotFoundException("没有找到录音",path);
     if(partFiles.Count==1){
       // Fast direct file path when single WAV (<30 min): avoids pipe copy overhead.
       var args="-s -1 -f -o \""+tmp+"\" \""+partFiles[0]+"\"";
       var info=new ProcessStartInfo(Path.GetFullPath("flac.exe"),args);
       info.UseShellExecute=false;info.CreateNoWindow=true;
       using(var p=Process.Start(info)){
         p.WaitForExit();
         if(p.ExitCode!=0)throw new IOException("FLAC 编码失败，原始 WAV 分段已保留。");
       }
     }else{
       using(var reader=new PartReader(path)){
         var fmt=reader.WaveFormat;
         if(fmt.Encoding!=WaveFormatEncoding.Pcm||fmt.BitsPerSample!=16)
           throw new InvalidDataException("需要 16 位 PCM 录音。");
         var args="-s -1 --force-raw-format --endian=little --sign=signed --bps=16 --channels="+fmt.Channels+
           " --sample-rate="+fmt.SampleRate+" --input-size="+reader.Length+" -o \""+tmp+"\" -";
         var info=new ProcessStartInfo(Path.GetFullPath("flac.exe"),args);
         info.UseShellExecute=false;info.CreateNoWindow=true;info.RedirectStandardInput=true;
         using(var p=Process.Start(info)){
           try{using(var pipe=p.StandardInput.BaseStream)reader.CopyTo(pipe,262144);}
           finally{p.WaitForExit();}
           if(p.ExitCode!=0)throw new IOException("FLAC 编码失败，原始 WAV 分段已保留。");
         }
       }
     }
     if(File.Exists(dest))File.Replace(tmp,dest,null);else File.Move(tmp,dest);
   }finally{if(File.Exists(tmp))try{File.Delete(tmp);}catch{}}
 }
 static void EncodeAll(string[] paths,bool reportState){
   var all=paths.Concat(new[]{Path.Combine(folder,"完整录音.wav")}).Where(p=>File.Exists(p)&&!FlacUpToDate(p)).ToArray();
   if(all.Length==0)return;
   if(reportState)State("无损编码");
   Parallel.ForEach(all,new ParallelOptions{MaxDegreeOfParallelism=Math.Min(3,Math.Max(1,Environment.ProcessorCount))},Encode);
 }
 static void Mix(string[] paths){
   if(MixUpToDate(paths))return;
   var readers=paths.Select(x=>new PartReader(x)).ToList();
   try{
     bool fastPcm=readers.All(r=>r.WaveFormat.Encoding==WaveFormatEncoding.Pcm&&
       r.WaveFormat.BitsPerSample==16&&r.WaveFormat.SampleRate==48000&&
       (r.WaveFormat.Channels==1||r.WaveFormat.Channels==2));
     using(var output=new PartWriter(Path.Combine(folder,"完整录音.wav"),new WaveFormat(48000,16,1))){
       if(fastPcm){
         const int chunkFrames=48000;
         var bufs=readers.Select(r=>new byte[chunkFrames*r.WaveFormat.BlockAlign]).ToArray();
         var chs=readers.Select(r=>r.WaveFormat.Channels).ToArray();
         var outBuf=new byte[chunkFrames*2];
         var gotFrames=new int[readers.Count];
         for(;;){
           int maxF=0;
           for(int k=0;k<readers.Count;k++){
             int got=readers[k].Read(bufs[k],0,bufs[k].Length);
             gotFrames[k]=got/(chs[k]*2);
             if(gotFrames[k]>maxF)maxF=gotFrames[k];
           }
           if(maxF==0)break;
           for(int i=0;i<maxF;i++){
             int sum=0;
             for(int k=0;k<readers.Count;k++){
               if(i>=gotFrames[k])continue;
               byte[] b=bufs[k];
               if(chs[k]==2){
                 int p=i*4;
                 int l=(short)(b[p]|(b[p+1]<<8));
                 int r=(short)(b[p+2]|(b[p+3]<<8));
                 sum+=(l+r)>>1;
               }else{
                 int p=i*2;
                 sum+=(short)(b[p]|(b[p+1]<<8));
               }
             }
             if(sum>32767)sum=32767;else if(sum<-32768)sum=-32768;
             outBuf[i*2]=(byte)sum;outBuf[i*2+1]=(byte)(sum>>8);
           }
           output.Write(outBuf,0,maxF*2);
         }
       }else{
         var streams=readers.Select(f=>Mono(f,48000)).ToList();
         var a=new float[48000];var b=new float[a.Length];
         for(;;){
           Array.Clear(a,0,a.Length);
           int n=streams[0].Read(a,0,a.Length);
           if(streams.Count>1){
             int m=streams[1].Read(b,0,b.Length);n=Math.Max(n,m);
             for(int i=0;i<m;i++)a[i]=Math.Max(-1f,Math.Min(1f,a[i]+b[i]));
           }
           if(n==0)break;
           output.WriteSamples(a,n);
         }
       }
     }
   }finally{foreach(var r in readers)r.Dispose();}
 }

 const int Hz=16000;
 static string[] tracks;
 static bool background;
 static int windowSeconds=Parts.BatchSeconds;
 static long Boundary(int number){return (long)number*windowSeconds*Hz;}
 static string BatchPath(int number){return Path.Combine(folder,"转写缓存",number.ToString("D6")+".bin");}
 class Block {
   public int trackIndex;
   public string side;
   public float[] data;
   public long first;
   public int length;
   public bool audible;
   public List<Turn> turns=new List<Turn>();
 }
 // Work within a bounded window (or full remainder when number<=0).
 static Block ReadBlock(string path,int trackIndex,long first,int number){
   long target=number>0?Boundary(number):long.MaxValue;
   var b=new Block{trackIndex=trackIndex,side=Path.GetFileNameWithoutExtension(path),first=first};
   using(var r=new PartReader(path,(background&&number>0)?target/Hz:0)){
     int rate=r.WaveFormat.SampleRate;
     int ch=r.WaveFormat.Channels;
     r.Position=(first*rate/Hz)*r.WaveFormat.BlockAlign;
     long available=(r.Length-r.Position)/r.WaveFormat.BlockAlign*Hz/rate;
     bool full=number>0&&available>=target-first;
     long wantLong=number>0?Math.Min(target-first,available):available;
     if(wantLong<=0){b.data=new float[0];return b;}
     int want=(int)Math.Min(wantLong,int.MaxValue/4);
     b.data=new float[want];
     if(r.WaveFormat.Encoding==WaveFormatEncoding.Pcm&&r.WaveFormat.BitsPerSample==16&&rate%Hz==0&&(ch==1||ch==2)){
       int ratio=rate/Hz;
       int frameBytes=ratio*r.WaveFormat.BlockAlign;
       byte[] buf=new byte[4096*frameBytes];
       float scale=1f/(32768f*ch*ratio);
       while(b.length<want){
         int askOut=Math.Min(4096,want-b.length);
         int got=r.Read(buf,0,askOut*frameBytes);
         int outS=got/frameBytes;
         if(outS<=0)break;
         int idx=0;
         for(int i=0;i<outS;i++){
           int sum=0;
           for(int k=0;k<ratio*ch;k++){
             sum+=(short)(buf[idx]|(buf[idx+1]<<8));
             idx+=2;
           }
           b.data[b.length++]=sum*scale;
         }
       }
     }else{
       var mono=Mono(r,Hz);
       while(b.length<want){
         int n=mono.Read(b.data,b.length,Math.Min(Hz,want-b.length));
         if(n==0)break;
         b.length+=n;
       }
     }
     if(background&&number>0&&b.length<want-256)throw new IOException("录音数据尚未写入完成。");
     // Prefer a short low-energy pause just before the window mark.
     if(full&&(background||available>want+Hz)&&b.length>5*Hz){
       int cut=b.length;double best=double.MaxValue;
       for(int i=b.length-1600;i>=b.length-4*Hz;i-=320){
         double energy=0;
         for(int j=i;j<i+1600;j++)energy+=Math.Abs(b.data[j]);
         if(energy<best){best=energy;cut=i+800;}
         if(energy<0.05){if(i==b.length-1600)cut=b.length;break;}
       }
       b.length=cut;
     }
     for(int i=0;i<b.length;i++)if(Math.Abs(b.data[i])>.004f){b.audible=true;break;}
   }
   return b;
 }
 // Adaptive RMS energy VAD + silence stripping + long-utterance splitting at quiet dips.
 static List<Tuple<double,double>> DetectSpeech(float[] data,int len){
   const int hop=160; // 10ms
   int frames=len/hop;
   var result=new List<Tuple<double,double>>();
   if(frames==0)return result;
   var rms=new float[frames];
   float maxRms=0;
   for(int f=0;f<frames;f++){
     double s=0;int off=f*hop;
     for(int j=0;j<hop;j++){float v=data[off+j];s+=v*v;}
     float rv=(float)Math.Sqrt(s/hop);
     rms[f]=rv;
     if(rv>maxRms)maxRms=rv;
   }
   if(maxRms<0.005f)return result;
   var sorted=(float[])rms.Clone();
   Array.Sort(sorted);
   float noise=Math.Min(0.012f,sorted[(int)(frames*0.10)]);
   float thresh=Math.Max(0.0055f,Math.Min(maxRms*0.35f,noise*2.5f+0.0035f));

   const int minOn=18,minOff=40; // 180ms speech onset, 400ms pause
   bool active=false;int start=0,quiet=0,onset=0;
   var raw=new List<Tuple<int,int>>();
   for(int f=0;f<frames;f++){
     bool voiced=rms[f]>thresh;
     if(!active){
       if(voiced){if(onset==0)start=f;onset++;if(onset>=minOn){active=true;quiet=0;}}
       else onset=0;
     }else{
       if(voiced)quiet=0;
       else{quiet++;if(quiet>=minOff){raw.Add(Tuple.Create(start,f-quiet));active=false;onset=0;}}
     }
   }
   if(active)raw.Add(Tuple.Create(start,frames));

   foreach(var seg in raw){
     int s=seg.Item1,e=seg.Item2;
     while(e-s>2200){
       int bestPos=s+1800;float bestE=float.MaxValue;
       for(int p=s+1300;p<Math.Min(e-200,s+2200);p+=5){
         float avg=0;for(int k=0;k<20&&p+k<e;k++)avg+=rms[p+k];
         if(avg<bestE){bestE=avg;bestPos=p+10;}
       }
       result.Add(Tuple.Create(s*0.01,bestPos*0.01));
       s=bestPos;
     }
     if(e-s>=minOn)result.Add(Tuple.Create(s*0.01,e*0.01));
   }
   return result;
 }
 static float[] ExtractEmbedding(float[] data,int len,double startSec,double endSec,SpeakerEmbeddingExtractor ext){
   int s=Math.Max(0,(int)(startSec*Hz));
   int e=Math.Min(len,(int)(endSec*Hz));
   int dur=e-s;
   if(dur<(int)(0.45*Hz))return null;
   const int cap=(int)(2.5*Hz);
   int takeStart=s,takeLen=Math.Min(dur,cap);
   if(dur>cap){
     double bestE=-1;
     for(int pos=s;pos<=e-cap;pos+=Hz/2){
       double en=0;for(int k=0;k<cap;k+=16)en+=Math.Abs(data[pos+k]);
       if(en>bestE){bestE=en;takeStart=pos;}
     }
   }
   var clip=new float[takeLen];
   Array.Copy(data,takeStart,clip,0,takeLen);
   using(var st=ext.CreateStream()){
     st.AcceptWaveform(Hz,clip);
     st.InputFinished();
     return ext.Compute(st);
   }
 }
 // Compute pitch-periodicity voicing strength in human pitch band (80-350Hz) to reject clicks/bumps/static.
 static bool HasSpeechVoicing(float[] data,int i0,int i1){
   const int win=320,step=160; // 20ms window, 10ms hop
   var scores=new List<float>();
   int voiced=0;
   for(int pos=i0;pos+win+200<=i1;pos+=step){
     double e0=0;
     for(int j=0;j<win;j++){double v=data[pos+j];e0+=v*v;}
     if(e0<1e-5)continue;
     double diffE=0;
     for(int j=1;j<win;j++){double d=data[pos+j]-data[pos+j-1];diffE+=d*d;}
     double hfRatio=diffE/e0;
     if(hfRatio<=0.015||hfRatio>=1.6){scores.Add(0f);continue;}
     double best=0;
     for(int lag=46;lag<=200;lag+=2){
       double dot=0,e1=0;
       for(int j=0;j<win;j+=2){
         double a=data[pos+j],b=data[pos+lag+j];
         dot+=a*b;e1+=b*b;
       }
       double norm=Math.Sqrt((e0*0.5)*e1);
       if(norm>1e-7){double r=dot/norm;if(r>best)best=r;}
     }
     float sc=(float)best;
     scores.Add(sc);
     if(sc>=0.55f)voiced++;
   }
   if(scores.Count==0)return false;
   scores.Sort();scores.Reverse();
   int k=Math.Min(5,scores.Count);
   float topAvg=0;for(int i=0;i<k;i++)topAvg+=scores[i];
   topAvg/=k;
   return voiced>=8&&topAvg>=0.62f;
 }
 static float SegmentRms(float[] data,int i0,int i1){
   if(i1<=i0)return 0f;
   double s=0;
   for(int i=i0;i<i1;i++){double v=data[i];s+=v*v;}
   return (float)Math.Sqrt(s/(i1-i0));
 }
 static void AnalyzeFast(Block b,Block remotePeer,SpeakerEmbeddingExtractor ext,SpeakerTracker tracker){
   if(!b.audible||b.length<1600)return;
   State("区分发言人 · "+b.side);
   var segs=DetectSpeech(b.data,b.length);
   if(segs.Count==0)return;
   bool isLocal=b.side=="本地";
   Turn prev=null;
   int lastSpk=1;
   foreach(var seg in segs){
     int i0=Math.Max(0,(int)(seg.Item1*Hz));
     int i1=Math.Min(b.length,(int)(seg.Item2*Hz));
     if(isLocal){
       if(remotePeer!=null&&remotePeer.length>0){
         long abs0=b.first+i0,abs1=b.first+i1;
         int r0=(int)Math.Max(0,abs0-remotePeer.first);
         int r1=(int)Math.Min(remotePeer.length,abs1-remotePeer.first);
         if(r1-r0>=1600){
           float locRms=SegmentRms(b.data,i0,i1);
           float remRms=SegmentRms(remotePeer.data,r0,r1);
           if(remRms>0.03f&&locRms<remRms*0.22f&&locRms<0.035f)continue;
         }
       }
       if(!HasSpeechVoicing(b.data,i0,i1))continue;
     }
     var emb=ExtractEmbedding(b.data,b.length,seg.Item1,seg.Item2,ext);
     int who=tracker.Assign(emb,lastSpk);
     lastSpk=who;
     if(prev!=null&&prev.Speaker==who&&seg.Item1-prev.End<0.70&&seg.Item2-prev.Start<22.0)
       prev.End=Math.Max(prev.End,seg.Item2);
     else{
       prev=new Turn{Speaker=who,Start=seg.Item1,End=seg.Item2};
       b.turns.Add(prev);
     }
   }
 }
 static OfflineRecognizer CreateRecognizer(int numThreads){
   var config=new OfflineRecognizerConfig();
   config.ModelConfig.SenseVoice.Model="models/model.int8.onnx";
   config.ModelConfig.SenseVoice.Language="auto";
   config.ModelConfig.SenseVoice.UseInverseTextNormalization=1;
   config.ModelConfig.NumThreads=numThreads;
   config.ModelConfig.Tokens="models/tokens.txt";
   return new OfflineRecognizer(config);
 }
 static SpeakerEmbeddingExtractor CreateEmbedder(int numThreads){
   var cfg=new SpeakerEmbeddingExtractorConfig();
   cfg.Model="models/embed.onnx";
   cfg.NumThreads=numThreads;
   return new SpeakerEmbeddingExtractor(cfg);
 }
 class AsrJob {
   public Block block;
   public Turn turn;
   public int cur,len;
   public string text;
 }
 static List<AsrJob> BuildAsrJobs(Block[] voiced){
   var jobs=new List<AsrJob>();
   foreach(var b in voiced)foreach(var t in b.turns){
     int cur=(int)(Math.Max(0,t.Start-.13)*Hz);
     int end=Math.Min(b.length,(int)((t.End+.14)*Hz));
     while(cur<t.End*Hz){
       int len=Math.Min(end-cur,25*Hz);
       if(len<100)break;
       if(cur+len<end){
         double best=double.MaxValue;
         for(int j=17*Hz;j<25*Hz-1600;j+=800){
           double en=0;for(int k=0;k<1600;k++)en+=Math.Abs(b.data[cur+j+k]);
           if(en<best){best=en;len=j+800;}
         }
       }
       jobs.Add(new AsrJob{block=b,turn=t,cur=cur,len=len});
       cur+=len;
     }
   }
   return jobs;
 }
 static List<Turn> DecodeJobs(List<AsrJob> jobs,OfflineRecognizer[] recs){
   int total=jobs.Count;
   if(total==0)return new List<Turn>();
   if(recs.Length==1){
     var rec=recs[0];
     for(int i=0;i<total;i++){
       State("离线转写 · "+(i+1)+" / "+total);
       var j=jobs[i];
       var audio=new float[j.len];Array.Copy(j.block.data,j.cur,audio,0,j.len);
       using(var stream=rec.CreateStream()){
         stream.AcceptWaveform(Hz,audio);rec.Decode(stream);
         j.text=(stream.Result.Text??"").Trim();
       }
     }
   }else{
     int done=0;
     Parallel.For(0,recs.Length,workerIdx=>{
       var rec=recs[workerIdx];
       for(int i=workerIdx;i<total;i+=recs.Length){
         var j=jobs[i];
         var audio=new float[j.len];Array.Copy(j.block.data,j.cur,audio,0,j.len);
         using(var stream=rec.CreateStream()){
           stream.AcceptWaveform(Hz,audio);rec.Decode(stream);
           j.text=(stream.Result.Text??"").Trim();
         }
         int c=System.Threading.Interlocked.Increment(ref done);
         if(c%2==0||c==total)State("离线转写 · "+c+" / "+total);
       }
     });
   }
   var result=new List<Turn>();
   foreach(var j in jobs){
     if(!string.IsNullOrEmpty(j.text)&&j.text.Any(char.IsLetterOrDigit)){
       result.Add(new Turn{
         Start=j.block.first/(double)Hz+Math.Max(j.turn.Start,j.cur/(double)Hz),
         Side=j.block.side,
         Speaker=j.turn.Speaker,
         Text=j.text
       });
     }
   }
   return result;
 }
 static List<Turn> RecognizeBlocks(Block[] blocks,SpeakerEmbeddingExtractor ext,OfflineRecognizer[] recs,SpeakerTracker[] trackers){
   var voiced=blocks.Where(b=>b.audible&&b.length>=1600).ToArray();
   if(voiced.Length==0)return new List<Turn>();
   var remotePeer=blocks.FirstOrDefault(b=>b.side=="远程");
   foreach(var b in voiced)AnalyzeFast(b,b.side=="本地"?remotePeer:null,ext,trackers[b.trackIndex]);
   var jobs=BuildAsrJobs(voiced);
   return DecodeJobs(jobs,recs);
 }

 const int Version=2;
 static long[] Load(int number,List<Turn> dest,SpeakerTracker[] trackers){
   if(number==0)return new long[tracks.Length];
   using(var r=new BinaryReader(File.OpenRead(BatchPath(number)))){
     if(r.ReadInt32()!=Version||r.ReadInt32()!=number||r.ReadInt32()!=tracks.Length)throw new InvalidDataException();
     long[] ends=new long[tracks.Length];
     for(int i=0;i<ends.Length;i++){
       ends[i]=r.ReadInt64();
       if(ends[i]<Boundary(number)-5*Hz||ends[i]>Boundary(number))throw new InvalidDataException();
     }
     for(int i=0;i<tracks.Length;i++){
       if(trackers!=null)trackers[i].ReadFrom(r);
       else new SpeakerTracker().ReadFrom(r);
     }
     int count=r.ReadInt32();
     if(count<0||count>100000)throw new InvalidDataException();
     for(int j=0;j<count;j++)dest.Add(new Turn{Start=r.ReadDouble(),Side=r.ReadString(),Speaker=r.ReadInt32(),Text=r.ReadString()});
     if(r.BaseStream.Position!=r.BaseStream.Length)throw new InvalidDataException();
     return ends;
   }
 }
 static void SaveBatch(int number,long[] ends,List<Turn> result,SpeakerTracker[] trackers){
   string path=BatchPath(number);
   Directory.CreateDirectory(Path.GetDirectoryName(path));
   string tmp=path+"."+Guid.NewGuid().ToString("N");
   try{
     using(var w=new BinaryWriter(File.Create(tmp))){
       w.Write(Version);w.Write(number);w.Write(tracks.Length);
       foreach(var e in ends)w.Write(e);
       for(int i=0;i<tracks.Length;i++)trackers[i].WriteTo(w);
       w.Write(result.Count);
       foreach(var t in result){w.Write(t.Start);w.Write(t.Side);w.Write(t.Speaker);w.Write(t.Text);}
     }
     if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
   }finally{if(File.Exists(tmp))try{File.Delete(tmp);}catch{}}
 }
 static void WriteTranscript(List<Turn> result,int cleanBatches){
   string dest=Path.Combine(folder,"逐字稿.txt");
   string tmp=dest+"."+Guid.NewGuid().ToString("N");
   var lines=result.OrderBy(t=>t.Start).Select(t=>"["+Parts.Stamp(TimeSpan.FromSeconds(t.Start))+"]  "+t.Side+" · "+(t.Speaker==0?"未区分":"发言人 "+t.Speaker)+"\r\n"+t.Text+"\r\n").ToArray();
   File.WriteAllLines(tmp,lines,Encoding.UTF8);
   if(File.Exists(dest))File.Replace(tmp,dest,Path.Combine(folder,"逐字稿备份-"+DateTime.Now.Ticks+".txt"));
   else File.Move(tmp,dest);
   for(int n=1;n<=cleanBatches;n++)try{File.Delete(BatchPath(n));}catch(IOException){}catch(UnauthorizedAccessException){}
   State(lines.Length==0?"未识别到语音":"转写完成");
 }
 static void Batch(int number){
   if(number<1||tracks.Length<1)throw new InvalidDataException();
   var trackers=Enumerable.Range(0,tracks.Length).Select(_=>new SpeakerTracker()).ToArray();
   var starts=Load(number-1,new List<Turn>(),trackers);
   var blocks=tracks.Select((p,i)=>ReadBlock(p,i,starts[i],number)).ToArray();
   List<Turn> result;
   using(var ext=CreateEmbedder(Threads))
   using(var rec=CreateRecognizer(Threads))
     result=RecognizeBlocks(blocks,ext,new[]{rec},trackers);
   SaveBatch(number,blocks.Select(b=>b.first+b.length).ToArray(),result,trackers);
 }
 static void LiveLoop(){
   try{Process.GetCurrentProcess().PriorityClass=ProcessPriorityClass.BelowNormal;}catch(System.ComponentModel.Win32Exception){}
   background=true;
   var trackers=Enumerable.Range(0,tracks.Length).Select(_=>new SpeakerTracker()).ToArray();
   var starts=new long[tracks.Length];
   var allTurns=new List<Turn>();
   int maxBatch=0;
   using(var ext=CreateEmbedder(Threads))
   using(var rec=CreateRecognizer(Threads)){
     var recs=new[]{rec};
     Console.WriteLine("ready");Console.Out.Flush();
     string line;
     while((line=Console.ReadLine())!=null){
       line=line.Trim();
       if(line.Length==0)continue;
       if(line=="quit")break;
       if(line.StartsWith("batch ")){
         int n=int.Parse(line.Substring(6));
         if(n!=maxBatch+1)throw new InvalidDataException("unexpected batch "+n);
         var blocks=tracks.Select((p,i)=>ReadBlock(p,i,starts[i],n)).ToArray();
         var batchTurns=RecognizeBlocks(blocks,ext,recs,trackers);
         for(int i=0;i<blocks.Length;i++)starts[i]+=blocks[i].length;
         allTurns.AddRange(batchTurns);
         SaveBatch(n,starts,batchTurns,trackers);
         maxBatch=n;
         Console.WriteLine("ok "+n);Console.Out.Flush();
       }else if(line=="finish"){
         try{Process.GetCurrentProcess().PriorityClass=ProcessPriorityClass.Normal;}catch(System.ComponentModel.Win32Exception){}
         background=false;
         State("正在收尾转写");
         // Run Fast Mix concurrently while transcribing only the final <30s tail!
         var mixTask=Task.Run(()=>Mix(tracks));
         for(int n=maxBatch+1;;n++){
           var blocks=tracks.Select((p,i)=>ReadBlock(p,i,starts[i],n)).ToArray();
           if(blocks.All(b=>b.length==0))break;
           allTurns.AddRange(RecognizeBlocks(blocks,ext,recs,trackers));
           for(int i=0;i<blocks.Length;i++)starts[i]+=blocks[i].length;
         }
         mixTask.GetAwaiter().GetResult();
         WriteTranscript(allTurns,maxBatch);
         Console.WriteLine("done");Console.Out.Flush();
         return;
       }
     }
   }
 }
 static void Finish(int ready){
   var result=new List<Turn>();
   var trackers=Enumerable.Range(0,tracks.Length).Select(_=>new SpeakerTracker()).ToArray();
   long[] starts=new long[tracks.Length];
   int used=0;
   for(int n=1;n<=ready;n++){
     var saved=new List<Turn>();
     var nextTrackers=Enumerable.Range(0,tracks.Length).Select(_=>new SpeakerTracker()).ToArray();
     try{
       var ends=Load(n,saved,nextTrackers);
       for(int i=0;i<tracks.Length;i++)
         using(var r=new PartReader(tracks[i]))if(ends[i]>r.Length/r.WaveFormat.BlockAlign*Hz/r.WaveFormat.SampleRate)throw new InvalidDataException();
       starts=ends;trackers=nextTrackers;
       result.AddRange(saved);used=n;
     }catch(Exception){break;}
   }
   State("已复用 "+used+" 批转写");
   Console.WriteLine("reused="+used);

   // Estimate remaining audio duration across tracks to decide single vs dual parallel ASR.
   long remainSamples=0;
   for(int i=0;i<tracks.Length;i++){
     using(var r=new PartReader(tracks[i])){
       long totalS=r.Length/r.WaveFormat.BlockAlign*Hz/r.WaveFormat.SampleRate;
       if(totalS>starts[i])remainSamples=Math.Max(remainSamples,totalS-starts[i]);
     }
   }
   if(remainSamples>0){
     bool useDual=remainSamples>120L*Hz&&Environment.ProcessorCount>=4;
     using(var ext=CreateEmbedder(Threads)){
       // Read and diarize all remaining audio in large chunks (5-min blocks for bounded RAM, models loaded ONCE).
       var recs=useDual
         ?new[]{CreateRecognizer(2),CreateRecognizer(2)}
         :new[]{CreateRecognizer(Threads)};
       try{
         long chunkStep=300L*Hz;
         while(true){
           var blocks=new Block[tracks.Length];
           for(int i=0;i<tracks.Length;i++){
             long totalS;
             using(var r=new PartReader(tracks[i]))totalS=r.Length/r.WaveFormat.BlockAlign*Hz/r.WaveFormat.SampleRate;
             if(starts[i]>=totalS){blocks[i]=new Block{trackIndex=i,side=Path.GetFileNameWithoutExtension(tracks[i]),first=starts[i],data=new float[0]};continue;}
             int targetWindow=(int)((starts[i]+chunkStep+windowSeconds*Hz-1)/(windowSeconds*Hz));
             blocks[i]=ReadBlock(tracks[i],i,starts[i],targetWindow);
           }
           if(blocks.All(b=>b.length==0))break;
           result.AddRange(RecognizeBlocks(blocks,ext,recs,trackers));
           for(int i=0;i<blocks.Length;i++)starts[i]+=blocks[i].length;
         }
       }finally{foreach(var r in recs)r.Dispose();}
     }
   }
   WriteTranscript(result,ready);
 }
 static int Main(string[] args){
   Directory.SetCurrentDirectory(AppDomain.CurrentDomain.BaseDirectory);
   if(args.Length<1||args.Length>3)return 2;
   folder=Path.GetFullPath(args[0]);
   string mode=args.Length>=2?args[1]:"";
   background=mode=="--batch"||mode=="--live"||mode=="--encode-bg";
   tracks=new[]{"本地","远程"}.Select(x=>Path.Combine(folder,x+".wav")).Where(File.Exists).ToArray();
   try{
     if(tracks.Length==0)throw new Exception("没有可用音轨");
     if(mode=="--live"){
       liveMode=true;LiveLoop();return 0;
     }
     if(mode=="--encode"||mode=="--encode-bg"){
       if(mode=="--encode-bg")try{Process.GetCurrentProcess().PriorityClass=ProcessPriorityClass.BelowNormal;}catch(System.ComponentModel.Win32Exception){}
       Mix(tracks);
       EncodeAll(tracks,mode=="--encode");
       return 0;
     }
     if(mode=="--batch"){
       try{Process.GetCurrentProcess().PriorityClass=ProcessPriorityClass.BelowNormal;}catch(System.ComponentModel.Win32Exception){}
       Batch(int.Parse(args[2]));return 0;
     }
     int ready=mode=="--finish"&&args.Length==3?int.Parse(args[2]):0;
     State("保存无损音频");
     Mix(tracks);
     var encodeTask=Task.Run(()=>EncodeAll(tracks,false));
     Finish(ready);
     encodeTask.GetAwaiter().GetResult();
     return 0;
   }catch(Exception e){
     try{File.WriteAllText(Path.Combine(folder,background?"后台转写.log":"error.log"),e.ToString());State("处理失败，原始音频已保留");}catch{}
     return 1;
   }
 }
}
