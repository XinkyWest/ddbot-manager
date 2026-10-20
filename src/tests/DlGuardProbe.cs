// DlGuardProbe.cs -- 常驻回归资产（2026-10-16）：下载空响应守卫 + 教程失败不推进。
// ① FastDownload PK 魔数守卫：本地 HttpListener 回 200 + HTML 质询页（复刻 gh-proxy.net
//   对 NapCat 直链返回 553 字节 <html> 的实测）→ 必须抛"不是有效的 zip"而不是存盘成功
// ② 空体守卫：200 + 0 字节 → 必须抛"下载内容为空"
// ③ 教程通道②：反射驱动 Onboarding 状态机——安装任务消失且带失败标记 → 不得推进
// 用法：编译见 DlGuardBuild.bat；DlGuardProbe.exe <beta.exe路径>
using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;

namespace DlGuardProbe
{
    public static class Probe
    {
        static int fails = 0;
        static void Check(string name, bool ok, string detail)
        {
            Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (ok ? "" : "  <- " + detail));
            if (!ok) fails++;
        }

        [STAThread]
        static void Main(string[] args)
        {
            string exe = args.Length > 0 ? args[0] :
                Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..\\DDBOTManagerBeta.exe"));
            Assembly asm = Assembly.LoadFrom(exe);
            Type net = asm.GetType("DDBOTManager.Net", true);
            Type onb = asm.GetType("DDBOTManager.Onboarding", true);
            Type g = asm.GetType("DDBOTManager.G", true);

            // ---- ①/② FastDownload 守卫（本地假服务器，无外网依赖） ----
            string http = "http://127.0.0.1:8791/";
            using (var lst = new HttpListener())
            {
                lst.Prefixes.Add(http);
                lst.Start();
                var srvThread = new Thread(delegate()
                {
                    int n = 0;
                    while (lst.IsListening)
                    {
                        try
                        {
                            HttpListenerContext c = lst.GetContext();
                            string body = (n++ % 2 == 0)
                                ? "<html><head><title>Loading...</title></head><body><script>window.location.replace('https://x');</script>"
                                : "";
                            byte[] b = Encoding.UTF8.GetBytes(body);
                            c.Response.ContentType = "text/html";
                            c.Response.ContentLength64 = b.Length;   // 长度诚实——旧代码在 total==read 时放行
                            c.Response.OutputStream.Write(b, 0, b.Length);
                            c.Response.OutputStream.Close();
                        }
                        catch { break; }
                    }
                });
                srvThread.IsBackground = true; srvThread.Start();

                // FastDownload 是 internal static —— 反射调用
                MethodInfo fast = net.GetMethod("FastDownload", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
                if (fast == null) { Console.WriteLine("FAIL 找不到 FastDownload 方法"); Environment.Exit(1); }
                string destHtml = Path.Combine(Path.GetTempPath(), "dlguard_html.zip");
                string destEmpty = Path.Combine(Path.GetTempPath(), "dlguard_empty.zip");
                try { File.Delete(destHtml); } catch { }
                try { File.Delete(destEmpty); } catch { }

                // ① HTML 假 zip（奇数次请求）
                Exception err1 = InvokeFast(fast, http, destHtml);
                Check("PK守卫-HTML假zip被拦", err1 != null && err1.Message.Contains("不是有效的 zip"),
                    err1 == null ? "未抛异常（守卫缺失）" : (err1.Message + (File.Exists(destHtml) ? " 且缓存被写盘" : "")));
                Check("PK守卫-失败不落盘", !File.Exists(destHtml), "dest 不应存在（.part 已清）");

                // ② 空体（偶数次请求）
                Exception err2 = InvokeFast(fast, http, destEmpty);
                Check("空响应守卫-0字节被拦", err2 != null && (err2.Message.Contains("为空") || err2.Message.Contains("不是有效的 zip")),
                    err2 == null ? "未抛异常" : err2.Message);
                try { File.Delete(destHtml); } catch { }
                try { File.Delete(destEmpty); } catch { }
                try { lst.Stop(); } catch { }
            }

            // ---- ③ 教程通道②失败不推进（反射驱动，纯逻辑不弹 UI） ----
            Type stepT = onb.GetNestedType("Step", BindingFlags.NonPublic);
            if (stepT == null) { Console.WriteLine("FAIL 反射：找不到 Onboarding.Step"); Environment.Exit(1); }
            Func<string, FieldInfo> fld = delegate(string n)
            {
                FieldInfo f = onb.GetField(n, BindingFlags.NonPublic | BindingFlags.Static);
                if (f == null) { Console.WriteLine("FAIL 反射：找不到字段 " + n); Environment.Exit(1); }
                return f;
            };
            MethodInfo markM = g.GetMethod("MarkInstallResult", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
            if (markM == null) { Console.WriteLine("FAIL 反射：找不到 G.MarkInstallResult"); Environment.Exit(1); }
            object nInstallNap = Enum.Parse(stepT, "N_InstallNap");
            object nQr = Enum.Parse(stepT, "N_Qr");
            FieldInfo stepF = fld("step"), snapF = fld("snapNapVer"), seenF = fld("napJobSeen");
            CallCfg(g, "CfgSet", "NapCatVersion", "v0.0.0");
            stepF.SetValue(null, nInstallNap);
            snapF.SetValue(null, "v0.0.0");
            seenF.SetValue(null, true);
            markM.Invoke(null, new object[] { "NapCat", "测试：压缩包损坏" });
            // 跑一轮 poll tick（PollTick(object,EventArgs) private static）
            MethodInfo tick = onb.GetMethod("PollTick", BindingFlags.NonPublic | BindingFlags.Static, null,
                new Type[] { typeof(object), typeof(EventArgs) }, null);
            if (tick == null) { Console.WriteLine("FAIL 找不到 PollTick 方法"); Environment.Exit(1); }
            try { tick.Invoke(null, new object[] { null, null }); }   // 🔴 static 两参方法必须传参数数组（null=零参 → 参数计数不匹配）
            catch (Exception ex)
            {
                Exception r = ex.InnerException ?? ex;
                Console.WriteLine("  (PollTick 异常: " + r.GetType().Name + ": " + r.Message + " —— 无 UI 环境可接受，继续读状态)");
            }
            object stepNow = stepF.GetValue(null);
            Check("通道②-失败不推进", Equals(stepNow, nInstallNap),
                "step=" + stepNow + "（推进到了 " + stepNow + "）");
            // 成功路径：无失败标记 → 推进 N_Qr
            stepF.SetValue(null, nInstallNap);
            seenF.SetValue(null, true);
            snapF.SetValue(null, "v0.0.0");
            CallCfg(g, "CfgSet", "NapCatVersion", "v4.18.38");   // 通道①命中直接推进
            // 🔴 预置说明框已弹标记——新 N_Qr 的 GuideNapQr 会弹模态框，探针进程无人点会永久挂起
            FieldInfo guideF = onb.GetField("napQrGuideShown", BindingFlags.NonPublic | BindingFlags.Static);
            if (guideF != null) guideF.SetValue(null, true);
            try { tick.Invoke(null, new object[] { null, null }); } catch { }
            stepNow = stepF.GetValue(null);
            Check("通道①-成功推进N_Qr", Equals(stepNow, nQr), "step=" + stepNow);

            Console.WriteLine(fails == 0 ? "RESULT: ALL PASS" : "RESULT: FAIL x" + fails);
            Environment.Exit(fails == 0 ? 0 : 1);
        }

        static Exception InvokeFast(MethodInfo fast, string url, string dest)
        {
            try
            {
                fast.Invoke(null, new object[] { url, dest, "", null, null, (Action<string>)(m => { }), "" });
                return null;
            }
            catch (Exception ex) { return ex.InnerException ?? ex; }
        }

        static void SetStatic(Type t, string name, object val)
        {
            FieldInfo f = t.GetField(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
            if (f != null) f.SetValue(null, val);
        }
        static void CallCfg(Type g, string name, string k, string v)
        {
            g.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static)
                .Invoke(null, new object[] { k, v });
        }
    }
}
