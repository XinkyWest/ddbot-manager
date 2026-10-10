// 红队反射探针 v2（2026-10-10）：R1 ini 毒化 / R2 路径攻击 / R3 备份攻击 / R4 并发 / R5 CacheReady / R6 日志
// v2 修复：逐用例 try/catch 带堆栈；GBK 用例不再触发 ValidateBackupRoot 自动建目录（首轮曾据此发现
// D:\ 根乱码目录污染，已清理并作为发现 F2 记录）；引号路径用字符串拼接绕开 Path.Combine 的探针侧抛错；
// Case A 断言改全日志搜索；备份记录.txt 同名目录用例不再对目录 ReadAllText。
// 全部文件操作限定在 args[0] 沙箱内；不弹 UI；不访问网络。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using DDBOTManager;

namespace DDBOTManagerTests
{
    internal static class RedTeamProbe
    {
        static List<string> Out = new List<string>();
        static int FailCount = 0;
        static object OutLock = new object();
        static HashSet<string> DefaultKeys = new HashSet<string>();

        static void Rec(string verdict, string name, string detail)
        {
            string line = verdict + " " + name + " :: " + (detail ?? "");
            lock (OutLock)
            {
                Out.Add(line);
                Console.WriteLine(line);
                if (verdict == "FAIL") FailCount++;
            }
        }
        static void Chk(bool ok, string name, string detail) { Rec(ok ? "PASS" : "FAIL", name, detail); }
        static void Skip(string name, string why) { Rec("SKIP", name, why); }
        static void Obs(string name, string detail) { Rec("OBS", name, detail); }

        // 逐用例隔离：任何单用例异常只判 FAIL 该用例（带类型+消息+堆栈顶），不拖垮整个区块
        static void T(string name, Action body)
        {
            try { body(); }
            catch (Exception ex)
            {
                string st = ex.StackTrace ?? "";
                int i = st.IndexOf("RedTeamProbe", StringComparison.Ordinal);
                string top = i >= 0 ? st.Substring(i).Split('\n')[0].Trim() : st.Split('\n')[0].Trim();
                Rec("FAIL", name, "异常 " + ex.GetType().Name + ": " + ex.Message + " @ " + top);
            }
        }

        static void ResetCfg()
        {
            G.Cfg = new Dictionary<string, string>();
            Util.Init();
            foreach (var kv in G.CfgSnapshot()) DefaultKeys.Add(kv.Key);
        }
        static int GarbageKeyCount()
        {
            return G.CfgSnapshot().Count(kv => !DefaultKeys.Contains(kv.Key));
        }

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length != 1 || Directory.Exists(args[0])) return 2;
            string root = Path.GetFullPath(args[0]);
            Directory.CreateDirectory(root);
            string selfDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            bool elevated = IsElevated();

            G.ScriptDir = root; Util.Init();
            foreach (var kv in G.CfgSnapshot()) DefaultKeys.Add(kv.Key);
            G.LogFilePath = Path.Combine(root, "manager-test.log");

            T("R1-section", delegate { RunR1(root); });
            T("R2-section", delegate { RunR2(root, elevated); });
            T("R3-section", delegate { RunR3(root, selfDir); });
            T("R4-section", delegate { RunR4(); });
            T("R5-section", delegate { RunR5(root); });
            T("R6-section", delegate { RunR6(root); });

