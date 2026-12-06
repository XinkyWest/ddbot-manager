using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using DDBOTManager;

namespace DDBOTManagerTests
{
    /// 2026-10-22 返修专项 R12：两个自动拉起开关必须出现在认主完成后的最终指令窗，
    /// 四种组合可切、重开保持、老用户原值不动、落盘失败回滚。
    internal static partial class RegressionTests
    {
        private static void RunAutoPull()
        {
            Run("AUTO-R12-001", "R12 两开关四种组合可切且重开保持", AutoPullFourCombos);
            Run("AUTO-R12-002", "R12 老用户显式开过的值原样保留不被重置", AutoPullKeepsOldUserValue);
            Run("AUTO-R12-003", "R12 落盘失败回滚并返回 false", AutoPullSaveFailureRollback);
            Run("AUTO-R12-004", "R12 两个开关挂在最终指令窗且文本反映真实配置", AutoPullAttachedToFinalWindow);
        }

        private static void AutoPullFourCombos()
        {
            string dir = Fixture("r12-combos");
            Reset(dir);
            Assert(G.CfgGet("DDBotAutoPull") == "0" && G.CfgGet("NapCatAutoRestart") == "0", "前置：新装应两个关");

            string nv;
            Assert(Onboarding.ToggleAutoPull("DDBotAutoPull", out nv) && nv == "1", "DDBOT 关→开");
            Assert(Onboarding.ToggleAutoPull("NapCatAutoRestart", out nv) && nv == "1", "NapCat 关→开");
            Assert(Onboarding.AutoPullStateText("DDBotAutoPull").EndsWith("开"), "两个都开时显示应为开");
            Assert(Onboarding.AutoPullStateText("NapCatAutoRestart").EndsWith("开"), "NapCat 应显示开");

            Assert(Onboarding.ToggleAutoPull("DDBotAutoPull", out nv) && nv == "0", "DDBOT 开→关");
            Assert(Onboarding.AutoPullStateText("DDBotAutoPull").EndsWith("关"), "DDBOT 应显示关");
            Assert(Onboarding.AutoPullStateText("NapCatAutoRestart").EndsWith("开"), "另一项不受影响");

            // 重开：重新从 ini 读回，值必须保持
            G.Cfg.Clear(); Util.Init(); Util.ReadIni();
            Assert(G.CfgGet("DDBotAutoPull") == "0", "重开后 DDBOT 应为关，实际 " + G.CfgGet("DDBotAutoPull"));
            Assert(G.CfgGet("NapCatAutoRestart") == "1", "重开后 NapCat 应为开，实际 " + G.CfgGet("NapCatAutoRestart"));
        }

        private static void AutoPullKeepsOldUserValue()
        {
            string dir = Fixture("r12-olduser");
            Reset(dir);
            G.CfgSet("DDBotAutoPull", "1");
            G.CfgSet("NapCatAutoRestart", "1");
            Assert(Util.SaveCfg(), "前置：老用户配置应可落盘");

            // 只读展示不应改写任何值（旧实现教程里会把 DDBotAutoPull 置 1）
            Assert(Onboarding.AutoPullStateText("DDBotAutoPull").EndsWith("开"), "老用户开着的 DDBOT 应显示开");
            Assert(Onboarding.AutoPullStateText("NapCatAutoRestart").EndsWith("开"), "老用户开着的 NapCat 应显示开");
            Assert(G.CfgGet("DDBotAutoPull") == "1", "展示不得改写 DDBOT 值");
            Assert(G.CfgGet("NapCatAutoRestart") == "1", "展示不得改写 NapCat 值");
        }

        private static void AutoPullSaveFailureRollback()
        {
            string dir = Fixture("r12-savefail");
            Reset(dir);
            G.CfgSet("DDBotAutoPull", "1");
            Assert(Util.SaveCfg(), "前置：应可落盘");

            File.SetAttributes(G.IniPath, FileAttributes.ReadOnly);
            try
            {
                string nv;
                bool ok = Onboarding.ToggleAutoPull("DDBotAutoPull", out nv);
                Assert(!ok, "落盘失败必须返回 false");
                Assert(G.CfgGet("DDBotAutoPull") == "1", "落盘失败必须回滚内存值，实际 " + G.CfgGet("DDBotAutoPull"));
                Assert(nv == "1", "回滚后 out 值应为原值，实际 " + nv);
            }
            finally { File.SetAttributes(G.IniPath, FileAttributes.Normal); }
        }

        private static void AutoPullAttachedToFinalWindow()
        {
            Reset(Fixture("r12-attach"));
            G.CfgSet("DDBotAutoPull", "1");
            G.CfgSet("NapCatAutoRestart", "0");

            using (var d = new Form())
            {
                d.ClientSize = new System.Drawing.Size(520, 320);
                int h0 = d.ClientSize.Height;
                Onboarding.AttachAutoPullSwitches(d);

                Button nap = d.Controls.OfType<Button>().FirstOrDefault(b => b.Name == "NapCatAutoSwitch");
                Button dd = d.Controls.OfType<Button>().FirstOrDefault(b => b.Name == "DDBotAutoSwitch");
                Assert(nap != null, "最终指令窗应挂上 NapCat 自动拉起开关");
                Assert(dd != null, "最终指令窗应挂上 DDBOT 自动拉起开关");
                Assert(d.ClientSize.Height > h0, "挂开关后窗体应加高，避免压住原有按钮");
                Assert(dd.Text.EndsWith("开"), "DDBOT 显示应跟随真实配置（开），实际 " + dd.Text);
                Assert(nap.Text.EndsWith("关"), "NapCat 显示应跟随真实配置（关），实际 " + nap.Text);
            }
        }
    }
}
