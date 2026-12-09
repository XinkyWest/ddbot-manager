using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using DDBOTManager;

namespace DDBOTManagerTests
{
    internal static partial class RegressionTests
    {
        private static string root;
        private static readonly List<Dictionary<string, object>> results = new List<Dictionary<string, object>>();

        [STAThread]
        private static int Main(string[] args)
        {
            // 🔴 探针模式：跳过 PE 自检与真实启动（测试假包/假 exe 本非有效 PE——2026-10-17）
            G.SuppressProcessLaunch = true;
            // R9S-010 窗口夹具子进程模式：本 exe 自我重开为 WinForms 计数窗（FormClosing 计数
            // 并取消，收到 exit.flag 才真退）——父用例借此断言 StopProcessGraceful 在身份
            // 缺失/不一致时 0 次 WM_CLOSE（无窗口假进程证明不了 CloseMainWindow 路径）
            if (args.Length == 2 && args[0] == "--window-guard-child")
            {
                return WindowGuardChild(args[1]);
            }
            // R11-010 微博看图窗屏蔽 RED/GREEN 夹具：标题从 <flagDir>\title.txt 读，
            // FormClosing 写 closed 旗标（被安全规则关窗时可观测），exit.flag 才自退
            if (args.Length == 2 && args[0] == "--titled-child")
            {
                return TitledChildWindow(args[1]);
            }
            if (args.Length != 2 && args.Length != 3) { Console.Error.WriteLine("Usage: RegressionTests.exe <new-sandbox-directory> <results.json> [case-id-filter]"); return 2; }
            root = Path.GetFullPath(args[0]);
            if (Directory.Exists(root) || File.Exists(root)) { Console.Error.WriteLine("Sandbox must not already exist."); return 2; }
            Directory.CreateDirectory(root);
            string oldTemp = Environment.GetEnvironmentVariable("TEMP");
            string oldTmp = Environment.GetEnvironmentVariable("TMP");
            try
            {
                string temp = Path.Combine(root, "temp");
                Directory.CreateDirectory(temp);
                Environment.SetEnvironmentVariable("TEMP", temp);
                Environment.SetEnvironmentVariable("TMP", temp);
                if (args.Length > 2 && !string.IsNullOrEmpty(args[2])) Only = args[2];
                Run("AUTO-LOG-001", "首次写入保留已有日志", ExistingLog);
                Run("AUTO-LOG-002", "并发日志不丢行且不产生伪写入失败", ConcurrentLog);
                Run("AUTO-LOG-003", "超过阈值的历史日志轮转而非清空", RotateLog);
                Run("AUTO-LOG-004", "主目录不可写时先退程序目录", FallbackLog);
                Run("AUTO-LOG-005", "所有目录不可写只提示一次且队列有界", UnwritableLog);
                Run("AUTO-LOG-006", "日志快照与内容版本原子一致", SnapshotLog);
                Run("AUTO-ZIP-001", "正常嵌套文件可解压", NormalZip);
                Run("AUTO-ZIP-002", "父级路径不得写出安装目录", TraversalZip);
                Run("AUTO-ZIP-003", "绝对路径不得覆盖目录外文件", RootedZip);
                Run("AUTO-ZIP-004", "非法后续条目在任何写入前拒绝", PreflightZip);
                Run("AUTO-ZIP-005", "保留目录按Windows大小写语义匹配", ConfigCaseZip);
                Run("AUTO-ZIP-006", "反斜线目录同样保留配置", ConfigBackslashZip);
                Run("AUTO-ZIP-007", "拒绝备用数据流路径", AlternateStreamZip);
                Run("AUTO-ZIP-008", "允许正常点前缀并保留配置", DotPrefixZip);
                Run("AUTO-CFG-001", "ini中文与等号值往返", IniRoundTrip);
                Run("AUTO-CFG-002", "notify.conf位于根目录且非法冷却回落", NotifyConf);
                Run("AUTO-CFG-003", "空配置的自动行为默认值", DefaultsCheck);
                Run("AUTO-CFG-004", "配置与通知同步相同内容不改写且不同内容原子覆盖", SyncWriteIdempotent);
                Run("AUTO-NET-001", "对象根与数组根的嵌套JSON数组兼容", JsonArrays);
                Run("AUTO-TPL-001", "内嵌模板无凭据并保留冷却守卫", TemplatesCheck);
                Run("AUTO-IO-001", "缓存独占打开检测", FileUsable);
                Run("AUTO-IO-002", "邮件Base64每行不超过76字符", Base64Lines);
                Run("AUTO-START-001", "StartViaCmd 链路无双 /c 且退出码可达", ViaCmdChain);
                RunExtended();
                RunUiPolish();
                RunLoginControls();
                RunQrBugfixRegression();
                RunOnboardingQr();
                RunYamlPreflight();
                RunNapCatSession();
                RunAutoPull();
                RunWindowTiming();
                RunHttpInteraction();
                RunResumeAndNav();
                RunOnlineLoop();
                RunOwnership();
                RunR31();
                RunR32();
                RunR35();
                RunR35Onboarding();
                RunR35Matrix();
                RunR9StopEntry();
                RunStopOwnership();
                RunAvatarTests();
                RunTaskbarTests();
                RunCtrl();
                RunDdbotAdmin();
            }
            finally
            {
                Environment.SetEnvironmentVariable("TEMP", oldTemp);
                Environment.SetEnvironmentVariable("TMP", oldTmp);
            }
            int failed = results.Count(r => (string)r["status"] == "FAIL");
            var document = new Dictionary<string, object> {
                {"startedAgainst", Path.GetFileName(typeof(G).Assembly.Location)},
                {"finishedUtc", DateTime.UtcNow.ToString("o")},
                {"runtime", Environment.Version.ToString()},
                {"total", results.Count}, {"passed", results.Count - failed}, {"failed", failed},
                {"scope", "isolated file and in-process tests; no production components or external services"},
                {"cases", results}
            };
            string output = Path.GetFullPath(args[1]);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            File.WriteAllText(output, new JavaScriptSerializer().Serialize(document), new UTF8Encoding(false));
            Console.WriteLine("TOTAL=" + results.Count + " PASS=" + (results.Count - failed) + " FAIL=" + failed);
            return failed == 0 ? 0 : 1;
        }

