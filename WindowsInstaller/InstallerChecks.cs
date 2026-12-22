using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Linq;

internal static class InstallerChecks
{
    private static void Assert(bool ok, string what)
    {
        if (!ok) throw new InvalidOperationException(what);
        Console.WriteLine("PASS " + what);
    }

    private static bool Rejected(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return true; }
        return false;
    }

    [STAThread]
    private static void Main(string[] args)
    {
        string root = AppDomain.CurrentDomain.BaseDirectory;
        var exe = Assembly.LoadFile(args[0]);
        string expected;
        using (var text = new StreamReader(exe.GetManifestResourceStream("digest")))
            expected = text.ReadToEnd().Trim();
        using (var source = File.OpenRead(args[1]))
            Assert(Package.Digest(source) == expected, "installer is bound to requested ZIP");
        using (var broken = new MemoryStream(new byte[] { 1,2,3 }))
            Assert(Rejected(() => Package.Check(broken,expected)), "corrupt embedded ZIP rejected");
        using (var invalid = new MemoryStream())
        {
            using (var zip = new ZipArchive(invalid, ZipArchiveMode.Create,true))
                using (var entry = zip.CreateEntry("../unwanted.dll").Open()) entry.WriteByte(1);
            invalid.Position = 0;
            string digest = Package.Digest(invalid);
            Assert(Rejected(() => Package.Check(invalid,digest)), "out-of-root archive paths rejected");
        }

        string sourceDir = Directory.CreateDirectory(Path.Combine(root,"旧版本")).FullName;
        string target = Path.Combine(root,"新版本");
        string previous = Path.Combine(sourceDir,"LeagueConfig.json");
        File.WriteAllText(previous,"{\"sample\":1}");
        File.WriteAllText(previous+".bak","backup");
        File.WriteAllText(Path.Combine(sourceDir,"LOLPathConfig.json"),"game-location");
        File.WriteAllText(Path.Combine(sourceDir,"unrelated.dll"),"do-not-copy");
        using (Stream input = exe.GetManifestResourceStream("package"))
        {
            Package.Check(input,expected);
            string recovery = Package.Install(input,expected,target,sourceDir);
            Assert(recovery == null && File.ReadAllText(Path.Combine(target,"LeagueConfig.json")) == File.ReadAllText(previous) &&
                File.ReadAllText(Path.Combine(target,"LeagueConfig.json.bak")) == "backup" &&
                File.ReadAllText(Path.Combine(target,"LOLPathConfig.json")) == "game-location" &&
                !File.Exists(Path.Combine(target,"unrelated.dll")), "side-by-side migration preserves old version, imports only settings");
            using (var zip = ZipFile.OpenRead(args[1]))
            {
                foreach (var entry in zip.Entries)
                    using (var original = entry.Open())
                    using (var installed = File.OpenRead(Path.Combine(target,entry.FullName)))
                        if (Package.Digest(original) != Package.Digest(installed)) throw new InvalidDataException(entry.FullName);
                Assert(zip.Entries.Count > 0,"all " + zip.Entries.Count + " installed files match the ZIP");
            }
            Assert(Rejected(() => Package.Install(input,expected,sourceDir,null)) && File.Exists(previous),
                "nonempty unrelated directory refused");
            string data = Path.Combine(target,"private.db");
            File.WriteAllText(data,"preserve");
            File.WriteAllText(Path.Combine(target,"LeagueConfig.json"),"current");
            recovery = Package.Install(input,expected,target,null);
            Assert(recovery != null && File.ReadAllText(Path.Combine(recovery,"private.db")) == "preserve" &&
                File.ReadAllText(Path.Combine(target,"LeagueConfig.json")) == "current" &&
                File.Exists(Path.Combine(target,"移除说明.txt")), "upgrade keeps prior directory and live settings, removal instructions present");
            string fakeDesktop = Directory.CreateDirectory(Path.Combine(root,"fakeDesktop")).FullName;
            string shortcut = Package.CreateShortcut(target,fakeDesktop);
            Assert(File.Exists(shortcut) && Path.GetDirectoryName(shortcut) == fakeDesktop &&
                Directory.GetFiles(fakeDesktop).Length == 1, "shortcut created only in isolated test folder");
        }
        Assert(!File.Exists(Path.Combine(root,"unwanted.dll")) &&
            !Directory.GetDirectories(root,".league-stage-*").Any(), "no escape or abandoned installation stage");
    }
}