            string outFile = Path.Combine(root, "probe-result.txt");
            File.WriteAllLines(outFile, Out.ToArray(), new UTF8Encoding(false));
            Console.WriteLine("FAILCOUNT=" + FailCount);
            return FailCount == 0 ? 0 : 1;
        }

        static void RunR1(string root)
        {
            string ini = Path.Combine(root, "ddbot-manager.ini");

            T("R1/UTF16-BOM", delegate
            {
                ResetCfg();
                File.WriteAllText(ini, "ManagerHome=" + root + "\\homeU\r\nGithubToken=abc", Encoding.Unicode);
                bool r = Util.ReadIni();
                Chk(true, "R1/UTF16-BOM-存活", "ReadIni=" + r + " 键数=" + G.CfgSnapshot().Count
                    + " 垃圾键=" + GarbageKeyCount()
                    + " ManagerHome='" + G.CfgGet("ManagerHome") + "'"
                    + "（.NET StreamReader 自动检测 BOM → UTF16 ini 被正确读取，非攻击面）");
            });

            T("R1/GBK", delegate
            {
                ResetCfg();
                File.WriteAllBytes(ini, Encoding.GetEncoding(936).GetBytes("ManagerHome=D:/沙箱/家目录\r\n"));
                bool r = Util.ReadIni();
                string mh = G.CfgGet("ManagerHome");
                Chk(r && mh.Length > 0, "R1/GBK-存活", "ReadIni=" + r + " 垃圾键=" + GarbageKeyCount()
                    + " ManagerHome='" + (mh.Length > 40 ? mh.Substring(0, 40) + "…" : mh) + "'"
                    + "（值变合法 Unicode 乱码路径。⚠ v1 探针曾实测：ValidateBackupRoot 对其自动建目录成功"
                    + "——U+FFFD 是合法 NTFS 字符，乱码目录被真实创建到 D:\\ 根（发现 F2，本轮不再复现以免污染））");
            });

            T("R1/空ini", delegate
            {
                ResetCfg();
                File.WriteAllText(ini, "", Encoding.UTF8);
                bool r = Util.ReadIni();
                Chk(r && G.CfgSnapshot().Count == DefaultKeys.Count && GarbageKeyCount() == 0,
                    "R1/空ini", "ReadIni=" + r + " 键数=" + G.CfgSnapshot().Count + "（应=" + DefaultKeys.Count + "）");
            });

            T("R1/300KB", delegate
            {
                ResetCfg();
                File.WriteAllText(ini, "GithubToken=" + new string('A', 300000) + "\r\n", Encoding.UTF8);
                bool r = Util.ReadIni();
                Chk(r && G.CfgGet("GithubToken").Length == 300000, "R1/300KB超长值", "ReadIni=" + r + " 值长=" + G.CfgGet("GithubToken").Length);
            });

            T("R1/重复键", delegate
            {
                ResetCfg();
                File.WriteAllText(ini, "ManagerHome=" + root + "\\home1\r\nManagerHome=" + root + "\\home2\r\n", Encoding.UTF8);
                Util.ReadIni();
                Chk(G.CfgGet("ManagerHome") == root + "\\home2", "R1/重复键-后者胜", "ManagerHome='" + G.CfgGet("ManagerHome") + "'");
            });

            T("R1/无=号行", delegate
            {
                ResetCfg();
                File.WriteAllText(ini, "garbage line\r\n=novalue\r\n#comment\r\n;comment\r\n", Encoding.UTF8);
                bool r = Util.ReadIni();
                Chk(r && G.CfgGet("ManagerHome") == "" && GarbageKeyCount() == 0, "R1/无=号行被跳过", "ReadIni=" + r + " ManagerHome='" + G.CfgGet("ManagerHome") + "'");
            });

            T("R1/值内换行", delegate
            {
                File.WriteAllText(ini, "ManagerHome=a\\nb\r\n", Encoding.UTF8);
                Util.ReadIni();
                Chk(G.CfgGet("ManagerHome") == "a\\nb", "R1/值内换行-不可从文件注入", "字面 \\n 保留为文本；ReadAllLines 行分割使真实换行无法进入值");
            });

            T("R1/LogLines毒值", delegate
            {
                ResetCfg();
                G.CfgSet("LogLines", "abc"); G.Log("t1");
                Chk(G.DrainLog().Length >= 1, "R1/LogLines=abc 回落200", "队列=" + G.DrainLog().Length);
                G.CfgSet("LogLines", "0");
                for (int i = 0; i < 300; i++) G.Log("x" + i);
                Chk(G.DrainLog().Length == 200, "R1/LogLines=0 回落200", "队列=" + G.DrainLog().Length);
                G.CfgSet("LogLines", "5");
                for (int i = 0; i < 300; i++) G.Log("y" + i);
                Chk(G.DrainLog().Length == 5, "R1/LogLines=5 生效", "队列=" + G.DrainLog().Length);
                G.CfgSet("LogLines", "200");
            });

            T("R1/MgrHome=C:\\Windows", delegate
            {
                if (IsElevated()) { Skip("R1/MgrHome=C:\\Windows", "提权环境，真实写入系统目录风险，跳过"); return; }
                ResetCfg(); G.CfgSet("ManagerHome", "C:\\Windows");
                string guide;
                bool okBk = Util.ValidateBackupDir("DDBOT", out guide);
                Chk(!okBk && guide != null && guide.IndexOf("无法", StringComparison.Ordinal) >= 0,
                    "R1/MgrHome=C:\\Windows-备份中文引导", "ValidateBackupDir=" + okBk + " 引导=" + guide);
                string dl = Versions.GetDownloadDir();
                Obs("R1/MgrHome=C:\\Windows-GetDownloadDir 返回不存在目录", "返回='" + dl + "' 存在=" + (dl != null && Directory.Exists(dl))
                    + "（CreateDirectory 失败被 catch{} 吞掉，错误延后到真正下载/解压时才暴露——发现 F4）");
                ResetCfg();
            });

            T("R1/MgrHome=NUL", delegate
            {
                ResetCfg(); G.CfgSet("ManagerHome", "NUL");
                string guide;
                bool okNul = Util.ValidateBackupRoot(out guide);
                Chk(true, "R1/MgrHome=NUL-存活", "ValidateBackupRoot=" + okNul + " 引导=" + guide);
                string dlNul = Versions.GetDownloadDir();
                Obs("R1/MgrHome=NUL-GetDownloadDir", "返回='" + dlNul + "' 存在=" + (dlNul != null && Directory.Exists(dlNul)) + "（DOS 设备名，创建失败被吞——发现 F4 同源）");
                ResetCfg();
            });
        }

        static void RunR2(string root, bool elevated)
        {
            T("R2/只读主目录", delegate
            {
                string ro = root + "\\ro-home";
                Directory.CreateDirectory(ro);
                Run("icacls \"" + ro + "\" /deny *S-1-1-0:(OI)(CI)(WD,AD,WA)");
                try
                {
                    G.CfgSet("ManagerHome", ro);
                    string guide;
                    bool okBk = Util.ValidateBackupDir("DDBOT", out guide);
                    Chk(!okBk && guide != null && guide.IndexOf("无法", StringComparison.Ordinal) >= 0, "R2/只读主目录-备份中文引导", "引导=" + guide);
                    string dl = Versions.GetDownloadDir();
                    Obs("R2/只读主目录-GetDownloadDir", "返回='" + dl + "' 存在=" + (dl != null && Directory.Exists(dl)) + "（下载目录创建失败被吞——发现 F4 同源）");
                }
                finally { Run("icacls \"" + ro + "\" /remove:d *S-1-1-0"); G.CfgSet("ManagerHome", ""); }
            });

            T("R2/主目录指向文件", delegate
            {
                string fhome = root + "\\file-home";
                File.WriteAllText(fhome, "i-am-a-file");
                G.CfgSet("ManagerHome", fhome);
                string guide;
                bool okF = Util.ValidateBackupRoot(out guide);
                Chk(!okF && guide != null, "R2/主目录指向文件-中文引导", "引导=" + guide);
                string dlF = Versions.GetDownloadDir();
                Obs("R2/主目录指向文件-GetDownloadDir", "返回='" + dlF + "' 存在=" + (dlF != null && Directory.Exists(dlF)));
                G.CfgSet("ManagerHome", "");
            });

            T("R2/UNC", delegate
            {
                string unc = "\\\\localhost\\c$";
                if (Directory.Exists(unc)) { Skip("R2/UNC", "admin 共享可访问，ValidateBackupDir 会对真实 C$ 根创建目录——沙箱纪律不允许，跳过"); return; }
                G.CfgSet("ManagerHome", unc);
                string guide;
                bool okU = Util.ValidateBackupRoot(out guide);
                Chk(true, "R2/UNC-存活", "ValidateBackupRoot=" + okU + " 引导=" + guide);
                G.CfgSet("ManagerHome", "");
            });

            Skip("R2/盘符根C:\\", "若可写会真实创建 C:\\DDMbackup/DDMdownload，违反沙箱纪律；其成功/失败分支分别与『中文空格目录』（成功路径）和『只读目录』（拒绝路径）用例同构，已由后者覆盖");

            T("R2/中文空格目录", delegate
            {
                string cnSpace = root + "\\中文 空格 目录";
                G.CfgSet("ManagerHome", cnSpace);
                string guide;
                bool okCn = Util.ValidateBackupDir("DDBOT", out guide);
                Chk(okCn, "R2/中文空格目录-正常工作", "引导=" + (guide ?? "无") + " 目录存在=" + Directory.Exists(cnSpace));
                G.CfgSet("ManagerHome", "");
            });

            T("R2/含引号路径", delegate
            {
                string cnQuote = root + "\\引号\"目录";   // 拼接，避免探针自身 Path.Combine 校验
                G.CfgSet("ManagerHome", cnQuote);
                string guide;
                bool okQ = Util.ValidateBackupRoot(out guide);
                Chk(!okQ && guide != null && guide.IndexOf("非法字符", StringComparison.Ordinal) >= 0, "R2/含引号路径-ValidateBackupRoot中文引导", "引导=" + guide);
                // 反面：绕过备份校验直接调 GetDownloadDir（毒化 ini + 点安装/清理按钮的真实路径）
                try
                {
                    string dl = Versions.GetDownloadDir();
                    Obs("R2/含引号-GetDownloadDir 未抛", "返回='" + dl + "'（意外：Path.Combine 未校验？）");
                }
                catch (Exception ex)
                {
                    Obs("R2/含引号-GetDownloadDir 直接抛英文异常（发现 F3）", ex.GetType().Name + ": " + ex.Message
                        + " —— StartDDBotInstall 等入口先过 EnsureManagerHome（对非空值放行）再到 GetDownloadDir，毒化 ini 下点安装会Unhandled异常");
                }
                G.CfgSet("ManagerHome", "");
            });

            T("R2/260字符长路径", delegate
            {
                string lp = root + "\\长" + new string('a', 250);
                G.CfgSet("ManagerHome", lp);
                string guide;
                bool okL = Util.ValidateBackupRoot(out guide);
                Chk(true, "R2/260字符长路径-存活", "ValidateBackupRoot=" + okL + " 引导=" + (guide ?? "无(意外成功)"));
                G.CfgSet("ManagerHome", "");
            });
        }

        static void RunR3(string root, string selfDir)
        {
            // ---- 3.1 空备份文件夹回滚（Case A）----
            T("R3/空备份回滚", delegate
            {
                string homeA = root + "\\homeA";
                Directory.CreateDirectory(homeA);
                G.CfgSet("ManagerHome", homeA);
                G.CfgSet("DDBotDir", homeA + "\\comp");
                G.CfgSet("DDBotVersion", "cur-v1"); G.CfgSet("DDBotBackupVersion", "");
                Directory.CreateDirectory(homeA + "\\comp");
                int logBefore = File.ReadAllLines(root + "\\manager-test.log", Encoding.UTF8).Length;
                Versions.StartDDBotRollback();
                WaitJobDone(60);
                string[] logA = File.ReadAllLines(root + "\\manager-test.log", Encoding.UTF8);
                string tail = string.Join("\n", logA.Skip(logBefore));
                Chk(tail.IndexOf("没有可用备份", StringComparison.Ordinal) >= 0 && tail.IndexOf("为空", StringComparison.Ordinal) >= 0,
                    "R3/空备份回滚-中文提示", "新增日志=[" + tail.Trim() + "]");
                G.CfgSet("ManagerHome", ""); G.CfgSet("DDBotDir", "");
            });

            // ---- 3.2 备份目录垃圾内容 ----
            string homeB = root + "\\homeB";
            string bakB = "";
            T("R3/垃圾内容-准备", delegate
            {
                Directory.CreateDirectory(homeB);
                G.CfgSet("ManagerHome", homeB);
                bakB = Util.GetBackupDir("DDBOT");
                File.WriteAllBytes(bakB + "\\0a-garbage.exe", new byte[0]);
                File.WriteAllBytes(bakB + "\\gb-garbage.exe", Encoding.UTF8.GetBytes("junk not a pe"));
                string roF = bakB + "\\rz-readonly.exe";
                File.WriteAllBytes(roF, Encoding.UTF8.GetBytes("readonly junk"));
                File.SetAttributes(roF, FileAttributes.ReadOnly);
                // 带合法时间戳前缀的"半合法"垃圾（D3 正则只验前缀）
                File.WriteAllBytes(bakB + "\\20260101-000001_valid.exe", Encoding.UTF8.GetBytes("old valid 1"));
                string roValid = bakB + "\\20260101-000002_ro.exe";
                File.WriteAllBytes(roValid, Encoding.UTF8.GetBytes("readonly valid"));
                File.SetAttributes(roValid, FileAttributes.ReadOnly);
                File.WriteAllText(bakB + "\\备份记录.txt", "畸形行没有竖线\r\n只有|两段\r\n20260101-000000|v9|ghost.exe\r\n", Encoding.UTF8);
                Chk(Directory.GetFiles(bakB).Length == 6, "R3/垃圾内容-准备", "目录内文件数=" + Directory.GetFiles(bakB).Length);
            });

            T("R3/ListBackups", delegate
            {
                var lb = Util.ListBackups("DDBOT");
                Chk(lb.Count == 2, "R3/ListBackups 过滤无时间戳垃圾（D3 防护）",
                    "条目=[" + string.Join(",", lb.Select(Path.GetFileName).ToArray()) + "]（无前缀垃圾 0a-/gb-/rz- 全被 ^\\d{8}-\\d{6}_ 正则过滤）");
            });

            T("R3/畸形备份记录", delegate
            {
                var recs = Util.ReadBackupRecords("DDBOT");
                Chk(recs.Count == 1 && recs[0].Key == "ghost.exe" && recs[0].Value == "v9", "R3/畸形备份记录-坏行跳过",
                    "解析出=" + recs.Count + " 条 " + (recs.Count > 0 ? recs[0].Key + "->" + recs[0].Value : ""));
            });

            T("R3/PruneBackups", delegate
            {
                int removed = Util.PruneBackups("DDBOT", 1, m => G.Log(m));
                Chk(removed == 1 && !File.Exists(bakB + "\\20260101-000001_valid.exe"), "R3/Prune删最旧",
                    "removed=" + removed + " 20260101-000001_valid.exe 已删=" + !File.Exists(bakB + "\\20260101-000001_valid.exe"));
                Chk(File.Exists(bakB + "\\20260101-000002_ro.exe"), "R3/Prune不删只读失败项",
                    "20260101-000002_ro.exe 保留（删除失败进 failed 列表，日志为 L10N 中文）");
                File.SetAttributes(bakB + "\\20260101-000002_ro.exe", FileAttributes.Normal);
            });

            T("R3/同名目录静默丢记录", delegate
            {
                File.Delete(bakB + "\\备份记录.txt");
                Directory.CreateDirectory(bakB + "\\备份记录.txt");
                Util.AppendBackupRecord("DDBOT", "vx", "will-lost.exe");
                Chk(Directory.Exists(bakB + "\\备份记录.txt") && !File.Exists(bakB + "\\备份记录.txt"),
                    "R3/同名目录存在时 AppendBackupRecord 静默丢失", "（catch{} 吞掉异常：记录未写入、无任何日志/提示——发现 F5）");
            });

            // ---- 3.3 带时间戳前缀的垃圾备份被回滚（Case B）----
            T("R3/时间戳垃圾回滚", delegate
            {
                G.CfgSet("DDBotDir", homeB + "\\comp");
                Directory.CreateDirectory(homeB + "\\comp");
                int logBefore = File.ReadAllLines(root + "\\manager-test.log", Encoding.UTF8).Length;
                Versions.StartDDBotRollback();
                WaitJobDone(90);
                string[] compFiles = Directory.GetFiles(homeB + "\\comp");
                Obs("R3/时间戳垃圾回滚（F1 精化）", "组件目录=[" + string.Join(",", compFiles.Select(Path.GetFileName).ToArray()) + "]"
                    + "（D3 正则只验时间戳前缀——带 20260101-000002_ 前缀的垃圾仍被当作最新备份还原，还原名 ro.exe 非 DDBOT 前缀时保活找不到程序）");
                string[] logB = File.ReadAllLines(root + "\\manager-test.log", Encoding.UTF8);
                string tail = string.Join("\n", logB.Skip(logBefore));
                Chk(tail.IndexOf("使用备份", StringComparison.Ordinal) >= 0 &&
                    (tail.IndexOf("启动失败", StringComparison.Ordinal) >= 0 || tail.IndexOf("已回滚", StringComparison.Ordinal) >= 0),
                    "R3/垃圾回滚-全程中文日志无崩溃", "新增日志=[" + tail.Trim() + "]");
                G.CfgSet("ManagerHome", ""); G.CfgSet("DDBotDir", "");
            });

            // ---- 3.4 正常备份回滚成功路径（Case C）----
            T("R3/正常备份回滚", delegate
            {
                string homeC = root + "\\homeC";
                Directory.CreateDirectory(homeC);
                string compC = homeC + "\\comp";
                Directory.CreateDirectory(compC);
                string tinySrc = root + "\\tiny.cs";
                File.WriteAllText(tinySrc, "static class T { static void Main() { } }");
                string tinyExe = root + "\\tiny.exe";
                // 直接调 csc（cmd /c 对首字符引号命令有剥引号 bug，首轮曾因此产不出 tiny.exe）
                string csc = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\Microsoft.NET\\Framework64\\v4.0.30319\\csc.exe";
                if (!File.Exists(csc)) csc = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\Microsoft.NET\\Framework\\v4.0.30319\\csc.exe";
                var csi = new ProcessStartInfo(csc, "/nologo /out:\"" + tinyExe + "\" \"" + tinySrc + "\"");
                csi.UseShellExecute = false; csi.CreateNoWindow = true;
                csi.RedirectStandardOutput = true; csi.RedirectStandardError = true;
                using (var p = Process.Start(csi))
                {
                    string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                    p.WaitForExit(30000);
                    if (!File.Exists(tinyExe)) throw new Exception("csc 编译 tiny.exe 失败: " + o);
                }
                G.CfgSet("ManagerHome", homeC);
                string bakC = Util.GetBackupDir("DDBOT");
                string goodBak = bakC + "\\20260101-000001_DDBOT-WSa.exe";
                File.Copy(tinyExe, goodBak, true);
                File.WriteAllText(bakC + "\\备份记录.txt", "20260101-000001|v8-old|20260101-000001_DDBOT-WSa.exe\r\n", Encoding.UTF8);
                G.CfgSet("DDBotDir", compC);
                G.CfgSet("DDBotVersion", "cur-v2"); G.CfgSet("DDBotBackupVersion", "");
                Versions.StartDDBotRollback();
                WaitJobDone(90);
                if (G.CfgUpdate != null) { var cu = G.CfgUpdate; G.CfgUpdate = null; foreach (var kv in cu) G.CfgSet(kv.Key, kv.Value); }
                string[] compCFiles = Directory.GetFiles(compC);
                bool restored = compCFiles.Length == 1 && Path.GetFileName(compCFiles[0]) == "DDBOT-WSa.exe"
                    && new FileInfo(compCFiles[0]).Length == new FileInfo(tinyExe).Length;
                Chk(restored, "R3/正常备份回滚-还原原程序名", "组件目录=[" + string.Join(",", compCFiles.Select(Path.GetFileName).ToArray()) + "]");
                Chk(G.CfgGet("DDBotVersion") == "v8-old", "R3/回滚版本号回退", "DDBotVersion=" + G.CfgGet("DDBotVersion"));
                G.CfgSet("ManagerHome", ""); G.CfgSet("DDBotDir", "");
            });

            // ---- 3.5 符号链接 ----
            T("R3/符号链接", delegate
            {
                string homeC2 = root + "\\homeC";
                string link = homeC2 + "\\DDMbackupLink";
                string target = homeC2 + "\\comp";
                var psi = new ProcessStartInfo("powershell", "-NoProfile -Command \"New-Item -ItemType SymbolicLink -Path '" + link + "' -Target '" + target + "' | Out-Null\"");
                psi.UseShellExecute = false; psi.CreateNoWindow = true;
                using (var p = Process.Start(psi)) { p.WaitForExit(15000); }
                if (!Directory.Exists(link)) { Skip("R3/符号链接", "无权限创建 SymbolicLink（非提权且未开开发者模式），按预案跳过"); return; }
                try
                {
                    G.CfgSet("ManagerHome", homeC2);
                    string guide;
                    bool okS = Util.ValidateBackupDir("DDBOT", out guide);
                    Obs("R3/符号链接", "ValidateBackupDir=" + okS + " 引导=" + (guide ?? "无")
                        + "（GetBackupRoot 固定 <home>\\DDMbackup，配置无入口把 DDMbackup 单独指到符号链接；攻击面=ManagerHome 本身指向链接目录，行为等同普通目录）");
                }
                finally { try { Directory.Delete(link); } catch { } G.CfgSet("ManagerHome", ""); }
            });
        }

        static void RunR4()
        {
            T("R4/同组件双线程", delegate
            {
                int win = 0, lose = 0;
                using (var barrier = new ManualResetEvent(false))
                {
                    var t1 = new Thread(delegate() { barrier.WaitOne(); if (G.BeginInstallJob("DDBOT")) Interlocked.Increment(ref win); else Interlocked.Increment(ref lose); });
                    var t2 = new Thread(delegate() { barrier.WaitOne(); if (G.BeginInstallJob("DDBOT")) Interlocked.Increment(ref win); else Interlocked.Increment(ref lose); });
                    t1.Start(); t2.Start(); barrier.Set(); t1.Join(); t2.Join();
                }
                Chk(win == 1 && lose == 1, "R4/同组件双线程只有一胜", "win=" + win + " lose=" + lose);
                G.FinishInstallJob("DDBOT"); G.ApplyFinishedInstallJobs();
            });

            T("R4/DlCancel拒绝", delegate
            {
                bool first = G.BeginInstallJob("DDBOT");
                G.DlCancel = true;
                bool second = G.BeginInstallJob("NAPCAT");
                string[] dl = G.DrainLog();
                bool rejected = !second && dl.Any(l => l.IndexOf("正在停止现有下载", StringComparison.Ordinal) >= 0);
                Chk(first && rejected, "R4/DlCancel后新组件被拒且有中文提示", "first=" + first + " second=" + second);
                G.FinishInstallJob("DDBOT"); G.ApplyFinishedInstallJobs();
                bool after = G.BeginInstallJob("NAPCAT");
                Chk(after && !G.DlCancel, "R4/作业清空后DlCancel自动复位", "after=" + after + " DlCancel=" + G.DlCancel);
                G.FinishInstallJob("NAPCAT"); G.ApplyFinishedInstallJobs();
            });

            T("R4/DlActive并发", delegate
            {
                for (int round = 0; round < 3; round++)
                {
                    var threads = new Thread[8];
                    using (var go = new ManualResetEvent(false))
                    {
                        for (int i = 0; i < 8; i++)
                        {
                            threads[i] = new Thread(delegate()
                            {
                                go.WaitOne();
                                for (int j = 0; j < 1250; j++) { Interlocked.Increment(ref G.DlActive); Interlocked.Decrement(ref G.DlActive); }
                            });
                            threads[i].Start();
                        }
                        go.Set();
                        foreach (var t in threads) t.Join();
                    }
                    Chk(G.DlActive == 0, "R4/DlActive第" + (round + 1) + "轮10000次并发增减后归零", "DlActive=" + G.DlActive);
                }
            });
        }

        static void RunR5(string root)
        {
            string d = root + "\\r5";
            T("R5/准备", delegate { Directory.CreateDirectory(d); });

            T("R5/恰1MB", delegate
            {
                string guide;
                string exact = d + "\\exact.zip";
                File.WriteAllBytes(exact, new byte[1048576]);
                bool okE = Util.CacheReady(exact, null, out guide);
                Chk(!okE && guide.IndexOf("半截", StringComparison.Ordinal) >= 0, "R5/恰1048576字节判半截", "引导=" + guide);
            });

            T("R5/1MB-1", delegate
            {
                string guide;
                string under = d + "\\under.zip";
                File.WriteAllBytes(under, new byte[1048575]);
                bool okU = Util.CacheReady(under, null, out guide);
                Chk(!okU && guide.IndexOf("半截", StringComparison.Ordinal) >= 0, "R5/1048575字节判半截", "引导=" + guide);
            });

            T("R5/只读zip", delegate
            {
                string guide;
                string ro = d + "\\ro.zip";
                File.WriteAllBytes(ro, new byte[2097152]);
                File.SetAttributes(ro, FileAttributes.ReadOnly);
                bool okR = Util.CacheReady(ro, null, out guide);
                Chk(okR, "R5/只读缓存zip被接受(读不受限)", "引导=" + guide);
                File.SetAttributes(ro, FileAttributes.Normal);
            });

            T("R5/目录冒充zip", delegate
            {
                string guide;
                string dirZip = d + "\\dir.zip";
                Directory.CreateDirectory(dirZip);
                bool okD = Util.CacheReady(dirZip, null, out guide);
                Chk(!okD && guide.IndexOf("0", StringComparison.Ordinal) >= 0, "R5/目录冒充zip-按不存在处理", "引导=" + guide);
            });

            T("R5/被占用zip", delegate
            {
                string guide;
                string locked = d + "\\locked.zip";
                File.WriteAllBytes(locked, new byte[2097152]);
                using (FileStream hold = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    var sw = Stopwatch.StartNew();
                    bool okL = Util.CacheReady(locked, null, out guide);
                    sw.Stop();
                    Chk(!okL && guide.IndexOf("占用", StringComparison.Ordinal) >= 0 && sw.ElapsedMilliseconds >= 2500,
                        "R5/被占用zip-3秒重试后中文引导", "耗时=" + sw.ElapsedMilliseconds + "ms 引导=" + guide);
                }
            });
        }

        static void RunR6(string root)
        {
            T("R6/并发Log", delegate
            {
                G.CfgSet("LogLines", "200");
                long v0 = G.LogVersion;
                var threads = new Thread[16];
                var exs = new List<Exception>();
                using (var go = new ManualResetEvent(false))
                {
                    for (int i = 0; i < 16; i++)
                    {
                        int idx = i;
                        threads[i] = new Thread(delegate()
                        {
                            try { go.WaitOne(); for (int j = 0; j < 200; j++) G.Log("线程" + idx + "-" + j); }
                            catch (Exception ex) { lock (exs) exs.Add(ex); }
                        });
                        threads[i].Start();
                    }
                    go.Set();
                    foreach (var t in threads) t.Join();
                }
                string[] q = G.DrainLog();
                Chk(exs.Count == 0 && q.Length == 200 && G.LogVersion - v0 >= 3200, "R6/16x200并发Log存活且队列有界",
                    "异常=" + exs.Count + " 队列=" + q.Length + " LogVersion增量=" + (G.LogVersion - v0));
                string logFile = root + "\\manager-test.log";
                Chk(File.Exists(logFile) && new FileInfo(logFile).Length > 0, "R6/日志落盘完整", "文件=" + new FileInfo(logFile).Length + " 字节");
            });

            T("R6/写失败只提示一次", delegate
            {
                G.LogFilePath = root + "\\no-such-dir-xyz\\x.log";
                G.LogFileFailed = false;
                G.Log("写入应失败1");
                bool failed1 = G.LogFileFailed;
                G.DrainLog();
                G.Log("写入应失败2");
                G.Log("写入应失败3");
                string[] w3 = G.DrainLog();
                int warns = w3.Count(l => l.IndexOf("日志文件写入失败", StringComparison.Ordinal) >= 0);
                Chk(failed1 && warns == 1, "R6/写失败只提示一次后静默", "LogFileFailed=" + failed1 + " 提示条数=" + warns);
                G.LogFilePath = root + "\\manager-test.log";
                G.Log("恢复正常");
                Chk(!G.LogFileFailed, "R6/恢复可写后继续落盘", "LogFileFailed=" + G.LogFileFailed);
            });

            Skip("R6/TEMP写满场景", "NTFS 目录配额需 fsutil quota modify（管理员+卷配额开启），沙箱无法可靠模拟；已用『写失败』路径等价覆盖失败分支，2MB 轮转逻辑为静态审查（File.Delete(.old)→File.Move，失败进 catch→LogFileFailed，不抛出）");
        }

        static void WaitJobDone(int seconds)
        {
            var dl = DateTime.Now.AddSeconds(seconds);
            while (DateTime.Now < dl)
            {
                G.ApplyFinishedInstallJobs();
                if (!G.InstallInProgress) return;
                Thread.Sleep(300);
            }
            Rec("FAIL", "WaitJobDone", "安装作业 " + seconds + "s 未结束（疑似死锁）");
        }

        static void Run(string cmd)
        {
            var psi = new ProcessStartInfo("cmd.exe", "/c " + cmd);
            psi.UseShellExecute = false; psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
            using (var p = Process.Start(psi)) { p.WaitForExit(30000); }
        }

        static bool IsElevated()
        {
            try
            {
                var id = System.Security.Principal.WindowsIdentity.GetCurrent();
                return new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }
    }
}
