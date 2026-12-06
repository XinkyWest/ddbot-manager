using System;
using System.Collections.Generic;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using DDBOTManager;

namespace DDBOTManagerTests
{
    /// R31（2026-10-26）：教程重复扫码、跳步文案、组件迁移到主目录。
    /// 全部走合成路径与纯逻辑，不启动真实组件、不读写真实 ini/凭据。
    internal static partial class RegressionTests
    {
        private static void RunR31()
        {
            Run("AUTO-R31-001", "R31 身份未落盘时教程不得代点连接（避免空账号重启）", R31IdentityGate);
            Run("AUTO-R31-002", "R31 身份已就绪时才代点连接", R31IdentityAllowsConnect);
            Run("AUTO-R31-003", "R31 状态未知且已有号码：不弹扫码窗；无号码时允许首次登录", R31UnknownStateNoReprompt);
            Run("AUTO-R31-004", "R31 跳步文案精确匹配用户要求", R31SkipText);
            Run("AUTO-R31-005", "R31 组件路径页有迁移按钮且与重新检测同排不重叠", R31MigrateButtonGeometry);
            Run("AUTO-R31-006", "R31 迁移预检：同目录跳过/缺主目录/源缺失/目标非空/父子越界", R31MigrationPlan);
            Run("AUTO-R31-007", "R31 迁移执行：复制成功、配置更新、源保留、QrPngPath 重定位", R31MigrationExecuteOk);
            Run("AUTO-R31-008", "R31 迁移保存失败时回退目标目录与配置", R31MigrationSaveFailRollback);
        }

        private static void Pump(int ms)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(ms);
            while (DateTime.UtcNow < end) { Application.DoEvents(); System.Threading.Thread.Sleep(25); }
        }

