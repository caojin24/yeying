using System;
using System.IO;
using System.IO.Compression;
using System.Security;
using System.Text;

static class ExportFiles {
 static void Entry(ZipArchive pack,string path,string text){
   using(var sw=new StreamWriter(pack.CreateEntry(path).Open(),new UTF8Encoding(false)))sw.Write(text);
 }
 static void Word(string path,string title,string text){
   const string ns="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
   using(var fs=new FileStream(path,FileMode.CreateNew))
   using(var pack=new ZipArchive(fs,ZipArchiveMode.Create)){
     Entry(pack,"[Content_Types].xml","<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/></Types>");
     Entry(pack,"_rels/.rels","<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>");
     var xml=new StringBuilder("<w:document xmlns:w=\""+ns+"\"><w:body>");
     int i=0;
     foreach(var line in ("会议逐字稿    "+title+"\n"+text).Split('\n')){
       string s=line.TrimEnd('\r');bool meta=s.StartsWith("[");
       if(s.Length==0)continue;
       xml.Append("<w:p><w:pPr><w:spacing w:before=\""+(meta?240:70)+"\" w:after=\"60\"/></w:pPr><w:r><w:rPr><w:rFonts w:eastAsia=\"微软雅黑\"/>"+(meta||i==0?"<w:b/>":"")+"<w:color w:val=\""+(meta?"08766B":"18383F")+"\"/><w:sz w:val=\""+(i==0?32:meta?20:23)+"\"/></w:rPr><w:t xml:space=\"preserve\">"+SecurityElement.Escape(s)+"</w:t></w:r></w:p>"); i++;
     }
     Entry(pack,"word/document.xml",xml.Append("<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/></w:sectPr></w:body></w:document>").ToString());
   }
 }
 public static string Run(string src,string root){
   string title=Path.GetFileName(src);
   string dest=Path.Combine(root,title);
   for(int n=2;Directory.Exists(dest);n++)dest=Path.Combine(root,title+" ("+n+")");
   Directory.CreateDirectory(dest);
   foreach(var name in new[]{"完整录音","本地","远程"}){
     string audio=Path.Combine(src,name+".flac");
     if(File.Exists(audio))File.Copy(audio,Path.Combine(dest,Path.GetFileName(audio)));
     else foreach(var part in Parts.Files(Path.ChangeExtension(audio,"wav")))
       File.Copy(part,Path.Combine(dest,Path.GetFileName(part)));
   }
   string summary=Path.Combine(src,ClaudeNotes.FileName);
   if(File.Exists(summary))File.Copy(summary,Path.Combine(dest,ClaudeNotes.FileName));
   string txt=Path.Combine(src,"逐字稿.txt");
   if(File.Exists(txt)){
     string text=File.ReadAllText(txt);
     File.Copy(txt,Path.Combine(dest,"逐字稿.txt"));
     File.WriteAllText(Path.Combine(dest,"逐字稿.md"),"# 会议逐字稿 · "+title+"\r\n\r\n"+text.Replace("\r\n","  \r\n"),Encoding.UTF8);
     Word(Path.Combine(dest,"逐字稿.docx"),title,text);
   }
   return dest;
 }
}
