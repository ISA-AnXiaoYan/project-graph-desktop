using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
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
    [DllImport("user32")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32")] private static extern bool ShowWindowAsync(IntPtr h, int command);
    [DllImport("user32", CharSet=CharSet.Unicode, SetLastError=true)] private static extern bool SetProp(IntPtr h,string name,IntPtr value);
    [DllImport("user32", CharSet=CharSet.Unicode)] private static extern IntPtr GetProp(IntPtr h,string name);
    [DllImport("user32", CharSet=CharSet.Unicode)] private static extern IntPtr RemoveProp(IntPtr h,string name);
    private static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
    private static readonly string App = Path.Combine(Root, "bin", "project-graph.exe");
    private static readonly string Map = Path.Combine(Root, "Desktop.prg");
    private static readonly string State = Path.Combine(Root, "window-state.txt");
    private const string Parked = "ProjectGraph.Desktop.SingleScreen.Taskbar";
    private const int Child = 0x40000000, Visible = 0x10000000, Minimized = 0x20000000, Maximized = 0x01000000;
    private const int AppWindow = 0x40000, ToolWindow = 0x80;
    private static string Class(IntPtr h) { var b=new StringBuilder(256); GetClassName(h,b,b.Capacity); return b.ToString(); }
    private static string Describe(IntPtr h) { uint pid; GetWindowThreadProcessId(h,out pid); return String.Format("{0}/0x{1:X}/pid={2}",Class(h),h.ToInt64(),pid); }
    private static Process FindEditor(int expectedPid)
    {
        foreach(var p in Process.GetProcessesByName("project-graph"))
        {
            try {
                if((expectedPid==0 || p.Id==expectedPid) && String.Equals(p.MainModule.FileName, App, StringComparison.OrdinalIgnoreCase)) return p;
            }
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
    private sealed class Snapshot
    {
        public int Style, Extended;
        public Rect Bounds;
        public static Snapshot Read(Process p, IntPtr h)
        {
            if (!File.Exists(State)) return null;
            var lines = File.ReadAllLines(State);
            if ((lines.Length != 8 && lines.Length != 9) || lines[0] != p.Id.ToString() || lines[1] != h.ToInt64().ToString()) return null;
            var start = p.StartTime.ToUniversalTime();
            if (lines.Length == 9 ? lines[8] != start.Ticks.ToString() : File.GetLastWriteTimeUtc(State) < start) return null;
            int x = int.Parse(lines[4]), y = int.Parse(lines[5]);
            return new Snapshot {
                Style = int.Parse(lines[2]), Extended = int.Parse(lines[3]),
                Bounds = new Rect {left=x, top=y, right=x+int.Parse(lines[6]), bottom=y+int.Parse(lines[7])}
            };
        }
        public static Snapshot Capture(Process p, IntPtr h)
        {
            Rect r;
            if (!GetWindowRect(h, out r)) throw new Win32Exception();
            int style = GetWindowLong(h, -16), extended = GetWindowLong(h, -20);
            if ((style & Child) != 0 || IsIconic(h))
                throw new InvalidOperationException("Cannot capture the normal placement of a docked or minimized window.");
            var values = new long[] {p.Id,h.ToInt64(),style,extended,r.left,r.top,r.right-r.left,r.bottom-r.top,p.StartTime.ToUniversalTime().Ticks};
            var temp = State + ".tmp";
            File.WriteAllLines(temp, Array.ConvertAll(values, x => x.ToString()));
            if (File.Exists(State)) File.Replace(temp, State, null); else File.Move(temp, State);
            return new Snapshot { Style=style, Extended=extended, Bounds=r };
        }
    }

    private static void Until(Func<bool> ready, int milliseconds, string failure)
    {
        var timer = Stopwatch.StartNew();
        while (!ready()) {
            if (timer.ElapsedMilliseconds >= milliseconds) throw new InvalidOperationException(failure);
            Thread.Sleep(40);
        }
    }
    private static void Hide(IntPtr h)
    {
        if (!IsWindowVisible(h)) return;
        ShowWindowAsync(h, 0); // SW_HIDE: Explorer observes the subsequent taskbar style change.
        Until(() => !IsWindowVisible(h), 2000, "Editor did not hide for the window transition.");
    }
    private static void RestoreIfIconic(IntPtr h)
    {
        if (!IsIconic(h)) return;
        ShowWindowAsync(h, 9); // SW_RESTORE
        Until(() => !IsIconic(h), 2500, "Editor did not leave its minimized state.");
    }
    private static void TopLevel(IntPtr h, Snapshot previous, bool taskbar)
    {
        Hide(h);
        SetParent(h, IntPtr.Zero);
        if (GetParent(h) != IntPtr.Zero) throw new Win32Exception();
        var style = previous.Style & ~(Visible | Minimized | Child);
        if (taskbar) style &= ~Maximized;
        SetWindowLong(h, -16, style);
        SetWindowLong(h, -20, taskbar ? (previous.Extended | AppWindow) & ~ToolWindow : previous.Extended);
        var r = previous.Bounds;
        if (!SetWindowPos(h, IntPtr.Zero,r.left,r.top,r.right-r.left,r.bottom-r.top,0x34)) throw new Win32Exception();
        if (!taskbar) ShowWindowAsync(h, (previous.Style & Maximized) != 0 ? 3 : 5);
    }
    private static void Mount(IntPtr h, Snapshot previous)
    {
        var host = GetParent(DesktopView());
        if (host == IntPtr.Zero) throw new InvalidOperationException("Explorer desktop parent not available.");
        RestoreIfIconic(h);
        try {
            if (GetParent(h) != host || (GetWindowLong(h,-16) & Child) == 0) {
                Hide(h);
                SetWindowLong(h,-16,(previous.Style & ~unchecked((int)0xB1CF0000)) | Child);
                SetWindowLong(h,-20,previous.Extended & ~AppWindow);
                SetParent(h,host);
            }
            Position(h,host);
            if (GetParent(h) != host || (GetWindowLong(h,-16) & Child) == 0 || IsIconic(h) || !IsWindowVisible(h))
                throw new InvalidOperationException("Editor could not be restored to the desktop.");
            RemoveProp(h,Parked);
        } catch {
            // Leave the same editor accessible even if Explorer cannot host the window.
            TopLevel(h,previous,true);
            ShowWindowAsync(h,5);
            throw;
        }
    }
    private static void Minimize(Process p, IntPtr h, Snapshot previous)
    {
        if (GetProp(h,Parked) != IntPtr.Zero && IsIconic(h)) return;
        var token = new IntPtr(BitConverter.ToInt64(Guid.NewGuid().ToByteArray(),0) | 1);
        try {
            TopLevel(h,previous,true);
            if (!SetProp(h,Parked,token)) throw new Win32Exception();
            ShowWindowAsync(h,7); // SW_SHOWMINNOACTIVE
            Until(() => IsIconic(h) && IsWindowVisible(h), 2500, "Editor did not minimize to the taskbar.");
            if (GetParent(h) != IntPtr.Zero || (GetWindowLong(h,-16)&Child) != 0 ||
                (GetWindowLong(h,-20)&(AppWindow|ToolWindow)) != AppWindow)
                throw new InvalidOperationException("Editor is not a taskbar-eligible top-level window.");
            var args = String.Format("watch {0} {1} {2}",p.Id,h.ToInt64(),token.ToInt64());
            var self = typeof(DesktopHost).Assembly.Location;
            // Give the watcher its own pipes so the editor never waits for it to exit
            // when collecting the short-lived minimize command's output.
            using (Process.Start(new ProcessStartInfo(self,args) {
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
                RedirectStandardOutput=true,RedirectStandardError=true
            })) {}
        } catch { RemoveProp(h,Parked); Mount(h,previous); throw; }
    }
    private static int Serialized(Func<int> action)
    {
        string suffix;
        using (var sha = SHA256.Create()) suffix = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(App.ToUpperInvariant()))).Replace("-","");
        using (var gate = new Mutex(false,"Local\\ProjectGraph.Desktop."+suffix)) {
            try { if (!gate.WaitOne(60000)) throw new TimeoutException("Another desktop operation is still running."); }
            catch (AbandonedMutexException) {}
            try { return action(); } finally { gate.ReleaseMutex(); }
        }
    }
    private static int Watch(string[] args)
    {
        var h=new IntPtr(long.Parse(args[2]));
        var token=new IntPtr(long.Parse(args[3]));
        Process p;
        try { p=Process.GetProcessById(int.Parse(args[1])); } catch (ArgumentException) { return 0; }
        using (p) {
            if (p.HasExited || !String.Equals(p.MainModule.FileName,App,StringComparison.OrdinalIgnoreCase)) return 0;
            uint owner;
            GetWindowThreadProcessId(h,out owner);
            if (owner!=p.Id) return 0;
            // Only alive while this particular window is parked. Windows restores it on taskbar click.
            while (!p.WaitForExit(160) && GetProp(h,Parked)==token) {
                if (IsIconic(h)) continue;
                int done=Serialized(delegate {
                    if (p.HasExited || GetProp(h,Parked)!=token) return 1;
                    if (IsIconic(h)) return 0;
                    var previous=Snapshot.Read(p,h);
                    if (previous==null) throw new InvalidOperationException("Original desktop session not found.");
                    Mount(h,previous);
                    return 1;
                });
                if (done==1) break;
            }
            return 0;
        }
    }
    private static int Run(string mode, int expectedPid)
    {
        var host=GetParent(DesktopView());
        var p=FindEditor(expectedPid);
        if (mode=="start" && p==null) {
            var info=new ProcessStartInfo(App,File.Exists(Map)?"\""+Map+"\"":"") {UseShellExecute=false,WorkingDirectory=Root,CreateNoWindow=true};
            p=Process.Start(info);
        }
        if (p==null) return expectedPid==0?0:3;
        using (p) {
            IntPtr h=IntPtr.Zero;
            Until(delegate {
                if (p.HasExited) throw new InvalidOperationException("Editor exited.");
                h=Window(p,host);
                return h!=IntPtr.Zero && (IsWindowVisible(h) || Snapshot.Read(p,h)!=null);
            },50000,"Editor window not ready.");
            var previous=Snapshot.Read(p,h);
            if (mode=="minimize" || mode=="show") {
                if (previous==null) return 3; // Started directly, use normal window behavior.
                if (mode=="minimize") Minimize(p,h,previous); else Mount(h,previous);
            } else if (mode=="start") {
                RestoreIfIconic(h);
                Mount(h,previous ?? Snapshot.Capture(p,h));
            } else {
                RemoveProp(h,Parked); // A restore during shutdown must not re-attach the window.
                RestoreIfIconic(h);
                if (previous!=null) TopLevel(h,previous,false);
                if (!PostMessage(h,0x10,IntPtr.Zero,IntPtr.Zero)) throw new Win32Exception();
                if (!p.WaitForExit(6000)) { Console.Error.WriteLine("Editor still open; inspect the save prompt."); return 2; }
            }
            return 0;
        }
    }
    [STAThread]
    private static int Main(string[] args)
    {
        try {
            SetProcessDpiAwarenessContext(new IntPtr(-4));
            var mode=args.Length==0?"start":args[0];
            if (mode=="watch" && args.Length==4) return Watch(args);
            if ((mode=="minimize" || mode=="show") && args.Length==2) return Serialized(()=>Run(mode,int.Parse(args[1])));
            if ((mode=="start" || mode=="stop") && args.Length<=1) return Serialized(()=>Run(mode,0));
            throw new ArgumentException("Expected start or stop.");
        } catch(Exception e) {
            // A taskbar restore runs in a hidden worker. Keep its failure available after exit.
            if (args.Length>0 && args[0]=="watch") {
                try { File.AppendAllText(Path.Combine(Root,"desktop-restore.log"),DateTime.UtcNow.ToString("o")+" "+e.Message+Environment.NewLine); }
                catch(IOException) {}
                catch(UnauthorizedAccessException) {}
            }
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }
}
