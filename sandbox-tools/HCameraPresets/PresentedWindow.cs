using System;
using System.Runtime.InteropServices;
using System.Text;

namespace KKModKit.HCameraPresets
{
    // Read only this game's presented client area. A positive DIB height gives
    // the same bottom-up layout as Unity ReadPixels, including on high DPI.
    internal sealed class PresentedWindow : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Header
        {
            public int size,width,height;
            public short planes,bits;
            public int compression,bytes,x,y,colors,important;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Bounds { public int left,top,right,bottom; }
        private delegate bool Visit(IntPtr handle,IntPtr context);
        [DllImport("user32.dll")] private static extern bool EnumWindows(Visit visit,IntPtr context);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr h,StringBuilder name,int n);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h,out Bounds bounds);
        [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr h,IntPtr dc,uint flags);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc,ref Header info,uint usage,out IntPtr data,IntPtr section,uint offset);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool GdiFlush();
        private IntPtr handle,dc,bitmap,previous,data;
        private readonly int width,height,pid;
        internal PresentedWindow(int w,int h)
        {
            width=w;height=h;
            using(var process=System.Diagnostics.Process.GetCurrentProcess())pid=process.Id;
            EnumWindows((hwnd,unused)=>{
                GetWindowThreadProcessId(hwnd,out var id);
                if(id!=pid || !IsWindowVisible(hwnd))return true;
                var name=new StringBuilder(80);
                GetClassName(hwnd,name,name.Capacity);
                if(name.ToString()!="UnityWndClass")return true;
                handle=hwnd;return false;
            },IntPtr.Zero);
            if(handle==IntPtr.Zero)throw new InvalidOperationException("Unity window not found");
            try
            {
                dc=CreateCompatibleDC(IntPtr.Zero);
                var info=new Header{size=40,width=w,height=h,planes=1,bits=32};
                bitmap=CreateDIBSection(dc,ref info,0,out data,IntPtr.Zero,0);
                if(dc==IntPtr.Zero || bitmap==IntPtr.Zero)throw new InvalidOperationException("DIB allocation failed");
                previous=SelectObject(dc,bitmap);
                if(previous==IntPtr.Zero)throw new InvalidOperationException("DIB selection failed");
            }
            catch {Dispose();throw;}
        }

        internal byte[] Read()
        {
            var old=SetThreadDpiAwarenessContext(new IntPtr(-4));
            try
            {
                GetWindowThreadProcessId(handle,out var id);
                if(id!=pid || IsIconic(handle) || !GetClientRect(handle,out var b) ||
                    b.right-width<0 || b.right-width>1 || b.bottom-height<0 || b.bottom-height>1)
                    throw new InvalidOperationException("Window minimized or resized");
                if(!PrintWindow(handle,dc,3))throw new InvalidOperationException("Window capture failed");
                GdiFlush();
                var frame=new byte[width*height*4];
                Marshal.Copy(data,frame,0,frame.Length);
                return frame;
            }
            finally {if(old!=IntPtr.Zero)SetThreadDpiAwarenessContext(old);}
        }

        public void Dispose()
        {
            if(previous!=IntPtr.Zero)SelectObject(dc,previous);
            if(bitmap!=IntPtr.Zero)DeleteObject(bitmap);
            if(dc!=IntPtr.Zero)DeleteDC(dc);
            dc=bitmap=previous=IntPtr.Zero;
        }
    }
}
