using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using DDBOTManager;

namespace DDBOTManagerTests
{
    /// R32（2026-10-26）：针对独立审查六项失败的回归。全部合成路径，不碰真实组件/ini。
    internal static partial class RegressionTests
    {
        private static void RunR32()
        {
            Run("AUTO-R32-001", "R32 预览后目标新出现文件：必须失败且保留该文件", R32TargetAppearedAfterPreview);
            Run("AUTO-R32-002", "R32 两个组件都已在目标位置：Ok 且双 Skip（no-op 合法）", R32SameDirNoop);
            Run("AUTO-R32-003", "R32 NapCat 下的 QrPngPath 与 quickLogin 脚本按新目录重写", R32DescendantPathsAndScript);
            Run("AUTO-R32-004", "R32 旧配置QQ号不能当作身份就绪", R32OldCfgNotIdentity);
            Run("AUTO-R32-005", "R32 教程代次变化后旧等待不得代点连接", R32TutorialGenGuard);
            Run("AUTO-R32-006", "R32 扫码三态：在线/已填/未登录", R32ScanStates);
            Run("AUTO-R32-007", "R32 迁移后目标文件字节一致（哈希校验生效）", R32ByteIntegrity);
            Run("AUTO-R32-008", "R32 跳步长文案真实测量不超过气泡宽度", R32SkipTextGeometry);
        }

        private static void R32Tree(string name, out string home, out string dd, out string nap)
        {
            string root = Fixture(name);
            Reset(root);
            home = Path.Combine(root, "Home"); Directory.CreateDirectory(home);
            dd = Path.Combine(root, "Old", "DDBOT"); Directory.CreateDirectory(Path.Combine(dd, "data"));
            nap = Path.Combine(root, "Old", "NapCat"); Directory.CreateDirectory(Path.Combine(nap, "cache"));
            File.WriteAllText(Path.Combine(dd, "DDBOT.exe"), "stub");
            File.WriteAllText(Path.Combine(nap, "launcher-win10-user.bat"), "@echo off REM synth launcher");
            File.WriteAllText(Path.Combine(dd, "data", "db.bin"), "db-content");
            File.WriteAllText(Path.Combine(nap, "cache", "qrcode.png"), "png");
            G.CfgSet("ManagerHome", home);
            G.CfgSet("DDBotDir", dd);
            G.CfgSet("NapCatDir", nap);
            G.CfgSet("QrPngPath", Path.Combine(nap, "cache", "qrcode.png"));
        }

        private static void R32TargetAppearedAfterPreview()
        {
            string home, dd, nap;
            R32Tree("y1", out home, out dd, out nap);
            var plan = Migration.BuildPlan(home, dd, nap);
            Assert(plan.Ok, "前置：" + plan.Error);

            Directory.CreateDirectory(plan.DstDd);
            string mine = Path.Combine(plan.DstDd, "concurrent-user-file.txt");
            File.WriteAllText(mine, "user");

            string detail;
            bool ok = Migration.Execute(plan, null, out detail);
            Assert(!ok, "确认后目标出现新文件必须失败");
            Assert(File.Exists(mine), "用户新建的文件绝不能被删除");
            Assert(File.ReadAllText(mine) == "user", "文件内容不得被改动");
            Assert(G.CfgGet("DDBotDir") == dd, "失败时配置必须保持原值");
        }

        private static void R32SameDirNoop()
        {
            string root = Fixture("y2"); Reset(root);
            string home = Path.Combine(root, "Home"); Directory.CreateDirectory(home);
            string dd = Path.Combine(home, "DDBOT"); Directory.CreateDirectory(dd);
            string nap = Path.Combine(home, "NapCat"); Directory.CreateDirectory(nap);
            G.CfgSet("ManagerHome", home); G.CfgSet("DDBotDir", dd); G.CfgSet("NapCatDir", nap);

            var plan = Migration.BuildPlan(home, dd, nap);
            Assert(plan.Ok, "两个组件已在主目录下应判 Ok（no-op），实际：" + plan.Error);
            Assert(plan.SkipDd && plan.SkipNap, "应同时 SkipDd 与 SkipNap");
        }

