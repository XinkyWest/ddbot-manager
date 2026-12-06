using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using DDBOTManager;

namespace DDBOTManagerTests
{
    /// R9 发布阻断的行为级证据（修复前必失败）：
    /// 教程「重新检测路径」/「重启 DDBOT」等可达停组件入口曾全局按进程名终止，
    /// 两套安装并存时另一套实例会被误杀。本组用**自有两套假组件**（真实进程、已知 PID）
    /// 驱动实际生产入口，断言只有配置安装目录内的实例被停止、另一套零停止。
    /// 假组件全部由本测试自行启动/自行清理，绝不触碰用户真实 QQ/NapCat/DDBOT。
    internal static partial class RegressionTests
    {
        private static void RunR9StopEntry()
        {
            Run("AUTO-R9E-001", "R9 教程重新检测：只停配置目录实例，另一套安装零停止", EntryNotifyDetectTwoInstalls);
            Run("AUTO-R9E-002", "R9 重启DDBOT入口：只停配置目录实例（禁止全局按名）", EntryRestartDDBotTwoInstalls);
            Run("AUTO-R9E-003", "R9 隔离模式：重启NapCat入口零真实停启", EntryIsolationNoTouch);
            Run("AUTO-R9E-004", "R9 取消/拒绝决策：零停止零启动（R7继承）", EntryCancelZeroStopStart);
            Run("AUTO-R9E-005", "R9 非归属候选零停止：echo/type/参数/相对形态不触碰（R10 审查）", EntryNonOwnedZeroStop);
        }

        /// R9E-004 根因修复配套：AUTO-R9E-002 的 RestartDDBotSafe 会留下后台任务
        /// （Sleep(2000)+StartDDBot 内 Sleep(3000)）持续持有 DDBotRestartBusy ≈5 秒。
        /// 紧随其后的用例若立刻走 RestartDDBotForLogin 的 CAS 分支，会命中
        /// 「DDBOT 正在重启」MessageBox——回归宿主无消息泵消费它 = 整轮挂死
        /// （green-2 实测 AUTO-R9E-004 处 120s TIMEOUT）。用例间先排空重启任务。
        private static void DrainRestartBusy()
        {
            var f = typeof(MainForm).GetField("DDBotRestartBusy", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(f != null, "缺少 DDBotRestartBusy 字段（排空检查不可用）");
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 20000)
            {
                if ((int)f.GetValue(null) == 0) return;
                Thread.Sleep(200);
            }
            Assert(false, "20 秒内 DDBOT 重启任务未排空（DDBotRestartBusy 仍为 1）");
        }

