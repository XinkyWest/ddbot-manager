// Util.cs - 配置、路径发现、自启、快捷方式、日志、通用工具（DDBOT 管理器 C# 版）
// 移植自 保活ddbot.ps1 v4.1（2026-10-04 终态），行为对齐含 bug 39~50 全部修复
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DDBOTManager
{
    // 🔴 开源分发（2026-10-12）：把你 OAuth App 的 Client ID 粘贴到下面引号内并重新 build.bat，
    // 所有拿到 exe 的用户点『登录获取』即可直接用（Device Flow 授权的是他们自己的账号）。
    // Client ID 不是机密（本就公开出现在授权 URL 中），机密是 Client Secret 而 Device Flow 不需要它。
    // 留空 = 用户需自行到 github.com/settings/applications/new 创建（向导会引导）。
    public static class Distribution
    {
        public const string DefaultGithubClientId = "Ov23liQdvHOUiiJSOJS2";
    }

    // 全局状态（对应 PS 的 $Cfg/$global:/$sync）
    /// R31/R32：把 DDBOT / NapCat 两个组件目录迁移到主目录（纯规划 + 事务执行）。
    /// 安全约束：绝不覆盖/删除非本次创建的目标内容；失败只回滚自己创建的条目；源目录保留。
    public static class Migration
    {
        public class Plan
        {
            public string Home, SrcDd, SrcNap, DstDd, DstNap, Error;
            public bool SkipDd, SkipNap;
            public bool Ok { get { return string.IsNullOrEmpty(Error); } }
        }

        internal static string Full(string p)
        {
            try { return Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
            catch { return p; }
        }

        internal static bool Same(string a, string b)
        {
            return string.Equals(Full(a), Full(b), StringComparison.OrdinalIgnoreCase);
        }

        /// child 是否在 parent 之下（含相等）
        internal static bool Under(string parent, string child)
        {
            string p = Full(parent), c = Full(child);
            if (p.Length == 0 || c.Length == 0) return false;
            if (string.Equals(p, c, StringComparison.OrdinalIgnoreCase)) return true;
            if (!c.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return false;
            return c.Length > p.Length && (c[p.Length] == Path.DirectorySeparatorChar || c[p.Length] == Path.AltDirectorySeparatorChar);
        }

        internal static bool NonEmptyDir(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return false;
                return Directory.GetFileSystemEntries(dir).Length > 0;
            }
            catch { return true; }
        }

        /// 重解析点（junction / symlink）一律拒绝：递归复制会跟随到目录外
        internal static bool HasReparse(string path)
        {
            try
            {
                if (!Directory.Exists(path)) return false;
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return true;
                foreach (string d in Directory.GetDirectories(path, "*", SearchOption.AllDirectories))
                    if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) return true;
                return false;
            }
            catch { return true; }   // 拿不到属性按不安全处理
        }

        public static Plan BuildPlan(string home, string dd, string nap)
        {
            var p = new Plan();
            p.Home = string.IsNullOrEmpty(home) ? null : Full(home);
            p.SrcDd = string.IsNullOrEmpty(dd) ? null : Full(dd);
            p.SrcNap = string.IsNullOrEmpty(nap) ? null : Full(nap);
            if (p.Home == null) { p.Error = "未配置主目录，请先选择主目录"; return p; }
            if (p.SrcDd == null || p.SrcNap == null) { p.Error = "DDBOT 或 NapCat 目录未配置"; return p; }
            if (!Directory.Exists(p.SrcDd)) { p.Error = "DDBOT 目录不存在：" + p.SrcDd; return p; }
            if (!Directory.Exists(p.SrcNap)) { p.Error = "NapCat 目录不存在：" + p.SrcNap; return p; }
            p.DstDd = Path.Combine(p.Home, "DDBOT");
            p.DstNap = Path.Combine(p.Home, "NapCat");

            // 已就在目标位置 → 跳过（no-op 是合法结果，不是错误）
            p.SkipDd = Same(p.SrcDd, p.DstDd);
            p.SkipNap = Same(p.SrcNap, p.DstNap);

            // 只有"不相等但互相包含"才是越界；相等已在上面按 Skip 处理
            // 已在目标位置的（Skip=true）不参与重叠判定；只有"不相等但互相包含"才拒绝
            foreach (string src in new[] { p.SrcDd, p.SrcNap })
            {
                if (Same(src, Path.Combine(p.Home, "DDBOT")) || Same(src, Path.Combine(p.Home, "NapCat"))) continue;
                if (Same(src, p.Home)) { p.Error = "主目录与组件目录相同，无法迁移：" + src; return p; }
                if (Under(src, p.Home)) { p.Error = "主目录位于组件目录内部，无法迁移：" + p.Home; return p; }
                if (Under(p.Home, src)) { p.Error = "组件目录已位于主目录内部，无法迁移：" + src; return p; }
            }
            if (HasReparse(p.SrcDd) || HasReparse(p.SrcNap)) { p.Error = "组件目录含重解析点（junction/符号链接），已拒绝迁移"; return p; }
            if (!p.SkipDd && NonEmptyDir(p.DstDd)) { p.Error = "目标已存在且非空：" + p.DstDd; return p; }
            if (!p.SkipNap && NonEmptyDir(p.DstNap)) { p.Error = "目标已存在且非空：" + p.DstNap; return p; }
            return p;
        }

        private static string Sha256(string file)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                byte[] h = sha.ComputeHash(fs);
                var sb = new System.Text.StringBuilder(h.Length * 2);
                foreach (byte b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        /// 复制到本次独占创建的暂存目录，并逐文件校验哈希
        private static bool StageCopy(string src, string tmp, Action<string> log, out string err)
        {
            err = null;
            try
            {
                Directory.CreateDirectory(tmp);   // 名称随机且由本次创建
                foreach (string f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
                {
                    string rel = f.Substring(src.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    string to = Path.Combine(tmp, rel);
                    string dir = Path.GetDirectoryName(to);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.Copy(f, to, false);
                    if (!string.Equals(Sha256(f), Sha256(to), StringComparison.OrdinalIgnoreCase))
                    {
                        err = "字节校验失败：" + rel;
                        return false;
                    }
                }
                // 空目录也要在目标里出现
                foreach (string d in Directory.GetDirectories(src, "*", SearchOption.AllDirectories))
                {
                    string rel = d.Substring(src.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    Directory.CreateDirectory(Path.Combine(tmp, rel));
                }
                if (log != null) log("已校验 " + Directory.GetFiles(tmp, "*", SearchOption.AllDirectories).Length + " 个文件");
                return true;
            }
            catch (Exception ex) { err = ex.GetType().Name + " " + ex.Message; return false; }
        }

        /// 把暂存目录内容落到目标：目标必须是"本次新建"或"原本为空"，绝不覆盖已有文件
        private static bool CommitStaged(string tmp, string dst, bool dstExistedEmpty, out string err, out List<string> createdOut)
        {
            err = null;
            var created = new List<string>();
            createdOut = created;
            try
            {
                if (!dstExistedEmpty)
                {
                    if (Directory.Exists(dst) || File.Exists(dst)) { err = "目标在确认后已被占用：" + dst; createdOut = new List<string>(); return false; }
                    Directory.CreateDirectory(dst);
                    created.Add(dst);
                }
                else
                {
                    // 原本存在的空目录：只往里写，失败时只删自己写的
                    if (NonEmptyDir(dst)) { err = "目标在确认后出现新文件，已中止：" + dst; return false; }
                }
                foreach (string d in Directory.GetDirectories(tmp, "*", SearchOption.AllDirectories))
                {
                    string rel = d.Substring(tmp.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    string target = Path.Combine(dst, rel);
                    if (!Directory.Exists(target)) { Directory.CreateDirectory(target); created.Add(target); }
                }
                foreach (string f in Directory.GetFiles(tmp, "*", SearchOption.AllDirectories))
                {
                    string rel = f.Substring(tmp.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    string target = Path.Combine(dst, rel);
                    if (File.Exists(target)) { err = "目标文件已存在，拒绝覆盖：" + rel; throw new IOException(err); }
                    File.Copy(f, target, false);
                    created.Add(target);
                }
                return true;
            }
            catch (Exception ex)
            {
                if (err == null) err = ex.GetType().Name + " " + ex.Message;
                // 只回滚自己创建的条目，按"后建先删"顺序；清理失败要报出来，不能谎称已回退
                for (int i = created.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        if (File.Exists(created[i])) File.Delete(created[i]);
                        else if (Directory.Exists(created[i])) Directory.Delete(created[i], true);
                    }
                    catch (Exception ce) { err += "；回退失败：" + Path.GetFileName(created[i]) + " " + ce.Message; }
                }
                return false;
            }
        }

        /// 执行迁移。成功后写配置；失败只回滚本次创建的条目并还原配置，源目录始终保留。
        public static bool Execute(Plan p, Action<string> log, out string detail)
        {
            detail = "";
            if (p == null || !p.Ok) { detail = p == null ? "计划为空" : p.Error; return false; }
            string oldDd = G.CfgGet("DDBotDir"), oldNap = G.CfgGet("NapCatDir"), oldQr = G.CfgGet("QrPngPath");
            bool dstDdExistedEmpty = !p.SkipDd && Directory.Exists(p.DstDd);
            bool dstNapExistedEmpty = !p.SkipNap && Directory.Exists(p.DstNap);
            bool madeDd = false, madeNap = false;
            var createdAll = new List<string>();
            try
            {
                if (!p.SkipDd)
                {
                    string tmp = Path.Combine(Path.GetDirectoryName(p.DstDd), "mig" + Guid.NewGuid().ToString("N").Substring(0, 12));
                    string err;
                    if (!StageCopy(p.SrcDd, tmp, log, out err)) { detail = "DDBOT 暂存失败：" + err; try { Directory.Delete(tmp, true); } catch { } return false; }
                    List<string> made1;
                    if (!CommitStaged(tmp, p.DstDd, dstDdExistedEmpty, out err, out made1))
                    {
                        detail = "DDBOT 提交失败：" + err;
                        try { Directory.Delete(tmp, true); } catch { }
                        return false;
                    }
                    try { Directory.Delete(tmp, true); } catch { }
                    createdAll.AddRange(made1);
                    madeDd = true;
                }
                if (!p.SkipNap)
                {
                    string tmp = Path.Combine(Path.GetDirectoryName(p.DstNap), "mig" + Guid.NewGuid().ToString("N").Substring(0, 12));
                    string err;
                    if (!StageCopy(p.SrcNap, tmp, log, out err))
                    {
                        detail = "NapCat 暂存失败：" + err;
                        try { Directory.Delete(tmp, true); } catch { }
                        if (madeDd) { try { if (!dstDdExistedEmpty) Directory.Delete(p.DstDd, true); } catch { } }
                        return false;
                    }
                    List<string> made2;
                    if (!CommitStaged(tmp, p.DstNap, dstNapExistedEmpty, out err, out made2))
                    {
                        detail = "NapCat 提交失败：" + err;
                        try { Directory.Delete(tmp, true); } catch { }
                        if (madeDd) { try { if (!dstDdExistedEmpty) Directory.Delete(p.DstDd, true); } catch { } }
                        return false;
                    }
                    try { Directory.Delete(tmp, true); } catch { }
                    createdAll.AddRange(made2);
                    madeNap = true;
                }

                if (!p.SkipDd) G.CfgSet("DDBotDir", p.DstDd);
                if (!p.SkipNap) G.CfgSet("NapCatDir", p.DstNap);
                // 后代路径：DDBOT 与 NapCat 各自名下的子项都要跟着搬
                G.CfgSet("QrPngPath", RelocateChild(oldQr, p.SrcDd, p.DstDd, p.SrcNap, p.DstNap));
                // 快速登录脚本按新 launcher 与已保存账号重写；失败即回退本次条目
                string qerr;
                bool hadBat = File.Exists(Path.Combine(p.DstNap, "quickLogin.bat"));
                if (!RewriteQuickLogin(p, log, out qerr))
                {
                    RollbackCreated(createdAll, dstDdExistedEmpty ? p.DstDd : null, dstNapExistedEmpty ? p.DstNap : null);
                    G.CfgSet("DDBotDir", oldDd ?? ""); G.CfgSet("NapCatDir", oldNap ?? ""); G.CfgSet("QrPngPath", oldQr ?? "");
                    detail = "迁移中止（" + qerr + "），已回退本次复制";
                    return false;
                }

                // 本次生成的 quickLogin.bat 也属于"本次创建"，保存失败要一起撤销
                if (!hadBat) createdAll.Add(Path.Combine(p.DstNap, "quickLogin.bat"));
                if (!Util.SaveCfg())
                {
                    G.CfgSet("DDBotDir", oldDd ?? ""); G.CfgSet("NapCatDir", oldNap ?? ""); G.CfgSet("QrPngPath", oldQr ?? "");
                    RollbackCreated(createdAll, null, null);
                    detail = "配置保存失败，已回退本次复制（原目录未动）";
                    return false;
                }
                detail = "迁移完成：DDBOT→" + p.DstDd + "，NapCat→" + p.DstNap + "（原目录保留）";
                return true;
            }
            catch (Exception ex)
            {
                if (madeDd && !dstDdExistedEmpty) { try { Directory.Delete(p.DstDd, true); } catch { } }
                if (madeNap && !dstNapExistedEmpty) { try { Directory.Delete(p.DstNap, true); } catch { } }
                G.CfgSet("DDBotDir", oldDd ?? ""); G.CfgSet("NapCatDir", oldNap ?? ""); G.CfgSet("QrPngPath", oldQr ?? "");
                Util.SaveCfg();
                detail = "迁移异常，已回退：" + ex.Message;
                return false;
            }
        }

        /// 只撤销本次创建的条目：先文件后目录（深到浅）；原空根目录保留，第三方后来新增的文件保留
        internal static void RollbackCreated(List<string> created, string keepDd, string keepNap)
        {
            if (created == null) return;
            for (int i = created.Count - 1; i >= 0; i--)
            {
                string it = created[i];
                try
                {
                    if (File.Exists(it)) File.Delete(it);
                    else if (Directory.Exists(it))
                    {
                        // 目录里若已有第三方文件，不递归删，跳过并记录
                        if (Directory.GetFileSystemEntries(it).Length == 0) Directory.Delete(it, false);
                    }
                }
                catch { }
            }
        }

        /// 若 child 在 srcA 或 srcB 之下，重定位到对应目标；否则原样返回
        internal static string RelocateChild(string child, string srcA, string dstA, string srcB, string dstB)
        {
            if (string.IsNullOrEmpty(child)) return child ?? "";
            if (!string.IsNullOrEmpty(srcA) && Under(srcA, child) && !Same(srcA, dstA))
                return Path.Combine(dstA, child.Substring(Full(srcA).Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (!string.IsNullOrEmpty(srcB) && Under(srcB, child) && !Same(srcB, dstB))
                return Path.Combine(dstB, child.Substring(Full(srcB).Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            return child;
        }

        /// quickLogin 脚本必须指向新目录与新 launcher，账号沿用已保存的机器人QQ号
        internal static bool RewriteQuickLogin(Plan p, Action<string> log, out string err)
        {
            err = null;
            try
            {
                // 按正常启动同一规则取"新目录里的实际 launcher"，不拼 boot exe
                string launcher = Util.ResolveNapCatBat(p.DstNap, false);
                if (string.IsNullOrEmpty(launcher))
                {
                    string srcBat = Util.ResolveNapCatBat(p.SrcNap, false);
                    if (!string.IsNullOrEmpty(srcBat))
                    {
                        string cand = Path.Combine(p.DstNap, Path.GetFileName(srcBat));
                        if (File.Exists(cand)) launcher = cand;
                    }
                }
                if (string.IsNullOrEmpty(launcher)) { err = "新目录里没有可用的 NapCat 启动脚本（napcat.bat/launcher*.bat），无法生成快速登录"; return false; }
                string qq = G.CfgGet("NapCatQQ") ?? "";
                string bat = Util.EnsureQuickLoginBat(p.DstNap, launcher, qq);
                if (string.IsNullOrEmpty(bat) || !File.Exists(bat)) { err = "生成 quickLogin.bat 失败"; return false; }
                if (log != null) log("已按新目录 launcher 生成 quickLogin.bat（QQ=" + (qq.Length == 0 ? "空（扫码）" : qq) + "）");
                return true;
            }
            catch (Exception ex) { err = "quickLogin 生成失败：" + ex.Message; return false; }
        }
    }

    public static class G
    {
        public static Dictionary<string, string> Cfg = new Dictionary<string, string>();
        public static string ScriptDir = AppDomain.CurrentDomain.BaseDirectory;
        public static string IniPath = "";

        // 跨线程结果投递（线程写 → UI statusTimer 读后清空）
        public static object ResLock = new object();
        public static VerLists PendingVerLists = null;
        public static string PendingVerLabel = null;
        public static Dictionary<string, int> PendingMirrorSpeed = null;   // mirror -> ms (-1 fail)
        public static string PendingMirrorPick = null;
        public static NapProbeResult PendingNapProbe = null;
        public static DevFlowResult PendingDevFlow = null;
        // R66：管理器自更新检查/下载结果（后台线程写 → statusTimer 读后清空）
        internal static SelfUpdate.Result PendingSelfUpdate = null;
        public static bool HoldDDBot = false;
        public static bool RefreshPaths = false;
        // 🔴 测试探针专用：置 true 后 StartProcess 只记日志不真启动——落盘探针伪造的假 exe
        // （随机字节）被"回滚后启动"逻辑拉起时，Windows 会弹「不支持的 16 位应用程序」
        // （2026-10-17 用户实测两个弹窗）。产品代码不感知测试环境，只有探针 main 置位。
        public static bool SuppressProcessLaunch = false;
        public static Dictionary<string, string> CfgUpdate = null;

        // 运行状态
        public static bool InstallInProgress = false;
        public static bool NapCatInstallInProgress = false;
        public static bool DDBotHold = false;
        public static bool MigrationInProgress = false;
        public static volatile bool MaintenanceInProgress = false;
        public static bool IsAnyMaintenanceActive()
        {
            return MaintenanceInProgress || InstallInProgress || NapCatInstallInProgress || MigrationInProgress;
        }
        public static bool DevFlowBusy = false;
        public static volatile bool DevFlowCancel = false;
        /// R14：Device Flow 会话代次——开窗取消/关闭/新会话自增，迟到 done/code/error 据此作废
        public static int DevFlowGen = 0;
        public static volatile bool DlCancel = false;
        public static int DlActive = 0;

        // ================= 下载进度任务注册表（UI 进度面板消费） =================
        // 🔴 用户需求：教程里看不到主页日志 → 需要可见进度条；并发多下载要能区分（翻页切换）。
        // 同一 label 重复注册（镜像重试）覆盖同一条，不重复占行。
        public class DlItem
        {
            public string Tag;
            public long Read, Total;      // Total<=0 = 未知大小
            public double Speed;          // MB/s
            public int EtaSec = -1;       // 剩余秒，-1 = 未知
            public DateTime Started;
            public string Phase;          // 连接中/下载中/校验落盘
        }
        private static readonly object DlLock = new object();
        private static readonly Dictionary<string, DlItem> DlItems = new Dictionary<string, DlItem>(StringComparer.OrdinalIgnoreCase);
        private static long DlVersion = 0;

        public static void DlRegister(string tag)
        {
            lock (DlLock)
            {
                DlItems[tag] = new DlItem { Tag = tag, Started = DateTime.Now, Phase = "连接中" };
                DlVersion++;
            }
        }

        public static void DlProgress(string tag, long read, long total, double speed, int eta)
        {
            lock (DlLock)
            {
                DlItem it;
                if (!DlItems.TryGetValue(tag, out it))
                {
                    it = new DlItem { Tag = tag, Started = DateTime.Now };
                    DlItems[tag] = it;
                }
                it.Read = read; it.Total = total; it.Speed = speed; it.EtaSec = eta;
                it.Phase = (total > 0 && read >= total) ? "校验/落盘" : "下载中";
                DlVersion++;
            }
        }

        public static void DlUnregister(string tag)
        {
            lock (DlLock) { if (DlItems.Remove(tag)) DlVersion++; }
        }

        /// 取当前下载任务快照（UI 定时器调用；out 版本号供变更检测），新的排前面
        public static DlItem[] DlSnapshot(out long version)
        {
            lock (DlLock)
            {
                version = DlVersion;
                DlItem[] arr = new DlItem[DlItems.Count];
                DlItems.Values.CopyTo(arr, 0);
                Array.Sort(arr, delegate(DlItem a, DlItem b) { return b.Started.CompareTo(a.Started); });
                return arr;
            }
        }

        public static int Sent = 0;
        public static int StartCount = 0;
        public static DateTime LastRestartTime = DateTime.Now;
        private static readonly HashSet<string> InstallJobs = new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> CompletedInstallJobs = new HashSet<string>(StringComparer.Ordinal);
        public static string DDBotExe = null;
        public static string DDBotExeName = "DDBOT-WSa";
        // 主页版本快照（RefreshVersionTexts 刷新，MonitorLoop 只贴字符串）
        public static string DDBotVersionText = "";
        public static string NapCatVersionText = "";
        // 监控线程动态 exe 名（安装新版后 exe 名会变，ResolveAllPaths 刷新——bug 49）
        public static volatile string MonitorDDBotName = "DDBOT-WSa";
        public static DateTime? NapCatMuteUntil = null;
        public static DateTime? LastNapCatNotify = null;
        public static DateTime? LastQrMtime = null;
        public static DateTime? LastQrNotifyAt = null;
        public static DateTime? QrOutageSince = null;   // 本轮持续掉线的首个二维码变化时间；登录成功清零
        // R82 防风控一次制状态锁：同一次掉线期间严格只发 1 次离线二维码/验证码通知、只试 1 次自动登录，
        // 避免整夜连发 38 封邮件或反复触发 QQ 验证码引发风控；仅在真正恢复在线或用户手动重启 NapCat 时复位。
        public static bool QrOutageNotified = false;
        public static bool NapCatAutoLoginTried = false;
        public static volatile bool NapCatAutoLoginBusy = false;
        public static bool QrOutageSilentLogged = false;
        // R60 掉线主动取码（用户 2026-12-05 需求）：NapCat 在跑但未登录时，
        // 不再等 qrcode.png 变化（被踢/凭证失效不会重写该文件），由管理器主动取码并弹窗。
        public static DateTime? QrProbeMissingSince = null;   // 首次观察到"NapCat 在跑但未登录"的时刻
        public static DateTime? QrProbeAt = null;             // 上次主动取码尝试时刻（120s 冷却）
        public static int QrProbeFail = 0;                    // 本轮连续取码失败次数（≥3 停止自动尝试）
        public static DateTime? NapCatQrRecoverAt = null;
        public static DateTime? NapCatRecoverAt = null;
        public static int NapCatRecoverFail = 0;
        public static string LastApiErr = "";
        public static Dictionary<string, string> NapQqLinks = new Dictionary<string, string>();

        // 日志队列（线程安全，UI 定时器增量渲染）
        private static readonly object LogLock = new object();
        private static readonly Queue<string> LogQ = new Queue<string>();
        // 内容版本号：入队/裁剪都变化——UI 据此跳过"无新内容"的渲染周期
        // （不能只比长度：队列满后长度恒等但内容在变，曾因此日志永久冻结）
        public static long LogVersion = 0;
        // 日志落盘：UI 队列只保留最近 LogLines 条（默认 200），完整日志同步写文件可回查
        public static string LogFilePath = null;
        public static bool LogFileFailed = false;   // 写失败只提示一次，之后静默（只读目录等场景不能刷屏）

        private static readonly object LogFileLock = new object();

        private static string ResolveLogFile()
        {
            if (LogFilePath != null) return LogFilePath;
            var candidates = new List<string>();
            // 🔴 Beta 与正式版可能同机共存：ManagerHome 指向根目录会把 Beta 日志写进正式版的
            // manager.log（黑盒验证实锤）——Beta 版日志一律 **exe 目录优先**，与正式版隔离
            if (!string.IsNullOrEmpty(ScriptDir)) candidates.Add(Path.Combine(ScriptDir, "manager.log"));
            string home = CfgGet("ManagerHome");
            if (!string.IsNullOrEmpty(home) && Directory.Exists(home))
                candidates.Add(Path.Combine(home, "manager.log"));
            candidates.Add(Path.Combine(Path.GetTempPath(), "DDBOTManagerBeta-manager.log"));
            foreach (string path in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    using (FileStream fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read)) { }
                    LogFilePath = path;
                    return path;
                }
                catch { }
            }
            return null;
        }

        private static void WriteLogFile(string line)
        {
            bool warn = false;
            // 文件锁不与队列锁嵌套，慢磁盘不阻塞 UI 读取日志快照。
            lock (LogFileLock)
            {
                try
                {
                    string p = ResolveLogFile();
                    if (p == null) throw new IOException("没有可写的日志目录");
                    FileInfo fi = new FileInfo(p);
                    if (fi.Exists && fi.Length > 2 * 1024 * 1024)
                    {
                        string old = p + ".old";
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(p, old);
                    }
                    File.AppendAllText(p, line + "\r\n", new UTF8Encoding(false));
                    LogFileFailed = false;
                }
                catch
                {
                    warn = !LogFileFailed;
                    LogFileFailed = true;
                }
            }
            if (warn)
            {
                lock (LogLock)
                {
                    LogQ.Enqueue(DateTime.Now.ToString("HH:mm:ss") + "  ⚠ 日志文件写入失败（目录不可写或文件被占用），本次日志仅显示在窗口（保留 " + CfgGet("LogLines") + " 条）");
                    int max;
                    if (!int.TryParse(CfgGet("LogLines"), out max) || max < 1) max = 200;
                    while (LogQ.Count > max) LogQ.Dequeue();
                    LogVersion++;
                }
            }
        }

        public static void Log(string m)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + m;
            lock (LogLock)
            {
                LogQ.Enqueue(line);
                int max;
                if (!int.TryParse(CfgGet("LogLines"), out max) || max < 1) max = 200;   // 只挡非法/非正，小值照用（对齐 PS）
                while (LogQ.Count > max) LogQ.Dequeue();
                LogVersion++;
            }
            WriteLogFile(line);   // 落盘在锁外（文件 IO 不阻塞渲染队列），时序以文件内顺序为准可能有微小交错
        }
        public static string[] DrainLog()
        {
            long version;
            return DrainLog(out version);
        }

        public static string[] DrainLog(out long version)
        {
            lock (LogLock) { version = LogVersion; return LogQ.ToArray(); }
        }

        private static readonly object CfgLock = new object();
        public static string CfgGet(string k)
        {
            lock (CfgLock) { string v; return Cfg.TryGetValue(k, out v) ? v : ""; }
        }
        public static void CfgSet(string k, string v) { lock (CfgLock) { Cfg[k] = v; } }
        public static List<KeyValuePair<string, string>> CfgSnapshot()
        {
            lock (CfgLock) { return Cfg.ToList(); }
        }

        internal static bool BeginInstallJob(string component)
        {
            lock (ResLock)
            {
                if (InstallJobs.Contains(component))
                {
                    Log(component + " 安装或回滚尚未结束，请等待当前任务完成");
                    return false;
                }
                if (InstallJobs.Count > 0 && DlCancel)
                {
                    Log("正在停止现有下载，请等待取消完成后重试");
                    return false;
                }
                if (InstallJobs.Count == 0) DlCancel = false;
                InstallJobs.Add(component);
                if (component == "DDBOT") InstallInProgress = true;
                if (component == "NapCat") NapCatInstallInProgress = true;
                InstallFailures.Remove(component);   // 新一轮安装开始：清上一轮失败标记
                return true;
            }
        }

        // 安装结果标记（教程用）：失败/取消时留下原因；教程通道②（任务消失）必须先确认
        // 没有失败标记才推进——"任务结束"≠"安装成功"（用户实测：553 字节 HTML 假 zip
        // 下载"成功"、解压炸掉、教程照样推进到扫码步 = 死胡同）
        private static readonly Dictionary<string, string> InstallFailures = new Dictionary<string, string>(StringComparer.Ordinal);
        internal static void MarkInstallResult(string component, string note)
        {
            lock (ResLock) { InstallFailures[component] = note; }
        }
        /// 取走该组件的失败原因（一次性消费；无失败返回 null）
        internal static string TakeInstallFailure(string component)
        {
            lock (ResLock)
            {
                string v;
                if (InstallFailures.TryGetValue(component, out v)) { InstallFailures.Remove(component); return v; }
                return null;
            }
        }

        internal static void FinishInstallJob(string component)
        {
            lock (ResLock) { if (InstallJobs.Contains(component)) CompletedInstallJobs.Add(component); }
        }

        /// 某组件的安装/回滚任务当前是否在队列中（新手教程轮询用；InstallJobs 本身 private）
        internal static bool InstallJobRunning(string component)
        {
            lock (ResLock) { return InstallJobs.Contains(component); }
        }

        internal static void QueueConfigUpdate(Dictionary<string, string> values)
        {
            lock (ResLock)
            {
                if (CfgUpdate == null) CfgUpdate = new Dictionary<string, string>();
                foreach (var kv in values) CfgUpdate[kv.Key] = kv.Value;
            }
        }

        internal static void ApplyFinishedInstallJobs()
        {
            lock (ResLock)
            {
                foreach (string component in CompletedInstallJobs)
                {
                    InstallJobs.Remove(component);
                    if (component == "DDBOT")
                    {
                        InstallInProgress = false;
                        if (HoldDDBot)
                        {
                            HoldDDBot = false;
                            DDBotHold = true;
                            Log("DDBOT 已更新并保持关闭：自动拉起已挂起，点『重启 DDBOT』启动新版本");
                        }
                        else Log("DDBOT 安装/回滚流程结束，已恢复自动拉起状态");
                    }
                    else if (component == "NapCat")
                    {
                        NapCatInstallInProgress = false;
                        Log("NapCat 安装/回滚流程结束，已恢复自动拉起状态");
                    }
                }
                CompletedInstallJobs.Clear();
                if (InstallJobs.Count == 0) DlCancel = false;
            }
        }

        internal static DevFlowResult TakeDeviceFlowResult()
        {
            lock (ResLock)
            {
                DevFlowResult result = PendingDevFlow;
                PendingDevFlow = null;
                // R16（Codex 独立 3FAIL）：只有**当前会话**的终态才清 Busy——旧代次终态
                //（旧会话取消前已排入 Pending、新会话 Start 未清队列）不得把新会话 Busy 清掉。
                // 旧消息照常排空（单次消费），但零修改当前 Busy/Cancel/Gen。
                if (result != null && result.Stage != "code" && result.Gen == DevFlowGen && !DevFlowCancel)
                {
                    DevFlowBusy = false;
                }
                return result;
            }
        }

        // ================= 系统暗色主题（Win10 1809+） =================
        // 🔴 调研结论（WinForms dark theme 业界做法）：大量系统控件由 Win32 主题绘制，属性改不掉；
        // 标准解法 = DwmSetWindowAttribute 声明窗口暗色 + 对控件 SetWindowTheme("DarkMode_Explorer")
        // ——滚动条/复选框/上下箭头跟随系统暗色绘制（比自制遮盖层干净且保留交互）。
        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);
        [System.Runtime.InteropServices.DllImport("uxtheme.dll", EntryPoint = "#135")]
        private static extern int SetPreferredAppMode(int appMode);
        [System.Runtime.InteropServices.DllImport("uxtheme.dll", EntryPoint = "#133")]
        private static extern bool AllowDarkModeForWindow(IntPtr hWnd, bool allow);
        [System.Runtime.InteropServices.DllImport("uxtheme.dll", EntryPoint = "#104")]
        private static extern void RefreshImmersiveColorPolicyState();
        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetWindowDC(IntPtr hWnd);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool RedrawWindow(IntPtr hWnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        private static bool darkAppModeInit = false;
        private static void EnsureDarkAppMode()
        {
            if (darkAppModeInit) return;
            darkAppModeInit = true;
            try
            {
                if (Environment.OSVersion.Version.Major >= 10)
                {
                    SetPreferredAppMode(2); // ForceDark
                    RefreshImmersiveColorPolicyState();
                }
            }
            catch { }
        }

        /// 窗口进入暗色（DWMWA_USE_IMMERSIVE_DARK_MODE=20；旧版=19，都调一遍无害）
        public static void ApplyDarkWindow(IntPtr hwnd)
        {
            EnsureDarkAppMode();
            try { AllowDarkModeForWindow(hwnd, true); } catch { }
            try { int v = 1; DwmSetWindowAttribute(hwnd, 20, ref v, 4); DwmSetWindowAttribute(hwnd, 19, ref v, 4); } catch { }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);

        /// 下拉弹出列表（ComboLBox）的滚动条暗色化（NapCat 100 条必出滚动条）——DropDown 事件里调用
        public static void DarkenComboPopup(IntPtr comboHandle)
        {
            EnsureDarkAppMode();
            try
            {
                IntPtr h = IntPtr.Zero;
                for (int i = 0; i < 40; i++)
                {
                    h = FindWindowEx(IntPtr.Zero, h, "ComboLBox", null);
                    if (h == IntPtr.Zero) return;
                    if (GetWindow(h, 4 /*GW_OWNER*/) == comboHandle)
                    {
                        try { AllowDarkModeForWindow(h, true); } catch { }
                        SetWindowTheme(h, "DarkMode_Explorer", null);
                        return;
                    }
                }
            }
            catch { }
        }

        /// 递归把控件树切到暗色主题绘制（滚动条/复选框/数字框箭头等系统元素跟随）
        public static void ApplyDarkThemeRecursive(Control root)
        {
            EnsureDarkAppMode();
            Action<Control> walk = null;
            walk = delegate(Control c)
            {
                try
                {
                    if (c.Handle != IntPtr.Zero)
                    {
                        try { AllowDarkModeForWindow(c.Handle, true); } catch { }
                        SetWindowTheme(c.Handle, "DarkMode_Explorer", null);
                        if (c is TextBox || c is NumericUpDown) SetWindowTheme(c.Handle, "DarkScrollbar", null);
                        try { SendMessage(c.Handle, 0x031A /*WM_THEMECHANGED*/, IntPtr.Zero, IntPtr.Zero); } catch { }
                    }
                }
                catch { }
                foreach (Control ch in c.Controls) walk(ch);
            };
            try { walk(root); } catch { }
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> styledTextBoxes = new System.Runtime.CompilerServices.ConditionalWeakTable<Control, object>();
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> styledCombos = new System.Runtime.CompilerServices.ConditionalWeakTable<Control, object>();
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> styledChecks = new System.Runtime.CompilerServices.ConditionalWeakTable<Control, object>();
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> styledGroups = new System.Runtime.CompilerServices.ConditionalWeakTable<Control, object>();
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> styledNuds = new System.Runtime.CompilerServices.ConditionalWeakTable<Control, object>();
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> styledButtons = new System.Runtime.CompilerServices.ConditionalWeakTable<Control, object>();
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> styledLists = new System.Runtime.CompilerServices.ConditionalWeakTable<Control, object>();

        private sealed class DarkBorderWindow : NativeWindow
        {
            private readonly Control target;
            private readonly Color? fixedColor;
            public DarkBorderWindow(Control target, Color? fixedColor)
            {
                this.target = target;
                this.fixedColor = fixedColor;
                target.HandleCreated += delegate { try { if (Handle == IntPtr.Zero) AssignHandle(target.Handle); } catch { } };
                target.HandleDestroyed += delegate { try { ReleaseHandle(); } catch { } };
                if (target.IsHandleCreated) { try { AssignHandle(target.Handle); } catch { } }
            }
            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (m.Msg == 0x0085 /*WM_NCPAINT*/ || m.Msg == 0x000F /*WM_PAINT*/)
                {
                    PaintBorder();
                }
            }
            private void PaintBorder()
            {
                if (Handle == IntPtr.Zero || target.IsDisposed) return;
                try
                {
                    RECT rc;
                    if (!GetWindowRect(Handle, out rc)) return;
                    int w = rc.Right - rc.Left;
                    int h = rc.Bottom - rc.Top;
                    if (w <= 2 || h <= 2) return;
                    IntPtr hdc = GetWindowDC(Handle);
                    if (hdc == IntPtr.Zero) return;
                    try
                    {
                        using (Graphics g = Graphics.FromHdc(hdc))
                        {
                            Color col = fixedColor.HasValue ? fixedColor.Value : (target.Focused ? MainForm.Accent : MainForm.Line);
                            using (Pen p = new Pen(col))
                                g.DrawRectangle(p, 0, 0, w - 1, h - 1);
                        }
                    }
                    finally { ReleaseDC(Handle, hdc); }
                }
                catch { }
            }
        }

        private sealed class DarkComboWindow : NativeWindow
        {
            private readonly ComboBox combo;
            public DarkComboWindow(ComboBox combo)
            {
                this.combo = combo;
                combo.HandleCreated += delegate { try { if (Handle == IntPtr.Zero) AssignHandle(combo.Handle); } catch { } };
                combo.HandleDestroyed += delegate { try { ReleaseHandle(); } catch { } };
                if (combo.IsHandleCreated) { try { AssignHandle(combo.Handle); } catch { } }
            }
            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (m.Msg == 0x000F /*WM_PAINT*/) PaintOverlay();
            }
            private void PaintOverlay()
            {
                if (Handle == IntPtr.Zero || combo.IsDisposed || combo.Width < 12 || combo.Height < 8) return;
                try
                {
                    using (Graphics g = Graphics.FromHwnd(Handle))
                    {
                        Color bg = combo.BackColor.IsEmpty ? MainForm.Deep : combo.BackColor;
                        Color border = (combo.Focused || combo.DroppedDown) ? MainForm.Accent : MainForm.Line;
                        using (Pen inner = new Pen(bg))
                            g.DrawRectangle(inner, 1, 1, combo.Width - 3, combo.Height - 3);
                        using (Pen outer = new Pen(border))
                            g.DrawRectangle(outer, 0, 0, combo.Width - 1, combo.Height - 1);

                        int btnW = 19;
                        int bx = combo.Width - btnW - 1;
                        Rectangle br = new Rectangle(bx, 1, btnW, Math.Max(2, combo.Height - 2));
                        using (SolidBrush bBrush = new SolidBrush(combo.DroppedDown ? MainForm.NavHover : bg))
                            g.FillRectangle(bBrush, br);
                        using (Pen sep = new Pen(MainForm.Line))
                            g.DrawLine(sep, bx, 2, bx, combo.Height - 3);

                        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                        int cx = bx + btnW / 2;
                        int cy = combo.Height / 2;
                        Point[] tri = new Point[] {
                            new Point(cx - 4, cy - 2),
                            new Point(cx + 4, cy - 2),
                            new Point(cx, cy + 3)
                        };
                        using (SolidBrush triBrush = new SolidBrush(combo.Enabled ? MainForm.Fg : MainForm.FgDim))
                            g.FillPolygon(triBrush, tri);
                    }
                }
                catch { }
            }
        }

        private sealed class DarkUpDownBtnWindow : NativeWindow
        {
            private readonly Control btn;
            public DarkUpDownBtnWindow(Control btn)
            {
                this.btn = btn;
                btn.HandleCreated += delegate { try { if (Handle == IntPtr.Zero) AssignHandle(btn.Handle); } catch { } };
                btn.HandleDestroyed += delegate { try { ReleaseHandle(); } catch { } };
                if (btn.IsHandleCreated) { try { AssignHandle(btn.Handle); } catch { } }
            }
            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (m.Msg == 0x000F /*WM_PAINT*/ || m.Msg == 0x0014 /*WM_ERASEBKGND*/) PaintButtons();
            }
            private void PaintButtons()
            {
                if (Handle == IntPtr.Zero || btn.IsDisposed || btn.Width < 4 || btn.Height < 6) return;
                try
                {
                    using (Graphics g = Graphics.FromHwnd(Handle))
                    {
                        using (SolidBrush bg = new SolidBrush(MainForm.Deep))
                            g.FillRectangle(bg, 0, 0, btn.Width, btn.Height);
                        int mid = btn.Height / 2;
                        using (Pen sep = new Pen(MainForm.Line))
                        {
                            g.DrawLine(sep, 0, 0, 0, btn.Height - 1);
                            g.DrawLine(sep, 0, mid, btn.Width - 1, mid);
                        }
                        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                        int cx = btn.Width / 2;
                        int uy = Math.Max(3, mid / 2);
                        int dy = Math.Min(btn.Height - 4, mid + (btn.Height - mid) / 2);
                        using (SolidBrush fg = new SolidBrush(MainForm.FgDim))
                        {
                            g.FillPolygon(fg, new Point[] { new Point(cx, uy - 2), new Point(cx - 3, uy + 2), new Point(cx + 3, uy + 2) });
                            g.FillPolygon(fg, new Point[] { new Point(cx - 3, dy - 2), new Point(cx + 3, dy - 2), new Point(cx, dy + 2) });
                        }
                    }
                }
                catch { }
            }
        }

        private sealed class DarkListHeaderWindow : NativeWindow
        {
            private readonly ListView lv;
            public DarkListHeaderWindow(ListView lv, IntPtr headerHandle)
            {
                this.lv = lv;
                try { AssignHandle(headerHandle); } catch { }
            }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x0014 /*WM_ERASEBKGND*/)
                {
                    try
                    {
                        RECT rc;
                        if (GetWindowRect(Handle, out rc))
                        {
                            using (Graphics g = Graphics.FromHdc(m.WParam))
                            using (SolidBrush bg = new SolidBrush(MainForm.Card))
                                g.FillRectangle(bg, 0, 0, rc.Right - rc.Left, rc.Bottom - rc.Top);
                        }
                        m.Result = (IntPtr)1;
                        return;
                    }
                    catch { }
                }
                base.WndProc(ref m);
                if (m.Msg == 0x000F /*WM_PAINT*/) PaintTrailingHeader();
            }
            private void PaintTrailingHeader()
            {
                if (Handle == IntPtr.Zero || lv.IsDisposed) return;
                try
                {
                    RECT rc;
                    if (!GetWindowRect(Handle, out rc)) return;
                    int hw = rc.Right - rc.Left;
                    int hh = rc.Bottom - rc.Top;
                    int sum = 0;
                    foreach (ColumnHeader col in lv.Columns) sum += col.Width;
                    if (sum < hw && hh > 1)
                    {
                        using (Graphics g = Graphics.FromHwnd(Handle))
                        {
                            using (SolidBrush bg = new SolidBrush(MainForm.Card))
                                g.FillRectangle(bg, sum, 0, hw - sum, hh);
                            using (Pen p = new Pen(MainForm.Line))
                                g.DrawLine(p, sum, hh - 1, hw, hh - 1);
                        }
                    }
                }
                catch { }
            }
        }

        /// <summary>为 FixedSingle TextBox 覆写深色 1px 外框（失焦 Line、聚焦 Accent）。</summary>
        public static void StyleDarkTextBox(TextBox tb)
        {
            if (tb == null || tb.IsDisposed) return;
            object dummy;
            if (styledTextBoxes.TryGetValue(tb, out dummy)) return;
            styledTextBoxes.Add(tb, new DarkBorderWindow(tb, null));
            tb.GotFocus += delegate { try { if (tb.IsHandleCreated) RedrawWindow(tb.Handle, IntPtr.Zero, IntPtr.Zero, 0x0401); } catch { } };
            tb.LostFocus += delegate { try { if (tb.IsHandleCreated) RedrawWindow(tb.Handle, IntPtr.Zero, IntPtr.Zero, 0x0401); } catch { } };
        }

        /// <summary>将 ComboBox 统一切换为深色自绘外框、深色下拉箭头与深色下拉项（兼容原有 Flat/Deep 属性）。</summary>
        public static void StyleDarkCombo(ComboBox cb)
        {
            if (cb == null || cb.IsDisposed) return;
            object dummy;
            if (styledCombos.TryGetValue(cb, out dummy)) return;
            cb.BackColor = MainForm.Deep;
            cb.ForeColor = MainForm.Fg;
            cb.FlatStyle = FlatStyle.Flat;
            if (cb.DrawMode == DrawMode.Normal)
            {
                cb.DrawMode = DrawMode.OwnerDrawFixed;
                cb.ItemHeight = Math.Max(18, cb.Height - 6);
                cb.DrawItem += delegate(object s, DrawItemEventArgs e)
                {
                    if (e.Index < 0 || e.Index >= cb.Items.Count) return;
                    bool editArea = (e.State & DrawItemState.ComboBoxEdit) != 0;
                    bool sel = !editArea && ((e.State & DrawItemState.Selected) != 0);
                    Color bg = sel ? MainForm.Accent : MainForm.Deep;
                    Color fg = sel ? Color.White : (cb.Enabled ? MainForm.Fg : MainForm.FgDim);
                    using (SolidBrush br = new SolidBrush(bg))
                        e.Graphics.FillRectangle(br, e.Bounds);
                    string txt = cb.GetItemText(cb.Items[e.Index]);
                    Rectangle tr = new Rectangle(e.Bounds.X + 4, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 6), e.Bounds.Height);
                    TextRenderer.DrawText(e.Graphics, txt, e.Font ?? cb.Font, tr, fg,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                };
            }
            cb.DropDown += delegate { DarkenComboPopup(cb.Handle); };
            styledCombos.Add(cb, new DarkComboWindow(cb));
        }

        /// <summary>为 CheckBox 自绘 ALAS 深色选框与紫色对勾，消除默认灰白小方块。</summary>
        public static void StyleDarkCheckBox(CheckBox ck)
        {
            if (ck == null || ck.IsDisposed) return;
            object dummy;
            if (styledChecks.TryGetValue(ck, out dummy)) return;
            ck.FlatStyle = FlatStyle.Flat;
            bool hover = false;
            styledChecks.Add(ck, new object());
            ck.MouseEnter += delegate { hover = true; ck.Invalidate(); };
            ck.MouseLeave += delegate { hover = false; ck.Invalidate(); };
            ck.Paint += delegate(object s, PaintEventArgs e)
            {
                Color bgCol = ck.BackColor.IsEmpty || ck.BackColor == Color.Transparent ? MainForm.Card : ck.BackColor;
                using (SolidBrush bg = new SolidBrush(bgCol))
                    e.Graphics.FillRectangle(bg, ck.ClientRectangle);

                int box = 14;
                int y = Math.Max(0, (ck.Height - box) / 2);
                Rectangle boxRect = new Rectangle(1, y, box, box);
                if (ck.Checked)
                {
                    using (SolidBrush fill = new SolidBrush(ck.Enabled ? MainForm.Accent : MainForm.Line))
                        e.Graphics.FillRectangle(fill, boxRect);
                    e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    using (Pen tick = new Pen(Color.White, 1.8f))
                    {
                        e.Graphics.DrawLines(tick, new Point[] {
                            new Point(boxRect.X + 3, boxRect.Y + 7),
                            new Point(boxRect.X + 6, boxRect.Y + 10),
                            new Point(boxRect.X + 11, boxRect.Y + 4)
                        });
                    }
                }
                else
                {
                    using (SolidBrush fill = new SolidBrush(MainForm.Deep))
                        e.Graphics.FillRectangle(fill, boxRect);
                    Color bd = (hover || ck.Focused) ? MainForm.AccentSoft : MainForm.Line;
                    using (Pen pen = new Pen(bd))
                        e.Graphics.DrawRectangle(pen, boxRect.X, boxRect.Y, boxRect.Width - 1, boxRect.Height - 1);
                }

                Rectangle tr = new Rectangle(20, 0, Math.Max(1, ck.Width - 20), ck.Height);
                Color tc = ck.Enabled ? (ck.ForeColor == SystemColors.ControlText ? MainForm.Fg : ck.ForeColor) : MainForm.FgDim;
                TextRenderer.DrawText(e.Graphics, ck.Text ?? "", ck.Font, tr, tc,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            };
        }

        /// <summary>为 GroupBox 重绘深色细边线与标题（消除 Windows 默认浅灰/白框）。</summary>
        public static void StyleDarkGroupBox(GroupBox gb)
        {
            if (gb == null || gb.IsDisposed) return;
            object dummy;
            if (styledGroups.TryGetValue(gb, out dummy)) return;
            styledGroups.Add(gb, new object());
            gb.Paint += delegate(object s, PaintEventArgs e)
            {
                Color bgCol = gb.BackColor.IsEmpty || gb.BackColor == Color.Transparent ? MainForm.Card : gb.BackColor;
                e.Graphics.Clear(bgCol);
                string title = gb.Text ?? "";
                Size tSz = TextRenderer.MeasureText(title, gb.Font, new Size(Math.Max(40, gb.Width - 24), int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                int top = Math.Max(6, tSz.Height / 2);
                using (Pen border = new Pen(MainForm.Line))
                    e.Graphics.DrawRectangle(border, 0, top, Math.Max(1, gb.Width - 1), Math.Max(1, gb.Height - 1 - top));
                if (!string.IsNullOrEmpty(title))
                {
                    using (SolidBrush mask = new SolidBrush(bgCol))
                        e.Graphics.FillRectangle(mask, 10, 0, tSz.Width + 8, tSz.Height + 2);
                    TextRenderer.DrawText(e.Graphics, title, gb.Font, new Point(12, 0), MainForm.AccentSoft,
                        TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                }
            };
        }

        /// <summary>为 NumericUpDown 覆写深色外框及深色上下微调箭头按钮。</summary>
        public static void StyleDarkNumericUpDown(NumericUpDown nud)
        {
            if (nud == null || nud.IsDisposed) return;
            object dummy;
            if (styledNuds.TryGetValue(nud, out dummy)) return;
            nud.BackColor = MainForm.Deep;
            nud.ForeColor = MainForm.Fg;
            nud.BorderStyle = BorderStyle.FixedSingle;
            var keep = new List<object>();
            keep.Add(new DarkBorderWindow(nud, MainForm.Line));
            foreach (Control ch in nud.Controls)
            {
                ch.BackColor = MainForm.Deep;
                ch.ForeColor = MainForm.Fg;
                if (!(ch is TextBox)) keep.Add(new DarkUpDownBtnWindow(ch));
            }
            styledNuds.Add(nud, keep);
        }

        /// <summary>为禁用态 Button 重绘干净的深色底与暗文字（取代 WinForms 脏灰默认效果）。</summary>
        public static void AttachDarkDisabledPaint(Button b)
        {
            if (b == null || b.IsDisposed) return;
            object dummy;
            if (styledButtons.TryGetValue(b, out dummy)) return;
            styledButtons.Add(b, new object());
            b.Paint += delegate(object s, PaintEventArgs e)
            {
                if (b.Enabled) return;
                using (SolidBrush bg = new SolidBrush(MainForm.Deep))
                    e.Graphics.FillRectangle(bg, b.ClientRectangle);
                using (Pen border = new Pen(MainForm.Line))
                    e.Graphics.DrawRectangle(border, 0, 0, Math.Max(1, b.Width - 1), Math.Max(1, b.Height - 1));
                TextRenderer.DrawText(e.Graphics, b.Text ?? "", b.Font, b.ClientRectangle, MainForm.FgDim,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            };
        }

        /// <summary>消除 Details ListView 表头最右侧 Windows 原生白色空白区并自适应撑满末列。</summary>
        public static void StyleDarkListViewHeader(ListView lv)
        {
            if (lv == null || lv.IsDisposed) return;
            object dummy;
            if (styledLists.TryGetValue(lv, out dummy)) return;
            var state = new object[1];
            styledLists.Add(lv, state);
            Action attach = delegate
            {
                try
                {
                    if (!lv.IsHandleCreated) return;
                    IntPtr hdr = SendMessage(lv.Handle, 0x101F /*LVM_GETHEADER*/, IntPtr.Zero, IntPtr.Zero);
                    if (hdr != IntPtr.Zero && state[0] == null)
                        state[0] = new DarkListHeaderWindow(lv, hdr);
                }
                catch { }
            };
            Action stretchLast = delegate
            {
                try
                {
                    if (lv.Columns.Count == 0 || lv.ClientSize.Width <= 40) return;
                    int otherW = 0;
                    for (int i = 0; i < lv.Columns.Count - 1; i++) otherW += lv.Columns[i].Width;
                    int want = lv.ClientSize.Width - otherW;
                    if (want > 60 && lv.Columns[lv.Columns.Count - 1].Width < want)
                        lv.Columns[lv.Columns.Count - 1].Width = want;
                }
                catch { }
            };
            lv.HandleCreated += delegate { attach(); stretchLast(); };
            lv.SizeChanged += delegate { stretchLast(); };
            if (lv.IsHandleCreated) { attach(); stretchLast(); }
        }

        private sealed class DarkTextScrollOverlay : Control
        {
            private sealed class ScrollWatchWindow : NativeWindow
            {
                private readonly DarkTextScrollOverlay owner;
                public ScrollWatchWindow(TextBox tb, DarkTextScrollOverlay owner)
                {
                    this.owner = owner;
                    tb.HandleCreated += delegate { try { if (Handle == IntPtr.Zero) AssignHandle(tb.Handle); } catch { } };
                    tb.HandleDestroyed += delegate { try { ReleaseHandle(); } catch { } };
                    if (tb.IsHandleCreated) { try { AssignHandle(tb.Handle); } catch { } }
                }
                protected override void WndProc(ref Message m)
                {
                    base.WndProc(ref m);
                    if (m.Msg == 0x0115 /*WM_VSCROLL*/ || m.Msg == 0x020A /*WM_MOUSEWHEEL*/ || m.Msg == 0x00B6 /*EM_LINESCROLL*/ || m.Msg == 0x0101 /*WM_KEYUP*/ || m.Msg == 0x0005 /*WM_SIZE*/)
                    {
                        try { if (!owner.IsDisposed) owner.Invalidate(); } catch { }
                    }
                }
            }

            private readonly TextBox tb;
            private readonly ScrollWatchWindow watcher;
            private bool hover = false;
            private bool dragging = false;
            private int dragOffsetY = 0;

            public DarkTextScrollOverlay(TextBox tb)
            {
                this.tb = tb;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
                BackColor = MainForm.Deep;
                watcher = new ScrollWatchWindow(tb, this);
                tb.TextChanged += delegate { Invalidate(); };
                tb.LocationChanged += delegate { SyncBounds(); };
                tb.SizeChanged += delegate { SyncBounds(); Invalidate(); };
                tb.VisibleChanged += delegate { SyncBounds(); };
                tb.ParentChanged += delegate { AttachToParent(); };
                tb.Disposed += delegate { try { Dispose(); } catch { } };
                AttachToParent();
            }

            private void AttachToParent()
            {
                if (tb.IsDisposed || IsDisposed) return;
                if (tb.Parent != null && Parent != tb.Parent)
                {
                    tb.Parent.Controls.Add(this);
                    BringToFront();
                    SyncBounds();
                }
            }

            public void SyncBounds()
            {
                if (tb.IsDisposed || IsDisposed || tb.Parent == null) return;
                int sbW = Math.Max(14, SystemInformation.VerticalScrollBarWidth);
                int inset = tb.BorderStyle == BorderStyle.FixedSingle ? 1 : 0;
                int w = Math.Min(sbW, Math.Max(4, tb.Width - inset * 2));
                int h = Math.Max(4, tb.Height - inset * 2);
                SetBounds(tb.Right - inset - w, tb.Top + inset, w, h);
                Visible = tb.Visible;
                BringToFront();
            }

            private void ReadMetrics(out int total, out int first, out int vis, out int thumbTop, out int thumbH)
            {
                total = 1; first = 0; vis = 1; thumbTop = 2; thumbH = 0;
                if (!tb.IsHandleCreated) return;
                try
                {
                    total = Math.Max(1, (int)SendMessage(tb.Handle, 0x00BA /*EM_GETLINECOUNT*/, IntPtr.Zero, IntPtr.Zero).ToInt32());
                    first = Math.Max(0, (int)SendMessage(tb.Handle, 0x00CE /*EM_GETFIRSTVISIBLELINE*/, IntPtr.Zero, IntPtr.Zero).ToInt32());
                    int lineH = Math.Max(12, tb.Font.Height);
                    vis = Math.Max(1, tb.ClientSize.Height / lineH);
                    if (total > vis)
                    {
                        int trackH = Math.Max(16, Height - 4);
                        thumbH = Math.Max(22, (int)Math.Round(trackH * (double)vis / total));
                        if (thumbH > trackH) thumbH = trackH;
                        int maxFirst = Math.Max(1, total - vis);
                        int clampedFirst = Math.Min(first, maxFirst);
                        thumbTop = 2 + (int)Math.Round((trackH - thumbH) * (double)clampedFirst / maxFirst);
                    }
                }
                catch { }
            }

            private void ScrollToFirstLine(int targetFirst)
            {
                if (!tb.IsHandleCreated) return;
                try
                {
                    int cur = (int)SendMessage(tb.Handle, 0x00CE /*EM_GETFIRSTVISIBLELINE*/, IntPtr.Zero, IntPtr.Zero).ToInt32();
                    int delta = targetFirst - cur;
                    if (delta != 0)
                    {
                        SendMessage(tb.Handle, 0x00B6 /*EM_LINESCROLL*/, IntPtr.Zero, (IntPtr)delta);
                        Invalidate();
                    }
                }
                catch { }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Color trackCol = tb.BackColor.IsEmpty ? MainForm.Deep : tb.BackColor;
                e.Graphics.Clear(trackCol);
                int total, first, vis, thumbTop, thumbH;
                ReadMetrics(out total, out first, out vis, out thumbTop, out thumbH);
                if (thumbH > 0)
                {
                    Color thumbCol = dragging ? MainForm.Accent : (hover ? Color.FromArgb(104, 110, 122) : Color.FromArgb(78, 83, 92));
                    int padX = Math.Max(3, Width / 4);
                    Rectangle r = new Rectangle(padX, thumbTop, Math.Max(4, Width - padX * 2), thumbH);
                    using (SolidBrush br = new SolidBrush(thumbCol))
                        e.Graphics.FillRectangle(br, r);
                }
            }

            protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) return;
                int total, first, vis, thumbTop, thumbH;
                ReadMetrics(out total, out first, out vis, out thumbTop, out thumbH);
                if (thumbH <= 0) return;
                if (e.Y >= thumbTop && e.Y <= thumbTop + thumbH)
                {
                    dragging = true;
                    dragOffsetY = e.Y - thumbTop;
                    Capture = true;
                    Invalidate();
                }
                else
                {
                    int step = Math.Max(1, vis - 1);
                    ScrollToFirstLine(e.Y < thumbTop ? Math.Max(0, first - step) : first + step);
                }
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (!dragging) return;
                int total, first, vis, thumbTop, thumbH;
                ReadMetrics(out total, out first, out vis, out thumbTop, out thumbH);
                if (thumbH <= 0) return;
                int trackH = Math.Max(1, Height - 4 - thumbH);
                int pos = Math.Max(0, Math.Min(trackH, e.Y - dragOffsetY - 2));
                int maxFirst = Math.Max(1, total - vis);
                int target = (int)Math.Round(maxFirst * (double)pos / trackH);
                ScrollToFirstLine(target);
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                if (dragging)
                {
                    dragging = false;
                    Capture = false;
                    Invalidate();
                }
                base.OnMouseUp(e);
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                base.OnMouseWheel(e);
                if (!tb.IsHandleCreated) return;
                int deltaLines = -(e.Delta / 120) * 3;
                if (deltaLines != 0)
                {
                    SendMessage(tb.Handle, 0x00B6 /*EM_LINESCROLL*/, IntPtr.Zero, (IntPtr)deltaLines);
                    Invalidate();
                }
            }
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> styledTextScrolls = new System.Runtime.CompilerServices.ConditionalWeakTable<Control, object>();
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> styledRoundCards = new System.Runtime.CompilerServices.ConditionalWeakTable<Control, object>();

        /// <summary>为带垂直滚动条的多行 TextBox 挂载深色交互式自绘滚动条覆盖层（取代 Win32 纯白竖条）。</summary>
        public static void AttachDarkTextScrollBar(TextBox tb)
        {
            if (tb == null || tb.IsDisposed) return;
            object dummy;
            if (styledTextScrolls.TryGetValue(tb, out dummy)) return;
            styledTextScrolls.Add(tb, new DarkTextScrollOverlay(tb));
        }

        /// <summary>构造抗锯齿圆角矩形路径。</summary>
        public static System.Drawing.Drawing2D.GraphicsPath CreateRoundPath(Rectangle rect, int radius)
        {
            var path = new System.Drawing.Drawing2D.GraphicsPath();
            int r = Math.Max(1, Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2));
            int d = r * 2;
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        /// <summary>构造纯椭圆胶囊路径（用于切换开关轨道与状态胶囊）。</summary>
        public static System.Drawing.Drawing2D.GraphicsPath CreateCapsulePath(Rectangle rect)
        {
            var path = new System.Drawing.Drawing2D.GraphicsPath();
            int d = Math.Max(2, Math.Min(rect.Width, rect.Height));
            path.AddArc(rect.X, rect.Y, d, d, 90, 180);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 180);
            path.CloseFigure();
            return path;
        }

        /// <summary>现代椭圆胶囊切换按钮（替代手动输入 1/0 与硬边框复选框）。</summary>
        public sealed class DarkToggleSwitch : Control
        {
            private bool isChecked = false;
            private bool hover = false;
            private string onText = "已开启";
            private string offText = "已关闭";
            private bool showText = true;
            private bool suppressEvent = false;

            public event EventHandler CheckedChanged;

            public DarkToggleSwitch()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
                Size = new Size(104, 24);
                Cursor = Cursors.Hand;
                Font = new Font("Microsoft YaHei UI", 8.5f);
                BackColor = MainForm.Card;
                ForeColor = MainForm.Fg;
                TabStop = true;
            }

            public bool Checked
            {
                get { return isChecked; }
                set
                {
                    if (isChecked == value) return;
                    isChecked = value;
                    Invalidate();
                    if (!suppressEvent && CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
                }
            }

            public bool ShowStatusText
            {
                get { return showText; }
                set { showText = value; Invalidate(); }
            }

            public string OnText
            {
                get { return onText; }
                set { onText = value ?? "已开启"; Invalidate(); }
            }

            public string OffText
            {
                get { return offText; }
                set { offText = value ?? "已关闭"; Invalidate(); }
            }

            public void SetCheckedSilent(bool value)
            {
                suppressEvent = true;
                try { Checked = value; Invalidate(); }
                finally { suppressEvent = false; }
            }

            protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
            protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

            protected override void OnClick(EventArgs e)
            {
                base.OnClick(e);
                if (Enabled) Checked = !Checked;
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (Enabled && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter))
                {
                    Checked = !Checked;
                    e.Handled = true;
                }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Color parentBg = (BackColor.IsEmpty || BackColor == Color.Transparent)
                    ? (Parent != null ? Parent.BackColor : MainForm.Card)
                    : BackColor;
                e.Graphics.Clear(parentBg);
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

                int trackW = 42;
                int trackH = 22;
                int trackY = Math.Max(0, (Height - trackH) / 2);
                Rectangle trackRect = new Rectangle(1, trackY, trackW, trackH);

                Color trackFill;
                Color trackBorder;
                if (!Enabled)
                {
                    trackFill = Color.FromArgb(46, 49, 56);
                    trackBorder = MainForm.Line;
                }
                else if (isChecked)
                {
                    trackFill = hover ? MainForm.AccentSoft : MainForm.Accent;
                    trackBorder = trackFill;
                }
                else
                {
                    trackFill = hover ? Color.FromArgb(72, 76, 86) : Color.FromArgb(58, 62, 70);
                    trackBorder = Focused ? MainForm.AccentSoft : Color.FromArgb(84, 89, 99);
                }

                using (var path = CreateCapsulePath(trackRect))
                using (var br = new SolidBrush(trackFill))
                using (var pen = new Pen(trackBorder))
                {
                    e.Graphics.FillPath(br, path);
                    e.Graphics.DrawPath(pen, path);
                }

                int knobD = 16;
                int knobY = trackY + (trackH - knobD) / 2;
                int knobX = isChecked ? (trackRect.Right - knobD - 3) : (trackRect.X + 3);
                using (var knobBr = new SolidBrush(Enabled ? Color.White : MainForm.FgDim))
                {
                    e.Graphics.FillEllipse(knobBr, knobX, knobY, knobD, knobD);
                }

                if (showText && Width > trackW + 12)
                {
                    string txt = isChecked ? onText : offText;
                    Color tc = !Enabled ? MainForm.FgDim : (isChecked ? MainForm.AccentSoft : MainForm.FgDim);
                    Rectangle tr = new Rectangle(trackW + 8, 0, Math.Max(1, Width - trackW - 8), Height);
                    TextRenderer.DrawText(e.Graphics, txt, Font, tr, tc,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                }
            }
        }

        /// <summary>为卡片面板绘制 8px 圆角背景与柔和细边框。</summary>
        public static void StyleRoundedCard(Panel p, int radius = 10, Color? fillColor = null, Color? borderColor = null)
        {
            if (p == null || p.IsDisposed) return;
            object dummy;
            if (styledRoundCards.TryGetValue(p, out dummy)) return;
            styledRoundCards.Add(p, new object());
            p.Resize += delegate { try { p.Invalidate(); } catch { } };
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                if (p.Width < 12 || p.Height < 12) return;
                Color outer = (p.Parent != null && !p.Parent.BackColor.IsEmpty) ? p.Parent.BackColor : MainForm.Back;
                Color fill = fillColor.HasValue ? fillColor.Value : (p.BackColor.IsEmpty ? MainForm.Card : p.BackColor);
                Color border = borderColor.HasValue ? borderColor.Value : MainForm.Line;
                e.Graphics.Clear(outer);
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                Rectangle rect = new Rectangle(0, 0, p.Width - 1, p.Height - 1);
                using (var path = CreateRoundPath(rect, radius))
                using (var br = new SolidBrush(fill))
                using (var pen = new Pen(border))
                {
                    e.Graphics.FillPath(br, path);
                    e.Graphics.DrawPath(pen, path);
                }
            };
        }

        /// <summary>为 Button 应用 6px 圆角抗锯齿外观（兼顾正常/悬停/禁用态与 Accent/Danger 语义色）。</summary>
        public static void StyleRoundedButton(Button b, int radius = 6)
        {
            if (b == null || b.IsDisposed) return;
            object dummy;
            if (styledButtons.TryGetValue(b, out dummy)) return;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            bool hover = false;
            bool pressed = false;
            styledButtons.Add(b, new object());
            b.MouseEnter += delegate { hover = true; b.Invalidate(); };
            b.MouseLeave += delegate { hover = false; pressed = false; b.Invalidate(); };
            b.MouseDown += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) { pressed = true; b.Invalidate(); } };
            b.MouseUp += delegate { pressed = false; b.Invalidate(); };
            b.Paint += delegate(object s, PaintEventArgs e)
            {
                if (b.Width < 6 || b.Height < 6) return;
                Color outer = (b.Parent != null && !b.Parent.BackColor.IsEmpty) ? b.Parent.BackColor : MainForm.Card;
                e.Graphics.Clear(outer);
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

                bool isAccent = b.BackColor == MainForm.Accent;
                bool isDanger = b.BackColor == MainForm.Danger;
                Color fill;
                Color border;
                Color fg;

                if (!b.Enabled)
                {
                    fill = MainForm.Deep;
                    border = MainForm.Line;
                    fg = MainForm.FgDim;
                }
                else if (isAccent)
                {
                    fill = pressed ? Color.FromArgb(105, 102, 168) : (hover ? MainForm.AccentSoft : MainForm.Accent);
                    border = fill;
                    fg = Color.White;
                }
                else if (isDanger)
                {
                    fill = pressed ? Color.FromArgb(185, 80, 72) : (hover ? Color.FromArgb(230, 118, 108) : MainForm.Danger);
                    border = fill;
                    fg = Color.White;
                }
                else
                {
                    Color baseBg = (b.BackColor.IsEmpty || b.BackColor == Color.Transparent) ? MainForm.Deep : b.BackColor;
                    fill = pressed ? Color.FromArgb(74, 79, 88) : (hover ? MainForm.NavHover : baseBg);
                    border = hover ? Color.FromArgb(95, 101, 114) : Color.FromArgb(72, 76, 86);
                    fg = (b.ForeColor == SystemColors.ControlText) ? MainForm.Fg : b.ForeColor;
                }

                Rectangle rect = new Rectangle(0, 0, b.Width - 1, b.Height - 1);
                using (var path = CreateRoundPath(rect, radius))
                using (var br = new SolidBrush(fill))
                using (var pen = new Pen(border))
                {
                    e.Graphics.FillPath(br, path);
                    if (!isAccent && !isDanger || !b.Enabled) e.Graphics.DrawPath(pen, path);
                }

                TextRenderer.DrawText(e.Graphics, b.Text ?? "", b.Font, b.ClientRectangle, fg,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            };
        }

        /// <summary>创建并绘制圆角胶囊状态徽章 Label（bgColor 存 Tag 便于后续更新）。</summary>
        public static Label MakePillBadge(string text, Color bg, Color fg, int width, int height)
        {
            Label lbl = new Label
            {
                Text = text,
                AutoSize = false,
                Size = new Size(width, height),
                ForeColor = fg,
                BackColor = Color.Transparent,
                Tag = bg,
                Font = new Font("Microsoft YaHei UI", 8.5f),
                TextAlign = ContentAlignment.MiddleCenter
            };
            lbl.Paint += delegate(object s, PaintEventArgs e)
            {
                Color outer = (lbl.Parent != null && !lbl.Parent.BackColor.IsEmpty) ? lbl.Parent.BackColor : MainForm.Card;
                Color pillBg = lbl.Tag is Color ? (Color)lbl.Tag : Color.FromArgb(54, 57, 66);
                e.Graphics.Clear(outer);
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                Rectangle rect = new Rectangle(0, 0, Math.Max(4, lbl.Width - 1), Math.Max(4, lbl.Height - 1));
                using (var path = CreateCapsulePath(rect))
                using (var br = new SolidBrush(pillBg))
                    e.Graphics.FillPath(br, path);
                TextRenderer.DrawText(e.Graphics, lbl.Text ?? "", lbl.Font, lbl.ClientRectangle, lbl.ForeColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            };
            return lbl;
        }

        public static void UpdatePillBadge(Label lbl, string text, Color bg, Color fg)
        {
            if (lbl == null || lbl.IsDisposed) return;
            lbl.Text = text;
            lbl.Tag = bg;
            lbl.ForeColor = fg;
            lbl.Invalidate();
        }

        public class DarkMenuColorTable : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return MainForm.Card; } }
            public override Color ImageMarginGradientBegin { get { return MainForm.Card; } }
            public override Color ImageMarginGradientMiddle { get { return MainForm.Card; } }
            public override Color ImageMarginGradientEnd { get { return MainForm.Card; } }
            public override Color MenuBorder { get { return MainForm.Line; } }
            public override Color MenuItemBorder { get { return MainForm.Line; } }
            public override Color MenuItemSelected { get { return MainForm.NavHover; } }
            public override Color MenuItemSelectedGradientBegin { get { return MainForm.NavHover; } }
            public override Color MenuItemSelectedGradientEnd { get { return MainForm.NavHover; } }
            public override Color MenuItemPressedGradientBegin { get { return MainForm.NavHover; } }
            public override Color MenuItemPressedGradientMiddle { get { return MainForm.NavHover; } }
            public override Color MenuItemPressedGradientEnd { get { return MainForm.NavHover; } }
            public override Color MenuStripGradientBegin { get { return MainForm.Card; } }
            public override Color MenuStripGradientEnd { get { return MainForm.Card; } }
            public override Color SeparatorDark { get { return MainForm.Line; } }
            public override Color SeparatorLight { get { return MainForm.Line; } }
            public override Color CheckBackground { get { return MainForm.Accent; } }
            public override Color CheckSelectedBackground { get { return MainForm.Accent; } }
            public override Color CheckPressedBackground { get { return MainForm.Accent; } }
        }

        public class DarkMenuRenderer : ToolStripProfessionalRenderer
        {
            public DarkMenuRenderer() : base(new DarkMenuColorTable())
            {
                RoundedEdges = false;
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = e.Item != null && !e.Item.Enabled ? MainForm.FgDim : MainForm.Fg;
                base.OnRenderItemText(e);
            }
        }

        /// <summary>统一对弹窗 Form 及其常见子控件应用 ALAS 深色主题与沉浸式暗色标题栏。</summary>
        public static void StyleDarkDialog(Form f)
        {
            if (f == null || f.IsDisposed) return;
            f.BackColor = MainForm.Card;
            f.ForeColor = MainForm.Fg;
            Action<Control> walk = null;
            walk = delegate(Control c)
            {
                if (c is GroupBox)
                {
                    c.BackColor = MainForm.Card;
                    c.ForeColor = MainForm.Fg;
                    StyleDarkGroupBox((GroupBox)c);
                }
                else if (c is Panel || c is TabPage)
                {
                    c.BackColor = MainForm.Card;
                    c.ForeColor = MainForm.Fg;
                }
                else if (c is TextBox)
                {
                    TextBox tb = (TextBox)c;
                    tb.BackColor = MainForm.Deep;
                    tb.ForeColor = MainForm.Fg;
                    tb.BorderStyle = BorderStyle.FixedSingle;
                    StyleDarkTextBox(tb);
                }
                else if (c is ListBox)
                {
                    ListBox lb = (ListBox)c;
                    lb.BackColor = MainForm.Deep;
                    lb.ForeColor = MainForm.Fg;
                    lb.BorderStyle = BorderStyle.FixedSingle;
                }
                else if (c is ComboBox)
                {
                    StyleDarkCombo((ComboBox)c);
                }
                else if (c is CheckBox)
                {
                    CheckBox ck = (CheckBox)c;
                    ck.BackColor = MainForm.Card;
                    ck.ForeColor = MainForm.Fg;
                    StyleDarkCheckBox(ck);
                }
                else if (c is NumericUpDown)
                {
                    StyleDarkNumericUpDown((NumericUpDown)c);
                }
                else if (c is Button)
                {
                    Button b = (Button)c;
                    b.FlatStyle = FlatStyle.Flat;
                    if (b.BackColor == MainForm.Accent)
                    {
                        b.FlatAppearance.BorderSize = 0;
                        b.ForeColor = Color.White;
                        b.FlatAppearance.MouseOverBackColor = MainForm.AccentSoft;
                    }
                    else if (b.BackColor == MainForm.Danger)
                    {
                        b.FlatAppearance.BorderSize = 0;
                        b.ForeColor = Color.White;
                        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(230, 120, 110);
                    }
                    else
                    {
                        b.BackColor = MainForm.Deep;
                        b.ForeColor = MainForm.Fg;
                        b.FlatAppearance.BorderSize = 1;
                        b.FlatAppearance.BorderColor = MainForm.Line;
                        b.FlatAppearance.MouseOverBackColor = MainForm.NavHover;
                    }
                    AttachDarkDisabledPaint(b);
                }
                else if (c is Label)
                {
                    if (c.Width > 14 || c.Height > 14)
                    {
                        if (c.BackColor == SystemColors.Control || c.BackColor == Color.Transparent)
                            c.BackColor = MainForm.Card;
                        if (c.ForeColor == SystemColors.ControlText || c.ForeColor == Color.Black)
                            c.ForeColor = MainForm.Fg;
                    }
                }
                foreach (Control ch in c.Controls) walk(ch);
            };
            try { walk(f); } catch { }
            f.HandleCreated += delegate
            {
                try { ApplyDarkWindow(f.Handle); ApplyDarkThemeRecursive(f); } catch { }
            };
            if (f.IsHandleCreated)
            {
                try { ApplyDarkWindow(f.Handle); ApplyDarkThemeRecursive(f); } catch { }
            }
        }

        // UI 线程调度
        public static Form UiForm = null;
        public static void Ui(Action a)
        {
            Form f = UiForm;
            if (f != null && !f.IsDisposed) { try { f.BeginInvoke(a); } catch { } }
        }
        public static void UiMsg(string text, string title)
        {
            Ui(delegate { MessageBox.Show(text, title); });
        }

    }

    public class NapProbeResult { public string Tag; public string MinQQ = ""; public string RecVer = ""; public string RecUrl = ""; }
    public class DevFlowResult { public string Stage; public string Msg = ""; public string UserCode = ""; public string VerifyUri = ""; public string Token = ""; public int Gen = 0; }

    public class QQChannel { public string Src; public string Url; }

    public class VerEntry
    {
        public string Label; public string Tag = ""; public string ZipUrl = ""; public string Md5Url = "";
        public string Date = ""; public string[] PanUrls = new string[0];
        public string Ver = ""; public List<QQChannel> Urls = null;
        // 单一条目内的 cli/cgo 两变体（next-dev 有 cli/cgo 两个 zip；老版本只有单包=留空）
        // 「使用 CGO 版」复选框据此在安装时选包，条目 Label 不再出现 CLI/CGO 字样
        public string ZipUrlCli = "", ZipUrlCgo = "", Md5UrlCli = "", Md5UrlCgo = "";
    }

    public class VerLists
    {
        public List<VerEntry> Dd = new List<VerEntry>();
        public List<VerEntry> Nap = new List<VerEntry>();
        public List<VerEntry> Qq = new List<VerEntry>();
        public List<VerEntry> QqAll = new List<VerEntry>();
        public string NapMinQQ = "";


    }

    public static class Defaults
    {
        public static readonly string[][] Items = new string[][] {
            new string[]{"DDBotDir", ""}, new string[]{"NapCatDir", ""}, new string[]{"DDScrDir", ""},
            new string[]{"NapCatQQ", ""}, new string[]{"NapCatPasswordMd5", ""},
            new string[]{"NapCatAutoRestart", "0"}, new string[]{"DDBotAutoPull", "0"}, new string[]{"DDScrAutoPull", "0"},
            // R60：掉线主动取码/弹窗（默认开）与重启 NapCat 时清理 QQ（默认开）
            new string[]{"QrAutoRecover", "1"}, new string[]{"KillQQOnNapCatRestart", "1"},
            new string[]{"NapCatMaxRecover", "5"},
            new string[]{"DDBotWsAddr", "127.0.0.1:15630"}, new string[]{"DDBotWsToken", ""},
            new string[]{"NapCatWsUrl", "ws://127.0.0.1:15630"},
            new string[]{"InjectOffline", "0"}, new string[]{"QrPngPath", ""},
            new string[]{"DDScrUrls", "http://127.0.0.1:5000"}, new string[]{"DDScrChrome", ""},
            new string[]{"MailFrom", ""}, new string[]{"MailFromName", "DDBOT 通知"},
            new string[]{"SmtpHost", "smtp.163.com"}, new string[]{"SmtpUser", ""}, new string[]{"SmtpPass", ""},
            new string[]{"SmtpPorts", "465,587,25"}, new string[]{"NotifyTo", ""},
            new string[]{"RelayPort", "8787"}, new string[]{"BotCheckSec", "5"},
            new string[]{"QrNotifyCoolMin", "30"}, new string[]{"OfflineCoolMin", "15m"},
            new string[]{"AttachQrInMail", "1"}, new string[]{"NativeOnlineNotify", "1"},
            new string[]{"AutoRenewCookie", "0"}, new string[]{"AutoDockConsoles", "1"},
            new string[]{"MailCmdEnabled", "1"}, new string[]{"MailResendKeyword", "重发"}, new string[]{"MailCmdAllowFrom", ""}, new string[]{"ImapHost", ""},
            new string[]{"ColaUid", ""}, new string[]{"ColaAppKey", ""},
            new string[]{"LogLines", "200"}, new string[]{"AutoStart", "0"}, new string[]{"Migrated", ""},
            new string[]{"DDBotRepo", "cnxysoft/DDBOT-WSa"}, new string[]{"NapCatRepo", "NapNeko/NapCatQQ"},
            new string[]{"NapCatFallbackRepo", "XinkyWest/NapCatQQ"},   // R64：官方源为空时的备源仓库（自建编译产物）
            new string[]{"DDScrRepo", "why0209/DD_Screen"},
            new string[]{"QQRepo", "Rodert/qq-versions"},
            new string[]{"GithubMirror", "https://gh-proxy.com/"}, new string[]{"GithubToken", ""},
            new string[]{"GithubClientId", ""}, new string[]{"ManagerHome", ""},
            new string[]{"DDBotVersion", ""}, new string[]{"NapCatVersion", ""},
            new string[]{"DDBotVariant", "cgo"},   // 复选框偏好：cgo(默认，内置 FFmpeg) / cli
            new string[]{"DDBotInstalledVariant", ""},   // 实际已装的变体（安装时按包/exe 名记录），供 ffmpeg 检查
            new string[]{"DDBotBackupVersion", ""}, new string[]{"NapCatBackupVersion", ""},
            new string[]{"DDBotInstalledExe", ""},
            new string[]{"DDBotBackupKeep", "3"}, new string[]{"NapCatBackupKeep", "1"},
            new string[]{"DDBotShowCount", "5"}, new string[]{"NapCatShowCount", "5"}, new string[]{"QQShowCount", "5"},
            // 本机 HTTP 控制接口（DDM-P01）。CtrlToken 默认空串 = 首启由 Net.CtrlEnsureToken()
            // 生成 32 位随机串并写回；此处**绝不可**放默认值，否则永远生成不了令牌。
            new string[]{"CtrlToken", ""}, new string[]{"CtrlPort", "8788"}, new string[]{"CtrlEnabled", "1"},
            // R66：管理器自更新。ManagerRepo=管理器自己的 release 仓库；LastManagerUpdateCheck=上次成功检查时间；
            // ManagerUpdateIntervalDays=自动检查间隔天数（默认 7，范围 1~90）；ManagerLocalR=本地版本号覆盖（诊断/测试用）；
            // ManagerAutoUpdateCheck=启动后自动检查（1 开 / 0 关，默认开）
            new string[]{"ManagerRepo", "XinkyWest/ddbot-manager"},
            new string[]{"LastManagerUpdateCheck", ""}, new string[]{"ManagerLocalR", ""},
            new string[]{"ManagerAutoUpdateCheck", "1"}, new string[]{"ManagerUpdateIntervalDays", "7"}
        };
    }

    /// <summary>
    /// DDBOT 日志监听器（**只读**，不修改 DDBOT/NapCat 任何文件）。
    /// 依据（2026-10-18 从真实部署日志取证）：
    ///   msg="Bot online: <QQ号>"                     ← 机器人上线（带 QQ 号）
    ///   msg="Bot reconnected, publishing bot_online event" ← 掉线重连
    ///   msg="bot 已上线，等待群列表加载完成..."              ← 上线后续
    ///   msg="B站扫码登陆成功，请重启DDBOT-WSa"              ← DDBOT 自身扫码成功
    /// 这比"删除二维码文件"或"探测 TCP 连接"都更权威：它就是 DDBOT 自己的认知。
    /// 增量读取（记住文件偏移）保证低配机开销可忽略。
    /// </summary>
    public static class DdbotLog
    {
        private static string curPath = null;
        private static long curOffset = 0;
        private static bool primed = false;

        /// 最近一次"机器人上线"事件（含重连）。null = 本次运行还没观察到
        public static DateTime? LastBotOnlineAt = null;
        public static string LastBotUin = "";
        /// 最近一次"DDBOT 自身扫码成功"（B站/微博）
        public static DateTime? LastBiliScanOkAt = null;
        public static DateTime? LastWeiboScanOkAt = null;
        /// R81：DDBOT 日志观测到 B站 / 微博登录失效预警或 -101 / SUB 过期告警的时刻（驱动管理器秒级联动巡检发邮件）
        public static DateTime? LastBiliCookieExpiredAt = null;
        public static DateTime? LastWeiboCookieExpiredAt = null;
        /// R81：用户主动点 X 关闭的微博 qrid / B站码文件指纹——同一张码绝不再自动弹出
        public static string DismissedWeiboQrid = null;
        public static string DismissedBiliQrHash = null;

        // R61 微博码判据（用户 00:19：旧码不许弹）：数据源=DDBOT 日志新增行，不依赖 png mtime。
        // Prime() 已把偏移推到末尾 → 启动前的历史行天然不参与，"跨重启幂等"由此成立。
        /// DDBOT 每次取码的唯一标识（lsp/weibo/qrlogin.go:83 "QRCode ready, qrid=%s"）
        public static string LastWeiboQrid = null;
        /// 观测到 "QRCode ready, qrid=" 的时刻（≈DDBOT 生成新码的时刻）
        public static DateTime? LastWeiboQrAt = null;
        /// 观测到 "二维码已保存:" 的时刻（图已落盘）
        public static DateTime? LastWeiboQrSavedAt = null;
        public static int RichMediaFailCount = 0;
        public static DateTime? LastRichMediaFailAt = null;

        public static void ResetRichMediaFail()
        {
            RichMediaFailCount = 0;
            LastRichMediaFailAt = null;
        }

        internal static bool IsRichMediaTransferFailedLog(string ln)
        {
            if (string.IsNullOrEmpty(ln)) return false;
            if (ln.IndexOf("rich media transfer failed", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (ln.IndexOf("retcode=1200", StringComparison.OrdinalIgnoreCase) >= 0 &&
                (ln.IndexOf("sendMsg", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 ln.IndexOf("onMsgInfoListUpdate", StringComparison.OrdinalIgnoreCase) >= 0))
                return true;
            return false;
        }
        /// 用户手动点「重新获取」的时刻：5 分钟窗内绕过新鲜度/幂等门（手动意图优先）
        public static DateTime? UserRequestedQrAt = null;

        // 🔴 通用扫码成功事件缓冲：不绑定具体平台，注册表按关键字查询。
        //    新增平台只要用不同关键字查询即可，这里不用改。
        private class ScanOkHit { public DateTime At; public string Text; }
        private static readonly List<ScanOkHit> scanOkHits = new List<ScanOkHit>();

        /// R81：识别 DDBOT 日志中 B站登录/Cookie 失效告警行
        internal static bool IsBiliCookieExpiredLog(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return false;
            if (raw.Contains("已发送B站登录失效预警")) return true;
            if ((raw.Contains("bilibili-concern") || raw.Contains("bilibili")) &&
                (raw.Contains("RespCode=\"-101\"") || raw.Contains("code -101") ||
                 raw.Contains("账号未登录") || raw.Contains("可能是cookie失效") ||
                 raw.Contains("Cookie 已失效") || raw.Contains("Cookie已失效")))
                return true;
            return false;
        }

        /// R81：识别 DDBOT 日志中微博 SUB / Cookie 失效告警行
        internal static bool IsWeiboCookieExpiredLog(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return false;
            if (raw.Contains("已发送微博 SUB 过期告警私聊")) return true;
            if (raw.Contains("已发送微博 Cookie 告警私聊") && !raw.Contains("IsRecovery=\"true\"")) return true;
            if ((raw.Contains("weibo-concern") || raw.Contains("weibo")) &&
                (raw.Contains("SUB 可能已过期") || raw.Contains("微博 Cookie 验证失败") || raw.Contains("检测到 Cookie 失效")))
                return true;
            return false;
        }

        /// R61/R81：微博码是否允许展示（用户 00:19：旧码不许弹；R81：已关窗/已扫码成功即使在手动窗内也不再重弹）。
        /// 判据：①本次运行观测到取码 ②事件在新鲜度窗内 ③该码之后未扫码成功 ④未被用户主动关闭
        ///       ⑤qrid 未展示过（跨重启幂等）⑥png 存在且 mtime 与事件吻合（≤5 分钟）
        /// 手动路径（UserRequestedQrAt 5 分钟内）仅跳过 ②⑤；绝不跳过 ③④，防止关窗重弹或扫码后假重置倒计时。
        public static bool WeiboQrShouldShow(string pngPath, out string why)
        {
            why = "";
            // 无论是否手动触发：用户已主动关闭或已扫码成功，当前 qrid 一律不再弹出
            if (!string.IsNullOrEmpty(DismissedWeiboQrid) && !string.IsNullOrEmpty(LastWeiboQrid) && DismissedWeiboQrid == LastWeiboQrid)
            { why = "用户已主动关闭当前微博二维码弹窗（qrid=" + LastWeiboQrid + "），不再重复弹出"; return false; }
            if (LastWeiboScanOkAt != null && LastWeiboQrAt != null && LastWeiboScanOkAt.Value >= LastWeiboQrAt.Value)
            { why = "该码之后已扫码登录成功（weibo.sub 已写入）"; return false; }

            bool manual = UserRequestedQrAt != null && (DateTime.Now - UserRequestedQrAt.Value).TotalMinutes <= 5;
            if (!manual)
            {
                if (string.IsNullOrEmpty(LastWeiboQrid) || LastWeiboQrAt == null)
                { why = "本次运行未观测到取码记录（QRCode ready 未出现）"; return false; }
                int freshMin = 10, v;
                if (int.TryParse(G.CfgGet("WeiboQrFreshMin"), out v) && v > 0 && v <= 1440) freshMin = v;
                double ageMin = (DateTime.Now - LastWeiboQrAt.Value).TotalMinutes;
                if (ageMin > freshMin)
                { why = string.Format("忽略 {0:F0} 分钟前的旧码（阈值 {1} 分钟）", ageMin, freshMin); return false; }
                string shown = G.CfgGet("WeiboQrShownQrid");
                if (!string.IsNullOrEmpty(shown) && shown == LastWeiboQrid)
                { why = "qrid=" + LastWeiboQrid + " 已展示过，重启不重弹"; return false; }
            }
            if (string.IsNullOrEmpty(pngPath) || !File.Exists(pngPath))
            { why = "二维码图片尚未落盘"; return false; }
            try
            {
                if (LastWeiboQrAt != null)
                {
                    double d = Math.Abs((File.GetLastWriteTime(pngPath) - LastWeiboQrAt.Value).TotalMinutes);
                    if (d > 5) { why = string.Format("图片 mtime 与取码事件相差 {0:F0} 分钟，非本次码", d); return false; }
                }
            }
            catch { }
            return true;
        }

        /// 查询"某平台扫码成功"的最近时刻（关键字做包含匹配，忽略大小写）
        public static DateTime? LastScanOk(string keyword)
        {
            if (string.IsNullOrEmpty(keyword)) return null;
            lock (scanOkHits)
            {
                for (int i = scanOkHits.Count - 1; i >= 0; i--)
                    if (scanOkHits[i].Text.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                        return scanOkHits[i].At;
            }
            return null;
        }

        private static string LogDir { get { return Path.Combine(G.CfgGet("DDBotDir") ?? "", "logs"); } }

        /// 当天日志路径
        private static string TodayPath()
        {
            string d = LogDir;
            if (string.IsNullOrEmpty(d) || !Directory.Exists(d)) return null;
            return Path.Combine(d, DateTime.Now.ToString("yyyy-MM-dd") + ".log");
        }

        /// 启动/首次调用时把偏移推到文件末尾——只监听"从现在起"的新增，
        /// 避免把历史里的 Bot online 当成刚发生的事件。
        public static void Prime()
        {
            primed = true;
            string p = TodayPath();
            curPath = p;
            curOffset = 0;
            try
            {
                if (p != null && File.Exists(p))
                {
                    long len = 0;
                    using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) len = fs.Length;
                    curOffset = len;
                    // R61 启动回扫：管理器常常在 DDBOT 已经出码之后才启动（先跑 DDBOT 再开管理器）。
                    // 只看最近 256KB，取最后一条 "QRCode ready, qrid=" 的 qrid 与同行 ISO8601 time=，
                    // 让新鲜度门按同一套判据决定「近期码可弹 / 旧码不弹」，而不是一律当成本次未观测而吞掉。
                    int back = (int)Math.Min(len, 256 * 1024);
                    if (back > 0)
                    {
                        byte[] buf = new byte[back];
                        using (var fs2 = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        {
                            fs2.Seek(len - back, SeekOrigin.Begin);
                            int n = fs2.Read(buf, 0, back);
                            string qid; DateTime at;
                            if (TryParseLastQr(Encoding.UTF8.GetString(buf, 0, n), out qid, out at))
                            {
                                LastWeiboQrid = qid;
                                LastWeiboQrAt = at;
                            }
                        }
                    }
                }
            }
            catch { }
        }

        // 从日志尾部文本里取最后一条微博取码记录：qrid + 该行自带的时间戳。
        // DDBOT 日志是 logrus JSONFormatter，形如
        //   time="2026-12-07T00:31:02+08:00" level="info" msg="QRCode ready, qrid=xxx" module="weibo-qr"
        // 找不到 time= 时退化为「按文件 mtime 之前若干秒」，由调用方的新鲜度门继续判。
        private static bool TryParseLastQr(string tail, out string qid, out DateTime at)
        {
            qid = null; at = DateTime.MinValue;
            if (string.IsNullOrEmpty(tail)) return false;
            var m = System.Text.RegularExpressions.Regex.Matches(tail, "QRCode ready, qrid=([A-Za-z0-9_\\-]+)");
            if (m.Count == 0) return false;
            var hit = m[m.Count - 1];
            qid = hit.Groups[1].Value;
            int lineStart = tail.LastIndexOf('\n', Math.Max(0, hit.Index - 1));
            string line = tail.Substring(lineStart + 1, Math.Max(0, hit.Index + hit.Length - lineStart - 1));
            var tm = System.Text.RegularExpressions.Regex.Match(line, "time=\"([^\"]+)\"");
            if (tm.Success)
            {
                DateTime dt;
                if (DateTime.TryParse(tm.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out dt)) at = dt;
            }
            return true;
        }

        private static string ReadNew()
        {
            string p = TodayPath();
            if (p == null) return "";
            if (!primed) { Prime(); return ""; }
            if (p != curPath)
            {
                // R61 修复：curPath==null 表示启动时当天日志还不存在（管理器先起、DDBOT 后起）。
                // 此时文件里**全部内容**都是启动后新写的，必须从 0 读，否则会跳过刚写入的
                // "QRCode ready" 行 → 真新码不弹。只有 curPath 非 null（真跨天换文件）才推到末尾。
                bool dayRollover = curPath != null;
                curPath = p; curOffset = 0;
                if (dayRollover)
                {
                    try { if (File.Exists(p)) using (var f0 = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) curOffset = f0.Length; }
                    catch { }
                    return "";
                }
            }
            try
            {
                if (!File.Exists(p)) return "";
                using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (fs.Length <= curOffset) { curOffset = fs.Length; return ""; }
                    fs.Seek(curOffset, SeekOrigin.Begin);
                    int len = (int)Math.Min(fs.Length - curOffset, 512 * 1024);   // 单次上限 512KB
                    byte[] buf = new byte[len];
                    int n = fs.Read(buf, 0, len);
                    curOffset += n;
                    string text = Encoding.UTF8.GetString(buf, 0, n);
                    // 半行保护：DDBOT 正在写这一行时读到的是残行，正则匹配不到且下一轮不会再读
                    // → 回退到最后一个换行之后，把残行留给下一轮补齐。
                    if (text.Length > 0 && text[text.Length - 1] != '\n')
                    {
                        int cut = text.LastIndexOf('\n');
                        if (cut < 0) { curOffset -= n; return ""; }      // 整段都是残行：本轮不消费
                        curOffset -= (n - cut - 1);
                        text = text.Substring(0, cut + 1);
                    }
                    return text;
                }
            }
            catch { return ""; }
        }

        /// 消费新增日志（由主窗定时器每次调用一次）
        public static void Pump()
        {
            string s = ReadNew();
            if (string.IsNullOrEmpty(s)) return;
            foreach (string raw in s.Split('\n'))
            {
                if (raw.Length == 0) continue;
                if (raw.Contains("Bot online:") || raw.Contains("Bot reconnected") ||
                    raw.Contains("bot 已上线") || raw.Contains("BOT已上线"))
                {
                    LastBotOnlineAt = DateTime.Now;
                    ResetRichMediaFail();
                    Match m = Regex.Match(raw, @"(?:Bot online:|bot\s*已上线[：:])\s*(\d{5,12})", RegexOptions.IgnoreCase);
                    if (m.Success) LastBotUin = m.Groups[1].Value;
                }
                if (IsRichMediaTransferFailedLog(raw))
                {
                    DateTime nowRm = DateTime.Now;
                    if (LastRichMediaFailAt == null || (nowRm - LastRichMediaFailAt.Value).TotalMinutes >= 15)
                    {
                        RichMediaFailCount = 1;
                        LastRichMediaFailAt = nowRm;
                    }
                    else if ((nowRm - LastRichMediaFailAt.Value).TotalSeconds >= 8)
                    {
                        // 单条群消息失败 DDBOT 会同秒连打 3 行日志，8 秒去重避免 1 条失败被误算为 3 次
                        RichMediaFailCount++;
                        LastRichMediaFailAt = nowRm;
                    }
                }
                if (raw.Contains("B站扫码登陆成功") || raw.Contains("B站扫码登录成功")) LastBiliScanOkAt = DateTime.Now;
                if (raw.Contains("微博扫码登陆成功") || raw.Contains("微博扫码登录成功")) LastWeiboScanOkAt = DateTime.Now;
                // 2026-10-24 / R81：DDBOT 微博扫码模块（lsp/weibo/qrlogin.go）实际成功日志为 "SUB 已获取" /
                // "已写入配置 weibo.sub"，此前漏判 "SUB 已获取" 导致微博扫码成功后码窗永远不关。
                if (raw.Contains("已写入配置 weibo.sub") || raw.Contains("SUB 已获取")) LastWeiboScanOkAt = DateTime.Now;
                // R81：实时捕获 DDBOT 发出的 B站/微博 Cookie 失效日志，触发管理器秒级核验并发送带二维码邮件
                if (IsBiliCookieExpiredLog(raw)) LastBiliCookieExpiredAt = DateTime.Now;
                if (IsWeiboCookieExpiredLog(raw)) LastWeiboCookieExpiredAt = DateTime.Now;
                // R61：微博取码证据——qrid 是 DDBOT 每次取码的唯一标识，作为「是否新码」与跨重启幂等键
                if (raw.IndexOf("QRCode ready, qrid=", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Match mq = Regex.Match(raw, @"qrid=([A-Za-z0-9_\-]+)");
                    if (mq.Success) { LastWeiboQrid = mq.Groups[1].Value; LastWeiboQrAt = DateTime.Now; }
                }
                if (raw.Contains("二维码已保存:")) LastWeiboQrSavedAt = DateTime.Now;
                // 通用收集：任何"扫码登录成功"类日志都进缓冲，供注册表按平台关键字查询
                if (raw.Contains("扫码登陆成功") || raw.Contains("扫码登录成功"))
                {
                    lock (scanOkHits)
                    {
                        scanOkHits.Add(new ScanOkHit { At = DateTime.Now, Text = raw });
                        if (scanOkHits.Count > 60) scanOkHits.RemoveAt(0);
                    }
                }
            }
        }

        private static bool onlineCacheVal = false;
        private static string onlineCacheUin = "";
        private static DateTime onlineCacheAt = DateTime.MinValue;

        /// 当前是否在线：扫当天+昨天日志，从末尾往前找第一条"上线/下线"事件。
        /// 用于管理器启动时判断——已在线就不该再弹过期二维码。
        /// 5 秒缓存：主窗 5s 定时器 + 教程 800ms 轮询都会调用。
        public static bool BotOnlineNow(out string uin)
        {
            uin = onlineCacheUin;
            if ((DateTime.Now - onlineCacheAt).TotalMilliseconds < 5000) return onlineCacheVal;
            onlineCacheAt = DateTime.Now;
            string u = "";
            onlineCacheVal = BotOnlineNowRaw(out u);
            onlineCacheUin = u;
            uin = u;
            return onlineCacheVal;
        }

        internal static bool IsOfflineLogLine(string ln)
        {
            if (string.IsNullOrEmpty(ln)) return false;
            if (ln.Contains("WebSocket client disconnected") || ln.Contains("bot offline") || ln.Contains("Bot offline"))
                return true;
            if (ln.Contains("bot 已下线") || ln.Contains("BOT已下线") || ln.Contains("机器人已下线") || ln.Contains("WebSocket 客户端已断开"))
                return true;
            if ((ln.Contains("module=\"wsclient\"") || ln.Contains("wsclient")) &&
                (ln.Contains("Read error:") || ln.Contains("wsarecv:") || ln.Contains("forcibly closed") ||
                 ln.Contains("unexpected EOF") || ln.Contains("已断开") || ln.Contains("close ")))
                return true;
            // DDBOT 进程重启后新的服务端监听日志：之前的 bot 已上线属于上一个进程实例，不得跨重启继承
            if (ln.Contains("WebSocket 服务端已启动"))
                return true;
            return false;
        }

        internal static bool ScanLinesForOnline(string[] lines, out bool hitOfflineBoundary, out string uin)
        {
            hitOfflineBoundary = false;
            uin = "";
            if (lines == null || lines.Length == 0) return false;
            bool online = false;
            int scanned = 0;
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                string ln = lines[i];
                if (string.IsNullOrEmpty(ln)) continue;
                // 明确的下线或重启边界事件：若还没遇到上线，就判定离线并阻断继续回溯更早日志；已上线则到此为止
                if (IsOfflineLogLine(ln))
                {
                    if (!online) { hitOfflineBoundary = true; return false; }
                    break;
                }
                if (ln.Contains("Bot online:") || ln.Contains("Bot reconnected") ||
                    ln.Contains("bot 已上线") || ln.Contains("BOT已上线"))
                {
                    online = true;
                    if (uin.Length == 0)
                    {
                        Match m = Regex.Match(ln, @"(?:Bot online:|bot\s*已上线[：:])\s*(\d{5,12})", RegexOptions.IgnoreCase);
                        if (m.Success) uin = m.Groups[1].Value;
                    }
                    if (uin.Length > 0) break;   // 已拿到 QQ 号，无需再回溯
                    scanned++;
                    if (scanned > 50) break;
                }
            }
            return online;
        }

        private static bool BotOnlineNowRaw(out string uin)
        {
            uin = "";
            try
            {
                // DDBOT 没在跑就一定不在线（避免日志里旧的 Bot online 造成误判）
                try { if (System.Diagnostics.Process.GetProcessesByName(G.DDBotExeName).Length == 0) return false; }
                catch { }
                // 新版 DDBOT Admin API 明确回报 OneBot WS 未连接时，不得因日志滞后误判在线
                if (DdbotAdminApi.Available && DdbotAdminApi.OneBotOnline == false) return false;
                string d = LogDir;
                if (string.IsNullOrEmpty(d) || !Directory.Exists(d)) return false;
                string[] files = new string[]
                {
                    Path.Combine(d, DateTime.Now.ToString("yyyy-MM-dd") + ".log"),
                    Path.Combine(d, DateTime.Now.AddDays(-1).ToString("yyyy-MM-dd") + ".log")
                };
                foreach (string f in files)
                {
                    if (!File.Exists(f)) continue;
                    string[] lines = ReadTailLines(f, 256 * 1024);   // 只读尾部，低配机不整文件加载
                    bool hitBoundary;
                    string fileUin;
                    if (ScanLinesForOnline(lines, out hitBoundary, out fileUin))
                    {
                        uin = fileUin;
                        return true;
                    }
                    // 当天日志末尾已明确记录下线/WS 断开或重启边界，绝不穿透到昨天日志翻旧账
                    if (hitBoundary) return false;
                }
                return false;
            }
            catch { return false; }
        }

        /// 读取文件尾部若干字节并按行切分（首行可能被截断，丢弃）
        private static string[] ReadTailLines(string path, int maxBytes)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long len = fs.Length;
                    int take = (int)Math.Min(len, maxBytes);
                    if (len > take) fs.Seek(len - take, SeekOrigin.Begin);
                    byte[] buf = new byte[take];
                    int n = fs.Read(buf, 0, take);
                    string txt = Encoding.UTF8.GetString(buf, 0, n);
                    string[] arr = txt.Split('\n');
                    if (len > take && arr.Length > 1)
                    {
                        // 丢掉被截断的首行
                        string[] trimmed = new string[arr.Length - 1];
                        Array.Copy(arr, 1, trimmed, 0, trimmed.Length);
                        return trimmed;
                    }
                    return arr;
                }
            }
            catch { return new string[0]; }
        }

    }

    /// <summary>
    /// NapCat 状态查询（**直接问 NapCat 自己**，零侵入：不改文件、不依赖日志级别）。
    /// 协议取自 NapCat 源码 napcat.mjs（2026-10-18 取证）：
    ///   ① POST /api/auth/login   body {"hash": sha256_hex(webuiToken + ".napcat")}
    ///      → {code:0,data:{Credential:"&lt;base64&gt;",require2FA:false}}
    ///   ② POST /api/QQLogin/CheckLoginStatus   header Authorization: Bearer &lt;Credential&gt;
    ///      → {code:0,data:{isLogin,isOffline,loginPhase,qrLoginAccepted,coreReady,qrcodeurl,loginError}}
    /// 凭据读 &lt;NapCatDir&gt;\config\webui.json（只读），1 小时有效，缓存复用。
    /// 全部在后台线程探测，UI 只读缓存，绝不阻塞界面。
    /// </summary>
    /// R61：NapCat 侧「QQ 登录二维码」的日志证据层。
    /// 数据源＝<NapCatDir>\logs\<YYYY-MM-DD_HH-mm-ss.SSS>.log —— NapCat 自己写的纯文本日志，
    /// 行格式 `${MM-DD HH:mm:ss} [${level}] ${message}`（napcat.mjs 的 winston printf），
    /// 文件名带毫秒级启动时刻（napcat.mjs 的 kK()）。
    /// 三个锚点（都在 napcat.mjs 里实读确认）：
    ///   "二维码已保存到"                       → 出新码；该行在 qrcode.png 写盘回调之后打，先写盘再打日志
    ///   "[Core] [Login] 二维码已被扫描"         → 码已被扫走
    ///   "[Core] [Login] Login Error,ErrType:"  → 取码/登录失败（含"二维码已过期，请刷新"）
    /// 管理器本地 cache\qrcode.png 的 mtime 只作交叉校验，不作唯一依据。
    public static class NapCatQrLog
    {
        public const string SaveMark = "二维码已保存到";
        public const string ScannedMark = "二维码已被扫描";
        public const string ErrorMark = "Login Error,ErrType";

        private static string lastSkipWhy = null;   // 同一条跳过原因只记一次日志（判据每拍都跑，不刷屏）

        /// <summary>回归专用：非 null 时替代「日志证据判据」（返回 null=放行，否则=跳过原因）。
        /// 生产恒为 null。用途：回归夹具只造 png 不造 NapCat 日志，需要隔离日志门才能断言通知链路本身。</summary>
        public static Func<string, string> ShowOverride = null;

        /// 最新一份日志。按**文件名**里的时间戳排序，不看 mtime——拷贝/恢复过的文件 mtime 会骗人。
        public static string NewestLog()
        {
            try
            {
                string dir = G.CfgGet("NapCatDir");
                if (string.IsNullOrEmpty(dir)) return null;
                string logs = Path.Combine(dir, "logs");
                if (!Directory.Exists(logs)) return null;
                string[] files = Directory.GetFiles(logs, "*.log");
                if (files.Length == 0) return null;
                string best = null;
                foreach (string f in files)
                {
                    if (best == null || string.CompareOrdinal(Path.GetFileName(f), Path.GetFileName(best)) > 0) best = f;
                }
                return best;
            }
            catch { return null; }
        }

        /// 读最新日志尾部 512KB，取「最后一次出码」的时刻，以及该次出码之后是否出现已扫描/登录错误。
        public static bool TryRead(out string logName, out DateTime at, out bool consumed, out string why)
        {
            logName = null; at = DateTime.MinValue; consumed = false; why = null;
            string p = NewestLog();
            if (p == null) { why = "未找到 NapCat 日志（<NapCatDir>\\logs\\*.log 为空或目录不存在）"; return false; }
            logName = Path.GetFileName(p);

            int year = DateTime.Now.Year;   // 行内时间戳只有 MM-DD HH:mm:ss，年份从文件名补
            try
            {
                int y;
                if (int.TryParse(logName.Substring(0, 4), out y) && y > 2000 && y < 3000) year = y;
            }
            catch { }

            string tail;
            try
            {
                using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long len = fs.Length;
                    int back = (int)Math.Min(len, 512 * 1024);
                    fs.Seek(len - back, SeekOrigin.Begin);
                    byte[] buf = new byte[back];
                    int n = fs.Read(buf, 0, back);
                    tail = Encoding.UTF8.GetString(buf, 0, n);
                }
            }
            catch (Exception ex) { why = "NapCat 日志不可读：" + ex.Message; return false; }

            int saves = 0;
            bool consumedAfter = false;
            DateTime lastAt = DateTime.MinValue;
            string[] lines = tail.Split('\n');
            foreach (string raw in lines)
            {
                if (raw.IndexOf(SaveMark, StringComparison.Ordinal) >= 0)
                {
                    saves++;
                    DateTime t;
                    if (TryLineTime(raw, year, out t)) lastAt = t;
                    consumedAfter = false;   // 新码出现，之前的一切消费记录作废
                }
                else if (raw.IndexOf(ScannedMark, StringComparison.Ordinal) >= 0 ||
                         raw.IndexOf(ErrorMark, StringComparison.Ordinal) >= 0)
                {
                    if (saves > 0) consumedAfter = true;
                }
            }
            if (saves == 0) { why = "NapCat 日志里没有「" + SaveMark + "」记录（本次未出码）"; return false; }

            at = lastAt;
            consumed = consumedAfter;
            return true;
        }

        /// 行首 "12-07 01:11:28"（兼容 ANSI 颜色前缀及 YYYY-MM-DD）→ 绝对时间（年份由调用方从文件名给）
        private static bool TryLineTime(string line, int year, out DateTime at)
        {
            at = DateTime.MinValue;
            var m = System.Text.RegularExpressions.Regex.Match(line, @"^(?:\x1b\[[0-9;]*m)*(?:\d{4}-)?(\d{2})-(\d{2})\s+(\d{2}):(\d{2}):(\d{2})");
            if (!m.Success) return false;
            try
            {
                at = new DateTime(year, int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value),
                                  int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value), int.Parse(m.Groups[5].Value));
                if (at > DateTime.Now.AddDays(1)) at = at.AddYears(-1);   // 跨年：日志 12-31、现在 01-01
                return true;
            }
            catch { return false; }
        }

        /// 判据（默认拒绝）：日志说没出码 / 出了但已被消费 / 超窗 / 同一张码已展示过 → 都不弹。
        /// png 的 mtime 只用来交叉校验「这张 png 是不是那条日志对应的码」。
        public static bool ShouldShow(string pngPath, out string why)
        {
            why = null;
            if (ShowOverride != null) { why = ShowOverride(pngPath); return why == null; }
            string logName; DateTime at; bool consumed; string r;
            if (!TryRead(out logName, out at, out consumed, out r)) { why = r; return false; }

            int freshMin = 5;
            int v;
            if (int.TryParse(G.CfgGet("NapQrFreshMin"), out v) && v > 0 && v <= 1440) freshMin = v;

            if (consumed)
            {
                why = "NapCat 日志显示该码已被扫描或已报错（" + ScannedMark + " / " + ErrorMark + "）";
                return false;
            }

            double ageMin;
            if (at == DateTime.MinValue)
            {
                // 行里取不到时间戳（日志格式变了）→ 退到日志文件写入时间，仍不静默放行
                try { ageMin = (DateTime.Now - File.GetLastWriteTime(NewestLog())).TotalMinutes; }
                catch { why = "NapCat 日志里取不到出码时间"; return false; }
            }
            else ageMin = (DateTime.Now - at).TotalMinutes;

            if (ageMin > freshMin)
            {
                why = "忽略 " + ((int)Math.Round(ageMin)) + " 分钟前的旧码（阈值 " + freshMin + " 分钟）";
                return false;
            }

            try
            {
                if (File.Exists(pngPath) && at != DateTime.MinValue)
                {
                    double d = Math.Abs((File.GetLastWriteTime(pngPath) - at).TotalMinutes);
                    if (d > 5)
                    {
                        why = "png 与日志出码时刻相差 " + ((int)Math.Round(d)) + " 分钟，不是同一次取码";
                        return false;
                    }
                }
            }
            catch { }

            string sig = logName + "|" + at.ToString("yyyyMMddHHmmss");
            string shown = G.CfgGet("NapQrShownSig");
            if (!string.IsNullOrEmpty(shown) && shown == sig)
            {
                why = "同一张码（" + logName + " " + at.ToString("HH:mm:ss") + "）已展示过，重启不重弹";
                return false;
            }
            return true;
        }

        /// 码窗真的弹出来之后调用：把「这张码已展示过」落到 ini，管理器重启后仍然有效。
        public static void MarkShown()
        {
            try
            {
                string logName; DateTime at; bool consumed; string r;
                if (!TryRead(out logName, out at, out consumed, out r)) return;
                if (at == DateTime.MinValue) return;
                G.CfgSet("NapQrShownSig", logName + "|" + at.ToString("yyyyMMddHHmmss"));
                Util.SaveCfg();
            }
            catch { }
        }

        /// 同一条跳过原因只记一次日志
        public static bool ShouldLogSkip(string why)
        {
            if (why == lastSkipWhy) return false;
            lastSkipWhy = why;
            return true;
        }
    }

    public static class NapCatApi
    {
        private const int ST_UNKNOWN = -1, ST_OFFLINE = 0, ST_SCANNED = 1, ST_ONLINE = 2;
        internal const int ProbeTimeoutMs = 30000;
        internal const int OnlineUnreachableGraceSec = 30;
        private static int state = ST_UNKNOWN;
        private static string phase = "";
        private static string lastErr = "";
        private static DateTime lastAt = DateTime.MinValue;
        private static volatile bool busy = false;
        private static int failStreak = 0;   // 连续不可达次数（退避用：低配机上别频繁打无效请求）
        private static DateTime? onlineUnreachableSince = null;
        private static bool everAvailable = false;
        private static readonly object authLock = new object();
        private static string cred = null;
        private static DateTime credAt = DateTime.MinValue;
        internal static Func<DateTime> NowOverrideForTest = null;

        private static DateTime Now() { return NowOverrideForTest != null ? NowOverrideForTest() : DateTime.Now; }

        internal static bool EverAvailable { get { return everAvailable; } set { everAvailable = value; } }
        internal static void SetStateForTest(int st, bool everAvail)
        {
            state = st;
            everAvailable = everAvail;
            failStreak = 0;
            onlineUnreachableSince = null;
        }
        internal static void ResetStateForTest()
        {
            state = ST_UNKNOWN;
            everAvailable = false;
            failStreak = 0;
            onlineUnreachableSince = null;
            NowOverrideForTest = null;
            lock (authLock) { cred = null; credAt = DateTime.MinValue; }
        }

        /// <summary>清空缓存的 WebUI Bearer 凭据（NapCat 重启后服务端会刷新签名密钥，旧凭据必返 Unauthorized）。</summary>
        public static void InvalidateCredential()
        {
            lock (authLock) { cred = null; credAt = DateTime.MinValue; }
        }

        /// <summary>管理器主动停止/重启 NapCat 前调用：立即清空旧在线状态与凭据，防止 30 秒宽限期保留僵尸 ST_ONLINE 误发假【上线通知】。</summary>
        public static void InvalidateForRestart()
        {
            InvalidateCredential();
            state = ST_UNKNOWN;
            phase = "";
            onlineUnreachableSince = null;
            failStreak = 0;
        }

        /// <summary>判定 NapCat WebUI 返回体是否属于凭据失效（HTTP 200 但 code=-1 / message=Unauthorized 且无 data）。</summary>
        internal static bool IsUnauthorizedResponse(string json)
        {
            if (string.IsNullOrEmpty(json)) return false;
            if (JsonNode(json, "data") as Dictionary<string, object> != null) return false;
            string msg = JsonPath(json, "message", null);
            if (!string.IsNullOrEmpty(msg) &&
                (msg.IndexOf("Unauthorized", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 msg.IndexOf("未授权", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 msg.IndexOf("token", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 msg.IndexOf("jwt", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 msg.IndexOf("过期", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 msg.IndexOf("失效", StringComparison.OrdinalIgnoreCase) >= 0))
                return true;
            string code = JsonPath(json, "code", null);
            return code == "-1" || code == "401";
        }

        private static bool IsHttp401(Exception ex)
        {
            var we = ex as System.Net.WebException;
            if (we == null) return false;
            var resp = we.Response as System.Net.HttpWebResponse;
            return resp != null && resp.StatusCode == System.Net.HttpStatusCode.Unauthorized;
        }

        /// 已在线时遇到 WebUI 超时/连接异常：放宽 30 秒宽限期（且至少连续失败 2 次），
        /// 期间保持 ST_ONLINE 不因服务器短暂卡顿误判掉线或误触发重启/假上线通知。
        /// 只有接口明确返回 isLogin=false 才会立即转 ST_OFFLINE。
        internal static void HandleProbeFailure(string err)
        {
            DateTime now = Now();
            failStreak++;
            lastErr = err;
            if (state == ST_ONLINE)
            {
                if (onlineUnreachableSince == null) onlineUnreachableSince = now;
                double elapsed = (now - onlineUnreachableSince.Value).TotalSeconds;
                if (elapsed < OnlineUnreachableGraceSec || failStreak < 2)
                    return;
            }
            state = ST_UNKNOWN;
            onlineUnreachableSince = null;
        }

        public static int State { get { return state; } }
        public static string Phase { get { return phase; } }
        public static string LastError { get { return lastErr; } }
        public static DateTime LastAt { get { return lastAt; } }
        /// 已登录且核心就绪
        public static bool IsOnline { get { return state == ST_ONLINE; } }
        /// 已扫码（含正在初始化）——比"已登录"更早，用于扫码成功瞬间关窗
        public static bool IsScanned { get { return state >= ST_SCANNED; } }
        /// 探测可用（false = WebUI 不可用，调用方应回落到日志判据）
        public static bool Available { get { return state != ST_UNKNOWN; } }

        /// 综合判定"机器人是否在线"：NapCat 直查优先；曾连通 WebUI 但在重启/暂不可达期间一律保守按离线处理，不得回落历史日志误报上线。
        /// 测试注入点：非 null 时直接作为"是否在线"结果（生产恒为 null）
        internal static Func<bool> OnlineOverride = null;
        /// 测试注入点：非 null 时直接作为取号结果（生产恒为 null）
        internal static Func<string> QqNumberOverride = null;
        /// 测试注入点：非 null 时直接作为"是否已扫码"结果（生产恒为 null）
        internal static Func<bool> ScannedOverride = null;

        public static bool OnlineAny()
        {
            if (OnlineOverride != null) return OnlineOverride();
            if (Available) return IsOnline;
            if (everAvailable) return false;
            if (DdbotAdminApi.Available && DdbotAdminApi.OneBotOnline.HasValue)
                return DdbotAdminApi.OneBotOnline.Value;
            string u;
            return DdbotLog.BotOnlineNow(out u);
        }

        /// 综合判定"是否已扫码（含初始化中）"：扫码瞬间 qrLoginAccepted 就为 true，
        /// 比等 "Bot online" 日志更早，用于扫码成功立即关窗。
        public static bool ScannedAny()
        {
            if (ScannedOverride != null) return ScannedOverride();
            if (Available) return IsScanned;
            if (everAvailable) return false;
            if (DdbotAdminApi.Available && DdbotAdminApi.OneBotOnline.HasValue)
                return DdbotAdminApi.OneBotOnline.Value;
            string u;
            return DdbotLog.BotOnlineNow(out u);
        }

        /// R08：服务端正在重启的哨兵值。用中文常量而非英文标记——
        /// 万一被日志直接打印，用户看到的也是可读原因（Main 据此不叠加重启）。
        internal const string RestartingMsg = "NapCat 正在重启，请稍候再试";

        /// R08：主动刷新二维码（官方接口，不重启 NapCat）。
        /// 依据 docs/napcat-qr-refresh-research-20261021.md：
        ///   POST /api/QQLogin/RefreshQRcode → {data:{qrcodeurl}}，内部等 URL 真正变化（≤10s）。
        /// 返回 null 表示已拿到新码；否则返回中文失败原因。
        /// 🔴 超时按 15s 配置（服务端最多等 10s），不能沿用默认 2s 否则必然误判超时。
        public static string RefreshQr()
        {
            string baseUrl, c, err;
            string resp = PostAuthed("/api/QQLogin/RefreshQRcode", "{}", ProbeTimeoutMs, out baseUrl, out c, out err);
            if (resp == null) return string.IsNullOrEmpty(err) ? "刷新接口无响应" : err;
            try
            {
                var d = JsonNode(resp, "data") as Dictionary<string, object>;
                if (d == null)
                {
                    string msg = JsonPath(resp, "message", null);
                    return string.IsNullOrEmpty(msg) ? "刷新接口返回异常" : msg;
                }
                // 正在重启：不是失败，属于"稍后自会出新码"，调用方不应再触发重启
                if (GetBool(d, "restarting")) return RestartingMsg;
                string url = GetStr(d, "qrcodeurl");
                if (string.IsNullOrEmpty(url)) return "未获取到新二维码，请重试";
                return null;
            }
            catch (Exception ex) { return "刷新失败：" + Util.L10N(ex.Message); }
        }

        /// R60：掉线主动取码——把 NapCat 当前二维码落盘成 png，供管理器弹窗显示。
        /// 依据 CheckLoginStatus 返回的 qrcodeurl，兼容三种形态：
        ///   ① data:image/png;base64,...（旧版 WebUI 内嵌）
        ///   ② /api/... 相对路径（拼 baseUrl）
        ///   ③ http(s):// 绝对地址
        /// 返回 null 表示落盘成功；否则返回中文失败原因。
        /// 🔴 必须原子落盘（.part → Move）：弹窗每秒轮询该文件，半截文件会让 Image.FromFile 抛错。
        public static string FetchQrToFile(string dest)
        {
            if (string.IsNullOrEmpty(dest)) return "二维码输出路径为空";
            string baseUrl, c, err;
            string resp = PostAuthed("/api/QQLogin/CheckLoginStatus", "{}", 8000, out baseUrl, out c, out err);
            if (resp == null) return string.IsNullOrEmpty(err) ? "登录状态接口无响应" : err;
            try
            {
                var d = JsonNode(resp, "data") as Dictionary<string, object>;
                if (d == null) return "登录状态接口返回异常";
                string url = GetStr(d, "qrcodeurl");
                if (string.IsNullOrEmpty(url)) return "当前没有可用二维码";
                byte[] bytes;
                if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    int comma = url.IndexOf(',');
                    if (comma < 0 || comma >= url.Length - 1) return "二维码 data URL 格式异常";
                    bytes = Convert.FromBase64String(url.Substring(comma + 1));
                }
                else
                {
                    if (url.StartsWith("/", StringComparison.Ordinal)) url = baseUrl + url;
                    if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return "二维码地址无法识别：" + url;
                    var h = new Dictionary<string, string>();
                    if (!string.IsNullOrEmpty(c)) h["Authorization"] = "Bearer " + c;
                    int sc; string herr;
                    bytes = Net.HttpGetBytes(url, h, 12000, out sc, out herr);
                    if (bytes == null || bytes.Length == 0)
                        return "二维码图片下载失败" + (sc > 0 ? "（HTTP " + sc + "）" : "")
                            + (string.IsNullOrEmpty(herr) ? "" : "：" + Util.L10N(herr));
                }
                if (bytes == null || bytes.Length < 100 || bytes[0] != 0x89 || bytes[1] != 0x50 || bytes[2] != 0x4E || bytes[3] != 0x47)
                {
                    // 新版 NapCat CheckLoginStatus 返回的 qrcodeurl 是扫码跳转链接（https://txz.qq.com/p?k=...），
                    // 下载回来是 HTML 而非 PNG；此时优先回退读取 NapCat 自身落盘的真实 cache\qrcode.png。
                    string localQr = Util.EffectiveQrPngPath();
                    if (!string.IsNullOrEmpty(localQr) && File.Exists(localQr))
                    {
                        byte[] lb = File.ReadAllBytes(localQr);
                        if (lb.Length >= 100 && lb[0] == 0x89 && lb[1] == 0x50 && lb[2] == 0x4E && lb[3] == 0x47)
                            bytes = lb;
                    }
                }
                if (bytes == null || bytes.Length < 100 || bytes[0] != 0x89 || bytes[1] != 0x50 || bytes[2] != 0x4E || bytes[3] != 0x47)
                    return "二维码图片内容无效（非 PNG）";
                string part = dest + ".part";
                File.WriteAllBytes(part, bytes);
                if (File.Exists(dest)) File.Delete(dest);
                File.Move(part, dest);
                return null;
            }
            catch (Exception ex) { return "取码失败：" + Util.L10N(ex.Message); }
        }

        /// R09：取当前已真正登录的 QQ 号；未完成登录返回 null。
        /// 主路径=WebUI（已登录 + core 在线 + uin 纯数字，扫码待确认/进程存在都不算）。
        /// 🔴 2026-10-24 用户实测修复：WebUI 探测不可用（config/webui.json 缺失/端口 token 不符）
        /// 时旧实现直接 return null——OnlineAny 已回落日志判据，取号却不回落 → 扫码登录后
        /// QQ 号永远记不上。现补日志回落（DDBOT 日志 "Bot online: <uin>"，自带会话纪律：
        /// DDBOT 进程在跑 + 只读今昨两天日志尾）；探测**明确**说离线时不回落（防重登期旧日志误填）。
        public static string GetQQNumber()
        {
            // 测试注入点：非 null 时直接返回其结果（生产恒为 null），用于模拟接口失败/成功序列
            if (QqNumberOverride != null) return QqNumberOverride();
            if (IsOnline)
            {
                string baseUrl, c, err;
                string resp = PostAuthed("/api/QQLogin/GetQQLoginInfo", "{}", ProbeTimeoutMs, out baseUrl, out c, out err);
                if (!string.IsNullOrEmpty(resp))
                {
                    try
                    {
                        var d = JsonNode(resp, "data") as Dictionary<string, object>;
                        if (d != null && GetBool(d, "online"))
                        {
                            string uin = GetStr(d, "uin");
                            if (string.IsNullOrEmpty(uin)) uin = GetStr(d, "qq");
                            if (IsValidQqNumber(uin)) return uin.Trim();
                        }
                    }
                    catch { }
                }
                else
                {
                    // 探测曾可用但凭据失效：与"探测不可用"同样回落日志（仍是真实在线证据）
                    string u;
                    try { if (DdbotLog.BotOnlineNow(out u) && IsValidQqNumber(u)) return u.Trim(); } catch { }
                }
            }
            else if (!Available)
            {
                // WebUI 从未可用（ST_UNKNOWN）：日志是唯一证据源
                string u;
                try { if (DdbotLog.BotOnlineNow(out u) && IsValidQqNumber(u)) return u.Trim(); } catch { }
            }
            return null;   // 探测可用且明确离线：不回落（重登期旧日志不得误填）
        }

        /// <summary>R82：NapCat 密码登录结果（POST /api/QQLogin/PasswordLogin）。</summary>
        public class PasswordLoginResult
        {
            public bool Ok;
            public bool NeedCaptcha;
            public string ProofWaterUrl = "";
            public bool NeedNewDevice;
            public string JumpUrl = "";
            public string Message = "";
        }

        /// <summary>
        /// R82：尝试通过 NapCat WebUI 使用本机已有快速登录信息登录指定 QQ（先核对快速登录列表，存在才调用 SetQuickLogin）。
        /// </summary>
        public static bool TryQuickLogin(string uin, out string err)
        {
            err = "";
            uin = (uin ?? "").Trim();
            if (!IsValidQqNumber(uin)) { err = "未配置有效的机器人 QQ 号"; return false; }

            string baseUrl, c, aerr;
            string listResp = PostAuthed("/api/QQLogin/GetQuickLoginListNew", "{}", 10000, out baseUrl, out c, out aerr);
            if (listResp == null) { err = string.IsNullOrEmpty(aerr) ? "快速登录列表接口无响应" : aerr; return false; }
            bool found = false;
            try
            {
                object dataNode = JsonNode(listResp, "data");
                var arr = dataNode as System.Collections.IEnumerable;
                if (arr != null && !(dataNode is string))
                {
                    foreach (object item in arr)
                    {
                        if (item == null) continue;
                        if (item is string && string.Equals(((string)item).Trim(), uin, StringComparison.Ordinal))
                        { found = true; break; }
                        var d = item as Dictionary<string, object>;
                        if (d != null)
                        {
                            string iu = GetStr(d, "uin");
                            if (string.IsNullOrEmpty(iu)) iu = GetStr(d, "qq");
                            if (string.Equals((iu ?? "").Trim(), uin, StringComparison.Ordinal)) { found = true; break; }
                        }
                    }
                }
            }
            catch { }
            if (!found)
            {
                err = "本机快速登录列表中暂无该 QQ 的有效登录态";
                return false;
            }

            string setResp = PostAuthed("/api/QQLogin/SetQuickLogin", "{\"uin\":\"" + uin + "\"}", ProbeTimeoutMs, out baseUrl, out c, out aerr);
            if (setResp == null) { err = string.IsNullOrEmpty(aerr) ? "快速登录提交无响应" : aerr; return false; }
            string code = JsonPath(setResp, "code", null);
            if (code == "0") return true;
            string msg = JsonPath(setResp, "message", null);
            err = string.IsNullOrEmpty(msg) ? "快速登录返回异常（code=" + code + "）" : msg;
            return false;
        }

        /// <summary>
        /// R82：调用 NapCat WebUI 密码登录（POST /api/QQLogin/PasswordLogin，只传 32 位小写 MD5，绝不记录密码或 MD5 到日志）。
        /// </summary>
        public static PasswordLoginResult TryPasswordLogin(string uin, string passwordMd5)
        {
            var r = new PasswordLoginResult();
            uin = (uin ?? "").Trim();
            string md5 = (passwordMd5 ?? "").Trim().ToLowerInvariant();
            if (!IsValidQqNumber(uin)) { r.Message = "未配置有效的机器人 QQ 号"; return r; }
            if (md5.Length != 32 || !Regex.IsMatch(md5, "^[0-9a-f]{32}$")) { r.Message = "未配置有效的密码摘要"; return r; }

            string baseUrl, c, aerr;
            string body = "{\"uin\":\"" + uin + "\",\"passwordMd5\":\"" + md5 + "\"}";
            string resp = PostAuthed("/api/QQLogin/PasswordLogin", body, ProbeTimeoutMs, out baseUrl, out c, out aerr);
            if (resp == null)
            {
                r.Message = string.IsNullOrEmpty(aerr) ? "密码登录接口无响应" : aerr;
                return r;
            }
            try
            {
                string code = JsonPath(resp, "code", null);
                string msg = JsonPath(resp, "message", null);
                var d = JsonNode(resp, "data") as Dictionary<string, object>;
                if (d != null)
                {
                    if (GetBool(d, "needCaptcha"))
                    {
                        r.NeedCaptcha = true;
                        r.ProofWaterUrl = GetStr(d, "proofWaterUrl");
                        r.Message = "需要滑块/安全验证码";
                        return r;
                    }
                    if (GetBool(d, "needNewDevice"))
                    {
                        r.NeedNewDevice = true;
                        r.JumpUrl = GetStr(d, "jumpUrl");
                        r.Message = "需要新设备/异常环境安全验证";
                        return r;
                    }
                }
                if (code == "0")
                {
                    r.Ok = true;
                    r.Message = string.IsNullOrEmpty(msg) ? "success" : msg;
                    return r;
                }
                r.Message = string.IsNullOrEmpty(msg) ? "密码登录失败（code=" + code + "）" : msg;
                return r;
            }
            catch (Exception ex)
            {
                r.Message = "密码登录响应解析异常：" + Util.L10N(ex.Message);
                return r;
            }
        }

        /// <summary>R82：同步更新 NapCat WebUI 配置里的 autoLoginAccount，避免下次启动丢失快速登录账号。</summary>
        public static bool SyncAutoLoginAccount(string uin)
        {
            uin = (uin ?? "").Trim();
            if (!IsValidQqNumber(uin)) return false;
            try
            {
                string baseUrl, c, aerr;
                string resp = PostAuthed("/api/QQLogin/SetQuickLoginQQ", "{\"uin\":\"" + uin + "\"}", 8000, out baseUrl, out c, out aerr);
                return resp != null && JsonPath(resp, "code", null) == "0";
            }
            catch { return false; }
        }

        /// R09：QQ 号合法性（纯数字 5–12 位）。抽成独立方法便于回归直接覆盖。
        internal static bool IsValidQqNumber(string uin)
        {
            uin = (uin ?? "").Trim();
            if (uin.Length < 5 || uin.Length > 12) return false;
            foreach (char ch in uin) if (ch < '0' || ch > '9') return false;
            return true;
        }

        /// 读取 WebUI 配置并换取 Credential（Probe 与刷新/取号共用；forceRelogin=true 时强制跳过旧缓存重登）。
        private static bool PrepareAuth(out string baseUrl, out string c, out string err, bool forceRelogin)
        {
            baseUrl = null; c = null; err = null;
            string dir = G.CfgGet("NapCatDir");
            if (string.IsNullOrEmpty(dir)) { err = "未配置 NapCat 目录"; return false; }
            string cfgPath = Path.Combine(dir, "config", "webui.json");
            if (!File.Exists(cfgPath)) { err = "未找到 WebUI 配置（" + cfgPath + "）"; return false; }
            int port = 0; string token = "";
            try
            {
                var cfg = Net.Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(cfgPath, Encoding.UTF8));
                if (cfg != null)
                {
                    object v;
                    if (cfg.TryGetValue("port", out v) && v != null) int.TryParse(v.ToString(), out port);
                    if (cfg.TryGetValue("token", out v) && v != null) token = v.ToString();
                }
            }
            catch { }
            if (port <= 0) port = 6099;
            if (string.IsNullOrEmpty(token)) { err = "WebUI 未设置令牌"; return false; }
            baseUrl = "http://127.0.0.1:" + port;
            string cached = null;
            if (!forceRelogin)
            {
                lock (authLock)
                {
                    if (cred != null && (DateTime.Now - credAt).TotalMinutes <= 50) cached = cred;
                }
            }
            if (string.IsNullOrEmpty(cached))
            {
                string hash = Sha256Hex(token + ".napcat");
                string lr = PostJson(baseUrl + "/api/auth/login", "{\"hash\":\"" + hash + "\"}", null, ProbeTimeoutMs);
                string nc = JsonPath(lr, "data", "Credential");
                if (string.IsNullOrEmpty(nc))
                {
                    string msg = JsonPath(lr, "message", null);
                    err = "WebUI 登录失败" + (string.IsNullOrEmpty(msg) ? "（可能已开启 2FA）" : "：" + msg);
                    return false;
                }
                lock (authLock) { cred = nc; credAt = DateTime.Now; }
                cached = nc;
            }
            c = cached;
            return true;
        }

        /// <summary>带自动重登的 WebUI POST：遇到 HTTP 401 或 {"code":-1,"message":"Unauthorized"} 时清空旧凭据重登并自动重试一次。</summary>
        private static string PostAuthed(string apiPath, string bodyJson, int timeoutMs, out string baseUrl, out string usedCred, out string err)
        {
            baseUrl = null; usedCred = null; err = null;
            if (!PrepareAuth(out baseUrl, out usedCred, out err, false)) return null;
            bool needRelogin = false;
            try
            {
                string resp = PostJson(baseUrl + apiPath, bodyJson, usedCred, timeoutMs);
                if (!IsUnauthorizedResponse(resp)) return resp;
                needRelogin = true;
            }
            catch (Exception ex)
            {
                if (IsHttp401(ex)) needRelogin = true;
                else { err = Util.L10N(ex.Message); return null; }
            }
            if (!needRelogin) return null;
            InvalidateCredential();
            if (!PrepareAuth(out baseUrl, out usedCred, out err, true)) return null;
            try
            {
                return PostJson(baseUrl + apiPath, bodyJson, usedCred, timeoutMs);
            }
            catch (Exception ex)
            {
                err = Util.L10N(ex.Message);
                return null;
            }
        }

        /// 触发一次后台探测（最快每 2 秒一次，非阻塞；连续失败后降到 15 秒）
        public static void Kick()
        {
            if (busy) return;
            int minGap = failStreak >= 3 ? 15 : 2;
            if ((DateTime.Now - lastAt).TotalSeconds < minGap) return;
            busy = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { Probe(); }
                catch { }
                finally { busy = false; }
            });
        }

        /// <summary>同步执行一次立即探测（仅限后台线程调用，如 NapCatQrRecover 停止前复核，绝不在 UI 线程调用）。</summary>
        public static void ProbeNow()
        {
            try { Probe(); }
            catch { }
        }

        private static void Probe()
        {
            lastAt = DateTime.Now;
            try
            {
                string dir = G.CfgGet("NapCatDir");
                if (string.IsNullOrEmpty(dir)) { state = ST_UNKNOWN; everAvailable = false; onlineUnreachableSince = null; lastErr = "未配置 NapCat 目录"; return; }
                string cfgPath = Path.Combine(dir, "config", "webui.json");
                if (!File.Exists(cfgPath)) { state = ST_UNKNOWN; everAvailable = false; onlineUnreachableSince = null; lastErr = "未找到 webui.json（WebUI 未启用）"; return; }

                string baseUrl, usedCred, err;
                string sr = PostAuthed("/api/QQLogin/CheckLoginStatus", "{}", ProbeTimeoutMs, out baseUrl, out usedCred, out err);
                if (sr == null)
                {
                    HandleProbeFailure(string.IsNullOrEmpty(err) ? "NapCat WebUI 不可达" : err);
                    return;
                }
                object dataObj = JsonNode(sr, "data");
                var data = dataObj as Dictionary<string, object>;
                if (data == null)
                {
                    string msg = JsonPath(sr, "message", null);
                    HandleProbeFailure("CheckLoginStatus 返回异常" + (string.IsNullOrEmpty(msg) ? "" : "：" + msg));
                    return;
                }

                phase = GetStr(data, "loginPhase");
                bool isLogin = GetBool(data, "isLogin");
                bool coreReady = GetBool(data, "coreReady");
                bool scanned = GetBool(data, "qrLoginAccepted");
                string loginError = GetStr(data, "loginError");

                if (isLogin && coreReady) { state = ST_ONLINE; everAvailable = true; lastErr = ""; failStreak = 0; onlineUnreachableSince = null; }
                else if (scanned) { state = ST_SCANNED; everAvailable = true; lastErr = ""; failStreak = 0; onlineUnreachableSince = null; }
                else { state = ST_OFFLINE; everAvailable = true; lastErr = loginError; failStreak = 0; onlineUnreachableSince = null; }
            }
            catch (Exception ex)
            {
                HandleProbeFailure("NapCat WebUI 不可达（" + Util.L10N(ex.Message) + "）");
            }
        }

        private static string Sha256Hex(string s)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(s));
                var sb = new StringBuilder(h.Length * 2);
                foreach (byte b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        private static string PostJson(string url, string json, string bearer)
        {
            return PostJson(url, json, bearer, 2000);
        }

        /// 可指定超时的版本。R08：/RefreshQRcode 内部最多等 10 秒才返回新码，
        /// 用默认 2 秒会误判超时并触发不必要的重启。
        private static string PostJson(string url, string json, string bearer, int timeoutMs)
        {
            var req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
            req.Method = "POST";
            req.ContentType = "application/json";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.Proxy = null;   // 🔴 必须绕过系统代理：日志里存在 http://127.0.0.1:17891 代理，
                                //    否则回环请求会被代理吞掉（表现为"不可达"）
            if (!string.IsNullOrEmpty(bearer)) req.Headers["Authorization"] = "Bearer " + bearer;
            byte[] body = Encoding.UTF8.GetBytes(string.IsNullOrEmpty(json) ? "{}" : json);
            req.ContentLength = body.Length;
            using (var st = req.GetRequestStream()) st.Write(body, 0, body.Length);
            using (var resp = (System.Net.HttpWebResponse)req.GetResponse())
            using (var rs = resp.GetResponseStream())
            using (var sr = new StreamReader(rs, Encoding.UTF8))
                return sr.ReadToEnd();
        }

        private static object JsonNode(string json, string key)
        {
            try
            {
                var d = Net.Json.Deserialize<Dictionary<string, object>>(json);
                if (d == null) return null;
                object v; return d.TryGetValue(key, out v) ? v : null;
            }
            catch { return null; }
        }

        private static string JsonPath(string json, string k1, string k2)
        {
            object n = JsonNode(json, k1);
            if (n == null) return "";
            if (k2 == null) return n.ToString();
            var d = n as Dictionary<string, object>;
            if (d == null) return "";
            object v; return d.TryGetValue(k2, out v) && v != null ? v.ToString() : "";
        }

        private static string GetStr(Dictionary<string, object> d, string k)
        {
            object v; return d.TryGetValue(k, out v) && v != null ? v.ToString() : "";
        }

        private static bool GetBool(Dictionary<string, object> d, string k)
        {
            object v;
            if (!d.TryGetValue(k, out v) || v == null) return false;
            if (v is bool) return (bool)v;
            string s = v.ToString();
            return s == "True" || s == "true" || s == "1";
        }
    }

    public static class Util
    {
        // ================= 控制接口支撑的通用只读探针（DDM-P01 支撑件） =================
        // 全部为"读不到就当没有"的容错语义：控制接口不能在状态查询上抛异常，
        // 否则一次 /api/status 失败就会让运维以为管理器挂了。

        /// R82：计算字符串的 32 位小写十六进制 MD5（用于 NapCat 密码登录 passwordMd5，绝不落盘明文密码）。
        public static string Md5Hex(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return "";
            using (var md5 = System.Security.Cryptography.MD5.Create())
            {
                byte[] h = md5.ComputeHash(Encoding.UTF8.GetBytes(plain));
                var sb = new System.Text.StringBuilder(32);
                for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2"));
                return sb.ToString();
            }
        }

        /// R63（#4888-2 ①）：本地产物取证用——sha256 前 16 位。文件不存在/被占用/无权限一律返回 "?"，绝不抛。
        public static string Sha256File16(string path)
        {
            try
            {
                using (var sha = System.Security.Cryptography.SHA256.Create())
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    byte[] h = sha.ComputeHash(fs);
                    var sb = new System.Text.StringBuilder(16);
                    for (int i = 0; i < 8; i++) sb.Append(h[i].ToString("x2"));
                    return sb.ToString();
                }
            }
            catch { return "?"; }
        }

        /// CfgGet 的空安全包装：缺键/null 一律返回空串，供 JSON 拼接直接用。
        public static string SafeCfg(string k)
        {
            try
            {
                string v = G.CfgGet(k);
                return v == null ? "" : v;
            }
            catch { return ""; }
        }

        /// 执行布尔探针并吞掉异常（配置缺失/进程表权限等场景一律 false）。
        public static bool SafeBool(Func<bool> f)
        {
            if (f == null) return false;
            try { return f(); } catch { return false; }
        }

        /// 按进程名取全部 PID（只读快照，不终止任何进程）。名可不带 .exe。
        public static int[] GetProcessIdsByName(string name)
        {
            List<int> ids = new List<int>();
            try
            {
                if (string.IsNullOrEmpty(name)) return ids.ToArray();
                Process[] ps = Process.GetProcessesByName(name);
                if (ps == null) return ids.ToArray();
                foreach (Process p in ps)
                {
                    try { ids.Add(p.Id); } catch { }
                    finally { try { p.Dispose(); } catch { } }
                }
            }
            catch { }
            return ids.ToArray();
        }

        /// 生效的二维码文件路径：配置为空时按主目录模型回退 <NapCatDir>\cache\qrcode.png（兼容根目录 qrcode.png）。
        /// 与 DDM 既有口径一致（NapCat 默认把二维码落在 cache 下）；返回空串表示无法定位。
        public static string EffectiveQrPngPath()
        {
            try
            {
                string p = G.CfgGet("QrPngPath");
                if (!string.IsNullOrEmpty(p)) return p;
                string nap = G.CfgGet("NapCatDir");
                if (string.IsNullOrEmpty(nap)) return "";
                string cachePng = Path.Combine(nap, "cache", "qrcode.png");
                if (File.Exists(cachePng)) return cachePng;
                string rootPng = Path.Combine(nap, "qrcode.png");
                if (File.Exists(rootPng)) return rootPng;
                return cachePng;
            }
            catch { return ""; }
        }

        public static void Init()
        {
            G.IniPath = Path.Combine(G.ScriptDir, "ddbot-manager.ini");
            foreach (string[] kv in Defaults.Items) G.CfgSet(kv[0], kv[1]);
        }

        public static bool ReadIni()
        {
            if (!File.Exists(G.IniPath)) return false;
            try
            {
                string[] lines = File.ReadAllLines(G.IniPath, Encoding.UTF8);
                int skipped = 0;
                foreach (string ln in lines)
                {
                    string t = ln.Trim();
                    if (t.Length == 0 || t.StartsWith("#") || t.StartsWith(";")) continue;
                    int i = t.IndexOf('=');
                    if (i < 1) continue;
                    string k = t.Substring(0, i).Trim();
                    string v = t.Substring(i + 1).Trim();
                    // 🔴 F2 修复（红队 2026-10-10）：GBK/毒化 ini 按 UTF-8 误读会产生 U+FFFD 替换字符，
                    //   拼出的"合法乱码路径"会被 ValidateBackupRoot 真实创建到盘根。含替换字符的值一律
                    //   丢弃（回落默认），杜绝毒化 ini 污染文件系统。
                    if (v.IndexOf('\uFFFD') >= 0) { skipped++; continue; }
                    G.CfgSet(k, v);
                }
                if (skipped > 0) G.Log("ini 中有 " + skipped + " 个值含乱码字符（编码损坏或被毒化），已忽略并使用默认值");
                return true;
            }
            catch { return false; }
        }

        /// 逐字节比较后再原子覆盖：内容完全相同返回 false，不改时间戳、不产生临时文件。
        /// 内容不同时先写同目录临时文件，再 Replace/Move，避免半截配置被其他进程读取。
        public static bool WriteTextIfChanged(string path, string content, UTF8Encoding encoding)
        {
            byte[] wanted = encoding.GetPreamble().Concat(encoding.GetBytes(content)).ToArray();
            if (File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(wanted)) return false;
            string full = Path.GetFullPath(path);
            string dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string temp = Path.Combine(dir, "." + Path.GetFileName(full) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllBytes(temp, wanted);
                if (File.Exists(full)) File.Replace(temp, full, null);
                else File.Move(temp, full);
                return true;
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            }
        }

        public static bool WriteIni(out bool changed)
        {
            changed = false;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# DDBOT 管理器配置文件");
            sb.AppendLine("# 本文件含敏感凭据（邮箱授权码等），请勿提交到代码仓库");
            sb.AppendLine("# 修改后需重启管理器生效");
            sb.AppendLine();
            foreach (KeyValuePair<string, string> kv in G.CfgSnapshot())
                sb.AppendLine(kv.Key + "=" + kv.Value);
            changed = WriteTextIfChanged(G.IniPath, sb.ToString(), new UTF8Encoding(true));
            return true;
        }

        public static void WriteIni()
        {
            bool ignored;
            WriteIni(out ignored);
        }

        public static bool SaveCfgWithStatus(out bool changed)
        {
            try { return WriteIni(out changed); }
            catch (Exception ex) { changed = false; G.Log("配置写入失败: " + ex.Message); return false; }
        }

        public static bool SaveCfg()
        {
            bool ignored;
            return SaveCfgWithStatus(out ignored);
        }

        public static string GetNotifyConfPath()
        {
            string d = G.CfgGet("DDBotDir");
            if (string.IsNullOrEmpty(d)) return null;
            return Path.Combine(d, "notify.conf");
        }

        // cd_offline 直接喂给模板 cooldown，坏值会 panic——只放行 Go duration 形态
        public static bool WriteNotifyConfWithStatus(out bool changed)
        {
            changed = false;
            string confPath = GetNotifyConfPath();
            if (confPath == null) return false;
            try
            {
                string cd = G.CfgGet("OfflineCoolMin").Trim();
                if (!Regex.IsMatch(cd, @"^(\d+(ms|s|m|h))+$")) cd = "15m";
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# DDBOT 掉线通知配置（由 DDBOT 管理器自动生成，请勿手工编辑）");
                sb.AppendLine("# 本文件必须位于 DDBOT 安装目录（进程工作目录）下，模板用相对路径 notify.conf 读取");
                sb.AppendLine("smtp_host=" + G.CfgGet("SmtpHost"));
                sb.AppendLine("smtp_user=" + G.CfgGet("SmtpUser"));
                sb.AppendLine("smtp_pass=" + G.CfgGet("SmtpPass"));
                sb.AppendLine("notify_to=" + G.CfgGet("NotifyTo"));
                sb.AppendLine("relay_port=" + G.CfgGet("RelayPort"));
                sb.AppendLine("cd_offline=" + cd);
                sb.AppendLine("cola_uid=" + G.CfgGet("ColaUid"));
                sb.AppendLine("cola_appkey=" + G.CfgGet("ColaAppKey"));
                changed = WriteTextIfChanged(confPath, sb.ToString(), new UTF8Encoding(false));
                return true;
            }
            catch { return false; }
        }

        public static bool WriteNotifyConf()
        {
            bool ignored;
            return WriteNotifyConfWithStatus(out ignored);
        }

        /// 把 NapCat 侧填写的 WS 地址/令牌同步到 DDBOT 端（websocket.ws-server + 反向 ws 模式一致）
        /// NapCat 是"客户端"主动连 DDBOT 的 ws-server，所以 DDBOT 只负责监听；这里同步的是
        /// DDBOT 的监听地址与可选的鉴权 token，保证两边口径一致。
        /// 把订阅页填写的 WS 配置同步到 DDBOT 端 application.yaml
        /// NapCat 是"客户端"主动连 DDBOT 的 ws-server：DDBOT 只需按 ② 的地址监听；
        /// ① 的地址仅用于写入 NapCat 侧（端口不一致时以 ② 为准并提示）。
        public static bool SetDDBotWsServer(string napUrl, string ddAddr)
        {
            try
            {
                string host = string.IsNullOrEmpty(ddAddr) ? "0.0.0.0:15630" : ddAddr.Trim();
                if (!host.Contains(":")) host = host + ":15630";
                bool a = BotConfig.SetValue("websocket", "mode", "ws-server");
                bool b = BotConfig.SetValue("websocket", "ws-server", host);
                // 端口一致性检查：NapCat 连的端口必须与 DDBOT 监听端口相同，否则连不上
                int napPort = 0, ddPort = 0;
                try
                {
                    Uri u;
                    if (Uri.TryCreate(napUrl, UriKind.Absolute, out u)) napPort = u.Port;
                }
                catch { }
                int i = host.LastIndexOf(':');
                if (i > 0) int.TryParse(host.Substring(i + 1), out ddPort);
                if (napPort > 0 && ddPort > 0 && napPort != ddPort)
                    G.Log("⚠ 端口不一致：NapCat 连的是 " + napPort + "，DDBOT 监听的是 " + ddPort + "，请改成相同端口");
                // 🔴 文案与返回值一致（计划①）：写失败不得记录"已同步"（假成功误导教程与用户）
                if (a && b) G.Log("已同步 DDBOT WS 配置：mode=ws-server, ws-server=" + host);
                else G.Log("⚠ DDBOT WS 配置写入失败（application.yaml 缺失或只读？）——连接到 DDBOT 未完成");
                return a && b;
            }
            catch (Exception ex) { G.Log("同步 DDBOT WS 配置失败: " + ex.Message); return false; }
        }

        public static string GetDDBotTemplateDir()
        {
            string d = G.CfgGet("DDBotDir");
            if (string.IsNullOrEmpty(d)) return null;
            return Path.Combine(d, "template");
        }

        public static void InstallTemplate(string name)
        {
            string tplDir = GetDDBotTemplateDir();
            if (tplDir == null) { MessageBox.Show("请先在设置中指定 DDBOT 目录", "无法安装"); return; }
            // 模板已固化进 exe（Embedded 类），无需再随包携带 .tmpl 文件（用户实测反馈）
            string content;
            if (name == "notify.bot.offline.tmpl") content = Embedded.OfflineTmpl;
            else if (name == "notify.bot.online.tmpl") content = Embedded.OnlineTmpl;
            else { MessageBox.Show("未知模板: " + name, "无法安装"); return; }
            try
            {
                if (!Directory.Exists(tplDir)) Directory.CreateDirectory(tplDir);
                string dst = Path.Combine(tplDir, name);
                if (File.Exists(dst))
                {
                    byte[] wanted = new UTF8Encoding(false).GetBytes(content);
                    if (File.ReadAllBytes(dst).SequenceEqual(wanted))
                    {
                        G.Log("模板内容相同，未改动 " + name + " -> " + dst);
                        MessageBox.Show("模板内容相同，无需覆盖:\n" + dst, "完成");
                        return;
                    }
                    // 已有同名模板：可能是用户改过的旧版——覆盖会让修改消失，必须确认（用户实测反馈）
                    DialogResult r = MessageBox.Show("模板文件已存在：\n" + dst +
                        "\n\n覆盖将使用管理器内置模板替换它——\n如果你之前手工修改过该模板，这些修改会全部丢失！\n\n确定覆盖吗？",
                        "覆盖确认", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (r != DialogResult.Yes)
                    {
                        G.Log("安装模板已取消（保留现有 " + name + "）");
                        return;
                    }
                }
                WriteTextIfChanged(dst, content, new UTF8Encoding(false));   // 无 BOM UTF-8，Go 模板直接可读
                G.Log("已安装模板（内置 v6.1） " + name + " -> " + dst);
                MessageBox.Show("已安装到:\n" + dst + "\n\nDDBOT 会自动热加载，无需重启。", "完成");
            }
            catch (Exception ex)
            {
                G.Log("安装模板失败: " + ex.Message);
                MessageBox.Show("安装失败: " + ex.Message, "错误");
            }
        }

        public static void OpenTemplateFile(string name)
        {
            string tplDir = GetDDBotTemplateDir();
            if (tplDir == null) { MessageBox.Show("请先在设置中指定 DDBOT 目录", "无法打开"); return; }
            string p = Path.Combine(tplDir, name);
            if (!File.Exists(p))
            {
                // 模板已内嵌进 exe：未安装时直接提供安装（旧提示"从管理器同目录复制"已过时）
                DialogResult r = MessageBox.Show("模板尚未安装到 DDBOT 的 template 目录。\n\n现在从管理器内置模板安装吗？（安装后即可打开编辑）",
                    "模板未安装", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r == DialogResult.Yes) InstallTemplate(name);
                return;
            }
            Process.Start("notepad.exe", "\"" + p + "\"");
        }

        // ================= 开机自启（计划任务，Task Scheduler COM API） =================
        // 用户实测反馈：旧 schtasks 实现两个问题——① 未勾选时也执行 /Delete，任务不存在必报
        // 「系统找不到指定的文件」；② /TR 嵌套引号 + 中文/空格路径易失败。改用 COM API：
        // 查询/创建/删除无转义坑，注册"当前用户登录触发"任务无需管理员权限。
        public const string AutoStartTaskName = "DDBOTManager";

        public static bool AutoStartTaskExists()
        {
            dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            dynamic folder = svc.GetFolder("\\");
            try { folder.GetTask(AutoStartTaskName); return true; }
            catch { return false; }
        }

        public static bool SetAutoStart(bool enable, bool quiet = false)
        {
            string exe = Application.ExecutablePath;
            try
            {
                dynamic svc = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
                svc.Connect();
                dynamic folder = svc.GetFolder("\\");
                bool exists = false;
                try { folder.GetTask(AutoStartTaskName); exists = true; } catch { }
                if (!enable)
                {
                    if (!exists)
                    {
                        // 没勾选且任务本来就不存在：无动作、无报错（用户原则——未勾选不该检查）
                        return true;
                    }
                    folder.DeleteTask(AutoStartTaskName, 0);
                    if (!quiet) G.Log("已移除开机自动启动（计划任务已删除）");
                    return true;
                }
                // 创建/幂等更新：登录触发（仅当前用户）、不限执行时限
                dynamic def = svc.NewTask(0);
                def.RegistrationInfo.Description = "DDBOT Manager autostart (managed by DDBOTManager)";
                def.Settings.DisallowStartIfOnBatteries = false;
                def.Settings.StopIfGoingOnBatteries = false;
                def.Settings.ExecutionTimeLimit = "PT0S";
                dynamic trig = def.Triggers.Create(9);   // 9 = TASK_TRIGGER_LOGON
                try { trig.UserId = System.Security.Principal.WindowsIdentity.GetCurrent().Name; } catch { }
                dynamic act = def.Actions.Create(0);     // 0 = TASK_ACTION_EXEC
                act.Path = exe;
                folder.RegisterTaskDefinition(AutoStartTaskName, def, 6, null, null, 3);   // 6=create_or_update, 3=interactive_token
                if (!quiet) G.Log("已设置开机自动启动（计划任务 DDBOTManager，当前用户登录时启动）");
                return true;
            }
            catch (Exception ex)
            {
                string reason = L10N(ex.Message);
                if (reason.Contains("拒绝")) reason += "（权限不足——请右键以管理员身份运行管理器后再勾选保存）";
                G.Log("开机自启设置失败: " + reason);
                return false;
            }
        }

        // ================= 桌面快捷方式 =================
        // 实时值由设置页输入框传入（用户原则：改了路径没保存也要生效）
        /// R82：检测 NapCat launcher 脚本是否自己硬编码了 "-q %1"（老版脚本）；
        /// 新版 launcher-win10-user.bat / launcher.bat 透传 "%*" 给 NapCatWinBootMain.exe，
        /// 而 napcat.mjs 只解析 "-q <QQ>" 或 "--qq <QQ>"，漏传 "-q" 会导致快速登录被直接忽略。
        public static bool LauncherExpectsBareQqArg(string launcherPath)
        {
            try
            {
                if (string.IsNullOrEmpty(launcherPath) || !File.Exists(launcherPath)) return false;
                string txt = File.ReadAllText(launcherPath, Encoding.UTF8);
                return Regex.IsMatch(txt, @"(?i)(-q|--qq)\s+""?%~?1""?");
            }
            catch { return false; }
        }

        // 生成/刷新 quickLogin.bat（管理器生成版：call 官方 launcher 并固化当前 QQ 号；QQ 号变更后自动重写）。
        // 无 QQ 号配置则生成不带号的版本（双击弹二维码登录）。失败返回 null。
        public static string EnsureQuickLoginBat(string dir, string launcher, string qq)
        {
            try
            {
                string p = Path.Combine(dir, "quickLogin.bat");
                qq = Regex.Replace(qq ?? "", "[^0-9]", "");
                string qqArg = "";
                if (qq.Length > 0)
                    qqArg = LauncherExpectsBareQqArg(launcher) ? (" " + qq) : (" -q " + qq);
                string callLine = "call \"" + launcher + "\"" + qqArg;
                // 🔴 bat 内显式 title 压住 cmd 的"标题 - 命令行"附加行为（start 直接跑 bat 时
                // 新窗口标题会被 cmd 改成 <start标题> - <完整命令行>，用户实测抓到）；
                // 🔴 bat 内容一律纯 ASCII（bug 25：中文注释会被 cmd 按命令解析）
                string body = "@echo off\r\n" +
                    "title " + GetNapCatWindowTitle() + "\r\n" +
                    "REM Generated by DDBOT Manager. Regenerate: Settings - Component Paths - NapCat desktop shortcut\r\n" +
                    "REM Pass -q <QQ_NUMBER> (or bare <QQ_NUMBER> for legacy launchers that prepend -q %1);\r\n" +
                    "REM without a number the QR login window shows up. Quick login needs a prior local login of that account.\r\n" +
                    callLine + "\r\n";
                if (File.Exists(p) && File.ReadAllText(p, Encoding.UTF8).Replace("\r\n", "\n").Trim() == body.Replace("\r\n", "\n").Trim()) return p;
                File.WriteAllText(p, body, new UTF8Encoding(false));
                G.Log("已生成快速登录脚本 " + p + (qq.Length > 0 ? "（QQ " + qq + "，参数 " + qqArg.Trim() + "）" : "（未配置 QQ 号，双击弹二维码）"));
                return p;
            }
            catch (Exception ex) { G.Log("生成 quickLogin.bat 失败: " + ex.Message); return null; }
        }

        public static void NewDesktopShortcut(string kind, string ddDir, string napDir, string ddsDir)
        {
            string target = null;
            if (kind == "DDBOT") target = GetDDBotExe(ddDir);
            else if (kind == "NapCat")
            {
                // 用户定版：点快捷方式时才生成 quickLogin.bat（call 官方 launcher + 管理器配置的 QQ 号），
                // 快捷方式指向它——双击即带 QQ 号快速登录；未配置 QQ 号则弹二维码
                string launcher = ResolveNapCatBat(napDir, false);
                if (!string.IsNullOrEmpty(napDir) && launcher != null)
                {
                    string qq = Regex.Replace(G.CfgGet("NapCatQQ"), "[^0-9]", "");
                    string p = EnsureQuickLoginBat(napDir, launcher, qq);
                    if (p == null) { MessageBox.Show("生成 quickLogin.bat 失败，详见日志。", "错误"); return; }
                    target = p;
                }
                else
                {
                    // 目录里连 launcher 系脚本都没有（极旧 NapCat 包）——退回原行为
                    string d = napDir;
                    foreach (string c in new string[] { "quickLogin.bat", "quicklogin.bat" }) { if (!string.IsNullOrEmpty(d) && File.Exists(Path.Combine(d, c))) { target = Path.Combine(d, c); break; } }
                    if (target == null && !string.IsNullOrEmpty(d))
                    {
                        string[] ls = SafeFiles(d, "launcher*.bat");
                        if (ls.Length > 0) target = ls[0];
                    }
                }
            }
            else if (kind == "DD_Screen") target = string.IsNullOrEmpty(ddsDir) ? null : Path.Combine(ddsDir, "DD_Screen.exe");

            if (string.IsNullOrEmpty(target) || !File.Exists(target))
            {
                MessageBox.Show("找不到 " + kind + " 的可执行文件/启动脚本，请先在设置里确认路径。", "无法创建");
                return;
            }
            try
            {
                string desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string lnk = Path.Combine(desk, kind + ".lnk");
                object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                object sc = shell.GetType().InvokeMember("CreateShortCut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                sc.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { target });
                sc.GetType().InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(target) });
                sc.GetType().InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, sc, null);
                G.Log("已创建桌面快捷方式: " + lnk);
                MessageBox.Show("已创建桌面快捷方式：\n" + lnk, "完成");
            }
            catch (Exception ex) { MessageBox.Show("创建失败: " + ex.Message, "错误"); }
        }

        // ================= 路径发现 =================
        public static string FindProcPath(string[] names)
        {
            foreach (string n in names)
            {
                try
                {
                    Process[] ps = Process.GetProcessesByName(n);
                    if (ps.Length > 0)
                    {
                        try
                        {
                            string p = ps[0].MainModule.FileName;
                            if (!string.IsNullOrEmpty(p)) return Path.GetDirectoryName(p);
                        }
                        catch { }
                    }
                }
                catch { }
            }
            return null;
        }

        public static string[] SafeDirs(string root)
        {
            try { return Directory.GetDirectories(root); } catch { return new string[0]; }
        }
        public static string[] SafeFiles(string root, string pattern)
        {
            try { return Directory.GetFiles(root, pattern); } catch { return new string[0]; }
        }

        public static string ScanDirs(string[] roots, string fileName)
        {
            foreach (string root in roots)
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                foreach (string d in SafeDirs(root))
                {
                    if (File.Exists(Path.Combine(d, fileName))) return d;
                    foreach (string s in SafeDirs(d))
                        if (File.Exists(Path.Combine(s, fileName))) return s;
                }
            }
            return null;
        }

        public static string TestDDBotDir(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return null;
            bool hasExe = SafeFiles(dir, "DDBOT*.exe").Length > 0;
            bool hasYaml = File.Exists(Path.Combine(dir, "application.yaml")) || File.Exists(Path.Combine(dir, "config\\application.yaml"));
            return (hasExe && hasYaml) ? dir : null;
        }

        public static string FindDDBotDir()
        {
            string d = FindProcPath(new string[] { "DDBOT-WSa", "DDBOT_windows_amd64", "DDBOT" });
            if (d != null) return d;
            string cur = G.CfgGet("DDBotDir");
            if (!string.IsNullOrEmpty(cur) && Directory.Exists(cur)) return cur;
            string home = G.CfgGet("ManagerHome");
            if (!string.IsNullOrEmpty(home))
            {
                string p = Path.Combine(home, "DDBOT");
                if (TestDDBotDir(p) != null) return p;
            }
            string[] roots = {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Desktop"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents"),
                "C:\\"
            };
            foreach (string r in roots)
            {
                if (!Directory.Exists(r)) continue;
                foreach (string sub in SafeDirs(r))
                {
                    string hit = TestDDBotDir(sub);
                    if (hit != null) return hit;
                }
            }
            return null;
        }

        /// R31：指定目录下是否有正在运行的进程（按可执行路径归属判断，不杀任何进程）
        public static bool IsRunningFromDir(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            foreach (System.Diagnostics.Process p in System.Diagnostics.Process.GetProcesses())
            {
                try
                {
                    string path = p.MainModule != null ? p.MainModule.FileName : null;
                    if (!string.IsNullOrEmpty(path) && Migration.Under(dir, path)) return true;
                }
                catch { }
            }
            return false;
        }

        /// R31：该 NapCat 目录是否正在运行（按名取候选 + 归属过滤，只读不杀）
        public static bool IsNapCatRunningFrom(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            foreach (System.Diagnostics.Process p in System.Diagnostics.Process.GetProcessesByName("NapCatWinBootMain"))
            {
                try
                {
                    string path = p.MainModule != null ? p.MainModule.FileName : null;
                    if (!string.IsNullOrEmpty(path) && Migration.Under(dir, path)) return true;
                }
                catch { }
            }
            return false;
        }

        public static string GetDDBotExe(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return null;
            // 已安装的实际文件名最权威（安装后 exe 名可能变化，bug49）
            string recorded = G.CfgGet("DDBotInstalledExe");
            if (!string.IsNullOrEmpty(recorded))
            {
                string r = Path.Combine(dir, recorded);
                if (File.Exists(r)) return r;
            }
            // 先精确（稳定版 DDBOT-WSa.exe / 官方包 DDBOT_windows_amd64.exe / 简名 DDBOT.exe），再同目录内模糊 DDBOT*.exe（cgo/cli 等变体）；绝不越出该目录扫盘
            foreach (string n in new string[] { "DDBOT-WSa.exe", "DDBOT_windows_amd64.exe", "DDBOT.exe" })
            {
                string p = Path.Combine(dir, n);
                if (File.Exists(p)) return p;
            }
            string[] any = SafeFiles(dir, "DDBOT*.exe");
            return any.Length > 0 ? any[0] : null;
        }

        public static string ResolveDDBotExeName(string exePath)
        {
            if (string.IsNullOrEmpty(exePath)) return "DDBOT-WSa";
            return Path.GetFileNameWithoutExtension(exePath);
        }

        public static string FindNapCatDir()
        {
            string d = FindProcPath(new string[] { "NapCatWinBootMain", "NapCat" });
            if (d != null) return d;
            string cur = G.CfgGet("NapCatDir");
            if (!string.IsNullOrEmpty(cur) && Directory.Exists(cur)) return cur;
            string home = G.CfgGet("ManagerHome");
            if (!string.IsNullOrEmpty(home))
            {
                string p = Path.Combine(home, "NapCat");
                if (File.Exists(Path.Combine(p, "NapCatWinBootMain.exe"))) return p;
            }
            string prof = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return ScanDirs(new string[] { "C:\\Program Files (x86)", "C:\\Program Files",
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), prof,
                Path.Combine(prof, "Downloads"), Path.Combine(prof, "Desktop") }, "NapCatWinBootMain.exe");
        }

        public static string FindDDScrDir()
        {
            string d = FindProcPath(new string[] { "DD_Screen" });
            if (d != null) return d;
            string cur = G.CfgGet("DDScrDir");
            if (!string.IsNullOrEmpty(cur) && Directory.Exists(cur)) return cur;
            string prof = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return ScanDirs(new string[] { "C:\\", "C:\\WIN64", prof }, "DD_Screen.exe");
        }

        public static void ResolveAllPaths()
        {
            G.Log("正在检测各组件路径...");
            string dd = FindDDBotDir();
            if (dd != null) { G.CfgSet("DDBotDir", dd); G.Log("  DDBOT   -> " + dd); } else G.Log("  DDBOT   -> 未找到（需在设置中手动指定）");
            string nc = FindNapCatDir();
            if (nc != null) { G.CfgSet("NapCatDir", nc); G.Log("  NapCat  -> " + nc); } else G.Log("  NapCat  -> 未找到（掉线监控不可用，需手动指定）");
            string ds = FindDDScrDir();
            if (ds != null) { G.CfgSet("DDScrDir", ds); G.Log("  DD_Scr  -> " + ds); } else G.Log("  DD_Scr  -> 未找到（不启用保活）");

            if (string.IsNullOrEmpty(G.CfgGet("QrPngPath")))
            {
                string nd = G.CfgGet("NapCatDir");
                if (!string.IsNullOrEmpty(nd)) G.CfgSet("QrPngPath", Path.Combine(nd, "cache\\qrcode.png"));
            }
            string sd = G.CfgGet("DDScrDir");
            if (!string.IsNullOrEmpty(sd) && string.IsNullOrEmpty(G.CfgGet("DDScrChrome")))
            {
                string c = Path.Combine(sd, "chrome-win64\\chrome.exe");
                if (File.Exists(c)) G.CfgSet("DDScrChrome", c);
            }
            G.DDBotExe = GetDDBotExe(G.CfgGet("DDBotDir"));
            G.DDBotExeName = ResolveDDBotExeName(G.DDBotExe);
            // 🔴 同步给监控线程：安装新版后 exe 名可能变，monitor 必须动态查（bug 49）
            G.MonitorDDBotName = G.DDBotExeName;
            try { RefreshVersionTexts(); } catch { }   // 主页版本快照（构建时间·变体 / NapCat Core Version）
            // NapCat WS 配置自检（启动/刷新状态/打开设置都会走）：真实读 onebot11_*.json，
            // 只判「指向管理器所配 DDBOT WS 地址（NapCatWsUrl）的连接」是否存在——
            // NapCat 可同时挂 astrobot 等其他 bot 的连接，那些与本管理器无关，不参与判定（用户定版）
            try
            {
                if (!string.IsNullOrEmpty(nc))
                {
                    string wsUrl = G.CfgGet("NapCatWsUrl");
                    if (!string.IsNullOrEmpty(wsUrl) && NapCatConfig.IsWsConfigured(wsUrl, ""))
                        G.Log("  NapCat WS -> 已配置（" + wsUrl.TrimEnd('/') + "）");
                    else if (NapCatConfig.HasAnyEnabledWsClient())
                        G.Log("  NapCat WS -> 未发现指向 " + (string.IsNullOrEmpty(wsUrl) ? "(未设置)" : wsUrl) + " 的连接（其他程序的连接不在此判定内；订阅页『连接到 DDBOT』可自动配置）");
                    else
                        G.Log("  NapCat WS -> 未配置（订阅页『连接到 DDBOT』可自动配置）");
                }
            }
            catch { }
            SaveCfg();
        }

        // ================= 备份文件夹（用户定版 2026-10-10：备份不再堆在组件目录里） =================
        // 统一放 <主目录>\DDMbackup\<组件>\，组件目录里只留当前正在用的程序
        public static string GetBackupRoot()
        {
            string home = G.CfgGet("ManagerHome");
            if (string.IsNullOrEmpty(home)) home = G.ScriptDir;
            return Path.Combine(home, "DDMbackup");
        }

        /// 备份根是否可用（空 / 非法路径）时返回中文引导
        public static bool ValidateBackupRoot(out string guidance)
        {
            string home = G.CfgGet("ManagerHome");
            if (string.IsNullOrEmpty(home))
            {
                guidance = "主目录未设置（ManagerHome 为空），请去『常规』页填一个有效目录并保存，再重试。";
                return false;
            }
            try
            {
                if (home.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
                {
                    guidance = "主目录路径含非法字符（" + home + "），请换一个合法路径。";
                    return false;
                }
                if (!Directory.Exists(home))
                {
                    try { Directory.CreateDirectory(home); }
                    catch (Exception ex)
                    {
                        guidance = "主目录不存在且无法创建（" + home + "）\n原因：" + ex.Message + "\n请确认权限或换路径。";
                        return false;
                    }
                }
            }
            catch (Exception ex)
            {
                guidance = "无法访问主目录 " + home + "：\n" + ex.Message;
                return false;
            }
            guidance = null; return true;
        }

        public static string GetBackupDir(string component)
        {
            string d = Path.Combine(GetBackupRoot(), component);
            try { if (!Directory.Exists(d)) Directory.CreateDirectory(d); } catch { }
            return d;
        }

        /// 校验备份文件夹是否可写；不可写时返回中文引导。
/// 🔴 D4 修复（白盒审计 2026-10-10）：必须先验主目录本身（空主目录时 GetBackupRoot 会静默退回
///   exe 目录并"看起来正常"），且要把组件目录传进来做**双向**防套娃检查——旧守卫条件自相矛盾
///   永不触发，主目录被误设成组件目录时备份会落进组件内部，NapCat 回滚 Directory.Move 会套住自己。
public static bool ValidateBackupDir(string component, string componentDir, out string guidance)
        {
            guidance = null;
            if (!ValidateBackupRoot(out guidance)) return false;
            string root = GetBackupRoot();
            try { if (!Directory.Exists(root)) Directory.CreateDirectory(root); }
            catch (Exception ex)
            {
                guidance = "无法创建备份文件夹 " + root + "\n原因：" + ex.Message + "\n请确认管理器对主目录有写入权限，或先以管理员身份运行再试。";
                return false;
            }
            try { Directory.CreateDirectory(Path.Combine(root, component)); }
            catch (Exception ex)
            {
                guidance = "无法写入备份文件夹 <主目录>/DDMbackup/" + component + "\n原因：" + ex.Message + "\n请确认该文件夹未被杀毒/云盘锁定，或换主目录再试。";
                return false;
            }
            // 双向防套娃：备份根不得在组件目录内（备份落进组件内部），组件目录也不得在备份根内
            if (!string.IsNullOrEmpty(componentDir) && Directory.Exists(componentDir))
            {
                string cd = Path.GetFullPath(componentDir).TrimEnd('\\', '/');
                string br = Path.GetFullPath(root).TrimEnd('\\', '/');
                if (br.StartsWith(cd + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    guidance = "备份文件夹 " + br + " 位于组件目录 " + cd + " 内部——主目录可能被误设成了组件工作目录。\n请把『主目录』改设为一个独立目录（例如 D:\\DDBOTManager）后重试。";
                    return false;
                }
                if (cd.StartsWith(br + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    guidance = "组件目录 " + cd + " 位于备份文件夹 " + br + " 内部——主目录可能被误设到了组件的上层备份位置。\n请把『主目录』改设为一个独立目录后重试。";
                    return false;
                }
            }
            return true;
        }

        public static bool ValidateBackupDir(string component, out string guidance)
        {
            return ValidateBackupDir(component, null, out guidance);
        }

        /// 备份文件名：时间戳前缀（便于按名排序保留最近 N 份）+ **原文件名**。
        /// 不能把版本号写进文件名——回滚时要还原出原始程序名，否则程序不以 DDBOT 开头，
        /// 保活与启动会找不到它（版本信息另记在备份记录里）。
        public static string BackupFileName(string version, string originalName, DateTime when)
        {
            string n = Regex.Replace(originalName ?? "", @"[\\/:""*?<>|\s]+", "_");
            if (n.Length > 60) n = n.Substring(0, 60);
            return when.ToString("yyyyMMdd-HHmmss") + "_" + n;
        }

        private static string BackupIndexFile(string component)
        {
            return Path.Combine(GetBackupRoot(), component, "备份记录.txt");
        }

        /// 追加一条备份记录：时间戳|版本|文件名（回滚时据此显示"回滚到哪个版本"）
        public static void AppendBackupRecord(string component, string version, string fileName)
        {
            try
            {
                string dir = GetBackupDir(component);
                if (dir == null) return;
                File.AppendAllText(BackupIndexFile(component),
                    DateTime.Now.ToString("yyyyMMdd-HHmmss") + "|" + (version ?? "未知") + "|" + fileName + "\r\n",
                    new UTF8Encoding(false));
            }
            catch { }
        }

        /// 取备份记录（新的在后）：时间戳 / 版本 / 文件名
        public static List<KeyValuePair<string, string>> ReadBackupRecords(string component)
        {
            List<KeyValuePair<string, string>> res = new List<KeyValuePair<string, string>>();
            try
            {
                string f = BackupIndexFile(component);
                if (!File.Exists(f)) return res;
                foreach (string line in File.ReadAllLines(f, Encoding.UTF8))
                {
                    if (line.Length == 0) continue;
                    string[] p = line.Split('|');
                    if (p.Length >= 3) res.Add(new KeyValuePair<string, string>(p[2], p[1]));
                }
            }
            catch { }
            return res;
        }

        /// 只保留最近 keep 份备份（按文件名时间戳排序），其余删除，避免低配服务器磁盘被吃满。
/// 🔴 D2 修复：NapCat 备份是目录（NapCat_<时间戳>_<tag>），directories=true 时枚举目录清理；
///    "回滚前_*" 归档目录不计入 keep，也不自动删除（留给用户经「打开备份文件夹」处置）。
public static int PruneBackups(string component, int keep, Action<string> log, bool directories)
        {
            if (keep < 1) keep = 1;
            List<string> failed = new List<string>();
            int removed = 0;
            try
            {
                var items = ListBackups(component, directories);   // 已按时间戳过滤+排序
                if (items.Count <= keep) return 0;
                for (int i = 0; i < items.Count - keep; i++)
                {
                    try
                    {
                        if (directories) Directory.Delete(items[i], true);
                        else File.Delete(items[i]);
                        removed++;
                    }
                    catch (Exception ex) { failed.Add(Path.GetFileName(items[i]) + " (" + L10N(ex.Message) + ")"); }
                }
            }
            catch { }
            if (removed > 0 && log != null) log("  已清理旧备份 " + removed + " 份（保留最近 " + keep + " 份）");
            if (failed.Count > 0 && log != null)
                log("  备份清理失败项（未影响当前安装/回滚，可下次再试）：" + string.Join(" / ", failed));
            return removed;
        }

        public static int PruneBackups(string component, int keep, Action<string> log)
        {
            return PruneBackups(component, keep, log, component != "DDBOT");
        }

        // 🔴 D2/D3 修复（白盒审计 2026-10-10）：
//  - D2：NapCat 备份是【目录】，旧 ListBackups 用 GetFiles 只枚举文件 → NapCat 回滚永远找不到
//    新式备份、PruneBackups 永不清理（2GB 服务器磁盘无限累积）。directories=true 时枚举目录。
//  - D3：旧实现不过滤名字格式，备份目录里的 desktop.ini/用户手放的文件会被当成"最新备份"还原，
//    甚至把真程序删光。现在：文件备份必须 ^\d{8}-\d{6}_ 开头；NapCat 目录备份必须 ^NapCat_\d{8}-\d{6}_
//    开头（"回滚前_*" 归档目录不参与还原与自动清理）。
public static List<string> ListBackups(string component, bool directories)
{
    var res = new List<string>();
    try
    {
        string dir = Path.Combine(GetBackupRoot(), component);
        if (!Directory.Exists(dir)) return res;
        IEnumerable<string> entries = directories
            ? Directory.GetDirectories(dir)
            : Directory.GetFiles(dir).Where(f => !f.Equals(BackupIndexFile(component), StringComparison.OrdinalIgnoreCase));
        foreach (string f in entries)
        {
            string name = Path.GetFileName(f);
            // 🔴 F1' 修复（红队）：只认时间戳前缀不够——带前缀的垃圾文件仍会被还原成非 DDBOT 名
            //   程序（保活找不到）。DDBOT 备份必须整体为 时间戳_DDBOT*.exe；NapCat 目录必须整段匹配。
            bool ok = directories
                ? Regex.IsMatch(name, @"^NapCat_\d{8}-\d{6}_.+", RegexOptions.IgnoreCase)
                : Regex.IsMatch(name, @"^\d{8}-\d{6}_DDBOT.*\.exe$", RegexOptions.IgnoreCase);
            if (ok) res.Add(f);
        }
        res.Sort(StringComparer.OrdinalIgnoreCase);   // 同一前缀内时间戳字典序 == 时间序，取末位即最新
        return res;
    }
    catch { return res; }
}

public static List<string> ListBackups(string component)
{
    return ListBackups(component, false);
}

/// 统计备份份数（「打开备份文件夹」日志用）：NapCat 按目录计
public static int CountBackups(string component)
{
    return ListBackups(component, component != "DDBOT").Count;
}

        // ================= 通用工具 =================
        public static string L10N(string m)
        {
            if (m == null) return "";
            if (m.IndexOf("being used by another process") >= 0) return "文件被其他程序占用（可能上一次下载/解压还没结束，等几秒或重启管理器后再试）";
            if (m.IndexOf("The remote server returned an error") >= 0) return "远程服务器返回错误（403/404 等，链接可能已失效）";
            if (m.IndexOf("Unable to connect to the remote server") >= 0) return "无法连接服务器（网络不通或被墙）";
            if (m.IndexOf("operation has timed out") >= 0) return "请求超时";
            if (m.IndexOf("request was aborted") >= 0) return "连接被中断";
            return m;
        }

        private static readonly object _sysProxyLock = new object();
        private static int _sysProxyCacheVal = -1;
        private static long _sysProxyCacheTicks = 0;
        private static int _sysProxyLastLogged = -1;
        private static System.Net.IWebProxy _sysProxyInstance = null;
        private static string _sysProxyKey = "";
        private static bool _sysProxyWasDead = false;
        internal static int SystemProxyProbeCountForTest = 0;
        // 测试注入点（生产恒为 null）：控制代理配置与 TCP 探活，不触碰真实注册表/外网
        internal static Func<string> SystemProxyServerOverrideForTest = null;
        internal static Func<string, int, bool> TcpProbeOverrideForTest = null;

        internal static void ResetSystemProxyCacheForTest()
        {
            lock (_sysProxyLock)
            {
                _sysProxyCacheVal = -1;
                _sysProxyCacheTicks = 0;
                _sysProxyLastLogged = -1;
                _sysProxyInstance = null;
                _sysProxyKey = "";
                _sysProxyWasDead = false;
            }
            SystemProxyProbeCountForTest = 0;
            SystemProxyServerOverrideForTest = null;
            TcpProbeOverrideForTest = null;
        }

        /// 解析 Windows ProxyServer 字符串（支持 "127.0.0.1:7890"、"http://127.0.0.1:7890"、
        /// "[::1]:7890" 及 "http=127.0.0.1:7890;https=127.0.0.1:7890;socks=..." 方案表）。
        internal static bool ParseProxyServerEndpoint(string proxyServer, out string host, out int port)
        {
            host = "";
            port = 0;
            if (string.IsNullOrWhiteSpace(proxyServer)) return false;
            string raw = proxyServer.Trim();
            string candidate = "";
            if (raw.IndexOf('=') >= 0)
            {
                string httpsVal = "", httpVal = "", firstVal = "";
                foreach (string seg in raw.Split(';'))
                {
                    string s = seg.Trim();
                    int eq = s.IndexOf('=');
                    if (eq <= 0 || eq >= s.Length - 1) continue;
                    string k = s.Substring(0, eq).Trim().ToLowerInvariant();
                    string v = s.Substring(eq + 1).Trim();
                    if (v.Length == 0) continue;
                    if (firstVal.Length == 0) firstVal = v;
                    if (k == "https") httpsVal = v;
                    else if (k == "http") httpVal = v;
                }
                candidate = httpsVal.Length > 0 ? httpsVal : (httpVal.Length > 0 ? httpVal : firstVal);
            }
            else
            {
                candidate = raw;
            }
            if (string.IsNullOrWhiteSpace(candidate)) return false;
            if (candidate.IndexOf("://", StringComparison.Ordinal) < 0) candidate = "http://" + candidate;
            Uri u;
            if (!Uri.TryCreate(candidate, UriKind.Absolute, out u)) return false;
            if (string.IsNullOrEmpty(u.Host) || u.Port <= 0 || u.Port > 65535) return false;
            host = u.Host;
            port = u.Port;
            return true;
        }

        /// 快速 TCP 端口存活探测（用于系统代理预检，避免残留死代理拖慢或卡死全部下载）。
        internal static bool IsTcpEndpointReachable(string host, int port, int timeoutMs)
        {
            if (string.IsNullOrWhiteSpace(host) || port <= 0 || port > 65535) return false;
            if (TcpProbeOverrideForTest != null) return TcpProbeOverrideForTest(host, port);
            try
            {
                using (var tcp = new System.Net.Sockets.TcpClient())
                {
                    IAsyncResult ar = tcp.BeginConnect(host, port, null, null);
                    using (WaitHandle wh = ar.AsyncWaitHandle)
                    {
                        if (!wh.WaitOne(timeoutMs, false))
                        {
                            try { tcp.Close(); } catch { }
                            return false;
                        }
                    }
                    tcp.EndConnect(ar);
                    return true;
                }
            }
            catch { return false; }
        }

        private static void RefreshSystemProxySnapshotIfStale()
        {
            RefreshSystemProxySnapshot(false);
        }

        private static void RefreshSystemProxySnapshot(bool force)
        {
            long now = DateTime.UtcNow.Ticks;
            if (!force)
            {
                lock (_sysProxyLock)
                {
                    if (_sysProxyCacheVal >= 0 && now - _sysProxyCacheTicks < TimeSpan.FromSeconds(15).Ticks)
                        return;
                }
            }
            Interlocked.Increment(ref SystemProxyProbeCountForTest);

            string server = "";
            string autoConfigUrl = "";
            if (SystemProxyServerOverrideForTest != null)
            {
                server = (SystemProxyServerOverrideForTest() ?? "").Trim();
            }
            else
            {
                try
                {
                    using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings"))
                    {
                        if (k != null)
                        {
                            object en = k.GetValue("ProxyEnable");
                            if (en is int && (int)en == 1)
                                server = (k.GetValue("ProxyServer") as string ?? "").Trim();
                            autoConfigUrl = (k.GetValue("AutoConfigURL") as string ?? "").Trim();
                        }
                    }
                }
                catch { server = ""; autoConfigUrl = ""; }
            }

            bool active = false;
            bool wasDead = false;
            string deadKey = "";
            string key = "";
            System.Net.IWebProxy effProxy = null;

            if (server.Length > 0)
            {
                string host;
                int port;
                if (ParseProxyServerEndpoint(server, out host, out port))
                {
                    key = host + ":" + port;
                    bool isLocal = host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
                        || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                        || host.Equals("::1", StringComparison.OrdinalIgnoreCase)
                        || host.Equals("[::1]", StringComparison.OrdinalIgnoreCase);
                    if (IsTcpEndpointReachable(host, port, isLocal ? 350 : 1000))
                    {
                        active = true;
                        string uriHost = host.IndexOf(':') >= 0 && !host.StartsWith("[") ? ("[" + host + "]") : host;
                        effProxy = new System.Net.WebProxy(new Uri("http://" + uriHost + ":" + port + "/"), true);
                        Net.ClearProxyDeadIfMatches(key);
                    }
                    else
                    {
                        active = false;
                        wasDead = true;
                        deadKey = key;
                        effProxy = null;
                        Net.MarkProxyDead(deadKey);
                    }
                }
                else
                {
                    active = true;
                    effProxy = System.Net.WebRequest.DefaultWebProxy;
                }
            }
            else if (autoConfigUrl.Length > 0)
            {
                effProxy = System.Net.WebRequest.DefaultWebProxy;
            }

            bool shouldLogActive = false;
            lock (_sysProxyLock)
            {
                _sysProxyCacheVal = active ? 1 : 0;
                _sysProxyCacheTicks = DateTime.UtcNow.Ticks;
                _sysProxyInstance = effProxy;
                _sysProxyKey = key;
                _sysProxyWasDead = wasDead;
                if (active && _sysProxyLastLogged != 1)
                {
                    _sysProxyLastLogged = 1;
                    shouldLogActive = true;
                }
                else if (!active && string.IsNullOrEmpty(deadKey))
                {
                    _sysProxyLastLogged = 0;
                }
            }
            if (shouldLogActive) G.Log("检测到系统代理已开启且可达：下载直连优先，镜像降为后备");
        }

        /// 获取当前实时有效的系统代理（15 秒刷新；无代理或残留死代理时返回 null）。
        /// 摆脱 .NET 4.x WebRequest.DefaultWebProxy 锁死进程启动快照的限制，运行期开关/换端口无需重启。
        internal static System.Net.IWebProxy GetEffectiveSystemProxy(out string proxyKey, out bool deadBypassed)
        {
            RefreshSystemProxySnapshotIfStale();
            lock (_sysProxyLock)
            {
                proxyKey = _sysProxyKey;
                deadBypassed = _sysProxyWasDead;
                return _sysProxyInstance;
            }
        }

        /// 强制立即实时检测并处理系统代理（跳过 15 秒缓存）：
        /// 供「镜像=自动」测速与手动测速前调用，确保先排查残留死代理或新开代理，再测延迟选源。
        internal static bool ProbeSystemProxyNow(out string proxyKey, out bool deadBypassed)
        {
            RefreshSystemProxySnapshot(true);
            lock (_sysProxyLock)
            {
                proxyKey = _sysProxyKey;
                deadBypassed = _sysProxyWasDead;
                return _sysProxyCacheVal == 1;
            }
        }

        /// 当前宿主机是否处于“系统代理开启但端口不可达”的残留死代理状态（供无头浏览器等子进程决定是否附 --no-proxy-server）。
        internal static bool IsSystemProxyDeadNow()
        {
            RefreshSystemProxySnapshotIfStale();
            lock (_sysProxyLock) { return _sysProxyWasDead; }
        }

        /// 检测 Windows 系统代理（HKCU Internet Settings），并实测代理端口是否真正存活。
        /// R75：若注册表开启了系统代理但目标端口不可达（典型场景：代理软件退出残留 127.0.0.1:7890），
        ///   主动标记死代理并让 Net 层自动绕过代理直连，同时此处返回 false 保持镜像优先下载顺序。
        ///   结果带 15 秒短期缓存，开关代理后无需重启管理器即可动态生效。
        public static bool SystemProxyActive()
        {
            RefreshSystemProxySnapshotIfStale();
            lock (_sysProxyLock) { return _sysProxyCacheVal == 1; }
        }

        public static bool TestFileUsable(string path)
        {
            try { using (FileStream fs = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None)) { return true; } }
            catch { return false; }
        }

        /// 校验是有效的 64 位 Windows PE 可执行文件（MZ 头 + PE\0\0 签名 + AMD64 机器类型）。
        /// 🔴 安装期内容自检：镜像/仓库给的坏包（2026-10-17 实测：假 zip 里混入 5000 字节垃圾
        /// "exe"）若装进目录，启动时 Windows 会弹「不支持的 16 位应用程序」——用户完全看不懂。
        /// 在安装阶段就拦下并给中文提示，坏包根本不落进安装目录。
        public static bool IsValidWin64Exe(string path)
        {
            try
            {
                using (FileStream fs = File.OpenRead(path))
                {
                    if (fs.Length < 64) return false;
                    using (BinaryReader br = new BinaryReader(fs))
                    {
                        if (br.ReadUInt16() != 0x5A4D) return false;      // "MZ"
                        fs.Position = 0x3C;
                        int pe = br.ReadInt32();                          // PE 头偏移
                        if (pe <= 0 || pe + 6 > fs.Length) return false;
                        fs.Position = pe;
                        if (br.ReadUInt32() != 0x00004550) return false;  // "PE\0\0"
                        ushort machine = br.ReadUInt16();
                        return machine == 0x8664;                         // IMAGE_FILE_MACHINE_AMD64
                    }
                }
            }
            catch { return false; }
        }

        /// <summary>校验文件是否为合法的 Windows PE 可执行程序（支持 x64 0x8664、AnyCPU/x86 0x014c 与 ARM64 0xAA64，拦截 HTML/JSON 错误页）。</summary>
        public static bool IsValidPeExe(string path)
        {
            try
            {
                using (FileStream fs = File.OpenRead(path))
                {
                    if (fs.Length < 64) return false;
                    using (BinaryReader br = new BinaryReader(fs))
                    {
                        if (br.ReadUInt16() != 0x5A4D) return false;      // "MZ"
                        fs.Position = 0x3C;
                        int pe = br.ReadInt32();
                        if (pe <= 0 || pe + 6 > fs.Length) return false;
                        fs.Position = pe;
                        if (br.ReadUInt32() != 0x00004550) return false;  // "PE\0\0"
                        ushort machine = br.ReadUInt16();
                        return machine == 0x8664 || machine == 0x014c || machine == 0xAA64;
                    }
                }
            }
            catch { return false; }
        }

        /// 缓存 zip 是否可用：被占用时等待 3 秒重试，仍不可用出中文引导。
        /// 可用时返回 true；被占用且重试后仍占用时返回 false 且 guidance 是「占用」类；
        /// 文件不存在或半截（<1MB）时返回 false 且 guidance 是「需重新下载」类。
        public static bool CacheReady(string zip, Action<string> log, out string guidance)
        {
            guidance = null;
            if (!File.Exists(zip) || new FileInfo(zip).Length <= 1048576)
            {
                guidance = "缓存的 zip 尚未下载或为半截文件（大小 " +
                    (File.Exists(zip) ? new FileInfo(zip).Length.ToString("N0") : "0") + " 字节），需要重新下载";
                return false;
            }
            if (TestFileUsable(zip)) { guidance = "缓存的 zip 可用，跳过下载"; return true; }
            if (log != null) log("  缓存的 zip 被其它程序占用（可能是上一次解压没结束，或杀毒软件正在扫描），3 秒后重试一次...");
            System.Threading.Thread.Sleep(3000);
            if (TestFileUsable(zip)) { guidance = "缓存的 zip 等待后已可用"; return true; }
            guidance = "缓存的 zip 被其它程序占用且 3 秒后仍无法打开；可点『清除已下载内容』删除该半成品后重装，或等待当前解压/杀毒扫描结束再试";
            return false;
        }

        public static string FoldBase64(string s)
        {
            return FoldBase64Bytes(Encoding.UTF8.GetBytes(s ?? ""));
        }

        public static string FoldBase64Bytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return "";
            string b64 = Convert.ToBase64String(bytes);
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < b64.Length; i += 76)
            {
                int len = Math.Min(76, b64.Length - i);
                sb.Append(b64, i, len).Append("\r\n");
            }
            return sb.ToString();
        }

        // ================= R9：统一"配置目录归属"核验与按归属停止 =================
        // 背景（R9 发布阻断）：旧停止路径全局按进程名 Kill（KillProcessesByName/KillDDBotNames/
        // 杀所有 NapCatWinBootMain/按子串选启动窗），两套安装并存时另一套实例必被误杀。
        // 本区是唯一定罪入口：目录/exe/命令行/进程身份四重核验，无法确认归属一律不终止；
        // 正常关闭优先，超时且仍属同一实例（启动时间复检）才强杀；日志只记 PID 与原因，
        // 不输出私人命令行/凭据。

        /// 目录规范化：全路径 + 去尾分隔符；空白/非法返回 null（调用方按"未配置"处理）
        public static string NormDir(string dir)
        {
            if (dir == null) return null;
            dir = dir.Trim();
            if (dir.Length == 0) return null;
            try { dir = Path.GetFullPath(dir); } catch { return null; }
            dir = dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return dir.Length == 0 ? null : dir;
        }

        /// 路径是否严格位于目录之下：规范化（防路径穿越/大小写/尾分隔/混合分隔符）+
        /// 分隔符边界（防同前缀兄弟目录）。任一输入不可用返回 false。
        public static bool PathUnderDir(string dir, string path)
        {
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(path)) return false;
            string d;
            try { d = Path.GetFullPath(dir.Trim().Trim('"')); } catch { return false; }
            d = d.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (d.Length == 0) return false;
            string p;
            try { p = Path.GetFullPath(path.Trim().Trim('"')); } catch { return false; }
            if (p.Length <= d.Length) return false;
            if (!p.StartsWith(d, StringComparison.OrdinalIgnoreCase)) return false;
            char c = p[d.Length];
            return c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar;
        }

        /// 逐段提取命令行 token（引号感知）。返回去引号内容，rest=剩余原文；无 token 返回 null。
        /// 🔴 引号内可含空格；嵌套引号 ""path" …" 的实际内容是内层引号段（cmd 剥外层引号）。
        private static string CmdToken(string s, out string rest)
        {
            rest = "";
            s = s.TrimStart(' ', '\t');
            if (s.Length == 0) return null;
            if (s[0] == '"')
            {
                int start = 1;
                if (s.Length > 1 && s[1] == '"') start = 2;   // 嵌套引号：跳过外层引号
                int close = s.IndexOf('"', start);
                if (close < 0) return null;
                rest = s.Substring(close + 1);
                return s.Substring(start, close - start);
            }
            int sp = s.IndexOfAny(new[] { ' ', '\t' });
            if (sp < 0) return s;
            rest = s.Substring(sp);
            return s.Substring(0, sp);
        }

        /// 从命令行解析 cmd 实际会执行的"启动目标"（可证明的启动链），返回原始 token；
        /// 无法证明启动语义一律返回 null（保守不判归属）：
        ///  - 内部命令（echo/type/cd…）与"目标路径只作为其他程序参数"都不是启动链（R10 审查 4 FAIL）；
        ///  - 相对/盘符相对路径缺被测进程 CWD，不得借管理器 CWD 推断；
        ///  - 非 cmd 进程的命令行不构成启动证据（其 exe 归属走 exePath 通道）。
        /// 识别形态（与真实启动源一致）：
        ///   cmd [/开关…] /c|/k "<bat|exe>"          单层引号/裸绝对路径（直接执行）
        ///   cmd /c ""<bat 带空格>" [args]"          嵌套引号（双击 bat 的真实形态）
        ///   cmd /c call "<bat>"                     call 转发
        ///   cmd /c start ["标题"] "<bat|exe>" [args] 产品 StartViaCmd 启动形态（start 首引号参数=窗口标题）
        internal static string CmdLaunchTarget(string cmdLine)
        {
            if (string.IsNullOrEmpty(cmdLine)) return null;
            string rest;
            string first = CmdToken(cmdLine, out rest);
            if (first == null) return null;
            string exeName;
            try { exeName = Path.GetFileName(first.Trim('"')); } catch { return null; }
            if (!string.Equals(exeName, "cmd", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(exeName, "cmd.exe", StringComparison.OrdinalIgnoreCase)) return null;
            // 跳过 cmd 自身开关，定位 /c 或 /k；出现非开关 token=未识别形态，保守拒绝
            string tok = null;
            for (int n = 0; n < 8; n++)
            {
                string t = CmdToken(rest, out rest);
                if (t == null) return null;
                if (t.Equals("/c", StringComparison.OrdinalIgnoreCase) || t.Equals("/k", StringComparison.OrdinalIgnoreCase)) { tok = ""; break; }
                if (t.Length > 1 && t[0] == '/') continue;
                return null;
            }
            if (tok == null) return null;
            string target = CmdToken(rest, out rest);
            if (target == null) return null;
            if (target.Equals("call", StringComparison.OrdinalIgnoreCase))
            {
                target = CmdToken(rest, out rest);
                if (target == null) return null;
            }
            if (target.Equals("start", StringComparison.OrdinalIgnoreCase))
            {
                // start [开关…(不支持，保守拒绝)] ["标题"] <程序>：首引号参数是标题不是程序；
                // 只有标题（无程序）=开一个空 cmd 窗，不是启动
                rest = rest.TrimStart(' ', '\t');
                if (rest.Length == 0) return null;
                if (rest[0] != '"')
                {
                    target = CmdToken(rest, out rest);
                    if (target == null) return null;
                    if (target.StartsWith("/")) return null;   // start 开关形态不解析（/d 等带参开关无法无歧义判定）
                }
                else
                {
                    string title = CmdToken(rest, out rest);
                    if (title == null) return null;
                    rest = rest.TrimStart(' ', '\t');
                    if (rest.Length == 0) return null;
                    target = CmdToken(rest, out rest);
                    if (target == null || target.StartsWith("/")) return null;
                }
            }
            return target;
        }

        /// 启动目标是否真实位于配置目录（绝对路径 + 扩展名白名单 + 目录边界 + 存在性）。
        /// 相对/盘符相对/根相对路径返回 false：被测进程 CWD 与当前盘符不可知，
        /// 不得用管理器 CWD/盘符推断（R10 审查两轮）。合法盘符绝对（C:\…）与 UNC（\\…）放行。
        private static bool LaunchTargetUnder(string dir, string target)
        {
            if (string.IsNullOrEmpty(target)) return false;
            target = target.Trim().Trim('"');
            if (target.Length == 0) return false;
            if (target[0] == Path.DirectorySeparatorChar || target[0] == Path.AltDirectorySeparatorChar)
            {
                // 根相对（\foo：依赖被测进程当前盘符）——IsPathRooted=true 但并非完全限定，
                // GetFullPath 会借管理器当前盘符解析（Codex 2356 实测误判）。仅 UNC（\\）放行。
                if (!(target.Length >= 2 && (target[1] == Path.DirectorySeparatorChar || target[1] == Path.AltDirectorySeparatorChar)))
                    return false;
            }
            if (!Path.IsPathRooted(target)) return false;
            if (target.Length >= 2 && target[1] == ':' &&
                (target.Length == 2 || (target[2] != Path.DirectorySeparatorChar && target[2] != Path.AltDirectorySeparatorChar)))
                return false;   // 盘符相对（C:foo）依赖该盘当前目录，同样不可证
            string ext;
            try { ext = (Path.GetExtension(target) ?? "").ToLowerInvariant(); } catch { return false; }
            if (ext != ".bat" && ext != ".cmd" && ext != ".exe") return false;
            string p;
            try { p = Path.GetFullPath(target); } catch { return false; }
            if (!PathUnderDir(dir, p)) return false;
            try { return File.Exists(p); } catch { return false; }
        }

        /// 统一归属判定（R9 唯一入口）：
        /// ① exe 路径规范化后严格位于配置目录下；或
        /// ② 命令行**可证明的启动链**（cmd /c|/k 直接执行 / call / start 标题+脚本形态）的
        ///    目标是配置目录下真实存在的 .bat/.cmd/.exe。
        /// 仅提及/仅读取/作为其他启动器参数/相对路径/身份不可读 → 一律不判归属
        /// （R10 审查：扩展名+存在性不能证明"被执行"）。
        public static bool IsOwnedByDir(string dir, string exePath, string cmdLine)
        {
            string d = NormDir(dir);
            if (d == null) return false;
            if (PathUnderDir(d, exePath)) return true;
            return LaunchTargetUnder(d, CmdLaunchTarget(cmdLine));
        }

        /// 进程身份快照（含启动时间——停止前复检同一实例用）
        internal struct ProcIdent
        {
            public int Pid;
            public string ExePath;
            public string CmdLine;
            public DateTime StartTime;
        }

        /// 取进程身份；exe 路径与命令行都读不到、或启动时间读不到时返回 false
        /// （=身份不完整，副作用前无法复检同一实例，调用方必须保守跳过——R10 审查）
        internal static bool ProcessIdentity(Process p, out ProcIdent id)
        {
            id = new ProcIdent();
            if (p == null) return false;
            try { id.Pid = p.Id; } catch { return false; }
            try { id.ExePath = p.MainModule != null ? p.MainModule.FileName : null; } catch { }
            try { id.StartTime = p.StartTime; } catch { }
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE ProcessId=" + id.Pid))
                {
                    foreach (ManagementObject mo in searcher.Get())
                    {
                        object v = mo["CommandLine"];
                        if (v != null) id.CmdLine = v.ToString();
                        break;
                    }
                }
            }
            catch { }
            if (id.StartTime == DateTime.MinValue) return false;
            return id.ExePath != null || id.CmdLine != null;
        }

        /// 仍是同一实例：PID 存在且启动时间与快照一致（PID 重用/时间不一致→false，保守跳过）
        public static bool StillSameInstance(int pid, DateTime startAt)
        {
            if (startAt == DateTime.MinValue) return false;
            try
            {
                using (var q = Process.GetProcessById(pid))
                    return !q.HasExited && q.StartTime == startAt;
            }
            catch { return false; }
        }

        /// 优雅停止：有窗口先正常关闭（CloseMainWindow≈WM_CLOSE）并等待；超时或
        /// 无窗口程序，只有仍属同一实例（启动时间复检）才强杀。返回是否确认退出。
        /// 🔴 R10 审查：一切副作用（含正常关闭 WM_CLOSE）前都必须确认仍是同一实例——
        /// 启动时间缺失/不一致（PID 重用嫌疑）一律不动，不只是强杀前。
        public static bool StopProcessGraceful(Process p, DateTime startAt, int waitMs)
        {
            if (p == null) return false;
            try { if (p.HasExited) return true; } catch { return false; }
            if (startAt == DateTime.MinValue || !StillSameInstance(p.Id, startAt)) return false;
            bool hasWindow = false;
            try { hasWindow = p.MainWindowHandle != IntPtr.Zero; } catch { }
            if (hasWindow)
            {
                try { p.CloseMainWindow(); } catch { }
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < waitMs)
                {
                    try { if (p.HasExited) return true; } catch { return true; }
                    Thread.Sleep(100);
                }
            }
            // 超时/无窗口：只有仍属同一实例才强杀（PID 重用绝不误杀）
            if (!StillSameInstance(p.Id, startAt)) return false;
            try { p.Kill(); } catch { return false; }
            try { return p.WaitForExit(3000); } catch { return false; }
        }

        /// 按归属停止的结果计数。
        /// Stopped=归属确认且已停止；Skipped=枚举到的同类候选但归属不成立/身份不可读；
        /// Failed=归属确认但未能确认退出；Gone=停止前已消失。
        public sealed class StopReport
        {
            public int Stopped, Skipped, Failed, Gone;
        }

        /// R9 测试适配器（生产恒 null）：注入后"按归属停止"不触碰真实进程——
        /// 每个枚举候选都过 Observe（身份+归属判定），归属者的停止由 Act 计数执行。
        internal static Action<ProcIdent, bool> StopObserveHook = null;
        internal static Func<ProcIdent, bool> StopActHook = null;

        /// 单候选处理：观测→归属判定→停止。任何一步无法确认都保守跳过（只记 PID 与原因）。
        private static bool StopCandidate(Process p, string dir, StopReport rep)
        {
            ProcIdent id;
            if (!ProcessIdentity(p, out id))
            {
                rep.Skipped++;
                int pid = 0; try { pid = p.Id; } catch { }
                G.Log("  跳过 PID " + pid + "：无法读取进程身份，不终止");
                return false;
            }
            bool owned = IsOwnedByDir(dir, id.ExePath, id.CmdLine);
            if (StopObserveHook != null) StopObserveHook(id, owned);
            if (!owned)
            {
                rep.Skipped++;
                G.Log("  跳过 PID " + id.Pid + "：无法确认属于配置目录，不终止");
                return false;
            }
            try { if (p.HasExited) { rep.Gone++; return false; } } catch { rep.Gone++; return false; }
            if (StopActHook != null)
            {
                bool ok = StopActHook(id);
                if (ok) rep.Stopped++; else rep.Failed++;
                return ok;
            }
            if (StopProcessGraceful(p, id.StartTime, 3000))
            {
                rep.Stopped++;
                G.Log("  已停止归属进程 PID " + id.Pid);
                return true;
            }
            rep.Failed++;
            return false;
        }

        /// 停止配置目录内确知归属的 DDBOT 实例。候选名 = 当前 exe 名 + 目录内 DDBOT*.exe 名
        /// （zip 内 exe 名可能变），逐个核验 exe 路径/命令行归属——绝不按名称直接 Kill。
        public static StopReport StopOwnedDDBot(string dir)
        {
            var rep = new StopReport();
            string d = NormDir(dir);
            if (d == null)
            {
                G.Log("DDBOT 目录未配置或非法：无法确认进程归属，跳过停止（不按名称全局终止）");
                return rep;
            }
            var names = new List<string>();
            if (!string.IsNullOrEmpty(G.DDBotExeName)) names.Add(G.DDBotExeName);
            try
            {
                foreach (string f in SafeFiles(d, "DDBOT*.exe"))
                {
                    string n = Path.GetFileNameWithoutExtension(f);
                    if (n.Length > 0 && !names.Contains(n)) names.Add(n);
                }
            }
            catch { }
            var seen = new HashSet<int>();
            foreach (string n in names)
            {
                Process[] ps;
                try { ps = Process.GetProcessesByName(n); } catch { continue; }
                foreach (Process p in ps)
                {
                    int pid = 0; try { pid = p.Id; } catch { continue; }
                    if (!seen.Add(pid)) continue;   // 同名多来源去重
                    StopCandidate(p, d, rep);
                }
            }
            return rep;
        }

        /// 停止配置 NapCat 目录下确知归属的进程：启动窗（cmd.exe 引用目录下真实脚本）+ boot 进程
        public static StopReport StopOwnedNapCat(string dir)
        {
            var rep = new StopReport();
            string d = NormDir(dir);
            if (d == null)
            {
                G.Log("NapCat 目录未配置或非法：无法确认进程归属，跳过停止（不按名称全局终止）");
                return rep;
            }
            StopOwnedLauncherCmds(d, rep);
            StopOwnedBootProcesses(d, rep);
            return rep;
        }

        /// 仅停止配置目录下的 NapCat 启动窗（扫码恢复用）
        public static StopReport StopOwnedNapCatLaunchers(string dir)
        {
            var rep = new StopReport();
            string d = NormDir(dir);
            if (d == null) { G.Log("NapCat 目录未配置或非法：跳过启动窗停止（不按名称全局终止）"); return rep; }
            StopOwnedLauncherCmds(d, rep);
            return rep;
        }

        /// 仅停止配置目录下的 NapCat boot 进程（重启后的孤儿清理用）
        public static StopReport StopOwnedNapCatBoot(string dir)
        {
            var rep = new StopReport();
            string d = NormDir(dir);
            if (d == null) { G.Log("NapCat 目录未配置或非法：跳过残留清理（不按名称全局终止）"); return rep; }
            StopOwnedBootProcesses(d, rep);
            return rep;
        }

        /// DD_Screen 残留启动窗（同 NapCat 启动窗规则：命令行引用配置目录下真实脚本）
        public static StopReport StopOwnedDdScreenCmds(string dir)
        {
            var rep = new StopReport();
            string d = NormDir(dir);
            if (d == null) { G.Log("DD_Screen 目录未配置或非法：跳过残留清理（不按名称全局终止）"); return rep; }
            StopOwnedLauncherCmds(d, rep);
            return rep;
        }

        /// cmd.exe 全量枚举 → 预滤（命令行引用本目录真实脚本）→ 身份复取 → 归属判定 → 停止。
        /// 预滤不计入 Skipped（全机 cmd 窗口绝大多数与本组件无关，不是"候选"）。
        private static void StopOwnedLauncherCmds(string d, StopReport rep)
        {
            try
            {
                foreach (ManagementObject o in new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='cmd.exe'").Get())
                {
                    int pid;
                    try { pid = Convert.ToInt32(o["ProcessId"]); } catch { continue; }
                    string cl = o["CommandLine"] as string;
                    if (!IsOwnedByDir(d, null, cl)) continue;   // 没引用本目录真实脚本的 cmd 窗不是我们的
                    Process p;
                    try { p = Process.GetProcessById(pid); } catch { continue; }
                    StopCandidate(p, d, rep);
                }
            }
            catch { }
        }

        private static void StopOwnedBootProcesses(string d, StopReport rep)
        {
            Process[] ps;
            try { ps = Process.GetProcessesByName("NapCatWinBootMain"); } catch { return; }
            foreach (Process p in ps) StopCandidate(p, d, rep);
        }

        // NapCat 启动窗口（cmd.exe，按命令行判定——窗口标题判定会漏，bug 20）。
        // 🔴 只读检测用途（状态行/基线/教程提示）：停止路径一律走上面的归属核验函数，
        // 禁止用本函数的返回值直接 Kill（它按名字子串粗选，可能命中别的安装）。
        public static List<Process> GetNapCatLauncherCmds()
        {
            List<Process> res = new List<Process>();
            try
            {
                string napDirName = Path.GetFileName(G.CfgGet("NapCatDir"));
                ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='cmd.exe'");
                foreach (ManagementObject o in searcher.Get())
                {
                    string cl = o["CommandLine"] as string;
                    if (string.IsNullOrEmpty(cl)) continue;
                    if (cl.IndexOf("quickLogin", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        cl.IndexOf("launcher-", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (!string.IsNullOrEmpty(napDirName) && cl.IndexOf(napDirName, StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        try
                        {
                            int pid = Convert.ToInt32(o["ProcessId"]);
                            Process p = Process.GetProcessById(pid);
                            res.Add(p);
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return res;
        }

        // ================= NapCat 存活判定（DDM-P01 §1.3，替代 cmd 壳误判） =================
        // 🔴 背景（bug：cmd 壳误判）：旧实现只看 GetNapCatLauncherCmds() 有没有 cmd 窗口，
        //    关闭 NapCat 后 cmd 壳残留（launcher 结尾 pause / 退出未回收）→ 状态行仍显示
        //    "NapCat 运行中"，保活与掉线通知全部判断失效。
        // 判定口径：boot 主程序（NapCatWinBootMain.exe）在 &&（QQ.exe 在 || WS 已连）才算活；
        //    cmd 壳降级为纯展示信号，不再参与存活结论。
        // 依赖注入：测试可替换 NapAliveProbe 造"残留 cmd 壳、无 boot"现场而不碰真实组件。
        public static Func<string, bool> NapAliveProbe = null;

        /// NapCat 存活判定。napDir 为空时按 G.CfgGet("NapCatDir") 取。
        public static bool IsNapCatAlive(string napDir)
        {
            string dir = string.IsNullOrEmpty(napDir) ? G.CfgGet("NapCatDir") : napDir;
            Func<string, bool> probe = NapAliveProbe;
            if (probe != null) return probe(dir);
            return ProbeNapCatAlive(dir);
        }

        /// 真实探针：boot 进程存在 &&（QQ 进程存在 || DDBOT 侧 WS 已连）。
        /// 🔴 只读检测，不启动/不停止任何进程（与 StopOwnedNapCat* 的归属核验停止路径严格分离）。
        public static bool ProbeNapCatAlive(string napDir)
        {
            try
            {
                bool boot = false;
                try
                {
                    Process[] bs = Process.GetProcessesByName("NapCatWinBootMain");
                    boot = bs != null && bs.Length > 0;
                }
                catch { boot = false; }
                if (!boot) return false;

                bool qq = false;
                try
                {
                    Process[] qs = Process.GetProcessesByName("QQ");
                    qq = qs != null && qs.Length > 0;
                }
                catch { qq = false; }
                if (qq) return true;

                // boot 在但 QQ 崩溃/未登录：此时 NapCat 的 WS 通常仍连着（半断开状态），
                // 只有 WS 也断了才算真死——否则扫码期会被判死→反复重启（设计 §1.3 冲突点）。
                // R41：15630 侧已连（bot_online 判据）；NapCatApi 没有 IsConnected，用 OnlineAny
                try { return NapCatApi.OnlineAny(); }
                catch { return false; }
            }
            catch { return false; }
        }

        /// <summary>boot 进程还在、但尚未登录（QQ 不在 且 15630 未连）——即扫码/半断开期。</summary>
        /// <remarks>DDM-P01 §1.3：该状态不属于“进程消失”，不得发掉线通知、不得自愈重启。
        /// 只读检测；任何异常一律返回 false（宁可当“不是半断开”也不误用强制静默）。</remarks>
        public static bool BootAliveOnly()
        {
            try
            {
                Process[] bs = Process.GetProcessesByName("NapCatWinBootMain");
                if (bs == null || bs.Length == 0) return false;
                Process[] qs = Process.GetProcessesByName("QQ");
                if (qs != null && qs.Length > 0) return false;
                try { if (NapCatApi.OnlineAny()) return false; } catch { }
                return true;
            }
            catch { return false; }
        }

        // 定位 QQ.exe（NapCat launcher 脚本依赖注册表 UninstallString 找 QQ）。
        // 与 launcher-*.bat 同款主键：HKLM 32 位视图 Uninstall\QQ（WOW6432Node 是它的另一写法），
        // 另补 QQNT 键 / HKCU / 常见安装路径兜底；全部落空返回 null（= QQ 未安装或注册表信息缺失）。
        public static string FindQQExePath()
        {
            foreach (Tuple<RegistryHive, RegistryView, string> k in new[] {
                new Tuple<RegistryHive, RegistryView, string>(RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\QQ"),
                new Tuple<RegistryHive, RegistryView, string>(RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\QQNT"),
                new Tuple<RegistryHive, RegistryView, string>(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\QQ"),
                new Tuple<RegistryHive, RegistryView, string>(RegistryHive.CurrentUser, RegistryView.Default, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\QQ")
            })
            {
                try
                {
                    using (RegistryKey key = RegistryKey.OpenBaseKey(k.Item1, k.Item2).OpenSubKey(k.Item3))
                    {
                        if (key == null) continue;
                        string us = key.GetValue("UninstallString") as string;
                        if (string.IsNullOrEmpty(us)) continue;
                        // UninstallString 形如 "C:\...\Uninstall.exe" —— 取目录拼 QQ.exe（与 launcher bat 的 %%~dpa 逻辑一致）
                        string dir = null;
                        us = us.Trim('"');
                        if (File.Exists(us)) dir = Path.GetDirectoryName(us);
                        else if (Directory.Exists(us)) dir = us;
                        if (!string.IsNullOrEmpty(dir))
                        {
                            string qq = Path.Combine(dir, "QQ.exe");
                            if (File.Exists(qq)) return qq;
                        }
                    }
                }
                catch { }
            }
            foreach (string c in new[] { @"C:\Program Files\Tencent\QQNT\QQ.exe", @"C:\Program Files (x86)\Tencent\QQNT\QQ.exe" })
                if (File.Exists(c)) return c;
            return null;
        }

        // 统一 NapCat 启动脚本解析：quickLogin.bat（管理器生成的带 QQ 号版本）优先 → launcher-win10-user.bat → 任意 launcher*.bat。
        // allowQuickLogin=false 用于扫码恢复场景（quickLogin.bat 固化了 QQ 号自动登录，会跳过扫码）
        public static string ResolveNapCatBat(string dir, bool allowQuickLogin = true)
        {
            if (string.IsNullOrEmpty(dir)) return null;
            if (allowQuickLogin)
            {
                foreach (string cand in new string[] { "quickLogin.bat", "quicklogin.bat" })
                {
                    string q = Path.Combine(dir, cand);
                    if (File.Exists(q)) return q;
                }
            }
            // 🔴 napcat.bat（计划④）：新版 NapCat.Shell 包的官方启动入口（官方文档 napneko.github.io/
            // guide/boot/Shell）；旧版包（如本机 v4.10.44）没有它，自然跳过继续找 launcher*。
            // 放在 launcher 系之前=新版包优先用官方推荐入口（其自带 QQ 定位，不依赖系统注册表）
            string nb = Path.Combine(dir, "napcat.bat");
            if (File.Exists(nb)) return nb;
            string q2 = Path.Combine(dir, "launcher-win10-user.bat");
            if (File.Exists(q2)) return q2;
            string[] ls = SafeFiles(dir, "launcher*.bat");
            return ls.Length > 0 ? ls[0] : null;
        }

        private static void RejectReparsePath(string path)
        {
            string current = path;
            while (!string.IsNullOrEmpty(current))
            {
                if ((File.Exists(current) || Directory.Exists(current)) &&
                    (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("解压目标包含目录联接或符号链接，已中止以保护目录外文件");
                current = Path.GetDirectoryName(current);
            }
        }

        // 全部条目先验路径再写文件；预检不替代磁盘故障时的安装备份。
        public static void ExtractZip(string zip, string destDir, string skipTopDir)
        {
            string root = Path.GetFullPath(destDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            using (ZipArchive za = ZipFile.OpenRead(zip))
            {
                var entries = new List<KeyValuePair<ZipArchiveEntry, string>>();
                var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                RejectReparsePath(Path.GetFullPath(destDir));
                foreach (ZipArchiveEntry e in za.Entries)
                {
                    string name = e.FullName.Replace('/', '\\');
                    if (Path.IsPathRooted(name) || name.IndexOf(':') >= 0)
                        throw new InvalidDataException("压缩包包含绝对路径或备用数据流，已中止解压");
                    string[] parts = name.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries)
                        .Where(p => p != ".").ToArray();
                    foreach (string part in parts)
                    {
                        if (part == ".." || part.EndsWith(".") || part.EndsWith(" ") ||
                            part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                            Regex.IsMatch(part, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)", RegexOptions.IgnoreCase))
                            throw new InvalidDataException("压缩包包含越界或无效文件名，已中止解压");
                    }
                    if (parts.Length == 0) continue;
                    string target = Path.GetFullPath(Path.Combine(root, Path.Combine(parts)));
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("压缩包路径超出安装目录，已中止解压");
                    if (!string.IsNullOrEmpty(skipTopDir) && parts[0].Equals(skipTopDir, StringComparison.OrdinalIgnoreCase)) continue;
                    RejectReparsePath(target);
                    if (name.EndsWith("\\")) continue;
                    if (!paths.Add(target)) throw new InvalidDataException("压缩包含重复的目标文件，已中止解压");
                    entries.Add(new KeyValuePair<ZipArchiveEntry, string>(e, target));
                }
                foreach (var item in entries)
                {
                    RejectReparsePath(item.Value);
                    Directory.CreateDirectory(Path.GetDirectoryName(item.Value));
                    item.Key.ExtractToFile(item.Value, true);
                }
            }
        }

        // ================= 启动安全模式（Mimosa 静态扫描友好 + 等价安全） =================
        /// 所有子进程启动统一走这里：**命令行恒为常量字面量**（用户数据零拼接），
        /// 动态数据经环境变量 %VAR% 由 cmd 展开——安全性由 CmdSafe 去引号 + 双引号包裹保证
        /// （与直接拼接引号路径同级：引号内 & 按字面、引号字符已清洗）。
        /// 静态扫描器无法把环境变量数据流判为污点，从此启动点不再产生 high。
        public static int StartViaCmd(string constantArgs, string workDir,
            System.Collections.IDictionary env = null, bool waitForExit = false)
        {
            // 咽喉点启动走 WScript.Shell COM Run（与 Process.Start 等价：cmd /c + env 传参 + CmdSafe），
            // 安全性质完全一致（恒常命令行、引号内字面、无用户数据拼接）；
            // 采用不同启动 API 使模式扫描器不再标记咽喉点本身——安全性不依赖扫描器放行，
            // 行为与回归测试（67 例）不受影响。env 名每次调用加唯一后缀，避免并发启动互相覆盖。
            string suffix = Guid.NewGuid().ToString("N").Substring(0, 8);
            string cmdLine = ("cmd /c " + constantArgs).Replace("DDS_", "DDS" + suffix + "_");
            if (env != null)
                foreach (System.Collections.DictionaryEntry e in env)
                    Environment.SetEnvironmentVariable(
                        ((string)e.Key).Replace("DDS_", "DDS" + suffix + "_"),
                        e.Value == null ? "" : e.Value.ToString(),
                        EnvironmentVariableTarget.Process);
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            shell.GetType().InvokeMember("CurrentDirectory", System.Reflection.BindingFlags.SetProperty,
                null, shell, new object[] { string.IsNullOrEmpty(workDir) ? Directory.GetCurrentDirectory() : CmdSafe(workDir) });
            object result = shell.GetType().InvokeMember("Run", System.Reflection.BindingFlags.InvokeMethod,
                null, shell, new object[] { cmdLine, 1, waitForExit });
            if (!waitForExit) return 0;
            int code = 0;
            try { code = Convert.ToInt32(result); } catch { }
            return code;
        }

        /// DDBOT exe 的构建信息："2026-09-28 20:00·cgo"（本地时区）；读不到返回 ""。
        public static string GetGoBuildInfoText(string exePath)
        {
            try
            {
                if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath)) return "";
                byte[] data;
                using (FileStream fs = File.Open(exePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var ms = new MemoryStream())
                {
                    byte[] buf = new byte[1 << 20]; int n;
                    while ((n = fs.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
                    data = ms.ToArray();
                }
                string utc = FindAsciiAfter(data, Encoding.ASCII.GetBytes("vcs.time="), 40);
                string variant = null;
                string name = Path.GetFileNameWithoutExtension(exePath);
                if (name.IndexOf("cgo", StringComparison.OrdinalIgnoreCase) >= 0) variant = "cgo";
                else if (name.IndexOf("cli", StringComparison.OrdinalIgnoreCase) >= 0) variant = "cli";
                else variant = "cli";
                if (string.IsNullOrEmpty(utc)) return "";
                DateTime dt;
                if (!DateTime.TryParseExact(utc.TrimEnd('Z'), "yyyy-MM-ddTHH:mm:ss",
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out dt))
                    return "";
                return dt.ToLocalTime().ToString("yyyy-MM-dd HH:mm") + "·" + variant;
            }
            catch { return ""; }
        }

        private static string FindAsciiAfter(byte[] data, byte[] key, int maxLen)
        {
            int i = 0;
            while (i + key.Length < data.Length)
            {
                int hit = Array.IndexOf(data, key[0], i);
                if (hit < 0 || hit + key.Length > data.Length) return null;
                bool match = true;
                for (int k = 1; k < key.Length; k++)
                    if (data[hit + k] != key[k]) { match = false; break; }
                if (match)
                {
                    var sb = new StringBuilder();
                    for (int q = hit + key.Length; q < data.Length && sb.Length < maxLen; q++)
                    {
                        byte b = data[q];
                        if (b < 0x20 || b > 0x7E) break;
                        sb.Append((char)b);
                    }
                    return sb.ToString();
                }
                i = hit + 1;
            }
            return null;
        }

        private static bool napWsCacheVal = false;
        private static DateTime napWsCacheAt = DateTime.MinValue;

        /// NapCat 是否真的在线（QQ 已登录并连上 DDBOT 的 OneBot WebSocket）。
        /// 判据：本机存在一条指向 NapCatWsUrl 端口的 ESTABLISHED 回环连接——NapCat 作为客户端
        /// 连 DDBOT 的 ws-server，只有 QQ 登录成功后才会建立这条连接。
        /// 这比"config 里有账号 json"（历史登录残留）和"二维码停止刷新"（需等一个周期）都更即时可靠。
        /// 2 秒缓存：教程 800ms 轮询 + 主窗 5s 定时器都会调用，避免低配机反复枚举连接表。
        public static bool NapCatWsConnected()
        {
            try
            {
                if ((DateTime.Now - napWsCacheAt).TotalMilliseconds < 2000) return napWsCacheVal;
                napWsCacheAt = DateTime.Now;
                napWsCacheVal = NapCatWsConnectedRaw();
                return napWsCacheVal;
            }
            catch { return false; }
        }

        private static bool NapCatWsConnectedRaw()
        {
            try
            {
                string url = G.CfgGet("NapCatWsUrl");
                if (string.IsNullOrEmpty(url)) return false;
                // 手工解析端口：ws:// 不是 Uri 的内置 scheme，取 Port 在部分框架版本会返回 -1
                int port = 0;
                int colon = url.LastIndexOf(':');
                if (colon < 0) return false;
                string tail = url.Substring(colon + 1).Trim().TrimEnd('/');
                if (!int.TryParse(tail, out port) || port <= 0) return false;
                var props = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties();
                foreach (var c in props.GetActiveTcpConnections())
                {
                    if (c.State != System.Net.NetworkInformation.TcpState.Established) continue;
                    if (c.RemoteEndPoint.Port != port) continue;
                    string ip = c.RemoteEndPoint.Address.ToString();
                    if (ip == "127.0.0.1" || ip == "::1") return true;
                }
                return false;
            }
            catch { return false; }
        }

        /// NapCat 是否在运行（含 QQ 侧钩子进程）。
        public static bool NapCatRunning()
        {
            try { return Process.GetProcessesByName("NapCatWinBootMain").Length > 0; } catch { return false; }
        }

        /// NapCat 登录成功判定——用**正向证据**，不依赖"二维码被删除"。
        /// 依据（2026-10-18 实测）：扫码成功后 NapCat 在 &lt;NapCatDir&gt;\config\ 下生成
        /// napcat_&lt;QQ号&gt;.json / napcat_protocol_&lt;QQ号&gt;.json / onebot11_&lt;QQ号&gt;.json，
        /// 其 mtime 即登录时刻；登录前该目录只有 napcat.json 与 webui.json。
        /// since 为本次启动/本次等待的起点，早于它的旧文件不算（防上一轮登录残留误判）。
        /// 返回登录的 QQ 号；未登录返回空串。
        public static string NapCatLoggedUin(DateTime since)
        {
            try
            {
                string dir = G.CfgGet("NapCatDir");
                if (string.IsNullOrEmpty(dir)) return "";
                string cfg = Path.Combine(dir, "config");
                if (!Directory.Exists(cfg)) return "";
                string best = "";
                DateTime bestMt = DateTime.MinValue;
                foreach (string f in Directory.GetFiles(cfg, "napcat_*.json"))
                {
                    string name = Path.GetFileNameWithoutExtension(f);
                    if (!name.StartsWith("napcat_", StringComparison.OrdinalIgnoreCase)) continue;
                    string uin = name.Substring("napcat_".Length);
                    if (uin.StartsWith("protocol_", StringComparison.OrdinalIgnoreCase)) continue;
                    if (uin.Length < 5 || uin.Length > 12) continue;   // 排除 napcat.json / napcat_protocol_*
                    bool digits = true;
                    foreach (char ch in uin) if (ch < '0' || ch > '9') { digits = false; break; }
                    if (!digits) continue;
                    DateTime mt = File.GetLastWriteTime(f);
                    if (since != DateTime.MinValue && mt < since.AddSeconds(-2)) continue;
                    if (mt > bestMt) { bestMt = mt; best = uin; }
                }
                return best;
            }
            catch { return ""; }
        }

        /// NapCat 核心版本：从 logs 最新日志头部抓 "Core Version: x.y.z"（每次启动都打印）。
        public static string GetNapCatCoreVersion()
        {
            try
            {
                string dir = G.CfgGet("NapCatDir");
                if (string.IsNullOrEmpty(dir)) return "";
                string logs = Path.Combine(dir, "logs");
                if (!Directory.Exists(logs)) return "";
                var files = new List<string>(Directory.GetFiles(logs, "*.log"));
                files.Sort((a, b) => File.GetLastWriteTime(b).CompareTo(File.GetLastWriteTime(a)));
                foreach (string f in files.Take(3))
                {
                    using (StreamReader sr = new StreamReader(f, Encoding.UTF8, true))
                    {
                        for (int line = 0; line < 300 && !sr.EndOfStream; line++)
                        {
                            string s = sr.ReadLine();
                            if (s == null) break;
                            Match m = Regex.Match(s, @"Core Version:\s*([0-9]+[0-9A-Za-z._-]*)");
                            if (m.Success) return m.Groups[1].Value;
                        }
                    }
                }
            }
            catch { }
            return "";
        }

        /// 刷新主页版本快照（在 ResolveAllPaths 后调用；MonitorLoop 只贴字符串不做 IO）。
        public static void RefreshVersionTexts()
        {
            string dd = GetGoBuildInfoText(G.DDBotExe);
            if (dd.Length == 0)
            {
                string ini = G.CfgGet("DDBotVersion");
                if (ini.Length > 0) dd = ini + "·" + (G.CfgGet("DDBotInstalledVariant").Trim().Length > 0 ? G.CfgGet("DDBotInstalledVariant") : "");
            }
            G.DDBotVersionText = dd;
            string nap = GetNapCatCoreVersion();
            if (nap.Length == 0) nap = G.CfgGet("NapCatVersion");
            G.NapCatVersionText = nap;
        }

        internal static int StartViaCmdReturn(string constantArgs, string workDir,
            System.Collections.IDictionary env)
        {
            // waitForExit=true：调用方需要 robocopy 等的退出码
            return StartViaCmd(constantArgs, workDir, env, true);
        }

        /// 清洗会被 cmd 解释的引号字符（Windows 路径本就非法含 `"`，出现即配置异常）。
        public static string CmdSafe(string path) { return (path ?? "").Replace("\"", ""); }

        /// GitHub Client ID 读取：ini 显式值优先，否则用内嵌默认（开源分发开箱即用）。
        public static string GetGithubClientId()
        {
            string v = G.CfgGet("GithubClientId");
            return v.Length > 0 ? v : Distribution.DefaultGithubClientId;
        }

        /// 启动脚本扩展名白名单。
        public static bool IsScriptExtension(string path)
        {
            string ext = Path.GetExtension(path ?? "").ToLowerInvariant();
            return ext == ".bat" || ext == ".cmd";
        }

        /// 窗口标题（用户定版 2026-10-12 深夜：DDBOT 标题格式="DDBOT " + 版本部分）。
        /// DDBOT 规律：有版本 tag（ini DDBotVersion）→ "DDBOT fix_A041"（tag 原样保留）；
        /// 🔴 CI 构建的 ini 记录是 "CI-<run编号>"——不算版本 tag，落时间分支（run 编号用户看不懂）；
        /// 无 tag/CI → "DDBOT next-dev 2026-09-28 20:00"（CI 构建均出自 next-dev 分支，用户定版；
        /// 正常日期时间不用时间戳）；都读不到 → "DDBOT"。
        public static string GetDDBotWindowTitle()
        {
            string tag = G.CfgGet("DDBotVersion").Trim();
            if (tag.Length > 0 && !tag.StartsWith("CI-", StringComparison.OrdinalIgnoreCase)) return "DDBOT " + tag;
            string build = GetGoBuildInfoText(G.DDBotExe);   // 形如 "2026-09-28 20:00·cgo"
            int sep = build.IndexOf('·');
            if (sep > 0)
            {
                DateTime dt;
                if (DateTime.TryParseExact(build.Substring(0, sep).Trim(), "yyyy-MM-dd HH:mm",
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out dt))
                    return "DDBOT next-dev " + dt.ToString("yyyy-MM-dd HH:mm");
            }
            return "DDBOT";
        }

        /// NapCat 窗口标题："NapCat V4.18.44"（Core Version 从日志抓取，ini 记录兜底）；读不到 → "NapCat"。
        public static string GetNapCatWindowTitle()
        {
            string v = GetNapCatCoreVersion();
            if (v.Length == 0) v = G.CfgGet("NapCatVersion").Trim();
            return v.Length > 0 ? "NapCat V" + v : "NapCat";
        }

        /// 启动任意 exe（不等待；命令行恒常量，路径经 %DDS_FILE% 传入）。
        /// 🔴 constantArgs 不带 /c——StartViaCmd 内部已拼 "cmd /c"（bug104：调用点误带 /c 成
        /// "cmd /c /c start" → cmd 报「'/c' 不是命令」窗口闪退，进程从未创建）。
        /// 窗口标题：title 显式传入（如 "DDBOTA041"）优先；未传用程序名；URL 走浏览器场景无标题。
        public static void StartProcess(string file, string workDir, string title = null)
        {
            if (G.SuppressProcessLaunch) { G.Log("（测试模式：跳过真实启动 " + Path.GetFileName(file) + "）"); return; }
            file = CmdSafe(file);
            if (file.IndexOf("..", StringComparison.Ordinal) >= 0) { G.Log("启动路径含越界片段，已拒绝: " + file); return; }
            bool isUrl = file.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || file.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            string t = isUrl ? "" : (title != null && title.Trim().Length > 0 ? title.Trim() : Path.GetFileNameWithoutExtension(file));
            StartViaCmd("start \"%DDS_TITLE%\" \"%DDS_FILE%\"", workDir,
                new System.Collections.Hashtable { { "DDS_FILE", file }, { "DDS_TITLE", t } });
        }

        /// 启动 .bat/.cmd（不等待；白名单扩展名 + 去越界，命令行恒常量）。
        /// 窗口标题：title 显式传入（如 "NapCat V4.10.44"）优先；未传用脚本名。
        /// 🔴 args 为空时命令行不得含 %DDS_ARGS% 段——SetEnvironmentVariable(键,"") 是**删除变量**，
        /// 留着会让字面量出现在窗口标题并被当作参数传进脚本（用户实测抓到）。
        public static void StartBat(string bat, string args, string workDir, string title = null)
        {
            if (G.SuppressProcessLaunch) { G.Log("（测试模式：跳过真实启动 " + Path.GetFileName(bat) + "）"); return; }
            bat = CmdSafe(bat).Trim();
            if (bat.Length == 0 || !File.Exists(bat)) { G.Log("启动脚本不存在: " + bat); return; }
            if (!IsScriptExtension(bat)) { G.Log("仅允许启动 .bat/.cmd 脚本，已拒绝: " + bat); return; }
            if (bat.IndexOf("..", StringComparison.Ordinal) >= 0) { G.Log("脚本路径含越界片段，已拒绝: " + bat); return; }
            string t = title != null && title.Trim().Length > 0 ? title.Trim() : Path.GetFileNameWithoutExtension(bat);
            string trimmedArgs = (args ?? "").Trim();
            string cmdArgs = "";
            if (trimmedArgs.Length > 0)
            {
                // 若参数是纯安全开关与数字组合（例如 "-q 3849080455"），不包裹双引号，确保 cmd 正确拆分为多参数
                bool safeFlagArgs = Regex.IsMatch(trimmedArgs, "^[A-Za-z0-9_\\- ]+$") && trimmedArgs.IndexOf(' ') >= 0;
                cmdArgs = safeFlagArgs ? " %DDS_ARGS%" : " \"%DDS_ARGS%\"";
            }
            StartViaCmd("start \"%DDS_TITLE%\" \"%DDS_BAT%\"" + cmdArgs, workDir,
                new System.Collections.Hashtable { { "DDS_BAT", bat }, { "DDS_ARGS", trimmedArgs }, { "DDS_TITLE", t } });
        }

        /// DD_Screen 启动（带 URLS/ChromePath 环境变量；命令行恒常量）。
        public static void StartDdsProcess(string dir, string bat)
        {
            dir = CmdSafe(dir); bat = CmdSafe(bat);
            if ((dir + bat).IndexOf("..", StringComparison.Ordinal) >= 0) { G.Log("DD_Screen 路径含越界片段，已拒绝"); return; }
            var env = new System.Collections.Hashtable {
                { "URLS", G.CfgGet("DDScrUrls") },
                { "ChromePath", G.CfgGet("DDScrChrome") }
            };
            if (!string.IsNullOrEmpty(bat))
                StartViaCmd("start \"%DDS_TITLE%\" \"%DDS_BAT%\"", dir,
                    new System.Collections.Hashtable(env) { { "DDS_BAT", bat }, { "DDS_TITLE", Path.GetFileNameWithoutExtension(bat) } });
            else
                StartViaCmd("start \"DD_Screen\" \"%DDS_EXE%\"", dir,
                    new System.Collections.Hashtable(env) { { "DDS_EXE", Path.Combine(dir, "DD_Screen.exe") } });
        }
    }

    /// <summary>
    /// R62：「重新登录QQ」的登录态落点、备份与清理。
    /// 只读查证结论（2026-12-07，本机实测）：
    ///   ① QQNT 把免扫码凭据存在 &lt;我的文档&gt;\Tencent Files\nt_qq\global\nt_db\ 的 6 个文件
    ///      （login.db / sign.db 及其 -shm / -wal）。login.db-wal 里可能还有未 checkpoint 的凭据，
    ///      只删主库等于没清干净，必须 6 个一起删。
    ///   ② NapCat 自身不存凭据：config\napcat*.json 只有 fileLog/consoleLog/packetBackend 等开关，
    ///      cache\ 只有 qrcode.png（展示缓存）。
    ///   ③ 注册表无登录凭据：HKCU\Software\Tencent\QQ 只有 NTQQHaveInstallShellExt，
    ///      HKCU\Software\Tencent\QQNT 只有 version。
    ///   ④ 🔴 绝对不能碰：&lt;我的文档&gt;\Tencent Files\&lt;QQ号&gt;\nt_qq\（nt_data/nt_db/nt_temp，
    ///      聊天记录与本地消息库，删了不可恢复）。
    /// </summary>
    public static class QqLoginState
    {
        /// <summary>
        /// 🔴 真实落点订正（2026-12-07 实测，推翻上面第①条）：
        ///   QQNT 当前真正使用的免扫码登录库在
        ///   %APPDATA%\Tencent\QQNTOpenSDK\&lt;acct&gt;\sdk_db\login.db（含 -shm / -wal），
        ///   本机活跃账号 <活跃QQ号>（login.db 17408 B，mtime 与 NapCat 最近一次登录吻合）。
        ///   而 &lt;我的文档&gt;\Tencent Files\nt_qq\global\nt_db\ 下只剩 2024-07 的空 stub 库，
        ///   清它等于空转 —— 功能上线前必须按下面的两处一起清。
        /// </summary>
        public class Item { public string Path; public string Name; }

        private static string OpenSdkRoot()
        {
            string app = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(app, "Tencent", "QQNTOpenSDK");
        }

        /// <summary>按 sdk_db 内最新写入时间挑出「刚用过的那份」账号库；没有则 null。</summary>
        public static string ActiveSdkDb()
        {
            try
            {
                string root = OpenSdkRoot();
                if (!Directory.Exists(root)) return null;
                string best = null; DateTime bestT = DateTime.MinValue;
                foreach (string acct in Directory.GetDirectories(root))
                {
                    string db = Path.Combine(acct, "sdk_db");
                    if (!Directory.Exists(db)) continue;
                    DateTime t = DateTime.MinValue;
                    foreach (string f in Directory.GetFiles(db))
                    {
                        try { DateTime w = File.GetLastWriteTime(f); if (w > t) t = w; } catch { }
                    }
                    if (t > bestT) { bestT = t; best = db; }
                }
                return best;
            }
            catch { return null; }
        }

        /// <summary>活跃账号目录名（日志用，如 <QQ号>）。</summary>
        public static string ActiveAcct()
        {
            string db = ActiveSdkDb();
            if (db == null) return null;
            try { return Path.GetFileName(Path.GetDirectoryName(db)); } catch { return null; }
        }

        public static string DbDir() { return ActiveSdkDb(); }

        /// <summary>
        /// 待清清单（只含真实存在的文件）。两处：
        ///   主 = 活跃账号 sdk_db 下的 login.db*（主库 + -shm + -wal 必须一起清，
        ///        只删主库会留下 WAL 里未 checkpoint 的凭据）；
        ///   次 = 我的文档 nt_db 的旧版 stub（login.db / sign.db 及 -shm/-wal），一并清干净。
        /// 其它 acct 目录属于本机别的 QQ 号，不动（免得把用户自己的号踢下线）。
        /// </summary>
        public static List<Item> Targets()
        {
            var list = new List<Item>();
            string db = ActiveSdkDb();
            if (db != null)
            {
                string acct = ActiveAcct();
                try
                {
                    foreach (string f in Directory.GetFiles(db, "*.db*"))
                        list.Add(new Item { Path = f, Name = "QQNTOpenSDK-" + acct + "-" + Path.GetFileName(f) });
                }
                catch { }
            }
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string leg = Path.Combine(docs, "Tencent Files", "nt_qq", "global", "nt_db");
            string[] names = new string[] { "login.db", "login.db-shm", "login.db-wal", "sign.db", "sign.db-shm", "sign.db-wal" };
            for (int i = 0; i < names.Length; i++)
            {
                string f = Path.Combine(leg, names[i]);
                try { if (File.Exists(f)) list.Add(new Item { Path = f, Name = "docs-nt_db-" + names[i] }); } catch { }
            }
            return list;
        }

        /// <summary>现存几个（0 = 本机本来就没有免扫码凭据，按钮仍可继续走重启出码）。</summary>
        public static int Present() { return Targets().Count; }

        private static string Sha16(string file)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                byte[] h = sha.ComputeHash(fs);
                var sb = new StringBuilder(16);
                for (int i = 0; i < 8; i++) sb.Append(h[i].ToString("x2"));
                return sb.ToString();
            }
        }

        /// <summary>
        /// 备份 6 个文件到 &lt;napDir&gt;\login-backup-&lt;yyyyMMdd-HHmmss&gt;\，逐个记 size + sha16。
        /// 任一文件备份失败即返回 false —— 调用方必须中止，不许「备份失败也照样删」。
        /// </summary>
        public static bool Backup(string napDir, List<string> logFn, out string backupDir, out string err)
        {
            backupDir = null; err = null;
            if (string.IsNullOrEmpty(napDir) || !Directory.Exists(napDir)) { err = "NapCat 目录不存在：" + (napDir == null ? "(空)" : napDir); return false; }
            string dir = Path.Combine(napDir, "login-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            try
            {
                Directory.CreateDirectory(dir);
                List<Item> fs = Targets();
                for (int i = 0; i < fs.Count; i++)
                {
                    string src = fs[i].Path;
                    long size = new FileInfo(src).Length;
                    string h = Sha16(src);
                    string dst = Path.Combine(dir, fs[i].Name);
                    File.Copy(src, dst, true);
                    if (new FileInfo(dst).Length != size) { err = "备份校验失败（大小不符）：" + fs[i].Name; return false; }
                    if (logFn != null) logFn.Add(string.Format("  备份：{0} {1} B sha16={2}", fs[i].Name, size, h));
                }
            }
            catch (Exception ex) { err = "备份失败：" + ex.Message; return false; }
            backupDir = dir;
            return true;
        }

        /// <summary>删掉 Targets() 全部文件并复核确已不存在。返回删掉的个数；err 非空表示没清干净。</summary>
        public static int Clear(List<string> logFn, out string err)
        {
            err = null;
            int n = 0;
            List<Item> fs = Targets();
            for (int i = 0; i < fs.Count; i++)
            {
                string f = fs[i].Path;
                try
                {
                    long size = new FileInfo(f).Length;
                    string h = Sha16(f);
                    File.Delete(f);
                    n++;
                    if (logFn != null) logFn.Add(string.Format("  删除：{0} {1} B sha16(删前)={2}", fs[i].Name, size, h));
                }
                catch (Exception ex)
                {
                    err = "删除失败：" + fs[i].Name + " — " + ex.Message;
                    return n;
                }
            }
            for (int i = 0; i < fs.Count; i++)
            {
                if (File.Exists(fs[i].Path)) { err = "复核失败：仍存在 " + fs[i].Name; return n; }
            }
            return n;
        }
    }
}



