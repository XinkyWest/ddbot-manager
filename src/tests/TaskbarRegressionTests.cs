using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using DDBOTManager;

namespace DDBOTManagerTests
{
    internal static partial class RegressionTests
    {
        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegisterWindowMessage(string name);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetCurrentProcessExplicitAppUserModelID(
            [MarshalAs(UnmanagedType.LPWStr)] out string appId);

        private static void RunTaskbarTests()
        {
            Run("AUTO-TASKBAR-001", "独立任务栏身份且重复实例消息能唤醒隐藏主窗", TaskbarIdentityAndWake);
            Run("AUTO-TASKBAR-002", "Explorer 重建消息后托盘以当前形象恢复", TaskbarRecreatedRestoresTray);
            Run("AUTO-AVATAR-002", "切换形象一秒内同步窗口和托盘图标", AvatarIconsFollowSelection);
        }

        private static void TaskbarIdentityAndWake()
        {
            Program.ApplyTaskbarIdentity();
            string actual;
            int hr = GetCurrentProcessExplicitAppUserModelID(out actual);
            Assert(hr >= 0 && actual == Program.TaskbarAppUserModelId,
                "管理器必须有独立 AppUserModelID，不能与命令提示符共用任务栏分组");

            PrepareUi("taskbar-wake");
            using (var form = new MainForm(true))
            {
                form.ShowInTaskbar = false;
                IntPtr handle = form.Handle;
                form.Hide();
                Assert(!form.Visible, "用例起点必须是隐藏主窗");
                Assert(PostMessage(handle, MainForm.ShowWindowMessage, IntPtr.Zero, IntPtr.Zero),
                    "重复实例消息必须投递成功");
                Assert(PumpUntil(() => form.Visible, 2000), "重复实例启动后已有主窗应自动显示");
                Assert(form.WindowState == FormWindowState.Normal, "唤醒后主窗应处于正常状态");
                form.Hide();
            }
            G.UiForm = null;
        }

        private static void TaskbarRecreatedRestoresTray()
        {
            PrepareUi("taskbar-recreated");
            using (var form = new MainForm(true, true))
            {
                IntPtr before = form.CurrentTrayIcon == null ? IntPtr.Zero : form.CurrentTrayIcon.Handle;
                Assert(form.TrayVisible && before != IntPtr.Zero, "初始托盘图标必须可见");
                int message = RegisterWindowMessage("TaskbarCreated");
                Assert(message != 0 && PostMessage(form.Handle, message, IntPtr.Zero, IntPtr.Zero),
                    "Explorer 重建消息必须投递成功");
                Assert(PumpUntil(() => form.TrayVisible && form.CurrentTrayIcon != null &&
                    form.CurrentTrayIcon.Handle != before, 2000), "Explorer 重建后托盘应重新出现");
            }
            G.UiForm = null;
        }

        private static void AvatarIconsFollowSelection()
        {
            PrepareUi("avatar-icons");
            using (var form = new MainForm(true, true))
            {
                var button = UiTree(form).OfType<Button>().Single(c => c.Name == "ChangeAvatar");
                var menu = button.ContextMenuStrip;
                IntPtr previousWindow = form.Icon == null ? IntPtr.Zero : form.Icon.Handle;
                IntPtr previousTray = form.CurrentTrayIcon == null ? IntPtr.Zero : form.CurrentTrayIcon.Handle;
                for (int index = 0; index < 2; index++)
                {
                    var item = (ToolStripMenuItem)menu.Items[index == 0 ? 1 : 3];
                    Stopwatch timer = Stopwatch.StartNew();
                    item.PerformClick();
                    timer.Stop();
                    Assert(timer.Elapsed < TimeSpan.FromSeconds(1), "切换窗口/托盘图标必须在一秒内完成");
                    Assert(form.Icon != null && form.Icon.Handle != previousWindow, "窗口图标应跟随当前形象");
                    Assert(form.TrayVisible && form.CurrentTrayIcon != null &&
                        form.CurrentTrayIcon.Handle != previousTray, "托盘图标应跟随当前形象");
                    previousWindow = form.Icon.Handle;
                    previousTray = form.CurrentTrayIcon.Handle;
                }
                Assert(G.CfgGet("AvatarStyle") == "06-night", "最后选择的形象应落盘");
            }
            G.UiForm = null;
        }
    }
}
