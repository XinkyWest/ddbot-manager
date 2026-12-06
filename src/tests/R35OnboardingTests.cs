using System;
using System.Reflection;
using System.Windows.Forms;
using DDBOTManager;

namespace DDBOTManagerTests
{
    /// R35：B 站扫码后的教程顺序（重启 → 手动连接 → 认主）。
    internal static partial class RegressionTests
    {
        private static void RunR35Onboarding()
        {
            Run("AUTO-R35-008", "R35 B站凭据出现后进入扫码后重启阶段，不直接弹认主", R35OwnerPhaseAfterCred);
            Run("AUTO-R35-009", "R35 只有真实连接成功才进入认主", R35ConnectGate);
            Run("AUTO-R35-010", "R35 扫码前重启不算，补重启只发一次", R35PostScanRestartOnce);
            Run("AUTO-R35-011", "R35 同名其他目录/扫码前实例都不算扫码后重启", R35PostScanEvidence);
            Run("AUTO-R35-012", "R35 非再连接阶段调 NotifyConnect 不得推进认主", R35ConnectIgnoredOutsidePhase);
        }

        static object Field(string name)
        {
            return typeof(Onboarding).GetField(name, BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        }

        static void SetField(string name, object v)
        {
            typeof(Onboarding).GetField(name, BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, v);
        }

        static void Poll()
        {
            typeof(Onboarding).GetMethod("PollTick", BindingFlags.NonPublic | BindingFlags.Static,
                null, new Type[] { typeof(object), typeof(EventArgs) }, null).Invoke(null, new object[] { null, null });
        }

        private static void R35OwnerPhaseAfterCred()
        {
            Reset(Fixture("r35-owner"));
            using (var form = new MainForm(true))
            {
                Onboarding.EnterStep(Onboarding.Step.Owner);
                SetField("ownerBiliOk", true);       // 模拟凭据已写入
                Poll();
                Assert((int)Field("ownerPhase") == 1, "凭据出现后应进入扫码后重启阶段，实际 " + Field("ownerPhase"));
                Assert(!(bool)Field("ownerDialogShown"), "不得在重启/连接之前弹认主窗");
            }
        }

        private static void R35ConnectGate()
        {
            Reset(Fixture("r35-connect"));
            using (var form = new MainForm(true))
            {
                Onboarding.EnterStep(Onboarding.Step.Owner);
                SetField("ownerPhase", 2);
                Poll();
                Assert((int)Field("ownerPhase") == 2, "未连接时不得进入认主");
                Assert(!(bool)Field("ownerDialogShown"), "未连接时不得弹认主窗");

                Onboarding.NotifyConnect();           // 真实连接成功回调
                Assert((bool)Field("ownerConnectOk"), "连接成功应记录");
                Poll();
                Assert((int)Field("ownerPhase") == 3, "连接成功后应进入认主阶段，实际 " + Field("ownerPhase"));
            }
        }

        private static void R35PostScanRestartOnce()
        {
            Reset(Fixture("r35-restart"));
            using (var form = new MainForm(true))
            {
                Onboarding.EnterStep(Onboarding.Step.Owner);
                SetField("ownerBiliOk", true);
                SetField("ownerCredAt", DateTime.Now);
                Assert(!Onboarding.PostScanRestartSatisfied(), "前置：没有扫码后新实例时应判未重启");
                Poll();   // 第一次：进入扫码后重启阶段
                Poll();   // 第二次：真正发起补重启
                Assert((bool)Field("ownerPostRestartReq"), "应发起一次补重启");
                Poll();
                Assert((int)Field("ownerPhase") == 1, "重启未完成前仍停留在该阶段");
                Assert((bool)Field("ownerPostRestartReq"), "补重启标记保持，不重复发起");
            }
        }

        private static void R35PostScanEvidence()
        {
            string sep = System.IO.Path.DirectorySeparatorChar.ToString();
            string cfg = "D:" + sep + "A" + sep + "DDBOT";
            string other = "D:" + sep + "B" + sep + "DDBOT";
            DateTime cred = new DateTime(2026, 10, 26, 19, 0, 0);
            Assert(!Onboarding.IsPostScanInstance(cfg, other + sep + "DDBOT.exe", cred.AddSeconds(10), cred),
                "同名但别的目录的实例不算扫码后重启");
            Assert(!Onboarding.IsPostScanInstance(cfg, cfg + sep + "DDBOT.exe", cred.AddSeconds(-2), cred),
                "扫码前 2 秒启动的原实例不算扫码后重启");
            Assert(Onboarding.IsPostScanInstance(cfg, cfg + sep + "DDBOT.exe", cred.AddSeconds(1), cred),
                "本目录且晚于凭据时刻才算");
            Assert(!Onboarding.IsPostScanInstance(cfg, null, cred.AddSeconds(5), cred), "拿不到路径不认");
        }

        private static void R35ConnectIgnoredOutsidePhase()
        {
            Reset(Fixture("r35-ignore"));
            using (var form = new MainForm(true))
            {
                Onboarding.EnterStep(Onboarding.Step.Owner);
                SetField("ownerPhase", 1);
                Onboarding.NotifyConnect();
                Poll();
                Assert((int)Field("ownerPhase") == 1, "非再连接阶段不得推进认主，实际 " + Field("ownerPhase"));
                Assert(!(bool)Field("ownerDialogShown"), "更不得弹认主窗");
            }
        }
    }
}
