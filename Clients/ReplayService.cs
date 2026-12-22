using Newtonsoft.Json.Linq;
using System.Diagnostics;
using System.Net;
using System.Text;

namespace League.Clients
{
    /// <summary>
    /// 回放下载结果
    /// </summary>
    public enum ReplayDownloadResult
    {
        Success,
        AlreadyExists,
        Incompatible,   // 版本不兼容 / 回放已失效
        Failed,
        Timeout,
        RequestError
    }

    /// <summary>
    /// 游戏回放服务
    /// </summary>
    public class ReplayService
    {
        // Riot's opt-in Replay API is a separate loopback service. In particular,
        // do not reuse the LCU client's Authorization header or follow redirects.
        private static readonly HttpClient Playback = new(new HttpClientHandler
        {
            UseProxy = false,
            UseCookies = false,
            AllowAutoRedirect = false,
            ServerCertificateCustomValidationCallback = (request, _, _, _) =>
                request.RequestUri is { Host: "127.0.0.1", Port: 2999, Scheme: "https" }
        })
        {
            Timeout = TimeSpan.FromSeconds(3), MaxResponseContentBufferSize = 64 * 1024
        };

        internal static async Task<bool> SeekAsync(int seconds, CancellationToken token)
        {
            if (seconds is < 0 or > 21600) return false;
            const string url = "https://127.0.0.1:2999/replay/playback";
            using var state = await Playback.GetAsync(url, token);
            if (!state.IsSuccessStatusCode) return false;
            var status = JObject.Parse(await state.Content.ReadAsStringAsync(token));
            if (status["time"]?.Type is not (JTokenType.Float or JTokenType.Integer) ||
                status.Value<double?>("length") < seconds) return false;
            using var body = new StringContent(new JObject { ["time"] = seconds }.ToString(), Encoding.UTF8, "application/json");
            using var response = await Playback.PostAsync(url, body, token);
            return response.IsSuccessStatusCode;
        }

        private readonly LcuClient _client;
        private const int DownloadTimeoutMs = 90000;
        private const int CheckIntervalMs = 2000;

        public ReplayService(LcuClient client)
        {
            _client = client ?? throw new ArgumentNullException(nameof(client));
        }

        /// <summary>
        /// 下载游戏回放（返回详细结果）
        /// </summary>
        public async Task<ReplayDownloadResult> DownloadReplayAsync(long gameId, string contextData = "match-history")
        {
            try
            {
                Debug.WriteLine($"[回放] 开始下载回放，GameId: {gameId}");

                // 检查是否已存在有效回放
                var existingCheck = await CheckExistingReplayAsync(gameId);
                if (existingCheck.exists && existingCheck.isValid)
                {
                    Debug.WriteLine("[回放] 回放已存在且有效，跳过下载");
                    return ReplayDownloadResult.AlreadyExists;
                }

                // 如果已经是 incompatible，直接返回，避免无意义请求
                if (existingCheck.exists && existingCheck.state == "incompatible")
                {
                    Debug.WriteLine("[回放] 现有状态为 incompatible，跳过下载");
                    return ReplayDownloadResult.Incompatible;
                }

                // 发送下载请求
                var jsonObj = new JObject { ["contextData"] = contextData };
                using var postContent = new StringContent(jsonObj.ToString(), Encoding.UTF8, "application/json");

                using var response = await _client.PostAsync($"/lol-replays/v1/rofls/{gameId}/download", postContent);
                Debug.WriteLine($"[回放] 下载请求响应: {response.StatusCode}");

                if (!response.IsSuccessStatusCode &&
                    response.StatusCode != HttpStatusCode.NoContent &&
                    response.StatusCode != HttpStatusCode.Accepted)
                {
                    Debug.WriteLine("[回放] 下载请求失败");
                    return ReplayDownloadResult.RequestError;
                }

                // 等待下载完成
                return await WaitForDownloadCompleteAsync(gameId);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[回放] 下载异常: {ex}");
                return ReplayDownloadResult.Failed;
            }
        }

