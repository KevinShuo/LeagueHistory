using League.Models;
using League.UIState;
using League.Controls;
using MessageBox = League.Controls.Notice;
using Newtonsoft.Json.Linq;
using System.Diagnostics;
using static League.FormMain;

namespace League.Managers
{
    /// <summary>
    /// 管理应用程序配置、版本更新和设置
    /// </summary>
    public class ConfigUpdateManager
    {
        private readonly FormMain _mainForm;  // 新增：保存主窗体引用

        /// <summary>
        /// 增加超时时间（连接 + 整体）
        /// </summary>
        private static readonly HttpClient http = new HttpClient(new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            KeepAlivePingDelay = TimeSpan.FromSeconds(30),
            KeepAlivePingTimeout = TimeSpan.FromSeconds(10),
            EnableMultipleHttp2Connections = true
        })
        {
            Timeout = TimeSpan.FromSeconds(120)
        };

        private LeagueConfig? _config;

        // 修改构造函数（或加一个重载）
        public ConfigUpdateManager(FormMain mainForm)
        {
            _mainForm = mainForm;
        }

        static ConfigUpdateManager()
        {
            // GitHub 要求加 User-Agent，否则会被限流
            http.DefaultRequestHeaders.UserAgent.ParseAdd("LeagueHistory-AutoUpdater/1.0");
        }

        public async Task CheckForUpdates()
        {
            var local = VersionInfo.Parse(VersionInfo.GetLocalVersion());
            var endpoints = new[]
            {
                ("Gitee","https://gitee.com/api/v5/repos/annals-code/LeagueHistory-Update/releases/latest"),
                ("GitHub","https://api.github.com/repos/mizi6654/LeagueHistory/releases/latest")
            };
            Version? pending = null;
            foreach (var (name,url) in endpoints)
            {
                if (_mainForm.IsDisposed) return;
                try
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    var release = JObject.Parse(await http.GetStringAsync(url,timeout.Token));
                    var next = VersionInfo.Parse(release.Value<string>("tag_name") ?? "");
                    if (next <= local || next.Build < 0 || release.Value<bool>("prerelease")) continue;
                    pending = next;
                    var file = (release["assets"] as JArray)?.OfType<JObject>()
                        .FirstOrDefault(a => a.Value<string>("name")?.Equals("LeagueHistory-win-x64.zip",StringComparison.OrdinalIgnoreCase) == true);
                    string? digest = file?.Value<string>("digest");
                    if (!Uri.TryCreate(file?.Value<string>("browser_download_url"),UriKind.Absolute,out var uri) ||
                        uri.Scheme != "https" || uri.Host is not ("github.com" or "gitee.com") ||
                        digest == null || !digest.StartsWith("sha256:",StringComparison.OrdinalIgnoreCase) ||
                        digest.Length != 71 || !Environment.Is64BitOperatingSystem) continue;
                    var signature = (release["assets"] as JArray)?.OfType<JObject>()
                        .FirstOrDefault(a => a.Value<string>("name") == "LeagueHistory-win-x64.zip.sig");
                    if (Publisher.Key.Length == 0 || !Uri.TryCreate(signature?.Value<string>("browser_download_url"),
                        UriKind.Absolute,out var sig) || sig.Scheme != "https" || sig.Host != uri.Host) continue;
                    using var proof = await http.GetAsync(sig,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
                    proof.EnsureSuccessStatusCode();
                    await proof.Content.LoadIntoBufferAsync(256,timeout.Token);
                    if (!Publisher.Verify(Publisher.Key,await proof.Content.ReadAsStringAsync(timeout.Token),next,digest[7..])) continue;
                    if (_mainForm.IsDisposed) return;
                    var notes = release.Value<string>("body") ?? "";
                    if (MessageBox.Show(_mainForm,$"{local}  →  {next}     {name}\n\n{notes[..Math.Min(notes.Length,1500)]}\n\n下载并验证新版本？启动成功后将自动切换，原版本会保留。",
                        "软件更新",MessageBoxButtons.YesNo,MessageBoxIcon.Question) == DialogResult.Yes)
                        await Install(uri,digest[7..],next,name);
                    return;
                }
                catch (Exception e) { Infrastructure.AppEvents.Failed("update.check",e); }
            }
            if (pending != null && !_mainForm.IsDisposed)
                MessageBox.Show(_mainForm,$"已发现 {pending}，未能验证发布签名或 x64 更新包。请到项目发布页手动更新。","软件更新");
        }

