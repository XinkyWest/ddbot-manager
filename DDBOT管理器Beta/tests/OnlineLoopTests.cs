using System;
using System.IO;
using System.Windows.Forms;
using DDBOTManager;

namespace DDBOTManagerTests
{
    /// 2026-10-23 返修专项：真实在线闭环（不是只调 NotifySuccess 的单元断言）。
    /// 用真实 QrPopup 控件 + tick 的真实三态决策方法，覆盖真人实测场景：
    /// 扫码成功时 qrcode.png 仍在 → 窗必须自关，且同一张旧码不得再弹。
    internal static partial class RegressionTests
    {
        private static void RunOnlineLoop()
        {
            Run("AUTO-OL-001", "OL 码文件仍在但 API 已 ONLINE：真实 QrPopup 自关且不再弹旧码", OnlineClosesPopupKeepsCode);
            Run("AUTO-OL-002", "OL 已扫码待确认：窗保持并提示确认，ONLINE 后才关", ScannedKeepsPopupOpen);
            Run("AUTO-OL-003", "OL 无码快速登录：ONLINE 直接回填 QQ 并落盘", FastLoginNoCodeFillsQq);
            Run("AUTO-OL-004", "OL 过期旧码（非本次启动）不弹", StaleCodeNotShown);
            Run("AUTO-OL-005", "R43 NapCat 刚起、monitor 缓存仍为 false 时新码必须判活并弹窗", CacheDelayStillAlive);
            Run("AUTO-OL-006", "R43启动5秒窗口：同一张新码连拍只弹一次，窗口内进程退出不再弹码", StartupWindowNoDoublePopup);
        }

        /// 真实泵消息：QrPopup.Success() 用 900ms Timer 关窗，没有消息循环就永远不会关。
        /// 这里真的跑消息泵，等窗口自己关——不是直接调 Close 冒充"自动关闭"。
        private static bool PumpUntil(Func<bool> cond, int ms)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(ms);
            while (DateTime.UtcNow < end)
            {
                Application.DoEvents();
                if (cond()) return true;
                System.Threading.Thread.Sleep(30);
            }
            return cond();
        }

        /// 码窗是否已关闭：NotifySuccess 只 Close 窗，不清槽位引用
        private static bool Closed(MainForm form)
        {
            return form.napQrPop == null || form.napQrPop.IsDisposed || !form.napQrPop.Visible;
        }

