// Onboarding.cs — 新手教程（交互式遮罩引导，2026-10-12 用户定版流程）
// 流程：首次启动问是否新手 → 没有组件走 版本更新页（登录获取→检查更新→选版本装 DDBOT→装 NapCat→扫码）；
//       已有组件走 组件路径页（重新检测路径→检测失败重提示/成功关旧程序）→ 机器人订阅页（连接到 DDBOT→自动重启）
//       → B 站扫码 → 认主（/whosyourdaddy 已复制）→ 完成。
// 遮罩实现：分层窗口（UpdateLayeredWindow P/Invoke）真 per-pixel alpha——半透明黑 + 目标/气泡
// 区域 alpha=0 鼠标穿透洞；点击拦截 IMessageFilter 双保险。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace DDBOTManager
{
    public static class Onboarding
    {
        internal enum Step { Idle, AskHave, N_Login, N_Check, N_InstallDD, N_InstallNap, N_Qr, Connect, V_Detect, Owner, Done }
        private static Step step = Step.Idle;
        private static Timer poll = null;
        private static bool ddJobSeen = false, napJobSeen = false;   // 安装任务出现过（开始→消失=完成）
        private static bool ddWaitShown = false, napWaitShown = false;
        // 🔴 安装前后的版本快照（教程推进依据）：InstallJobs 是瞬时状态——缓存命中时
        // 整个安装可能在两次 800ms 轮询之间完成，"任务出现→消失"观测不到 → 教程卡住
        // （用户实测"点了安装一直没到下一步"，日志证实安装其实早已完成）。
        // 改用"ini 版本/变体发生变化"作为完成标志，与任务观测双通道并用。
        private static string snapDDVer = "", snapDDVar = "", snapNapVer = "";
        private static bool napQrSeen = false;                       // NapCat 码出现过
        private static bool napMissingWarned = false;                 // R03：缺安装只提示一次（进入本步时重置）
        private static DateTime? napRunSince = null;                 // NapCat 进程首次在线时刻（快速登录无码路径判定用）
        private static long napQrBaseMtime = 0;                      // 进入 N_Qr 时的码 mtime 基线（区分历史旧码/本次新码）
        private static bool napQrNewSeen = false;                    // 本次启动新码出现过
        private static DateTime? napQrNewSince = null;               // 新码稳定计时（扫码登录后码不再刷新→75s 判成功）
        // 🔴 可注入探针/宽限（回归用）：默认枚举进程；测试置 () => true 与 GraceSec=0
        // 🔴 默认实现必须接线（2026-10-17 事故：字段为 null → N_Qr 每轮 NRE 被 catch 吞 →
        // 登录成功也永不推进，用户实测卡 2 小时）
        internal static Func<bool> NapRunningProbe = NapRunningProbeDefault;
        internal static int NapQuickLoginGraceSec = 10;
        private static bool NapRunningProbeDefault() { try { return System.Diagnostics.Process.GetProcessesByName("NapCatWinBootMain").Length > 0; } catch { return false; } }
        private static string lastCheckedToken = "";                 // 已校验过的 Token（避免重复验证）
        private static bool tokenChecking = false, tokenValidated = false;
        private static DateTime? chkWaitSince = null;   // 检查更新等待起始（停滞 75s 提示重试）
        private static BlockFilter filter = null;                    // 教程点击拦截（见下）
        private static DateTime lastBlockedLog = DateTime.MinValue;

        // 拦截提示（5 秒去重——不刷屏）
        private static Control lastBlockedCtl = null;
        private static void NoteBlocked(Control blocked)
        {
            if ((DateTime.Now - lastBlockedLog).TotalSeconds > 5 || blocked != lastBlockedCtl)
            {
                lastBlockedLog = DateTime.Now; lastBlockedCtl = blocked;
                string bname = blocked == null ? "该区域" : (blocked.Text == "" ? blocked.GetType().Name : blocked.Text);
                G.Log("教程：『" + bname + "』不可点击（当前步骤 " + step + "）——请点击气泡指引的按钮继续");
                // 日志用户看不到：补一个轻量浮层
                try { MainForm mf = G.UiForm as MainForm; if (mf != null && !mf.IsDisposed) mf.ShowToast("教程进行中：请点气泡指引的按钮（『" + bname + "』暂不可用）"); } catch { }
            }
        }
        private static bool ddQrSeen = false;                        // B 站码出现过
        private static bool ownerTipShown = false;
        private static bool ownerBiliOk = false;                     // B 站登录证据成立（三路判定）
        private static bool ownerDialogShown = false;                // 认主对话框已弹（防 Timer 重入）
        private static bool ownerDismissed = false;                  // 用户关掉了认主框（不再自动弹）
        private static bool ownerRestartDone = false;                // 已因 qrlogin 写入自动重启过 DDBOT（一次）
        // R35：B 站扫码后的子阶段。0=等凭据 1=扫码后重启 DDBOT 2=等用户点连接 3=认主
        private static int ownerPhase = 0;
        private static DateTime ownerCredAt = DateTime.MinValue;      // 检测到 B 站凭据的时刻
        private static bool ownerPostRestartReq = false;              // 扫码后补重启只发一次
        private static int ownerPostRestartReqId = 0;                 // R38：该重启请求在 Main 的 ID（结果归属）
        private static DateTime? ownerPostRestartAt = null;           // 发出补重启的时刻（有界等待）
        private static bool ownerConnectOk = false;                   // 用户真实点【连接到 DDBOT】且双写成功
        private static bool ownerConnectNavDone = false;              // 该子阶段是否已导航过（只导航一次）
        private static DateTime? ownerCheckAt = null;                // Owner 证据检查节流（2s）
        private static bool napQrGuideShown = false;                 // N_Qr 说明框只弹一次（重走教程再弹）

        public static bool Active { get { return step != Step.Idle && step != Step.Done; } }

        // 用户主动放弃教程（左侧「退出教程」按钮）：清遮罩/拦截/轮询，标记已完成不再自动弹
        public static void ExitTutorial()
        {
            TutorialGen++;   // R10 原生验收：显式退出作废在途检测（已开始的停止不可回滚，但不派发后续）
            CloseGuideWindow();   // 2026-10-25 Codex R11：退出必须收尾非模态气泡（否则孤儿气泡滞留）
            bool wasActive = Active;
            step = Step.Done;
            SaveStepFlag(Step.Done);   // R07：用户明确退出 → flag=0
            SyncExitButton(false);
            ddJobSeen = napJobSeen = false;
            ddWaitShown = napWaitShown = false;
            napQrSeen = false; napRunSince = null; napQrBaseMtime = 0; napQrNewSeen = false; napQrNewSince = null;
            ddQrSeen = false; ownerTipShown = false; napQrGuideShown = false;
            ownerBiliOk = ownerDialogShown = ownerDismissed = false; ownerRestartDone = false; ownerCheckAt = null;
            ownerPhase = 0; ownerCredAt = DateTime.MinValue; ownerPostRestartReq = false; ownerPostRestartReqId = 0; ownerPostRestartAt = null; ownerConnectOk = false; ownerConnectNavDone = false;
            lastCheckedToken = ""; tokenChecking = false; tokenValidated = false;
            chkWaitSince = null;
            if (poll != null) { poll.Stop(); poll.Dispose(); poll = null; }
            RemoveFilter();
            try
            {
                ConfigForm f = ConfigForm.Instance;
                if (f != null && !f.IsDisposed) f.HideOverlay();
            }
            catch { }
            G.CfgSet("Onboarded", "1");
            Util.SaveCfg();
            if (wasActive) G.Log("教程：已手动退出教程，可随时点主页『新手教程』重新开始");
        }

        // 主窗「新手教程」按钮：清状态+清标记，完整重走一遍（教程进行中也重头开始）
        public static void Restart()
        {
            step = Step.Idle;
            ddJobSeen = napJobSeen = false;
            ddWaitShown = napWaitShown = false;
            snapDDVer = snapDDVar = snapNapVer = "";
            napQrSeen = false; napRunSince = null; napQrBaseMtime = 0; napQrNewSeen = false; napQrNewSince = null;
            ddQrSeen = false; ownerTipShown = false; napQrGuideShown = false;
            ownerBiliOk = ownerDialogShown = ownerDismissed = false; ownerRestartDone = false; ownerCheckAt = null;
            ownerPhase = 0; ownerCredAt = DateTime.MinValue; ownerPostRestartReq = false; ownerPostRestartReqId = 0; ownerPostRestartAt = null; ownerConnectOk = false;
            lastCheckedToken = ""; tokenChecking = false; tokenValidated = false;
            chkWaitSince = null;
            if (poll != null) { poll.Stop(); poll.Dispose(); poll = null; }
            RemoveFilter();
            G.CfgSet("TutorialStep", "0");   // R18：显式"重新开始"先清进度，避免被保留 flag 挡住
            G.CfgSet("Onboarded", "");
            Util.SaveCfg();
            MaybeStart();
        }

        // ================= 入口：首次打开管理器 =================
        public static void MaybeStart()
        {
            if (G.CfgGet("Onboarded") == "1") return;
            // R18（Codex 独立 3FAIL）：重开程序时已有非 0 进度——只保留"返回教程"入口，
            // 不自动恢复/不启动轮询/导航/组件/询问（R07 定版：激活属于显式点击返回）。
            // 非法 flag 的说明/回落也由显式入口触发，启动路径不得改写用户进度。
            if (SavedStepFlag() != 0)
            {
                G.Log("教程：已保留进度，可点击左侧【返回教程】继续");
                return;
            }
            // R17 locate 实证：AutoAnswer 测试缝此前只覆盖 AskHave，MaybeStart 的询问窗
            // ShowDialog 在无泵/回归宿主会挂死（78s watchdog）。缝语义扩展到本入口：
            // =1 视同选"是"（走 AskHave 真实分支），=0 视同选"否"（Finish+手动配置提示）。
            if (AutoAnswerAskHave >= 0)
            {
                if (AutoAnswerAskHave == 1) AskHave();
                else { Finish(null); PromptManualConfigIfNeeded(); }
                return;
            }
            using (Form f = new Form())
            {
                f.Text = "新手教程";
                f.ClientSize = new Size(360, 148);
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.StartPosition = FormStartPosition.CenterScreen;
                f.TopMost = false;
                f.MinimizeBox = false; f.MaximizeBox = false;
                f.Shown += delegate { try { f.BringToFront(); f.Activate(); } catch { } };
                f.Font = new Font("Microsoft Sans Serif", 10);
                Label l = new Label();
                l.Text = "你是否为第一次使用 DDBOT 管理器？";
                l.Location = new Point(20, 16); l.Size = new Size(320, 24);
                f.Controls.Add(l);
                Button yes = new Button();
                yes.Text = "是"; yes.Size = new Size(110, 32); yes.Location = new Point(20, 52);
                yes.BackColor = MainForm.Accent; yes.ForeColor = Color.White;
                Button no = new Button();
                no.Text = "否"; no.Size = new Size(110, 32); no.Location = new Point(150, 52);
                Button txt = new Button();
                txt.Text = "切换到文字描述版"; txt.Size = new Size(240, 36); txt.Location = new Point(20, 96);
                DialogResult res = DialogResult.Cancel;
                yes.Click += delegate { res = DialogResult.Yes; f.Close(); };
                no.Click += delegate { res = DialogResult.No; f.Close(); };
                txt.Click += delegate { res = DialogResult.Retry; f.Close(); };
                f.Controls.Add(yes); f.Controls.Add(no); f.Controls.Add(txt);
                G.StyleDarkDialog(f);
                f.ShowDialog();
                if (res == DialogResult.Yes) { AskHave(); return; }
                if (res == DialogResult.Retry) { Guide.Show(); Finish(null); return; }
                if (res == DialogResult.No)
                {
                    // 明确选"否"：不进教程，允许走手动配置提示（R01 唯一入口）
                    Finish(null);
                    PromptManualConfigIfNeeded();
                    return;
                }
                // X / Esc / 其他：只结束询问，不触发手动配置提示（R01 明确要求）
                G.Log("教程：首次询问被关闭，不进入教程也不弹配置提示");
                Finish(null);
            }
        }

        /// R01：仅在用户明确选择"否（不是新手）"后，才提示去手动配置。
        /// 只检查组件路径（邮件通知是可选能力，不参与判断）；路径齐全就不再打扰。
        private static void PromptManualConfigIfNeeded()
        {
            bool missingPath = string.IsNullOrEmpty(G.CfgGet("DDBotDir")) || string.IsNullOrEmpty(G.CfgGet("NapCatDir"));
            if (!missingPath) return;
            if (Dlg(
                "检测到组件路径尚未配置。\r\n\r\n现在打开设置面板手动指定吗？\r\n（邮箱通知是可选项，可稍后再填）",
                "手动配置", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                ConfigForm.ShowConfig();
        }

        /// 测试注入：-1 弹真实询问框；0 = 按"没有组件"走；1 = 按"已有组件"走（生产恒 -1）
        /// 测试注入：true 时教程内所有弹窗直接返回默认值（不弹任何模态框）。
        /// 生产恒 false——回归进程没有消息循环，一旦弹框就会整轮挂死（本轮多次超时的根因）。
        internal static bool SuppressDialogs = false;
        // R10 原生验收（20261024，Codex 审查）：后台路径检测的单飞/会话代次。
        // TutorialGen 在 EnterStep/ExitTutorial 自增——在途检测完成回调据此作废（ABA 安全）；
        // DetectBusy 单飞防重复点击排队并行停止；DetectCompletionForTest 仅回归宿主显式置真
        // （真正无窗时才允许内联推进教程状态），生产恒 false——UI 宿主销毁绝不经 fallback 改状态。
        internal static int TutorialGen = 0;
        internal static int DetectBusy = 0;
        internal static bool DetectCompletionForTest = false;

        internal static DialogResult Dlg(string text, string cap, MessageBoxButtons b, MessageBoxIcon i)
        {
            return Dlg(text, cap, b, i, MessageBoxDefaultButton.Button1);
        }

        internal static DialogResult Dlg(string text, string cap, MessageBoxButtons b, MessageBoxIcon i, MessageBoxDefaultButton def)
        {
            if (SuppressDialogs)
                return b == MessageBoxButtons.YesNo ? DialogResult.No : DialogResult.OK;
            return MessageBox.Show(text, cap, b, i, def);
        }

        internal static int AutoAnswerAskHave = -1;

        static void AskHave()
        {
            step = Step.AskHave;
            SaveStepFlag(Step.AskHave);   // R07：直接赋值路径也要落盘（否则中断第 1 步无法恢复）
            if (AutoAnswerAskHave >= 0)
            {
                if (AutoAnswerAskHave == 1) EnterStep(Step.V_Detect);
                else EnterStep(Step.N_Login);
                return;
            }
            DialogResult dr = Dlg(
                "请问你是否已经拥有 DDBOT 和 NapCat？",
                "新手教程", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (dr == DialogResult.Yes) EnterStep(Step.V_Detect);
            else EnterStep(Step.N_Login);
        }

        // ================= 步骤切换与引导施加 =================
        /// 「退出教程」按钮显隐跟随教程状态
        private static void SyncExitButton(bool visible)
        {
            try { MainForm mf = G.UiForm as MainForm; if (mf != null && !mf.IsDisposed) mf.SetTutorialExitVisible(visible); } catch { }
        }

        /// R07：步骤 ↔ 稳定数字 flag（0=未运行）。刻意不用 enum 序号——
        /// 枚举顺序一旦调整，旧版本存下的数字就会指向错误步骤。
        internal static int FlagOf(Step s)
        {
            switch (s)
            {
                case Step.AskHave: return 1;
                case Step.N_Login: return 9;   // R07：Token 登录独立 flag，恢复时能回到有气泡的步骤
                case Step.N_Check: return 2;
                case Step.N_InstallDD: return 3;
                case Step.N_InstallNap: return 4;
                case Step.N_Qr: return 5;
                case Step.Connect: return 6;
                case Step.V_Detect: return 7;
                case Step.Owner: return 8;
                default: return 0;   // Idle / Done
            }
        }

        internal static bool StepOfFlag(int f, out Step s)
        {
            s = Step.Idle;
            switch (f)
            {
                case 1: s = Step.AskHave; return true;
                case 2: s = Step.N_Check; return true;
                case 3: s = Step.N_InstallDD; return true;
                case 4: s = Step.N_InstallNap; return true;
                case 5: s = Step.N_Qr; return true;
                case 6: s = Step.Connect; return true;
                case 7: s = Step.V_Detect; return true;
                case 8: s = Step.Owner; return true;
                case 9: s = Step.N_Login; return true;
                default: return false;
            }
        }

        /// 持久化当前进度；写失败要如实记日志（不能声称已保存）
        private static void SaveStepFlag(Step s)
        {
            try
            {
                G.CfgSet("TutorialStep", FlagOf(s).ToString());
                if (!Util.SaveCfg()) G.Log("教程进度保存失败：配置文件不可写（下次启动可能无法恢复进度）");
            }
            catch { }
        }

        /// 已保存的进度 flag（0=未运行）
        /// 当前步骤（测试用）
        internal static Step CurrentStep { get { return step; } }

        internal static int SavedStepFlag()
        {
            int f;
            return int.TryParse(G.CfgGet("TutorialStep") ?? "0", out f) ? f : 0;
        }

        /// R07：左侧「返回教程」——按保存的 flag 恢复步骤；0 给兜底提示，非法值安全回落。
        internal static void ResumeTutorial()
        {
            int f = SavedStepFlag();
            if (f == 0)
            {
                Dlg("当前没有已启动的教程。\r\n\r\n可点主页【新手教程】重新开始。",
                    "返回教程", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Step s;
            if (!StepOfFlag(f, out s))
            {
                G.Log("教程进度 flag 非法（" + f + "），回落到起始步骤");
                Dlg("保存的教程进度无效（" + f + "），将从起始步骤重新开始。",
                    "返回教程", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                s = Step.AskHave;
            }
            G.Log("恢复教程进度：flag=" + f + " → " + s);
            if (s == Step.AskHave)
            {
                // R07：询问步没有气泡可施加，恢复时必须重新弹询问，否则用户看不到任何可操作指引
                AskHave();
                return;
            }
            EnterStep(s);
        }

        internal static void EnterStep(Step s)
        {
            TutorialGen++;   // R10 原生验收：会话代次——任何步骤进入/离开都作废在途检测完成回调（ABA 安全）
            step = s;
            SaveStepFlag(s);          // R07：每步进入前持久化稳定数字 flag
            SyncExitButton(true);
            if (s == Step.N_InstallDD) { snapDDVer = G.CfgGet("DDBotVersion"); snapDDVar = G.CfgGet("DDBotInstalledExe"); }
            if (s == Step.N_InstallNap) { snapNapVer = G.CfgGet("NapCatVersion"); }   // NapCat 安装只写 NapCatVersion（无 InstalledExe 键）
            if (s == Step.N_Qr) napMissingWarned = false;   // R19：真正进入本步才允许再提示一次（导航重施不清零）
            // R36-FAIL2（Codex 复现：Connect↔Owner 跳步后 ownerPhase 仍是旧值 2）——
            // Owner 子阶段（ownerPhase/credAt/postRestart/connectOk/NavDone）属于"本次 Owner
            // 进入"，离开 Owner 或重新进入 Owner 都必须归零，避免上次重启/连接状态被复用；
            // 同阶段纯导航重施（ApplyStepNoNav）不动这些字段。
            if (s == Step.Owner || step == Step.Owner)
            {
                ownerPhase = 0; ownerCredAt = DateTime.MinValue; ownerPostRestartReq = false;
                ownerPostRestartAt = null; ownerConnectOk = false; ownerConnectNavDone = false;
                ownerRestartDone = false; ownerBiliOk = false; ownerDialogShown = false; ownerDismissed = false;
            }
            ApplyStep();
            EnsurePoll();
            EnsureFilter();
        }

        // ================= 点击拦截（替代遮罩层：零视觉遮挡，只放行目标控件） =================
        // 🔴 视觉遮罩路线已放弃（用户实测两轮）：GDI 半透明 BackColor 被预混成不透明色；
        // Color.Transparent 只能透出父窗体背景、永远透不出兄弟控件（tabs 页面内容）。
        // 改为 IMessageFilter：教程期间拦截设置窗内的鼠标按下，只有当前步骤的目标控件
        // （及气泡）放行——页面内容完全可见，非目标控件点击无响应。
        private class BlockFilter : IMessageFilter
        {
            public bool PreFilterMessage(ref Message m)
            {
                // 只拦鼠标按下（左/右/中）+ 双击（R27-B：用户实测强行双击侧栏，
                // 第二击 WM_LBUTTONDBLCLK(0x203) 绕过拦截切到别的页，旧页气泡/遮罩串页）
                if (m.Msg != 0x201 && m.Msg != 0x203 && m.Msg != 0x204 && m.Msg != 0x207) return false;
                // 🔴 N_Qr / Owner 是"自由导航"步骤：用户需要去主页点重启、去订阅页点配置——
                // 锁死导航=死胡同（用户实测 N_Qr 卡住后连点 20 次侧栏全被拦，以为教程挂了）
                if (step == Step.N_Qr || step == Step.Owner) return false;
                Control c = Control.FromHandle(m.HWnd);
                if (c == null) return false;
                ConfigForm f = ConfigForm.Instance;
                if (f == null || f.IsDisposed) return false;
                Control[] holes = f.CurrentHoles();
                if (holes != null)
                    foreach (Control h in holes)
                    {
                        if (h != null && !h.IsDisposed && (c == h || h.Contains(c))) return false;   // 目标控件放行
                        // 🔴 目标下拉的附属覆盖层（箭头 Panel/擦除线，Tag=combo）随目标一起放行
                        // ——不加这条会把"点下拉箭头展开"拦截（用户实测"教程里下拉无法点击"）
                        ComboBox owner = c.Tag as ComboBox;
                        if (owner != null && owner == h) return false;
                    }
                if (f.BubbleContains(c)) return false;   // 气泡放行
                // 🔴 主窗同样锁定（用户实测：设置窗拦了但主窗按钮点得动，如「退出管理器」）。
                // 例外：Owner 步骤放行「重启 DDBOT」（流程需要回主窗重启）、「新手教程」（重走入口）
                MainForm mf = G.UiForm as MainForm;
                if (mf != null && !mf.IsDisposed && (c == mf || mf.Contains(c)))
                {
                    if (step == Step.Owner && c is Button && c.Text == "重启 DDBOT") return false;
                    if (c is Button && (c.Text == "新手教程" || c.Text == "退出教程")) return false;   // 🔴 退出教程永不屏蔽（用户定版）
                    NoteBlocked(c);
                    return true;
                }
                if (f.Contains(c))
                {
                    NoteBlocked(c);
                    return true;
                }
                return false;   // 其他窗口（托盘菜单、模态对话框等）放行
            }
        }

        private static void EnsureFilter()
        {
            if (filter != null) return;
            filter = new BlockFilter();
            Application.AddMessageFilter(filter);
        }

        private static void RemoveFilter()
        {
            if (filter != null) { Application.RemoveMessageFilter(filter); filter = null; }
        }

        // ================= 分层遮罩窗（真 per-pixel alpha，UpdateLayeredWindow P/Invoke） =================
        // WinForms 不暴露分层窗口 API（需 P/Invoke，见 bc-programming/Microsoft Learn）：
        // 32bppArgb 位图整窗呈现——遮罩区域 alpha=45 半透明黑；目标控件与气泡矩形 SourceCopy
        // 写成 alpha=0，**layered 窗口对 alpha=0 像素天然鼠标穿透**（系统内建 hit-test），
        // 洞里直接点到下层设置窗控件——视觉遮罩与可交互挖洞一次成型。
        private class ShroudForm : Form
        {
            private List<Rectangle> holesScreen = new List<Rectangle>();

            public ShroudForm()
            {
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                ShowInTaskbar = false;
                MinimizeBox = false; MaximizeBox = false;
                Text = "";
            }

            protected override bool ShowWithoutActivation { get { return true; } }

            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= 0x80000;        // WS_EX_LAYERED
                    cp.ExStyle |= 0x08000000;     // WS_EX_NOACTIVATE：点击遮罩不抢设置窗焦点
                    return cp;
                }
            }

            // 跟随设置窗：bounds=其客户区屏幕矩形；holes=同坐标系
            public void Sync(Form owner, List<Rectangle> holeRects)
            {
                Rectangle client = owner.RectangleToScreen(owner.ClientRectangle);
                Bounds = client;
                holesScreen = holeRects;
                Render();
            }

            private void Render()
            {
                if (Width <= 0 || Height <= 0 || !IsHandleCreated) return;
                try
                {
                    using (var bmp = new Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.FromArgb(45, 0, 0, 0));
                        g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                        foreach (Rectangle r in holesScreen)
                        {
                            Rectangle c = new Rectangle(r.X - Left, r.Y - Top, r.Width, r.Height);
                            g.FillRectangle(Brushes.Transparent, c);   // SourceCopy 写 RGBA(0,0,0,0)=穿透洞
                        }
                        g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceOver;

                        IntPtr screenDc = GetDC(IntPtr.Zero);
                        IntPtr memDc = CreateCompatibleDC(screenDc);
                        IntPtr hBmp = bmp.GetHbitmap(Color.FromArgb(0));
                        IntPtr old = SelectObject(memDc, hBmp);
                        try
                        {
                            POINT dst = new POINT { X = Left, Y = Top };
                            SIZE size = new SIZE { X = Width, Y = Height };
                            POINT src = new POINT { X = 0, Y = 0 };
                            BLENDFUNCTION blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };   // AC_SRC_OVER | AC_SRC_ALPHA
                            UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, 2 /*ULW_ALPHA*/);
                        }
                        finally
                        {
                            SelectObject(memDc, old);
                            DeleteObject(hBmp);
                            DeleteDC(memDc);
                            ReleaseDC(IntPtr.Zero, screenDc);
                        }
                    }
                }
                catch { }
            }

            [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
            [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int X, Y; }
            [StructLayout(LayoutKind.Sequential)] private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

            [System.Runtime.InteropServices.DllImport("user32.dll")]
            private static extern IntPtr GetDC(IntPtr hWnd);
            [System.Runtime.InteropServices.DllImport("user32.dll")]
            private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
            // 🔴🔴 GDI 函数在 **gdi32.dll**（不是 user32）——写错 DLL 会 EntryPointNotFound
            // 被 catch 吞掉 → 遮罩退化成不透明窗体盖住设置窗 → 所有点击被吞
            //（用户实测"首次教程点检查更新无效、退出再进就正常"= 首次遮罩是坏的）
            [System.Runtime.InteropServices.DllImport("gdi32.dll")]
            private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
            [System.Runtime.InteropServices.DllImport("gdi32.dll")]
            private static extern bool DeleteDC(IntPtr hdc);
            [System.Runtime.InteropServices.DllImport("gdi32.dll")]
            private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
            [System.Runtime.InteropServices.DllImport("gdi32.dll")]
            private static extern bool DeleteObject(IntPtr obj);
            [System.Runtime.InteropServices.DllImport("user32.dll")]
            private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pprSrc, uint crKey, ref BLENDFUNCTION pblend, uint dwFlags);
            [System.Runtime.InteropServices.DllImport("user32.dll")]
            private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

            // 🔴 z-order 显式置顶（HWND_TOP，非 TopMost）：实测发现"退出教程后重开"时
            // 重新 Show 的窗口落在主窗**下面**——遮罩实际被主窗盖住（虽然 WS_VISIBLE=true）。
            // ShowWithoutActivation 走 SW_SHOWNOACTIVATE，重显示不改 z-order；
            // 不置顶则第二次教程看不到变暗（用户定版：两次教程不得有区别）。
            // 不用 TopMost：那会让遮罩盖住教程后段的扫码弹窗。仅在"确保可见"时置顶一次，
            // 之后的弹窗激活会自然排到遮罩上方。
            public void RaiseTop()
            {
                try { SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); }   // NOSIZE|NOMOVE|NOACTIVATE
                catch { }
            }
        }

        private static ShroudForm shroud = null;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        // 遮罩同步（EnterStep / 设置窗移动缩放 / 轮询兜底都会调）：从设置窗读目标与气泡的屏幕矩形
        internal static void UpdateShroud()
        {
            ConfigForm f = ConfigForm.Instance;
            if (f == null || f.IsDisposed || !Active) { HideShroud(); return; }
            List<Rectangle> hs = new List<Rectangle>();
            Control[] holes = f.CurrentHoles();
            if (holes != null)
                foreach (Control h in holes)
                    if (h != null && !h.IsDisposed) hs.Add(h.RectangleToScreen(h.ClientRectangle));
            Rectangle bubble = f.BubbleScreenRect();
            if (bubble != Rectangle.Empty) hs.Add(bubble);
            // 🔴 无洞不遮罩：N_Qr/Owner 等收起遮罩的步骤 HideOverlay 后 holes=null，
            // 旧代码对空洞列表照常 Sync = 整窗 45α 无洞遮罩（页面全暗、无气泡、点击全吞=死局观感）
            if (hs.Count == 0) { HideShroud(); return; }
            try
            {
                if (shroud == null || shroud.IsDisposed) { shroud = new ShroudForm(); shroud.Show(); shroud.RaiseTop(); }
                // 🔴 退出教程会 Hide 遮罩；重开教程时这里必须重新 Show——旧代码只处理 null/Disposed，
                // 已隐藏的实例永远不会再显示 → 第二次教程没有遮罩（用户定版：两次教程不得有区别）
                else if (!shroud.Visible) { shroud.Show(); shroud.RaiseTop(); }
                // 🔴 遮罩会被主窗的 Activate()/用户点击重新压到下面（实测重开教程的第二次 run：
                // N_Login 显示遮罩后 N_Check 的 OpenSettingsPage→Activate 把主窗抬到遮罩之上）。
                // 补救=每轮同步时、且**仅当前台窗口是主窗**时补一次置顶——弹窗（模态框/二维码弹窗）
                // 在前台时绝不抢，避免遮罩压住弹窗
                else
                {
                    IntPtr fg = GetForegroundWindow();
                    MainForm mf = G.UiForm as MainForm;
                    if (mf != null && !mf.IsDisposed && fg == mf.Handle) shroud.RaiseTop();
                }
                shroud.Sync(f, hs);
            }
            catch { }
        }

        private static void HideShroud()
        {
            if (shroud != null && !shroud.IsDisposed) shroud.Hide();
        }

        // 教程气泡里的实时下载进度：从任务注册表找该组件的进行中任务
        static G.DlItem FindDl(string tag)
        {
            long v;
            G.DlItem[] items = G.DlSnapshot(out v);
            foreach (G.DlItem it in items) if (it.Tag == tag) return it;
            return null;
        }

        static string SizeStr(long b) { return b >= 1048576 ? (b / 1048576.0).ToString("0.0") + " MB" : (b / 1024.0).ToString("0") + " KB"; }
        static string EtaStr(int s) { return s >= 60 ? (s / 60) + " 分 " + (s % 60) + " 秒" : s + " 秒"; }

        // 按当前步骤重设气泡（挖洞与方位不变，只换文字）——等待型步骤点击后调用
        static void StepTip(string tip)
        {
            ConfigForm f = ConfigForm.Instance;
            if (f == null || f.IsDisposed) return;
            // R27-B（用户实测：下载 48% 时强行双击切到机器人订阅页，旧页气泡/灰洞串页）：
            // 后台 poll 每拍按旧 step 重施 ShowOverlay，但当前页可能已不是本步目标页——
            // 没有当前页确认就会把版本页气泡/挖洞盖到别的页上。先核对当前页。
            try
            {
                string need = PageOf(step);
                if (f.CurrentPageName != need) return;   // 用户在别的页：不重施旧页遮罩
            }
            catch { }
            switch (step)
            {
                case Step.N_Login: f.ShowOverlay("TokenLoginBtn", tip); break;
                case Step.N_Check: f.ShowOverlay("CheckUpdateBtn", tip); break;
                case Step.N_InstallDD: f.ShowOverlay(new string[] { "DdVerCombo", "DdVariantChk", "InstallDDBotBtn" }, tip); break;
                case Step.N_InstallNap: f.ShowOverlay(new string[] { "NapVerCombo", "InstallNapCatBtn" }, tip, true); break;
                case Step.Connect: f.ShowOverlay("ApplyWsBtn", tip); break;
                case Step.V_Detect: f.ShowOverlay("DetectBtn", tip); break;
            }
        }

        // 当前步骤对应的设置页标题（Beta 单窗导航用）
        private static string lastWrongPageHint = null;
        /// 错页提示实际弹出的次数（测试断言：每个错页都要看到一次提示）
        internal static int WrongPageHintCount = 0;

        /// R04：导航切换时告知教程。错页则收起气泡/高亮并提示回正确页（同提示不刷屏）；
        /// 回到正确页自动重新施加本步气泡。
        private static bool navGuard = false;   // P0：导航通知重入保护（必须有 finally 释放）

        internal static void OnNavigate(string pageName)
        {
            if (!Active) return;
            if (navGuard) return;   // 教程自己切页触发的 NavSelect 不再回调，切断递归
            navGuard = true;
            try { OnNavigateCore(pageName); }
            finally { navGuard = false; }
        }

        private static void OnNavigateCore(string pageName)
        {
            string need;
            try { need = PageOf(step); } catch { return; }
            MainForm mf = G.UiForm as MainForm;
            if (string.Equals(need, pageName, StringComparison.Ordinal))
            {
                lastWrongPageHint = null;
                // 只重施气泡，不再导航（导航会再次触发 NavSelect→OnNavigate）
                try { ApplyStepNoNav(); } catch { }
                return;
            }
            try
            {
                ConfigForm f = ConfigForm.Instance;
                if (f != null && !f.IsDisposed) f.HideOverlay();   // 错页：不留错位遮罩
            }
            catch { }
            string msg = "请回到「" + need + "」页继续完成新手教程，或点击左侧【退出教程】结束引导";
            // 去重键必须含页码：从错页 A 切到错页 B 时提示文字完全相同，
            // 只按文字去重会让 B 页什么提示都没有（review-r4）。
            string key = pageName + "|" + msg;
            if (key == lastWrongPageHint) return;
            lastWrongPageHint = key;
            WrongPageHintCount++;
            G.Log("教程（当前在「" + pageName + "」页）：" + msg);
            try { if (mf != null && !mf.IsDisposed) mf.ShowToast(msg); } catch { }
        }

        static string PageOf(Step st)
        {
            switch (st)
            {
                case Step.N_Login:
                case Step.N_Check:
                case Step.N_InstallDD:
                case Step.N_InstallNap: return "版本更新";
                case Step.N_Qr: return "主页";
                case Step.Connect:
                case Step.Owner: return "机器人订阅";
                case Step.V_Detect: return "组件路径";
                default: return "组件路径";
            }
        }

        static void ApplyStep() { ApplyStepCore(true); }

        /// P0：只重施气泡/遮罩，不再触发导航（避免 NavSelect→OnNavigate→ApplyStep→NavSelect 无限递归）
        static void ApplyStepNoNav() { ApplyStepCore(false); }

        static void ApplyStepCore(bool navigate)
        {
            // 🔴🔴 Beta 嵌入模式（审计 B1，HIGH）：ConfigForm.Instance 恒非 null（嵌入永不关），
            // 主版本的 "Instance==null→ShowConfig" 判断永不触发 → 气泡挂进隐藏页 = 教程隐形卡死
            //（遮罩盖主页、点击全锁）。必须强制把主窗导航切到对应设置页。
            MainForm mf0 = G.UiForm as MainForm;
            if (navigate && mf0 != null && step != Step.Idle)
            {
                try { mf0.OpenSettingsPage(PageOf(step)); } catch { }
            }
            // 兜底（理论上 Beta 不会走到）：Instance 为空才 ShowConfig。
            // 🔴 R10 原生验收（20261024）：必须以存活主窗为前提——隔离/回归宿主（G.SuppressProcessLaunch
            // 且无 G.UiForm）里 ShowConfig 会在后台线程真实弹出旧式设置窗（用户实测"调试 Beta 同步
            // 打开多个旧版窗"即此），且拖住完成回调 >10s。生产 G.UiForm 恒存在，行为不变。
            if ((ConfigForm.Instance == null || ConfigForm.Instance.IsDisposed) && G.UiForm != null)
            {
                try { ConfigForm.ShowConfig(); } catch { }
            }
            ConfigForm f = ConfigForm.Instance;
            if (f == null || f.IsDisposed) return;
            try
            {
                switch (step)
                {
                    case Step.N_Login:
                        f.SelectTab("版本更新");
                        f.ShowOverlay("TokenLoginBtn", "第 1 步：点【登录获取】，按引导完成 GitHub 授权（免费，用于提高查询限额）");
                        tokenValidated = false; lastCheckedToken = "";
                        break;
                    case Step.N_Check:
                        f.SelectTab("版本更新");
                        chkWaitSince = null;
                        f.ShowOverlay("CheckUpdateBtn", "第 2 步：点【检查更新】拉取可安装的版本列表");
                        break;
                    case Step.N_InstallDD:
                        f.SelectTab("版本更新");
                        f.ShowOverlay(new string[] { "DdVerCombo", "DdVariantChk", "InstallDDBotBtn" },
                            "第 3 步：在 DDBOT 版本下拉选一个版本（稳定版推荐），再点【安装 DDBOT 更新】");
                        break;
                    case Step.N_InstallNap:
                        f.SelectTab("版本更新");
                        // below：NapCat 行上方是 DDBOT 行，气泡放上方会被认为"没放在 napcat 的地方"
                        f.ShowOverlay(new string[] { "NapVerCombo", "InstallNapCatBtn" },
                            "第 4 步：在 NapCat 版本下拉选最新版，再点【安装 NapCat 更新】", true);
                        break;
                    case Step.N_Qr:
                        f.HideOverlay();
                        // 🔴 拍码 mtime 基线：历史旧码（快速登录不删码场景）不当作本次新码
                        try
                        {
                            string bq = Path.Combine(G.CfgGet("NapCatDir") ?? "", "cache", "qrcode.png");
                            napQrBaseMtime = File.Exists(bq) ? File.GetLastWriteTimeUtc(bq).Ticks : 0;
                        }
                        catch { napQrBaseMtime = 0; }
                        napQrNewSeen = false; napQrNewSince = null; napRunSince = null;
                        // R19（Codex 双 HWND 复现）：napMissingWarned 重置移出 ApplyStepCore——
                        // 同一步导航/遮罩重施（ApplyStepNoNav）不再清零，避免一次返回弹两个
                        // 缺组件提示；真正离开后重新进入（EnterStep）才允许再提示一次。
                        GuideNapQr();
                        break;
                    case Step.Connect:
                        f.SelectTab("机器人订阅");
                        // 🔴 编号理顺（用户反馈"第五步弹框囊括一切"）：连接是第 6 步——
                        // 每步只讲当前事，完成后的动作由教程代劳并在日志说明
                        f.ShowOverlay("ApplyWsBtn", "第 6 步：点【连接到 DDBOT】自动写入连接配置（完成后教程自动重启组件并打开 DDBOT）");
                        break;
                    case Step.V_Detect:
                        f.SelectTab("组件路径");
                        f.ShowOverlay("DetectBtn", "请先打开 DDBOT 和 NapCat 的程序，然后点【重新检测路径】");
                        break;
                    case Step.Owner:
                        f.HideOverlay();
                        if (!ownerTipShown)
                        {
                            ownerTipShown = true;
                            // 🔴 已有凭据的用户（yaml bilibili 段已配）不再被指引去扫码——直接等认主确认
                            if (BiliCredPresent())
                                G.Log("教程：检测到 B 站账号已配置（application.yaml 有 SESSDATA/bili_jct），可直接完成认主");
                            else
                                // 🔴 指引收窄（用户反馈：旧框一框囊括配置+重启+扫码，新人不知道做到哪了）：
                                // 只讲"去点配置+扫码"；重启 DDBOT 由教程检测 qrlogin 写入后自动代劳，
                                // 扫码成功后才弹认主框（/whosyourdaddy）。小窗带 ◀▶ 跳步（测试便利）
                                ShowGuide(
                                    "新手教程",
                                    "第 7 步：登录 B 站账号（最后一步）\r\n\r\n" +
                                    "1. 打开 设置→机器人订阅→B站，点【配置】\r\n" +
                                    "2. 用手机 B 站 App 扫码（推荐小号）\r\n\r\n" +
                                    "教程会自动检测：配置写入后自动重启 DDBOT 生成二维码；\r\n扫码成功后会弹出认主指引（私聊机器人 /whosyourdaddy）。");
                        }
                        break;
                }
            }
            catch { }
        }

        // 教程进行中设置窗被重开时，重新施加当前步骤的遮罩
        public static void Reapply() { if (Active) ApplyStep(); }

        // ================= 轮询推进（UI Timer，800ms）=================
        static void EnsurePoll()
        {
            if (poll != null) return;
            poll = new Timer();
            poll.Interval = 800;
            poll.Tick += PollTick;
            poll.Start();
        }

        static void PollTick(object s, EventArgs e)
        {
            try
            {
                UpdateShroud();   // 分层遮罩跟随（设置窗移动/缩放/气泡重排的兜底同步）
                switch (step)
                {
                    case Step.N_Login:
                        {
                            // 🔴 已有 Token 不能直接跳过第一步——旧 Token 可能已失效（用户实测）。
                            // 先真实校验（rate_limit 端点不耗配额；401 时 GitHubApi 内部会自动清
                            // Token 并触发重新登录=回到本步引导），验证通过才放行第二步。
                            if (tokenValidated) { EnterStep(Step.N_Check); break; }
                            string tok = G.CfgGet("GithubToken").Trim();
                            if (tok.Length == 0) { lastCheckedToken = ""; break; }   // 等用户完成登录获取
                            if (!tokenChecking && tok != lastCheckedToken)
                            {
                                tokenChecking = true; lastCheckedToken = tok;
                                ConfigForm f2 = ConfigForm.Instance;
                                if (f2 != null && !f2.IsDisposed)
                                    f2.ShowOverlay("TokenLoginBtn", "检测到已有 GitHub Token，正在验证是否可用…");
                                string t = tok;
                                System.Threading.Tasks.Task.Run(delegate
                                {
                                    string resp = Net.GitHubApi("https://api.github.com/rate_limit", t, "", 8000);
                                    if (resp != null) { tokenValidated = true; G.Log("教程：GitHub Token 验证通过，进入下一步"); }
                                    else G.Log("教程：GitHub Token 验证未通过（已自动清除并开始后台重新授权）");
                                    tokenChecking = false;
                                });
                            }
                            break;
                        }
                    case Step.N_Check:
                        {
                            ConfigForm f = ConfigForm.Instance;
                            if (f == null || f.IsDisposed) break;
                            // 🔴 等待期间 Token 被清（失效自动清除/手动删）→ 退回第一步：避免
                            // "没填 Token 却停在第二步"的错位状态（用户实测反馈）
                            if (G.CfgGet("GithubToken").Trim().Length == 0)
                            {
                                tokenValidated = false; lastCheckedToken = "";
                                G.Log("教程：检测到 GitHub Token 为空，退回第一步引导登录");
                                EnterStep(Step.N_Login);
                                break;
                            }
                            if (f.DdComboReady()) { chkWaitSince = null; EnterStep(Step.N_InstallDD); break; }
                            // 🔴 停滞反馈：**从点击检查更新起**算（NotifyCheckClicked 置起点），
                            // 75 秒仍无列表 → 提示重试；未点击则不计时（否则刚进步骤就误报）
                            if (chkWaitSince != null && (DateTime.Now - chkWaitSince.Value).TotalSeconds > 75)
                            {
                                chkWaitSince = null;
                                G.Log("教程：检查更新等待较久（网络慢或失败），可再点一次【检查更新】重试");
                                StepTip("检查更新耗时较长或未成功——可再点一次【检查更新】重试（详情见主窗口日志）");
                            }
                            break;
                        }
                    case Step.N_InstallDD:
                        {
                            // 通道①：ini 版本/变体变化——缓存命中的快装能在两个轮询之间完成，
                            // "任务出现→消失"观测不到（用户实测"点了安装一直不到下一步"，日志证实
                            // 安装早已完成）。EnterStep 进入本步时已拍快照，此处比对即可。
                            if (G.CfgGet("DDBotVersion") != snapDDVer || G.CfgGet("DDBotInstalledExe") != snapDDVar)
                            {
                                ddJobSeen = false; ddWaitShown = false;
                                G.Log("教程：检测到 DDBOT 已更新，进入下一步");
                                EnterStep(Step.N_InstallNap);
                                break;
                            }
                            // 通道②：安装任务出现→消失（首次下载的慢装路径）
                            bool job = G.InstallJobRunning("DDBOT");
                            if (job)
                            {
                                ddJobSeen = true;
                                // 🔴 实时下载进度嵌进气泡（教程锁页看不到主页日志——用户反馈"下载慢无法感知以为坏了"）
                                G.DlItem dit = FindDl("DDBOT");
                                if (dit != null && dit.Total > 0)
                                {
                                    int pct = (int)Math.Min(100, dit.Read * 100 / dit.Total);
                                    string eta = dit.EtaSec >= 0 ? "，剩余 " + EtaStr(dit.EtaSec) : "";
                                    string spd = dit.Speed > 0.01 ? string.Format("，{0:0.00} MB/s", dit.Speed) : "";
                                    StepTip(string.Format("正在下载 DDBOT：{0}%（{1}）{2}{3}——请勿重复点击", pct, SizeStr(dit.Read) + "/" + SizeStr(dit.Total), spd, eta));
                                }
                                else StepTip("正在下载并安装 DDBOT，请稍候…（进度见下方进度条）");
                            }
                            // 🔴 任务消失≠安装成功（失败也消失）：先查失败标记（用户实测 553 字节
                            // HTML 假 zip 下载"成功"→解压炸→教程照样推进=死胡同）。
                            // 失败必标记（两个 catch）+ 新一轮 BeginInstallJob 清旧标记 ⇒
                            // "任务结束且无失败标记"即成功（同版本重装也覆盖）
                            if (ddJobSeen && !job && !G.InstallInProgress)
                            {
                                ddJobSeen = false;
                                string ddFail = G.TakeInstallFailure("DDBOT");
                                if (ddFail == null) { ddWaitShown = false; EnterStep(Step.N_InstallNap); }
                                else
                                {
                                    G.Log("教程：DDBOT 安装未成功（" + ddFail + "）——可重新点【安装 DDBOT 更新】重试");
                                    StepTip("DDBOT 安装失败——可重新点【安装 DDBOT 更新】重试（详情见主窗口日志）");
                                }
                            }
                            break;
                        }
                    case Step.N_InstallNap:
                        {
                            // 通道①：NapCat 安装只写 NapCatVersion（Versions.cs 无 InstalledExe 键）
                            if (G.CfgGet("NapCatVersion") != snapNapVer)
                            {
                                napJobSeen = false; napWaitShown = false;
                                G.Log("教程：检测到 NapCat 已更新，进入下一步");
                                EnterStep(Step.N_Qr);
                                break;
                            }
                            bool job = G.InstallJobRunning("NapCat");
                            if (job)
                            {
                                napJobSeen = true;
                                G.DlItem nit = FindDl("NapCat");
                                if (nit != null && nit.Total > 0)
                                {
                                    int pct = (int)Math.Min(100, nit.Read * 100 / nit.Total);
                                    string eta = nit.EtaSec >= 0 ? "，剩余 " + EtaStr(nit.EtaSec) : "";
                                    string spd = nit.Speed > 0.01 ? string.Format("，{0:0.00} MB/s", nit.Speed) : "";
                                    StepTip(string.Format("正在下载 NapCat：{0}%（{1}）{2}{3}——请勿重复点击", pct, SizeStr(nit.Read) + "/" + SizeStr(nit.Total), spd, eta));
                                }
                                else StepTip("正在下载并安装 NapCat，请稍候…（进度见下方进度条）");
                            }
                            // 🔴 同 DDBOT：任务消失≠成功，失败标记说了算
                            if (napJobSeen && !job && !G.InstallJobRunning("DDBOT") && !G.InstallInProgress)
                            {
                                napJobSeen = false;
                                string napFail = G.TakeInstallFailure("NapCat");
                                if (napFail == null) { napWaitShown = false; EnterStep(Step.N_Qr); }
                                else
                                {
                                    G.Log("教程：NapCat 安装未成功（" + napFail + "）——可重新点【安装 NapCat 更新】重试");
                                    StepTip("NapCat 安装失败——可重新点【安装 NapCat 更新】重试（详情见主窗口日志）");
                                }
                            }
                            break;
                        }
                    case Step.N_Qr:
                        {
                            // 🔴 检测重写（用户实测：v4.18.38 快速登录**不删旧码**——cache/qrcode.png
                            // 残留 6 天前的旧文件，旧逻辑"等码消失"永久卡死，NapCat 已登录却在刷
                            // 连接错误）。三路成功证据（互不依赖删码）：
                            //   ① 码被清理（出过码后消失——旧版扫码路径，兼容保留）
                            //   ② NapCat 运行中且**无新码**（快速登录/账号接管——旧码残留不阻塞：
                            //      以 mtime 基线区分"本次启动的新码"与"历史旧码"）稳 10s
                            //   ③ 新码出现（mtime≠基线）→ 提示扫码；新码 75s 不再更新（扫码登录后
                            //      码不刷新；过期重生成会重置计时）且进程稳 → 成功
                            bool napRun = NapRunningProbe();
                            string qr = Path.Combine(G.CfgGet("NapCatDir") ?? "", "cache", "qrcode.png");
                            long mt = 0;
                            try { if (File.Exists(qr)) mt = File.GetLastWriteTimeUtc(qr).Ticks; } catch { }
                            bool hasQr = mt != 0;
                            if (hasQr) napQrSeen = true;
                            bool qrRefreshed = hasQr && mt != napQrBaseMtime;   // 本次启动新生成的码
                            // 🔴 R09 统一判据：唯一成功证据 = 真实登录成功（isLogin && coreReady）。
                            //    码文件消失 / 进程存在 / 码不再刷新 都只是现象，不再单独推进教程
                            //    （旧三路判据会把人推进到下一步但账号其实没登上）。
                            if (NapCatApi.OnlineAny())
                            {
                                G.Log("教程：机器人QQ已真实登录成功（" + (NapCatApi.Available ? "NapCat 直查 phase=" + NapCatApi.Phase : "DDBOT 日志 Bot online") + "）——进入下一步");
                                QrLoginDone(); break;
                            }
                            // 未登录：只用码状态给可见提示，不推进
                            if (!napRun) StepTip("等待 NapCat 启动…（长时间无反应可到主页点【重启 NapCat】）");
                            else if (qrRefreshed)
                            {
                                if (!napQrNewSeen) { napQrNewSeen = true; G.Log("教程：检测到登录二维码，请用手机QQ扫码登录机器人QQ"); }
                                StepTip("请用手机QQ扫码登录机器人QQ（二维码已弹出；失效可点码窗【刷新二维码】）");
                            }
                            else if (hasQr) StepTip("二维码已就绪，请扫码登录机器人QQ；已失效可点码窗【刷新二维码】");
                            else StepTip("等待二维码生成…（曾勾选快速登录时会自动继续）");
                            break;
                        }
                    case Step.Owner:
                        {
                            // 🔴 上游实锤（lsp/bilibili/bilibili.go:125-138）：扫码成功写
                            // application.yaml 的 bilibili.SESSDATA/bili_jct → 打"B站扫码登陆成功"→
                            // 5 秒后 os.Exit(0)——**二维码文件不删除**，凭据写入只代表已配置；
                            // 删码和历史日志均不能证明本次登录成功（2 秒节流）。
                            // 🔴 拆步（用户反馈"第五步弹框囊括一切，新人不知道做到哪了"）：
                            //   A. 已有凭据 → 直接认主框
                            //   B. 检测 bilibili.qrlogin 已写入（用户点了【配置】）→ **教程自动重启 DDBOT** 出码
                            //      （旧指引让用户自己"回主窗口点重启 DDBOT"——现在代劳并在日志说明）
                            //   C. 出码 → 日志提示扫码；扫码成功（凭据写入）→ 认主框
                            // R35：认主前必须先"扫码后重启一次 DDBOT"再"用户手动连接成功"
                            if (ownerPhase == 3) { if (!ownerDialogShown && !ownerDismissed) { ownerDialogShown = true; ShowOwnerDialog(); } break; }
                            if (ownerPhase == 2)
                            {
                                // 等用户真实点【连接到 DDBOT】：首次导航一次，之后只重施气泡（不抢导航）
                                if (!ownerConnectNavDone) { ownerConnectNavDone = true; ShowConnectWaitOverlay(); }
                                else ReapplyConnectOverlay();
                                // R37-FAIL2（Codex 复现：StartDDBot 失败时 busy 清 0，但 ownerPhase
                                // 仍推进到 3——"不忙≠成功"）。现要求：连接成功 AND 重启请求已真实
                                // 完成 AND 完成结果=成功 才进认主；失败停留在本阶段允许用户重试。
                                // 未发起过重启（ownerPostRestartReq=false）的纯连接场景照旧放行。
                                if (ownerConnectOk)
                                {
                                    // R38：请求所有权模型——phase1/NotifyConnect 发起重启时记录
                                    // ownerPostRestartReqId（Main.DDBotRestartReqId 当时的值）；本守卫
                                    // 按该 ID 读取结果：-1=尚未完成（等待），1=成功（进认主），0=失败
                                    //（清 ownerConnectOk 允许重试，重试点连接会发起新请求=新 ID）。
                                    // 旧结果不会污染新请求（DoneId < reqId → -1）。
                                    if (ownerPostRestartReq)
                                    {
                                        int reqId = ownerPostRestartReqId;
                                        int result = MainForm.DDBotRestartResultOf(reqId);
                                        if (result < 0)
                                        {
                                            G.Log("教程：连接写入成功，DDBOT 重启进行中——等待真实完成后再认主");
                                        }
                                        else if (result == 0)
                                        {
                                            G.Log("教程：DDBOT 重启失败（exe 缺失或启动验证未通过）——请检查后重试【连接到 DDBOT】；不进入认主");
                                            ownerConnectOk = false;
                                        }
                                        else
                                        {
                                            ownerPhase = 3;
                                            ownerDialogShown = false;
                                            G.Log("教程：连接配置写入成功且 DDBOT 重启确认成功（请求 " + reqId + "）——进入认主");
                                        }
                                    }
                                    else
                                    {
                                        ownerPhase = 3;
                                        ownerDialogShown = false;
                                        G.Log("教程：连接配置写入成功（无需重启）——进入认主");
                                    }
                                }
                                break;
                            }
                            if (ownerPhase == 1)
                            {
                                if (PostScanRestartSatisfied())
                                {
                                    ownerPhase = 2;
                                    // R37-FAIL2：重启已由该进程的启动满足（非显式 RestartDDBotSafe）——
                                    // 清请求标志，让 phase2→3 走"无需重启"纯连接路径，不误等启动结果
                                    ownerPostRestartReq = false; ownerPostRestartReqId = 0; ownerPostRestartAt = null;
                                    G.Log("教程：扫码后 DDBOT 已重启（新实例已确认）——请在机器人订阅页点【连接到 DDBOT】");
                                    ShowConnectWaitOverlay();
                                    break;
                                }
                                if (!ownerPostRestartReq)
                                {
                                    ownerPostRestartReq = true; ownerPostRestartAt = DateTime.Now;
                                    // R38：记录本次重启请求在 Main 的 ID——phase2→3 守卫按该 ID 读取结果
                                    ownerPostRestartReqId = MainForm.DDBotRestartReqId;
                                    MainForm mf2 = G.UiForm as MainForm;
                                    G.Log("教程：B 站扫码成功，正在重启 DDBOT 一次（扫码前那次不算）…");
                                    if (mf2 != null && !mf2.IsDisposed)
                                    { try { mf2.RestartDDBotSafe(); } catch (Exception ex) { G.Log("教程：扫码后重启 DDBOT 失败（" + Util.L10N(ex.Message) + "）"); } }
                                    else G.Log("教程：请到主页点【重启 DDBOT】完成扫码后重启");
                                    break;
                                }
                                if (ownerPostRestartAt != null && (DateTime.Now - ownerPostRestartAt.Value).TotalSeconds > 40)
                                {
                                    StepTip("DDBOT 重启后仍未检测到新实例。可到主页点【重启 DDBOT】重试，教程不会重复要求扫码。");
                                    break;
                                }
                                break;
                            }
                            if (ownerBiliOk) { ownerPhase = 1; break; }
                            if (ownerCheckAt != null && (DateTime.Now - ownerCheckAt.Value).TotalSeconds < 2) break;
                            ownerCheckAt = DateTime.Now;
                            if (!ownerBiliOk && BiliCredPresent())
                            {
                                ownerBiliOk = true;
                                // R36-FAIL4（Codex 复现：轮询晚到→ownerCredAt=检测时刻→真实扫码后
                                // 已启动的实例被 PostScanRestartSatisfied 拒绝→补一次多余重启）：
                                // 凭据落盘时刻取 application.yaml 的实际 LastWriteTime（在轮询首次
                                // 观察到凭据之前就已确定），而不是轮询看到凭据的当前时刻。只对
                                // 同目录 application.yaml 取；读不到（理论不可能，BiliCredPresent
                                // 刚成功）回落 DateTime.Now 并如实标注。
                                try
                                {
                                    ownerCredAt = File.GetLastWriteTime(BotConfig.YamlPath());
                                    G.Log("教程：检测到 B 站凭据已写入 application.yaml（落盘时刻 " +
                                        ownerCredAt.ToString("HH:mm:ss") + "）——下一步：确认扫码后已重启 DDBOT");
                                }
                                catch
                                {
                                    ownerCredAt = DateTime.Now;
                                    G.Log("教程：检测到 B 站凭据已写入 application.yaml——下一步：确认扫码后已重启 DDBOT");
                                }
                            }
                            if (ownerBiliOk) { ownerPhase = 1; break; }

                            // 阶段 B：qrlogin 写入 → 自动重启 DDBOT（一次；RestartDDBotSafe 会清 hold 并拉起）
                            if (!ownerRestartDone && BiliQrLoginEnabled())
                            {
                                ownerRestartDone = true;
                                G.Log("教程：检测到 B 站扫码已启用，正在自动重启 DDBOT 生成二维码…");
                                MainForm mf = G.UiForm as MainForm;
                                if (mf != null && !mf.IsDisposed)
                                {
                                    try { mf.RestartDDBotSafe(); }
                                    catch (Exception ex) { G.Log("教程：自动重启 DDBOT 失败（" + Util.L10N(ex.Message) + "）——请到主页手动点【重启 DDBOT】"); }
                                }
                                else G.Log("教程：请到主页手动点【重启 DDBOT】以生成二维码");
                                break;   // 重启后下一轮再检出码
                            }

                            // 阶段 C：出码检测（重启后 DDBOT 生成 B 站码）
                            string dqr = Path.Combine(G.CfgGet("DDBotDir") ?? "", "qrcode.png");
                            if (File.Exists(dqr))
                            {
                                if (!ddQrSeen) { ddQrSeen = true; G.Log("教程：检测到 B 站登录二维码，请用手机 B 站 App 扫码（建议小号）"); }
                            }
                            else if (ddQrSeen) { ddQrSeen = false; G.Log("教程：B 站二维码已刷新/清理，等待扫码结果…"); }
                            break;
                        }
                }
            }
            catch { }
        }

        // ================= 外部事件钩子 =================
        // 「连接到 DDBOT」点击且配置写入成功（教程模式：跳过询问直接重启）
        public static void NotifyConnect()
        {
            // R35：B 站扫码后的"再连接"子阶段：只有真实按钮事件（双写成功）才允许进认主
            if (Active && step == Step.Owner)
            {
                // R37-FAIL2：仅当真实重启请求仍在途时标记"需要等待重启结果"——
                // SubsPage 的 RestartDDBotSafe 可能因组件目录未配置等场景静默不发起
                // （此时无 busy），保持 ownerPostRestartReq=false 走纯连接路径。
                // R38：记录本次请求的 Main ID（DDBotRestartReqId 已被 RestartDDBotSafe 递增），
                // phase2→3 守卫按该 ID 读取结果——旧结果不会污染新请求
                if (MainForm.DDBotRestartInFlight)
                {
                    ownerPostRestartReq = true;
                    ownerPostRestartReqId = MainForm.DDBotRestartReqId;
                }
                if (ConsumePostBiliConnect())
                {
                    G.Log("教程：B 站扫码后的连接配置写入成功——下一步进入认主（等待 DDBOT 重启结果）");
                    return;   // 不再走下面"下一步 B 站登录"的旧日志
                }
                return;       // 不在该子阶段：忽略，不推进
            }
            if (step != Step.Connect) return;
            // 🔴 衔接交代（用户反馈"下一步打开 DDBOT 要有感知"）：连接写入成功后 SubsPage 教程
            // 分支已自动重启 NapCat 并启动/重启 DDBOT——这里明确告知，随后 Owner 步只引导 B 站
            G.Log("教程：连接配置已写入，NapCat 与 DDBOT 已自动重启/启动；下一步引导 B 站登录");
            EnterStep(Step.Owner);
        }

        // ================= 跳步（用户需求：测试时前进/后退直接跳过步骤） =================
        // 安装链固定顺序；V_Detect 是"已有组件"链起点（前进→Connect）。目标步骤的检测逻辑
        // 照常生效（跳到 N_Check 仍验 Token、跳到 Owner 仍走凭据/重启检测）——跳步只省等待。
        private static readonly Step[] Chain = { Step.N_Login, Step.N_Check, Step.N_InstallDD, Step.N_InstallNap, Step.N_Qr, Step.Connect, Step.Owner };

        internal static void StepSkip(int dir)
        {
            if (!Active) return;
            Step cur = step;
            int idx = Array.IndexOf(Chain, cur);
            if (idx < 0)
            {
                if (cur == Step.V_Detect) { if (dir > 0) { G.Log("教程：测试跳步——进入连接配置"); EnterStep(Step.Connect); } return; }
                return;
            }
            int next = idx + dir;
            if (next < 0) return;   // 已在链首
            if (next >= Chain.Length)
            {
                if (cur == Step.Owner) { G.Log("教程：测试跳步——直接完成教程"); Finish(null); }
                return;
            }
            // 🔴 清当前步骤的检测残留——目标步骤从头检测（避免跳进 Owner 立刻带着旧状态弹框）
            ddQrSeen = napQrSeen = false;
            napRunSince = null;
            ownerBiliOk = ownerDialogShown = ownerDismissed = ownerRestartDone = false;
            ownerCheckAt = null;
            chkWaitSince = null;
            ddJobSeen = napJobSeen = false;
            ddWaitShown = napWaitShown = false;
            G.Log("教程：测试跳步——" + (dir > 0 ? "跳过当前步骤" : "返回上一步"));
            EnterStep(Chain[next]);
        }

        // 教程指引小窗（替代纯 MessageBox）：◀ 上一步 / 知道了 / 下一步 ▶——测试可跳步
        private static bool guideOpen = false;
        private static bool ownerDialogOpen = false;
        /// 教程是否有模态窗正在显示（主窗据此判断二维码弹窗抑制是否还该生效）
        internal static bool HasModalOpen { get { return guideOpen || ownerDialogOpen; } }

        /// 进入/退出"教程模态窗"：进入时压住二维码窗（两者都是 TopMost，叠加会吞点击）
        private static void EnterModal()
        {
            try
            {
                MainForm mf = G.UiForm as MainForm;
                // 2026-10-24 用户定版：三个二维码窗各自独立——真模态（询问/认主/修复确认）
                // 期间只抑制"新弹"+**降置顶**（模态 ShowDialog 会禁用同线程窗，TopMost 码窗盖在
                // 模态上=互锁；降置顶后窗保持打开、模态可点，退出模态还原置顶）——不关窗
                if (mf != null && !mf.IsDisposed) { mf.QrPopSuppressed = true; mf.DemoteQrPopups(); }
            }
            catch { }
        }

        /// 退出模态窗：解除抑制、还原置顶并允许码窗立刻重弹（否则要等组件下次重出码）
        private static void ExitModal()
        {
            try
            {
                MainForm mf = G.UiForm as MainForm;
                if (mf != null && !mf.IsDisposed) { mf.QrPopSuppressed = false; mf.RestoreQrTopMost(); mf.AllowQrRepopup(); }
            }
            catch { }
        }

        private static Form guideForm = null;

        /// 2026-10-25 Codex R11：非模态气泡生命周期闭环——
        /// ① 关闭并清空当前气泡（退出教程/重开/宿主销毁路径共用）；
        /// ② 气泡自带看门狗 Timer：宿主（G.UiForm）销毁/教程失活时自关，杜绝孤儿气泡；
        /// ③ 按钮回调校验创建时会话代次与步骤——旧气泡（ABA/重开后残留）不得推进新教程。
        internal static void CloseGuideWindow()
        {
            Form g = guideForm;
            guideForm = null;
            guideOpen = false;
            if (g != null && !g.IsDisposed) { try { g.Close(); } catch { } }
        }

        internal static void ShowGuide(string title, string body)
        {
            // 隔离/测试模式：ShowDialog 会独占消息循环，无 UI 线程的回归进程会整轮挂死。
            if (SuppressDialogs) { G.Log("（隔离模式：跳过教程引导窗「" + title + "」）"); return; }
            // 2026-10-24 用户定版：气泡改非模态——不再 ShowDialog 禁用同线程的二维码窗
            //（实测死锁：连接步气泡(模态) + 微博码窗(TopMost) 互相锁死）；且新 tip 顶替旧气泡，
            // 旧实现 guideOpen 跳过会让过期气泡一直挂着等"我知道了"。
            if (guideForm != null && !guideForm.IsDisposed) { try { guideForm.Close(); } catch { } }
            guideForm = null;
            guideOpen = true;
            ShowGuideCore(title, body);
        }

        private static void ShowGuideCore(string title, string body)
        {
            Form f = new Form();
            f.Text = title;
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.StartPosition = FormStartPosition.CenterScreen;
            f.TopMost = false;
            f.MinimizeBox = false; f.MaximizeBox = false;
            f.Font = new Font("Microsoft Sans Serif", 9.5f);
            // 🔴 高度按文本实测（用户截图：固定 136px 把最后一行裁掉）——不同步骤正文行数不同
            int textH = TextRenderer.MeasureText(body, f.Font, new Size(396, int.MaxValue), TextFormatFlags.WordBreak).Height;
            Label l = new Label();
            l.Text = body; l.Location = new Point(18, 14); l.Size = new Size(396, textH + 6);
            f.Controls.Add(l);
            int btnY = 14 + textH + 6 + 12;
            Button prev = new Button();
            prev.Text = "< 上一步"; prev.Size = new Size(96, 30); prev.Location = new Point(18, btnY);
            Button ok = new Button();
            ok.Text = "知道了"; ok.Size = new Size(96, 30); ok.Location = new Point(166, btnY);
            Button next = new Button();
            next.Text = "下一步 >"; next.Size = new Size(96, 30); next.Location = new Point(314, btnY);
            next.BackColor = MainForm.Accent; next.ForeColor = Color.White;
            f.ClientSize = new Size(430, btnY + 44);
            // R19（Codex 复现：旧气泡回调推进新代次）：旧无守卫处理器已移除——
            // 每个按钮只保留下方带代次/步骤校验的一条处理器，导航/GuideDismissed 前先核验。
            f.Controls.Add(prev); f.Controls.Add(ok); f.Controls.Add(next);
            G.StyleDarkDialog(f);
            // 非模态：气泡与二维码窗并存（用户可一边看指引一边扫码）；关闭时复位 guideOpen
            int genAt = TutorialGen;
            Step stepAt = step;
            prev.Click += delegate
            {
                bool stale = TutorialGen != genAt || step != stepAt;
                f.Close();
                if (!stale) StepSkip(-1);   // 旧气泡（ABA/重开后）不推进新教程
            };
            ok.Click += delegate
            {
                bool stale = TutorialGen != genAt || step != stepAt;
                f.Close();
                if (!stale) GuideDismissed();   // 🔴 关闭后即时检测：可推进自动走，不可走明确提示
            };
            next.Click += delegate
            {
                bool stale = TutorialGen != genAt || step != stepAt;
                f.Close();
                if (!stale) StepSkip(1);   // 跳过当前步骤（测试）
            };
            // 看门狗：宿主销毁/教程失活时自关（孤儿气泡杜绝——Codex R11 生命周期 2FAIL）
            bool exitingGuide = false;
            System.Windows.Forms.Timer watchdog = new System.Windows.Forms.Timer();
            watchdog.Interval = 500;
            watchdog.Start();
            watchdog.Tick += delegate
            {
                try
                {
                    MainForm mf = G.UiForm as MainForm;
                    if (!Active || guideForm != f || mf == null || mf.IsDisposed) { watchdog.Stop(); watchdog.Dispose(); if (!exitingGuide) { exitingGuide = true; f.Close(); } }
                }
                catch { }
            };
            f.FormClosed += delegate
            {
                guideOpen = false;
                if (guideForm == f) guideForm = null;
                try { watchdog.Stop(); watchdog.Dispose(); } catch { }
            };
            guideForm = f;
            f.Show();
            f.BringToFront();
            f.Activate();
        }

        // ================= 指引框「知道了」后的即时检测（用户需求） =================
        // 关闭指引框 ≠ 教程装死：当前步骤若已满足推进条件 → 自动触发下一步；
        // 未满足 → 明确提示"需要按指引做什么"（不再只有一行容易被忽略的日志）。
        internal static void GuideDismissed()
        {
            if (!Active) return;
            switch (step)
            {
                case Step.N_Qr:
                    // 2026-10-25 Codex R13：无二维码≠已登录——唯一推进证据=当前目标会话真实
                    // ONLINE（NapCat 直查 isLogin&&coreReady 或 DDBOT 日志 Bot online，与轮询
                    // 判据同源）。旧启发式"进程在跑+cache 无 PNG"会把"还没出码/码路径另设/
                    // 缓存清理/明确 OFFLINE"全误判成已登录（独立复现 1FAIL）。
                    if (NapCatApi.OnlineAny())
                    {
                        G.Log("教程：机器人QQ已真实登录成功（" + (NapCatApi.Available ? "NapCat 直查 phase=" + NapCatApi.Phase : "DDBOT 日志 Bot online") + "）——继续下一步");
                        QrLoginDone();
                    }
                    else G.Log("教程：NapCat 进程在运行但尚未确认登录（等待扫码/已扫码待确认）——完成扫码后自动继续");
                    break;
                case Step.Connect:
                    // 连接配置已写入（本步按钮点过）→ 自动再触发一次连接（幂等）以拉起 DDBOT
                    G.Log("教程：正在执行【连接到 DDBOT】（写入配置并拉起组件）…");
                    try
                    {
                        ConfigForm cf = ConfigForm.Instance;
                        Control btn = cf != null && cf.ctrls.ContainsKey("ApplyWsBtn") ? cf.ctrls["ApplyWsBtn"] : null;
                        if (btn != null) ((Button)btn).PerformClick();
                    }
                    catch { }
                    break;
                case Step.Owner:
                    // R36-FAIL1（Codex 独立复现）：Owner 分支必须走统一子状态机——
                    // 直接 ShowOwnerDialog 会绕过 ownerPhase 守卫（未重启/未连接就认主）。
                    // R37-FAIL1（Codex 独立复现）：进入 phase1 的**所有**入口都必须初始化
                    // ownerCredAt——否则 PollTick 因 ownerBiliOk 已 true 永远跳过凭据时刻
                    // 初始化，PostScanRestartSatisfied 拒绝 MinValue → 正确的新实例也永远
                    // 不被承认。此处共用初始化（取 application.yaml 实际落盘时刻），不填当前时间。
                    if (BiliCredPresent())
                    {
                        if (ownerPhase == 0)
                        {
                            ownerBiliOk = true; ownerPhase = 1;
                            try
                            {
                                ownerCredAt = File.GetLastWriteTime(BotConfig.YamlPath());
                                G.Log("教程：检测到 B 站凭据已写入 application.yaml（落盘时刻 " +
                                    ownerCredAt.ToString("HH:mm:ss") + "）——进入扫码后重启 DDBOT 子阶段");
                            }
                            catch
                            {
                                ownerCredAt = DateTime.Now;
                                G.Log("教程：检测到 B 站凭据已写入 application.yaml——进入扫码后重启 DDBOT 子阶段");
                            }
                        }
                    }
                    if (ownerPhase == 3 && !ownerDialogShown && !ownerDismissed)
                    {
                        ownerDialogShown = true;
                        ShowOwnerDialog();
                    }
                    else ApplyStepNoNav();   // 按 ownerPhase 重施当前子阶段指引
                    break;
                default:
                    break;   // 其余步骤无"即时可判"条件，留给轮询
            }
        }

        // 「检查更新」点击（教程模式：气泡切等待文案，避免用户以为没点到而重复点击）
        public static void NotifyCheckClicked()
        {
            if (step != Step.N_Check) return;
            chkWaitSince = DateTime.Now;      // 🔴 停滞计时起点=点击时刻（非进入步骤）
            StepTip("正在检查更新，请稍候…（通常 20~60 秒，超时会提示重试）");
        }

        // N_Qr 步骤引导（🔴 旧实现只有一行日志：遮罩收起后界面零提示 + 拦截器锁死导航，
        // 用户以为教程挂了——实测连点 20 次侧栏全被拦）。现三件套：
        // ① NapCat 未运行 → 教程代为启动（与主页【重启 NapCat】同链路，带 QQ 号快速登录）
        // ② 一次性说明框讲清"自动启动→自动弹二维码→手机 QQ 扫码→勾快速登录"
        // ③ 本步骤不锁任何点击（BlockFilter 对 N_Qr/Owner 全放行）——用户需自由导航
        private static void GuideNapQr()
        {
            bool napRun = false;
            try { napRun = System.Diagnostics.Process.GetProcessesByName("NapCatWinBootMain").Length > 0; } catch { }
            MainForm mf = G.UiForm as MainForm;
            if (!napRun && mf != null && !mf.IsDisposed)
            {
                // R03：先确认安装目录/启动文件存在。缺失时空启动只会反复失败并弹连接错误，
                // 必须留在本步、只提示一次，等用户装好（回到第 4 步）再继续。
                string napDir = G.CfgGet("NapCatDir");
                bool hasLauncher = false;
                try
                {
                    hasLauncher = (!string.IsNullOrEmpty(napDir) && File.Exists(Path.Combine(napDir, "NapCatWinBootMain.exe")))
                        || Util.GetNapCatLauncherCmds().Count > 0;
                }
                catch { hasLauncher = false; }
                if (!hasLauncher)
                {
                    if (!napMissingWarned)
                    {
                        napMissingWarned = true;
                        G.Log("当前找不到napcat，请安装napcat或者根据新手教程引导安装");
                        Dlg("当前找不到 NapCat。\r\n\r\n请先安装 NapCat（回到第 4 步），或按新手教程引导安装；装好后再点【下一步】。",
                            "未找到 NapCat", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                }
                else
                {
                    G.Log("教程：正在为你启动 NapCat…（启动后会自动弹出二维码）");
                    try { mf.RestartNapCatSafe(); }
                    catch (Exception ex) { G.Log("教程：自动启动 NapCat 失败（" + Util.L10N(ex.Message) + "）——请到主页点【重启 NapCat】手动启动"); }
                }
            }
            else G.Log("教程：NapCat 已在运行，等待扫码/登录（二维码会自动弹出）…");
            if (!napQrGuideShown)
            {
                napQrGuideShown = true;   // 🔴 先置位再弹框（模态循环里 poll 继续 tick，防重入）
                // 🔴 小窗带 ◀▶ 跳步（测试便利）：知道了=关闭等自动检测；下一步=跳过 QQ 扫码检测
                ShowGuide(
                    "新手教程",
                    "第 5 步：扫码登录机器人QQ\r\n\r\n" +
                    "教程已自动为你启动 NapCat（若没启动，到主页点【重启 NapCat】即可）。\r\n" +
                    "NapCat 启动后会自动弹出登录二维码，用手机QQ扫码登录机器人QQ。\r\n" +
                    "小提示：扫码时在手机上勾选「快速登录」，以后就不用每次扫码了。\r\n" +
                    "NapCat 窗口出现【连接失败/拒绝】提示属正常——DDBOT 尚未启动，教程检测到登录成功后会立即启动它。\r\n\r\n" +
                    "教程会自动检测扫码结果——成功后自动进入下一步（连接配置并打开 DDBOT）。");
            }
        }

        // N_Qr 登录成功统一收尾：关 NapCat 登录码窗口（NotifySuccess 显示✔并自关）→
        // 进 Connect（气泡先指引第 6 步）→ 1.5s 后教程自动点【连接到 DDBOT】——
        // 连接写入成功会自动重启 NapCat 并**启动 DDBOT**（用户实测痛点：登录了 DDBOT 不起来）
        /// 教程是否已经代点过【连接到 DDBOT】（诊断/回归断言用）
        internal static bool ConnectAutoClicked = false;

        /// 本次登录会话的号码是否已成功持久化（掉线/切号时由 MainForm 复位）
        internal static bool NapIdentityPersisted = false;


        /// 机器人QQ身份是否已可用：已落盘或配置里本来就有号码。
        /// 身份没落盘就重启，NapCat 会以空账号启动 → 教程又要求扫码（用户实测）。
        internal static bool IdentityReady()
        {
            // R32：只认"本次登录会话已成功持久化"。配置里遗留的旧号不能当作就绪，
            // 否则换号/旧盘值会带着错误账号重启（审查 B1）。
            if (NapIdentityPersisted) return true;
            MainForm mf = G.UiForm as MainForm;
            return mf != null && mf.NapQqFilled;
        }

        private static void QrLoginDone()
        {
            try
            {
                MainForm mf = G.UiForm as MainForm;
                if (mf != null && mf.napQrPop != null && !mf.napQrPop.IsDisposed) mf.napQrPop.NotifySuccess();
            }
            catch { }
            EnterStep(Step.Connect);
            WaitIdentityThenConnect(0);
        }

        /// 有界等待身份落盘后再代点连接：每 500ms 检查一次，最多 40 次（20s）；
        /// 超时不重启、不要求重扫，保留"已登录"提示并留待用户手动点连接。
        internal static void WaitIdentityThenConnect(int attempt)
        {
            WaitIdentityThenConnect(attempt, TutorialGen);
        }

        internal static void WaitIdentityThenConnect(int attempt, int gen)
        {
            if (gen != TutorialGen) return;          // 旧代次：本轮教程已结束或已重开
            if (!Active || step != Step.Connect) return;
            if (IdentityReady())
            {
                AutoClickConnect();
                return;
            }
            if (attempt >= 40)
            {
                G.Log("教程：已登录但 20s 内未取到机器人QQ号——不重启组件、不要求重扫，请在设置页确认后手动点【连接到 DDBOT】");
                return;
            }
            var t = new Timer { Interval = 500 };
            t.Tick += delegate
            {
                t.Stop(); t.Dispose();
                WaitIdentityThenConnect(attempt + 1, gen);
            };
            t.Start();
        }

        private static void AutoClickConnect()
        {
            try
            {
                ConfigForm cf = ConfigForm.Instance;
                if (cf == null || cf.IsDisposed || !Active || step != Step.Connect) return;
                Control btn = cf.ctrls.ContainsKey("ApplyWsBtn") ? cf.ctrls["ApplyWsBtn"] : null;
                if (btn == null) return;
                ConnectAutoClicked = true;
                ((Button)btn).PerformClick();   // 教程代点：连接写入+重启组件+启动 DDBOT
                G.Log("教程：机器人QQ号已就绪，已自动执行【连接到 DDBOT】（写入配置并拉起组件）");
            }
            catch { }
        }

        // 「重新检测路径」点击（教程模式：判定成功/失败）
        public static void NotifyDetect()
        {
            if (step != Step.V_Detect) return;
            try
            {
                string dd = G.CfgGet("DDBotDir"), nap = G.CfgGet("NapCatDir");
                bool ok = !string.IsNullOrEmpty(dd) && Directory.Exists(dd)
                       && !string.IsNullOrEmpty(nap) && Directory.Exists(nap)
                       && Util.GetDDBotExe(dd) != null;
                if (!ok)
                {
                    G.Log("教程：路径检测未通过（DDBOT/NapCat 未找到），请先打开它们的程序再点按钮");
                    ApplyStep();   // 重新遮罩提示
                    return;
                }
                // 成功：按用户定版关闭 DDBOT 与 NapCat 的程序（随后由教程引导重连、重启接管）
                // R9：只关闭**配置安装目录下确知归属**的实例（目录/exe/命令行/进程身份四重核验，
                // 正常关闭优先、超时且仍属同一实例才强杀）。另一套安装、个人QQ、无法确认归属的
                // 进程一律不碰——旧实现全局按名 Kill DDBOT + 杀所有 NapCatWinBootMain + 杀所有
                // 启动窗，两套安装并存时必误杀（R9 发布阻断，AUTO-R9E-001 复现）。
                // R10 原生验收（20261024）：停止移入后台——同步执行在慢关窗实例上阻塞 UI
                // ≥3 秒/实例（AUTO-R9S-013 实测 3591ms）。单飞 + 会话代次（Codex 审查）：
                // 重复点击不排队第二组停止；进入/离开步骤、显式退出（ExitTutorial/EnterStep 各自
                // 自增 TutorialGen）作废在途检测——已开始的停止不可回滚，但不再派发后续组件停止，
                // 完成回调过期不推进/不重开/不写 flag。UI 宿主销毁绝不经 fallback 改真实教程状态
                // （真正无窗回归走显式 DetectCompletionForTest 隔离路径，生产恒 false）。
                if (System.Threading.Interlocked.CompareExchange(ref DetectBusy, 1, 0) != 0)
                {
                    G.Log("教程：正在执行路径检测（含后台停止旧实例），请稍候");
                    // 重新遮罩是 UI 动作：无存活 UI 宿主（回归）时跳过——ApplyStepCore 的兜底会
                    // ShowConfig 构造整套配置窗（实测阻塞 ~24s/挂死），生产恒有主窗不受影响
                    if (G.UiForm != null) ApplyStep();
                    return;
                }
                int detectGen = TutorialGen;
                G.Log("教程：路径检测成功，正在后台关闭本目录旧程序（归属确认停止）...");
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        if (TutorialGen != detectGen) { G.Log("教程：检测会话已作废，不再派发组件停止"); return; }
                        Util.StopReport r1 = Util.StopOwnedDDBot(dd);
                        if (TutorialGen != detectGen)
                        { G.Log("教程：检测会话已作废，不再派发后续组件停止（已开始的停止不可回滚）"); return; }
                        Util.StopReport r2 = Util.StopOwnedNapCat(nap);
                        if (TutorialGen != detectGen) { G.Log("教程：检测会话已作废，放弃完成回调"); return; }
                        int stopped = r1.Stopped + r2.Stopped, skipped = r1.Skipped + r2.Skipped;
                        G.Log("教程：已关闭旧程序（归属确认停止 " + stopped +
                               " 个，跳过 " + skipped + " 个无法确认归属的进程），进入连接配置");
                        AdvanceDetectCompleted(detectGen);
                    }
                    finally { System.Threading.Interlocked.Exchange(ref DetectBusy, 0); }
                });
            }
            catch { }
        }

        /// 路径检测完成回调（后台线程）：仅当仍是同次会话（代次一致且仍在 V_Detect）才推进
        /// Connect。有存活 UI 宿主 → BeginInvoke 回 UI 线程（派发前再校验一次）；宿主已销毁或
        /// BeginInvoke 失败一律放弃（不复活教程）；显式隔离路径仅服务真正无窗的回归。
        private static void AdvanceDetectCompleted(int detectGen)
        {
            if (TutorialGen != detectGen || step != Step.V_Detect)
            { G.Log("教程：检测完成回调已过期（会话代次不符），不推进"); return; }
            MainForm mf = G.UiForm as MainForm;
            if (mf != null && !mf.IsDisposed)
            {
                try
                {
                    mf.BeginInvoke((MethodInvoker)delegate
                    {
                        if (TutorialGen != detectGen || step != Step.V_Detect) return;   // 派发期间再校验
                        EnterStep(Step.Connect);
                    });
                }
                catch { G.Log("教程：UI 宿主正在关闭，放弃本次检测完成回调（不推进）"); }
                return;
            }
            if (DetectCompletionForTest) { EnterStep(Step.Connect); return; }   // 显式隔离路径（仅无窗回归）
            G.Log("教程：UI 宿主已关闭，放弃本次检测完成回调（不推进）");
        }

        // ================= 认主弹窗（B 站码消失=扫码成功）=================
        static void ShowOwnerDialog()
        {
            if (ownerDialogOpen) return;
            ownerDialogOpen = true;
            EnterModal();
            try { ShowOwnerDialogCore(); }
            finally { ownerDialogOpen = false; ExitModal(); }
        }

        static void ShowOwnerDialogCore()
        {
            bool copied = false;
            try { Clipboard.SetText("/whosyourdaddy"); copied = true; } catch { }
            // 🔴 只有用户点【我已完成认主】才结束教程（计划②）：关 X/Alt+F4 = "稍后再说"——
            // 教程留在 Owner 步等待（出码重启/凭据变化可再次弹出），绝不误标完成
            if (SuppressDialogs)
            {
                // 隔离/回归：不弹模态，只记录（生产恒 false）
                G.Log("（隔离模式：跳过认主窗，按未确认处理）");
                ownerDismissed = true;
                return;
            }
            bool ownerConfirmed = false;
            using (Form f = new Form())
            {
                f.Text = "新手教程 - 认主";
                f.ClientSize = new Size(430, 230);
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.StartPosition = FormStartPosition.CenterScreen;
                f.TopMost = false;
                f.MinimizeBox = false; f.MaximizeBox = false;
                f.Shown += delegate { try { f.BringToFront(); f.Activate(); } catch { } };
                f.Font = new Font("Microsoft Sans Serif", 9.5f);
                Label l = new Label();
                l.Text = "B 站登录与连接配置都已完成（DDBOT 已按本次登录重启过）。\r\n使用 QQ 大号私聊机器人发送：\r\n\r\n    /whosyourdaddy\r\n\r\n" +
                    (copied ? "指令已复制。收到机器人确认后，再点完成。" : "复制失败，请手动输入。收到机器人确认后，再点完成。");
                l.Location = new Point(18, 14); l.Size = new Size(400, 120);
                f.Controls.Add(l);
                Button copy = new Button();
                copy.Text = "复制指令"; copy.Size = new Size(130, 34); copy.Location = new Point(60, 160);
                Button done = new Button();
                done.Text = "我已完成认主"; done.Size = new Size(150, 34); done.Location = new Point(230, 160);
                done.BackColor = MainForm.Accent;
                copy.Click += delegate { try { Clipboard.SetText("/whosyourdaddy"); } catch { } };
                done.Click += delegate { ownerConfirmed = true; f.Close(); };
                f.Controls.Add(copy); f.Controls.Add(done);
                G.StyleDarkDialog(f);
                f.ShowDialog();
            }
            if (!ownerConfirmed)
            {
                ownerDismissed = true;   // 不再自动弹（码重新出现/凭据从无到有会重置为可再弹）
                G.Log("教程：认主尚未确认；准备好后点主页【新手教程】继续认主");
                return;
            }
            // 完成教程：展示 B 站用法（R12：两个自动拉起开关放在这个最终指令窗，而不是认主窗）
            SubsPage.ShowCmd("B 站订阅用法",
                new string[] { "/bili b站主页链接或UID", "/bili all on|off", "/bili list", "/bili unfollow", "/bili watch" },
                "订阅后 DDBOT 会用配置的 B 站账号自动关注该 UP 主（等同于账号凭证，务必用小号）。\r\n其他平台订阅的用法见 设置→机器人订阅→平台订阅。",
                delegate(Form d) { AttachAutoPullSwitches(d); });
            Finish("教程完成！DDBOT 已就绪。");
        }

        // R12：切换一个自动拉起开关。返回 true 表示已成功落盘；
        // 失败时回滚内存值并返回 false（调用方负责提示），保证显示与实际一致。
        internal static bool ToggleAutoPull(string key, out string newValue)
        {
            newValue = G.CfgGet(key);
            if (key != "NapCatAutoRestart" && key != "DDBotAutoPull") return false;
            string old = G.CfgGet(key);
            string nv = old == "1" ? "0" : "1";
            G.CfgSet(key, nv);
            if (!Util.SaveCfg())
            {
                G.CfgSet(key, old ?? "0");   // 回滚，避免显示与实际不一致
                newValue = old ?? "0";
                G.Log(AutoPullLabel(key) + "保存失败，已回滚为原值（请检查配置文件是否可写）");
                return false;
            }
            newValue = nv;
            G.Log(AutoPullLabel(key) + "已设为" + (nv == "1" ? "开" : "关"));
            return true;
        }

        internal static string AutoPullLabel(string key)
        {
            return key == "NapCatAutoRestart" ? "NapCat自动拉起" : "DDBOT自动拉起";
        }

        internal static string AutoPullStateText(string key)
        {
            return AutoPullLabel(key) + "：" + (G.CfgGet(key) == "1" ? "开" : "关");
        }

        /// R12：把两个自动拉起开关挂到最终指令窗底部。新装默认两个关，
        /// 老用户 ini 里的显式值原样显示，不做任何自动置位。
        internal static void AttachAutoPullSwitches(Form d)
        {
            if (d == null) return;
            d.ClientSize = new Size(d.ClientSize.Width, d.ClientSize.Height + 42);
            Button nap = new Button();
            nap.Name = "NapCatAutoSwitch";
            nap.Size = new Size(236, 28); nap.Location = new Point(12, d.ClientSize.Height - 36);
            Button dd = new Button();
            dd.Name = "DDBotAutoSwitch";
            dd.Size = new Size(236, 28); dd.Location = new Point(260, d.ClientSize.Height - 36);
            Action sync = delegate
            {
                nap.Text = AutoPullStateText("NapCatAutoRestart");
                dd.Text = AutoPullStateText("DDBotAutoPull");
            };
            nap.Click += delegate
            {
                string nv;
                if (!ToggleAutoPull("NapCatAutoRestart", out nv))
                    Dlg("NapCat自动拉起保存失败：配置文件不可写。\r\n已恢复原值，请检查文件权限后重试。",
                        "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                sync();
            };
            dd.Click += delegate
            {
                string nv;
                if (!ToggleAutoPull("DDBotAutoPull", out nv))
                    Dlg("DDBOT自动拉起保存失败：配置文件不可写。\r\n已恢复原值，请检查文件权限后重试。",
                        "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                sync();
            };
            sync();
            d.Controls.Add(nap); d.Controls.Add(dd);
        }

        // B 站扫码是否已启用（用户在订阅页点过【配置】→ ShowBili 写入 bilibili.qrlogin=true）
        static bool BiliQrLoginEnabled()
        {
            try
            {
                Dictionary<string, string> sec = BotConfig.GetSection("bilibili");
                string v;
                sec.TryGetValue("qrlogin", out v);
                return v != null && v.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        // B 站登录证据①：application.yaml 的 bilibili 段 SESSDATA+bili_jct 都非空
        //（上游扫码成功必写 yaml；GetSection 缺段/缺键返回空 map——都算未配置）
        /// 扫码后重启是否已完成：存在"在凭据写入之后才启动"的 DDBOT 实例
        /// R35：判定某实例是否构成"扫码后重启"的证据（纯函数，便于精确负例）
        internal static bool IsPostScanInstance(string cfgDir, string exePath, DateTime startedAt, DateTime credAt)
        {
            if (string.IsNullOrEmpty(cfgDir) || string.IsNullOrEmpty(exePath)) return false;
            if (credAt == DateTime.MinValue) return false;
            if (!Migration.Under(cfgDir, exePath)) return false;   // 同名别的目录不算
            return startedAt > credAt;                              // 扫码前启动的不算
        }

        /// 测试注入：返回"扫码后新实例是否已出现"；null = 走真实进程枚举（生产恒 null）
        internal static Func<bool> PostScanInstanceProbe = null;

        internal static bool PostScanRestartSatisfied()
        {
            try
            {
                if (PostScanInstanceProbe != null) return PostScanInstanceProbe();
                if (ownerCredAt == DateTime.MinValue) return false;
                string dir = G.CfgGet("DDBotDir");
                if (string.IsNullOrEmpty(dir)) return false;
                foreach (System.Diagnostics.Process p in System.Diagnostics.Process.GetProcessesByName(G.DDBotExeName))
                {
                    try
                    {
                        string exe = p.MainModule != null ? p.MainModule.FileName : null;
                        if (IsPostScanInstance(dir, exe, p.StartTime, ownerCredAt)) return true;
                    }
                    catch { }
                }
            }
            catch { }
            return false;
        }

        /// R35：当前是否处于"B 站扫码后的再连接"子阶段（连接按钮要据此不走重扫链路）
        internal static bool IsPostBiliReconnect { get { return Active && step == Step.Owner && ownerPhase == 2; } }

        /// 连接成功后只在正确阶段推进（供 NotifyConnect 早返回判断）
        internal static bool ConsumePostBiliConnect()
        {
            if (!IsPostBiliReconnect) return false;
            ownerConnectOk = true;
            return true;
        }

        /// 已在正确页时只重施气泡（P0 纪律：不再导航，避免递归/抢页）
        internal static void ReapplyConnectOverlay()
        {
            try
            {
                ConfigForm f = ConfigForm.Instance;
                if (f == null || f.IsDisposed) return;
                f.ShowOverlay("ApplyWsBtn", "第 6 步：请手动点【连接到 DDBOT】写入连接配置（教程不会替你点）");
            }
            catch { }
        }

        /// 等用户点连接：导航到机器人订阅页并高亮按钮，绝不代点
        internal static void ShowConnectWaitOverlay()
        {
            try
            {
                MainForm mf = G.UiForm as MainForm;
                if (mf != null && !mf.IsDisposed) mf.OpenSettingsPage("机器人订阅");
                ConfigForm f = ConfigForm.Instance;
                if (f != null && !f.IsDisposed)
                {
                    f.SelectTab("机器人订阅");
                    f.ShowOverlay("ApplyWsBtn", "第 6 步：请手动点【连接到 DDBOT】写入连接配置（教程不会替你点）");
                }
            }
            catch { }
        }

        static bool BiliCredPresent()
        {
            try
            {
                Dictionary<string, string> sec = BotConfig.GetSection("bilibili");
                string sd, jc;
                sec.TryGetValue("SESSDATA", out sd);
                sec.TryGetValue("bili_jct", out jc);
                return BotConfig.HasCredentialValue(sd) && BotConfig.HasCredentialValue(jc);
            }
            catch { return false; }
        }

        public static void ResumeOrRestart()
        {
            if (step == Step.Owner && ownerDismissed)
            {
                ownerDismissed = false;
                ownerDialogShown = false;
                if (BiliCredPresent()) { ownerBiliOk = true; ownerDialogShown = true; ShowOwnerDialog(); }
                else { ownerBiliOk = false; ownerTipShown = false; ApplyStep(); }
            }
            else Restart();
        }

        static void Finish(string msg)
        {
            step = Step.Done;
            SaveStepFlag(Step.Done);   // R07：正常完成 → flag=0
            SyncExitButton(false);
            try
            {
                ConfigForm f = ConfigForm.Instance;
                if (f != null && !f.IsDisposed) f.HideOverlay();
            }
            catch { }
            if (poll != null) { poll.Stop(); poll.Dispose(); poll = null; }
            RemoveFilter();
            chkWaitSince = null;
            G.CfgSet("Onboarded", "1");
            Util.SaveCfg();
            if (!string.IsNullOrEmpty(msg)) Dlg(msg, "新手教程", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
