// ConsoleHostPage.cs - R83/R84「组件终端」一体化托管页面与 Win32 控制台窗口嵌入/释放引擎
// 功能：
//   1. 自动检测 DDBOT / NapCat / DD_Screen 三个组件归属的经典控制台窗口（ConsoleWindowClass），
//      通过 Win32 SetParent 无缝接入管理器「组件终端」页的对应标签页中。
//   2. R84 深度优化：
//      - 彻底消除隐藏 Tab/Panel 的 200x100 缩微尺寸 Bug（全程使用有效尺寸显式布局 3 个槽位）；
//      - SendMessageTimeout 包裹 WM_ENTERSIZEMOVE/WM_EXITSIZEMOVE + SyncConsoleBufferToViewport，
//        防止调整尺寸时折叠回滚历史，保持 >=3000 行滚动缓冲与列宽同步；
//      - 精准裁出原生白底滚动条到视口之外，叠加 ALAS 深色可拖拽滚动条 ConsoleDarkScrollBar；
//      - 采用 TerminalTabPill（状态圆点+状态微字）+ 信息动作栏 + 圆角终端卡片重构外观。
//   3. 管理器关闭、退出、异常终止或自更新重启前，强制先执行 DetachAll()：
//      解除父子关系并还原窗口边框/标题栏/位置与滚动缓冲，确保三个组件进程不断线、不退出。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DDBOTManager
{
    /// <summary>
    /// R83/R84：Win32 组件控制台窗口嵌入与释放管理器（线程安全、幂等）。
    /// 仅接管属于配置目录的经典控制台窗口（ConsoleWindowClass），显式跳过 Windows Terminal UWP 多标签宿主。
    /// </summary>
    public static class ConsoleDockManager
    {
        public sealed class DockedSlot
        {
            public string Key;
            public string DisplayName;
            public IntPtr Hwnd;
            public int Pid;
            public string WindowTitle;
            public int OrigStyle;
            public int OrigExStyle;
            public RECT OrigRect;
            public DateTime AttachedAt;
            public int LastHostW;
            public int LastHostH;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left, Top, Right, Bottom;
            public int Width { get { return Right - Left; } }
            public int Height { get { return Bottom - Top; } }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SCROLLINFO
        {
            public uint cbSize;
            public uint fMask;
            public int nMin;
            public int nMax;
            public uint nPage;
            public int nPos;
            public int nTrackPos;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct COORD
        {
            public short X;
            public short Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SMALL_RECT
        {
            public short Left;
            public short Top;
            public short Right;
            public short Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CONSOLE_SCREEN_BUFFER_INFO
        {
            public COORD dwSize;
            public COORD dwCursorPosition;
            public ushort wAttributes;
            public SMALL_RECT srWindow;
            public COORD dwMaximumWindowSize;
        }

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
        [DllImport("user32.dll")]
        internal static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
        [DllImport("user32.dll")]
        internal static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);
        [DllImport("user32.dll")]
        internal static extern IntPtr GetParent(IntPtr hWnd);
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
        private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
        [DllImport("user32.dll")]
        private static extern bool MoveWindow(IntPtr hWnd, int x, int y, int nWidth, int nHeight, bool bRepaint);
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")]
        private static extern bool GetScrollInfo(IntPtr hwnd, int fnBar, ref SCROLLINFO lpsi);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetConsoleWindow();
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(uint dwProcessId);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FreeConsole();
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetConsoleScreenBufferInfo(IntPtr hConsoleOutput, out CONSOLE_SCREEN_BUFFER_INFO lpConsoleScreenBufferInfo);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetConsoleWindowInfo(IntPtr hConsoleOutput, bool bAbsolute, ref SMALL_RECT lpConsoleWindow);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetConsoleScreenBufferSize(IntPtr hConsoleOutput, COORD dwSize);

        private const int GWL_STYLE = -16;
        private const int GWL_EXSTYLE = -20;

        private const int WS_CHILD = 0x40000000;
        private const int WS_VISIBLE = 0x10000000;
        private const int WS_POPUP = unchecked((int)0x80000000);
        private const int WS_CAPTION = 0x00C00000;
        private const int WS_THICKFRAME = 0x00040000;
        private const int WS_MINIMIZEBOX = 0x00020000;
        private const int WS_MAXIMIZEBOX = 0x00010000;
        private const int WS_SYSMENU = 0x00080000;
        private const int WS_OVERLAPPEDWINDOW = 0x00CF0000;

        private const int WS_EX_APPWINDOW = 0x00040000;
        private const int WS_EX_WINDOWEDGE = 0x00000100;
        private const int WS_EX_CLIENTEDGE = 0x00000200;

        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_FRAMECHANGED = 0x0020;
        private const uint SWP_SHOWWINDOW = 0x0040;

        private const int SW_SHOWNOACTIVATE = 4;
        private const int SW_RESTORE = 9;

        private const uint WM_VSCROLL = 0x0115;
        private const uint WM_ENTERSIZEMOVE = 0x0231;
        private const uint WM_EXITSIZEMOVE = 0x0232;
        private const uint SMTO_ABORTIFHUNG = 0x0002;

        private const int SB_VERT = 1;
        private const uint SIF_ALL = 0x1F;
        public const int SB_LINEUP = 0;
        public const int SB_LINEDOWN = 1;
        public const int SB_PAGEUP = 2;
        public const int SB_PAGEDOWN = 3;
        public const int SB_THUMBPOSITION = 4;
        public const int SB_THUMBTRACK = 5;
        public const int SB_BOTTOM = 7;

        public static readonly string[] SlotKeys = { "ddbot", "napcat", "ddscr" };

        public static string DisplayNameOf(string key)
        {
            if (key == "ddbot") return "DDBOT";
            if (key == "napcat") return "NapCat";
            if (key == "ddscr") return "DD_Screen";
            return key ?? "";
        }

        private static readonly object DockLock = new object();
        private static readonly object ConsoleApiLock = new object();
        private static readonly Dictionary<string, DockedSlot> Docked = new Dictionary<string, DockedSlot>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<IntPtr> ManualReleased = new HashSet<IntPtr>();
        private static readonly Dictionary<int, Util.ProcIdent> IdentCache = new Dictionary<int, Util.ProcIdent>();
        private static bool hooksRegistered = false;

        /// <summary>注册进程退出与未捕获异常兜底释放钩子（幂等）。</summary>
        public static void EnsureExitHooks()
        {
            lock (DockLock)
            {
                if (hooksRegistered) return;
                hooksRegistered = true;
            }
            try { AppDomain.CurrentDomain.ProcessExit += delegate { DetachAll("进程退出"); }; } catch { }
            try { AppDomain.CurrentDomain.UnhandledException += delegate { DetachAll("未捕获异常"); }; } catch { }
            try { Application.ApplicationExit += delegate { DetachAll("应用退出"); }; } catch { }
        }

        /// <summary>全局开关：是否自动检测并接入组件控制台窗口（默认开启）。</summary>
        public static bool AutoDockEnabled
        {
            get { return G.CfgGet("AutoDockConsoles") != "0"; }
        }

        /// <summary>取某个槽位当前已接入的有效窗口快照；未接入或窗口已销毁则返回 null。</summary>
        public static DockedSlot GetDocked(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            lock (DockLock)
            {
                DockedSlot s;
                if (!Docked.TryGetValue(key, out s) || s == null) return null;
                if (s.Hwnd == IntPtr.Zero || !IsWindow(s.Hwnd))
                {
                    Docked.Remove(key);
                    return null;
                }
                return s;
            }
        }

        public static bool IsSlotDocked(string key) { return GetDocked(key) != null; }

        public static int DockedCount
        {
            get
            {
                PruneDead();
                lock (DockLock) { return Docked.Count; }
            }
        }

        /// <summary>清理已关闭/销毁的旧窗口记录。</summary>
        public static bool PruneDead()
        {
            bool changed = false;
            lock (DockLock)
            {
                var deadKeys = new List<string>();
                foreach (var kv in Docked)
                {
                    if (kv.Value == null || kv.Value.Hwnd == IntPtr.Zero || !IsWindow(kv.Value.Hwnd))
                        deadKeys.Add(kv.Key);
                }
                foreach (string k in deadKeys) { Docked.Remove(k); changed = true; }

                var deadRel = new List<IntPtr>();
                foreach (IntPtr h in ManualReleased)
                    if (h == IntPtr.Zero || !IsWindow(h)) deadRel.Add(h);
                foreach (IntPtr h in deadRel) ManualReleased.Remove(h);
            }
            return changed;
        }

        /// <summary>清除手动弹出屏蔽列表（用户点击「重新接入」时调用）。</summary>
        public static void ClearManualReleased(string keyOrAll = null)
        {
            lock (DockLock)
            {
                ManualReleased.Clear();
            }
        }

        /// <summary>判定窗口类名是否属于可安全嵌入的经典控制台窗口（显式拒绝 Windows Terminal UWP 宿主）。</summary>
        public static bool IsSupportedConsoleClass(string className)
        {
            if (string.IsNullOrEmpty(className)) return false;
            if (string.Equals(className, "CASCADIA_HOSTING_WINDOW_CLASS", StringComparison.OrdinalIgnoreCase)) return false;
            return string.Equals(className, "ConsoleWindowClass", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>纯函数归属判定（便于单元测试覆盖）：按目录、可执行路径、命令行、窗口类名与标题判定是否归属指定组件。</summary>
        public static bool MatchesComponentWindow(string key, string className, string title, string exePath, string cmdLine, string compDir)
        {
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(compDir)) return false;
            if (!IsSupportedConsoleClass(className)) return false;
            string t = (title ?? "").Trim();
            string exeName = string.IsNullOrEmpty(exePath) ? "" : Path.GetFileName(exePath);

            if (Util.IsOwnedByDir(compDir, exePath, cmdLine))
                return true;

            string normDir = compDir.TrimEnd('\\', '/') + "\\";
            if (!string.IsNullOrEmpty(exePath) && exePath.StartsWith(normDir, StringComparison.OrdinalIgnoreCase))
                return true;

            if (key == "napcat" && string.Equals(exeName, "cmd.exe", StringComparison.OrdinalIgnoreCase))
            {
                string napTitle = Util.GetNapCatWindowTitle();
                bool titleMatch = (!string.IsNullOrEmpty(napTitle) && t.StartsWith(napTitle, StringComparison.OrdinalIgnoreCase))
                    || t.StartsWith("NapCat", StringComparison.OrdinalIgnoreCase);
                if (titleMatch && !string.IsNullOrEmpty(cmdLine) &&
                    (cmdLine.IndexOf("quickLogin", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     cmdLine.IndexOf("launcher", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     cmdLine.IndexOf("napcat", StringComparison.OrdinalIgnoreCase) >= 0))
                    return true;
            }
            return false;
        }

        public sealed class CandidateWindow
        {
            public string Key;
            public IntPtr Hwnd;
            public int Pid;
            public string Title;
        }

        private static string GetComponentDir(string key)
        {
            if (key == "ddbot") return G.CfgGet("DDBotDir");
            if (key == "napcat") return G.CfgGet("NapCatDir");
            if (key == "ddscr") return G.CfgGet("DDScrDir");
            return "";
        }

        private static bool TryGetCachedIdentity(int pid, out Util.ProcIdent ident)
        {
            lock (DockLock)
            {
                if (IdentCache.TryGetValue(pid, out ident))
                {
                    if (Util.StillSameInstance(pid, ident.StartTime)) return true;
                    IdentCache.Remove(pid);
                }
            }
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    if (Util.ProcessIdentity(p, out ident))
                    {
                        lock (DockLock)
                        {
                            if (IdentCache.Count > 128) IdentCache.Clear();
                            IdentCache[pid] = ident;
                        }
                        return true;
                    }
                }
            }
            catch { }
            ident = new Util.ProcIdent();
            return false;
        }

        /// <summary>
        /// 在后台线程扫描当前尚未接入的组件控制台窗口。
        /// 仅检查可见的顶级经典控制台窗口（ConsoleWindowClass），跳过已接入、已手动释放及管理器自身进程窗口。
        /// </summary>
        public static List<CandidateWindow> ScanCandidates(IntPtr selfOwnerHandle, bool includeManualReleased = false)
        {
            var result = new List<CandidateWindow>();
            PruneDead();

            var needKeys = new List<string>();
            HashSet<IntPtr> skipHwnds;
            lock (DockLock)
            {
                foreach (string k in SlotKeys)
                {
                    if (!Docked.ContainsKey(k) && !string.IsNullOrEmpty(GetComponentDir(k)))
                        needKeys.Add(k);
                }
                skipHwnds = new HashSet<IntPtr>();
                foreach (var kv in Docked) skipHwnds.Add(kv.Value.Hwnd);
                if (!includeManualReleased)
                    foreach (IntPtr h in ManualReleased) skipHwnds.Add(h);
            }
            if (needKeys.Count == 0) return result;

            int selfPid = Process.GetCurrentProcess().Id;
            var consoleTops = new List<Tuple<IntPtr, int, string, string>>();
            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                try
                {
                    if (hWnd == IntPtr.Zero || hWnd == selfOwnerHandle) return true;
                    if (skipHwnds.Contains(hWnd)) return true;
                    if (!IsWindowVisible(hWnd)) return true;
                    if (GetParent(hWnd) != IntPtr.Zero) return true;

                    var cls = new StringBuilder(64);
                    GetClassName(hWnd, cls, cls.Capacity);
                    string clsName = cls.ToString();
                    if (!IsSupportedConsoleClass(clsName)) return true;

                    uint pid;
                    GetWindowThreadProcessId(hWnd, out pid);
                    if (pid == 0 || (int)pid == selfPid) return true;

                    var tb = new StringBuilder(256);
                    GetWindowText(hWnd, tb, tb.Capacity);
                    consoleTops.Add(Tuple.Create(hWnd, (int)pid, clsName, tb.ToString()));
                }
                catch { }
                return true;
            }, IntPtr.Zero);

            if (consoleTops.Count == 0) return result;

            var matchedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var matchedHwnds = new HashSet<IntPtr>();
            foreach (var item in consoleTops)
            {
                if (matchedKeys.Count >= needKeys.Count) break;
                IntPtr hwnd = item.Item1;
                int pid = item.Item2;
                string clsName = item.Item3;
                string title = item.Item4;
                if (matchedHwnds.Contains(hwnd)) continue;

                Util.ProcIdent ident;
                if (!TryGetCachedIdentity(pid, out ident)) continue;

                foreach (string k in needKeys)
                {
                    if (matchedKeys.Contains(k)) continue;
                    string dir = GetComponentDir(k);
                    if (MatchesComponentWindow(k, clsName, title, ident.ExePath, ident.CmdLine, dir))
                    {
                        matchedKeys.Add(k);
                        matchedHwnds.Add(hwnd);
                        result.Add(new CandidateWindow { Key = k, Hwnd = hwnd, Pid = pid, Title = title });
                        break;
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// 将目标 HWND 接入到指定宿主 Panel（必须在 UI 线程调用）。
        /// 自动保存原窗口样式与位置，去除标题栏/边框并随宿主面板铺满（保留完整历史缓冲并裁出原生白滚动条）。
        /// </summary>
        public static bool Attach(string key, IntPtr hwnd, int pid, string title, Control hostPanel)
        {
            if (string.IsNullOrEmpty(key) || hwnd == IntPtr.Zero || hostPanel == null || hostPanel.IsDisposed) return false;
            if (!IsWindow(hwnd)) return false;

            EnsureExitHooks();

            lock (DockLock)
            {
                DockedSlot existing;
                if (Docked.TryGetValue(key, out existing) && existing != null && IsWindow(existing.Hwnd))
                {
                    if (existing.Hwnd == hwnd) { ResizeSlot(key, hostPanel); return true; }
                    return false;
                }
            }

            try
            {
                IntPtr hostHandle = hostPanel.Handle;
                if (hostHandle == IntPtr.Zero) return false;

                if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);

                int origStyle = GetWindowLong32(hwnd, GWL_STYLE);
                int origExStyle = GetWindowLong32(hwnd, GWL_EXSTYLE);
                RECT origRect;
                GetWindowRect(hwnd, out origRect);

                IntPtr prevParent = SetParent(hwnd, hostHandle);
                if (prevParent == IntPtr.Zero && Marshal.GetLastWin32Error() != 0 && GetParent(hwnd) != hostHandle)
                    return false;

                int newStyle = (origStyle & ~(WS_CAPTION | WS_THICKFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX | WS_SYSMENU | WS_POPUP)) | WS_CHILD | WS_VISIBLE;
                int newExStyle = origExStyle & ~(WS_EX_APPWINDOW | WS_EX_WINDOWEDGE | WS_EX_CLIENTEDGE);
                SetWindowLong32(hwnd, GWL_STYLE, newStyle);
                SetWindowLong32(hwnd, GWL_EXSTYLE, newExStyle);

                var slot = new DockedSlot
                {
                    Key = key,
                    DisplayName = DisplayNameOf(key),
                    Hwnd = hwnd,
                    Pid = pid,
                    WindowTitle = title ?? "",
                    OrigStyle = origStyle,
                    OrigExStyle = origExStyle,
                    OrigRect = origRect,
                    AttachedAt = DateTime.Now
                };

                lock (DockLock)
                {
                    Docked[key] = slot;
                    ManualReleased.Remove(hwnd);
                }

                ResizeWindowToHost(hwnd, hostPanel, slot, true);
                G.Log("【组件终端】已自动接入 " + slot.DisplayName + " 窗口 (PID " + pid + "，可在左侧「组件终端」页查看)");
                return true;
            }
            catch (Exception ex)
            {
                G.Log("【组件终端】接入 " + DisplayNameOf(key) + " 窗口失败：" + ex.Message);
                return false;
            }
        }

        /// <summary>同步调整已嵌入窗口尺寸以铺满宿主容器（带防缩微守卫与尺寸去重，避免频繁触发 conhost 重排崩溃）。</summary>
        public static void ResizeSlot(string key, Control hostPanel, bool force = false)
        {
            DockedSlot slot = GetDocked(key);
            if (slot == null || hostPanel == null || hostPanel.IsDisposed) return;
            ResizeWindowToHost(slot.Hwnd, hostPanel, slot, force);
        }

        private static void SendNotifyTimeout(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            IntPtr dummy;
            SendMessageTimeout(hwnd, msg, wParam, lParam, SMTO_ABORTIFHUNG, 250, out dummy);
        }

        private static void ResizeWindowToHost(IntPtr hwnd, Control clipPanel, DockedSlot slot, bool force)
        {
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd) || clipPanel == null || clipPanel.IsDisposed) return;
            int clipW = clipPanel.ClientSize.Width;
            int clipH = clipPanel.ClientSize.Height;
            // 防呆守卫：绝不把控制台压成 WinForms 默认 200x100 缩微尺寸
            if (clipW < 300 || clipH < 160) return;
            if (!force && slot != null && slot.LastHostW == clipW && slot.LastHostH == clipH) return;

            // 包裹 WM_ENTERSIZEMOVE..WM_EXITSIZEMOVE，让 conhost 原生重排并保留历史滚动缓冲；
            // R86：严禁在此期间跨进程 AttachConsole + SetConsoleScreenBufferSize（Windows Server 2022 conhost.exe 10.0.20348
            // 在 VT/宽字符重排期间被外部并发改缓冲尺寸会触发 0xc0000409 FAST_FAIL_FATAL_APP_EXIT 崩溃）。
            SendNotifyTimeout(hwnd, WM_ENTERSIZEMOVE, IntPtr.Zero, IntPtr.Zero);
            try
            {
                MoveWindow(hwnd, 0, 0, clipW, clipH, true);

                RECT wr, cr;
                if (GetWindowRect(hwnd, out wr) && GetClientRect(hwnd, out cr))
                {
                    int sbExtra = (wr.Right - wr.Left) - cr.Right;
                    if (sbExtra > 0 && sbExtra <= 32)
                    {
                        // 把原生白底滚动条精确推出 clipPanel 右侧，使文本客户区正好等于 clipW
                        MoveWindow(hwnd, 0, 0, clipW + sbExtra, clipH, true);
                    }
                }
                if (slot != null) { slot.LastHostW = clipW; slot.LastHostH = clipH; }
            }
            finally
            {
                SendNotifyTimeout(hwnd, WM_EXITSIZEMOVE, IntPtr.Zero, IntPtr.Zero);
            }
        }

        /// <summary>
        /// 同步控制台屏幕缓冲区宽度到当前视口列宽，并保证历史滚动缓冲至少 3000 行（带跨进程控制台安全守卫）。
        /// </summary>
        private static void SyncConsoleBufferToViewport(uint pid)
        {
            // 关键守卫：如果当前进程自身已拥有控制台（例如 RegressionTests.exe 命令行跑测试），绝不可调用 AttachConsole/FreeConsole 破坏自身 stdout
            if (pid == 0 || GetConsoleWindow() != IntPtr.Zero) return;
            lock (ConsoleApiLock)
            {
                if (!AttachConsole(pid)) return;
                try
                {
                    IntPtr hOut = CreateFile("CONOUT$", 0xC0000000u, 3u, IntPtr.Zero, 3u, 0u, IntPtr.Zero);
                    if (hOut == IntPtr.Zero || hOut == new IntPtr(-1)) return;
                    try
                    {
                        CONSOLE_SCREEN_BUFFER_INFO csbi;
                        if (!GetConsoleScreenBufferInfo(hOut, out csbi)) return;
                        short winW = (short)Math.Max(40, csbi.srWindow.Right - csbi.srWindow.Left + 1);
                        short winH = (short)Math.Max(10, csbi.srWindow.Bottom - csbi.srWindow.Top + 1);
                        if (csbi.srWindow.Left > 0)
                        {
                            SMALL_RECT srReset = new SMALL_RECT
                            {
                                Left = 0,
                                Top = csbi.srWindow.Top,
                                Right = (short)(winW - 1),
                                Bottom = (short)(csbi.srWindow.Top + winH - 1)
                            };
                            SetConsoleWindowInfo(hOut, true, ref srReset);
                            if (!GetConsoleScreenBufferInfo(hOut, out csbi)) return;
                        }
                        short targetX = Math.Max((short)(csbi.srWindow.Right + 1), winW);
                        short targetY = Math.Max(Math.Max(csbi.dwSize.Y, (short)3000), (short)(csbi.srWindow.Bottom + 1));
                        if (csbi.dwSize.X != targetX || csbi.dwSize.Y < 3000)
                            SetConsoleScreenBufferSize(hOut, new COORD { X = targetX, Y = targetY });
                    }
                    finally
                    {
                        CloseHandle(hOut);
                    }
                }
                catch { }
                finally
                {
                    try { FreeConsole(); } catch { }
                }
            }
        }

        /// <summary>读取已接入控制台窗口的垂直滚动条范围与当前位置。</summary>
        public static bool TryGetVerticalScroll(string key, out int min, out int max, out int page, out int pos)
        {
            min = 0; max = 0; page = 0; pos = 0;
            DockedSlot slot = GetDocked(key);
            if (slot == null) return false;
            try
            {
                var si = new SCROLLINFO { cbSize = (uint)Marshal.SizeOf(typeof(SCROLLINFO)), fMask = SIF_ALL };
                if (!GetScrollInfo(slot.Hwnd, SB_VERT, ref si)) return false;
                min = si.nMin;
                max = si.nMax;
                page = (int)si.nPage;
                pos = si.nPos;
                return page > 0 && max >= page;
            }
            catch { return false; }
        }

        /// <summary>向已接入控制台窗口投递垂直滚动指令。</summary>
        public static void ScrollVertical(string key, int sbCmd, int trackPos = 0)
        {
            DockedSlot slot = GetDocked(key);
            if (slot == null) return;
            IntPtr wp = (IntPtr)(((trackPos & 0xFFFF) << 16) | (sbCmd & 0xFFFF));
            if (sbCmd == SB_THUMBTRACK || sbCmd == SB_THUMBPOSITION)
                SendNotifyTimeout(slot.Hwnd, WM_VSCROLL, wp, IntPtr.Zero);
            else
                PostMessage(slot.Hwnd, WM_VSCROLL, wp, IntPtr.Zero);
        }

        public static void ScrollToBottom(string key)
        {
            ScrollVertical(key, SB_BOTTOM, 0);
        }

        /// <summary>
        /// 释放指定槽位的窗口回桌面（恢复独立顶级窗口与原边框标题栏，绝不关闭组件进程）。
        /// manualRelease=true 表示用户主动弹出，本轮不再自动吸回该窗口。
        /// </summary>
        public static bool Detach(string key, bool manualRelease, int cascadeIndex = 0)
        {
            DockedSlot slot;
            lock (DockLock)
            {
                if (!Docked.TryGetValue(key, out slot) || slot == null) return false;
                Docked.Remove(key);
                if (manualRelease && slot.Hwnd != IntPtr.Zero)
                    ManualReleased.Add(slot.Hwnd);
            }
            return RestoreDetachedWindow(slot, cascadeIndex, manualRelease ? "用户手动弹出" : "组件重启/切换");
        }

        /// <summary>
        /// 释放全部已嵌入的组件窗口回桌面（管理器关闭、退出、异常、自更新或关闭自动接入开关时必须调用）。
        /// 采用同步 SetParent(0) + SetWindowPos，确保在父窗体销毁前 Windows 已彻底解除父子关系，组件零中断。
        /// </summary>
        public static int DetachAll(string reason = "管理器关闭")
        {
            List<DockedSlot> list;
            lock (DockLock)
            {
                if (Docked.Count == 0) return 0;
                list = new List<DockedSlot>(Docked.Values);
                Docked.Clear();
            }
            int released = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (RestoreDetachedWindow(list[i], i, reason)) released++;
            }
            if (released > 0)
                G.Log("【组件终端】已释放 " + released + " 个组件窗口回桌面（原因：" + reason + "，组件继续正常运行）");
            return released;
        }

        private static bool RestoreDetachedWindow(DockedSlot slot, int cascadeIndex, string reason)
        {
            if (slot == null || slot.Hwnd == IntPtr.Zero || !IsWindow(slot.Hwnd)) return false;
            try
            {
                SetParent(slot.Hwnd, IntPtr.Zero);

                int restoreStyle = slot.OrigStyle;
                if ((restoreStyle & WS_CAPTION) == 0)
                    restoreStyle = (restoreStyle & ~WS_CHILD) | WS_OVERLAPPEDWINDOW;
                restoreStyle = (restoreStyle & ~WS_CHILD) | WS_VISIBLE;

                SetWindowLong32(slot.Hwnd, GWL_STYLE, restoreStyle);
                SetWindowLong32(slot.Hwnd, GWL_EXSTYLE, slot.OrigExStyle | WS_EX_APPWINDOW);

                int x = slot.OrigRect.Left;
                int y = slot.OrigRect.Top;
                int w = slot.OrigRect.Width;
                int h = slot.OrigRect.Height;
                if (w < 240 || h < 140 || w > 3840 || h > 2160) { w = 960; h = 580; }
                if (x < -100 || y < -100 || x > 3000 || y > 2000)
                {
                    x = 90 + cascadeIndex * 36;
                    y = 70 + cascadeIndex * 36;
                }

                // R88：释放时保持原宽（SWP_NOSIZE）且不再触发 WM_ENTERSIZEMOVE 重排，
                // 避免 Windows Server 2022 conhost.exe (10.0.20348) 在宽字符/VT 缓冲重排时触发 0xc0000409 (0x6b36b) 崩溃。
                SetWindowPos(slot.Hwnd, IntPtr.Zero, x, y, 0, 0,
                    SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
                ShowWindow(slot.Hwnd, SW_SHOWNOACTIVATE);
                return true;
            }
            catch (Exception ex)
            {
                G.Log("【组件终端】释放 " + slot.DisplayName + " 窗口异常（" + reason + "）：" + ex.Message);
                return false;
            }
        }
    }

    /// <summary>R84：组件终端自定义胶囊标签页控件（带抗锯齿状态圆点 + 状态微字）。</summary>
    internal sealed class TerminalTabPill : Control
    {
        public string SlotKey { get; private set; }
        public string TitleText { get; set; }
        public bool Active { get; set; }
        public Color DotColor { get; set; }
        public string StatusTag { get; set; }
        private bool hover = false;
        private readonly Font titleFont = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
        private readonly Font tagFont = new Font("Microsoft YaHei UI", 7.8f);

        public TerminalTabPill(string key, string title)
        {
            SlotKey = key;
            TitleText = title;
            StatusTag = "未启动";
            DotColor = Color.FromArgb(120, 130, 145);
            Cursor = Cursors.Hand;
            TabStop = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                OnClick(EventArgs.Empty);
                e.Handled = true;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : MainForm.Card);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Rectangle r = new Rectangle(0, 0, Math.Max(4, Width - 1), Math.Max(4, Height - 1));
            Color fill = Active
                ? Color.FromArgb(62, 65, 82)
                : (hover ? Color.FromArgb(52, 55, 62) : MainForm.Deep);
            Color border = Active
                ? MainForm.Accent
                : (hover || Focused ? MainForm.AccentSoft : MainForm.Line);

            using (GraphicsPath path = RoundedRect(r, 6))
            using (SolidBrush br = new SolidBrush(fill))
            using (Pen pen = new Pen(border, 1f))
            {
                g.FillPath(br, path);
                g.DrawPath(pen, path);
            }

            if (Active)
            {
                using (SolidBrush bar = new SolidBrush(MainForm.AccentSoft))
                    g.FillRectangle(bar, 8, Height - 3, Math.Max(12, Width - 16), 2);
            }

            int dotY = (Height - 8) / 2;
            if (DotColor == Color.FromArgb(97, 211, 156))
            {
                using (SolidBrush halo = new SolidBrush(Color.FromArgb(46, 97, 211, 156)))
                    g.FillEllipse(halo, 7, dotY - 3, 14, 14);
            }
            using (SolidBrush dotBr = new SolidBrush(DotColor))
                g.FillEllipse(dotBr, 10, dotY, 8, 8);

            Color tagCol = DotColor;
            Size tagSz = TextRenderer.MeasureText(StatusTag ?? "", tagFont, new Size(56, Height), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            int tagW = Math.Min(42, tagSz.Width + 2);
            Rectangle titleRect = new Rectangle(22, 0, Math.Max(10, Width - 22 - tagW - 8), Height - (Active ? 1 : 0));
            TextRenderer.DrawText(g, TitleText ?? "", titleFont, titleRect, Active ? Color.White : MainForm.Fg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);

            Rectangle tagRect = new Rectangle(Width - tagW - 7, 0, tagW, Height - (Active ? 1 : 0));
            TextRenderer.DrawText(g, StatusTag ?? "", tagFont, tagRect, tagCol,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }

        private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
        {
            int d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    /// <summary>R84：ALAS 深色终端垂直滚动条控件（取代原生刺眼白条）。</summary>
    internal sealed class ConsoleDarkScrollBar : Control
    {
        private int sMin = 0, sMax = 100, sPage = 10, sPos = 0;
        private bool hover = false, dragging = false;
        private int dragStartY = 0, dragStartPos = 0;

        public event Action<int, int> ScrollCommand;

        public ConsoleDarkScrollBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(18, 20, 24);
            Width = 12;
            Cursor = Cursors.Default;
        }

        public void SetScrollMetrics(int min, int max, int page, int pos)
        {
            if (dragging) return;
            if (sMin == min && sMax == max && sPage == page && sPos == pos) return;
            sMin = min; sMax = max; sPage = page; sPos = pos;
            Invalidate();
        }

        private Rectangle GetThumbRect()
        {
            int trackH = Math.Max(20, Height - 4);
            int span = Math.Max(1, sMax - sMin + 1);
            int thumbH = Math.Max(24, Math.Min(trackH, (int)Math.Round(trackH * ((double)Math.Max(1, sPage) / span))));
            int maxPos = Math.Max(1, sMax - sPage + 1 - sMin);
            int avail = Math.Max(0, trackH - thumbH);
            double ratio = Math.Max(0.0, Math.Min(1.0, (double)(sPos - sMin) / maxPos));
            int y = 2 + (int)Math.Round(avail * ratio);
            return new Rectangle(2, y, Math.Max(6, Width - 4), thumbH);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Rectangle thumb = GetThumbRect();
            if (thumb.Contains(e.Location))
            {
                dragging = true;
                dragStartY = e.Y;
                dragStartPos = sPos;
                Capture = true;
                Invalidate();
            }
            else if (ScrollCommand != null)
            {
                ScrollCommand(e.Y < thumb.Top ? ConsoleDockManager.SB_PAGEUP : ConsoleDockManager.SB_PAGEDOWN, 0);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!dragging) return;
            Rectangle thumb = GetThumbRect();
            int trackH = Math.Max(20, Height - 4);
            int avail = Math.Max(1, trackH - thumb.Height);
            int maxPos = Math.Max(1, sMax - sPage + 1 - sMin);
            int dy = e.Y - dragStartY;
            int nextPos = Math.Max(sMin, Math.Min(sMin + maxPos, dragStartPos + (int)Math.Round(dy * ((double)maxPos / avail))));
            if (nextPos != sPos)
            {
                sPos = nextPos;
                Invalidate();
                if (ScrollCommand != null) ScrollCommand(ConsoleDockManager.SB_THUMBTRACK, sPos);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (dragging)
            {
                dragging = false;
                Capture = false;
                Invalidate();
                if (ScrollCommand != null) ScrollCommand(ConsoleDockManager.SB_THUMBPOSITION, sPos);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle tr = GetThumbRect();
            Color tc = (dragging || hover) ? MainForm.Accent : Color.FromArgb(72, 77, 88);
            int r = Math.Min(4, tr.Width / 2);
            using (var path = new GraphicsPath())
            using (var br = new SolidBrush(tc))
            {
                int d = r * 2;
                path.AddArc(tr.X, tr.Y, d, d, 180, 90);
                path.AddArc(tr.Right - d, tr.Y, d, d, 270, 90);
                path.AddArc(tr.Right - d, tr.Bottom - d, d, d, 0, 90);
                path.AddArc(tr.X, tr.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                g.FillPath(br, path);
            }
        }
    }

    /// <summary>
    /// R83/R84：侧边栏「组件终端」主页面 —— ALAS 圆角卡片包裹 + 三组件状态胶囊标签 + 动作栏 + 自适应无裁剪控制台视口 + 深色滚动条。
    /// </summary>
    public class ConsoleHostPage : UserControl
    {
        private readonly MainForm owner;
        private readonly Panel terminalCard;
        private readonly Panel headerBar;
        private readonly Panel infoBar;
        private readonly Panel terminalFrame;
        private readonly Label activeInfoLbl;
        private readonly Dictionary<string, TerminalTabPill> tabBtns = new Dictionary<string, TerminalTabPill>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Panel> slotContainers = new Dictionary<string, Panel>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Panel> clipPanels = new Dictionary<string, Panel>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ConsoleDarkScrollBar> scrollBars = new Dictionary<string, ConsoleDarkScrollBar>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Panel> emptyCards = new Dictionary<string, Panel>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Label> emptyBadges = new Dictionary<string, Label>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Label> emptyTitles = new Dictionary<string, Label>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Label> emptyDescs = new Dictionary<string, Label>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> emptyActionBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, TextBox> logViews = new Dictionary<string, TextBox>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> logSigs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> noWindowKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal Func<string, bool> ComponentRunningOverrideForTest = null;
        private readonly G.DarkToggleSwitch autoDockSwitch;
        private readonly Button btnRedock, btnReleaseAll;
        private readonly Button btnScrollBottom, btnPopCurrent, btnRestartCurrent;
        private readonly System.Windows.Forms.Timer scanTimer;
        private readonly System.Windows.Forms.Timer scrollSyncTimer;

        private string activeKey = "ddbot";
        private volatile bool scanBusy = false;
        private readonly bool uiOnlyMode;

        private static readonly Color HeaderBg = Color.FromArgb(37, 39, 45);
        private static readonly Color TerminalBg = Color.FromArgb(12, 12, 12);
        private static readonly Color FrameBorder = Color.FromArgb(34, 37, 44);
        private static readonly Color DotDocked = Color.FromArgb(97, 211, 156);
        private static readonly Color DotRunning = Color.FromArgb(240, 173, 78);
        private static readonly Color DotStopped = Color.FromArgb(120, 130, 145);

        public ConsoleHostPage(MainForm ownerForm, bool uiOnly)
        {
            owner = ownerForm;
            uiOnlyMode = uiOnly;
            Dock = DockStyle.Fill;
            BackColor = MainForm.Back;
            ForeColor = MainForm.Fg;

            terminalCard = new Panel
            {
                Name = "TerminalCard",
                BackColor = MainForm.Card
            };
            G.StyleRoundedCard(terminalCard, 10, MainForm.Card, MainForm.Line);
            Controls.Add(terminalCard);

            // ---- 卡片顶部：三组件胶囊标签 + 自动接入开关 + 重新接入 / 全部释放 ----
            headerBar = new Panel
            {
                Name = "TerminalHeaderBar",
                BackColor = HeaderBg
            };
            headerBar.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(MainForm.Line))
                    e.Graphics.DrawLine(p, 0, headerBar.Height - 1, headerBar.Width, headerBar.Height - 1);
            };
            terminalCard.Controls.Add(headerBar);

            int tx = 12;
            foreach (string key in ConsoleDockManager.SlotKeys)
            {
                string k = key;
                int w = k == "ddscr" ? 152 : (k == "napcat" ? 130 : 126);
                var tb = new TerminalTabPill(k, ConsoleDockManager.DisplayNameOf(k))
                {
                    Name = "ConsoleTab_" + k,
                    Location = new Point(tx, 7),
                    Size = new Size(w, 32)
                };
                tb.Click += delegate { SelectSlot(k); };
                headerBar.Controls.Add(tb);
                tabBtns[k] = tb;
                tx += w + 6;
            }

            autoDockSwitch = new G.DarkToggleSwitch
            {
                Name = "AutoDockConsolesSwitch",
                Size = new Size(112, 24),
                BackColor = HeaderBg,
                Checked = ConsoleDockManager.AutoDockEnabled,
                OnText = "自动接入",
                OffText = "自动接入"
            };
            autoDockSwitch.CheckedChanged += delegate
            {
                bool on = autoDockSwitch.Checked;
                G.CfgSet("AutoDockConsoles", on ? "1" : "0");
                Util.SaveCfg();
                if (!on)
                {
                    ConsoleDockManager.DetachAll("关闭自动接入开关");
                    RefreshUiStates();
                }
                else
                {
                    ConsoleDockManager.ClearManualReleased();
                    TriggerScanAsync(true);
                }
            };
            headerBar.Controls.Add(autoDockSwitch);

            btnRedock = MakeBarBtn("重新接入", 72, 28);
            btnRedock.Name = "BtnRedockConsoles";
            btnRedock.Click += delegate
            {
                ConsoleDockManager.ClearManualReleased();
                TriggerScanAsync(true);
            };
            headerBar.Controls.Add(btnRedock);

            btnReleaseAll = MakeBarBtn("全部释放", 72, 28);
            btnReleaseAll.Name = "BtnReleaseAllConsoles";
            btnReleaseAll.Click += delegate
            {
                foreach (string k in ConsoleDockManager.SlotKeys)
                    ConsoleDockManager.Detach(k, true);
                RefreshUiStates();
            };
            headerBar.Controls.Add(btnReleaseAll);

            // ---- 二级信息动作条：当前终端 PID 状态提示 + 置底 / 弹出独立窗 / 重启组件 ----
            infoBar = new Panel
            {
                Name = "TerminalInfoBar",
                BackColor = MainForm.Card
            };
            infoBar.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(MainForm.Line))
                    e.Graphics.DrawLine(p, 12, infoBar.Height - 1, infoBar.Width - 12, infoBar.Height - 1);
            };
            terminalCard.Controls.Add(infoBar);

            activeInfoLbl = new Label
            {
                Name = "TerminalActiveInfo",
                Location = new Point(14, 8),
                Size = new Size(440, 20),
                Font = new Font("Microsoft YaHei UI", 8.5f),
                ForeColor = MainForm.FgDim,
                BackColor = MainForm.Card,
                AutoEllipsis = true
            };
            infoBar.Controls.Add(activeInfoLbl);

            btnScrollBottom = MakeBarBtn("置底", 54, 26);
            btnScrollBottom.Name = "BtnScrollBottom";
            btnScrollBottom.Click += delegate
            {
                if (IsLogFallbackActive(activeKey)) ScrollLogViewToBottom(activeKey);
                else { ConsoleDockManager.ScrollToBottom(activeKey); SyncActiveScrollBar(); }
            };
            infoBar.Controls.Add(btnScrollBottom);

            btnPopCurrent = MakeBarBtn("弹出独立窗", 86, 26);
            btnPopCurrent.Name = "BtnPopCurrentConsole";
            btnPopCurrent.Click += delegate
            {
                if (ConsoleDockManager.Detach(activeKey, true))
                {
                    G.Log("【组件终端】已将 " + ConsoleDockManager.DisplayNameOf(activeKey) + " 窗口弹出回桌面（点击「重新接入」可再次收回）");
                    RefreshUiStates();
                }
            };
            infoBar.Controls.Add(btnPopCurrent);

            btnRestartCurrent = MakeBarBtn("重启组件", 78, 26);
            btnRestartCurrent.Name = "BtnRestartCurrentConsole";
            btnRestartCurrent.Click += delegate { RestartComponent(activeKey); };
            infoBar.Controls.Add(btnRestartCurrent);

            // ---- 终端黑底内框 ----
            terminalFrame = new Panel
            {
                Name = "TerminalFrame",
                BackColor = TerminalBg
            };
            terminalFrame.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(FrameBorder))
                    e.Graphics.DrawRectangle(p, 0, 0, Math.Max(1, terminalFrame.Width - 1), Math.Max(1, terminalFrame.Height - 1));
            };
            terminalCard.Controls.Add(terminalFrame);

            foreach (string key in ConsoleDockManager.SlotKeys)
            {
                string k = key;
                Panel slotBox = new Panel
                {
                    Name = "TerminalSlotBox_" + k,
                    BackColor = TerminalBg,
                    Visible = (k == activeKey)
                };

                Panel clipPanel = new Panel
                {
                    Name = "ConsoleHost_" + k,
                    BackColor = TerminalBg
                };

                var darkScroll = new ConsoleDarkScrollBar
                {
                    Name = "ConsoleScroll_" + k,
                    Visible = false
                };
                darkScroll.ScrollCommand += delegate(int cmd, int pos)
                {
                    ConsoleDockManager.ScrollVertical(k, cmd, pos);
                };

                Panel card = new Panel
                {
                    Size = new Size(460, 204),
                    BackColor = MainForm.Card
                };
                G.StyleRoundedCard(card, 10, MainForm.Card, MainForm.Line);

                Panel badgeBox = new Panel
                {
                    Location = new Point(175, 18),
                    Size = new Size(110, 22),
                    BackColor = MainForm.Deep
                };
                G.StyleRoundedCard(badgeBox, 10, MainForm.Deep, MainForm.Line);
                Label badgeLbl = new Label
                {
                    Location = new Point(4, 2),
                    Size = new Size(102, 18),
                    Font = new Font("Microsoft YaHei UI", 8f, FontStyle.Bold),
                    ForeColor = DotStopped,
                    BackColor = MainForm.Deep,
                    TextAlign = ContentAlignment.MiddleCenter
                };
                badgeBox.Controls.Add(badgeLbl);
                card.Controls.Add(badgeBox);

                Label titleLbl = new Label
                {
                    Location = new Point(22, 48),
                    Size = new Size(416, 28),
                    Font = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold),
                    ForeColor = MainForm.Fg,
                    BackColor = MainForm.Card,
                    TextAlign = ContentAlignment.MiddleCenter
                };
                card.Controls.Add(titleLbl);

                Label descLbl = new Label
                {
                    Location = new Point(22, 80),
                    Size = new Size(416, 68),
                    Font = new Font("Microsoft YaHei UI", 9f),
                    ForeColor = MainForm.FgDim,
                    BackColor = MainForm.Card,
                    TextAlign = ContentAlignment.MiddleCenter
                };
                card.Controls.Add(descLbl);

                Button actBtn = new Button
                {
                    Location = new Point(152, 154),
                    Size = new Size(156, 34),
                    Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = MainForm.Accent,
                    ForeColor = Color.White,
                    Cursor = Cursors.Hand
                };
                actBtn.FlatAppearance.BorderSize = 0;
                G.StyleRoundedButton(actBtn, 6);
                actBtn.Click += delegate { OnEmptyActionClick(k); };
                card.Controls.Add(actBtn);

                TextBox logBox = new TextBox
                {
                    Name = "ConsoleLogFallback_" + k,
                    Dock = DockStyle.Fill,
                    Multiline = true,
                    ReadOnly = true,
                    BorderStyle = BorderStyle.None,
                    BackColor = TerminalBg,
                    ForeColor = Color.FromArgb(214, 220, 232),
                    Font = new Font("Consolas", 9.5f),
                    ScrollBars = ScrollBars.Vertical,
                    WordWrap = false,
                    Visible = false
                };
                clipPanel.Controls.Add(logBox);
                clipPanel.Controls.Add(card);
                slotBox.Controls.Add(clipPanel);
                slotBox.Controls.Add(darkScroll);
                terminalFrame.Controls.Add(slotBox);

                slotContainers[k] = slotBox;
                clipPanels[k] = clipPanel;
                scrollBars[k] = darkScroll;
                logViews[k] = logBox;
                emptyCards[k] = card;
                emptyBadges[k] = badgeLbl;
                emptyTitles[k] = titleLbl;
                emptyDescs[k] = descLbl;
                emptyActionBtns[k] = actBtn;
            }

            LayoutAllControls();
            SelectSlot("ddbot");

            scanTimer = new System.Windows.Forms.Timer { Interval = 2000 };
            scanTimer.Tick += delegate
            {
                if (IsDisposed) return;
                bool pruned = ConsoleDockManager.PruneDead();
                if (pruned) RefreshUiStates();
                if (Visible && IsLogFallbackActive(activeKey))
                    PumpFallbackLogView(activeKey, false);
                if (!uiOnlyMode && !G.SuppressProcessLaunch && ConsoleDockManager.AutoDockEnabled)
                    TriggerScanAsync(false);
                else
                    RefreshTabDotsOnly();
            };

            scrollSyncTimer = new System.Windows.Forms.Timer { Interval = 180 };
            scrollSyncTimer.Tick += delegate
            {
                if (IsDisposed || !Visible) return;
                SyncActiveScrollBar();
            };

            if (!uiOnlyMode && !G.SuppressProcessLaunch)
            {
                EnsureHostHandles();
                scanTimer.Start();
                scrollSyncTimer.Start();
            }
        }

        private Button MakeBarBtn(string text, int width, int height)
        {
            Button b = new Button
            {
                Text = text,
                Size = new Size(width, height),
                Font = new Font("Microsoft YaHei UI", 8.5f),
                FlatStyle = FlatStyle.Flat,
                BackColor = MainForm.Deep,
                ForeColor = MainForm.Fg,
                Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = MainForm.Line;
            b.FlatAppearance.MouseOverBackColor = MainForm.NavHover;
            G.StyleRoundedButton(b, 6);
            return b;
        }

        private Size ResolveEffectivePageSize()
        {
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            if (w < 400 || h < 300)
            {
                if (owner != null && !owner.IsDisposed)
                {
                    w = Math.Max(768, owner.ClientSize.Width - 172);
                    h = Math.Max(632, owner.ClientSize.Height - 48);
                }
                else
                {
                    w = 788;
                    h = 652;
                }
            }
            return new Size(w, h);
        }

        private void LayoutAllControls()
        {
            if (terminalCard == null || terminalCard.IsDisposed) return;
            Size pageSz = ResolveEffectivePageSize();

            int cardX = 14, cardY = 12;
            int cardW = Math.Max(720, pageSz.Width - 28);
            int cardH = Math.Max(580, pageSz.Height - 24);
            terminalCard.Bounds = new Rectangle(cardX, cardY, cardW, cardH);

            headerBar.Bounds = new Rectangle(1, 1, cardW - 2, 46);
            int right = headerBar.Width - 12;
            btnReleaseAll.Location = new Point(right - btnReleaseAll.Width, 9);
            right = btnReleaseAll.Left - 6;
            btnRedock.Location = new Point(right - btnRedock.Width, 9);
            right = btnRedock.Left - 8;
            autoDockSwitch.Location = new Point(right - autoDockSwitch.Width, 11);

            infoBar.Bounds = new Rectangle(1, 47, cardW - 2, 36);
            int r2 = infoBar.Width - 12;
            btnRestartCurrent.Location = new Point(r2 - btnRestartCurrent.Width, 5);
            r2 = btnRestartCurrent.Left - 8;
            btnPopCurrent.Location = new Point(r2 - btnPopCurrent.Width, 5);
            r2 = btnPopCurrent.Left - 8;
            btnScrollBottom.Location = new Point(r2 - btnScrollBottom.Width, 5);
            activeInfoLbl.Size = new Size(Math.Max(140, btnScrollBottom.Left - 24), 20);

            int frameX = 10, frameY = 90;
            int frameW = Math.Max(680, cardW - 20);
            int frameH = Math.Max(460, cardH - 100);
            terminalFrame.Bounds = new Rectangle(frameX, frameY, frameW, frameH);

            int slotW = Math.Max(660, frameW - 12);
            int slotH = Math.Max(440, frameH - 12);
            foreach (string k in ConsoleDockManager.SlotKeys)
            {
                Panel slotBox = slotContainers[k];
                Panel clip = clipPanels[k];
                ConsoleDarkScrollBar sb = scrollBars[k];
                slotBox.Bounds = new Rectangle(6, 6, slotW, slotH);
                bool showSb = sb.Visible;
                int clipW = showSb ? (slotW - sb.Width - 2) : slotW;
                clip.Bounds = new Rectangle(0, 0, clipW, slotH);
                sb.Bounds = new Rectangle(slotW - sb.Width, 0, sb.Width, slotH);

                if (ConsoleDockManager.IsSlotDocked(k))
                    ConsoleDockManager.ResizeSlot(k, clip);
                CenterEmptyCard(k);
            }
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            LayoutAllControls();
        }

        public void OnOwnerSizeChanged()
        {
            if (IsDisposed) return;
            LayoutAllControls();
        }

        public void EnsureHostHandles()
        {
            foreach (var kv in clipPanels)
            {
                try { if (!kv.Value.IsDisposed) { var _ = kv.Value.Handle; } } catch { }
            }
        }

        public string ActiveSlotKey { get { return activeKey; } }

        internal Control GetHostPanelForTest(string key)
        {
            Panel p;
            return clipPanels.TryGetValue(key, out p) ? p : null;
        }

        public void SelectSlot(string key)
        {
            if (!slotContainers.ContainsKey(key)) return;
            activeKey = key;
            foreach (var kv in slotContainers)
            {
                bool on = string.Equals(kv.Key, activeKey, StringComparison.OrdinalIgnoreCase);
                kv.Value.Visible = on;
            }
            foreach (var kv in tabBtns)
            {
                bool on = string.Equals(kv.Key, activeKey, StringComparison.OrdinalIgnoreCase);
                kv.Value.Active = on;
                kv.Value.Invalidate();
            }
            RefreshUiStates();
            SyncActiveScrollBar();
        }

        public void OnPageShown()
        {
            EnsureHostHandles();
            LayoutAllControls();
            SelectSlot(activeKey);
            if (!uiOnlyMode && !G.SuppressProcessLaunch && ConsoleDockManager.AutoDockEnabled)
                TriggerScanAsync(false);
        }

        internal void MarkNoWindowForTest(string key)
        {
            if (!string.IsNullOrEmpty(key)) noWindowKeys.Add(key);
            RefreshUiStates();
        }

        public void TriggerScanAsync(bool includeManualReleased, string manualTargetKey = null)
        {
            if (IsDisposed || scanBusy) return;
            if (!includeManualReleased && !ConsoleDockManager.AutoDockEnabled) return;
            EnsureHostHandles();
            LayoutAllControls();
            IntPtr selfHandle = IntPtr.Zero;
            try { if (owner != null && !owner.IsDisposed && owner.IsHandleCreated) selfHandle = owner.Handle; } catch { }
            scanBusy = true;
            System.Threading.Tasks.Task.Run(delegate
            {
                try
                {
                    var found = ConsoleDockManager.ScanCandidates(selfHandle, includeManualReleased);
                    if (!IsDisposed)
                    {
                        try
                        {
                            BeginInvoke(new Action(delegate
                            {
                                if (IsDisposed) return;
                                if (found.Count > 0)
                                {
                                    LayoutAllControls();
                                    foreach (var c in found)
                                    {
                                        Panel host;
                                        if (clipPanels.TryGetValue(c.Key, out host) && !host.IsDisposed)
                                        {
                                            if (ConsoleDockManager.Attach(c.Key, c.Hwnd, c.Pid, c.Title, host))
                                                noWindowKeys.Remove(c.Key);
                                        }
                                    }
                                }
                                if (includeManualReleased)
                                {
                                    string[] checkKeys = string.IsNullOrEmpty(manualTargetKey)
                                        ? ConsoleDockManager.SlotKeys
                                        : new string[] { manualTargetKey };
                                    foreach (string k in checkKeys)
                                    {
                                        if (!ConsoleDockManager.IsSlotDocked(k) && IsComponentRunning(k))
                                        {
                                            noWindowKeys.Add(k);
                                            string nm = ConsoleDockManager.DisplayNameOf(k);
                                            G.Log("【组件终端】未找到 " + nm + " 的可接入控制台窗口（原控制台可能已关闭或无窗口运行），可点「重启 " + nm + " 并接入」重建终端");
                                        }
                                    }
                                    RefreshUiStates();
                                }
                                else if (found.Count > 0)
                                {
                                    RefreshUiStates();
                                }
                                else
                                {
                                    RefreshTabDotsOnly();
                                }
                            }));
                        }
                        catch { }
                    }
                }
                catch { }
                finally { scanBusy = false; }
            });
        }

        private bool IsComponentRunning(string key)
        {
            if (ComponentRunningOverrideForTest != null) return ComponentRunningOverrideForTest(key);
            try
            {
                if (key == "ddbot")
                    return !string.IsNullOrEmpty(G.DDBotExeName) && Process.GetProcessesByName(G.DDBotExeName).Length > 0;
                if (key == "napcat")
                    return Util.NapCatRunning();
                if (key == "ddscr")
                    return Process.GetProcessesByName("DD_Screen").Length > 0;
            }
            catch { }
            return false;
        }

        internal static string FindLatestComponentLogFile(string key)
        {
            try
            {
                string dir = "";
                if (key == "napcat")
                {
                    string nd = G.CfgGet("NapCatDir");
                    if (!string.IsNullOrEmpty(nd)) dir = Path.Combine(nd, "logs");
                }
                else if (key == "ddbot")
                {
                    string dd = G.CfgGet("DDBotDir");
                    if (!string.IsNullOrEmpty(dd)) dir = Path.Combine(dd, "logs");
                }
                else if (key == "ddscr")
                {
                    string sd = G.CfgGet("DDScrDir");
                    if (!string.IsNullOrEmpty(sd))
                    {
                        string sub = Path.Combine(sd, "logs");
                        dir = Directory.Exists(sub) ? sub : sd;
                    }
                }
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return "";
                string[] files = Directory.GetFiles(dir, "*.log");
                if (files == null || files.Length == 0) return "";
                string best = "";
                DateTime bestTime = DateTime.MinValue;
                foreach (string f in files)
                {
                    DateTime t = File.GetLastWriteTimeUtc(f);
                    if (t >= bestTime) { bestTime = t; best = f; }
                }
                return best;
            }
            catch { return ""; }
        }

        internal static string ReadLogTailText(string path, int maxBytes = 36000)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return "";
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long len = fs.Length;
                    int toRead = (int)Math.Min(len, maxBytes);
                    if (len > toRead) fs.Seek(len - toRead, SeekOrigin.Begin);
                    byte[] buf = new byte[toRead];
                    int got = 0;
                    while (got < toRead)
                    {
                        int n = fs.Read(buf, got, toRead - got);
                        if (n <= 0) break;
                        got += n;
                    }
                    string raw = Encoding.UTF8.GetString(buf, 0, got);
                    if (len > toRead)
                    {
                        int nl = raw.IndexOf('\n');
                        if (nl >= 0 && nl + 1 < raw.Length) raw = raw.Substring(nl + 1);
                    }
                    string clean = System.Text.RegularExpressions.Regex.Replace(raw, @"\x1B\[[0-9;?]*[A-Za-z]", "");
                    return clean.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\r\n");
                }
            }
            catch { return ""; }
        }

        internal bool IsLogFallbackActive(string key)
        {
            if (ConsoleDockManager.IsSlotDocked(key)) return false;
            if (!IsComponentRunning(key)) return false;
            return !string.IsNullOrEmpty(FindLatestComponentLogFile(key));
        }

        private void ScrollLogViewToBottom(string key)
        {
            TextBox tb;
            if (!logViews.TryGetValue(key, out tb) || tb.IsDisposed) return;
            try
            {
                tb.SelectionStart = tb.TextLength;
                tb.SelectionLength = 0;
                tb.ScrollToCaret();
            }
            catch { }
        }

        private void PumpFallbackLogView(string key, bool forceScrollBottom)
        {
            TextBox tb;
            if (!logViews.TryGetValue(key, out tb) || tb.IsDisposed) return;
            string logPath = FindLatestComponentLogFile(key);
            if (string.IsNullOrEmpty(logPath)) return;
            try
            {
                FileInfo fi = new FileInfo(logPath);
                string sig = logPath + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
                string prev;
                if (logSigs.TryGetValue(key, out prev) && prev == sig && !forceScrollBottom) return;
                logSigs[key] = sig;
                string text = ReadLogTailText(logPath, 36000);
                if (string.IsNullOrEmpty(text))
                    text = "（日志文件暂无内容：" + Path.GetFileName(logPath) + "）";
                tb.Text = text;
                ScrollLogViewToBottom(key);
            }
            catch { }
        }

        private Color GetSlotStatusColor(string key)
        {
            if (ConsoleDockManager.IsSlotDocked(key)) return DotDocked;
            if (IsLogFallbackActive(key)) return DotDocked;
            if (IsComponentRunning(key)) return DotRunning;
            return DotStopped;
        }

        private string GetSlotStatusTag(string key)
        {
            if (ConsoleDockManager.IsSlotDocked(key)) return "已接入";
            if (IsLogFallbackActive(key)) return "日志接入";
            if (IsComponentRunning(key)) return "后台运行";
            return "未启动";
        }

        private void RefreshTabDotsOnly()
        {
            if (IsDisposed) return;
            foreach (var kv in tabBtns)
            {
                if (kv.Value.IsDisposed) continue;
                kv.Value.DotColor = GetSlotStatusColor(kv.Key);
                kv.Value.StatusTag = GetSlotStatusTag(kv.Key);
                kv.Value.Invalidate();
            }
        }

        private void SyncActiveScrollBar()
        {
            if (IsDisposed) return;
            ConsoleDarkScrollBar sb;
            if (!scrollBars.TryGetValue(activeKey, out sb) || sb.IsDisposed) return;

            int min, max, page, pos;
            bool hasScroll = ConsoleDockManager.TryGetVerticalScroll(activeKey, out min, out max, out page, out pos);
            if (sb.Visible != hasScroll)
            {
                sb.Visible = hasScroll;
                LayoutAllControls();
            }
            if (hasScroll) sb.SetScrollMetrics(min, max, page, pos);
        }

        public void RefreshUiStates()
        {
            if (IsDisposed) return;
            if (autoDockSwitch != null && !autoDockSwitch.IsDisposed)
                autoDockSwitch.SetCheckedSilent(ConsoleDockManager.AutoDockEnabled);

            foreach (string key in ConsoleDockManager.SlotKeys)
            {
                bool docked = ConsoleDockManager.IsSlotDocked(key);
                bool running = IsComponentRunning(key);
                bool logFallback = !docked && running && !string.IsNullOrEmpty(FindLatestComponentLogFile(key));
                string name = ConsoleDockManager.DisplayNameOf(key);

                if (docked || !running) noWindowKeys.Remove(key);

                TextBox lv;
                bool hasLv = logViews.TryGetValue(key, out lv) && !lv.IsDisposed;
                Panel card = emptyCards[key];
                if (docked)
                {
                    if (hasLv) lv.Visible = false;
                    card.Visible = false;
                    ConsoleDockManager.ResizeSlot(key, clipPanels[key]);
                }
                else if (logFallback && hasLv)
                {
                    card.Visible = false;
                    bool firstShow = !lv.Visible;
                    lv.Visible = true;
                    lv.BringToFront();
                    PumpFallbackLogView(key, firstShow);
                }
                else
                {
                    if (hasLv) lv.Visible = false;
                    card.Visible = true;
                    if (running && noWindowKeys.Contains(key))
                    {
                        emptyBadges[key].Text = "无控制台窗口";
                        emptyBadges[key].ForeColor = DotRunning;
                        emptyTitles[key].Text = name + " 正在后台运行（无控制台窗口）";
                        emptyDescs[key].Text = "未检测到可接入的独立控制台窗口（原控制台可能已关闭、异常退出或无窗口运行）。\n点击下方按钮可重启 " + name + " 重建终端并自动接入。";
                        emptyActionBtns[key].Text = "重启 " + name + " 并接入";
                    }
                    else if (running)
                    {
                        emptyBadges[key].Text = "独立窗口运行中";
                        emptyBadges[key].ForeColor = DotRunning;
                        emptyTitles[key].Text = name + " 正在独立窗口运行";
                        emptyDescs[key].Text = ConsoleDockManager.AutoDockEnabled
                            ? "窗口当前未接入管理器（可能已手动弹出，或运行在 Windows Terminal 中）。\n点击下方按钮可尝试立即接入到这里统一查看。"
                            : "「自动接入」开关当前已关闭。\n点击下方按钮可手动接回，或打开右上角「自动接入」开关。";
                        emptyActionBtns[key].Text = "立即接入窗口";
                    }
                    else
                    {
                        emptyBadges[key].Text = "组件未运行";
                        emptyBadges[key].ForeColor = DotStopped;
                        emptyTitles[key].Text = name + " 当前未运行";
                        emptyDescs[key].Text = "启动 " + name + " 后，管理器会在 1~2 秒内自动将其控制台窗口接入到这里。\n退出管理器时会自动释放回桌面，不会中断组件运行。";
                        emptyActionBtns[key].Text = "启动 / 重启 " + name;
                    }
                    CenterEmptyCard(key);
                }
            }

            ConsoleDockManager.DockedSlot curSlot = ConsoleDockManager.GetDocked(activeKey);
            bool curDocked = curSlot != null;
            bool curLogFallback = IsLogFallbackActive(activeKey);
            string curName = ConsoleDockManager.DisplayNameOf(activeKey);
            if (curDocked)
            {
                activeInfoLbl.Text = "● " + curName + " 已接入（PID " + curSlot.Pid + "）· 支持鼠标滚轮/拖拽滚动条回看与右键复制；关闭管理器会自动释放";
                activeInfoLbl.ForeColor = DotDocked;
            }
            else if (curLogFallback)
            {
                string lf = Path.GetFileName(FindLatestComponentLogFile(activeKey));
                activeInfoLbl.Text = "● " + curName + " 后台无窗口运行中 · 已自动切换实时日志视图（" + lf + "），无需重启即可查看";
                activeInfoLbl.ForeColor = DotDocked;
            }
            else if (IsComponentRunning(activeKey))
            {
                activeInfoLbl.Text = "● " + curName + " 正在后台/独立窗口运行 · 可点「重新接入」或「重启组件」";
                activeInfoLbl.ForeColor = DotRunning;
            }
            else
            {
                activeInfoLbl.Text = "○ " + curName + " 当前未运行 · 启动后自动接入终端";
                activeInfoLbl.ForeColor = MainForm.FgDim;
            }

            btnPopCurrent.Enabled = curDocked;
            btnScrollBottom.Enabled = curDocked || curLogFallback;
            btnReleaseAll.Enabled = ConsoleDockManager.DockedCount > 0;
            RefreshTabDotsOnly();
            SyncActiveScrollBar();
        }

        private void CenterEmptyCard(string key)
        {
            Panel host, card;
            if (!clipPanels.TryGetValue(key, out host) || !emptyCards.TryGetValue(key, out card)) return;
            if (host.IsDisposed || card.IsDisposed) return;
            int x = Math.Max(16, (host.ClientSize.Width - card.Width) / 2);
            int y = Math.Max(16, (host.ClientSize.Height - card.Height) / 2);
            card.Location = new Point(x, y);
        }

        private void RestartComponent(string key)
        {
            if (owner == null || owner.IsDisposed) return;
            if (key == "ddbot") owner.RestartDDBotSafe();
            else if (key == "napcat") owner.RestartNapCatSafe();
            else if (key == "ddscr") owner.RestartDDScreenSafe();
        }

        private void OnEmptyActionClick(string key)
        {
            if (IsComponentRunning(key))
            {
                if (noWindowKeys.Contains(key))
                {
                    noWindowKeys.Remove(key);
                    RestartComponent(key);
                    return;
                }
                ConsoleDockManager.ClearManualReleased();
                TriggerScanAsync(true, key);
                return;
            }
            RestartComponent(key);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { if (scanTimer != null) { scanTimer.Stop(); scanTimer.Dispose(); } } catch { }
                try { if (scrollSyncTimer != null) { scrollSyncTimer.Stop(); scrollSyncTimer.Dispose(); } } catch { }
            }
            base.Dispose(disposing);
        }
    }
}