        /// 可选过滤：第三个参数为用例 id 前缀/子串，只跑匹配项（定位卡死用）
        static string Only = null;

        private static void Run(string id, string name, Action test)
        {
            if (Only != null && id.IndexOf(Only, StringComparison.OrdinalIgnoreCase) < 0) return;
            // 先落一行 START：整轮被模态挂死时，最后一条 START 就是卡住的那一例
            Console.WriteLine("START " + id + " " + name);
            Console.Out.Flush();
            DateTime start = DateTime.UtcNow;
            string status = "PASS", detail = "全部断言满足";
            try { test(); }
            catch (Exception ex)
            {
                status = "FAIL";
                while (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException;
                detail = (ex.GetType().Name + ": " + ex.Message).Replace(root, "<sandbox>");
            }
            // R42：用例内 ShowLoginQrPopup / TickQrPopupCore 可能留下未被用例自管的扫码窗，
            // 每例结束统一收尾，避免污染后续用例的全局断言（如 AUTO-R11-002 的“不得残留可见 TopMost 窗”）。
            try
            {
                foreach (Form lf in Application.OpenForms.Cast<Form>().ToArray())
                {
                    if (lf == null || lf.IsDisposed) continue;
                    string lt = "";
                    try { lt = lf.Text ?? ""; } catch { }
                    if (lt.IndexOf("扫码", StringComparison.Ordinal) < 0) continue;
                    try { lf.Hide(); lf.Close(); lf.Dispose(); } catch { }
                }
            }
            catch { }
            results.Add(new Dictionary<string, object> {
                {"id", id}, {"name", name}, {"status", status}, {"detail", detail},
                {"durationMs", (long)(DateTime.UtcNow - start).TotalMilliseconds}
            });
            Console.WriteLine(id + " " + status + " " + detail);
        }

        private static void Assert(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException(reason);
        }

        private static string Fixture(string name)
        {
            string path = Path.Combine(root, name);
            Directory.CreateDirectory(path);
            return path;
        }

        private static void Reset(string path)
        {
            G.Cfg.Clear(); G.ScriptDir = path; Util.Init();
            G.CfgSet("ManagerHome", path);
            G.LogFilePath = null; G.LogFileFailed = false;
            typeof(G).GetField("LogQ", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null)
                .GetType().GetMethod("Clear").Invoke(typeof(G).GetField("LogQ", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null), null);
            G.LogVersion = 0;
            ResetStatics();
        }

        /// 静态状态归零：测试注入点、教程状态、暂停/静默时间点。
        /// 每例开始都清——前一例残留是 AUTO-LOGIN-006 间歇失败的排查重点
        /// （旧实现只清配置字典，注入点与教程状态会跨例泄漏）。
        private static void ResetStatics()
        {
            NapCatApi.OnlineOverride = null;
            NapCatApi.QqNumberOverride = null;
            NapCatApi.ScannedOverride = null;
            G.NapCatMuteUntil = null;
            G.LastQrMtime = null;
            G.MigrationInProgress = false;
            Onboarding.DetectCompletionForTest = false;   // R10 原生验收：检测完成隔离路径默认关闭（用例显式启用）
            G.UiForm = null;   // 🔴 用例间泄漏的 G.UiForm 会让 ApplyStep 在已销毁窗体上导航（实测 016 TIMEOUT 根因之一）
            Util.StopObserveHook = null;      // R9：可计数停止适配器，每例清零
            Util.StopActHook = null;
            Util.NapAliveProbe = null;   // DDM-P01：存活判定注入点必须逐例归零，否则真实进程判定被桩挡住
            Onboarding.SuppressDialogs = true;
            Onboarding.NapIdentityPersisted = false;   // R32：会话级身份标记必须逐例归零   // 回归进程无消息循环，任何模态框都会挂死整轮
            G.SuppressProcessLaunch = true;      // 绝不启动/杀真实组件（RestartNapCatSafe 会按名杀进程）
            try { Onboarding.ExitTutorial(); } catch { }
        }

        private static void ExistingLog()
        {
            string p = Fixture("log-existing"); Reset(p);
            File.WriteAllText(Path.Combine(p, "manager.log"), "previous-session-sentinel\r\n");
            G.Log("new-session-sentinel");
            string text = File.ReadAllText(Path.Combine(p, "manager.log"));
            Assert(text.Contains("previous-session-sentinel"), "重启首次写入清除了旧日志");
            Assert(text.Contains("new-session-sentinel"), "新日志未写入");
        }

        private static void ConcurrentLog()
        {
            string p = Fixture("log-concurrent"); Reset(p);
            G.LogFilePath = Path.Combine(p, "manager.log");
            using (var gate = new ManualResetEventSlim(false))
            {
                Task[] tasks = Enumerable.Range(0, 8).Select(worker => Task.Run(delegate {
                    gate.Wait();
                    for (int i = 0; i < 80; i++) G.Log("record-" + worker + "-" + i);
                })).ToArray();
                gate.Set();
                Assert(Task.WaitAll(tasks, 30000), "并发日志未在30秒内结束");
            }
            string[] lines = File.ReadAllLines(G.LogFilePath);
            Assert(lines.Length == 640, "期望640行，实际" + lines.Length + "行");
            Assert(lines.Select(l => l.Substring(l.IndexOf("record-", StringComparison.Ordinal))).Distinct().Count() == 640, "并发日志出现重复或截断");
            Assert(!G.LogFileFailed && !G.DrainLog().Any(l => l.Contains("日志文件写入失败")), "正常并发写入不应被当作文件失败");
        }

        private static void RotateLog()
        {
            string p = Fixture("log-rotation"); Reset(p);
            string log = Path.Combine(p, "manager.log");
            File.WriteAllText(log, "rotation-sentinel\r\n" + new string('A', 2 * 1024 * 1024 + 1));
            G.Log("after-rotation");
            Assert(File.Exists(log + ".old"), "达到阈值未生成历史日志");
            Assert(File.ReadAllText(log + ".old").StartsWith("rotation-sentinel"), "轮转未保留历史内容");
            Assert(File.ReadAllText(log).Contains("after-rotation"), "轮转后的当前日志未写入");
        }

        private static void FallbackLog()
        {
            string p = Fixture("log-fallback"); Reset(p);
            string home = Path.Combine(p, "home"); Directory.CreateDirectory(Path.Combine(home, "manager.log"));
            G.CfgSet("ManagerHome", home);
            G.Log("fallback-record");
            Assert(string.Equals(G.LogFilePath, Path.Combine(p, "manager.log"), StringComparison.OrdinalIgnoreCase), "主目录失败后没有先尝试程序目录");
            Assert(File.ReadAllText(G.LogFilePath).Contains("fallback-record"), "回退目录未写入日志");
        }

        private static void UnwritableLog()
        {
            string p = Fixture("log-unwritable"); Reset(p);
            Directory.CreateDirectory(Path.Combine(p, "manager.log"));
            string temp = Path.Combine(p, "temp"); Directory.CreateDirectory(temp);
            // Beta 日志候选含 exe 目录优先 + TEMP 的 Beta 专名兜底——全部占用才是"所有目录不可写"
            Directory.CreateDirectory(Path.Combine(temp, "DDBOTManager-manager.log"));
            Directory.CreateDirectory(Path.Combine(temp, "DDBOTManagerBeta-manager.log"));
            string old = Environment.GetEnvironmentVariable("TEMP"), oldTmp = Environment.GetEnvironmentVariable("TMP");
            Environment.SetEnvironmentVariable("TEMP", temp); Environment.SetEnvironmentVariable("TMP", temp);
            try
            {
                G.CfgSet("LogLines", "3"); G.Log("first"); G.Log("second");
                string[] lines = G.DrainLog();
                Assert(G.LogFileFailed, "全部目录不可写时失败状态仍为false");
                Assert(lines.Count(l => l.Contains("日志文件写入失败")) == 1, "文件写入失败未恰好提示一次");
                Assert(lines.Length <= 3, "错误提示突破日志队列上限");
            }
            finally { Environment.SetEnvironmentVariable("TEMP", old); Environment.SetEnvironmentVariable("TMP", oldTmp); }
        }

        private static void SnapshotLog()
        {
            string p = Fixture("log-snapshot"); Reset(p); G.CfgSet("LogLines", "80");
            MethodInfo snapshot = typeof(G).GetMethod("DrainLog", new Type[] { typeof(long).MakeByRefType() });
            Assert(snapshot != null, "缺少同锁读取日志内容及版本的接口");
            Task writer = Task.Run(delegate { for (int i = 1; i <= 200; i++) G.Log("<entry:" + i + ">"); });
            int samples = 0;
            do
            {
                object[] a = { 0L }; string[] lines = (string[])snapshot.Invoke(null, a);
                long version = (long)a[0];
                if (lines.Length > 0)
                {
                    Match m = Regex.Match(lines[lines.Length - 1], @"<entry:(\d+)>");
                    Assert(m.Success && long.Parse(m.Groups[1].Value) == version, "日志快照与版本来自不同次更新");
                }
                else Assert(version == 0, "空快照却对应非空版本");
                samples++;
            } while (!writer.IsCompleted || samples < 400);
            writer.GetAwaiter().GetResult();
        }

        private static string Zip(string dir, params string[] entries)
        {
            string file = Path.Combine(dir, "input.zip");
            using (ZipArchive archive = ZipFile.Open(file, ZipArchiveMode.Create))
            {
                for (int i = 0; i < entries.Length; i += 2)
                {
                    ZipArchiveEntry e = archive.CreateEntry(entries[i]);
                    using (var w = new StreamWriter(e.Open(), new UTF8Encoding(false))) w.Write(entries[i + 1]);
                }
            }
            return file;
        }

        private static void RejectZip(string zip, string dest)
        {
            Exception caught = null;
            try { Util.ExtractZip(zip, dest, null); }
            catch (Exception ex) { caught = ex; }
            Assert(caught != null, "不安全的压缩条目未被拒绝");
            Assert(Regex.IsMatch(caught.Message, @"[\u4e00-\u9fff]"), "拒绝原因没有中文说明");
        }

        private static void NormalZip()
        {
            string p = Fixture("zip-normal"), dest = Path.Combine(p, "dest");
            Util.ExtractZip(Zip(p, "nested/data.txt", "payload", "root.txt", "root-payload"), dest, null);
            Assert(File.ReadAllText(Path.Combine(dest, "nested/data.txt")) == "payload", "嵌套文件内容不一致");
            Assert(File.ReadAllText(Path.Combine(dest, "root.txt")) == "root-payload", "根文件内容不一致");
        }

        private static void TraversalZip()
        {
            string p = Fixture("zip-traversal"), dest = Path.Combine(p, "dest"); Directory.CreateDirectory(dest);
            string outside = Path.Combine(p, "outside.txt"); File.WriteAllText(outside, "keep");
            string zip = Zip(p, "../outside.txt", "replacement");
            Exception ex = null; try { Util.ExtractZip(zip, dest, null); } catch (Exception e) { ex = e; }
            Assert(File.ReadAllText(outside) == "keep", "目录外文件被压缩包覆盖");
            Assert(ex != null, "父级路径未拒绝");
        }

        private static void RootedZip()
        {
            string p = Fixture("zip-rooted"), dest = Path.Combine(p, "dest");
            string outside = Path.Combine(p, "absolute.txt"); File.WriteAllText(outside, "keep");
            Exception ex = null; try { Util.ExtractZip(Zip(p, outside.Replace('\\', '/'), "replace"), dest, null); } catch (Exception e) { ex = e; }
            Assert(File.ReadAllText(outside) == "keep", "绝对路径覆盖了目录外文件"); Assert(ex != null, "绝对路径未拒绝");
        }

        private static void PreflightZip()
        {
            string p = Fixture("zip-preflight"), dest = Path.Combine(p, "dest"); Directory.CreateDirectory(dest);
            string existing = Path.Combine(dest, "existing.txt"); File.WriteAllText(existing, "original");
            Exception ex = null;
            try { Util.ExtractZip(Zip(p, "existing.txt", "changed", "../outside.txt", "unsafe"), dest, null); } catch (Exception e) { ex = e; }
            Assert(File.ReadAllText(existing) == "original", "发现后续非法条目前已覆盖合法条目");
            Assert(ex != null, "预检未拒绝非法条目");
        }

        private static void ConfigCaseZip()
        {
            string p = Fixture("zip-config-case"), dest = Path.Combine(p, "dest"); Directory.CreateDirectory(Path.Combine(dest, "config"));
            string config = Path.Combine(dest, "config/settings.json"); File.WriteAllText(config, "user-setting");
            Util.ExtractZip(Zip(p, "CONFIG/settings.json", "default", "program.txt", "program"), dest, "config");
            Assert(File.ReadAllText(config) == "user-setting", "大小写差异导致个人配置被覆盖");
            Assert(File.Exists(Path.Combine(dest, "program.txt")), "正常程序文件应照常安装");
        }

        private static void ConfigBackslashZip()
        {
            string p = Fixture("zip-config-backslash"), dest = Path.Combine(p, "dest"); Directory.CreateDirectory(Path.Combine(dest, "config"));
            string config = Path.Combine(dest, "config/settings.json"); File.WriteAllText(config, "user-setting");
            Util.ExtractZip(Zip(p, "config\\settings.json", "default"), dest, "config");
            Assert(File.ReadAllText(config) == "user-setting", "反斜线条目绕过配置目录保留");
        }

        private static void AlternateStreamZip()
        {
            string p = Fixture("zip-stream"); RejectZip(Zip(p, "file.txt:extra", "data"), Path.Combine(p, "dest"));
        }

        private static void DotPrefixZip()
        {
            string p = Fixture("zip-dot"), dest = Path.Combine(p, "dest"); Directory.CreateDirectory(Path.Combine(dest, "config"));
            string config = Path.Combine(dest, "config/settings.json"); File.WriteAllText(config, "user-setting");
            Util.ExtractZip(Zip(p, "./config/settings.json", "default", "./normal.txt", "ok"), dest, "config");
            Assert(File.ReadAllText(config) == "user-setting", "点前缀条目绕过配置保留");
            Assert(File.ReadAllText(Path.Combine(dest, "normal.txt")) == "ok", "正常点前缀文件不应被拒绝");
        }

        private static void IniRoundTrip()
        {
            string p = Fixture("config-roundtrip"); Reset(p);
            G.CfgSet("ExampleKey", "中文 value=a=b"); Assert(Util.SaveCfg(), "配置保存失败");
            G.CfgSet("ExampleKey", "changed"); Assert(Util.ReadIni(), "配置读取失败");
            Assert(G.CfgGet("ExampleKey") == "中文 value=a=b", "配置值未无损往返");
        }

        private static void NotifyConf()
        {
            string p = Fixture("notify-conf"); Reset(p); G.CfgSet("DDBotDir", p); G.CfgSet("OfflineCoolMin", "invalid");
            Assert(Util.WriteNotifyConf(), "notify.conf生成失败");
            Assert(File.ReadAllText(Path.Combine(p, "notify.conf")).Contains("cd_offline=15m"), "非法冷却未回落");
            Assert(!File.Exists(Path.Combine(p, "template/notify.conf")), "notify.conf误放模板目录");
            G.CfgSet("OfflineCoolMin", "1h30m"); Assert(Util.WriteNotifyConf(), "组合冷却写入失败");
            Assert(File.ReadAllText(Path.Combine(p, "notify.conf")).Contains("cd_offline=1h30m"), "合法组合冷却未保留");
        }

        private static void SyncWriteIdempotent()
        {
            string p = Fixture("config-sync-idempotent"); Reset(p);
            G.CfgSet("DDBotDir", p); G.CfgSet("ExampleKey", "same"); G.CfgSet("OfflineCoolMin", "15m");
            Assert(Util.SaveCfg(), "前置：ini 首次保存失败");
            Assert(Util.WriteNotifyConf(), "前置：notify.conf 首次同步失败");
            string ini = G.IniPath, conf = Path.Combine(p, "notify.conf");
            DateTime stamp = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(ini, stamp); File.SetLastWriteTimeUtc(conf, stamp);
            Assert(Util.SaveCfg(), "相同内容再次保存失败");
            Assert(Util.WriteNotifyConf(), "相同内容再次同步失败");
            Assert(File.GetLastWriteTimeUtc(ini) == stamp, "ini 内容相同仍被改写（时间戳已变化）");
            Assert(File.GetLastWriteTimeUtc(conf) == stamp, "notify.conf 内容相同仍被改写（时间戳已变化）");

            G.CfgSet("ExampleKey", "different"); G.CfgSet("OfflineCoolMin", "1h30m");
            Assert(Util.SaveCfg(), "不同内容覆盖 ini 失败");
            Assert(Util.WriteNotifyConf(), "不同内容覆盖 notify.conf 失败");
            Assert(File.ReadAllText(ini).Contains("ExampleKey=different"), "ini 不同内容未覆盖");
            Assert(File.ReadAllText(conf).Contains("cd_offline=1h30m"), "notify.conf 不同内容未覆盖");
            Assert(File.GetLastWriteTimeUtc(ini) > stamp && File.GetLastWriteTimeUtc(conf) > stamp, "不同内容覆盖后时间戳未更新");
            Assert(!Directory.GetFiles(p, "*.tmp").Any(), "原子覆盖后遗留临时文件");
        }

        private static void DefaultsCheck()
        {
            Reset(Fixture("defaults"));
            // R12（2026-10-21）改版：新装默认两个自动拉起均为关，由用户在最终指令窗显式开启。
            // 用例保留，只更新期望值——原期望"默认开启"与新需求冲突。
            Assert(G.CfgGet("DDBotAutoPull") == "0", "DDBOT默认自动拉起应为关闭（R12）");
            Assert(G.CfgGet("DDScrAutoPull") == "0" && G.CfgGet("NapCatAutoRestart") == "0", "其他组件默认自动拉起应关闭");
            Assert(G.CfgGet("DDBotVariant") == "cgo", "默认安装变体应为cgo");
            foreach (string k in new[] { "GithubToken", "GithubClientId", "MailFrom", "SmtpUser", "SmtpPass", "NotifyTo", "ColaUid", "ColaAppKey" })
                Assert(G.CfgGet(k) == "", "新配置不应带有用户凭据: " + k);
        }

        private static void JsonArrays()
        {
            var ser = new JavaScriptSerializer();
            var dict = ser.Deserialize<Dictionary<string, object>>("{\"items\":[1,2]}");
            Assert(Net.JsonArr(dict["items"]).Length == 2, "对象根的ArrayList嵌套数组丢失");
            object[] arr = ser.Deserialize<object[]>("[{\"items\":[1,2]}]");
            Assert(Net.JsonArr(((Dictionary<string, object>)arr[0])["items"]).Length == 2, "数组根的嵌套数组丢失");
            Assert(Net.JsonArr("not-an-array").Length == 0, "字符串不应拆成数组");
        }

        private static void TemplatesCheck()
        {
            Assert(Embedded.OfflineTmpl.Contains("notify.conf") && Embedded.OfflineTmpl.Contains("test_mode"), "内嵌掉线模板缺配置或测试模式");
            Assert(Embedded.OfflineTmpl.Contains("bot_offline_notify"), "掉线模板缺共享冷却键");
            Assert(Embedded.OnlineTmpl.Contains("setCooldown") && Embedded.OnlineTmpl.Contains("bot_offline_notify"), "上线模板缺共享冷却解锁");
            Assert(!Regex.IsMatch(Embedded.OfflineTmpl, @"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}"), "模板不应内嵌邮箱");
        }

        private static void FileUsable()
        {
            string p = Path.Combine(Fixture("file-usable"), "cache.zip"); File.WriteAllText(p, "fixture");
            Assert(Util.TestFileUsable(p), "可读文件被判不可用");
            using (FileStream locked = File.Open(p, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert(!Util.TestFileUsable(p), "独占文件没有被判占用");
            Assert(!Util.TestFileUsable(p + ".missing"), "不存在的文件被判可用");
        }

        private static void Base64Lines()
        {
            string original = new string('中', 500);
            string[] lines = Util.FoldBase64(original).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            Assert(lines.All(l => l.Length <= 76), "邮件Base64行超76字符");
            Assert(Encoding.UTF8.GetString(Convert.FromBase64String(string.Join("", lines))) == original, "折行破坏正文内容");
        }

        // bug104 守卫：StartViaCmd 内部拼 "cmd /c"，调用点再传 "/c ..." 会成 "cmd /c /c exit"
        // → cmd 报「'/c' 不是命令」退出码非 7（当时 DDBOT/NapCat 启动全静默失效的根因）。
        private static void ViaCmdChain()
        {
            int code = Util.StartViaCmdReturn("exit /b 7", null, null);
            Assert(code == 7, "cmd /c 链路断了：exit /b 7 返回 " + code + "（预期 7；若非 7 说明 StartViaCmd 拼出了双 /c）");
        }
    }
}