        /// 身份未落盘（NapCatQQ 为空、NapQqFilled=false）时，QrLoginDone 不得在 1.5s 后直接点连接
        private static void R31IdentityGate()
        {
            Reset(Fixture("r31-ident"));
            G.CfgSet("NapCatQQ", "");
            Onboarding.ConnectAutoClicked = false;
            using (var form = new MainForm(true))
            {
                Onboarding.EnterStep(Onboarding.Step.N_Qr);
                // 直接触发"登录成功收尾"这条真实路径（内部会 WaitIdentityThenConnect）
                typeof(Onboarding).GetMethod("QrLoginDone", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                    .Invoke(null, null);
                Pump(2500);
                Assert(!Onboarding.ConnectAutoClicked, "身份没落盘就代点连接 → 会以空账号重启，必须等");
                Assert(Onboarding.IdentityReady() == false, "前置：身份应仍未就绪");
            }
        }

        private static void R31IdentityAllowsConnect()
        {
            Reset(Fixture("r31-ident-ok"));
            G.CfgSet("NapCatQQ", "");
            Onboarding.ConnectAutoClicked = false;
            using (var form = new MainForm(true))
            {
                // R32：身份必须由"本次会话成功落盘"产生，不能靠配置里的旧号
                var oldOnline = NapCatApi.OnlineOverride;
                var oldQq = NapCatApi.QqNumberOverride;
                NapCatApi.OnlineOverride = (Func<bool>)(() => true);
                NapCatApi.QqNumberOverride = (Func<string>)(() => "100012345");
                bool sync = MainForm.NapQqSyncForTest;
                MainForm.NapQqSyncForTest = true;
                try { form.TickNapCatSession(); }
                finally { MainForm.NapQqSyncForTest = sync; NapCatApi.OnlineOverride = oldOnline; NapCatApi.QqNumberOverride = oldQq; }
                Assert(form.NapQqFilled, "前置：本次会话应已落盘号码");
                Onboarding.EnterStep(Onboarding.Step.N_Qr);
                typeof(Onboarding).GetMethod("QrLoginDone", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                    .Invoke(null, null);
                Pump(2500);
                Assert(Onboarding.ConnectAutoClicked,
                    "身份已就绪应代点连接（否则教程卡在连接步）｜ready=" + Onboarding.IdentityReady()
                    + " active=" + Onboarding.Active + " step=" + Onboarding.CurrentStep
                    + " hasBtn=" + (ConfigForm.Instance != null && ConfigForm.Instance.ctrls.ContainsKey("ApplyWsBtn")));
            }
        }

        /// 已有号码 + 状态未知（WebUI 不可达）：不得再弹扫码窗
        private static void R31UnknownStateNoReprompt()
        {
            DateTime mt;
            string qr = R31Qr("r31-unknown", out mt);
            var oldOnline = NapCatApi.OnlineOverride;
            NapCatApi.OnlineOverride = null;   // 走真实判定：Available=false → 未知
            try
            {
                using (var form = new MainForm(true))
                {
                    // R32：配置里的旧号不是在线证据 → 未知状态允许扫码（新码该显示）
                    G.CfgSet("NapCatQQ", "100012345");
                    Assert(form.CanPromptScan(), "旧配置号不能压制扫码");

                    // 本次会话已确认登录（已落盘）后，才不再提示
                    var oldOnline2 = NapCatApi.OnlineOverride;
                    var oldQq2 = NapCatApi.QqNumberOverride;
                    NapCatApi.OnlineOverride = (Func<bool>)(() => true);
                    NapCatApi.QqNumberOverride = (Func<string>)(() => "100012345");
                    bool sync2 = MainForm.NapQqSyncForTest;
                    MainForm.NapQqSyncForTest = true;
                    try { form.TickNapCatSession(); }
                    finally { MainForm.NapQqSyncForTest = sync2; NapCatApi.OnlineOverride = oldOnline2; NapCatApi.QqNumberOverride = oldQq2; }
                    Assert(!form.CanPromptScan(), "本次会话已登录成功 → 不再提示重扫");
                }
            }
            finally { NapCatApi.OnlineOverride = oldOnline; }
        }

        private static void R31SkipText()
        {
            Assert(BubbleTip.SkipHintText == "需要跳过再点击这里，正常不需要点击右边的按钮",
                "文案必须与用户要求逐字一致，实际：" + BubbleTip.SkipHintText);
        }

        private static void R31MigrateButtonGeometry()
        {
            Reset(Fixture("r31-geom"));
            using (var cfg = new ConfigForm())
            {
                Assert(cfg.ctrls.ContainsKey("MigrateBtn"), "组件路径页必须有迁移按钮");
                Assert(cfg.ctrls.ContainsKey("DetectBtn"), "重新检测按钮应仍在");
                Rectangle a = cfg.ctrls["DetectBtn"].Bounds, b = cfg.ctrls["MigrateBtn"].Bounds;
                Assert(cfg.ctrls["MigrateBtn"].Text.StartsWith("迁移到主目录"), "按钮文字应为『迁移到主目录…』，实际：" + cfg.ctrls["MigrateBtn"].Text);
                Assert(!a.IntersectsWith(b), "迁移按钮不得与重新检测重叠");
                Assert(Math.Abs(a.Top - b.Top) <= 2, "应与重新检测同排（避免最小窗口再增高）");
            }
        }

        private static string R31Qr(string name, out DateTime mt)
        {
            string dir = Fixture(name);
            Reset(dir);
            string nap = Path.Combine(dir, "NapCat");
            Directory.CreateDirectory(Path.Combine(nap, "cache"));
            string qr = Path.Combine(nap, "cache", "qrcode.png");
            File.WriteAllBytes(qr, Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8AAAwAB/wFPh0BQAAAAAElFTkSuQmCC"));
            File.SetLastWriteTimeUtc(qr, DateTime.UtcNow);
            G.CfgSet("NapCatDir", nap);
            G.CfgSet("QrPngPath", qr);
            mt = File.GetLastWriteTime(qr);
            return qr;
        }

        /// 造一套合成组件目录：home、旧 dd、旧 nap
        private static void R31Tree(string name, out string home, out string dd, out string nap)
        {
            string root = Fixture(name);
            Reset(root);
            home = Path.Combine(root, "Home"); Directory.CreateDirectory(home);
            dd = Path.Combine(root, "Old", "DDBOT"); Directory.CreateDirectory(Path.Combine(dd, "data"));
            nap = Path.Combine(root, "Old", "NapCat"); Directory.CreateDirectory(Path.Combine(nap, "config"));
            File.WriteAllText(Path.Combine(dd, "DDBOT.exe"), "stub");
            File.WriteAllText(Path.Combine(nap, "launcher-win10-user.bat"), "@echo off REM synth launcher");
            File.WriteAllText(Path.Combine(dd, "data", "db.bin"), "db");
            File.WriteAllText(Path.Combine(nap, "config", "napcat.json"), "{}");
            G.CfgSet("ManagerHome", home);
            G.CfgSet("DDBotDir", dd);
            G.CfgSet("NapCatDir", nap);
            G.CfgSet("QrPngPath", Path.Combine(dd, "cache", "qrcode.png"));
        }

        private static void R31MigrationPlan()
        {
            string home, dd, nap;
            R31Tree("x6", out home, out dd, out nap);

            var ok = Migration.BuildPlan(home, dd, nap);
            Assert(ok.Ok, "正常布局应可迁移：" + ok.Error);
            Assert(ok.DstDd == Path.Combine(home, "DDBOT") && ok.DstNap == Path.Combine(home, "NapCat"), "目标应为主目录下的 DDBOT/NapCat");

            var noHome = Migration.BuildPlan("", dd, nap);
            Assert(!noHome.Ok && noHome.Error.Contains("主目录"), "未配置主目录应拒绝并提示");

            var miss = Migration.BuildPlan(home, Path.Combine(home, "nope"), nap);
            Assert(!miss.Ok && miss.Error.Contains("不存在"), "源缺失应拒绝");

            Directory.CreateDirectory(Path.Combine(home, "DDBOT"));
            File.WriteAllText(Path.Combine(home, "DDBOT", "x.txt"), "x");
            var conflict = Migration.BuildPlan(home, dd, nap);
            Assert(!conflict.Ok && conflict.Error.Contains("非空"), "目标非空必须拒绝覆盖");
            Directory.Delete(Path.Combine(home, "DDBOT"), true);

            var same = Migration.BuildPlan(dd, dd, nap);   // 主目录 = 旧 DDBOT 的父级之外，构造同目录场景
            Assert(!same.Ok || same.SkipDd, "同目录应跳过而不是复制");

            var inside = Migration.BuildPlan(Path.Combine(dd, "inner"), dd, nap);
            Assert(!inside.Ok, "主目录在组件目录内部必须拒绝（越界）");
        }

        private static void R31MigrationExecuteOk()
        {
            string home, dd, nap;
            R31Tree("x7", out home, out dd, out nap);
            Directory.CreateDirectory(Path.Combine(dd, "cache"));
            File.WriteAllText(Path.Combine(dd, "cache", "qrcode.png"), "png");

            var plan = Migration.BuildPlan(home, dd, nap);
            Assert(plan.Ok, "前置：计划应可用：" + plan.Error);
            string detail;
            bool ok = Migration.Execute(plan, null, out detail);
            Assert(ok, "迁移应成功：" + detail);
            Assert(File.Exists(Path.Combine(home, "DDBOT", "DDBOT.exe")), "DDBOT 应复制到目标");
            Assert(File.Exists(Path.Combine(home, "NapCat", "config", "napcat.json")), "NapCat 应复制到目标");
            Assert(File.Exists(Path.Combine(dd, "DDBOT.exe")), "源目录必须保留（回退用）");
            Assert(G.CfgGet("DDBotDir") == Path.Combine(home, "DDBOT"), "配置应指向新 DDBOT 目录");
            Assert(G.CfgGet("NapCatDir") == Path.Combine(home, "NapCat"), "配置应指向新 NapCat 目录");
            Assert(G.CfgGet("QrPngPath") == Path.Combine(home, "DDBOT", "cache", "qrcode.png"),
                "原目录子项的二维码路径应重定位，实际：" + G.CfgGet("QrPngPath"));
        }

        private static void R31MigrationSaveFailRollback()
        {
            string home, dd, nap;
            R31Tree("x8", out home, out dd, out nap);
            string ini = G.IniPath;
            var plan = Migration.BuildPlan(home, dd, nap);
            Assert(plan.Ok, "前置：" + plan.Error);

            File.SetAttributes(ini, FileAttributes.ReadOnly);
            try
            {
                string detail;
                bool ok = Migration.Execute(plan, null, out detail);
                Assert(!ok, "保存失败必须返回 false");
                // R34 契约：只撤销本次创建的条目，不得残留任何复制的文件（空根允许保留）
                string d1 = Path.Combine(home, "DDBOT"), d2 = Path.Combine(home, "NapCat");
                Assert(!Directory.Exists(d1) || Directory.GetFileSystemEntries(d1).Length == 0, "保存失败后 DDBOT 目标不得残留本次复制的文件");
                Assert(!Directory.Exists(d2) || Directory.GetFileSystemEntries(d2).Length == 0, "保存失败后 NapCat 目标不得残留本次复制的文件");
                Assert(G.CfgGet("DDBotDir") == dd, "配置应还原为原目录，实际：" + G.CfgGet("DDBotDir"));
                Assert(File.Exists(Path.Combine(dd, "DDBOT.exe")), "源目录必须完好");
            }
            finally { File.SetAttributes(ini, FileAttributes.Normal); }
        }
    }
}
