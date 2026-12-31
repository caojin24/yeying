using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

// Use the Windows shell's recycle operation. Never fall back to Directory.Delete.
internal static class ShellRecycle {
 [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface IShellItem {}
 [ComImport, Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface IFileOperation {
   void Advise(); void Unadvise();
   void SetOperationFlags(uint flags);
   void SetProgressMessage(); void SetProgressDialog(); void SetProperties();
   void SetOwnerWindow(IntPtr hwnd);
   void ApplyPropertiesToItem(); void ApplyPropertiesToItems();
   void RenameItem(); void RenameItems(); void MoveItem(); void MoveItems();
   void CopyItem(); void CopyItems();
   void DeleteItem(IShellItem item,IntPtr sink);
   void DeleteItems(); void NewItem();
   void PerformOperations();
   void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
 }
 [DllImport("shell32.dll", CharSet=CharSet.Unicode, ExactSpelling=true, PreserveSig=false)]
 static extern void SHCreateItemFromParsingName(string path,IntPtr context,ref Guid iid,
   out IShellItem item);

 public static bool Move(string path,IntPtr owner) {
   var clsid=new Guid("3AD05575-8857-4850-9277-11B85BDB8E09");
   var iid=typeof(IShellItem).GUID;
   var op=(IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(clsid,true));
   IShellItem item=null;
   try{
     SHCreateItemFromParsingName(path,IntPtr.Zero,ref iid,out item);
     const uint recycle=0x80000,undo=0x20000000,warnPermanent=0x4000,noConfirm=0x10,silent=4;
     op.SetOwnerWindow(owner);
     op.SetOperationFlags(recycle|undo|warnPermanent|noConfirm|silent);
     op.DeleteItem(item,IntPtr.Zero);
     op.PerformOperations();
     bool cancelled;op.GetAnyOperationsAborted(out cancelled);
     if(cancelled)return false;
     if(Directory.Exists(path))throw new IOException("文件夹仍在录音库中，请检查文件是否正在使用。");
     return true;
   }finally{
     if(item!=null)Marshal.ReleaseComObject(item);
     Marshal.ReleaseComObject(op);
   }
 }
}

partial class Night {
 bool CanRemove(string path){
   if(string.IsNullOrEmpty(path)||recording||busy||exporting||path==current||path==pending||IsEncoding(path))return false;
   string full=Path.GetFullPath(path);
   return string.Equals(Path.GetDirectoryName(full),Path.GetFullPath(root),StringComparison.OrdinalIgnoreCase)
     && Directory.Exists(full)
     && (File.GetAttributes(full)&FileAttributes.ReparsePoint)==0
     && (File.GetAttributes(root)&FileAttributes.ReparsePoint)==0
     && (File.Exists(Path.Combine(full,"本地.wav"))||File.Exists(Path.Combine(full,"远程.wav")));
 }
 bool ConfirmRemove(string name){
   string message="将「"+name+"」移到 Windows 回收站？\n\n整个录音文件夹会一起移走，包括完整录音、两路原轨、逐字稿、会议总结、星标和文件夹内的其他文件。\n\n已经单独导出的副本会保留。";
   return MessageBox.Show(library,message,"删除录音",MessageBoxButton.YesNo,
     MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes;
 }
 void RemoveRecording(string path,Func<string,bool> confirm){
   if(library==null||dialog)return;
   dialog=true;
   try{
     if(!CanRemove(path)){
       MessageBox.Show(library,recording||busy||exporting?"请等录音、转写或导出完成后再删除。":"这条录音不可用，请重新打开录音库。","夜莺");
       return;
     }
     string target=Path.GetFullPath(path);
     if(!confirm(Path.GetFileName(target))||!CanRemove(target)||!SaveText())return;
     string keep=selected;
     if(string.Equals(keep,target,StringComparison.OrdinalIgnoreCase)){Halt();keep=null;}
     if(!ShellRecycle.Move(target,new WindowInteropHelper(library).Handle))return;
     Reload(keep);
     Refresh();
   }catch(Exception ex){
     MessageBox.Show(library,"未能完成删除，请检查录音库和回收站。\n"+ex.Message,"夜莺",MessageBoxButton.OK,MessageBoxImage.Warning);
   }finally{dialog=false;}
 }
}
