// ConsoleHostPage.cs - R83「组件终端」一体化托管页面与 Win32 控制台窗口嵌入/释放引擎
// 功能：
//   1. 自动检测 DDBOT / NapCat / DD_Screen 三个组件归属的经典控制台窗口（ConsoleWindowClass），
//      通过 Win32 SetParent 无缝接入管理器「组件终端」页的对应标签页中。
//   2. 支持单窗口临时弹出（手动释放后本轮不自动吸回）、全部释放、重新接入，以及「自动接入」总开关。
//   3. 管理器关闭、退出、异常终止或自更新重启前，强制先执行 DetachAll()：
//      解除父子关系并还原窗口边框/标题栏/位置，确保三个组件进程不断线、不退出，完好释放回桌面。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DDBOTManager
{
    /// <summary>
    /// R83：Win32 组件控制台窗口嵌入与释放管理器（线程安全、幂等）。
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
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left, Top, Right, Bottom;
            public int Width { get { return Right - Left; } }
            public int Height { get { return Bottom - Top; } }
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
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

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

        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_FRAMECHANGED = 0x0020;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const uint SWP_ASYNCWINDOWPOS = 0x4000;

        private const int SW_SHOWNOACTIVATE = 4;
        private const int SW_RESTORE = 9;

        public static readonly string[] SlotKeys = { "ddbot", "napcat", "ddscr" };

        public static string DisplayNameOf(string key)
        {
            if (key == "ddbot") return "DDBOT";
            if (key == "napcat") return "NapCat";
            if (key == "ddscr") return "DD_Screen";
            return key ?? "";
        }

        private static readonly object DockLock = new object();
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

            // 首选严格目录归属核验（Util.IsOwnedByDir 覆盖 exePath 与 cmd 启动目标脚本）
            if (Util.IsOwnedByDir(compDir, exePath, cmdLine))
                return true;

            // 次选：进程本身就在目标目录（处理部分场景 exe 路径大小写/相对路径边界）
            string normDir = compDir.TrimEnd('\\', '/') + "\\";
            if (!string.IsNullOrEmpty(exePath) && exePath.StartsWith(normDir, StringComparison.OrdinalIgnoreCase))
                return true;

            // 针对 NapCat：launcher 链条中窗口宿主 cmd.exe 标题已被管理器显式设为 "NapCat..." 且命令行引用 NapCat 启动脚本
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
        /// 自动保存原窗口样式与位置，去除标题栏/边框并随宿主面板铺满。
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

                // 若原窗口处于最小化状态，先还原再嵌入，避免内部客户区折叠
                if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);

                int origStyle = GetWindowLong32(hwnd, GWL_STYLE);
                int origExStyle = GetWindowLong32(hwnd, GWL_EXSTYLE);
                RECT origRect;
                GetWindowRect(hwnd, out origRect);

                // 先设置父窗，再切换为无边框 WS_CHILD 样式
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

                ResizeWindowToHost(hwnd, hostPanel, false);
                G.Log("【组件终端】已自动接入 " + slot.DisplayName + " 窗口 (PID " + pid + ")");
                return true;
            }
            catch (Exception ex)
            {
                G.Log("【组件终端】接入 " + DisplayNameOf(key) + " 窗口失败：" + ex.Message);
                return false;
            }
        }

        /// <summary>同步调整已嵌入窗口尺寸以铺满宿主容器。</summary>
        public static void ResizeSlot(string key, Control hostPanel)
        {
            DockedSlot slot = GetDocked(key);
            if (slot == null || hostPanel == null || hostPanel.IsDisposed) return;
            ResizeWindowToHost(slot.Hwnd, hostPanel, true);
        }

        private static void ResizeWindowToHost(IntPtr hwnd, Control hostPanel, bool asyncPos)
        {
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd) || hostPanel == null || hostPanel.IsDisposed) return;
            int w = Math.Max(120, hostPanel.ClientSize.Width);
            int h = Math.Max(80, hostPanel.ClientSize.Height);
            uint flags = SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED | SWP_SHOWWINDOW;
            if (asyncPos) flags |= SWP_ASYNCWINDOWPOS;
            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, w, h, flags);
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
                // 关键顺序：必须先解除父子关系，再恢复顶级样式，防止父窗 Destroy 级联销毁子窗口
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
                if (w < 240 || h < 140 || w > 3840 || h > 2160) { w = 920; h = 560; }
                if (x < -100 || y < -100 || x > 3000 || y > 2000)
                {
                    x = 90 + cascadeIndex * 36;
                    y = 70 + cascadeIndex * 36;
                }

                SetWindowPos(slot.Hwnd, IntPtr.Zero, x, y, w, h,
                    SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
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

    /// <summary>
    /// R83：侧边栏「组件终端」主页面 —— 顶部 3 组件切换标签（DDBOT / NapCat / DD_Screen）+ 右侧控制区 + 下方真实控制台承载区。
    /// </summary>
    public class ConsoleHostPage : UserControl
    {
        private readonly MainForm owner;
        private readonly Panel topBar;
        private readonly Panel stagePanel;
        private readonly Dictionary<string, Button> tabBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Panel> hostPanels = new Dictionary<string, Panel>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Panel> emptyCards = new Dictionary<string, Panel>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Label> emptyTitles = new Dictionary<string, Label>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Label> emptyDescs = new Dictionary<string, Label>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> emptyActionBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly G.DarkToggleSwitch autoDockSwitch;
        private readonly Button btnRedock, btnPopCurrent, btnReleaseAll;
        private readonly System.Windows.Forms.Timer scanTimer;

        private string activeKey = "ddbot";
        private volatile bool scanBusy = false;
        private readonly bool uiOnlyMode;

        private static readonly Color TerminalBg = Color.FromArgb(24, 26, 31);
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

            // ---- 顶部控制栏（48px，左：三组件标签；右：自动接入开关 + 重新接入 / 弹出当前 / 全部释放） ----
            topBar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 48,
                BackColor = MainForm.Card
            };
            topBar.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(MainForm.Line))
                    e.Graphics.DrawLine(p, 0, topBar.Height - 1, topBar.Width, topBar.Height - 1);
            };
            Controls.Add(topBar);

            int tx = 14;
            foreach (string key in ConsoleDockManager.SlotKeys)
            {
                string k = key;
                Button tb = new Button
                {
                    Name = "ConsoleTab_" + k,
                    Text = "   " + ConsoleDockManager.DisplayNameOf(k),
                    Location = new Point(tx, 9),
                    Size = new Size(k == "ddscr" ? 114 : 96, 30),
                    Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = MainForm.Deep,
                    ForeColor = MainForm.FgDim,
                    Cursor = Cursors.Hand,
                    TabStop = true
                };
                tb.FlatAppearance.BorderSize = 1;
                tb.FlatAppearance.BorderColor = MainForm.Line;
                tb.FlatAppearance.MouseOverBackColor = MainForm.NavHover;
                tb.Paint += delegate(object s, PaintEventArgs e)
                {
                    Color dot = GetSlotStatusColor(k);
                    e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    using (SolidBrush br = new SolidBrush(dot))
                        e.Graphics.FillEllipse(br, 10, (tb.Height - 8) / 2, 8, 8);
                };
                tb.Click += delegate { SelectSlot(k); };
                G.StyleRoundedButton(tb, 6);
                topBar.Controls.Add(tb);
                tabBtns[k] = tb;
                tx += tb.Width + 8;
            }

            autoDockSwitch = new G.DarkToggleSwitch
            {
                Name = "AutoDockConsolesSwitch",
                Size = new Size(122, 24),
                BackColor = MainForm.Card,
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
            topBar.Controls.Add(autoDockSwitch);

            btnRedock = MakeTopBtn("重新接入", 76);
            btnRedock.Click += delegate
            {
                ConsoleDockManager.ClearManualReleased();
                TriggerScanAsync(true);
            };
            topBar.Controls.Add(btnRedock);

            btnPopCurrent = MakeTopBtn("弹出当前", 76);
            btnPopCurrent.Click += delegate
            {
                if (ConsoleDockManager.Detach(activeKey, true))
                {
                    G.Log("【组件终端】已将 " + ConsoleDockManager.DisplayNameOf(activeKey) + " 窗口弹出回桌面（点击「重新接入」可再次收回）");
                    RefreshUiStates();
                }
            };
            topBar.Controls.Add(btnPopCurrent);

            btnReleaseAll = MakeTopBtn("全部释放", 76);
            btnReleaseAll.Click += delegate
            {
                foreach (string k in ConsoleDockManager.SlotKeys)
                    ConsoleDockManager.Detach(k, true);
                RefreshUiStates();
            };
            topBar.Controls.Add(btnReleaseAll);

            topBar.SizeChanged += delegate { LayoutTopBarRight(); };

            // ---- 下方主承载区 ----
            stagePanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = TerminalBg,
                Padding = new Padding(0)
            };
            Controls.Add(stagePanel);
            stagePanel.BringToFront();

            foreach (string key in ConsoleDockManager.SlotKeys)
            {
                string k = key;
                Panel host = new Panel
                {
                    Name = "ConsoleHost_" + k,
                    Dock = DockStyle.Fill,
                    BackColor = TerminalBg,
                    Visible = (k == activeKey)
                };
                host.SizeChanged += delegate
                {
                    ConsoleDockManager.ResizeSlot(k, host);
                    CenterEmptyCard(k);
                };

                // 空态引导卡片（未运行或已弹出时显示；一旦接入真实窗口立即隐藏）
                Panel card = new Panel
                {
                    Size = new Size(440, 172),
                    BackColor = MainForm.Card
                };
                G.StyleRoundedCard(card, 10, MainForm.Card, MainForm.Line);

                Label titleLbl = new Label
                {
                    Location = new Point(22, 22),
                    Size = new Size(396, 26),
                    Font = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold),
                    ForeColor = MainForm.Fg,
                    BackColor = MainForm.Card,
                    TextAlign = ContentAlignment.MiddleCenter
                };
                card.Controls.Add(titleLbl);

                Label descLbl = new Label
                {
                    Location = new Point(22, 54),
                    Size = new Size(396, 48),
                    Font = new Font("Microsoft YaHei UI", 9f),
                    ForeColor = MainForm.FgDim,
                    BackColor = MainForm.Card,
                    TextAlign = ContentAlignment.MiddleCenter
                };
                card.Controls.Add(descLbl);

                Button actBtn = new Button
                {
                    Location = new Point(150, 114),
                    Size = new Size(140, 34),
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

                host.Controls.Add(card);
                stagePanel.Controls.Add(host);

                hostPanels[k] = host;
                emptyCards[k] = card;
                emptyTitles[k] = titleLbl;
                emptyDescs[k] = descLbl;
                emptyActionBtns[k] = actBtn;
            }

            LayoutTopBarRight();
            SelectSlot("ddbot");

            // 后台自动巡检定时器（2 秒一次；无空槽位或关闭开关时 0 开销）
            scanTimer = new System.Windows.Forms.Timer { Interval = 2000 };
            scanTimer.Tick += delegate
            {
                if (IsDisposed) return;
                bool pruned = ConsoleDockManager.PruneDead();
                if (pruned) RefreshUiStates();
                if (!uiOnlyMode && !G.SuppressProcessLaunch && ConsoleDockManager.AutoDockEnabled)
                    TriggerScanAsync(false);
                else
                    RefreshTabDotsOnly();
            };
            if (!uiOnlyMode && !G.SuppressProcessLaunch)
            {
                // 预创建 3 个宿主句柄，确保即使当前停留在「主页」，也能自动后台接入刚启动的组件窗口
                EnsureHostHandles();
                scanTimer.Start();
            }
        }

        private Button MakeTopBtn(string text, int width)
        {
            Button b = new Button
            {
                Text = text,
                Size = new Size(width, 28),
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

        private void LayoutTopBarRight()
        {
            if (topBar == null || topBar.IsDisposed) return;
            int right = topBar.ClientSize.Width - 14;
            int yBtn = 10;
            btnReleaseAll.Location = new Point(right - btnReleaseAll.Width, yBtn);
            right = btnReleaseAll.Left - 8;
            btnPopCurrent.Location = new Point(right - btnPopCurrent.Width, yBtn);
            right = btnPopCurrent.Left - 8;
            btnRedock.Location = new Point(right - btnRedock.Width, yBtn);
            right = btnRedock.Left - 12;
            autoDockSwitch.Location = new Point(right - autoDockSwitch.Width, 12);
        }

        public void EnsureHostHandles()
        {
            foreach (var kv in hostPanels)
            {
                try { if (!kv.Value.IsDisposed) { var _ = kv.Value.Handle; } } catch { }
            }
        }

        public string ActiveSlotKey { get { return activeKey; } }

        internal Control GetHostPanelForTest(string key)
        {
            Panel p;
            return hostPanels.TryGetValue(key, out p) ? p : null;
        }

        public void SelectSlot(string key)
        {
            if (!hostPanels.ContainsKey(key)) return;
            activeKey = key;
            foreach (var kv in hostPanels)
            {
                bool on = string.Equals(kv.Key, activeKey, StringComparison.OrdinalIgnoreCase);
                kv.Value.Visible = on;
                if (on)
                {
                    ConsoleDockManager.ResizeSlot(kv.Key, kv.Value);
                    CenterEmptyCard(kv.Key);
                }
            }
            foreach (var kv in tabBtns)
            {
                bool on = string.Equals(kv.Key, activeKey, StringComparison.OrdinalIgnoreCase);
                kv.Value.BackColor = on ? MainForm.Accent : MainForm.Deep;
                kv.Value.ForeColor = on ? Color.White : MainForm.FgDim;
                kv.Value.FlatAppearance.BorderColor = on ? MainForm.Accent : MainForm.Line;
                kv.Value.Invalidate();
            }
            RefreshUiStates();
        }

        public void OnPageShown()
        {
            EnsureHostHandles();
            LayoutTopBarRight();
            SelectSlot(activeKey);
            if (!uiOnlyMode && !G.SuppressProcessLaunch && ConsoleDockManager.AutoDockEnabled)
                TriggerScanAsync(false);
        }

        public void TriggerScanAsync(bool includeManualReleased)
        {
            if (IsDisposed || scanBusy) return;
            if (!includeManualReleased && !ConsoleDockManager.AutoDockEnabled) return;
            EnsureHostHandles();
            IntPtr selfHandle = IntPtr.Zero;
            try { if (owner != null && !owner.IsDisposed && owner.IsHandleCreated) selfHandle = owner.Handle; } catch { }
            scanBusy = true;
            System.Threading.Tasks.Task.Run(delegate
            {
                try
                {
                    var found = ConsoleDockManager.ScanCandidates(selfHandle, includeManualReleased);
                    if (found.Count > 0 && !IsDisposed)
                    {
                        try
                        {
                            BeginInvoke(new Action(delegate
                            {
                                if (IsDisposed) return;
                                foreach (var c in found)
                                {
                                    Panel host;
                                    if (hostPanels.TryGetValue(c.Key, out host) && !host.IsDisposed)
                                        ConsoleDockManager.Attach(c.Key, c.Hwnd, c.Pid, c.Title, host);
                                }
                                RefreshUiStates();
                            }));
                        }
                        catch { }
                    }
                    else if (!IsDisposed)
                    {
                        try { BeginInvoke(new Action(RefreshTabDotsOnly)); } catch { }
                    }
                }
                catch { }
                finally { scanBusy = false; }
            });
        }

        private bool IsComponentRunning(string key)
        {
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

        private Color GetSlotStatusColor(string key)
        {
            if (ConsoleDockManager.IsSlotDocked(key)) return DotDocked;
            if (IsComponentRunning(key)) return DotRunning;
            return DotStopped;
        }

        private void RefreshTabDotsOnly()
        {
            if (IsDisposed) return;
            foreach (var kv in tabBtns)
                if (!kv.Value.IsDisposed) kv.Value.Invalidate();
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
                string name = ConsoleDockManager.DisplayNameOf(key);

                Panel card = emptyCards[key];
                card.Visible = !docked;
                if (!docked)
                {
                    if (running)
                    {
                        emptyTitles[key].Text = name + " 正在独立窗口运行";
                        emptyDescs[key].Text = ConsoleDockManager.AutoDockEnabled
                            ? "窗口当前未接入管理器（可能已手动弹出，或运行在 Windows Terminal 中）。\n点击下方按钮可尝试重新接入到此处。"
                            : "「自动接入」开关当前已关闭。\n点击下方按钮可手动接回，或打开右上角「自动接入」开关。";
                        emptyActionBtns[key].Text = "立即接入窗口";
                    }
                    else
                    {
                        emptyTitles[key].Text = name + " 当前未运行";
                        emptyDescs[key].Text = "启动 " + name + " 后，管理器会在 1~2 秒内自动将其控制台窗口接入到这里。\n退出管理器时会自动释放回桌面，不会中断运行。";
                        emptyActionBtns[key].Text = "启动 / 重启 " + name;
                    }
                    CenterEmptyCard(key);
                }
                else
                {
                    ConsoleDockManager.ResizeSlot(key, hostPanels[key]);
                }
            }

            bool curDocked = ConsoleDockManager.IsSlotDocked(activeKey);
            btnPopCurrent.Enabled = curDocked;
            btnReleaseAll.Enabled = ConsoleDockManager.DockedCount > 0;
            RefreshTabDotsOnly();
        }

        private void CenterEmptyCard(string key)
        {
            Panel host, card;
            if (!hostPanels.TryGetValue(key, out host) || !emptyCards.TryGetValue(key, out card)) return;
            if (host.IsDisposed || card.IsDisposed) return;
            int x = Math.Max(16, (host.ClientSize.Width - card.Width) / 2);
            int y = Math.Max(16, (host.ClientSize.Height - card.Height) / 2);
            card.Location = new Point(x, y);
        }

        private void OnEmptyActionClick(string key)
        {
            if (IsComponentRunning(key))
            {
                ConsoleDockManager.ClearManualReleased();
                TriggerScanAsync(true);
                return;
            }
            if (owner == null || owner.IsDisposed) return;
            if (key == "ddbot") owner.RestartDDBotSafe();
            else if (key == "napcat") owner.RestartNapCatSafe();
            else if (key == "ddscr") owner.RestartDDScreenSafe();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { if (scanTimer != null) { scanTimer.Stop(); scanTimer.Dispose(); } } catch { }
            }
            base.Dispose(disposing);
        }
    }
}
