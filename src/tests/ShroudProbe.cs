// ShroudProbe.cs — 常驻回归资产：用**真实生产 exe** 的 Onboarding.ShroudForm 验证分层遮罩
// 点击穿透（反射实例化：WFP 命中 / 屏幕像素 / 鼠标注入点击 6 项断言）。
// 用法：cmd /c ShroudProbeBuild.bat 编译 → 运行（默认被测 ..\DDBOTManagerBeta.exe，
// 或传参指定其它 exe 如正式版 DDBOTManager.exe）。改动遮罩/气泡相关代码后必跑。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ShroudRealProbe
{
    public static class Probe
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc, int x, int y);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

        static int clicks = 0;

        [STAThread]
        static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }
            int fails = 0;
            string exe = args.Length > 0 ? args[0] : System.IO.Path.GetFullPath(
                System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..\\DDBOTManagerBeta.exe"));
            Console.WriteLine("加载生产 exe: " + exe);
            Assembly asm = Assembly.LoadFrom(exe);
            Type shroudType = asm.GetType("DDBOTManager.Onboarding+ShroudForm", true);
            Console.WriteLine("找到类型: " + shroudType.FullName);

            // owner：纯白背景窗口（像素断言基准）+ 目标按钮
            Form owner = new Form();
            owner.Text = "PROBE-OWNER";
            owner.ClientSize = new Size(600, 400);
            owner.StartPosition = FormStartPosition.Manual;
            owner.Location = new Point(300, 200);
            owner.BackColor = Color.White;
            owner.TopMost = true;
            Button target = new Button();
            target.Text = "TARGET";
            target.Size = new Size(150, 30);
            target.Location = new Point(100, 150);
            target.Click += delegate { clicks++; };
            owner.Controls.Add(target);
            owner.Show();
            Application.DoEvents();
            System.Threading.Thread.Sleep(400);
            Application.DoEvents();

            // 生产 ShroudForm（反射实例化；模拟 UpdateShroud 的 Show → Sync 顺序）
            Form shroud = (Form)Activator.CreateInstance(shroudType, true);
            shroud.TopMost = true;
            shroud.Show();
            Application.DoEvents();

            Rectangle btnRect = target.RectangleToScreen(target.ClientRectangle);
            Point dummyTL = owner.PointToScreen(new Point(50, 60));
            Rectangle dummyRect = new Rectangle(dummyTL.X, dummyTL.Y, 80, 40);   // 空白背景上的假洞
            List<Rectangle> holes = new List<Rectangle>();
            holes.Add(btnRect);
            holes.Add(dummyRect);
            MethodInfo sync = shroudType.GetMethod("Sync",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            sync.Invoke(shroud, new object[] { owner, holes });
            System.Threading.Thread.Sleep(400);
            Application.DoEvents();

            Point holeC = new Point(btnRect.Left + btnRect.Width / 2, btnRect.Top + btnRect.Height / 2);
            Point dummyC = new Point(dummyRect.Left + dummyRect.Width / 2, dummyRect.Top + dummyRect.Height / 2);
            Point maskPt = owner.PointToScreen(new Point(30, 300));   // 遮罩区（远离一切洞）

            // ---- 断言 1/2：WindowFromPoint 命中 ----
            IntPtr h1 = WindowFromPoint(new POINT { X = holeC.X, Y = holeC.Y });
            bool ok1 = h1 == target.Handle;
            Console.WriteLine("WFP[hole]   -> " + Desc(h1, shroud, target) + (ok1 ? "  OK" : "  FAIL"));
            if (!ok1) fails++;

            IntPtr h2 = WindowFromPoint(new POINT { X = maskPt.X, Y = maskPt.Y });
            bool ok2 = h2 == shroud.Handle;
            Console.WriteLine("WFP[mask]   -> " + Desc(h2, shroud, target) + (ok2 ? "  OK" : "  FAIL"));
            if (!ok2) fails++;

            // ---- 断言 3/4：屏幕像素（洞=白背景原样 255；遮罩=45α黑 → ≈210）----
            IntPtr dc = GetDC(IntPtr.Zero);
            uint pxHole = GetPixel(dc, dummyC.X, dummyC.Y);
            uint pxMask = GetPixel(dc, maskPt.X, maskPt.Y);
            ReleaseDC(IntPtr.Zero, dc);
            int rHole = (int)(pxHole & 0xFF), rMask = (int)(pxMask & 0xFF);
            bool ok3 = Math.Abs(rHole - 255) <= 6;
            bool ok4 = Math.Abs(rMask - 210) <= 14;
            Console.WriteLine("PIX[hole]   -> " + rHole + (ok3 ? "  OK(白原样)" : "  FAIL(期望≈255)"));
            if (!ok3) fails++;
            Console.WriteLine("PIX[mask]   -> " + rMask + (ok4 ? "  OK(≈210)" : "  FAIL(期望≈210)"));
            if (!ok4) fails++;

            // ---- 断言 5/6：真实鼠标点击（注入）----
            Click(holeC.X, holeC.Y);
            bool ok5 = clicks == 1;
            Console.WriteLine("CLICK[hole] -> clicks=" + clicks + (ok5 ? "  OK(穿透命中按钮)" : "  FAIL"));
            if (!ok5) fails++;
            Click(maskPt.X, maskPt.Y);
            bool ok6 = clicks == 1;
            Console.WriteLine("CLICK[mask] -> clicks=" + clicks + (ok6 ? "  OK(遮罩吞掉)" : "  FAIL(被穿透)"));
            if (!ok6) fails++;

            Console.WriteLine(fails == 0 ? "RESULT: ALL PASS" : "RESULT: FAIL x" + fails);
            Environment.Exit(fails == 0 ? 0 : 1);
        }

        static string Desc(IntPtr h, Form shroud, Control target)
        {
            if (h == shroud.Handle) return "SHROUD";
            if (h == target.Handle) return "TARGET";
            Control c = Control.FromHandle(h);
            return c == null ? ("OTHER(" + h + ")") : ("OTHER:" + c.GetType().Name + " '" + c.Text + "'");
        }

        static void Click(int x, int y)
        {
            SetCursorPos(x, y);
            System.Threading.Thread.Sleep(60);
            mouse_event(0x02, 0, 0, 0, UIntPtr.Zero);
            System.Threading.Thread.Sleep(30);
            mouse_event(0x04, 0, 0, 0, UIntPtr.Zero);
            System.Threading.Thread.Sleep(150);
            Application.DoEvents();
        }
    }
}
