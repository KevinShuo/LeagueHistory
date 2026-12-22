using League.Infrastructure;
using League.Insights;
using System.Diagnostics;
using System.Text;
using System.Security.Cryptography;
using League.Managers;

namespace League.Tests;

internal static class DesktopChecks
{
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }

    internal static void Run()
    {
        using var text = new StringWriter();
        using var listener = new TextWriterTraceListener(text);
        Trace.Listeners.Add(listener);
        try
        {
            try { throw new InvalidOperationException("secret_alias"); }
            catch (Exception failure) { AppEvents.Failed("test.failure", failure); }
        }
        finally { Trace.Listeners.Remove(listener); }
        var report = text.ToString();
        Check(report.Contains("DesktopChecks.Run") && !report.Contains("secret_alias") &&
            !report.Contains("DesktopChecks.cs"), "diagnostic frames without message or source path");
        var dir = Directory.CreateTempSubdirectory("league-desk-");
        try
        {
            var boot = new StartupGuard(dir.FullName);
            Check(!boot.Begin() && !boot.Begin() && boot.Begin(), "two incomplete starts offer recovery");
            boot.Ready();
            Check(!boot.Begin(), "successful startup clears recovery counter");
            var archive = new Archive(dir.FullName);
            var p = new Profile("server/sample","sample");
            archive.Write(p,note:new("sample","n","m","first"));
            archive.Backup(true);
            archive.Write(p,note:new("sample","n","m","second"));
            Check(Archive.CheckFile(dir.FullName,true), "validate archive snapshot");
            Archive.Restore(dir.FullName);
            Check(archive.Load(p.Key).Notes["sample"].Text=="first", "verified snapshot restore");
            Archive.Compact(dir.FullName);
            Check(archive.Load(p.Key).Notes.Count==1, "archive compaction preserves records");
            File.WriteAllText(Path.Combine(dir.FullName,"matches.db"), "invalid");
            Archive.Restore(dir.FullName);
            Check(archive.Load(p.Key).Notes.Count==1, "safe restore recovers damaged primary");
            File.WriteAllText(Path.Combine(dir.FullName,"matches.backup.db"), "invalid");
            try { Archive.Restore(dir.FullName); } catch (InvalidDataException) { }
            Check(!Archive.CheckFile(dir.FullName,true) && archive.Load(p.Key).Notes.Count==1,
                "corrupt backup cannot replace current archive");
            File.WriteAllText(Path.Combine(dir.FullName,"LeagueConfig.json"),"{\"DeepSeekApiKey\":\"secret_alias\"}");
            string health = HealthWindow.Describe(dir.FullName,dir.FullName);
            Check(!health.Contains("secret_alias") && !health.Contains("server/sample") && health.Contains("不可用"),
                "diagnostic summary protects credentials and flags corrupt snapshot");
            using (var window = new HealthWindow(null,dir.FullName))
            {
                window.StartPosition = FormStartPosition.Manual;
                window.Location = new Point(-32000,-32000);
                window.ShowInTaskbar = false;
                window.Show();
                Application.DoEvents();
                Check(window.Visible && !window.Controls.OfType<System.Windows.Forms.Integration.ElementHost>().Any(),
                    "safe mode opens without WPF workspace");
                window.Hide();
            }
            var releases = new ReleaseStore(dir.FullName);
            Check(!releases.Disable(), "rollback skips missing release pointer");
            File.WriteAllText(Path.Combine(dir.FullName,"active-release.json"), "staged");
            Check(releases.Disable() && !File.Exists(Path.Combine(dir.FullName,"active-release.json")) &&
                File.Exists(Path.Combine(dir.FullName,"active-release.json.failed")), "manual rollback preserves disabled pointer");
            var screen = new Rectangle(-1600,0,1600,900);
            var plan = OverlayPlan.Default(0,screen);
            var adjusted = plan.AvoidHud(screen);
            Check(adjusted.Parts.All(t => screen.Contains(t.Rect) && t.Rect.Bottom<=720 && t.Y>=45)
                && plan.Parts[0].Rect != adjusted.Parts[0].Rect, "reserve HUD bands without changing saved layout");
            var gate = new RequestQueue(1);
            gate.WaitAsync(false,default).GetAwaiter().GetResult();
            var older = gate.WaitAsync(false,default);
            using var token = new CancellationTokenSource();
            var cancelled = gate.WaitAsync(true,token.Token);
            token.Cancel();
            var priority = gate.WaitAsync(true,default);
            gate.Release();
            SpinWait.SpinUntil(() => cancelled.IsCompleted && priority.IsCompleted,2000);
            Check(cancelled.IsCanceled && priority.IsCompletedSuccessfully && !older.IsCompleted,"priority queue skips canceled requests");
            gate.Release();
            SpinWait.SpinUntil(() => older.IsCompleted,2000);
            Check(older.IsCompletedSuccessfully, "bulk request resumes after interactive");
            gate.Release();
            gate.WaitAsync(false,default).GetAwaiter().GetResult();
            var bulk = gate.WaitAsync(false,default);
            Task[] flight = Enumerable.Range(0,4).Select(_ => gate.WaitAsync(true,default)).ToArray();
            for(int i=0; i<4; i++) gate.Release();
            Check(bulk.Wait(2000) && !flight[3].IsCompleted, "fair scheduling reserves a turn for pending history");
            gate.Release();
            Check(Task.WaitAll(flight,2000),"interactive requests continue after bulk turn");
            gate.Release();
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var digest = new string('A',64);
            var data = Encoding.ASCII.GetBytes("LeagueHistory-win-x64.zip\n2.3.0\n"+digest);
            var signature = Convert.ToBase64String(key.SignData(data,HashAlgorithmName.SHA256));
            var publisher = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
            Check(Publisher.Verify(publisher,signature,new Version(2,3,0),digest) &&
                !Publisher.Verify(publisher,signature,new Version(2,3,1),digest) &&
                !Publisher.Verify(publisher,signature,new Version(2,3,0),new string('B',64)) &&
                !Publisher.Verify("",signature,new Version(2,3,0),digest), "publisher signature binds artifact version and digest");
        }
        finally { dir.Delete(true); }
    }
}