        private static void R32DescendantPathsAndScript()
        {
            string home, dd, nap;
            R32Tree("y3", out home, out dd, out nap);
            File.WriteAllText(Path.Combine(nap, "quickLogin.bat"), "cd /d \"" + nap + "\"\r\nstart \"\" old.exe 0\r\n");
            G.CfgSet("NapCatQQ", "100012345");
            G.CfgSet("QrPngPath", Path.Combine(nap, "cache", "qrcode.png"));

            var plan = Migration.BuildPlan(home, dd, nap);
            Assert(plan.Ok, "前置：" + plan.Error);
            string detail;
            Assert(Migration.Execute(plan, null, out detail), "迁移应成功：" + detail);
            Assert(G.CfgGet("QrPngPath") == Path.Combine(home, "NapCat", "cache", "qrcode.png"),
                "NapCat 下的二维码路径必须重定位，实际：" + G.CfgGet("QrPngPath"));

            string bat = Path.Combine(home, "NapCat", "quickLogin.bat");
            Assert(File.Exists(bat), "目标里应有 quickLogin.bat");
            string text = File.ReadAllText(bat);
            Assert(text.Contains(Path.Combine(home, "NapCat")), "脚本必须指向新目录，实际：" + text.Replace(Environment.NewLine, " | "));
            Assert(!text.Contains(nap), "脚本不得再引用旧目录");
            Assert(text.Contains("100012345"), "脚本应带已保存的机器人QQ号");
        }

        private static void R32OldCfgNotIdentity()
        {
            Reset(Fixture("y4"));
            G.CfgSet("NapCatQQ", "100012345");   // 旧配置里的号
            using (var form = new MainForm(true))
            {
                Assert(!Onboarding.IdentityReady(), "配置里有旧号但本次会话未落盘 → 不得判就绪");
            }
        }

        private static void R32TutorialGenGuard()
        {
            Reset(Fixture("y5"));
            Onboarding.ConnectAutoClicked = false;
            using (var form = new MainForm(true))
            {
                G.CfgSet("NapCatQQ", "");
                Onboarding.EnterStep(Onboarding.Step.N_Qr);
                int gen = Onboarding.TutorialGen;
                Onboarding.WaitIdentityThenConnect(0, gen);
                Onboarding.TutorialGen = gen + 1;      // 模拟退出/重开教程
                Pump(1600);
                Assert(!Onboarding.ConnectAutoClicked, "旧代次的等待不得在新教程里代点连接");
            }
        }

        private static void R32ScanStates()
        {
            Reset(Fixture("y6"));
            var oldOnline = NapCatApi.OnlineOverride;
            var oldScanned = NapCatApi.ScannedOverride;
            try
            {
                using (var form = new MainForm(true))
                {
                    NapCatApi.OnlineOverride = (Func<bool>)(() => true);
                    NapCatApi.ScannedOverride = (Func<bool>)(() => false);
                    Assert(!form.CanPromptScan(), "已在线不得提示扫码");

                    NapCatApi.OnlineOverride = (Func<bool>)(() => false);
                    NapCatApi.ScannedOverride = (Func<bool>)(() => true);
                    Assert(!form.CanPromptScan(), "已扫码待确认不得再提示扫码");

                    NapCatApi.ScannedOverride = (Func<bool>)(() => false);
                    Assert(form.CanPromptScan(), "确实未登录时应允许扫码");
                }
            }
            finally
            {
                NapCatApi.OnlineOverride = oldOnline;
                NapCatApi.ScannedOverride = oldScanned;
            }
        }

        private static void R32ByteIntegrity()
        {
            string home, dd, nap;
            R32Tree("y7", out home, out dd, out nap);
            var plan = Migration.BuildPlan(home, dd, nap);
            Assert(plan.Ok, "前置：" + plan.Error);
            string detail;
            Assert(Migration.Execute(plan, null, out detail), "迁移应成功：" + detail);
            string src = Path.Combine(dd, "data", "db.bin");
            string dst = Path.Combine(home, "DDBOT", "data", "db.bin");
            Assert(File.ReadAllBytes(src).Length == File.ReadAllBytes(dst).Length, "复制后文件长度应一致");
            Assert(File.ReadAllText(src) == File.ReadAllText(dst), "复制后文件内容应逐字节一致");
            Assert(File.Exists(Path.Combine(nap, "cache", "qrcode.png")), "源目录必须保留");
        }

        private static void R32SkipTextGeometry()
        {
            using (var f = new Font("Microsoft YaHei UI", 8.5f))
            {
                Size s = TextRenderer.MeasureText(BubbleTip.SkipHintText, f);
                Assert(s.Width > 0 && s.Width <= 520, "长文案宽度应在气泡可容纳范围（≤520），实际 " + s.Width);
                Assert(BubbleTip.SkipHintText.Length >= 20, "文案应保留完整长句，实际长度 " + BubbleTip.SkipHintText.Length);
            }
        }

    }
}
