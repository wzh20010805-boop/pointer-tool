using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PixelCursor.Core
{
    public sealed class WindowsCursorBackend : ICursorBackend
    {
        private const string RegistryPath=@"Control Panel\Cursors";
        public CursorSnapshot Capture()
        {
            var snapshot=new CursorSnapshot {Version=1,Values=new List<CursorValue>()};
            using(var key=Registry.CurrentUser.OpenSubKey(RegistryPath,false)) {
                var names=key==null?new string[0]:key.GetValueNames();
                foreach(string name in CursorSnapshot.ManagedNames) {
                    bool present=names.Contains(name,StringComparer.OrdinalIgnoreCase);
                    snapshot.Values.Add(CursorValue.FromRegistry(name,present?key.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames):null,present?key.GetValueKind(name):RegistryValueKind.String,present));
                }
            }
            snapshot.Validate(); return snapshot;
        }
        public void Write(CursorSnapshot snapshot)
        {
            snapshot.Validate();
            using(var key=Registry.CurrentUser.CreateSubKey(RegistryPath)) {
                if(key==null) throw new InvalidOperationException("无法写入当前用户鼠标设置。");
                foreach(var value in snapshot.Values) {
                    if(value.Present) key.SetValue(value.Name,value.ToRegistryValue(),value.Kind);
                    else key.DeleteValue(value.Name,false);
                }
                key.Flush();
            }
        }
        public void Reload(int cursorBaseSize)
        {
            Exception sizeError=null;
            try {
                // SPI_SETCURSORBASESIZE. Registry persistence is owned by Write; do not update the
                // accessibility profile or broadcast an intermediate state from this native call.
                if(!SystemParametersInfoW(0x2029,0,new IntPtr(cursorBaseSize),0)) throw new Win32Exception(Marshal.GetLastWin32Error(),"Windows 无法设置光标基础大小。");
                uint actual;
                // SPI_GETCURSORBASESIZE: a successful setter is not sufficient if Windows retained a stale value.
                if(!GetSystemParameterW(0x2028,0,out actual,0)) throw new Win32Exception(Marshal.GetLastWin32Error(),"Windows 无法验证光标基础大小。");
                if(actual!=(uint)cursorBaseSize) throw new InvalidOperationException("Windows 未接受请求的光标基础大小。请求："+cursorBaseSize+"；实际："+actual+"。");
            } catch(Exception e) {
                if(e is OutOfMemoryException||e is StackOverflowException) throw;
                sizeError=e;
            }
            Exception reloadError=null;
            try {
                // Always attempt SPI_SETCURSORS, even if base-size synchronization failed, so a
                // service-level rollback can still restore every cursor role that was written.
                if(!SystemParametersInfoW(0x0057,0,IntPtr.Zero,0x0002)) throw new Win32Exception(Marshal.GetLastWin32Error(),"Windows 无法重新加载光标方案。");
            } catch(Exception e) {
                if(e is OutOfMemoryException||e is StackOverflowException) throw;
                reloadError=e;
            }
            if(sizeError!=null&&reloadError!=null) throw new InvalidOperationException("Windows 无法完整激活光标大小和方案。",new AggregateException(sizeError,reloadError));
            if(sizeError!=null) throw sizeError;
            if(reloadError!=null) throw reloadError;
        }
        public void ValidateCursor(string path)
        {
            if(!File.Exists(path)) throw new FileNotFoundException("光标文件不存在。",path);
            SafeFiles.NoReparse(path);
            // IMAGE_CURSOR, LR_LOADFROMFILE. No LR_SHARED: the temporary handle belongs to this caller.
            IntPtr cursor=LoadImageW(IntPtr.Zero,path,2,0,0,0x0010);
            if(cursor==IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(),"Windows 无法读取光标文件："+path);
            if(!DestroyCursor(cursor)) throw new Win32Exception(Marshal.GetLastWin32Error(),"临时光标句柄释放失败。");
        }
        public CursorSnapshot CreateWindowsDefault()
        {
            var result=Capture();
            foreach(string role in CursorSnapshot.RoleNames) result.Set(role,"",RegistryValueKind.String);
            result.Set("","",RegistryValueKind.String);
            result.Set("Scheme Source",0,RegistryValueKind.DWord);
            result.Set("CursorBaseSize",32,RegistryValueKind.DWord);
            return result;
        }
        [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)] private static extern IntPtr LoadImageW(IntPtr instance,string name,uint type,int width,int height,uint flags);
        [DllImport("user32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool DestroyCursor(IntPtr cursor);
        [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool SystemParametersInfoW(uint action,uint parameter,IntPtr data,uint flags);
        [DllImport("user32.dll",EntryPoint="SystemParametersInfoW",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool GetSystemParameterW(uint action,uint parameter,out uint data,uint flags);
    }
}
