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
    }
}