        private async Task Install(Uri uri,string digest,Version version,string source)
        {
            using var progress = new ProgressForm(source) { ControlBox = false };
            progress.Show(_mainForm);
            _mainForm.Enabled = false;
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
                using var response = await http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
                response.EnsureSuccessStatusCode();
                using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
                using var bytes = new MemoryStream();
                byte[] buffer = new byte[81920];
                int read;
                long total = response.Content.Headers.ContentLength ?? 0, last = -1;
                while ((read = await stream.ReadAsync(buffer,timeout.Token)) > 0)
                {
                    if (bytes.Length+read > 256L*1024*1024) throw new InvalidDataException("更新包过大");
                    bytes.Write(buffer,0,read);
                    long mb = bytes.Length/1048576;
                    if (mb == last) continue;
                    last = mb;
                    progress.UpdateStatus($"正在下载  {mb} MB",total > 0 ? (int)(bytes.Length*100/total) : null);
                }
                progress.UpdateStatus("正在验证文件并等待新版启动…");
                bytes.Position = 0;
                var store = new ReleaseStore(ReleaseStore.Root);
                bool ok = await Task.Run(() => store.Activate(store.Stage(bytes,digest,version),true));
                if (!ok) throw new InvalidOperationException("新版启动失败");
                progress.Close();
                Application.Exit();
            }
            catch (Exception e)
            {
                Infrastructure.AppEvents.Failed("update.install",e);
                if (_mainForm.IsDisposed) return;
                progress.Close();
                _mainForm.Enabled = true;
                MessageBox.Show(_mainForm,"更新未能完成，已保留当前版本。请检查网络、文件完整性与安装目录权限。","软件更新");
            }
        }

        #region 配置管理
        /// <summary>
        /// 加载应用程序配置
        /// </summary>
        public LeagueConfig LoadConfig()
        {
            if (_config == null)
            {
                _config = LeagueConfigManager.Load();
            }
            return _config;
        }

        /// <summary>
        /// 保存应用程序配置
        /// </summary>
        public void SaveConfig()
        {
            if (_config != null)
            {
                LeagueConfigManager.Save(_config);
            }
        }

        #endregion

        #region 预热功能
        /// <summary>
        /// 预热UI组件（减少首次加载延迟）
        /// </summary>
        public void PreWarmUiComponents()
        {
            PreWarmControls();
            PreWarmResourcesAsync();
        }

        /// <summary>
        /// 预热控件
        /// </summary>
        private void PreWarmControls()
        {
            try
            {
                using (var dummy = new MatchTabPageContent())
                {
                    dummy.CreateControl();
                    using (var g = dummy.CreateGraphics()) { }
                }
                //Debug.WriteLine("UI 预热完成（控件实例化）");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"UI 预热失败: {ex}");
            }
        }

        /// <summary>
        /// 异步预热资源
        /// </summary>
        private void PreWarmResourcesAsync()
        {
            Task.Run(async () =>
            {
                try
                {

                    // 预热资源加载器
                    await PreWarmResourceLoader();

                    //Debug.WriteLine("后台预热完成（异步方法 + 资源）");
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"后台预热失败: {ex}");
                }
            });
        }

        /// <summary>
        /// 预热资源加载器
        /// </summary>
        private async Task PreWarmResourceLoader()
        {
            try
            {
                await Globals.resLoading.GetChampionInfoAsync(1);
                await Profileicon.GetProfileIconAsync(1);
            }
            catch { }
        }
        #endregion
    }
}