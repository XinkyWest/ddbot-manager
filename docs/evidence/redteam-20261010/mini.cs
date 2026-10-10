using System;
using System.IO;
using System.Threading;
using DDBOTManager;
static class Mini {
  static int Main(string[] a) {
    string root = Path.GetFullPath(a[0]);
    Directory.CreateDirectory(root);
    G.ScriptDir = root; Util.Init();
    G.LogFilePath = Path.Combine(root, "mini-log.txt");
    int win = 0, lose = 0;
    using (ManualResetEvent barrier = new ManualResetEvent(false)) {
      Thread t1 = new Thread(delegate() { barrier.WaitOne(); if (G.BeginInstallJob("DDBOT")) Interlocked.Increment(ref win); else Interlocked.Increment(ref lose); });
      Thread t2 = new Thread(delegate() { barrier.WaitOne(); if (G.BeginInstallJob("DDBOT")) Interlocked.Increment(ref win); else Interlocked.Increment(ref lose); });
      t1.Start(); t2.Start(); barrier.Set(); t1.Join(); t2.Join();
    }
    Console.WriteLine("R4.1 win=" + win + " lose=" + lose);
    G.FinishInstallJob("DDBOT"); G.ApplyFinishedInstallJobs();
    bool first = G.BeginInstallJob("DDBOT"); G.DlCancel = true;
    bool second = G.BeginInstallJob("NAPCAT");
    Console.WriteLine("R4.2 first=" + first + " second=" + second + " logHasReject=" + Array.Exists(G.DrainLog(), l => l.Contains("正在停止现有下载")));
    G.FinishInstallJob("DDBOT"); G.ApplyFinishedInstallJobs();
    bool after = G.BeginInstallJob("NAPCAT");
    Console.WriteLine("R4.2b after=" + after + " DlCancel=" + G.DlCancel);
    G.FinishInstallJob("NAPCAT"); G.ApplyFinishedInstallJobs();
    Thread[] th = new Thread[8];
    using (ManualResetEvent go = new ManualResetEvent(false)) {
      for (int i = 0; i < 8; i++) {
        th[i] = new Thread(delegate() { go.WaitOne(); for (int j = 0; j < 1250; j++) { Interlocked.Increment(ref G.DlActive); Interlocked.Decrement(ref G.DlActive); } });
        th[i].Start();
      }
      go.Set(); foreach (Thread t in th) t.Join();
    }
    Console.WriteLine("R4.3 DlActive=" + G.DlActive);
    return 0;
  }
}
