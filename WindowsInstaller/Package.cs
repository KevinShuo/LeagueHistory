using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

// Shared by the per-user WinForms installer and its isolated, offline checks.
// Compatible with the C# compiler supplied with .NET Framework on Windows.
internal static class Package
{
    private const long Limit = 512L * 1024 * 1024;
    private static readonly string[] Config = { "LeagueConfig.json", "LeagueConfig.json.bak", "LOLPathConfig.json" };
    private static readonly string[] Required = { "League.exe", "League.dll", "League.deps.json",
        "League.runtimeconfig.json", "coreclr.dll", "hostfxr.dll", "e_sqlite3.dll", "PresentationFramework.dll" };
    private static readonly Regex Allowed = new Regex(
        @"\A(League\.exe|createdump\.exe|League\.(deps|runtimeconfig)\.json|[a-z0-9][a-z0-9_.-]*\.dll|[a-z-]+/[a-z0-9][a-z0-9_.-]*\.resources\.dll|runtimes/win-x64/native/WebView2Loader\.dll)\z",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    internal static string Digest(Stream input)
    {
        using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(input)).Replace("-","");
    }

    internal static void Check(Stream source, string expected)
    {
        source.Position = 0;
        if (!String.Equals(Digest(source),expected,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("内置程序包校验失败，请重新获取安装器。");
        source.Position = 0;
        using (var zip = new ZipArchive(source,ZipArchiveMode.Read,true))
        {
            long size = 0;
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in zip.Entries)
            {
                if (!Allowed.IsMatch(e.FullName) || !paths.Add(e.FullName) || paths.Count > 1000 ||
                    e.Length <= 0 || e.Length > Limit - size || e.FullName.StartsWith("League.Tests",StringComparison.OrdinalIgnoreCase) ||
                    Regex.IsMatch(e.FullName,@"(^|/)(con|prn|aux|nul|com[0-9]|lpt[0-9])\.",RegexOptions.IgnoreCase))
                    throw new InvalidDataException("程序包文件清单异常。");
                size += e.Length;
            }
            if (!Required.All(paths.Contains)) throw new InvalidDataException("安装器缺少必要的 Windows 运行文件。");
        }
    }

    private static string DirectoryPath(string value)
    {
        if (String.IsNullOrWhiteSpace(value) || !Regex.IsMatch(value,@"\A[a-zA-Z]:[\\/]"))
            throw new InvalidDataException("请选择本地磁盘的完整目录。");
        string path = Path.GetFullPath(value).TrimEnd('\\');
        if (path.Length < 4 || path.Length > 148 || File.Exists(path))
            throw new InvalidDataException("请使用长度不超过 148 个字符的独立目录，不能使用磁盘根目录。");
        for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
        {
            if (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("请选择不含符号链接或目录联接的本地目录。");
        }
        return path;
    }

    internal static bool IsUpgrade(string directory)
    {
        string path = DirectoryPath(directory);
        string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LeagueHistory");
        if ((path+"\\").StartsWith(data+"\\",StringComparison.OrdinalIgnoreCase) ||
            (data+"\\").StartsWith(path+"\\",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请选择与本地档案分开的程序目录。");
        if (!Directory.Exists(path) || !Directory.EnumerateFileSystemEntries(path).Any()) return false;
        if (!Required.Take(4).All(f => File.Exists(Path.Combine(path,f))) ||
            File.Exists(Path.Combine(path,"matches.db")) ||
            AppDomain.CurrentDomain.BaseDirectory.StartsWith(path+"\\",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("目录已有其他内容，请选择空目录或程序专用的旧版目录。");
        return true;
    }

    private static void Extract(Stream source, string stage)
    {
        source.Position = 0;
        using (var zip = new ZipArchive(source,ZipArchiveMode.Read,true))
        {
            foreach (var entry in zip.Entries)
            {
                string path = Path.Combine(stage,entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var input = entry.Open())
                using (var output = new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    var buffer = new byte[81920];
                    int count;
                    while ((count = input.Read(buffer,0,buffer.Length)) > 0)
                    {
                        if (output.Position + count > entry.Length) throw new InvalidDataException("程序文件长度异常。");
                        output.Write(buffer,0,count);
                    }
                    if (output.Length != entry.Length) throw new InvalidDataException("解压不完整。");
                }
            }
        }
    }

    private static void Settings(string oldPath, string stage)
    {
        if (String.IsNullOrWhiteSpace(oldPath)) return;
        string origin = DirectoryPath(oldPath);
        bool found = false;
        foreach (string name in Config)
        {
            string file = Path.Combine(origin,name);
            if (!File.Exists(file)) continue;
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("旧配置包含链接，请确认来源。");
            File.Copy(file,Path.Combine(stage,name),false);
            found = true;
        }
        if (!found) throw new InvalidDataException("所选旧版目录没有可迁移的配置，请重新选择或清空来源。");
    }

    internal static string Install(Stream source, string expected, string directory, string oldPath)
    {
        Check(source,expected);
        string target = DirectoryPath(directory);
        bool update = IsUpgrade(target);
        if (update && !String.IsNullOrWhiteSpace(oldPath))
            throw new InvalidDataException("原目录升级会自动保留原配置，请清空其他配置来源。");
        string parent = Path.GetDirectoryName(target);
        string token = Guid.NewGuid().ToString("N");
        string stage = Path.Combine(parent,".league-stage-" + token);
        string backup = Path.Combine(parent,"LeagueHistory-previous-" + token.Substring(0,10));
        Directory.CreateDirectory(stage);
        try
        {
            Extract(source,stage);
            if (update)
            {
                if (Config.Any(f => File.Exists(Path.Combine(target,f)))) Settings(target,stage);
            }
            else Settings(oldPath,stage);
            File.WriteAllText(Path.Combine(stage,"移除说明.txt"),
                "联盟视界 · 当前用户安装\r\n\r\n" +
                "退出联盟视界后，先将程序目录内的 LeagueConfig.json、LeagueConfig.json.bak、LOLPathConfig.json 备份到私人位置。\r\n" +
                "确认目录没有需要保留的其他文件后，删除本程序专用目录及桌面的联盟视界快捷方式即可移除。\r\n" +
                "本地档案位于 %LOCALAPPDATA%\\LeagueHistory，删除程序目录不会清除档案。旧版本备份目录也独立保留。\r\n" +
                "配置和档案可能含有私人信息，请勿分享。", Encoding.UTF8);

            // Both moves stay on the target volume. Never write into a live install.
            if (update)
            {
                if (!IsUpgrade(target)) throw new IOException("安装目录在安装期间发生变化。");
                Directory.Move(target,backup);
            }
            else if (Directory.Exists(target)) Directory.Delete(target,false);
            try { Directory.Move(stage,target); }
            catch
            {
                if (update && !Directory.Exists(target)) Directory.Move(backup,target);
                throw;
            }
            return update ? backup : null;
        }
        finally
        {
            if (Directory.Exists(stage)) Directory.Delete(stage,true);
        }
    }

    internal static string CreateShortcut(string target, string desktop)
    {
        string link = Path.Combine(desktop,"联盟视界.lnk");
        for (int n = 2; File.Exists(link); n++)
            link = Path.Combine(desktop,"联盟视界 (" + n + ").lnk");
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
        dynamic shortcut = null;
        try
        {
            shortcut = shell.CreateShortcut(link);
            shortcut.TargetPath = Path.Combine(target,"League.exe");
            shortcut.WorkingDirectory = target;
            shortcut.Save();
        }
        finally
        {
            if (shortcut != null) Marshal.FinalReleaseComObject(shortcut);
            Marshal.FinalReleaseComObject(shell);
        }
        return link;
    }
}
