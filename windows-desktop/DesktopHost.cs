using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// This executable manages only the copy next to it. Explorer's icon view remains alive and visible.
internal static class DesktopHost
{
    private delegate bool EnumProc(IntPtr hwnd, IntPtr data);
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int x, y; }
    [DllImport("user32")] private static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("user32")] private static extern bool EnumWindows(EnumProc callback, IntPtr data);
    [DllImport("user32")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc callback, IntPtr data);
    [DllImport("user32", CharSet=CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32", CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder name, int count);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32")] private static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] private static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("user32")] private static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32", SetLastError=true)] private static extern int SetWindowLong(IntPtr h, int index, int value);
    [DllImport("user32", SetLastError=true)] private static extern IntPtr SetParent(IntPtr h, IntPtr parent);
    [DllImport("user32", SetLastError=true)] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);
    [DllImport("user32")] private static extern bool SystemParametersInfo(uint action, uint unused, out Rect rect, uint flags);
    [DllImport("user32")] private static extern bool ScreenToClient(IntPtr h, ref Point p);
    [DllImport("user32")] private static extern bool PostMessage(IntPtr h, uint message, IntPtr wp, IntPtr lp);
    private static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
    private static readonly string App = Path.Combine(Root, "bin", "project-graph.exe");
    private static readonly string Map = Path.Combine(Root, "Desktop.prg");
    private static readonly string State = Path.Combine(Root, "window-state.txt");
    private static string Class(IntPtr h) { var b=new StringBuilder(256); GetClassName(h,b,b.Capacity); return b.ToString(); }
    private static string Describe(IntPtr h) { uint pid; GetWindowThreadProcessId(h,out pid); return String.Format("{0}/0x{1:X}/pid={2}",Class(h),h.ToInt64(),pid); }
    private static Process FindEditor()
    {
        foreach(var p in Process.GetProcessesByName("project-graph"))
        {
            try { if(String.Equals(p.MainModule.FileName, App, StringComparison.OrdinalIgnoreCase)) return p; }
            catch(Win32Exception) { }
            catch(InvalidOperationException) { }
            p.Dispose();
        }
        return null;
    }
    private static IntPtr DesktopView()
    {
        IntPtr found=IntPtr.Zero;
        EnumWindows(delegate(IntPtr h, IntPtr data) {
            var cls=Class(h);
            if(cls=="Progman" || cls=="WorkerW") {
                var v=FindWindowEx(h,IntPtr.Zero,"SHELLDLL_DefView",null);
                if(v!=IntPtr.Zero && IsWindowVisible(v)) { found=v; return false; }
            }
            return true;
        }, IntPtr.Zero);
        if(found==IntPtr.Zero) throw new InvalidOperationException("Visible Explorer desktop view not found.");
        return found;
    }
    private static IntPtr Window(Process p, IntPtr host)
    {
        if(p==null || p.HasExited) return IntPtr.Zero;
        IntPtr found=IntPtr.Zero;
        EnumProc match=delegate(IntPtr h,IntPtr unused) {
            uint owner; GetWindowThreadProcessId(h,out owner);
            if(owner==p.Id && Class(h)=="Tauri Window") {found=h;return false;}
            return true;
        };
        EnumWindows(match,IntPtr.Zero);
        if(found==IntPtr.Zero) EnumChildWindows(host,match,IntPtr.Zero);
        return found;
    }
    private static void Position(IntPtr window, IntPtr host)
    {
        Rect area;
        if(!SystemParametersInfo(48,0,out area,0)) throw new Win32Exception();
        Point p=new Point {x=area.left,y=area.top};
        if(!ScreenToClient(host,ref p)) throw new Win32Exception();
        if(!SetWindowPos(window,IntPtr.Zero,p.x,p.y,area.right-area.left,area.bottom-area.top,0x70))
            throw new Win32Exception();
    }
    private static void Restore(IntPtr window, int pid)
    {
        var s=File.ReadAllLines(State);
        if(int.Parse(s[0])!=pid || long.Parse(s[1])!=window.ToInt64()) throw new InvalidOperationException("Window identity changed.");
        SetParent(window,IntPtr.Zero);
        if(GetParent(window)!=IntPtr.Zero) throw new Win32Exception();
        SetWindowLong(window,-16,int.Parse(s[2]));
        SetWindowLong(window,-20,int.Parse(s[3]));
        if(!SetWindowPos(window,IntPtr.Zero,int.Parse(s[4]),int.Parse(s[5]),int.Parse(s[6]),int.Parse(s[7]),0x74)) throw new Win32Exception();
    }
    [STAThread]
    private static int Main(string[] args)
    {
        try {
            SetProcessDpiAwarenessContext(new IntPtr(-4));
            var mode=args.Length==0?"start":args[0];
            if(args.Length>1 || (mode!="start" && mode!="stop")) throw new ArgumentException("Expected start or stop.");
            var view=DesktopView();
            var host=GetParent(view);
            var proc=FindEditor();
            if(mode=="start" && proc==null) {
                var info=new ProcessStartInfo(App,File.Exists(Map)?"\""+Map+"\"":"") {UseShellExecute=false,WorkingDirectory=Root,CreateNoWindow=true};
                proc=Process.Start(info);
            }
            if(proc==null) return 0;
            var window=Window(proc,host);
            if(mode=="start") {
                for(int n=0;n<250 && (window==IntPtr.Zero || !IsWindowVisible(window));n++) {
                    if(proc.HasExited) throw new InvalidOperationException("The test editor exited before startup completed.");
                    Thread.Sleep(200); window=Window(proc,host);
                }
                if(window==IntPtr.Zero || !IsWindowVisible(window)) throw new InvalidOperationException("Test editor window not ready.");
                if(GetParent(window)!=host) {
                    Rect r; if(!GetWindowRect(window,out r)) throw new Win32Exception();
                    int style=GetWindowLong(window,-16), extended=GetWindowLong(window,-20);
                    File.WriteAllLines(State,Array.ConvertAll(new long[]{proc.Id,window.ToInt64(),style,extended,r.left,r.top,r.right-r.left,r.bottom-r.top},x=>x.ToString()));
                    try {
                        SetWindowLong(window,-16,(style & ~unchecked((int)0x80CF0000)) | 0x40000000);
                        SetWindowLong(window,-20,extended & ~0x40000);
                        SetParent(window,host);
                        if(GetParent(window)!=host) throw new Win32Exception();
                        Position(window,host);
                    } catch { Restore(window,proc.Id); throw; }
                } else { Position(window,host); }
                Console.WriteLine("Attached {0} to {1}",Describe(window),Describe(host));
            } else if(mode=="stop") {
                if(window==IntPtr.Zero) throw new InvalidOperationException("Test window not found.");
                if(GetParent(window)==host) Restore(window,proc.Id);
                if(!PostMessage(window,0x10,IntPtr.Zero,IntPtr.Zero)) throw new Win32Exception();
                if(!proc.WaitForExit(6000)) { Console.Error.WriteLine("Editor still open; inspect the save prompt."); return 2; }
            }
            return 0;
        } catch(Exception e) {Console.Error.WriteLine(e.Message); return 1;}
    }
}
