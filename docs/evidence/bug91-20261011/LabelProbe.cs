using System;
using System.Collections.Generic;
using System.Linq;
using DDBOTManager;

// bug91 验证探针：反射跑真实 RunCheckUpdate（匿名，不读用户 ini），输出新 Label 全文与字符数，
// 验证 3 行容量（wrapW=423px，Consolas 9pt ≈ 每行 ~58 中文字符 → 3 行 ~174）下标题信息量恢复。
public static class LabelProbe
{
    public static int Main(string[] args)
    {
        string sandbox = args[0];
        G.ScriptDir = sandbox; Util.Init();
        G.CfgSet("ManagerHome", System.IO.Path.Combine(sandbox, "home"));
        // 匿名限流 60/时，本轮只跑 1 次（4+ 次调用）
        var m = typeof(Versions).GetMethod("RunCheckUpdate",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        m.Invoke(null, null);
        lock (G.ResLock)
        {
            var vl = G.PendingVerLists;
            if (vl == null) { Console.WriteLine("NO_DATA (LastApiErr=" + G.LastApiErr + ")"); return 1; }
            foreach (var e in vl.Dd)
            {
                Console.WriteLine("[" + e.Date + "] len=" + e.Label.Length + " :: " + e.Label);
            }
        }
        return 0;
    }
}