        /// 测试宿主上的 timeout.exe（仅作"能长期存活、可被安全终止"的占位程序）
        private static string TimeoutExe()
        {
            string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "timeout.exe");
            if (!File.Exists(p)) p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "timeout.exe");
            return p;
        }

        /// 自启动的假组件进程：已知 PID、可查询存活、退出时整树清理（taskkill /T）
        private sealed class FakeProc : IDisposable
        {
            public readonly int Pid;
            private FakeProc(int pid) { Pid = pid; }
            public static FakeProc Start(string exePath, string args)
            {
                var psi = new ProcessStartInfo(exePath, args) { UseShellExecute = false, CreateNoWindow = true };
                Process p = Process.Start(psi);
                Thread.Sleep(150);   // 等镜像就绪，后续 MainModule/StartTime 读取才稳
                return new FakeProc(p.Id);
            }
            public bool Alive { get { try { return !Process.GetProcessById(Pid).HasExited; } catch { return false; } } }

            /// 断言进程存活（带信息），供零触碰类用例复用
            public void AliveAssert(string reason) { Assert(Alive, reason + "（PID " + Pid + "）"); }
            public bool WaitGone(int ms)
            {
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < ms) { if (!Alive) return true; Thread.Sleep(100); }
                return !Alive;
            }
            public void Dispose()
            {
                try { Process.Start(new ProcessStartInfo("taskkill", "/F /T /PID " + Pid) { UseShellExecute = false, CreateNoWindow = true }); }
                catch { }
            }
        }

        private static void SetStep(Onboarding.Step s)
        {
            typeof(Onboarding).GetField("step", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, s);
        }

        /// R9E-001：教程「重新检测路径」成功路径。配置目录 A 的 DDBOT/NapCat/启动窗应停；
        /// 另一套安装 B 的同名实例一个都不能少（旧实现全局按名杀，B 必死=RED）。
        private static void EntryNotifyDetectTwoInstalls()
        {
            string baseDir = Fixture("r9-entry-detect");
            string ddA = Path.Combine(baseDir, "dd-a"), ddB = Path.Combine(baseDir, "dd-b");
            string napA = Path.Combine(baseDir, "nap-a"), napB = Path.Combine(baseDir, "nap-b");
            foreach (string d in new[] { ddA, ddB, napA, napB }) Directory.CreateDirectory(d);
            string timeout = TimeoutExe();
            Assert(File.Exists(timeout), "测试宿主缺少 timeout.exe，无法构造假组件");
            File.Copy(timeout, Path.Combine(ddA, "DDBOT-WSa.exe"), true);
            File.Copy(timeout, Path.Combine(ddB, "DDBOT-WSa.exe"), true);
            File.WriteAllText(Path.Combine(ddA, "application.yaml"), "bot:\r\n  account: 123\r\n");
            File.Copy(timeout, Path.Combine(napA, "NapCatWinBootMain.exe"), true);
            File.Copy(timeout, Path.Combine(napB, "NapCatWinBootMain.exe"), true);
            File.WriteAllText(Path.Combine(napA, "launcher.bat"), "@echo off\r\npause >nul\r\n");
            File.WriteAllText(Path.Combine(napB, "launcher.bat"), "@echo off\r\npause >nul\r\n");
            Reset(baseDir);
            G.CfgSet("DDBotDir", ddA);
            G.CfgSet("NapCatDir", napA);
            Onboarding.DetectCompletionForTest = true;   // 无窗回归的显式隔离路径（生产恒 false）

            var fakes = new List<FakeProc>();
            try
            {
                fakes.Add(FakeProc.Start(Path.Combine(ddA, "DDBOT-WSa.exe"), "/t 120"));            // 0 A DDBOT
                fakes.Add(FakeProc.Start(Path.Combine(ddB, "DDBOT-WSa.exe"), "/t 120"));            // 1 B DDBOT（绝不能停）
                fakes.Add(FakeProc.Start(Path.Combine(napA, "NapCatWinBootMain.exe"), "/t 120"));   // 2 A NapCat
                fakes.Add(FakeProc.Start(Path.Combine(napB, "NapCatWinBootMain.exe"), "/t 120"));   // 3 B NapCat（绝不能停）
                fakes.Add(FakeProc.Start("cmd.exe", "/c \"" + Path.Combine(napA, "launcher.bat") + "\"")); // 4 A 启动窗
                fakes.Add(FakeProc.Start("cmd.exe", "/c \"" + Path.Combine(napB, "launcher.bat") + "\"")); // 5 B 启动窗（绝不能停）

                SetStep(Onboarding.Step.V_Detect);
                Onboarding.NotifyDetect();   // 教程「重新检测路径」实际生产入口（停止已后台化，R10 原生验收）

                Assert(fakes[0].WaitGone(5000), "配置目录内的 DDBOT 实例应被停止（教程接管）");
                Assert(fakes[2].WaitGone(5000), "配置目录内的 NapCat 实例应被停止");
                Assert(fakes[4].WaitGone(5000), "配置目录内的 NapCat 启动窗应被停止");
                Assert(fakes[1].Alive, "另一套安装的 DDBOT 绝不能被停止（R9 发布阻断）");
                Assert(fakes[3].Alive, "另一套安装的 NapCat 绝不能被停止（R9 发布阻断）");
                Assert(fakes[5].Alive, "另一套安装的 NapCat 启动窗绝不能被停止");
                // 停止后台化后 Connect 在停止完成时推进——轮询至多 8 秒（断言语义不变）
                DateTime until = DateTime.UtcNow.AddSeconds(8);
                while (Onboarding.CurrentStep != Onboarding.Step.Connect && DateTime.UtcNow < until) Thread.Sleep(50);
                Assert(Onboarding.CurrentStep == Onboarding.Step.Connect,
                    "检测成功后应进入 Connect，实际 " + Onboarding.CurrentStep);
            }
            finally
            {
                foreach (FakeProc f in fakes) f.Dispose();
                Onboarding.ExitTutorial();   // 🔴 停教程轮询 Timer（后台 EnterStep(Connect) 会武装它）
                SetStep(Onboarding.Step.Idle);
            }
        }

        /// R9E-002：托盘/主页「重启 DDBOT」入口。旧实现 KillProcessesByName+KillDDBotNames
        /// 全局按名杀，B 的同名实例必死=RED；修复后只停配置目录内确知归属的实例。
        private static void EntryRestartDDBotTwoInstalls()
        {
            string baseDir = Fixture("r9-entry-restartdd");
            string ddA = Path.Combine(baseDir, "dd-a"), ddB = Path.Combine(baseDir, "dd-b");
            Directory.CreateDirectory(ddA); Directory.CreateDirectory(ddB);
            string timeout = TimeoutExe();
            Assert(File.Exists(timeout), "测试宿主缺少 timeout.exe，无法构造假组件");
            File.Copy(timeout, Path.Combine(ddA, "DDBOT-WSa.exe"), true);
            File.Copy(timeout, Path.Combine(ddB, "DDBOT-WSa.exe"), true);
            File.WriteAllText(Path.Combine(ddA, "application.yaml"), "bot:\r\n  account: 123\r\n");
            Reset(baseDir);
            G.CfgSet("DDBotDir", ddA);

            var fakes = new List<FakeProc>();
            try
            {
                fakes.Add(FakeProc.Start(Path.Combine(ddA, "DDBOT-WSa.exe"), "/t 120"));
                fakes.Add(FakeProc.Start(Path.Combine(ddB, "DDBOT-WSa.exe"), "/t 120"));
                using (var form = new MainForm(true))
                {
                    form.RestartDDBotSafe();   // 实际生产入口（停止+启动均后台执行且被隔离模式抑制，UI 不阻塞）
                }
                Assert(fakes[0].WaitGone(5000), "配置目录内的 DDBOT 实例应被停止");
                Assert(fakes[1].Alive, "另一套安装的 DDBOT 绝不能被「重启 DDBOT」停止（R9 发布阻断）");
                DrainRestartBusy();   // 后台 StartDDBot 任务（2s+3s sleep）排空后才允许下个用例走 CAS 分支
            }
            finally { foreach (FakeProc f in fakes) f.Dispose(); }
        }

        /// R9E-003：隔离/回归模式下「重启 NapCat」必须零真实停启（R5 守卫保持），
        /// 配置目录内的假组件也不得被碰。
        private static void EntryIsolationNoTouch()
        {
            string baseDir = Fixture("r9-entry-iso");
            string nap = Path.Combine(baseDir, "napcat");
            Directory.CreateDirectory(nap);
            string timeout = TimeoutExe();
            Assert(File.Exists(timeout), "测试宿主缺少 timeout.exe，无法构造假组件");
            File.Copy(timeout, Path.Combine(nap, "NapCatWinBootMain.exe"), true);
            File.WriteAllText(Path.Combine(nap, "launcher.bat"), "@echo off\r\npause >nul\r\n");
            Reset(baseDir);
            G.CfgSet("NapCatDir", nap);
            Assert(G.SuppressProcessLaunch, "前置：回归进程必须处于隔离模式");
            var fakes = new List<FakeProc>();
            try
            {
                fakes.Add(FakeProc.Start(Path.Combine(nap, "NapCatWinBootMain.exe"), "/t 120"));
                fakes.Add(FakeProc.Start("cmd.exe", "/c \"" + Path.Combine(nap, "launcher.bat") + "\""));
                using (var form = new MainForm(true)) form.RestartNapCatSafe();
                Thread.Sleep(300);
                Assert(fakes[0].Alive && fakes[1].Alive, "隔离模式下重启 NapCat 必须零真实停启（R5 守卫）");
            }
            finally { foreach (FakeProc f in fakes) f.Dispose(); }
        }

        /// R9E-004：登录变更的取消/拒绝路径必须零停止零启动（R7 决策先行，继承复验）；
        /// 决策通过才允许停/启（用可计数桩，不碰真实进程）。
        private static void EntryCancelZeroStopStart()
        {
            string dir = Fixture("r9-entry-cancel");
            string dd = Path.Combine(dir, "DDBOT");
            Directory.CreateDirectory(dd);
            File.WriteAllText(Path.Combine(dd, "application.yaml"), "bot:\r\n  account: 123\r\n");
            Reset(dir);
            G.CfgSet("DDBotDir", dd);
            int stops = 0, starts = 0;
            var oldStop = MainForm.StopOwnedDDBotHook;
            var oldStart = MainForm.StartDDBotHook;
            MainForm.StopOwnedDDBotHook = delegate { stops++; return false; };
            MainForm.StartDDBotHook = delegate { starts++; return true; };
            try
            {
                DrainRestartBusy();   // 防御：任何前序用例残留的重启任务都会让 CAS 分支弹模态框挂死整轮
                using (var form = new MainForm(true))
                {
                    // 生产调用形态=登录 UI 已可见（completed 经 BeginInvoke 投递需要已创建句柄；
                    // 与 AUTO-LOGIN-007 同款。缺 Show 时 BeginInvoke 静默失败 → done 永不置位）
                    form.Show(); Application.DoEvents();
                    bool? done = null;
                    Assert(!form.RestartDDBotForLogin(delegate { return true; }, ok => done = ok, true, delegate { return false; }),
                        "取消/拒绝决策时应直接返回 false（零副作用）");
                    Assert(done == null && stops == 0 && starts == 0,
                        "取消/拒绝决策后必须零停止零启动，实际 stop=" + stops + " start=" + starts);

                    done = null;
                    Assert(form.RestartDDBotForLogin(delegate { return true; }, ok => done = ok, true, delegate { return true; }),
                        "决策通过时请求应受理");
                    DateTime until = DateTime.UtcNow.AddSeconds(5);
                    while (!done.HasValue && DateTime.UtcNow < until) { Application.DoEvents(); Thread.Sleep(10); }
                    Assert(done == true, "决策通过应正常完成");
                    Assert(stops == 1 && starts == 1,
                        "决策通过才允许停/启（桩计数），实际 stop=" + stops + " start=" + starts);
                    form.Hide();
                }
            }
            finally { MainForm.StopOwnedDDBotHook = oldStop; MainForm.StartDDBotHook = oldStart; }
        }

        /// R10 审查验收③：非归属候选经**实际停止入口**（无钩子=真实 CloseMainWindow/Kill 路径）
        /// 必须零触碰——echo/仅读取/作为其他启动器参数/相对路径形态的 cmd 窗全部存活；
        /// 真实启动形态（嵌套引号，双击 bat）的启动窗按安全规则收尾。
        private static void EntryNonOwnedZeroStop()
        {
            string baseDir = Fixture("r9-entry-nonowned");
            string nap = Path.Combine(baseDir, "nap target");   // 含空格目录
            string other = Path.Combine(baseDir, "other");
            Directory.CreateDirectory(nap); Directory.CreateDirectory(other);
            File.WriteAllText(Path.Combine(nap, "quickLogin.bat"), "@echo off\r\npause >nul\r\n");
            File.WriteAllText(Path.Combine(other, "launcher.cmd"), "@echo off\r\npause >nul\r\n");
            Reset(baseDir);
            G.CfgSet("NapCatDir", nap);
            var fakes = new List<FakeProc>();
            try
            {
                string qa = Path.Combine(nap, "quickLogin.bat");
                fakes.Add(FakeProc.Start("cmd.exe", "/c echo \"" + qa + "\" & pause >nul"));                              // 0 仅提及
                fakes.Add(FakeProc.Start("cmd.exe", "/c type \"" + qa + "\" & pause >nul"));                              // 1 仅读取
                // 2 参数形态：审查用例原文 `cmd /c "<launcher.cmd>" "<qa>"` 是 4 引号形态，真实 cmd
                // 会按 /c 规则剥首尾引号导致命令本身失败（exit 1，实测 CmdAliveProbe）——入口级夹具
                // 改用可真实存活的嵌套引号形态，语义相同：launcher.cmd 是启动链、目标路径只是参数。
                fakes.Add(FakeProc.Start("cmd.exe", "/c \"\"" + Path.Combine(other, "launcher.cmd") + "\" \"" + qa + "\"\" & pause >nul"));
                fakes.Add(FakeProc.Start("cmd.exe", "/c quickLogin.bat & pause >nul"));                                    // 3 相对路径（CWD 不可知）
                fakes.Add(FakeProc.Start("cmd.exe", "/c \"\"" + qa + "\" \""));                                             // 4 真实启动形态（应停）
                Thread.Sleep(300);
                Util.StopReport rep = Util.StopOwnedNapCat(nap);   // 实际生产停止入口（StopOwnedNapCat）
                Assert(fakes[4].WaitGone(5000), "真实启动形态的启动窗应被按归属停止");
                for (int i = 0; i < 4; i++)
                    Assert(fakes[i].Alive, "非归属候选 " + i + " 必须零停止（0 CloseMainWindow / 0 Kill）");
                Assert(rep.Stopped == 1, "只有归属确认的启动窗被停止，实际 stopped=" + rep.Stopped);
            }
            finally { foreach (FakeProc f in fakes) f.Dispose(); }
        }
    }
}
