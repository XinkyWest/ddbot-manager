using System;
using System.IO;
using DDBOTManager;
public static class VerProbe {
  public static int Main(string[] args) {
    string sandbox = args[0];
    G.ScriptDir = sandbox; Util.Init();
    G.CfgSet("ManagerHome", Path.Combine(sandbox, "home"));
    G.CfgSet("DDBotDir", @"D:\Desktop\DDManager\DDBOT");
    G.CfgSet("NapCatDir", @"D:\Desktop\DDManager\NapCat");
    G.DDBotExe = Util.GetDDBotExe(G.CfgGet("DDBotDir"));
    Util.RefreshVersionTexts();
    Console.WriteLine("DDBotExe=" + G.DDBotExe);
    Console.WriteLine("DDBotVersionText=" + G.DDBotVersionText);
    Console.WriteLine("NapCatVersionText=" + G.NapCatVersionText);
    // 模拟 MonitorLoop 的行拼装
    string ddLine = "[OK] DDBOT (PID 123) " + G.DDBotVersionText;
    string napLine = "[--] NapCat 未运行 v" + G.NapCatVersionText;
    Console.WriteLine("line1=[" + ddLine + "] len=" + ddLine.Length);
    Console.WriteLine("line2=[" + napLine + "] len=" + napLine.Length);
    return 0;
  }
}