using System;
using System.IO;
using DDBOTManager;

namespace DDBOTManagerTests
{
    /// 2026-10-23 返修专项（review-r5 第 1 条）：NapCat 进程归属判定。
    /// 旧实现按进程名全局 Kill，两套 NapCat 或用户自用 QQ 会被误杀。
    /// R9 起判定统一走 Util.IsOwnedByDir（目录规范化 + exe 路径/命令行真实脚本引用），
    /// 本组改测统一入口；命令行用例在沙箱造真实脚本文件（判定要求"引用目录下真实存在
    /// 的脚本"，仅字符串提及路径不算归属）。
    internal static partial class RegressionTests
    {
        private static void RunOwnership()
        {
            Run("AUTO-OWN-001", "OWN 只有落在配置目录下的进程才判归属", OwnershipByDir);
            Run("AUTO-OWN-002", "OWN 同前缀兄弟目录不得误判（NapCat vs NapCatBeta）", OwnershipPrefixCollision);
            Run("AUTO-OWN-003", "OWN 无法确认归属时不杀（null/空/其他盘）", OwnershipUnverifiable);
        }

        private static void OwnershipByDir()
        {
            string sep = Path.DirectorySeparatorChar.ToString();
            string baseDir = Fixture("own-by-dir");
            string dir = Path.Combine(baseDir, "NapCat");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "NapCatWinBootMain.exe"), "stub");
            File.WriteAllText(Path.Combine(dir, "launcher.bat"), "@echo off\r\n");
            Assert(Util.IsOwnedByDir(dir, Path.Combine(dir, "NapCatWinBootMain.exe"), null),
                "本目录下的 exe 应判归属");
            Assert(Util.IsOwnedByDir(dir + sep, Path.Combine(dir, "NapCatWinBootMain.exe"), null),
                "配置目录带尾部斜杠也应判归属");
            Assert(Util.IsOwnedByDir(dir, null, "cmd /c " + Path.Combine(dir, "launcher.bat")),
                "命令行引用目录下真实脚本应判归属");
        }

        private static void OwnershipPrefixCollision()
        {
            string sep = Path.DirectorySeparatorChar.ToString();
            string baseDir = Fixture("own-prefix");
            string dir = Path.Combine(baseDir, "NapCat");
            string sibling = Path.Combine(baseDir, "NapCatBeta");
            Directory.CreateDirectory(dir); Directory.CreateDirectory(sibling);
            File.WriteAllText(Path.Combine(dir, "launcher.bat"), "@echo off\r\n");
            File.WriteAllText(Path.Combine(sibling, "launcher.bat"), "@echo off\r\n");
            Assert(!Util.IsOwnedByDir(dir, sibling + sep + "NapCatWinBootMain.exe", null),
                "同前缀兄弟目录的进程不属于本目录，绝不能杀");
            Assert(!Util.IsOwnedByDir(dir, null, sibling + sep + "launcher.bat"),
                "命令行命中同前缀目录也不算归属");
            Assert(Util.IsOwnedByDir(sibling, sibling + sep + "NapCatWinBootMain.exe", null),
                "另一套自己的目录仍应正确识别");
        }

        private static void OwnershipUnverifiable()
        {
            string sep = Path.DirectorySeparatorChar.ToString();
            string baseDir = Fixture("own-unverifiable");
            string dir = Path.Combine(baseDir, "NapCat");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "x.exe"), "stub");
            Assert(!Util.IsOwnedByDir(dir, null, null), "路径与命令行都拿不到 → 不判归属（不杀）");
            Assert(!Util.IsOwnedByDir(dir, "E:" + sep + "Other" + sep + "NapCatWinBootMain.exe", null),
                "其他盘的进程不属于本目录");
            Assert(!Util.IsOwnedByDir("", dir + sep + "x.exe", null), "未配置目录 → 不判归属");
            Assert(!Util.IsOwnedByDir(null, dir + sep + "x.exe", null), "目录为 null → 不判归属");
            Assert(!Util.IsOwnedByDir(dir, dir, null), "路径等于目录本身（不是其下文件）→ 不判归属");
            Assert(!Util.IsOwnedByDir(dir, null, "echo " + dir), "命令行仅提及目录名 → 不判归属");
        }
    }
}
