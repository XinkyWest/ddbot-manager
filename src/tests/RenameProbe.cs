// R66.1 改名探针：① 反射读 MainForm(uiOnly:true).Text 实测窗体标题；② 调 SelfUpdate.MigrateLegacyName() 做旧名迁移演练。
// 用法：csc /target:exe /r:DDBOTManager.exe /out:RenameProbe.exe tests\RenameProbe.cs
//       在临时目录里放一个假 DDBOTManagerBeta.exe，然后把 RenameProbe.exe 拷进该目录运行。
using System;
using System.IO;
using System.Reflection;

internal static class RenameProbe
{
    [STAThread]
    static int Main()
    {
        int fail = 0;
        Assembly asm = typeof(RenameProbe).Assembly;   // 占位，避免未使用告警
        Assembly target = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "DDBOTManager.exe"));

        // ① 窗体标题实测（uiOnly 分支不建中继/定时器，不显示窗口）
        try
        {
            Type mf = target.GetType("DDBOTManager.MainForm", true);
            object form = Activator.CreateInstance(mf,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                null, new object[] { true, false }, null);
            string text = (string)mf.GetProperty("Text").GetValue(form, null);
            Console.WriteLine("TITLE=[" + text + "]");
            if (text != "DDBOT 管理器") { Console.WriteLine("TITLE_FAIL 期望「DDBOT 管理器」"); fail++; }
            if (text.IndexOf("Beta", StringComparison.OrdinalIgnoreCase) >= 0) { Console.WriteLine("TITLE_FAIL 仍含 Beta"); fail++; }
            IDisposable d = form as IDisposable; if (d != null) d.Dispose();
        }
        catch (Exception ex) { Console.WriteLine("TITLE_EX " + ex.GetBaseException().Message); fail++; }

        // ② 旧名迁移演练
        try
        {
            Type su = target.GetType("DDBOTManager.SelfUpdate", true);
            MethodInfo mi = su.GetMethod("MigrateLegacyName", BindingFlags.Static | BindingFlags.Public);
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            string legacy = Path.Combine(dir, "DDBOTManagerBeta.exe");
            Console.WriteLine("BEFORE legacy_exists=" + File.Exists(legacy));
            object r = mi.Invoke(null, null);
            string ret = r as string ?? "";
            Console.WriteLine("RET=[" + ret + "]");
            Console.WriteLine("AFTER legacy_exists=" + File.Exists(legacy) + " prev_exists=" + (ret != "" && File.Exists(ret)));
            if (File.Exists(legacy)) { Console.WriteLine("MIGRATE_FAIL 旧文件仍在"); fail++; }
            if (ret == "" || !File.Exists(ret)) { Console.WriteLine("MIGRATE_FAIL 没有 _prev 备份"); fail++; }
            else Console.WriteLine("PREV_NAME=" + Path.GetFileName(ret));
        }
        catch (Exception ex) { Console.WriteLine("MIGRATE_EX " + ex.GetBaseException().Message); fail++; }

        // ③ 替换脚本生成（抑制真实启动）：验证 ps1 里含「旧名→_prev」这一跳
        try
        {
            Type g = target.GetType("DDBOTManager.G", true);
            FieldInfo sup = g.GetField("SuppressProcessLaunch", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (sup != null) sup.SetValue(null, true);
            Type su2 = target.GetType("DDBOTManager.SelfUpdate", true);
            MethodInfo lu = su2.GetMethod("LaunchUpdater", BindingFlags.Static | BindingFlags.Public);
            string newExe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "DDBOTManager.new.exe");
            File.WriteAllText(newExe, "NEW-DUMMY");
            object ok = lu.Invoke(null, new object[] { newExe });
            string ps1 = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selfupdate_apply.ps1");
            Console.WriteLine("LAUNCH_RET=" + ok + " ps1_exists=" + File.Exists(ps1));
            if (!File.Exists(ps1)) { Console.WriteLine("PS1_FAIL 脚本未生成"); fail++; }
            else
            {
                string body = File.ReadAllText(ps1);
                bool hasLegacy = body.IndexOf("'DDBOTManagerBeta.exe'", StringComparison.Ordinal) >= 0;
                bool hasPrev = body.IndexOf("_prev-", StringComparison.Ordinal) >= 0;
                Console.WriteLine("PS1_LEGACY_JUMP=" + hasLegacy + " PS1_PREV_RENAME=" + hasPrev);
                if (!hasLegacy || !hasPrev) { Console.WriteLine("PS1_FAIL 缺旧名迁移"); fail++; }
                File.Copy(ps1, Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selfupdate_apply.generated.txt"), true);
            }
        }
        catch (Exception ex) { Console.WriteLine("PS1_EX " + ex.GetBaseException().Message); fail++; }

        Console.WriteLine("FAILS=" + fail);
        return fail == 0 ? 0 : 1;
    }
}
