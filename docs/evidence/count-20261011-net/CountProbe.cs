using System;
using System.IO;
using DDBOTManager;

// bug95 验证探针：真实 RunCheckUpdate（匿名），输出三下拉最终条目数与显示条数配置。
// 期望：DDBOT = 稳定1+预览1+CI3 = 5；NapCat = 5（按日期最近）；QQ = 5（官方/兼容序）。
public static class CountProbe
{
    public static int Main(string[] args)
    {
        string sandbox = args[0];
        G.ScriptDir = sandbox; Util.Init();
        G.CfgSet("ManagerHome", Path.Combine(sandbox, "home"));
        G.CfgSet("DDBotShowCount", "5");
        G.CfgSet("NapCatShowCount", "5");
        G.CfgSet("QQShowCount", "5");
        var m = typeof(Versions).GetMethod("RunCheckUpdate",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        m.Invoke(null, null);
        lock (G.ResLock)
        {
            var vl = G.PendingVerLists;
            if (vl == null) { Console.WriteLine("NO_DATA (LastApiErr=" + G.LastApiErr + ")"); return 1; }
            Console.WriteLine("DDBOT count=" + vl.Dd.Count);
            foreach (var e in vl.Dd) Console.WriteLine("  " + e.Date + " | " + e.Label.Substring(0, Math.Min(50, e.Label.Length)));
            Console.WriteLine("NapCat count=" + vl.Nap.Count);
            if (vl.Nap.Count > 0) Console.WriteLine("  first=" + vl.Nap[0].Label + "  last=" + vl.Nap[vl.Nap.Count - 1].Label);
            Console.WriteLine("QQ count=" + vl.Qq.Count);
            foreach (var e in vl.Qq) Console.WriteLine("  " + e.Label.Substring(0, Math.Min(50, e.Label.Length)));
            return 0;
        }
    }
}