        private static string QrFixture(string name, out DateTime mt)
        {
            string dir = Fixture(name);
            Reset(dir);
            string nap = Path.Combine(dir, "NapCat");
            Directory.CreateDirectory(Path.Combine(nap, "cache"));
            string qr = Path.Combine(nap, "cache", "qrcode.png");
            // 必须是能解码的 1x1 PNG：QrPopup 会真的加载图片，假字节会让 Show() 抛异常→窗不可见
            File.WriteAllBytes(qr, Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8AAAwAB/wFPh0BQAAAAAElFTkSuQmCC"));
            File.SetLastWriteTimeUtc(qr, DateTime.UtcNow);
            G.CfgSet("NapCatDir", nap);
            G.CfgSet("QrPngPath", qr);
            mt = File.GetLastWriteTime(qr);
            return qr;
        }

        /// 真人实测：扫码成功时 isLogin=true 但 qrcode.png 仍在。
        /// 旧实现关窗后把 NapQrPopMtime 清空 → 下一 tick 又把同一张码弹出来。
        private static void OnlineClosesPopupKeepsCode()
        {
            DateTime mt;
            string qr = QrFixture("ol-close", out mt);
            var oldOnline = NapCatApi.OnlineOverride;
            var oldScanned = NapCatApi.ScannedOverride;
            NapCatApi.ScannedOverride = (Func<bool>)(() => false);
            try
            {
                using (var form = new MainForm(true))
                {
                    NapCatApi.OnlineOverride = (Func<bool>)(() => false);
                    form.TickQrPopupCore(qr, mt, true);
                    Assert(form.napQrPop != null, "未登录时应弹出二维码窗");
                    QrPopup shown = form.napQrPop;
                    Assert(File.Exists(qr), "前置：码文件仍在（真实扫码成功时的状态）");

                    NapCatApi.OnlineOverride = (Func<bool>)(() => true);
                    form.TickQrPopupCore(qr, mt, true);
                    Assert(PumpUntil(delegate { return Closed(form); }, 4000),
                        "API 已 ONLINE 时真实 QrPopup 必须自动关闭（含 Success 的 900ms 收尾）");
                    Assert(shown.IsDisposed, "被关闭的窗实例应已释放");

                    // 同一张旧码：不得再弹（关窗后引用可能仍指向已释放的窗，判据用 Closed）
                    NapCatApi.OnlineOverride = (Func<bool>)(() => false);
                    form.TickQrPopupCore(qr, mt, true);
                    Assert(Closed(form), "已消费过的同一张码不得再次弹出");

                    // 新码（更晚 mtime）仍应弹
                    DateTime mt2 = mt.AddSeconds(30);
                    form.TickQrPopupCore(qr, mt2, true);
                    Assert(!Closed(form), "出现更新的二维码时应重新弹窗");
                }
            }
            finally
            {
                NapCatApi.OnlineOverride = oldOnline;
                NapCatApi.ScannedOverride = oldScanned;
            }
        }

        private static void ScannedKeepsPopupOpen()
        {
            DateTime mt;
            string qr = QrFixture("ol-scanned", out mt);
            var oldOnline = NapCatApi.OnlineOverride;
            var oldScanned = NapCatApi.ScannedOverride;
            try
            {
                using (var form = new MainForm(true))
                {
                    NapCatApi.OnlineOverride = (Func<bool>)(() => false);
                    NapCatApi.ScannedOverride = (Func<bool>)(() => false);
                    form.TickQrPopupCore(qr, mt, true);
                    Assert(form.napQrPop != null, "前置：应已弹码窗");

                    // 手机已确认但 core 未就绪
                    NapCatApi.ScannedOverride = (Func<bool>)(() => true);
                    form.TickQrPopupCore(qr, mt, true);
                    Assert(!Closed(form), "已扫码待确认时必须保持窗口（此时取号必然失败）");

                    // 真正 ONLINE 才关
                    NapCatApi.OnlineOverride = (Func<bool>)(() => true);
                    form.TickQrPopupCore(qr, mt, true);
                    Assert(PumpUntil(delegate { return Closed(form); }, 4000), "ONLINE 后才允许关窗");
                }
            }
            finally
            {
                NapCatApi.OnlineOverride = oldOnline;
                NapCatApi.ScannedOverride = oldScanned;
            }
        }

        private static void FastLoginNoCodeFillsQq()
        {
            Reset(Fixture("ol-fastlogin"));
            G.CfgSet("QrPngPath", Path.Combine(G.ScriptDir, "no-such-qrcode.png"));
            var oldOnline = NapCatApi.OnlineOverride;
            var oldQq = NapCatApi.QqNumberOverride;
            NapCatApi.OnlineOverride = (Func<bool>)(() => true);
            NapCatApi.QqNumberOverride = (Func<string>)(() => "100099999");
            try
            {
                WithSync(delegate
                {
                    using (var form = new MainForm(true))
                    {
                        Assert(form.TickNapCatSession(), "无码在线也应发起回填");
                        Assert(form.NapQqFilled, "应回填成功");
                        Assert(G.CfgGet("NapCatQQ") == "100099999", "机器人QQ号应写入内存");
                    }
                });
            }
            finally
            {
                NapCatApi.OnlineOverride = oldOnline;
                NapCatApi.QqNumberOverride = oldQq;
            }
            G.Cfg.Clear(); Util.Init();
            Assert(Util.ReadIni(), "重启应能读回 ini");
            Assert(G.CfgGet("NapCatQQ") == "100099999", "机器人QQ号必须真的落盘");
        }

        private static void StaleCodeNotShown()
        {
            DateTime mt;
            string qr = QrFixture("ol-stale", out mt);
            var oldOnline = NapCatApi.OnlineOverride;
            var oldScanned = NapCatApi.ScannedOverride;
            NapCatApi.OnlineOverride = (Func<bool>)(() => false);
            NapCatApi.ScannedOverride = (Func<bool>)(() => false);
            try
            {
                using (var form = new MainForm(true))
                {
                    form.TickQrPopupCore(qr, mt, false);   // fresh=false：上轮残留的过期码
                    Assert(form.napQrPop == null, "过期旧码不应弹出（扫了也登录不上）");
                }
            }
            finally
            {
                NapCatApi.OnlineOverride = oldOnline;
                NapCatApi.ScannedOverride = oldScanned;
            }
        }

        /// R43（2026-11-22 线上 14:29:55 实测）：NapCat 进程刚起、新码 14:30:00 写入时，
        /// 后台 monitor 缓存最多滞后 5s 仍是"未运行"——旧实现按缓存判死，走 else 把弹窗基线清掉，
        /// 等到下拍标志转真，快速登录多半已成功（CanPromptScan 为假），扫码窗就永远不出现。
        /// 断言的是用户可见规则：缓存说没跑，但进程在 → 必须判活 → 新码必须弹。
        private static void CacheDelayStillAlive()
        {
            DateTime mt;
            string qr = QrFixture("ol-cache-delay", out mt);
            var oldOnline = NapCatApi.OnlineOverride;
            var oldScanned = NapCatApi.ScannedOverride;
            NapCatApi.OnlineOverride = (Func<bool>)(() => false);
            NapCatApi.ScannedOverride = (Func<bool>)(() => false);
            MainForm.ProcessExistsProbe = null;
            try
            {
                // ① 缓存 false + 进程在 = 判活（R43 核心）
                MainForm.ProcessExistsProbe = delegate(string n) { return n == "NapCatWinBootMain"; };
                Assert(MainForm.NapAliveForQr(false), "NapCat 进程在就必须判活，不能只信 monitor 缓存");

                // ② 缓存 false + 进程真没了 = 判死（旧码不误弹的基线不能被破坏）
                MainForm.ProcessExistsProbe = delegate(string n) { return false; };
                Assert(!MainForm.NapAliveForQr(false), "进程确实不在时必须判死（否则漏掉崩溃通知）");

                // ③ 缓存为真时直接判活，不依赖探测
                MainForm.ProcessExistsProbe = delegate(string n) { return false; };
                Assert(MainForm.NapAliveForQr(true), "缓存说在跑就直接判活，无需探测");

                // ④ 端到端：缓存 false + 进程在 + 新码刚写入 → 真实 QrPopup 必须出现
                MainForm.ProcessExistsProbe = delegate(string n) { return n == "NapCatWinBootMain"; };
                using (var form = new MainForm(true))
                {
                    form.TickQrPopupCore(qr, mt, true);
                    Assert(!Closed(form), "NapCat 刚起写出的新码必须弹出扫码窗（14:29 场景）");
                }
            }
            finally
            {
                MainForm.ProcessExistsProbe = null;
                NapCatApi.OnlineOverride = oldOnline;
                NapCatApi.ScannedOverride = oldScanned;
            }
        }

        /// R43 补充：monitor 缓存 5s 才刷新，NapCat 刚被拉起时会出现「缓存 false / 进程 true / 新码刚写」
        /// 的连拍窗口（BotTimer 5s 一拍，窗口内可能连拍两三次）。用户可见规则：
        /// ① 窗口内首拍必须把新码弹出来（否则就是线上 14:29 那次漏弹）；
        /// ② 同一张码在窗口内再拍不得重复建窗/重复弹（一次码只打扰人一次）；
        /// ③ 进程在窗口内又退出时不弹码，交给崩溃通知（不让人扫一张已经作废的码）。
        private static void StartupWindowNoDoublePopup()
        {
            DateTime mt;
            string qr = QrFixture("ol-startup-window", out mt);
            var oldOnline = NapCatApi.OnlineOverride;
            var oldScanned = NapCatApi.ScannedOverride;
            NapCatApi.OnlineOverride = (Func<bool>)(() => false);
            NapCatApi.ScannedOverride = (Func<bool>)(() => false);
            MainForm.ProcessExistsProbe = null;
            try
            {
                MainForm.ProcessExistsProbe = delegate(string n) { return n == "NapCatWinBootMain"; };
                using (var form = new MainForm(true))
                {
                    form.TickQrPopupCore(qr, mt, true);
                    Assert(!Closed(form), "启动窗口内首拍必须把新码弹出来（缓存滞后不能吞码）");
                    var first = form.napQrPop;

                    form.TickQrPopupCore(qr, mt, true);   // 5s 窗口内同一张码再拍一次
                    Assert(first != null && ReferenceEquals(first, form.napQrPop),
                        "同一张码在窗口内连拍不得重复建窗（一次码只弹一次）");
                }

                MainForm.ProcessExistsProbe = delegate(string n) { return false; };
                Assert(!MainForm.QrChangeApplicable(MainForm.NapAliveForQr(false), qr),
                    "进程在窗口内退出时不进弹窗分支（交崩溃通知处理，不弹作废码）");

                MainForm.ProcessExistsProbe = delegate(string n) { return n == "NapCatWinBootMain"; };
                Assert(MainForm.QrChangeApplicable(MainForm.NapAliveForQr(false), qr),
                    "进程回来了就该进弹窗分支（monitor 缓存仍是 false 也不能挡）");
            }
            finally
            {
                MainForm.ProcessExistsProbe = null;
                NapCatApi.OnlineOverride = oldOnline;
                NapCatApi.ScannedOverride = oldScanned;
            }
        }
    }
}
