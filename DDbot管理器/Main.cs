// Main.cs - 入口（单实例 Mutex）、主窗（托盘+日志+按钮）、监控线程、保活定时器、通知发送
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DDBOTManager
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool createdNew;
            // 🔴 单实例用命名 Mutex；Global 被拒的环境回退 Local（审查 LOW）
            Mutex m = null;
            try { m = new Mutex(true, "Global\\DDBOTManager_SingleInstance", out createdNew); }
            catch
            {
                try { m = new Mutex(true, "Local\\DDBOTManager_SingleInstance", out createdNew); }
                catch (Exception ex) { MessageBox.Show("单实例互斥创建失败: " + ex.Message, "错误"); return; }
            }
            if (!createdNew)
            {
                try { if (!m.WaitOne(500, false)) { MessageBox.Show("DDBOT 管理器已在运行。", "提示"); return; } createdNew = true; }
                catch (AbandonedMutexException) { }
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            // 🔴 全局异常落盘：任何未处理异常写 crash.log 并继续（winexe 默认弹 WER 后静默退出，
            //    曾导致"点登录获取进程消失"无从定位）
            Application.ThreadException += (sender, e) => {
                try {
                    File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "crash.log"),
                        DateTime.Now.ToString("HH:mm:ss") + " [ThreadException] " + e.Exception + "\r\n");
                } catch { }
            };
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            AppDomain.CurrentDomain.UnhandledException += (sender, e) => {
                try {
                    File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "crash.log"),
                        DateTime.Now.ToString("HH:mm:ss") + " [Unhandled] " + e.ExceptionObject + "\r\n");
                } catch { }
            };
            // 🔴 csc 编译的 exe 不带 TargetFrameworkAttribute 时，.NET 默认安全协议是
            //    Ssl3|Tls（不含 Tls12）——GitHub/镜像 CDN 全部要求 TLS1.2+，必须显式开启
            try
            {
                System.Net.ServicePointManager.SecurityProtocol =
                    System.Net.SecurityProtocolType.Tls12 | System.Net.SecurityProtocolType.Tls11 |
                    System.Net.SecurityProtocolType.Tls;
                System.Net.ServicePointManager.DefaultConnectionLimit = 16;
            }
            catch { }
            try { Application.Run(new MainForm()); }
            finally { if (createdNew) { try { m.ReleaseMutex(); } catch { } } }
        }
    }

    public class MonitorSnap
    {
        public bool Ready;   // 监控线程首拍落地前为 false——botTimer 不动作，防虚假崩溃邮件/误拉起
        public string DdText = "[..] DDBOT 检测中"; public bool DdRunning; public int DdPid;
        public string NapText = "[..] NapCat 检测中"; public bool NapRunning;
        public string DdsText = "[..] DD_Screen 检测中"; public bool DdsRunning;
        public string ServerText = "";
    }

    public class MainForm : Form
    {
        private Label statusLabel; private Label serverLabel; private TextBox logBox;
        private NotifyIcon tray; private ContextMenu trayMenu;
        private Button relayBtn; private Button topBtn; private Button stopBtn;
        private System.Windows.Forms.Timer statusTimer; private System.Windows.Forms.Timer botTimer;
        private int logShown = 0;
        private const int LogCapacity = 2000;   // 文本框保留的最大行数（超过走全量重建）

        [DllImport("user32.dll")] private static extern IntPtr FindWindow(string cls, string win);
        [DllImport("user32.dll")] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string win);
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        public MainForm()
        {
            Util.Init();
            bool iniExisted = Util.ReadIni();
            if (!iniExisted)
            {
                Util.SaveCfg();
                G.Log("未找到配置文件，已生成含占位符的 ddbot-manager.ini，请在设置中填写");
            }
            if (G.CfgGet("Migrated") == "1")
            {
                G.Log("检测到迁移标记：这是迁移后的首次运行，路径已指向新位置，标记已重置");
                G.CfgSet("Migrated", ""); Util.SaveCfg();
            }
            BuildUi();
            BuildTray();
            G.UiForm = this;
            // 新手教程：首次打开（ini 无 Onboarded 标记）时启动交互引导（Shown 后弹框，窗体已可见）
            Shown += delegate { try { Onboarding.MaybeStart(); } catch { } };
            // 中继先起（端口被占则提示并退出——单实例已由 Mutex 保证，撞端口=其他程序）
            Net.RelayStart(true);
            ResolveAllPathsSilent();
            if (G.CfgGet("AutoStart") == "1")
            {
                try { Util.SetAutoStart(true, true); } catch { }   // 静默补建（存在则不动），启动期不刷日志
            }
            // NapCat 掉线监控基线：首拍不发误报
            MainForm.NapCatWasRunning = Util.GetNapCatLauncherCmds().Count > 0;
            try { if (G.CfgGet("QrPngPath") != null && File.Exists(G.CfgGet("QrPngPath"))) G.LastQrMtime = File.GetLastWriteTime(G.CfgGet("QrPngPath")); } catch { }

            // 自动拉起 DDBOT（首启）
            bool init = false;
            try { init = Process.GetProcessesByName(G.DDBotExeName).Length > 0; } catch { }
            if (!init)
            {
                if (G.CfgGet("DDBotAutoPull") != "0") { G.Log("DDBOT 未运行，拉起..."); PullDDBot(); }
                else G.Log("DDBOT 未运行：自动拉起已关闭（设置-组件路径可开启），跳过首启拉起");
            }
            else G.Log("DDBOT 运行中");

            statusTimer = new System.Windows.Forms.Timer();
            statusTimer.Interval = 2000;
            statusTimer.Tick += StatusTimerTick;
            statusTimer.Start();
            int botSec; if (!int.TryParse(G.CfgGet("BotCheckSec"), out botSec) || botSec < 3) botSec = 5;
            botTimer = new System.Windows.Forms.Timer();
            botTimer.Interval = botSec * 1000;
            botTimer.Tick += BotTimerTick;
            botTimer.Start();

            // 后台监控线程（WMI 全部离开 UI 线程，UI 只贴现成字符串）
            Thread mon = new Thread(MonitorLoop);
            mon.IsBackground = true;
            mon.Start();
        }

        private void BuildUi()
        {
            Text = "DDBOT 管理器 v5.0";
            ClientSize = new Size(780, 500);
            MinimumSize = new Size(780, 500);
            StartPosition = FormStartPosition.Manual;
            Location = new Point(60, 60);
            Icon = SystemIcons.Application;

            statusLabel = new Label();
            statusLabel.Location = new Point(10, 8); statusLabel.Size = new Size(380, 136);
            statusLabel.Font = new Font("Consolas", 9);
            Controls.Add(statusLabel);

            serverLabel = new Label();
            serverLabel.Location = new Point(400, 8); serverLabel.Size = new Size(362, 136);
            serverLabel.Font = new Font("Consolas", 9);
            Controls.Add(serverLabel);

            logBox = new TextBox();
            logBox.Location = new Point(10, 148); logBox.Size = new Size(752, 230);
            logBox.Multiline = true; logBox.ReadOnly = true; logBox.ScrollBars = ScrollBars.Vertical;
            logBox.Font = new Font("Consolas", 9);
            logBox.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            logBox.WordWrap = true;   // 🔴 与 PS 版一致：长行按框宽自动换行（不裁切不隐藏）；
                                      // 滚动定位全用 EM_ 物理行消息，折行不影响贴底判定/锚定
            Controls.Add(logBox);

            string[] row1 = { "重启 DDBOT", "重启 NapCat", "重启 DD_Screen", "一键重启全部" };
            Action[] act1 = {
                delegate { RestartDDBotSafe(); UpdateComponentStatus(); },
                delegate { RestartNapCatSafe(); UpdateComponentStatus(); },
                delegate { RestartDDScreenSafe(); UpdateComponentStatus(); },
                delegate {
                    if (MessageBox.Show("确定重启全部组件？\n(DDBOT + DD_Screen + NapCat)", "一键重启", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    { RestartAllSafe(); UpdateComponentStatus(); }
                }
            };
            for (int i = 0; i < 4; i++)
            {
                Button b = new Button();
                b.Location = new Point(10 + i * 187, 385); b.Size = new Size(182, 36);
                b.Text = row1[i];
                b.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;   // 🔴 贴底随动：默认 Top|Left 会在窗口拉高后被日志框盖住（用户实测）
                if (i == 3) { b.BackColor = Color.FromArgb(255, 120, 90); b.ForeColor = Color.White; }
                int k = i;   // " 闭包捕获循环变量 i：点击时 i 已是终值 4 -> act1[4] 越界崩溃
                             //（IndexOutOfRangeException，用户实测四个重启按钮全炸；捕获局部副本修复）
                b.Click += delegate { act1[k](); };
                Controls.Add(b);
            }
            string[] row2 = { "发测试邮件", "SMTP 诊断", "关闭中继", "设置..." };
            for (int i = 0; i < 4; i++)
            {
                Button b = new Button();
                b.Location = new Point(10 + i * 187, 427); b.Size = new Size(182, 36);
                b.Text = row2[i];
                b.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
                if (i == 3) b.BackColor = Color.FromArgb(120, 170, 235);
                int idx = i;
                b.Click += delegate
                {
                    if (idx == 0) TestMailAsync();
                    else if (idx == 1) SmtpDiagnoseAsync();
                    else if (idx == 2) ToggleRelay();
                    else ConfigForm.ShowConfig();
                };
                Controls.Add(b);
                if (i == 2) relayBtn = b;
            }
            Action<Button, int, int, int, string> small = delegate(Button b, int x, int y, int w, string t)
            {
                b.Location = new Point(x, y); b.Size = new Size(w, 26); b.Text = t;
                b.Font = new Font("Microsoft Sans Serif", 8);
                b.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
                Controls.Add(b);
            };
            topBtn = new Button();
            small(topBtn, 10, 469, 90, "置顶");
            topBtn.Click += delegate { TopMost = !TopMost; topBtn.Text = TopMost ? "取消置顶" : "置顶"; };
            Button hideBtn = new Button();
            small(hideBtn, 105, 469, 90, "新手教程");
            hideBtn.Click += delegate { Onboarding.Restart(); };   // 用户定版：原「隐藏到托盘」改为随时重走新手教程
            Button exitBtn = new Button();
            small(exitBtn, 200, 469, 90, "退出管理器");
            exitBtn.ForeColor = Color.Firebrick;
            exitBtn.Click += delegate {
                if (MessageBox.Show("确定退出？中继和保活都会停止！", "确认退出", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) SafeExit();
            };
            Button refreshBtn = new Button();
            small(refreshBtn, 295, 469, 90, "刷新状态");
            refreshBtn.Click += delegate { UpdateComponentStatus(); UpdateServerStatsNow(); };
            Button tailBtn = new Button();
            small(tailBtn, 390, 469, 90, "回到底部");
            tailBtn.Click += delegate { logBox.SelectionStart = logBox.TextLength; logBox.ScrollToCaret(); };
            stopBtn = new Button();
            small(stopBtn, 485, 469, 90, "停止下载");
            stopBtn.ForeColor = Color.Firebrick;
            stopBtn.Click += delegate {
                if (G.DlActive <= 0) { G.Log("当前没有进行中的下载"); return; }
                G.DlCancel = true;
                G.Log("已请求停止下载，后台将在 1 秒内中止并清除半截文件");
            };
            Button testInject = new Button();
            testInject.Location = new Point(606, 469); testInject.Size = new Size(156, 26);
            testInject.Text = "测试注入掉线事件";
            testInject.Font = new Font("Microsoft Sans Serif", 8);
            testInject.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            testInject.Click += delegate { TestInjectOffline(); };
            Controls.Add(testInject);
        }

        private void BuildTray()
        {
            trayMenu = new ContextMenu();
            trayMenu.MenuItems.Add("打开主窗口", delegate { ShowStatusWindow(); });
            trayMenu.MenuItems.Add("-");
            trayMenu.MenuItems.Add("重启 DDBOT", delegate { RestartDDBotSafe(); UpdateComponentStatus(); });
            trayMenu.MenuItems.Add("重启 NapCat", delegate { RestartNapCatSafe(); UpdateComponentStatus(); });
            trayMenu.MenuItems.Add("一键重启全部", delegate { RestartAllSafe(); UpdateComponentStatus(); });
            trayMenu.MenuItems.Add("-");
            trayMenu.MenuItems.Add("测试邮件", delegate { TestMailAsync(); });
            trayMenu.MenuItems.Add("退出管理器", delegate { SafeExit(); });
            tray = new NotifyIcon();
            tray.Icon = SystemIcons.Application;
            tray.Text = "DDBOT 管理器";
            tray.ContextMenu = trayMenu;
            tray.Visible = true;
            tray.DoubleClick += delegate { ShowStatusWindow(); };
        }

        private void ShowStatusWindow()
        {
            Show(); WindowState = FormWindowState.Normal; Activate();
        }

        private void SafeExit()
        {
            Net.RelayStop();
            Net.StopOfflineWS();
            try { tray.Visible = false; tray.Dispose(); } catch { }
            RefreshTrayArea();
            Application.Exit();
        }

        // ================= 日志渲染（增量追加 + 视口保持，bug 47 全套修复） =================
        private long lastLogVersion = -1;

        private void RenderLog()
        {
            long version;
            string[] arr = G.DrainLog(out version);
            if (arr.Length == 0 && logShown == 0) return;
            if (version == lastLogVersion) return;
            lastLogVersion = version;
            bool atBottom;
            int first = 0;
            const int EM_GETFIRSTVISIBLELINE = 0x00CE, EM_LINESCROLL = 0x00B6, EM_GETLINECOUNT = 0x00BA, WM_SETREDRAW = 0x000B;
            int lineH = (int)Math.Ceiling(logBox.Font.GetHeight()) + 1;
            int visLines = Math.Max(1, logBox.ClientSize.Height / lineH);
            if (logShown > 0 && logShown < arr.Length && arr.Length - logShown < 200)
            {
                // ---- 增量追加：新行必然是尾部切片 ----
                first = (int)SendMessage(logBox.Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero).ToInt32();
                int totalPhys = (int)SendMessage(logBox.Handle, EM_GETLINECOUNT, IntPtr.Zero, IntPtr.Zero).ToInt32();
                atBottom = (first + visLines + 2) >= totalPhys;
                SendMessage(logBox.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
                StringBuilder sb = new StringBuilder();
                for (int i = logShown; i < arr.Length; i++) sb.Append("\r\n").Append(arr[i]);
                logBox.AppendText(sb.ToString());
                SendMessage(logBox.Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
                // 🔴 跟随/锚定必须在重开重绘【之后】：SETREDRAW(0) 期间滚动条范围不重算，
                //    ScrollToCaret 会被钳在旧的最大位置（= 原地不动），实测贴底不跟随的根因
                if (atBottom)
                {
                    SendMessage(logBox.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)1000000);   // 相对大值 → 钳到真正底部
                    logBox.SelectionStart = logBox.TextLength;
                    logBox.ScrollToCaret();
                }
                else
                {
                    // ⚠ EM_LINESCROLL 是相对滚动：绝对定位 = 回顶(大负数) + 下滚 first 行
                    int fc = logBox.GetFirstCharIndexFromLine(Math.Max(0, first));
                    if (fc >= 0) { logBox.SelectionStart = fc; logBox.SelectionLength = 0; }
                    SendMessage(logBox.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)(-1000000));
                    SendMessage(logBox.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)first);
                }
                logBox.Invalidate();
                if (!atBottom)
                {
                    // 二次兜底（对齐 PS）：重绘后消息循环可能再对齐 caret，重滚一次
                    SendMessage(logBox.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)(-1000000));
                    SendMessage(logBox.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)first);
                }
            }
            else
            {
                // ---- 全量重建：启动 / 队列裁剪（内容位移需校正）/ 计数失真 ----
                int oldPhys = 0;
                try { oldPhys = (int)SendMessage(logBox.Handle, EM_GETLINECOUNT, IntPtr.Zero, IntPtr.Zero).ToInt32(); } catch { }
                oldPhys = Math.Max(1, oldPhys);
                first = 0;
                try { first = (int)SendMessage(logBox.Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero).ToInt32(); } catch { }
                atBottom = (first + visLines + 2) >= oldPhys;
                // deleted 用逻辑条目数（上一帧内容 = logShown 条）：物理行与逻辑行在折行下不相等，
                // 旧写法 oldPhys-arr.Length 会把"折行多出来的物理行"误当裁剪位移 → 视口锚定偏高
                int deleted = Math.Max(0, logShown - arr.Length);
                int target = Math.Max(0, first - deleted);
                SendMessage(logBox.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
                logBox.Lines = arr;
                SendMessage(logBox.Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
                if (atBottom)
                {
                    SendMessage(logBox.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)1000000);
                    logBox.SelectionStart = logBox.TextLength;
                    logBox.ScrollToCaret();
                }
                else
                {
                    int fc = logBox.GetFirstCharIndexFromLine(target);
                    if (fc >= 0) { logBox.SelectionStart = fc; logBox.SelectionLength = 0; }
                    SendMessage(logBox.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)(-1000000));
                    SendMessage(logBox.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)target);
                }
                logBox.Invalidate();
                if (!atBottom)
                {
                    // 二次兜底（对齐 PS）：重绘后再滚一次
                    SendMessage(logBox.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)(-1000000));
                    SendMessage(logBox.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)target);
                }
            }
            logShown = arr.Length;
        }

        // ================= 后台监控线程（WMI 全离场，UI 零查询） =================
        private static bool NapCatWasRunning = false;
        private static MonitorSnap snap = new MonitorSnap();
        private static object snapLock = new object();

        private void MonitorLoop()
        {
            while (true)
            {
                try
                {
                    if (!G.MigrationInProgress)
                    {
                        MonitorSnap s = new MonitorSnap();
                        string ddName = G.MonitorDDBotName;
                        try
                        {
                            Process[] p1 = Process.GetProcessesByName(ddName);
                            if (p1.Length > 0)
                            {
                                s.DdRunning = true; s.DdPid = p1[0].Id;
                                s.DdText = "[OK] DDBOT (PID " + p1[0].Id + ")";
                            }
                            else { s.DdRunning = false; s.DdPid = 0; s.DdText = "[..] DDBOT 未运行"; }
                        }
                        catch { s.DdRunning = false; s.DdText = "[..] DDBOT 未运行"; }
                        // 版本并到状态行（用户 2026-10-10 需求）：DDBOT=Go 构建时间·变体；NapCat=Core Version
                        string ddVer = G.DDBotVersionText;
                        s.DdText = ddVer.Length > 0 ? s.DdText + " " + ddVer : s.DdText;
                        try
                        {
                            var cmds = Util.GetNapCatLauncherCmds();
                            if (cmds.Count > 0) { s.NapRunning = true; s.NapText = "[OK] NapCat (窗口 PID " + cmds[0].Id + ")"; }
                            else { s.NapRunning = false; s.NapText = "[--] NapCat 未运行"; }
                        }
                        catch { s.NapRunning = false; s.NapText = "[--] NapCat 未运行"; }
                        string napVer = G.NapCatVersionText;
                        s.NapText = napVer.Length > 0 ? s.NapText + " v" + napVer : s.NapText;
                        try
                        {
                            Process[] p3 = Process.GetProcessesByName("DD_Screen");
                            if (p3.Length > 0) { s.DdsRunning = true; s.DdsText = "[OK] DD_Screen (PID " + p3[0].Id + ")"; }
                            else { s.DdsRunning = false; s.DdsText = "[..] DD_Screen 未运行"; }
                        }
                        catch { s.DdsRunning = false; s.DdsText = "[..] DD_Screen 未运行"; }
                        StringBuilder sb = new StringBuilder();
                        try
                        {
                            foreach (ManagementObject o in new ManagementObjectSearcher("SELECT LoadPercentage FROM Win32_Processor").Get())
                            {
                                object lp = o["LoadPercentage"];
                                if (lp != null) { sb.AppendLine("CPU: " + lp + "%"); break; }
                            }
                        }
                        catch { sb.AppendLine("CPU: 获取失败"); }
                        try
                        {
                            foreach (ManagementObject o in new ManagementObjectSearcher("SELECT TotalVisibleMemorySize, FreePhysicalMemory FROM Win32_OperatingSystem").Get())
                            {
                                ulong tot = Convert.ToUInt64(o["TotalVisibleMemorySize"]);
                                ulong free = Convert.ToUInt64(o["FreePhysicalMemory"]);
                                double used = tot > 0 ? (tot - free) / 1048576.0 : 0;
                                double total = tot / 1048576.0;
                                int pct = tot > 0 ? (int)Math.Round((tot - free) * 100.0 / tot) : 0;
                                sb.AppendLine(string.Format("内存: {0:F1} / {1:F1} GB ({2}%)", used, total, pct));
                                break;
                            }
                        }
                        catch { sb.AppendLine("内存: 获取失败"); }
                        try
                        {
                            foreach (ManagementObject o in new ManagementObjectSearcher("SELECT DeviceID, Size, FreeSpace FROM Win32_LogicalDisk WHERE DriveType=3").Get())
                            {
                                string id = Net.JsonStr(o["DeviceID"]).TrimEnd(':');   // DeviceID 自带冒号（"C:"），再拼一次会成 "C::"
                                ulong size = o["Size"] as ulong? ?? 0;
                                ulong free = o["FreeSpace"] as ulong? ?? 0;
                                if (size == 0) continue;
                                int pct = (int)Math.Round((size - free) * 100.0 / size);
                                sb.AppendLine(string.Format("磁盘 {0}: {1:F1} / {2:F1} GB ({3}%)", id, (size - free) / 1073741824.0, size / 1073741824.0, pct));
                            }
                        }
                        catch { sb.AppendLine("磁盘: 获取失败"); }
                        s.ServerText = sb.ToString();
                        s.Ready = true;
                        lock (snapLock) { snap = s; }
                    }
                }
                catch { }
                Thread.Sleep(5000);
            }
        }

        // ================= UI 2 秒定时器：贴日志/状态/消费后台结果 =================
        private void StatusTimerTick(object sender, EventArgs e)
        {
            try
            {
                RenderLog();
                UpdateComponentStatus();
                MonitorSnap s;
                lock (snapLock) { s = snap; }
                serverLabel.Text = s.ServerText;
                UpdateRelayBtn();

                lock (G.ResLock)
                {
                    // 检查更新结果：填充三个版本下拉（选中维持，否则最新）
                    if (G.PendingVerLists != null)
                    {
                        VerLists vl = G.PendingVerLists; G.PendingVerLists = null;
                        Versions.DDList = vl.Dd; Versions.NapList = vl.Nap;
                        Versions.QQList = vl.Qq; Versions.QQListAll = vl.QqAll;
                        Versions.SelNapMinQQ = vl.NapMinQQ;
                        string oldDD = Versions.DDBotSel != null ? Versions.DDBotSel.Label : "";
                        string oldNap = Versions.NapCatSel != null ? Versions.NapCatSel.Label : "";
                        ConfigForm.ApplyVerLists(vl, oldDD, oldNap);
                    }
                    if (G.PendingVerLabel != null)
                    {
                        string t = G.PendingVerLabel; G.PendingVerLabel = null;
                        ConfigForm.SetVerLabelText(t);
                    }
                    if (G.PendingMirrorSpeed != null)
                    {
                        Dictionary<string, int> ms = G.PendingMirrorSpeed; G.PendingMirrorSpeed = null;
                        ConfigForm.ApplyMirrorSpeed(ms);
                    }
                    if (G.PendingMirrorPick != null)
                    {
                        string p = G.PendingMirrorPick; G.PendingMirrorPick = null;
                        ConfigForm.ApplyMirrorPick(p);
                    }
                    if (G.CfgUpdate != null)
                    {
                        Dictionary<string, string> cu = G.CfgUpdate; G.CfgUpdate = null;
                        foreach (var kv in cu) G.CfgSet(kv.Key, kv.Value);
                        Util.SaveCfg();
                        G.Log("配置已更新并保存 (" + string.Join(", ", new List<string>(cu.Keys).ToArray()) + ")");
                    }
                    if (G.RefreshPaths)
                    {
                        G.RefreshPaths = false;
                        Util.ResolveAllPaths();
                        G.Log("已刷新组件路径");
                    }
                    // 路径和配置先落位，再解除对应组件的安装挂起。
                    G.ApplyFinishedInstallJobs();
                    // NapCat 版本探针结果：推荐 QQ 插到下拉首位，并按最低 QQ 重过滤
                    if (G.PendingNapProbe != null)
                    {
                        NapProbeResult pr = G.PendingNapProbe; G.PendingNapProbe = null;
                        if (Versions.NapCatSel != null && Versions.NapCatSel.Tag == pr.Tag)
                        {
                            Versions.SelNapMinQQ = pr.MinQQ;
                            var baseList = Versions.QQListAll;
                            if (!string.IsNullOrEmpty(pr.RecVer) && !string.IsNullOrEmpty(pr.RecUrl))
                            {
                                var dup = baseList.FirstOrDefault(ee => ee.Ver == pr.RecVer);
                                var recSrc = new QQChannel { Src = "rec", Url = pr.RecUrl };
                                if (dup != null)
                                {
                                    baseList.Remove(dup);
                                    dup.Urls.Insert(0, recSrc);
                                    dup.Label = dup.Label.Contains("含推荐直链") ? dup.Label : dup.Label.Replace("（历史", "（含推荐直链").Replace("（镜像仓库历史版）", "（含推荐直链）");
                                    baseList.Insert(0, dup);
                                }
                                else
                                {
                                    baseList.Insert(0, new VerEntry
                                    {
                                        Ver = pr.RecVer, Label = "QQ " + pr.RecVer + "（NapCat 推荐直链）",
                                        Urls = new List<QQChannel> { recSrc }, Date = ""
                                    });
                                }
                                Versions.QQListAll = baseList;
                            }
                            bool ignore = ConfigForm.QQIgnoreChecked();
                            string keep = Versions.QQSel != null ? Versions.QQSel.Label : "";
                            var qqUse = Versions.FilterQQList(Versions.SelNapMinQQ, ignore);
                            if (!string.IsNullOrEmpty(pr.RecVer) && qqUse.All(ee => ee.Urls == null || ee.Urls.Count == 0 || ee.Urls[0].Src != "rec"))
                            {
                                var rec = Versions.QQListAll.FirstOrDefault(ee => ee.Urls != null && ee.Urls.Count > 0 && ee.Urls[0].Src == "rec");
                                if (rec != null) qqUse.Insert(0, rec);
                            }
                            Versions.QQList = qqUse;
                            ConfigForm.FillQQCombo(qqUse, keep);
                        }
                    }
                    // GitHub Device Flow 后台结果
                    if (G.PendingDevFlow != null)
                    {
                        DevFlowResult df = G.TakeDeviceFlowResult();
                        // 🔴 弹窗/剪贴板等 UI 动作投递到锁外执行——持 ResLock 弹模态框会阻塞
                        //    后台线程的结果投递（审查 #14）
                        if (df.Stage == "code")
                        {
                            G.Ui(delegate {
                                try { Clipboard.SetText(df.UserCode); } catch { }
                                try { if (df.VerifyUri.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) Process.Start(df.VerifyUri); else G.Log("授权页地址异常（非 github.com），已拒绝打开: " + df.VerifyUri); } catch { }
                                G.Log("GitHub 登录：等待浏览器授权（用户码 " + df.UserCode + "）");
                                MessageBox.Show("浏览器已打开 GitHub 授权页（github.com/login/device）。\n\n在页面输入用户码并点 Authorize：\n\n    " + df.UserCode + "\n\n（用户码已复制到剪贴板；授权成功后 Token 会自动填入并保存）", "浏览器登录 GitHub", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            });
                        }
                        else if (df.Stage == "done")
                        {
                            ConfigForm.SetTokenAndSave(df.Token);
                            G.Log("GitHub Token 已通过浏览器登录获取（已写入 ini，输入框已同步）");
                            G.Ui(delegate { MessageBox.Show("Token 已获取并保存生效（无需再点『保存并同步』）。", "成功", MessageBoxButtons.OK, MessageBoxIcon.Information); });
                        }
                        else
                        {
                            G.Log("GitHub 登录失败: " + df.Msg);
                            if (df.Stage == "badclient")
                            {
                                G.Ui(delegate {
                                    string nc = ConfigForm.ShowClientIdDialog(df.Msg + "请核对 Client ID 是否完整，应用设置页是否已勾选 Enable Device Flow。");
                                    if (nc != null) Net.StartDeviceFlow(nc);
                                });
                            }
                            else G.Ui(delegate { MessageBox.Show(df.Msg, "登录失败", MessageBoxButtons.OK, MessageBoxIcon.Warning); });
                        }
                    }
                }
            }
            catch { }
        }

        // ================= 保活定时器（对应 PS botTimer） =================
        private Dictionary<string, bool> warned = new Dictionary<string, bool>();
        // 登录二维码弹窗单例（NapCat 登录码 / DDBOT 微博码；QrPopup 内部轮询文件：变化即刷新、
        // 被程序清理即判定扫码成功并自动关闭、X 可手动关）
        private QrPopup napQrPop = null, ddbQrPop = null;
        private DateTime? LastWeiboQrMtime = null, NapQrPopMtime = null;   // NapQrPopMtime=已弹过窗的码（首次出现/变化/管理器中途启动三场景都弹一次）
        private DateTime? DDBotQrPopMtime = null;   // DDBOT qrcode.png（QQ/B站共用）已弹过窗的码

        // 弹出（或聚焦已存在的）登录二维码窗口；检测在 UI 定时器线程，直接操作控件
        private void ShowLoginQrPopup(ref QrPopup slot, string title, string file, string tip)
        {
            try
            {
                if (slot == null || slot.IsDisposed) slot = new QrPopup(title, file, tip, true);
                if (!slot.Visible) slot.Show();
                else slot.Activate();
            }
            catch { }
        }

        private void BotTimerTick(object sender, EventArgs e)
        {
            if (G.MigrationInProgress) return;
            try
            {
                MonitorSnap s;
                lock (snapLock) { s = snap; }
                if (!s.Ready) return;   // 监控首拍未落地不动作（防虚假"进程消失"邮件）
                // ---- DDBOT 保活（安装进行中整段跳过；Hold=更新后等待手动启动） ----
                bool dirOk = !string.IsNullOrEmpty(G.CfgGet("DDBotDir")) && Directory.Exists(G.CfgGet("DDBotDir")) && !string.IsNullOrEmpty(G.DDBotExe);
                if (!G.InstallInProgress)
                {
                    if (G.DDBotHold && !s.DdRunning)
                    {
                        SetTrayText("DDBOT 管理器 - DDBOT 已更新，等待手动启动");
                    }
                    else if (!s.DdRunning && dirOk)
                    {
                        if (G.CfgGet("DDBotAutoPull") != "0")
                        {
                            SetTrayText("DDBOT 管理器 - DDBOT 掉线");
                            G.Log("DDBOT 已退出，自动拉起（后台执行）...");
                            G.StartCount++; G.LastRestartTime = DateTime.Now;
                            Task.Run(delegate { PullDDBot(); });
                        }
                        else
                        {
                            SetTrayText("DDBOT 管理器 - DDBOT 掉线");
                            if (!warned.ContainsKey("ddbotpull") || !warned["ddbotpull"])
                            {
                                warned["ddbotpull"] = true;
                                G.Log("DDBOT 未运行：自动拉起已关闭（设置-组件路径可开启），保持不拉起");
                            }
                        }
                    }
                    else if (!s.DdRunning && !dirOk)
                    {
                        if (!warned.ContainsKey("ddbotdir") || !warned["ddbotdir"])
                        {
                            warned["ddbotdir"] = true;
                            G.Log("DDBOT 目录未配置或不存在，不执行自动拉起（配置好路径后自动恢复保活）");
                        }
                        SetTrayText("DDBOT 管理器 - DDBOT 未配置");
                    }
                    else if (s.DdRunning)
                    {
                        G.DDBotHold = false;   // DDBOT 在跑（手动启动也算），保活恢复正常接管
                        SetTrayText("DDBOT 管理器");
                    }
                }
                // ---- DD_Screen 保活（自动拉起可配置，默认关） ----
                string dsDir = G.CfgGet("DDScrDir");
                if (!s.DdsRunning && !string.IsNullOrEmpty(dsDir) && Directory.Exists(dsDir))
                {
                    if (G.CfgGet("DDScrAutoPull") == "1")
                    {
                        SetTrayText("DDBOT 管理器 - DD_Screen 掉线");
                        G.Log("DD_Screen 已退出，后台清理残留窗口并拉起...");
                        string dsDirKeep = G.CfgGet("DDScrDir");
                        Task.Run(delegate { DdsKeepJob(dsDirKeep); });
                    }
                    else
                    {
                        SetTrayText("DDBOT 管理器 - DD_Screen 掉线");
                        if (!warned.ContainsKey("ddscrpull") || !warned["ddscrpull"])
                        {
                            warned["ddscrpull"] = true;
                            G.Log("DD_Screen 未运行：自动拉起未开启（默认关闭，设置-组件路径可开启）");
                        }
                    }
                }
                // ---- NapCat 监控（进程消失=崩溃通知；人工重启期间静默） ----
                bool muted = G.NapCatMuteUntil != null && DateTime.Now < G.NapCatMuteUntil.Value;
                bool napRunning = s.NapRunning;
                if (NapCatWasRunning && !napRunning)
                {
                    if (muted) G.Log("NapCat 进程已消失（人工重启中，静默）");
                    else
                    {
                        G.Log("NapCat 进程已消失");
                        NapCatCrashNotify();
                        NapCatAutoRecover();
                    }
                }
                NapCatWasRunning = napRunning;
                if (napRunning && G.NapCatRecoverFail > 0)
                {
                    G.Log("NapCat 已恢复运行，重置自动重试计数");
                    G.NapCatRecoverFail = 0; G.NapCatRecoverAt = null;
                }
                // ---- 二维码变化 = 需扫码（独立冷却；人工重启期间刷新不算） ----
                string qr = G.CfgGet("QrPngPath");
                if (napRunning && !string.IsNullOrEmpty(qr) && File.Exists(qr))
                {
                    // 只弹"本次启动后生成的新码"：码 mtime 早于 NapCat 进程启动时间 = 上轮残留的
                    // 过期码，弹了也是扫不上的废码（用户实测反馈）；登录成功后 NapCat 会清码文件
                    // = 已登录时文件不存在自然不弹。三个状态全覆盖。
                    DateTime napStart = DateTime.MinValue;
                    try
                    {
                        Process[] nps = Process.GetProcessesByName("NapCatWinBootMain");
                        if (nps.Length > 0) napStart = nps[0].StartTime;
                    }
                    catch { }
                    DateTime mt = File.GetLastWriteTime(qr);
                    bool fresh = napStart != DateTime.MinValue && mt >= napStart.AddSeconds(-2);
                    if (fresh && (NapQrPopMtime == null || mt > NapQrPopMtime.Value))
                    {
                        NapQrPopMtime = mt;
                        ShowLoginQrPopup(ref napQrPop, "NapCat 登录扫码",
                            qr, "手机 QQ 扫码后，请勾选「默认登录」再点授权——之后的快速登录才免确认。");
                    }
                    if (G.LastQrMtime != null && mt > G.LastQrMtime.Value)
                    {
                        if (muted) G.Log("检测到二维码变化（人工重启中，静默）");
                        else
                        {
                            G.Log("检测到二维码变化（需扫码登录）");
                            QrScanNotify();
                            // 顺序不能换：先抢占 WS 发 bot_offline，再自动重启（反了会死锁）
                            Net.SendOfflineEventViaWS();
                            NapCatQrRecover();
                        }
                    }
                    G.LastQrMtime = mt;
                }
                else if (!napRunning) NapQrPopMtime = null;   // NapCat 重启后新码必然 mtime 更新，重置防漏弹
                // ---- DDBOT 扫码码（源码全景，2026-10-12 实查 DDBOT-WSa-next-dev）：
                //  ① <DDBotDir>\qrcode.png —— DDBOT 本体 QQ 登录码（token 失效时 bot/bot/login.go）
                //     与 B 站扫码登录码（lsp/bilibili/qrlogin.go）共用同一文件名，登录流程结束即删；
                //  ② <DDBotDir>\weibo_debug.png —— 微博扫码码（lsp/weibo/qrlogin.go，OutputDir="."）。
                //  🔴 微博码文件名是 weibo_debug.png——旧监测盯的 weibo_qrcode.png 在源码里不存在（臆造名，从未生效）。
                //  两文件都只弹"本次 DDBOT 启动后的新码"（残留旧码不弹，同 NapCat 判定）。
                if (s.DdRunning && !string.IsNullOrEmpty(G.CfgGet("DDBotDir")))
                {
                    string ddDir = G.CfgGet("DDBotDir");
                    DateTime dStart = DateTime.MinValue;
                    try
                    {
                        Process[] dps = Process.GetProcessesByName(G.DDBotExeName);
                        if (dps.Length > 0) dStart = dps[0].StartTime;
                    }
                    catch { }
                    if (dStart != DateTime.MinValue)
                    {
                        // ① qrcode.png —— 用户定版（2026-10-12）：DDBOT 的 QQ 登录全由 NapCat 负责，
                        // 此文件**只用于 B 站扫码登录**，标题/文案固定，不做场景判定
                        string dqr = Path.Combine(ddDir, "qrcode.png");
                        if (File.Exists(dqr))
                        {
                            DateTime dmt = File.GetLastWriteTime(dqr);
                            if (dmt >= dStart.AddSeconds(-2) && (DDBotQrPopMtime == null || dmt > DDBotQrPopMtime.Value))
                            {
                                DDBotQrPopMtime = dmt;
                                ShowLoginQrPopup(ref ddbQrPop, "DDBOT - B 站扫码登录",
                                    dqr, "请用手机 B 站 App 扫描下方二维码登录（为防风险，请使用小号）。");
                            }
                        }
                        else DDBotQrPopMtime = null;
                        // ② 微博登录码
                        string wqr = Path.Combine(ddDir, "weibo_debug.png");
                        if (File.Exists(wqr))
                        {
                            DateTime wmt = File.GetLastWriteTime(wqr);
                            if (wmt >= dStart.AddSeconds(-2) && (LastWeiboQrMtime == null || wmt > LastWeiboQrMtime.Value))
                            {
                                LastWeiboQrMtime = wmt;
                                G.Log("检测到微博登录二维码（DDBOT 生成）");
                                ShowLoginQrPopup(ref ddbQrPop, "DDBOT - 微博扫码登录",
                                    wqr, "请用手机微博 App 扫描下方二维码登录（为防风险，请使用小号）。");
                            }
                        }
                        else LastWeiboQrMtime = null;
                    }
                }
            }
            catch { }
        }

        // ================= 组件操作 =================
        public bool StartDDBot()
        {
            try
            {
                string dir = G.CfgGet("DDBotDir");
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                {
                    if (!warned.ContainsKey("ddbot")) { G.Log("DDBOT 目录未配置或不存在: " + dir); warned["ddbot"] = true; }
                    return false;
                }
                string exe = Util.GetDDBotExe(dir);
                if (string.IsNullOrEmpty(exe)) { G.Log("DDBOT 目录下未找到 exe（已按 DDBOT-WSa/DDBOT_windows_amd64/DDBOT.exe 精确 + DDBOT* 模糊在该目录内查找）: " + dir); return false; }
                // 验证用实际 exe 的进程名——G.DDBotExeName 可能因装新版而与本次启动的名字不符
                string pn = Path.GetFileNameWithoutExtension(exe);
                DateTime startAt = DateTime.Now;
                Util.StartProcess(exe, dir, Util.GetDDBotWindowTitle());
                Thread.Sleep(3000);
                var r = Process.GetProcessesByName(pn);
                if (r.Length > 0)
                {
                    G.StartCount++; G.LastRestartTime = DateTime.Now;
                    G.Ui(delegate { SetTrayText("DDBOT 管理器"); });   // 可能从后台重启线程调用，UI 组件必须投递
                    G.Log("DDBOT 已拉起 (PID " + r[0].Id + ")");
                    return true;
                }
                G.Log("DDBOT 启动失败: " + DescribeDDBotExit(dir, startAt)); return false;
            }
            catch (Exception ex) { G.Log("DDBOT 启动异常: " + ex.Message); return false; }
        }

        // 启动后 3 秒进程即消失：读 DDBOT 日志给真实原因（配置错误时通常连日志都不生成）
        private static string DescribeDDBotExit(string dir, DateTime startAt)
        {
            try
            {
                string f = Path.Combine(dir, "logs", DateTime.Now.ToString("yyyy-MM-dd") + ".log");
                // 日志尾部时间戳早于本次启动 → 本次根本没写日志（读旧记录会误导排查方向）
                string[] all = File.Exists(f) ? File.ReadAllLines(f, Encoding.UTF8) : new string[0];
                DateTime lastLog = DateTime.MinValue;
                if (all.Length > 0)
                {
                    try
                    {
                        string t = all[all.Length - 1];
                        int a = t.IndexOf("time=\"");
                        if (a >= 0) lastLog = DateTime.Parse(t.Substring(a + 6, 19), null, System.Globalization.DateTimeStyles.None);
                    }
                    catch { }
                }
                if (lastLog < startAt.AddSeconds(-5))
                {
                    string hint = "";
                    try { hint = "；application.yaml 最近修改于 " + File.GetLastWriteTime(Path.Combine(dir, "application.yaml")).ToString("MM-dd HH:mm"); } catch { }
                    return "本次启动未产生新日志（DDBOT 进程未创建或秒退于写日志前；上次日志停在 " +
                        (lastLog == DateTime.MinValue ? "(读不到)" : lastLog.ToString("HH:mm:ss")) + "）——可重试一次；反复出现检查端口 15630 占用/杀毒拦截" + hint;
                }
                for (int i = all.Length - 1; i >= 0 && i >= all.Length - 8; i--)
                    if (all[i].IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0 || all[i].IndexOf("fatal", StringComparison.OrdinalIgnoreCase) >= 0)
                        return "进程 3 秒内退出，日志: " + all[i].Trim();
                return "进程 3 秒内退出，日志尾部: " + (all.Length > 0 ? all[all.Length - 1].Trim() : "(空)");
            }
            catch { return "进程 3 秒内退出，原因未知"; }
        }

        // 拉起（后台执行：有 3 秒验证 sleep；防重拉起 bug 49）
        private void PullDDBot()
        {
            try
            {
                string exe = G.DDBotExe;
                string dir = G.CfgGet("DDBotDir");
                if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) { G.Log("DDBOT 拉起失败：exe 无效"); return; }
                string pn = Path.GetFileNameWithoutExtension(exe);
                var r0 = Process.GetProcessesByName(pn);
                if (r0.Length > 0) { G.Log("DDBOT 已在运行 (PID " + r0[0].Id + ")，跳过本次拉起"); return; }
                G.Log("DDBOT 拉起中...");
                DateTime startAt = DateTime.Now;
                Util.StartProcess(exe, dir, Util.GetDDBotWindowTitle());
                Thread.Sleep(3000);
                var r = Process.GetProcessesByName(pn);
                if (r.Length > 0) G.Log("DDBOT 已拉起 (PID " + r[0].Id + ")");
                else G.Log("DDBOT 启动失败: " + DescribeDDBotExit(dir, startAt));
            }
            catch (Exception ex) { G.Log("DDBOT 拉起异常: " + ex.Message); }
        }

        // 重启防重入标志（1=进行中；按钮点击走 UI 线程，启动+验证在后台跑——
        // 🔴 验证含 3~30s 的 sleep/轮询，放 UI 线程整窗"未响应"（用户实测抓到））
        private static int DDBotRestartBusy = 0, NapCatRestartBusy = 0, DDScrRestartBusy = 0;

        public void RestartDDBotSafe()
        {
            if (Interlocked.CompareExchange(ref DDBotRestartBusy, 1, 0) == 1) { G.Log("DDBOT 重启进行中，忽略本次点击"); return; }
            try
            {
                // 手动重启 = 显式恢复保活接管（解除"等待手动启动"挂起）
                G.DDBotHold = false;
                G.Log("DDBOT 重启中...");
                Util.KillProcessesByName(G.DDBotExeName);
                // exe 名可能刚变过（装完新版），按目录全部 DDBOT* 再清一次
                string dir = G.CfgGet("DDBotDir");
                if (!string.IsNullOrEmpty(dir)) Util.KillDDBotNames(dir);
                Task.Run(delegate
                {
                    try
                    {
                        Thread.Sleep(2000);
                        StartDDBot();
                        RefreshTrayArea();
                    }
                    catch (Exception ex) { G.Log("DDBOT 重启异常: " + ex.Message); }
                    finally { Interlocked.Exchange(ref DDBotRestartBusy, 0); }
                });
            }
            catch { Interlocked.Exchange(ref DDBotRestartBusy, 0); throw; }
        }

        public void RestartNapCatSafe()
        {
            string dir = G.CfgGet("NapCatDir");
            if (string.IsNullOrEmpty(dir)) { G.Log("NapCat 目录未配置，请先在设置中指定"); return; }
            if (Interlocked.CompareExchange(ref NapCatRestartBusy, 1, 0) == 1) { G.Log("NapCat 重启进行中，忽略本次点击"); return; }
            try
            {
                // 人工重启期间静默（进程消失与二维码刷新是预期行为）
                G.NapCatMuteUntil = DateTime.Now.AddSeconds(240);
                G.Log("NapCat 重启中...");
                Net.StopOfflineWS();
                foreach (Process c in Util.GetNapCatLauncherCmds())
                {
                    try { Util.StopConsoleWindow(c); } catch { }
                    try { c.Kill(); } catch { }
                }
                Task.Run(delegate
                {
                    try
                    {
                        Thread.Sleep(3000);
                        // 清孤儿 boot 进程：cmd 窗口被用户手关后 NapCatWinBootMain 可能残留，
                        // 新实例会连已死管道报 connect ENOENT（用户实测）——QQ 不杀（用户可能聊天用）
                        foreach (Process p in Process.GetProcessesByName("NapCatWinBootMain"))
                        {
                            try { G.Log("  清理残留 NapCat 进程 PID " + p.Id); p.Kill(); } catch { }
                        }
                        Thread.Sleep(1000);
                        StartNapCatChecked(dir, "NapCat 重启");
                        RefreshTrayArea();
                    }
                    catch (Exception ex) { G.Log("NapCat 重启异常: " + ex.Message); }
                    finally { Interlocked.Exchange(ref NapCatRestartBusy, 0); }
                });
            }
            catch { Interlocked.Exchange(ref NapCatRestartBusy, 0); throw; }
        }

        // NapCat 启动统一入口（手动重启/自动恢复共用）：
        // QQ 前置检测（launcher 靠注册表找 QQ，缺了必失败——提前给真实原因，不发必败的启动脚本）
        // → 生成/刷新 quickLogin.bat（固化管理器配置的 QQ 号）→ 启动 → 轮询验证 QQ/NapCat 进程真出现
        private static bool StartNapCatChecked(string dir, string prefix)
        {
            string napQQ = Regex.Replace(G.CfgGet("NapCatQQ"), "[^0-9]", "");
            string launcher = Path.Combine(dir, "launcher-win10-user.bat");
            if (!File.Exists(launcher))
            {
                string l = Util.ResolveNapCatBat(dir, false);
                if (l != null && Path.GetFileName(l).StartsWith("launcher", StringComparison.OrdinalIgnoreCase)) launcher = l;
                else launcher = null;
            }
            // 🔴 QQ 前置只对 launcher 系脚本生效（计划④）：launcher 靠注册表定位 QQ.exe，缺了必失败；
            // napcat.bat（新版 Shell 官方入口/一键包）自带 QQ 定位逻辑——系统未装 QQ 不构成必败前置
            if (launcher != null && string.IsNullOrEmpty(Util.FindQQExePath()))
            {
                G.Log(prefix + "失败：QQ 未安装或注册表缺少 QQ 安装信息（launcher 启动脚本靠注册表定位 QQ.exe），请先安装 QQ 再重启 NapCat");
                return false;
            }
            string bat;
            string args = "";
            if (launcher != null)
            {
                bat = Util.EnsureQuickLoginBat(dir, launcher, napQQ) ?? launcher;
                if (bat == launcher && napQQ.Length > 0) args = napQQ;   // 直接调 launcher 才传参；quickLogin.bat 已固化
            }
            else
            {
                bat = Util.ResolveNapCatBat(dir, false);
                if (bat == null) { G.Log(prefix + "失败：目录下找不到启动脚本"); return false; }
                // napcat.bat 支持 positional QQ 参数（不识别时忽略，无害）
                if (napQQ.Length > 0) args = napQQ;
            }
            // 记录启动前已存在的 QQ 进程，验证"新出现的进程"（QQ 可能本来就开着）
            // 判定主依据=NapCatWinBootMain 出现：boot 进程每次启动必新建（重启前已确保杀干净），
            // 而 QQ 可能被已有实例复用（QQNT 单实例转发后新进程退出）——按"新 QQ PID"判会误报
            HashSet<int> pre = new HashSet<int>();
            try { foreach (Process p in Process.GetProcessesByName("QQ")) pre.Add(p.Id); } catch { }
            Util.StartBat(bat, args, dir, Util.GetNapCatWindowTitle());
            // 🔴 QQ+NapCat 冷启动实测可达 ~50s（机械盘/杀毒扫描），10s 窗口必误报——30s + 提示可能慢启
            for (int i = 0; i < 30; i++)
            {
                Thread.Sleep(1000);
                try
                {
                    if (Process.GetProcessesByName("NapCatWinBootMain").Length > 0)
                    { G.Log(prefix + "完成，NapCat 已启动" + (Process.GetProcessesByName("QQ").Length > 0 ? "（QQ 运行中）" : "")); return true; }
                    foreach (Process p in Process.GetProcessesByName("QQ")) if (!pre.Contains(p.Id)) { G.Log(prefix + "完成，QQ 已启动 (PID " + p.Id + ")"); return true; }
                }
                catch { }
                if (i == 14) G.Log("  仍未检测到 NapCat 进程（QQ 冷启动可能需要 30 秒以上，继续等待验证...）");
            }
            G.Log(prefix + "后 30 秒内未检测到 NapCat 进程——启动脚本可能执行失败（常见：QQ 路径无效/被安全软件拦截），请查看 NapCat 目录中弹出的命令行窗口报错；若稍后状态行 NapCat 变 [OK] 则是冷启动偏慢，可忽略本条");
            return false;
        }

        // quickLogin.bat 生成已统一到 Util.EnsureQuickLoginBat（快捷方式/重启/自动恢复共用，单一来源）

        // DD_Screen 保活后台任务（清残留 cmd 窗口 -> bat 优先 -> env 传 URLS/Chrome -> 验证）
        private static void DdsKeepJob(string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
                G.Log("DD_Screen 保活：清理残留窗口...");
                string dirName = Path.GetFileName(dir);
                try
                {
                    foreach (ManagementObject o in new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='cmd.exe'").Get())
                    {
                        string cl = o["CommandLine"] as string;
                        if (cl != null && (cl.IndexOf("DD_Screen", StringComparison.OrdinalIgnoreCase) >= 0 || cl.IndexOf(dirName, StringComparison.OrdinalIgnoreCase) >= 0))
                        {
                            try { Process.GetProcessById(Convert.ToInt32(o["ProcessId"])).Kill(); } catch { }
                        }
                    }
                }
                catch { }
                Thread.Sleep(1000);
                string bat = null;
                foreach (string cand in new string[] { "DD_Screen.bat", "start.bat", "run.bat", "启动.bat" })
                {
                    string q = Path.Combine(dir, cand);
                    if (File.Exists(q)) { bat = q; break; }
                }
                try
                {
                    Util.StartDdsProcess(dir, bat);
                    Thread.Sleep(3000);
                    var r = Process.GetProcessesByName("DD_Screen");
                    if (r.Length > 0) G.Log("DD_Screen 已拉起 (PID " + r[0].Id + ")");
                    else G.Log("DD_Screen 拉起失败");
                }
                catch (Exception ex) { G.Log("DD_Screen 保活异常: " + ex.Message); }
            }
            catch { }
        }

        public void RestartDDScreenSafe()
        {
            string dir = G.CfgGet("DDScrDir");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) { G.Log("DD_Screen 目录未配置，跳过"); return; }
            if (Interlocked.CompareExchange(ref DDScrRestartBusy, 1, 0) == 1) { G.Log("DD_Screen 重启进行中，忽略本次点击"); return; }
            // WMI 查询 + 清理 + 验证全在后台（UI 线程禁长活，同 DDBOT/NapCat 重启）
            Task.Run(delegate
            {
                try
                {
                    G.Log("重启 DD_Screen：清理残留窗口...");
                    string dirName = Path.GetFileName(dir);
                    try
                    {
                        foreach (ManagementObject o in new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='cmd.exe'").Get())
                        {
                            string cl = o["CommandLine"] as string;
                            if (cl != null && (cl.IndexOf("DD_Screen", StringComparison.OrdinalIgnoreCase) >= 0 || cl.IndexOf(dirName, StringComparison.OrdinalIgnoreCase) >= 0))
                            {
                                try { Process.GetProcessById(Convert.ToInt32(o["ProcessId"])).Kill(); } catch { }
                            }
                        }
                    }
                    catch { }
                    Thread.Sleep(1000);
                    string bat = null;
                    foreach (string cand in new string[] { "DD_Screen.bat", "start.bat", "run.bat", "启动.bat" })
                    {
                        string q = Path.Combine(dir, cand);
                        if (File.Exists(q)) { bat = q; break; }
                    }
                    Util.StartDdsProcess(dir, bat);
                    Thread.Sleep(3000);
                    var r = Process.GetProcessesByName("DD_Screen");
                    if (r.Length > 0) G.Log("DD_Screen 已拉起 (PID " + r[0].Id + ")");
                    else G.Log("DD_Screen 拉起失败");
                    RefreshTrayArea();
                }
                catch (Exception ex) { G.Log("DD_Screen 拉起异常: " + ex.Message); }
                finally { Interlocked.Exchange(ref DDScrRestartBusy, 0); }
            });
        }

        public void RestartAllSafe()
        {
            G.Log("=== 一键重启开始 ===");
            RestartDDBotSafe();
            RestartDDScreenSafe();
            RestartNapCatSafe();
            RefreshTrayArea();
            G.Log("=== 一键重启完成 ===");
        }

        // ================= NapCat 自动恢复（退避 10/30/60/120s，上限可配） =================
        private void NapCatAutoRecover()
        {
            string dir = G.CfgGet("NapCatDir");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            if (G.CfgGet("NapCatAutoRestart") != "1") return;
            DateTime now = DateTime.Now;
            if (G.NapCatRecoverAt != null && now < G.NapCatRecoverAt.Value) return;
            int maxR = 5; int.TryParse(G.CfgGet("NapCatMaxRecover"), out maxR); if (maxR <= 0) maxR = 5;
            if (G.NapCatRecoverFail >= maxR)
            {
                G.Log("NapCat 自动恢复已连续失败 " + G.NapCatRecoverFail + " 次，暂停自动重试，请手动检查");
                return;
            }
            int[] delays = { 10, 30, 60, 120 };
            int delay = delays[Math.Min(G.NapCatRecoverFail, 3)];
            G.NapCatRecoverAt = now.AddSeconds(delay);
            int attempt = G.NapCatRecoverFail + 1;
            G.Log(string.Format("NapCat 自动恢复启动 (第 {0} 次，等待 {1}s 后执行)...", attempt, delay));
            Net.StopOfflineWS();
            string d = dir;
            Task.Run(delegate
            {
                try
                {
                    Thread.Sleep(10000);
                    G.Log("  自动恢复：关闭残留窗口...");
                    foreach (Process c in Util.GetNapCatLauncherCmds()) { try { c.Kill(); } catch { } }
                    foreach (Process p in Process.GetProcessesByName("NapCatWinBootMain")) { try { p.Kill(); } catch { } }   // 清孤儿 boot 进程（连已死管道会 ENOENT）
                    Thread.Sleep(2000);
                    // 统一入口：QQ 前置检测 + quickLogin.bat（固化 QQ 号）+ 启动验证
                    if (!StartNapCatChecked(d, "NapCat 自动恢复")) G.NapCatRecoverFail++;
                }
                catch (Exception ex) { G.Log("  自动恢复异常: " + ex.Message); G.NapCatRecoverFail++; }
            });
        }

        // ================= NapCat 扫码恢复（QR 触发：180s 冷却防扫码期反复重启） =================
        private void NapCatQrRecover()
        {
            string dir = G.CfgGet("NapCatDir");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            if (G.CfgGet("NapCatAutoRestart") != "1") return;
            DateTime now = DateTime.Now;
            // 二维码在重启过程中会连续变化多次，这里留足冷却，避免反复重启
            if (G.NapCatQrRecoverAt != null && now < G.NapCatQrRecoverAt.Value) return;
            G.NapCatQrRecoverAt = now.AddSeconds(180);
            G.Log("检测到需扫码，自动重启 NapCat 以弹出登录窗口...");
            Net.StopOfflineWS();   // 重启前先放开 WS，否则 NapCat 起来后连不上 DDBOT
            G.NapCatMuteUntil = now.AddSeconds(180);   // 静默期覆盖整个重启过程
            Task.Run(delegate
            {
                try
                {
                    foreach (Process c in Util.GetNapCatLauncherCmds())
                    {
                        G.Log("  关闭旧启动窗口 PID " + c.Id + "...");
                        try { c.Kill(); } catch { }
                    }
                    Thread.Sleep(4000);
                    // 扫码恢复不带 QQ 号（quickLogin.bat 固化了自动登录 QQ 号，会跳过扫码）——直调官方 launcher 弹二维码
                    string bat = Util.ResolveNapCatBat(dir, false);
                    if (bat == null) { G.Log("  自动重启失败：目录下找不到启动脚本"); return; }
                    G.Log("  重新启动 " + Path.GetFileName(bat) + "，请在弹出的 QQ 窗口扫码");
                    Util.StartBat(bat, "", dir, Util.GetNapCatWindowTitle());
                }
                catch (Exception ex) { G.Log("  自动重启异常: " + ex.Message); }
            });
        }

        // ================= 通知发送 =================
        private void NapCatCrashNotify()
        {
            DateTime now = DateTime.Now;
            if (G.LastNapCatNotify != null && (now - G.LastNapCatNotify.Value).TotalMinutes < 15)
            {
                G.Log("NapCat崩溃通知冷却中(15分钟)，跳过");
                return;
            }
            G.LastNapCatNotify = now;
            string ts = now.ToString("yyyy-MM-dd HH:mm:ss");
            Net.SendNotifyAsync("【掉线·NapCat崩溃】DDBOT 掉线通知",
                "来源：DDBOT 管理器监控\n时间：" + ts + "\n现象：NapCat 进程已消失（QQ 端掉线或 NapCat 崩溃）\n建议：请检查 NapCat 是否需要重新登录；可在管理器中点『重启 NapCat』");
        }

        private void QrScanNotify()
        {
            DateTime now = DateTime.Now;
            int cool = 30; int.TryParse(G.CfgGet("QrNotifyCoolMin"), out cool); if (cool <= 0) cool = 30;
            if (G.LastQrNotifyAt != null && (now - G.LastQrNotifyAt.Value).TotalMinutes < cool)
            {
                G.Log("扫码通知冷却中(" + cool + "分钟)，跳过");
                return;
            }
            G.LastQrNotifyAt = now;
            string ts = now.ToString("yyyy-MM-dd HH:mm:ss");
            Net.SendNotifyAsync("【掉线·需扫码】DDBOT 掉线通知",
                "来源：DDBOT 管理器监控\n时间：" + ts + "\n现象：NapCat 弹出了新的登录二维码（QQ 需要重新扫码）\n建议：请用手机 QQ 扫描完成登录；成功后可在管理器里点『重启 NapCat』以外的按钮无需操作");
        }

        // ================= 测试邮件 / SMTP 诊断（后台线程） =================
        private void TestMailAsync()
        {
            Task.Run(delegate
            {
                G.Log("[测试] 发送中...");
                var sw = Stopwatch.StartNew();
                try
                {
                    string url = "http://127.0.0.1:" + G.CfgGet("RelayPort") + "/send?title=" + Uri.EscapeDataString("【测试】DDBOT 通知测试")
                        + "&text=" + Uri.EscapeDataString("这是一封测试邮件，收到即表示中继与 SMTP 配置正常。");
                    int code;
                    string resp = Net.HttpGet(url, null, 40000, out code);
                    sw.Stop();
                    G.Log("[测试] 结果: " + (resp ?? "无响应") + " (耗时 " + Math.Round(sw.Elapsed.TotalSeconds, 1) + "s)");
                }
                catch (Exception ex)
                {
                    sw.Stop();
                    G.Log("[测试] 失败 (耗时 " + Math.Round(sw.Elapsed.TotalSeconds, 1) + "s): " + ex.Message);
                }
            });
        }

        private void SmtpDiagnoseAsync()
        {
            Task.Run(delegate
            {
                G.Log("[诊断] 开始逐端口测试 SMTP...");
                List<int> ports = new List<int>();
                foreach (string p in G.CfgGet("SmtpPorts").Split(','))
                {
                    int pi; if (int.TryParse(p.Trim(), out pi)) ports.Add(pi);
                }
                if (ports.Count == 0) ports.AddRange(new int[] { 465, 587, 25 });
                string to = G.CfgGet("NotifyTo");
                if (string.IsNullOrEmpty(to)) { G.Log("[诊断] 未配置收件人，无法发送诊断邮件"); return; }
                foreach (int port in ports)
                {
                    try
                    {
                        if (port == 465) Net.SendSmtp465(to, "【诊断】SMTP 诊断测试邮件", "SMTP 诊断：端口 " + port + "（隐式 SSL）发送成功。\n时间：" + DateTime.Now);
                        else Net.SendSmtpStartTls(to, "【诊断】SMTP 诊断测试邮件", "SMTP 诊断：端口 " + port + " 发送成功。\n时间：" + DateTime.Now, port);
                        G.Log("[诊断] 端口 " + port + " : 成功");
                    }
                    catch (Exception ex)
                    {
                        Exception e = ex; while (e.InnerException != null) e = e.InnerException;
                        G.Log("[诊断] 端口 " + port + " : 失败（" + e.Message + "）");
                    }
                }
                G.Log("[诊断] 诊断结束（可用端口首位将作为中继首选）");
            });
        }

        // ================= 测试注入掉线事件（test_mode=1 → WS 注入 → 轮询日志） =================
        private void TestInjectOffline()
        {
            string confPath = Util.GetNotifyConfPath();
            if (confPath == null || !File.Exists(confPath))
            {
                MessageBox.Show("找不到 notify.conf（" + (confPath ?? "null") + "）。\n请先在设置里保存一次配置。", "无法测试");
                return;
            }
            try
            {
                string conf = File.ReadAllText(confPath, Encoding.UTF8);
                if (conf.Contains("test_mode=")) conf = Regex.Replace(conf, @"(?m)^test_mode=.*$", "test_mode=1");
                else conf = conf.TrimEnd() + "\r\ntest_mode=1\r\n";
                File.WriteAllText(confPath, conf, new UTF8Encoding(false));
                G.Log("测试注入：已写入 test_mode=1（本次执行跳过冷却）");
                string logPath = Path.Combine(G.CfgGet("DDBotDir"), "offline_notify.log");
                long before = 0;
                try { if (File.Exists(logPath)) before = File.GetLastWriteTimeUtc(logPath).Ticks; } catch { }
                string saveInject = G.CfgGet("InjectOffline");
                G.CfgSet("InjectOffline", "1");   // 测试按钮必须真正注入（默认配置可能是 0）
                bool ok = Net.SendOfflineEventViaWS();
                G.CfgSet("InjectOffline", saveInject);
                if (!ok)
                {
                    MessageBox.Show("注入失败，请查看日志（DDBOT 是否在跑、WS 地址是否正确）。", "注入测试：未确认执行");
                    Util.WriteNotifyConf();
                    Net.StopOfflineWS();
                    return;
                }
                Task.Run(delegate
                {
                    try
                    {
                        string newline = ""; bool executed = false;
                        DateTime deadline = DateTime.Now.AddSeconds(15);
                        while (DateTime.Now < deadline)
                        {
                            Thread.Sleep(500);
                            if (File.Exists(logPath) && File.GetLastWriteTimeUtc(logPath).Ticks > before)
                            {
                                string[] all = File.ReadAllLines(logPath, Encoding.UTF8);
                                newline = all.Length > 0 ? all[all.Length - 1] : "";
                                executed = true; break;
                            }
                        }
                        if (executed)
                            MessageBox.Show("模板已执行，offline_notify.log 新增：\n\n" + newline + "\n\n（测试行带【测试】前缀；测试不消耗真实冷却）\n\n注意：注入完成后 NapCat 会重连 DDBOT 并触发上线事件——online 模板会把掉线冷却重置为 1s（上线即解锁是模板设计行为）。若真实掉线的冷却还在生效中，本次测试会把它清零。", "注入测试成功");
                        else
                            MessageBox.Show("事件已发出但 15 秒内未见 offline_notify.log 更新。\n\n请检查：DDBOT 是否在跑、WS 地址 " + G.CfgGet("DDBotWsAddr") + " 是否正确、template 目录的 notify.bot.offline.tmpl 是否为 v6.1。", "注入测试：未确认执行");
                    }
                    finally
                    {
                        Util.WriteNotifyConf();
                        Net.StopOfflineWS();
                        G.Log("测试注入：已恢复 notify.conf 并断开注入 WS");
                    }
                });
            }
            catch (Exception ex) { MessageBox.Show("注入测试失败: " + ex.Message, "错误"); }
        }

        // ================= 中继开关 / 托盘 =================
        private bool TestRelayAlive()
        {
            return Net.RelayRunning && Net.RelayListener != null && Net.RelayListener.IsListening;
        }

        private void ToggleRelay()
        {
            if (TestRelayAlive())
            {
                Net.RelayStop();
                G.Log("邮件中继已手动关闭（模板将自动降级到备用通道）");
            }
            else
            {
                if (Net.RelayStart(false)) G.Log("邮件中继已手动开启");
                else G.Log("邮件中继开启失败，详见日志");
            }
            UpdateRelayBtn();
            UpdateComponentStatus();
        }

        private void UpdateRelayBtn()
        {
            if (relayBtn == null) return;
            bool alive = TestRelayAlive();
            relayBtn.Text = alive ? "关闭中继" : "开启中继";
            relayBtn.ForeColor = alive ? Color.Firebrick : Color.Green;
        }

        private void SetTrayText(string t)
        {
            if (tray == null) return;
            try
            {
                if (t.Length > 60) t = t.Substring(0, 60);
                tray.Text = t;
            }
            catch { }
        }

        private void RefreshTrayArea()
        {
            try
            {
                IntPtr shell = FindWindow("Shell_TrayWnd", null);
                if (shell == IntPtr.Zero) return;
                IntPtr trayNotify = FindWindowEx(shell, IntPtr.Zero, "TrayNotifyWnd", null);
                if (trayNotify == IntPtr.Zero) return;
                SendMessage(trayNotify, 0x000F, IntPtr.Zero, IntPtr.Zero);   // WM_PAINT
            }
            catch { }
        }

        protected override void SetVisibleCore(bool value)
        {
            base.SetVisibleCore(value);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                // 用户定版：点 X 询问退出/最小化（ini CloseAction 记住选择后不再问）
                string remembered = G.CfgGet("CloseAction");
                if (remembered == "exit") { e.Cancel = true; SafeExit(); return; }
                if (remembered != "min")
                {
                    string choice = AskExitOrTray();
                    if (choice == null) { e.Cancel = true; return; }   // 取消（X 掉确认框）= 不关
                    if (G.CfgGet("CloseAction") != remembered) Util.SaveCfg();   // 勾选了记住
                    if (choice == "exit") { e.Cancel = true; SafeExit(); return; }
                }
                Hide(); e.Cancel = true; return;   // 最小化到托盘（🔴 必须取消关闭——Hide 只藏窗体，
                                                   // 不 Cancel 则 FormClosing 结束后窗体仍被关闭=程序退出）
            }
            base.OnFormClosing(e);
        }

        // 退出/最小化确认窗（含「记住当前的选择」）——返回 "exit"/"min"/null(取消)
        private string AskExitOrTray()
        {
            string choice = null;
            using (Form f = new Form())
            {
                f.Text = "退出 DDBOT 管理器";
                f.ClientSize = new Size(380, 158);
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.StartPosition = FormStartPosition.CenterParent;
                f.MinimizeBox = false; f.MaximizeBox = false;
                f.Font = new Font("Microsoft Sans Serif", 9.5f);
                Label l = new Label();
                l.Text = "是否退出 DDBOT 管理器？\r\n退出会停止邮件中继与保活；最小化到托盘则后台继续运行。";
                l.Location = new Point(16, 14); l.Size = new Size(352, 44);
                f.Controls.Add(l);
                CheckBox mem = new CheckBox();
                mem.Text = "记住当前的选择";
                mem.Location = new Point(16, 66); mem.Size = new Size(200, 22);
                f.Controls.Add(mem);
                Button yes = new Button();
                yes.Text = "是"; yes.Size = new Size(110, 32); yes.Location = new Point(40, 104);
                Button min = new Button();
                min.Text = "最小化到托盘"; min.Size = new Size(140, 32); min.Location = new Point(190, 104);
                yes.Click += delegate { if (mem.Checked) { G.CfgSet("CloseAction", "exit"); } choice = "exit"; f.Close(); };
                min.Click += delegate { if (mem.Checked) { G.CfgSet("CloseAction", "min"); } choice = "min"; f.Close(); };
                FormClosed += (s, ev) => { if (choice == null) choice = null; };
                f.Controls.Add(yes); f.Controls.Add(min);
                f.ShowDialog(this);
            }
            return choice;
        }

        // ================= 状态行 =================
        private void UpdateComponentStatus()
        {
            MonitorSnap s;
            lock (snapLock) { s = snap; }
            StringBuilder t = new StringBuilder();
            t.AppendLine(s.DdText);
            t.AppendLine(s.NapText);
            t.AppendLine(s.DdsText);
            bool alive = TestRelayAlive();
            t.AppendLine("[中继] " + (alive ? ("OK " + G.CfgGet("RelayPort") + " 已发" + G.Sent + "封") : "X 已关闭"));
            TimeSpan ts = DateTime.Now - G.LastRestartTime;
            t.AppendLine(string.Format("拉起: {0}次  距上次: {1}天{2}时{3}分", G.StartCount, ts.Days, ts.Hours, ts.Minutes));
            t.AppendLine("更新: " + DateTime.Now.ToString("HH:mm:ss"));
            statusLabel.Text = t.ToString();
        }

        private void UpdateServerStatsNow()
        {
            // 监控线程 5s 一拍，这里只触发一次立即刷新（异步）
            Task.Run(delegate
            {
                try
                {
                    MonitorSnap s = new MonitorSnap();
                    StringBuilder sb = new StringBuilder();
                    foreach (ManagementObject o in new ManagementObjectSearcher("SELECT LoadPercentage FROM Win32_Processor").Get())
                    {
                        object lp = o["LoadPercentage"];
                        if (lp != null) { sb.AppendLine("CPU: " + lp + "%"); break; }
                    }
                    lock (snapLock)
                    {
                        s.ServerText = sb + snap.ServerText.Substring(snap.ServerText.IndexOf("内存", StringComparison.Ordinal) >= 0 ? snap.ServerText.IndexOf("内存", StringComparison.Ordinal) : 0);
                        MonitorSnap merged = new MonitorSnap
                        {
                            DdText = snap.DdText, DdRunning = snap.DdRunning, DdPid = snap.DdPid,
                            NapText = snap.NapText, NapRunning = snap.NapRunning,
                            DdsText = snap.DdsText, DdsRunning = snap.DdsRunning,
                            ServerText = sb.ToString() + (snap.ServerText.Contains("内存") ? snap.ServerText.Substring(snap.ServerText.IndexOf("内存")) : snap.ServerText)
                        };
                        snap = merged;
                    }
                }
                catch { }
            });
        }

        private void ResolveAllPathsSilent()
        {
            try { Util.ResolveAllPaths(); }
            catch (Exception ex) { G.Log("路径检测异常: " + ex.Message); }
            // 配置不完整提示
            bool incomplete = string.IsNullOrEmpty(G.CfgGet("DDBotDir")) || string.IsNullOrEmpty(G.CfgGet("MailFrom")) ||
                string.IsNullOrEmpty(G.CfgGet("SmtpUser")) || string.IsNullOrEmpty(G.CfgGet("SmtpPass")) || string.IsNullOrEmpty(G.CfgGet("NotifyTo"));
            if (incomplete)
            {
                G.Log("检测到配置不完整（路径或邮件凭据缺失），请在『设置...』中完成配置");
                if (MessageBox.Show("首次使用需要完成配置：\n\n· DDBOT / NapCat 路径（可自动检测或手动指定）\n· 邮箱 SMTP 凭据与收件人\n\n现在打开设置面板吗？",
                    "需要初始配置", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                    ConfigForm.ShowConfig();
            }
        }
    }
}