        /// <summary>
        /// 播放游戏回放
        /// </summary>
        public async Task<bool> PlayReplayAsync(long gameId, string contextData = "match-history")
        {
            try
            {
                Debug.WriteLine($"[回放] 尝试播放回放，GameId: {gameId}");

                var jsonObj = new JObject { ["contextData"] = contextData };
                using var postContent = new StringContent(jsonObj.ToString(), Encoding.UTF8, "application/json");

                using var response = await _client.PostAsync($"/lol-replays/v1/rofls/{gameId}/watch", postContent);

                if (response.IsSuccessStatusCode)
                {
                    Debug.WriteLine("[回放] 播放请求成功");
                    return true;
                }

                var respText = await response.Content.ReadAsStringAsync();
                Debug.WriteLine($"[回放] 播放失败: {response.StatusCode} {respText}");
                return false;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[回放] 播放异常: {ex}");
                return false;
            }
        }

        /// <summary>
        /// 检查回放元数据
        /// </summary>
        private async Task<(bool exists, bool isValid, string state)> CheckExistingReplayAsync(long gameId)
        {
            try
            {
                using var response = await _client.GetAsync($"/lol-replays/v1/metadata/{gameId}");

                if (response.IsSuccessStatusCode)
                {
                    var content = await response.Content.ReadAsStringAsync();
                    var metaJson = JObject.Parse(content);

                    var state = metaJson["state"]?.ToString()?.ToLowerInvariant() ?? "";
                    var progress = ParseProgress(metaJson["downloadProgress"]);

                    Debug.WriteLine($"[回放] 现有metadata状态: {state}, 进度: {progress}%");

                    return (exists: true, isValid: state == "watch" && progress >= 100, state: state);
                }

                return (exists: false, isValid: false, state: "");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[回放] 检查现有回放异常: {ex.Message}");
                return (exists: false, isValid: false, state: "");
            }
        }

        /// <summary>
        /// 等待下载完成
        /// </summary>
        private async Task<ReplayDownloadResult> WaitForDownloadCompleteAsync(long gameId)
        {
            var sw = Stopwatch.StartNew();

            while (sw.ElapsedMilliseconds < DownloadTimeoutMs)
            {
                await Task.Delay(CheckIntervalMs);

                try
                {
                    using var response = await _client.GetAsync($"/lol-replays/v1/metadata/{gameId}");

                    if (response.IsSuccessStatusCode)
                    {
                        var content = await response.Content.ReadAsStringAsync();
                        var metaJson = JObject.Parse(content);

                        var state = metaJson["state"]?.ToString()?.ToLowerInvariant() ?? "";
                        var progress = ParseProgress(metaJson["downloadProgress"]);

                        Debug.WriteLine($"[回放] 下载状态: {state}, 进度: {progress}%");

                        if (state == "watch" && progress >= 100)
                        {
                            Debug.WriteLine("[回放] 下载完成");
                            return ReplayDownloadResult.Success;
                        }

                        if (state == "incompatible")
                        {
                            Debug.WriteLine("[回放] 版本不兼容");
                            return ReplayDownloadResult.Incompatible;
                        }

                        if (state == "failed" || state == "error")
                        {
                            Debug.WriteLine("[回放] 下载失败");
                            return ReplayDownloadResult.Failed;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[回放] 状态查询异常: {ex.Message}");
                }
            }

            Debug.WriteLine("[回放] 下载超时");
            return ReplayDownloadResult.Timeout;
        }

        /// <summary>
        /// 安全解析进度，避免溢出/乱读导致天文数字
        /// </summary>
        private static int ParseProgress(JToken? token)
        {
            if (token == null || token.Type == JTokenType.Null)
                return 0;

            try
            {
                if (token.Type == JTokenType.Integer || token.Type == JTokenType.Float)
                {
                    var val = token.Value<double>();
                    if (val < 0 || val > 100)
                        return 0;
                    return (int)val;
                }

                if (int.TryParse(token.ToString(), out int p) && p >= 0 && p <= 100)
                    return p;
            }
            catch
            {
                // ignore
            }

            return 0;
        }
    }
}
