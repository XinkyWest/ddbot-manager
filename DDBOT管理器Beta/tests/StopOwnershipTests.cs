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
    /// R9 纯选择器/可注入证据：统一"配置目录归属"核验（Util.IsOwnedByDir）与
    /// 可计数停止适配器。假目录/假文件/假进程全部沙箱自造，绝不触碰真实组件。
    /// 与 R9StopEntryTests 的区别：本组直接验证判定规则与适配器计数（无生产入口编排）。
    internal static partial class RegressionTests
    {
        private static void RunStopOwnership()
        {
            Run("AUTO-R9S-001", "R9 目录规范化与路径在下判定（尾分隔/大小写/同前缀兄弟目录）", OwnNormAndUnder);
            Run("AUTO-R9S-002", "R9 exe 归属：目录下算、路径穿越/另一套安装不算", OwnExeUnder);
            Run("AUTO-R9S-003", "R9 命令行归属：引用目录下真实脚本才算（仅提及/不存在/非脚本/相对路径不算）", OwnCmdLineTruth);
            Run("AUTO-R9S-004", "R9 无法确认身份一律不判归属", OwnUnverifiable);
            Run("AUTO-R9S-005", "R9 同一实例复检：启动时间不一致/PID不存在→保守跳过", OwnSameInstance);
            Run("AUTO-R9S-006", "R9 可计数适配器：生产入口只停目标、跳过项零停止", OwnAdapterCounts);
            Run("AUTO-R9S-007", "R9 NapCat 停止入口：启动窗+boot 只选配置目录（两套假目录）", OwnNapCatEntrySelects);
            Run("AUTO-R9S-008", "R9 优雅停止：无窗口假组件确认退出、退出后身份不复检通过", OwnGracefulStop);
            Run("AUTO-R9S-009", "R9 副作用门控：身份缺失/不一致时优雅停止零副作用（R10 审查）", OwnSideEffectGate);
            Run("AUTO-R9S-010", "R9 窗口夹具：身份缺失/不一致时 0 次 WM_CLOSE（R10 审查原生 RED→GREEN）", OwnSideEffectGateWindowed);
            Run("AUTO-R9S-011", "R9 原生验收：重启DDBOT慢停止期间 UI 心跳不中断且停止离开UI线程", OwnRestartUiHeartbeat);
            Run("AUTO-R9S-012", "R9 原生验收：NapCat 启动窗慢停止实测计时 + 入口快速返回", OwnNapCatStopHeartbeat);
            Run("AUTO-R9S-013", "R9 原生验收：教程检测慢停止期间 UI 心跳不中断且完成后推进", OwnNotifyDetectHeartbeat);
            Run("AUTO-R9S-014", "R10 审查：检测单飞——慢停止期间重复点击不排队并行停止", OwnDetectSingleFlight);
            Run("AUTO-R9S-015", "R10 审查：检测代次——ABA 回同步/显式退出后旧完成回调不生效", OwnDetectStaleCallback);
            Run("AUTO-R9S-016", "R10 审查：UI 宿主销毁后完成回调放弃推进（无 fallback 改状态）", OwnDetectDisposedHost);
        }

        /// StopActHook 延迟/计数适配器（模拟慢关窗实例的单实例停止成本——真实 StopProcessGraceful
        /// 对"有窗口且忽略 WM_CLOSE"的实例最多等待 3000ms，源码事实 + Codex 原生窗口 RED 实证）。
        /// 记录回调线程 ID 与执行次数，供"停止是否离开 UI 线程"断言。
        private sealed class StopCounter { public int Acted, ThreadId; }

        private static Func<Util.ProcIdent, bool> SlowStopAdapter(int delayMs, string tag, StopCounter c)
        {
            return delegate(Util.ProcIdent id)
            {
                Interlocked.Increment(ref c.Acted);
                c.ThreadId = Thread.CurrentThread.ManagedThreadId;
                G.Log("  [" + tag + "] 模拟慢停止 " + delayMs + "ms（PID " + id.Pid + "）");
                Thread.Sleep(delayMs);
                return true;
            };
        }

        /// 隔离 UI 心跳测量：MainForm(true) + 50ms WinForms Timer + DoEvents 泵。
        /// 返回 (调用时长ms, 心跳最大间隙ms)。阻塞 UI 线程时 tick 无法派发，gap≈阻塞时长。
        private static Tuple<long, long> MeasureUiHeartbeat(Action call, int pumpMs)
        {
            var sw = Stopwatch.StartNew();
            long maxGap = 0, last = 0, callMs = 0;
            using (var hb = new System.Windows.Forms.Timer { Interval = 50 })
            {
                hb.Tick += delegate
                {
                    long now = sw.ElapsedMilliseconds;
                    if (last > 0) { long g = now - last; if (g > maxGap) maxGap = g; }
                    last = now;
                };
                hb.Start();
                Thread.Sleep(300);   // 心跳预热
                maxGap = 0; last = sw.ElapsedMilliseconds;
                long t0 = sw.ElapsedMilliseconds;
                call();
                callMs = sw.ElapsedMilliseconds - t0;
                DateTime until = DateTime.UtcNow.AddMilliseconds(pumpMs);
                while (DateTime.UtcNow < until) { Application.DoEvents(); Thread.Sleep(10); }
                hb.Stop();
            }
            if (maxGap < callMs) maxGap = callMs;   // 阻塞期间 tick 冻结：gap≥callMs 的下界校正
            return Tuple.Create(callMs, maxGap);
        }

        /// R10 原生验收（源码疑点实证）：RestartDDBotSafe 曾在 UI 调用链同步执行 StopOwnedDDBot——
        /// 慢关窗实例（3000ms 优雅等待上限）会冻结 UI ≥3 秒/实例。本例用 FakeProc+SlowStopAdapter
        /// 断言：入口快速返回、心跳不中断、停止动作在后台线程执行。修复前 RED（同步阻塞实测）。
        private static void OwnRestartUiHeartbeat()
        {
            string baseDir = Fixture("r9-ui-heartbeat");
            string dd = Path.Combine(baseDir, "dd-a");
            Directory.CreateDirectory(dd);
            string timeout = TimeoutExe();
            Assert(File.Exists(timeout), "测试宿主缺少 timeout.exe，无法构造假组件");
            File.Copy(timeout, Path.Combine(dd, "DDBOT-WSa.exe"), true);
            File.WriteAllText(Path.Combine(dd, "application.yaml"), "bot:\r\n  account: 123\r\n");
            Reset(baseDir);
            G.CfgSet("DDBotDir", dd);
            int uiThread = Thread.CurrentThread.ManagedThreadId;
            var cnt = new StopCounter();
            var oldObserve = Util.StopObserveHook;
            var oldAct = Util.StopActHook;
            Util.StopObserveHook = delegate(Util.ProcIdent id, bool owned) { Assert(owned, "夹具实例应被判定归属"); };
            Util.StopActHook = SlowStopAdapter(3000, "R9S-011", cnt);
            var fakes = new List<FakeProc>();
            try
            {
                fakes.Add(FakeProc.Start(Path.Combine(dd, "DDBOT-WSa.exe"), "/t 120"));
                Thread.Sleep(200);   // 等进程镜像就绪（身份/归属可读）
                using (var form = new MainForm(true))
                {
                    var m = MeasureUiHeartbeat(delegate { form.RestartDDBotSafe(); }, 1500);
                    Assert(m.Item1 < 1000, "重启入口应立即返回（实测 " + m.Item1 + "ms——同步停止阻塞 UI）");
                    Assert(m.Item2 < 1000, "UI 心跳最大间隙应 <1s（实测 " + m.Item2 + "ms）");
                    DrainRestartBusy();   // 等后台任务（慢停止+Sleep2000+启动验证）完整走完
                    Assert(cnt.Acted == 1, "慢停止适配器应恰好执行 1 次，实际 " + cnt.Acted);
                    Assert(cnt.ThreadId != uiThread, "停止动作应已离开 UI 线程（同步阻塞=同线程）");
                }
            }
            finally
            {
                Util.StopObserveHook = oldObserve;
                Util.StopActHook = oldAct;
                foreach (FakeProc f in fakes) f.Dispose();
            }
        }

        /// R10 原生验收：NapCat 启动窗停止的单实例成本实测（hook 延迟模拟慢关窗 cmd 窗）。
        /// 🔴 边界：回归宿主处于隔离模式（SuppressProcessLaunch），完整 RestartNapCatSafe 入口
        /// 会提前返回（R5 守卫）且带候选时启动段不安全——入口级时序以 RestartDDBotSafe 同构
        /// 修复（停止移入后台 Task）+ 本例直测停止成本为证；入口快速返回另以空目录场景断言。
        private static void OwnNapCatStopHeartbeat()
        {
            string baseDir = Fixture("r9-napcat-heartbeat");
            string nap = Path.Combine(baseDir, "nap-a");
            Directory.CreateDirectory(nap);
            File.WriteAllText(Path.Combine(nap, "slow.bat"), "@echo off\r\npause >nul\r\n");
            Reset(baseDir);
            G.CfgSet("NapCatDir", nap);
            int uiThread = Thread.CurrentThread.ManagedThreadId;
            var cnt = new StopCounter();
            var oldObserve = Util.StopObserveHook;
            var oldAct = Util.StopActHook;
            Util.StopActHook = SlowStopAdapter(3000, "R9S-012", cnt);
            var fakes = new List<FakeProc>();
            try
            {
                fakes.Add(FakeProc.Start("cmd.exe", "/c \"" + Path.Combine(nap, "slow.bat") + "\""));   // 启动窗候选
                Thread.Sleep(200);
                var m = MeasureUiHeartbeat(delegate { Util.StopOwnedNapCatLaunchers(nap); }, 1500);
                Assert(cnt.Acted == 1, "启动窗候选应恰好触发 1 次停止，实际 " + cnt.Acted);
                Assert(cnt.ThreadId == uiThread, "直测调用=调用线程（本例记录单实例成本，实测 " + m.Item1 + "ms/间隙 " + m.Item2 + "ms）");
                Assert(fakes[0].Alive, "hook 注入后不得触碰真实进程（夹具存活，由 Dispose 清理）");
                // 入口快速返回（空目录场景=零候选，隔离模式下安全）：修复后同步段只剩 StopOfflineWS+日志
                using (var form = new MainForm(true))
                {
                    string empty = Path.Combine(baseDir, "nap-empty");
                    Directory.CreateDirectory(empty);
                    G.CfgSet("NapCatDir", empty);
                    var e = MeasureUiHeartbeat(delegate { form.RestartNapCatSafe(); }, 600);
                    Assert(e.Item1 < 1000, "NapCat 重启入口（无候选）应立即返回（实测 " + e.Item1 + "ms）");
                }
            }
            finally
            {
                Util.StopObserveHook = oldObserve;
                Util.StopActHook = oldAct;
                foreach (FakeProc f in fakes) f.Dispose();
            }
        }

        /// R10 原生验收：教程「重新检测路径」曾在 UI 调用链同步停止组件（同 ≥3s/实例风险）。
        /// 修复后：入口快速返回、停止在后台完成、完成后才推进 Connect（生命周期顺序保持）。
        private static void OwnNotifyDetectHeartbeat()
        {
            string baseDir = Fixture("r9-detect-heartbeat");
            string dd = Path.Combine(baseDir, "dd-a");
            Directory.CreateDirectory(dd);
            string timeout = TimeoutExe();
            Assert(File.Exists(timeout), "测试宿主缺少 timeout.exe，无法构造假组件");
            File.Copy(timeout, Path.Combine(dd, "DDBOT-WSa.exe"), true);
            File.WriteAllText(Path.Combine(dd, "application.yaml"), "bot:\r\n  account: 123\r\n");
            Reset(baseDir);
            G.CfgSet("DDBotDir", dd);
            G.CfgSet("NapCatDir", Path.Combine(baseDir, "nap-a"));
            Directory.CreateDirectory(Path.Combine(baseDir, "nap-a"));
            Onboarding.DetectCompletionForTest = true;   // 无窗回归的显式隔离路径（生产恒 false）
            int uiThread = Thread.CurrentThread.ManagedThreadId;
            var cnt = new StopCounter();
            var oldObserve = Util.StopObserveHook;
            var oldAct = Util.StopActHook;
            Util.StopActHook = SlowStopAdapter(3000, "R9S-013", cnt);
            var fakes = new List<FakeProc>();
            try
            {
                fakes.Add(FakeProc.Start(Path.Combine(dd, "DDBOT-WSa.exe"), "/t 120"));
                Thread.Sleep(200);
                typeof(Onboarding).GetField("step", BindingFlags.NonPublic | BindingFlags.Static)
                    .SetValue(null, Onboarding.Step.V_Detect);
                var m = MeasureUiHeartbeat(delegate { Onboarding.NotifyDetect(); }, 1500);
                Assert(m.Item1 < 1000, "教程检测入口应立即返回（实测 " + m.Item1 + "ms——同步停止阻塞 UI）");
                Assert(m.Item2 < 1000, "UI 心跳最大间隙应 <1s（实测 " + m.Item2 + "ms）");
                DateTime until = DateTime.UtcNow.AddSeconds(10);
                while (cnt.Acted < 1 && DateTime.UtcNow < until) Thread.Sleep(50);
                Assert(cnt.Acted == 1, "慢停止适配器应在后台执行 1 次，实际 " + cnt.Acted);
                Assert(cnt.ThreadId != uiThread, "停止动作应已离开 UI 线程");
                until = DateTime.UtcNow.AddSeconds(5);
                while (Onboarding.CurrentStep != Onboarding.Step.Connect && DateTime.UtcNow < until) Thread.Sleep(50);
                Assert(Onboarding.CurrentStep == Onboarding.Step.Connect, "停止完成后才应推进 Connect（实际 " + Onboarding.CurrentStep + "）");
            }
            finally
            {
                Util.StopObserveHook = oldObserve;
                Util.StopActHook = oldAct;
                foreach (FakeProc f in fakes) f.Dispose();
                Onboarding.ExitTutorial();   // 🔴 停教程轮询 Timer——SetValue(Idle) 不停轮询，会污染后续用例的 DoEvents（实测）
                Onboarding.DetectCompletionForTest = false;
                typeof(Onboarding).GetField("step", BindingFlags.NonPublic | BindingFlags.Static)
                    .SetValue(null, Onboarding.Step.Idle);
            }
        }

        /// 检测夹具：dd 目录（application.yaml + timeout.exe 副本）+ 慢停止适配器，返回 (fakes, cnt)
        private static List<FakeProc> DetectFixture(string name, StopCounter cnt)
        {
            string baseDir = Fixture(name);
            string dd = Path.Combine(baseDir, "dd-a");
            Directory.CreateDirectory(dd);
            string timeout = TimeoutExe();
            Assert(File.Exists(timeout), "测试宿主缺少 timeout.exe，无法构造假组件");
            File.Copy(timeout, Path.Combine(dd, "DDBOT-WSa.exe"), true);
            File.WriteAllText(Path.Combine(dd, "application.yaml"), "bot:\r\n  account: 123\r\n");
            Reset(baseDir);
            G.CfgSet("DDBotDir", dd);
            G.CfgSet("NapCatDir", Path.Combine(baseDir, "nap-a"));
            Directory.CreateDirectory(Path.Combine(baseDir, "nap-a"));
            Util.StopActHook = SlowStopAdapter(3000, name, cnt);
            var fakes = new List<FakeProc>();
            fakes.Add(FakeProc.Start(Path.Combine(dd, "DDBOT-WSa.exe"), "/t 120"));
            Thread.Sleep(200);
            return fakes;
        }

        private static void WaitDetectIdle(int seconds)
        {
            var f = typeof(Onboarding).GetField("DetectBusy", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(f != null, "缺少 DetectBusy 字段");
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < seconds * 1000)
            {
                if ((int)f.GetValue(null) == 0) return;
                Thread.Sleep(50);
            }
            Assert(false, seconds + " 秒内检测未回到空闲（DetectBusy 仍为 1）");
        }

        /// R10 审查（Codex）：慢停止未完时重复点击——单飞必须拦截，不得排队第二组并行停止；
        /// 正常完成仍恰好推进一次 Connect。
        private static void OwnDetectSingleFlight()
        {
            var cnt = new StopCounter();
            List<FakeProc> fakes = null;
            try
            {
                fakes = DetectFixture("r9-detect-single", cnt);
                typeof(Onboarding).GetField("step", BindingFlags.NonPublic | BindingFlags.Static)
                    .SetValue(null, Onboarding.Step.V_Detect);
                Onboarding.NotifyDetect();   // 第一次：受理（后台慢停止 3s）
                Onboarding.NotifyDetect();   // 第二次：必须被单飞拦截
                Onboarding.NotifyDetect();   // 第三次：同上
                Thread.Sleep(500);           // 给可能漏拦的并行派发留出现身时间
                Assert(cnt.Acted == 1, "单飞应只允许一组停止（实际 " + cnt.Acted + " 组）");
                Onboarding.DetectCompletionForTest = true;
                WaitDetectIdle(10);
                var until = DateTime.UtcNow.AddSeconds(5);
                while (Onboarding.CurrentStep != Onboarding.Step.Connect && DateTime.UtcNow < until) Thread.Sleep(50);
                Assert(Onboarding.CurrentStep == Onboarding.Step.Connect, "正常完成应恰好推进 Connect（实际 " + Onboarding.CurrentStep + "）");
            }
            finally
            {
                Util.StopActHook = null;
                if (fakes != null) foreach (FakeProc f in fakes) f.Dispose();
                Onboarding.ExitTutorial();   // 🔴 停轮询 Timer（同上）
                Onboarding.DetectCompletionForTest = false;
                typeof(Onboarding).GetField("step", BindingFlags.NonPublic | BindingFlags.Static)
                    .SetValue(null, Onboarding.Step.Idle);
            }
        }

        /// R10 审查（Codex）：退出/离开再回同一步（ABA）后，旧检测的完成回调不得推进/重开/写 flag。
        /// 已开始的停止不可回滚（fake 仍会被停），但完成回调必须作废。
        private static void OwnDetectStaleCallback()
        {
            // 场景 A：离开 V_Detect 再回来（ABA）——代次已变，旧回调不得推进
            var cnt = new StopCounter();
            List<FakeProc> fakes = null;
            try
            {
                fakes = DetectFixture("r9-detect-aba", cnt);
                typeof(Onboarding).GetField("step", BindingFlags.NonPublic | BindingFlags.Static)
                    .SetValue(null, Onboarding.Step.V_Detect);
                Onboarding.NotifyDetect();
                Onboarding.EnterStep(Onboarding.Step.N_InstallDD);   // 离开（代次自增）
                Onboarding.EnterStep(Onboarding.Step.V_Detect);      // 回到同一步（ABA；代次再变）
                Onboarding.DetectCompletionForTest = true;
                WaitDetectIdle(10);
                Thread.Sleep(300);   // 给过期回调留出身身时间
                Assert(Onboarding.CurrentStep == Onboarding.Step.V_Detect,
                    "ABA 后旧回调不得推进 Connect（实际 " + Onboarding.CurrentStep + "）");

                // 场景 B：显式退出教程——旧回调不得复活教程
                cnt.Acted = 0;
                Onboarding.ExitTutorial();
                typeof(Onboarding).GetField("step", BindingFlags.NonPublic | BindingFlags.Static)
                    .SetValue(null, Onboarding.Step.V_Detect);
                Onboarding.NotifyDetect();
                Onboarding.ExitTutorial();   // 退出（代次自增，step=Done，flag=0）
                WaitDetectIdle(10);
                Thread.Sleep(300);
                Assert(Onboarding.CurrentStep != Onboarding.Step.Connect,
                    "退出后旧回调不得复活教程（实际 " + Onboarding.CurrentStep + "）");
            }
            finally
            {
                Util.StopActHook = null;
                if (fakes != null) foreach (FakeProc f in fakes) f.Dispose();
                Onboarding.ExitTutorial();   // 🔴 停轮询 Timer（同上）
                Onboarding.DetectCompletionForTest = false;
                typeof(Onboarding).GetField("step", BindingFlags.NonPublic | BindingFlags.Static)
                    .SetValue(null, Onboarding.Step.Idle);
            }
        }

        /// R10 审查（Codex）：UI 宿主销毁后完成回调必须放弃推进——绝不通过无窗 fallback 改真实教程状态。
        private static void OwnDetectDisposedHost()
        {
            Onboarding.DetectCompletionForTest = false;   // 本用例只验证生产路径，必须隔离前序无窗回归状态
            var cnt = new StopCounter();
            List<FakeProc> fakes = null;
            try
            {
                fakes = DetectFixture("r9-detect-disposed", cnt);
                typeof(Onboarding).GetField("step", BindingFlags.NonPublic | BindingFlags.Static)
                    .SetValue(null, Onboarding.Step.V_Detect);
                // 不 Show/不泵：宿主只以"已登记但随后销毁"参与——避免教程轮询 Timer 在本用例
                // 的 DoEvents 里触发真实轮询逻辑（前次运行 TIMEOUT 的根因）
                using (var form = new MainForm(true))
                {
                    G.UiForm = form;   // 模拟有 UI 宿主（uiOnly 构造不自动登记）
                    Onboarding.NotifyDetect();
                }   // 宿主在慢停止期间销毁
                G.UiForm = null;
                WaitDetectIdle(10);
                Thread.Sleep(300);
                Assert(cnt.Acted == 1, "停止应已执行（不可回滚），实际 " + cnt.Acted);
                Assert(Onboarding.CurrentStep != Onboarding.Step.Connect,
                    "宿主销毁后不得推进教程（实际 " + Onboarding.CurrentStep + "）");
            }
            finally
            {
                Util.StopActHook = null;
                G.UiForm = null;
                if (fakes != null) foreach (FakeProc f in fakes) f.Dispose();
                Onboarding.ExitTutorial();   // 停轮询 Timer，避免污染后续 DoEvents
                typeof(Onboarding).GetField("DetectCompletionForTest", BindingFlags.NonPublic | BindingFlags.Static)
                    .SetValue(null, false);
                typeof(Onboarding).GetField("step", BindingFlags.NonPublic | BindingFlags.Static)
                    .SetValue(null, Onboarding.Step.Idle);
            }
        }

        private static void OwnNormAndUnder()
        {
            string sep = Path.DirectorySeparatorChar.ToString();
            string dir = "D:" + sep + "A" + sep + "NapCat";
            Assert(Util.NormDir(dir + sep) == dir, "规范化应去尾分隔符");
            Assert(Util.NormDir("   ") == null, "空白目录按未配置处理");
            Assert(Util.NormDir(null) == null, "null 目录按未配置处理");
            Assert(Util.PathUnderDir(dir, "d:" + sep + "a" + sep + "napcat" + sep + "x.exe"), "大小写不敏感应判在下");
            Assert(!Util.PathUnderDir(dir, "D:" + sep + "A" + sep + "NapCatBeta" + sep + "x.exe"), "同前缀兄弟目录不得误判");
            Assert(!Util.PathUnderDir(dir, dir), "路径等于目录本身不算其下");
            Assert(!Util.PathUnderDir(dir, "D:" + sep + "A"), "父目录不算其下");
            Assert(!Util.PathUnderDir("", "D:" + sep + "x"), "空目录不判");
            Assert(!Util.PathUnderDir(null, null), "双 null 不判");
        }

        private static void OwnExeUnder()
        {
            string baseDir = Fixture("r9-own-exe");
            string a = Path.Combine(baseDir, "dd-a"), b = Path.Combine(baseDir, "dd-b");
            Directory.CreateDirectory(a); Directory.CreateDirectory(b);
            File.WriteAllText(Path.Combine(a, "DDBOT-WSa.exe"), "stub");
            File.WriteAllText(Path.Combine(b, "DDBOT-WSa.exe"), "stub");
            Assert(Util.IsOwnedByDir(a, Path.Combine(a, "DDBOT-WSa.exe"), null), "exe 在配置目录下应判归属");
            Assert(!Util.IsOwnedByDir(a, Path.Combine(b, "DDBOT-WSa.exe"), null), "另一套安装的同名 exe 不判归属");
            Assert(!Util.IsOwnedByDir(a, Path.Combine(a, "..", "dd-b", "DDBOT-WSa.exe"), null), "路径穿越到兄弟目录不判归属");
            Assert(Util.IsOwnedByDir(a + Path.DirectorySeparatorChar, Path.Combine(a, "DDBOT-WSa.exe"), null), "配置目录带尾分隔符仍判归属");
            Assert(Util.IsOwnedByDir(a.ToLowerInvariant(), Path.Combine(a, "DDBOT-WSa.exe"), null), "目录大小写不一致仍判归属");
        }

        private static void OwnCmdLineTruth()
        {
            string baseDir = Fixture("r9-own-cmd");
            string a = Path.Combine(baseDir, "nap-a"), b = Path.Combine(baseDir, "nap-b");
            string sp = Path.Combine(baseDir, "My NapCat");
            foreach (string d in new[] { a, b, sp }) Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(a, "launcher.bat"), "@echo off\r\n");
            File.WriteAllText(Path.Combine(a, "quickLogin.bat"), "@echo off\r\n");
            File.WriteAllText(Path.Combine(a, "readme.txt"), "doc");
            File.WriteAllText(Path.Combine(b, "launcher.bat"), "@echo off\r\n");
            File.WriteAllText(Path.Combine(sp, "launcher.bat"), "@echo off\r\n");
            string bat = Path.Combine(a, "launcher.bat");
            Assert(Util.IsOwnedByDir(a, null, "cmd /c \"" + bat + "\""), "引号内的真实脚本路径应判归属");
            Assert(Util.IsOwnedByDir(a, null, "cmd /c " + bat + " 123456"), "脚本路径+参数应判归属");
            Assert(Util.IsOwnedByDir(a, null, "\"C:\\Windows\\system32\\cmd.exe\" /c \"" + bat + "\""), "cmd 前缀+脚本路径应判归属");
            Assert(Util.IsOwnedByDir(a, null, "cmd /c \"" + Path.Combine(a, "quickLogin.bat") + "\""), "quickLogin.bat 应判归属");
            Assert(!Util.IsOwnedByDir(a, null, "cmd /c \"" + Path.Combine(a, "missing.bat") + "\""), "文件不存在不判归属");
            Assert(!Util.IsOwnedByDir(a, null, "cmd /c type \"" + Path.Combine(a, "readme.txt") + "\""), "非脚本扩展名（仅提及文件）不判归属");
            Assert(!Util.IsOwnedByDir(a, null, "echo " + a), "仅提及目录本身不判归属");
            Assert(!Util.IsOwnedByDir(a, null, "cd /d " + a + " && launcher.bat"), "相对路径 token 解析不到本目录，不判归属");
            Assert(!Util.IsOwnedByDir(a, null, "cmd /c \"" + Path.Combine(b, "launcher.bat") + "\""), "另一套安装的脚本不判归属");
            Assert(!Util.IsOwnedByDir(a, null, "cmd /c \"" + Path.Combine(a, "..", "nap-b", "launcher.bat") + "\""), "命令行里的路径穿越不判归属");
            Assert(Util.IsOwnedByDir(sp, null, "cmd /c \"" + Path.Combine(sp, "launcher.bat") + "\""), "含空格目录的引号路径应判归属");

            // R10 审查 20261023（Codex 纯判定 4 FAIL 保留）：扩展名+存在性不能证明"被执行"。
            // 仅回显/仅读取/作为其他启动器参数/相对路径借管理器 CWD 推断的形态一律不判归属。
            string qa = Path.Combine(a, "quickLogin.bat");
            Assert(Util.IsOwnedByDir(a, null, "cmd.exe /c \"" + qa + "\""), "实际 cmd /c 引号脚本仍判归属");
            Assert(!Util.IsOwnedByDir(a, null, "cmd.exe /c echo \"" + qa + "\""), "echo 仅回显路径不构成启动链");
            Assert(!Util.IsOwnedByDir(a, null, "cmd.exe /c type \"" + qa + "\""), "type 仅读取路径不构成启动链");
            Assert(!Util.IsOwnedByDir(a, null, "cmd.exe /c \"" + Path.Combine(b, "launcher.cmd") + "\" \"" + qa + "\""),
                "作为其他启动器参数的路径不构成启动链");
            string oldCwd = Directory.GetCurrentDirectory();
            try
            {
                Directory.SetCurrentDirectory(a);   // 管理器 CWD 恰为目标目录：相对 token 不得借管理器 CWD 归属
                Assert(!Util.IsOwnedByDir(a, null, "cmd.exe /c quickLogin.bat"),
                    "相对 token 无法证明被测进程工作目录，不得借管理器 CWD 推断归属");
            }
            finally { Directory.SetCurrentDirectory(oldCwd); }

            // 可证明的启动链必须仍然成立：真实 cmd /c 引号形态（双击 bat）、产品 StartViaCmd 的
            // start 标题+脚本形态、call 形态。start 唯一引号参数是窗口标题（开空 cmd 窗）不是启动。
            Assert(Util.IsOwnedByDir(a, null, "cmd.exe /c \"\"" + bat + "\" \""), "cmd /c 嵌套引号（双击 bat 真实形态）应判归属");
            Assert(Util.IsOwnedByDir(a, null, "cmd.exe /c start \"教程\" \"" + bat + "\""), "cmd /c start 标题+脚本（产品启动形态）应判归属");
            Assert(Util.IsOwnedByDir(a, null, "cmd.exe /c start \"\" \"" + bat + "\""), "start 空标题+脚本应判归属");
            Assert(Util.IsOwnedByDir(a, null, "cmd.exe /c call \"" + bat + "\""), "call 脚本形态应判归属");
            Assert(!Util.IsOwnedByDir(a, null, "cmd.exe /c start \"" + bat + "\""), "start 唯一引号参数是标题（开空窗）不判归属");

            // R10 审查 2356（Codex 实测）：根相对 \path 无盘符——IsPathRooted=true 但并非完全
            // 限定，GetFullPath 借管理器**当前盘符**解析会误判归属。把管理器 CWD 切到与夹具
            // 同盘再断言（否则异盘宿主上假阳性根本不显现，用例形同虚设）。保守拒绝；UNC 放行。
            string rootRelative = bat.Length > 2 && bat[1] == ':' ? bat.Substring(2) : null;
            if (rootRelative != null)
            {
                string oldCwd2 = Directory.GetCurrentDirectory();
                try
                {
                    Directory.SetCurrentDirectory(a);   // 与夹具同盘（C:），旧实现必误判
                    Assert(!Util.IsOwnedByDir(a, null, "cmd.exe /c \"" + rootRelative + "\""),
                        "根相对路径（\\… 无盘符）不得借管理器当前盘符判归属");
                }
                finally { Directory.SetCurrentDirectory(oldCwd2); }
            }
        }

        private static void OwnUnverifiable()
        {
            string sep = Path.DirectorySeparatorChar.ToString();
            Assert(!Util.IsOwnedByDir("D:" + sep + "A", null, null), "身份全空不判归属");
            Assert(!Util.IsOwnedByDir("D:" + sep + "A", "", ""), "空身份不判归属");
            Assert(!Util.IsOwnedByDir(null, "D:" + sep + "A" + sep + "x.exe", null), "目录为 null 不判归属");
            Assert(!Util.IsOwnedByDir("", "D:" + sep + "A" + sep + "x.exe", null), "目录为空不判归属");
        }

        private static void OwnSameInstance()
        {
            int pid = Process.GetCurrentProcess().Id;
            DateTime st = Process.GetCurrentProcess().StartTime;
            Assert(Util.StillSameInstance(pid, st), "本进程同启动时间应判同一实例");
            Assert(!Util.StillSameInstance(pid, st.AddSeconds(-5)), "启动时间不一致→PID 重用嫌疑，保守跳过");
            Assert(!Util.StillSameInstance(int.MaxValue, DateTime.Now), "PID 不存在→无法确认，保守跳过");
            Assert(!Util.StillSameInstance(pid, DateTime.MinValue), "启动时间缺失→无法确认，保守跳过");
        }

        private static void OwnAdapterCounts()
        {
            string baseDir = Fixture("r9-own-adapter");
            string a = Path.Combine(baseDir, "dd-a"), b = Path.Combine(baseDir, "dd-b");
            Directory.CreateDirectory(a); Directory.CreateDirectory(b);
            string timeout = TimeoutExe();
            Assert(File.Exists(timeout), "测试宿主缺少 timeout.exe，无法构造假组件");
            File.Copy(timeout, Path.Combine(a, "DDBOT-WSa.exe"), true);
            File.Copy(timeout, Path.Combine(b, "DDBOT-WSa.exe"), true);
            Reset(baseDir);
            G.CfgSet("DDBotDir", a);
            var observed = new List<string>();
            int acted = 0;
            var oldObserve = Util.StopObserveHook;
            var oldAct = Util.StopActHook;
            Util.StopObserveHook = delegate(Util.ProcIdent id, bool owned) { observed.Add(id.Pid + ":" + owned); };
            Util.StopActHook = delegate(Util.ProcIdent id) { acted++; return true; };
            var fakes = new List<FakeProc>();
            try
            {
                fakes.Add(FakeProc.Start(Path.Combine(a, "DDBOT-WSa.exe"), "/t 120"));
                fakes.Add(FakeProc.Start(Path.Combine(b, "DDBOT-WSa.exe"), "/t 120"));
                Util.StopReport rep = Util.StopOwnedDDBot(a);
                Assert(rep.Stopped == 1 && acted == 1, "只有归属确认的实例应计数停止，实际 stopped=" + rep.Stopped + " acted=" + acted);
                // skipped>=1：同 R9S-007——宿主机上真实 DDBOT 实例也会被正确跳过并计入
                Assert(rep.Skipped >= 1, "另一套安装应被跳过，实际 skipped=" + rep.Skipped);
                Assert(observed.Count == 2, "两个同名候选都应过观测点，实际 " + observed.Count);
                Assert(observed.Contains(fakes[0].Pid + ":True"), "配置目录实例应观测到归属=True");
                Assert(observed.Contains(fakes[1].Pid + ":False"), "另一套安装应观测到归属=False");
                Assert(fakes[0].Alive && fakes[1].Alive, "适配器注入后不得触碰真实进程（两个假组件都应存活）");
            }
            finally
            {
                Util.StopObserveHook = oldObserve;
                Util.StopActHook = oldAct;
                foreach (FakeProc f in fakes) f.Dispose();
            }
        }

        private static void OwnNapCatEntrySelects()
        {
            string baseDir = Fixture("r9-own-napcat");
            string napA = Path.Combine(baseDir, "nap-a"), napB = Path.Combine(baseDir, "nap-b");
            Directory.CreateDirectory(napA); Directory.CreateDirectory(napB);
            string timeout = TimeoutExe();
            Assert(File.Exists(timeout), "测试宿主缺少 timeout.exe，无法构造假组件");
            File.Copy(timeout, Path.Combine(napA, "NapCatWinBootMain.exe"), true);
            File.Copy(timeout, Path.Combine(napB, "NapCatWinBootMain.exe"), true);
            File.WriteAllText(Path.Combine(napA, "launcher.bat"), "@echo off\r\npause >nul\r\n");
            File.WriteAllText(Path.Combine(napB, "launcher.bat"), "@echo off\r\npause >nul\r\n");
            Reset(baseDir);
            G.CfgSet("NapCatDir", napA);
            var observed = new List<string>();
            int acted = 0;
            var oldObserve = Util.StopObserveHook;
            var oldAct = Util.StopActHook;
            Util.StopObserveHook = delegate(Util.ProcIdent id, bool owned) { observed.Add(id.Pid + ":" + owned); };
            Util.StopActHook = delegate(Util.ProcIdent id) { acted++; return true; };
            var fakes = new List<FakeProc>();
            try
            {
                fakes.Add(FakeProc.Start("cmd.exe", "/c \"" + Path.Combine(napA, "launcher.bat") + "\""));       // 0 A 启动窗
                fakes.Add(FakeProc.Start("cmd.exe", "/c \"" + Path.Combine(napB, "launcher.bat") + "\""));       // 1 B 启动窗（预滤，不观测）
                fakes.Add(FakeProc.Start(Path.Combine(napA, "NapCatWinBootMain.exe"), "/t 120"));                // 2 A boot
                fakes.Add(FakeProc.Start(Path.Combine(napB, "NapCatWinBootMain.exe"), "/t 120"));                // 3 B boot
                Util.StopReport rep = Util.StopOwnedNapCat(napA);
                Assert(rep.Stopped == 2 && acted == 2, "A 的启动窗+boot 应计数停止，实际 stopped=" + rep.Stopped + " acted=" + acted);
                // skipped>=1：B 的 boot 必须在列；真实 NapCat 在跑时同样被正确跳过并计入
                // （R9 安全设计——用户实测 20261024：宿主机挂机实例使 skipped=2 属预期）
                Assert(rep.Skipped >= 1, "B 的 boot 实例应被跳过，实际 skipped=" + rep.Skipped);
                Assert(observed.Contains(fakes[2].Pid + ":True"), "A boot 应观测到归属=True");
                Assert(observed.Contains(fakes[3].Pid + ":False"), "B boot 应观测到归属=False");
                Assert(observed.Contains(fakes[0].Pid + ":True"), "A 启动窗应观测到归属=True");
                for (int i = 0; i < fakes.Count; i++)
                    Assert(fakes[i].Alive, "适配器注入后假组件 " + i + " 不得被真实停止");
            }
            finally
            {
                Util.StopObserveHook = oldObserve;
                Util.StopActHook = oldAct;
                foreach (FakeProc f in fakes) f.Dispose();
            }
        }

        private static void OwnGracefulStop()
        {
            string baseDir = Fixture("r9-own-graceful");
            string a = Path.Combine(baseDir, "dd-a");
            Directory.CreateDirectory(a);
            string timeout = TimeoutExe();
            Assert(File.Exists(timeout), "测试宿主缺少 timeout.exe，无法构造假组件");
            File.Copy(timeout, Path.Combine(a, "DDBOT-WSa.exe"), true);
            FakeProc fake = FakeProc.Start(Path.Combine(a, "DDBOT-WSa.exe"), "/t 120");
            try
            {
                Process p = Process.GetProcessById(fake.Pid);
                DateTime st = p.StartTime;
                Assert(Util.StillSameInstance(fake.Pid, st), "前置：刚启动的实例应可通过身份复检");
                Assert(Util.StopProcessGraceful(p, st, 2000), "无窗口假组件也应能确认停止");
                Assert(fake.WaitGone(2000), "停止后进程应退出");
                Assert(!Util.StillSameInstance(fake.Pid, st), "退出后同一 PID 不复检通过（若 PID 被重用）");
            }
            finally { fake.Dispose(); }
        }

        /// R10 审查：StopProcessGraceful 在 CloseMainWindow【之前】没有检查 startAt=MinValue 或
        /// 复检身份，只在 Kill 前检查——所有副作用（含正常关闭）前都必须确认同一实例。
        /// 本例用自有无窗口假组件断言：身份缺失/不一致 → 拒绝停止且进程必须存活。
        /// （无窗口假组件无法观测 WM_CLOSE；带窗口场景以源码门控+本回归守卫为证，未对真实进程复现。）
        private static void OwnSideEffectGate()
        {
            string baseDir = Fixture("r9-own-gate");
            string a = Path.Combine(baseDir, "dd-a");
            Directory.CreateDirectory(a);
            string timeout = TimeoutExe();
            Assert(File.Exists(timeout), "测试宿主缺少 timeout.exe，无法构造假组件");
            File.Copy(timeout, Path.Combine(a, "DDBOT-WSa.exe"), true);
            FakeProc fake = FakeProc.Start(Path.Combine(a, "DDBOT-WSa.exe"), "/t 120");
            try
            {
                Process p = Process.GetProcessById(fake.Pid);
                DateTime st = p.StartTime;
                Assert(!Util.StopProcessGraceful(p, DateTime.MinValue, 1000), "启动时间缺失必须拒绝停止");
                Assert(fake.Alive, "启动时间缺失时不得产生任何停止副作用（0 CloseMainWindow / 0 Kill）");
                Assert(!Util.StopProcessGraceful(p, st.AddMinutes(-5), 1000), "启动时间不一致（PID 重用嫌疑）必须拒绝停止");
                Assert(fake.Alive, "启动时间不一致时不得产生任何停止副作用");
                Assert(Util.StopProcessGraceful(p, st, 2000), "同一实例（启动时间一致）正常路径仍应可停止");
                Assert(fake.WaitGone(2000), "停止后进程应退出");
            }
            finally { fake.Dispose(); }
        }

        /// R10 审查（Codex 原生窗口独立 RED）：无窗口夹具证明不了"0 CloseMainWindow"。
        /// 本例以**自我重开的 WinForms 子进程**为无害计数窗（FormClosing 只计数并取消关闭，
        /// 收到 exit.flag 才真退），驱动真实 StopProcessGraceful 断言：身份缺失/不一致 →
        /// **0 次 WM_CLOSE**。旧代码（CloseMainWindow 前不核身份）在本夹具下 RED：
        /// MinValue 1 次、错启动时间累计 2 次（Codex 实测）。正向停止路径（Kill 门控）由
        /// R9S-009 的独立无窗口假进程覆盖。子进程仅响应自有控制文件，不碰真实组件。
        private static void OwnSideEffectGateWindowed()
        {
            string baseDir = Fixture("r9-own-gate-window");
            string root = Path.Combine(baseDir, "guard");
            Directory.CreateDirectory(root);
            string childReady = Path.Combine(root, "ready");
            string countFile = Path.Combine(root, "close-count.txt");
            string exitFlag = Path.Combine(root, "exit.flag");
            string self = Assembly.GetExecutingAssembly().Location;
            var psi = new ProcessStartInfo(self, "--window-guard-child \"" + root + "\"") { UseShellExecute = false };
            psi.WorkingDirectory = root;
            Process child = Process.Start(psi);
            try
            {
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 8000)
                {
                    child.Refresh();
                    if (File.Exists(childReady) && child.MainWindowHandle != IntPtr.Zero) break;
                    Thread.Sleep(50);
                }
                child.Refresh();
                Assert(child.MainWindowHandle != IntPtr.Zero, "窗口夹具子进程的窗体句柄不可用");
                DateTime actualStart = child.StartTime;

                Assert(!Util.StopProcessGraceful(child, DateTime.MinValue, 600), "启动时间缺失必须拒绝停止");
                Assert(ReadCloseCount(countFile, 1000) == 0, "启动时间缺失时收到 WM_CLOSE（CloseMainWindow 前未核身份）");
                Assert(!child.HasExited, "启动时间缺失时子窗进程不得退出");

                Assert(!Util.StopProcessGraceful(child, actualStart.AddMinutes(-5), 600), "启动时间不一致（PID 重用嫌疑）必须拒绝停止");
                Assert(ReadCloseCount(countFile, 1000) == 0, "启动时间不一致时收到 WM_CLOSE");
                Assert(!child.HasExited, "启动时间不一致时子窗进程不得退出");
            }
            finally
            {
                try { File.WriteAllText(exitFlag, "1"); } catch { }
                try { if (!child.WaitForExit(3000) && !child.HasExited) child.Kill(); } catch { }
                try { child.Dispose(); } catch { }
            }
        }

        /// 读子窗 WM_CLOSE 计数；固定代码下计数文件恒不产生——等待窗让"假如有 WM_CLOSE"
        /// 的情况有充分时间落盘（子窗泵持续运行，RED 下计数会在毫秒级出现）
        private static int ReadCloseCount(string file, int waitMs)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < waitMs)
            {
                if (File.Exists(file))
                {
                    try { return int.Parse(File.ReadAllText(file).Trim()); } catch { }
                }
                Thread.Sleep(50);
            }
            try { return File.Exists(file) ? int.Parse(File.ReadAllText(file).Trim()) : 0; } catch { return -1; }
        }

        /// --window-guard-child 子进程模式：计数窗（由 RegressionTests.Main 分支进入）
        private static int WindowGuardChild(string root)
        {
            int closes = 0;
            bool exiting = false;
            Form form = new Form();
            form.Text = "[隔离测试] R9 身份保护夹具";
            form.Size = new System.Drawing.Size(280, 90);
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new System.Drawing.Point(35, 35);
            form.FormClosing += delegate(object s, FormClosingEventArgs e)
            {
                if (!exiting)
                {
                    closes++;
                    try { File.WriteAllText(Path.Combine(root, "close-count.txt"), closes.ToString()); } catch { }
                    e.Cancel = true;
                }
            };
            System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
            timer.Interval = 50;
            timer.Tick += delegate
            {
                try { if (File.Exists(Path.Combine(root, "exit.flag"))) { exiting = true; form.Close(); } } catch { }
            };
            form.Shown += delegate
            {
                try { File.WriteAllText(Path.Combine(root, "ready"), "1"); } catch { }
                timer.Start();
            };
            Application.Run(form);
            timer.Dispose();
            form.Dispose();
            return 0;
        }
    }
}
