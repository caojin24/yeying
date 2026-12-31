using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Linq;
class ClaudeTest {
 static string sample="小林周五前提交预算";
 static string answer="## 行动项\n- 小林周五前提交预算 [00:01:20]";
 static volatile bool received;
 static void Serve(TcpListener listener) {
   while(true)try{
     using(var client=listener.AcceptTcpClient())
     using(var net=client.GetStream()){
       Console.WriteLine("connection"); net.ReadTimeout=12000;
       var header=new StringBuilder();
       while(header.Length<65536){
         int b=net.ReadByte();if(b<0)return;header.Append((char)b);
         if(b==10&&header.ToString().EndsWith("\r\n\r\n"))break;
       }
       var lines=header.ToString().Split('\n');
       var field=lines.FirstOrDefault(x=>x.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase));
       int count=field==null?0:int.Parse(field.Split(':')[1]);
       byte[] body=new byte[count];
       for(int n=0;n<count;){int got=net.Read(body,n,count-n);if(got<=0)return;n+=got;}
       string data=Encoding.UTF8.GetString(body);Console.WriteLine("received bytes="+body.Length);
       if(data.Contains(sample)&&data.Contains("会议记录员")&&!data.Contains("\"name\":\"Bash\"")&&!data.Contains("\"name\":\"Read\""))received=true;
       string response="{\"id\":\"msg_mock\",\"type\":\"message\",\"role\":\"assistant\",\"content\":[{\"type\":\"text\",\"text\":\"## 行动项\\n- 小林周五前提交预算 [00:01:20]\"}],\"model\":\"claude-sonnet-4-6\",\"stop_reason\":\"end_turn\",\"stop_sequence\":null,\"usage\":{\"input_tokens\":50,\"output_tokens\":21}}";
       bool stream=data.Contains("\"stream\":true");
       if(stream)response="event: message_start\ndata: {\"type\":\"message_start\",\"message\":{\"id\":\"msg_test\",\"type\":\"message\",\"role\":\"assistant\",\"model\":\"claude-sonnet-4-6\",\"content\":[],\"stop_reason\":null,\"stop_sequence\":null,\"usage\":{\"input_tokens\":50,\"output_tokens\":1}}}\n\n"+
        "event: content_block_start\ndata: {\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"text\",\"text\":\"\"}}\n\n"+
        "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"## 行动项\\n- 小林周五前提交预算 [00:01:20]\"}}\n\n"+
        "event: content_block_stop\ndata: {\"type\":\"content_block_stop\",\"index\":0}\n\nevent: message_delta\ndata: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"end_turn\",\"stop_sequence\":null},\"usage\":{\"output_tokens\":21}}\n\nevent: message_stop\ndata: {\"type\":\"message_stop\"}\n\n";
       var bytes=Encoding.UTF8.GetBytes(response);
       var headers=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: "+(stream?"text/event-stream":"application/json")+"\r\nContent-Length: "+bytes.Length+"\r\nConnection: close\r\n\r\n");
       net.Write(headers,0,headers.Length);net.Write(bytes,0,bytes.Length);
     }
   }catch(Exception e){Console.WriteLine(e.Message);return;}
 }
 static int Main(){
   var l=new TcpListener(IPAddress.Loopback,0);l.Start();
   string dir=Path.GetFullPath("deps/claude-mock-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
   try{
     Task.Run(()=>Serve(l));
     var exe=ClaudeNotes.Find();
     if(exe==null)throw new Exception("no exe");
     var info=ClaudeNotes.Command(exe);
     var env=info.EnvironmentVariables;
     env.Clear();
     foreach(string key in new[]{"PATH","PATHEXT","SYSTEMROOT","WINDIR","COMSPEC","TEMP","TMP","ProgramFiles","ProgramFiles(x86)"})
        env[key]=Environment.GetEnvironmentVariable(key);
     foreach(string key in new[]{"USERPROFILE","HOME","APPDATA","LOCALAPPDATA","CLAUDE_CONFIG_DIR"})env[key]=dir;
     info.WorkingDirectory=dir;info.Arguments+=" --debug-file mock-debug.txt";
     env["ANTHROPIC_AUTH_TOKEN"]="fake-local-test";env["CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC"]="1";
     env["ANTHROPIC_BASE_URL"]="http://127.0.0.1:"+((IPEndPoint)l.LocalEndpoint).Port;
     env["DISABLE_AUTOUPDATER"]="1";env["NO_PROXY"]="127.0.0.1,localhost";
     using(var c=new CancellationTokenSource(35000)){
       string result=ClaudeNotes.Analyze("[00:01:20] 测试甲\n"+sample,"交付期限",false,Console.WriteLine,c.Token,q=>ClaudeNotes.Execute(info,q,c.Token));
       if(!received||result!=answer)throw new Exception("response or prompt mismatch, received="+received+" result length="+result.Length);
       ClaudeNotes.Save(dir,result);
       if(File.ReadAllText(Path.Combine(dir,ClaudeNotes.FileName))!=answer)throw new Exception("storage");
       Console.WriteLine("Real CLI -> loopback fixture -> UTF-8 Markdown OK");
     }
     int calls=0;
     ClaudeNotes.Analyze(new string('字',86000),"",true,s=>{},CancellationToken.None,q=>{calls++;return answer;});
     if(calls!=4)throw new Exception("chunk count");
     Console.WriteLine("3 chunks + 1 synthesis OK");
     return 0;
   }catch(Exception ex){Console.Error.WriteLine(ex.Message);return 1;}finally{l.Stop();}
 }
}

