using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using DDBOTManager;

namespace DDBOTManagerTests
{
    /// 安装落盘实机验证（不联网）：预置缓存 zip 后直接跑真实 DDInstallThread，
    /// 检查 ① 变体选择 ② 旧程序移入备份文件夹 ③ 组件目录只剩新程序。
    internal static class InstallLandingProbe
    {
        [STAThread]
        private static int Main(string[] args)
        {
            // 🔴 禁止真实启动：探针伪造的假 exe（随机字节）若被"回滚后启动"逻辑拉起，
            // Windows 会弹「不支持的 16 位应用程序」（2026-10-17 用户实测双弹窗）
            G.SuppressProcessLaunch = true;
            if (args.Length != 1 || Directory.Exists(args[0])) return 2;
            string root = Path.GetFullPath(args[0]);
            // 🔴 路径安全（Mimosa 扫描标记）：root 来自命令行参数——规范化后不得含 .. 段，
            // 防止调用方传穿越路径导致本探针把测试产物写到沙箱外。tests 里回归用例构造的
            // "../xxx" zip 条目名是喂给 ExtractZip 的攻击样本（验证穿越被拒），与此无关。
            if (root.Split(Path.DirectorySeparatorChar).Any(seg => seg == "..")) return 3;
            Directory.CreateDirectory(root);
            string home = Path.Combine(root, "home");
            string dd = Path.Combine(home, "DDBOT");
            string dl = Path.Combine(home, "DDMdownload");
            Directory.CreateDirectory(dd); Directory.CreateDirectory(dl);

            G.ScriptDir = root; Util.Init();
            G.CfgSet("ManagerHome", home); G.CfgSet("DDBotDir", dd);
            G.CfgSet("DDBotBackupKeep", "3"); G.CfgSet("DDBotVersion", "old-version");
            G.CfgSet("DDBotAutoPull", "0"); G.CfgSet("AutoStart", "0");

            // 预置"别的版本"程序 + 一份用户配置文件（内容标记放在文件第 2 字节起，便于按内容核对）
            byte[] oldA = new byte[5000], oldB = new byte[5000];
            new Random(1).NextBytes(oldA); new Random(2).NextBytes(oldB);
            File.WriteAllBytes(Path.Combine(dd, "DDBOT-WSa.exe"), oldA);
            File.WriteAllBytes(Path.Combine(dd, "DDBOT-WSa-cgo.exe"), oldB);
            File.WriteAllText(Path.Combine(dd, "application.yaml"), "keep-me");

            // 构造 >1MB 的安装包：CLI 不带标识且更小，CGO 带 cgo 且更大（用户实测形态）
            // 用随机数据保证 zip 压不小（重复字符会被压到 1KB 以下，无法命中 >1MB 的缓存判定）
            string src = Path.Combine(root, "src"), bin = Path.Combine(src, "bin");
            Directory.CreateDirectory(bin);
            var rnd = new Random(20261010);
            Func<int, byte[]> make = delegate(int size) {
                byte[] b = new byte[size]; rnd.NextBytes(b); b[0] = 65; return b;
            };
            File.WriteAllBytes(Path.Combine(bin, "DDBOT-WSa.exe"), make(400000));
            File.WriteAllBytes(Path.Combine(bin, "DDBOT-WSa-cgo.exe"), make(1600000));
            string zipPath = Path.Combine(root, "pkg.zip");
            ZipFile.CreateFromDirectory(src, zipPath);
            string fakeUrl = "https://download.example.invalid/package.zip";

            var results = new List<string>();
            int fail = 0;
            Action<string, bool, string> check = delegate(string name, bool ok, string detail) {
                results.Add((ok ? "PASS " : "FAIL ") + name + (ok ? "" : " -> " + detail));
                if (!ok) fail++;
            };

            // 缓存名必须与安装线程算出来的一致，命中缓存即可跳过下载
            MethodInfo cacheName = typeof(Versions).GetMethod("DDBotCacheName", BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Public);
            string cached = Path.Combine(dl, (string)cacheName.Invoke(null, new object[] { "test-tag", "cli", fakeUrl }));
            File.Copy(zipPath, cached, true);
            check("预置缓存命中（>1MB）", new FileInfo(cached).Length > 1048576, "缓存文件太小");

            // 真实入口 StartDDBotInstall 会先登记作业；探针也走这一步，
            // 否则 FinishInstallJob 不会计入完成集合（收尾/Hold 就不会被消费）
            check("安装作业可登记", G.BeginInstallJob("DDBOT"), "同一组件已有作业在跑");

            // 直接调用真实安装线程
            MethodInfo install = typeof(Versions).GetMethod("DDInstallThread", BindingFlags.NonPublic | BindingFlags.Static);
            install.Invoke(null, new object[] { "test-tag", fakeUrl, null, "cli", "", dl, dd, null, false, false });

            // 模拟主窗口 statusTimer 的消费顺序：先落配置 → 刷新路径 → 再解除安装挂起
            if (G.CfgUpdate != null)
            {
                var cu = G.CfgUpdate; G.CfgUpdate = null;
                foreach (var kv in cu) G.CfgSet(kv.Key, kv.Value);
            }
            G.RefreshPaths = false;
            Util.ResolveAllPaths();
            G.ApplyFinishedInstallJobs();

            // ① 变体：不勾选 CGO 时应装 CLI（无标识的那一个）
            string[] exes = Util.SafeFiles(dd, "DDBOT*.exe");
            check("组件目录只剩 1 个程序", exes.Length == 1, "实际 " + exes.Length + " 个: " + string.Join(",", exes.Select(Path.GetFileName).ToArray()));
            if (exes.Length == 1)
            {
                string name = Path.GetFileName(exes[0]);
                long size = new FileInfo(exes[0]).Length;
                check("装的是 CLI 版（未勾选 CGO）", name.Equals("DDBOT-WSa.exe", StringComparison.OrdinalIgnoreCase) && size < 1000000,
                    "实际装了 " + name + "（" + size + " 字节）");
                check("CLI 与 CGO 大小可区分", new FileInfo(Path.Combine(bin, "DDBOT-WSa.exe")).Length
                    < new FileInfo(Path.Combine(bin, "DDBOT-WSa-cgo.exe")).Length, "测试数据本身无法区分变体");
            }

            // ② 备份：两个旧程序都在备份文件夹里
            string bakDir = Util.GetBackupDir("DDBOT");
            string[] baks = Directory.GetFiles(bakDir).Where(f => !f.EndsWith("备份记录.txt")).ToArray();
            check("备份文件夹有 2 份旧程序", baks.Length == 2, "实际 " + baks.Length + " 份");
            check("组件目录不再有 .bak 残渣", Util.SafeFiles(dd, "*.bak").Length == 0, "仍存在 .bak");
            bool hasA = baks.Any(f => File.ReadAllBytes(f).SequenceEqual(oldA));
            bool hasB = baks.Any(f => File.ReadAllBytes(f).SequenceEqual(oldB));
            check("两份旧程序内容都在备份中", hasA && hasB, "内容缺失 A=" + hasA + " B=" + hasB);
            check("备份名可还原原程序名",
                baks.All(f => Path.GetFileName(f).Substring(Path.GetFileName(f).IndexOf('_') + 1).StartsWith("DDBOT-WSa", StringComparison.OrdinalIgnoreCase)),
                "命名: " + string.Join(" | ", baks.Select(Path.GetFileName).ToArray()));

            // ③ 用户配置未被触碰
            check("application.yaml 未被改动", File.ReadAllText(Path.Combine(dd, "application.yaml")) == "keep-me", "配置文件被改");
            check("版本与已装程序名已记录", G.CfgGet("DDBotVersion") == "test-tag" && G.CfgGet("DDBotInstalledExe") == "DDBOT-WSa.exe",
                "DDBotVersion=" + G.CfgGet("DDBotVersion") + " InstalledExe=" + G.CfgGet("DDBotInstalledExe"));
            check("更新后保持关闭（Hold 生效）", G.DDBotHold, "未进入 Hold");
            check("保活挂起已解除", !G.InstallInProgress, "InstallInProgress 仍为 true");

            // ④ 回滚：从备份文件夹还原（用户定版：备份在文件夹里，组件目录只留当前程序）
            string installedBefore = Path.GetFileName(Util.SafeFiles(dd, "DDBOT*.exe")[0]);
            byte[] installedBytes = File.ReadAllBytes(Util.SafeFiles(dd, "DDBOT*.exe")[0]);
            Versions.StartDDBotRollback();
            DateTime deadline = DateTime.Now.AddSeconds(40);
            while (G.InstallInProgress && DateTime.Now < deadline) System.Threading.Thread.Sleep(500);
            // 回滚线程内部的配置/路径刷新由主窗口消费，这里同样模拟一次
            if (G.CfgUpdate != null) { var cu2 = G.CfgUpdate; G.CfgUpdate = null; foreach (var kv in cu2) G.CfgSet(kv.Key, kv.Value); }
            Util.ResolveAllPaths();
            System.Threading.Thread.Sleep(1500);

            string[] after = Util.SafeFiles(dd, "DDBOT*.exe");
            check("回滚后组件目录仍只有 1 个程序", after.Length == 1, "实际 " + after.Length + " 个");
            if (after.Length == 1)
            {
                string rname = Path.GetFileName(after[0]);
                byte[] rbytes = File.ReadAllBytes(after[0]);
                bool restored = rbytes.SequenceEqual(oldA) || rbytes.SequenceEqual(oldB);
                check("回滚还原了备份的旧程序", restored && !rbytes.SequenceEqual(installedBytes),
                    "还原内容不匹配（" + rname + "，与安装前相同=" + rbytes.SequenceEqual(installedBytes) + "）");
                check("还原后程序名仍是 DDBOT 开头（保活能找到）",
                    rname.StartsWith("DDBOT", StringComparison.OrdinalIgnoreCase), "程序名：" + rname);
                check("已装程序名记录已同步", G.CfgGet("DDBotInstalledExe") == rname,
                    "记录=" + G.CfgGet("DDBotInstalledExe") + " 实际=" + rname);
            }
            check("回滚后不再有其它版本程序残留在组件目录", after.Length == 1, "残留 " + after.Length + " 个");
            GC.KeepAlive(installedBefore);

            string outFile = Path.Combine(root, "probe-result.txt");
            File.WriteAllLines(outFile, results.ToArray(), new UTF8Encoding(false));
            foreach (string r in results) Console.WriteLine(r);
            Console.WriteLine("FAIL=" + fail);
            return fail == 0 ? 0 : 1;
        }
    }
}