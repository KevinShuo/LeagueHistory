using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using League.Infrastructure;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace League.Clients
{
    /// <summary>
    /// SGP 会话：复用 HttpClient + 全局限流，避免游戏内 10 人卡片把国服 SGP 打爆
    /// </summary>
    public class SgpSession
    {
        private HttpClient? _lcuClient;
        private string? _accessToken;
        private string? _entitlementsToken;
        private string? _puuid;
        private string? _summonerId;
        private string? _sgpUrl;
        private string? _leagueSessionToken;

        private string? _sgpServerId;
        public string SgpServerId => _sgpServerId ?? "";
        public bool IsReady => !string.IsNullOrEmpty(_sgpUrl) && !string.IsNullOrEmpty(_accessToken);

        // 全局复用一个 SGP HttpClient（线程安全）
        private static readonly HttpClient _sharedSgpClient = CreateSharedSgpClient();

        // 国服 SGP 对并发敏感：最多同时 2 个请求
        private static readonly League.Infrastructure.RequestQueue _sgpLimiter = new(2);

        // 单次请求超时（秒）—— 比原来的 30 更合理，失败快速重试
        private const int RequestTimeoutSeconds = 12;

        private static bool IsTencentHost(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host.EndsWith(".lol.qq.com", StringComparison.OrdinalIgnoreCase);

        private static HttpClient CreateSharedSgpClient()
        {
            var handler = new SocketsHttpHandler
            {
                UseProxy = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                MaxConnectionsPerServer = 8,
                ConnectTimeout = TimeSpan.FromSeconds(5),
                AllowAutoRedirect = false
            };

            var client = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(RequestTimeoutSeconds + 2)
            };

            client.DefaultRequestHeaders.TryAddWithoutValidation(
                "User-Agent",
                "LeagueOfLegendsClient/14.13.596.7996 (rcp-be-lol-match-history)");
            client.DefaultRequestHeaders.Accept.Add(
                new MediaTypeWithQualityHeaderValue("application/json"));
            client.DefaultRequestHeaders.TryAddWithoutValidation("X-Riot-ClientPlatform", "Windows");

            return client;
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="lcu"></param>
        /// <param name="sgpServerId">来自 LcuManager，可为 null（会尝试 LCU 补全或动态解析）</param>
        /// <returns></returns>
        public async Task<bool> InitSgpAsync(HttpClient? lcu, string? sgpServerId = null)
        {
            CancelQueries();
            _sgpUrl = null;
            _accessToken = null;
            _lcuClient = lcu;
            _sgpServerId = sgpServerId;
            if (lcu == null) return false;

            if (!await LoadSessionAsync()) return false;
            if (!await LoadEntitlementsTokenAsync()) return false;
            if (string.IsNullOrEmpty(_puuid) || string.IsNullOrEmpty(_accessToken)) return false;

            // 无效 / 空 → 先从 LCU 补
            if (string.IsNullOrEmpty(_sgpServerId) ||
                string.Equals(_sgpServerId, "TENCENT_TENCENT", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(_sgpServerId, "TENCENT", StringComparison.OrdinalIgnoreCase))
            {
                var resolved = await TryResolveSgpServerIdFromLcuAsync();
                if (!string.IsNullOrEmpty(resolved))
                    _sgpServerId = resolved;
                else if (IsInvalidSgpServerId(_sgpServerId))
                    _sgpServerId = null;
            }

            // 1) 配置表
            if (!string.IsNullOrEmpty(_sgpServerId) &&
                SgpServerConfig.TryGetMatchHistory(_sgpServerId, out var tableUrl))
            {
                _sgpUrl = tableUrl;

                // 国服：用客户端真实 ServiceEndpoint 纠正错误的 ServerId（如误用 HN1）
                try
                {
                    string? ep = await LoadSgpEndpointAsync();
                    if (!string.IsNullOrEmpty(ep) && IsTencentHost(ep) &&
                        SgpServerConfig.TryGetServerIdByMatchHistoryUrl(ep, out var byUrl) &&
                        !string.IsNullOrEmpty(byUrl) &&
                        !string.Equals(byUrl, _sgpServerId, StringComparison.OrdinalIgnoreCase))
                    {
                        Debug.WriteLine($"[SGP] Endpoint 纠正 {_sgpServerId} → {byUrl} ({ep})");
                        _sgpServerId = byUrl;
                        _sgpUrl = ep.TrimEnd('/');
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[SGP] Endpoint 校验跳过: {ex.Message}");
                }

                Debug.WriteLine($"[SGP] 配置表 {_sgpServerId} -> {_sgpUrl}");
                LcuManager.Instance.SetSgpServerId(_sgpServerId);
                return true;
            }

            // 表 miss：再试一次 LCU 解析（外服关键）
            if (!string.IsNullOrEmpty(_sgpServerId))
            {
                var resolved = await TryResolveSgpServerIdFromLcuAsync();
                if (!string.IsNullOrEmpty(resolved) &&
                    !string.Equals(resolved, _sgpServerId, StringComparison.OrdinalIgnoreCase) &&
                    SgpServerConfig.TryGetMatchHistory(resolved, out tableUrl))
                {
                    _sgpServerId = resolved;
                    _sgpUrl = tableUrl;
                    Debug.WriteLine($"[SGP] LCU补全后配置表 {_sgpServerId} -> {_sgpUrl}");
                    LcuManager.Instance.SetSgpServerId(_sgpServerId);
                    return true;
                }
            }
            else
            {
                var resolved = await TryResolveSgpServerIdFromLcuAsync();
                if (!string.IsNullOrEmpty(resolved) &&
                    SgpServerConfig.TryGetMatchHistory(resolved, out tableUrl))
                {
                    _sgpServerId = resolved;
                    _sgpUrl = tableUrl;
                    Debug.WriteLine($"[SGP] LCU补全后配置表 {_sgpServerId} -> {_sgpUrl}");
                    return true;
                }
            }

            // 2) 动态解析兜底（国服很稳；外服视客户端配置而定）
            _sgpUrl = await LoadSgpEndpointAsync();
            if (!string.IsNullOrEmpty(_sgpUrl))
            {
                Debug.WriteLine($"[SGP] 动态解析 -> {_sgpUrl}");

                // 若还没有 SgpServerId，用 URL 反查配置表
                if (string.IsNullOrEmpty(_sgpServerId) &&
                    SgpServerConfig.TryGetServerIdByMatchHistoryUrl(_sgpUrl, out var byUrl))
                {
                    _sgpServerId = byUrl; // e.g. TENCENT_HN1
                    Debug.WriteLine($"[SGP] URL 反查 -> {_sgpServerId}");
                }

                // 无论是原来就有的，还是 URL 反查得到的，有值就回写
                if (!string.IsNullOrEmpty(_sgpServerId))
                    LcuManager.Instance.SetSgpServerId(_sgpServerId);

                return true;
            }

            Debug.WriteLine("[SGP] 初始化失败：无 Endpoint");
            return false;
        }

        private static bool IsInvalidSgpServerId(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return true;
            if (string.Equals(id, "TENCENT", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(id, "TENCENT_TENCENT", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
 
        /// <summary>
        /// 从 LCU 补全 SgpServerId（命令行只有 TENCENT 时必需）。
        /// 国服可靠来源：session.idToken 的 cpid（如 NJ100 → TENCENT_NJ100 → 联盟一区）。
        /// </summary>
        private async Task<string?> TryResolveSgpServerIdFromLcuAsync()
        {
            if (_lcuClient == null) return null;
            try
            {
                // ① region-locale：外服常用；国服通常只有 region=TENCENT，没有子区
                using var locale = await _lcuClient.GetAsync("/riotclient/region-locale");
                if (locale.IsSuccessStatusCode)
                {
                    string raw = await locale.Content.ReadAsStringAsync();

                    var obj = JObject.Parse(raw);
                    string? region = obj["region"]?.ToString();
                    // 禁止用 region 回填 rso（否则 TENCENT_TENCENT）
                    string? rso = obj["rsoPlatformId"]?.ToString()
                               ?? obj["platformId"]?.ToString();

                    if (!string.IsNullOrWhiteSpace(rso) &&
                        !string.Equals(rso, region, StringComparison.OrdinalIgnoreCase))
                    {
                        var id = SgpServerConfig.BuildSgpServerId(region, rso);
                        if (!string.IsNullOrEmpty(id) && !IsInvalidSgpServerId(id))
                        {
                            Debug.WriteLine($"[SGP] LCU region-locale -> {id}");
                            return id;
                        }
                    }
                }

                // ② session + JWT（国服主路径）
                using var resp = await _lcuClient.GetAsync("lol-login/v1/session");
                if (resp.IsSuccessStatusCode)
                {
                    string raw = await resp.Content.ReadAsStringAsync();

                    var obj = JObject.Parse(raw);

                    // 2a) 先 JWT（cpid 优先）
                    string? idToken = obj["idToken"]?.ToString();
                    if (!string.IsNullOrEmpty(idToken))
                    {
                        string? shard = TryGetPidFromIdToken(idToken); // 内部已优先 cpid
                        if (!string.IsNullOrEmpty(shard))
                        {
                            // 国服子区统一 TENCENT_ + shard
                            bool looksTencentShard =
                                shard.StartsWith("HN", StringComparison.OrdinalIgnoreCase) ||
                                shard.StartsWith("NJ", StringComparison.OrdinalIgnoreCase) ||
                                shard.StartsWith("GZ", StringComparison.OrdinalIgnoreCase) ||
                                shard.StartsWith("CQ", StringComparison.OrdinalIgnoreCase) ||
                                shard.StartsWith("TJ", StringComparison.OrdinalIgnoreCase) ||
                                shard.StartsWith("BGP", StringComparison.OrdinalIgnoreCase);

                            string? sgpId = looksTencentShard
                                ? SgpServerConfig.BuildSgpServerId("TENCENT", shard)
                                : SgpServerConfig.BuildSgpServerId(obj["region"]?.ToString(), shard);

                            if (!string.IsNullOrEmpty(sgpId) && !IsInvalidSgpServerId(sgpId))
                            {
                                Debug.WriteLine($"[SGP] LCU session JWT -> {sgpId}");
                                return sgpId;
                            }
                        }
                    }

                    // 2b) 普通字段（外服）
                    {
                        string? region = obj["region"]?.ToString();
                        string? rso = obj["platformId"]?.ToString()
                                   ?? obj["rsoPlatformId"]?.ToString();
                        if (!string.IsNullOrWhiteSpace(rso) &&
                            !string.Equals(rso, region, StringComparison.OrdinalIgnoreCase))
                        {
                            var id = SgpServerConfig.BuildSgpServerId(region, rso);
                            if (!string.IsNullOrEmpty(id) && !IsInvalidSgpServerId(id))
                            {
                                Debug.WriteLine($"[SGP] LCU session fields -> {id}");
                                return id;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[SGP] 补全区服失败: {ex.Message}");
            }
            return null;
        }

        /// <summary>
        /// 从 idToken 解析国服子区短码。
        /// 注意：截图里「祖安」属于「联盟一区」；JWT 的 cpid=NJ100 才是 SGP 区，
        /// pid 有时仍是 HN1 等旧/其它字段，国服必须优先 cpid。
        /// </summary>
        private static string? TryGetPidFromIdToken(string idToken)
        {
            try
            {
                var parts = idToken.Split('.');
                if (parts.Length < 2) return null;

                string payload = parts[1]
                    .Replace('-', '+')
                    .Replace('_', '/');
                switch (payload.Length % 4)
                {
                    case 2: payload += "=="; break;
                    case 3: payload += "="; break;
                }

                var json = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(payload));
                var obj = JObject.Parse(json);

                var lol = obj["lol"] as JArray;
                if (lol == null || lol.Count == 0) return null;

                var first = lol[0] as JObject;
                if (first == null) return null;

                string? cpid = first["cpid"]?.ToString()?.Trim();
                string? pid = first["pid"]?.ToString()?.Trim();

                // 国服：cpid 优先（NJ100=联盟一区，祖安等服都在其下）
                string? shard = !string.IsNullOrWhiteSpace(cpid) ? cpid : pid;

                Debug.WriteLine($"[SGP] JWT cpid={cpid}, pid={pid} → 选用={shard}");
                return string.IsNullOrWhiteSpace(shard) ? null : shard;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[SGP] JWT 解析失败: {ex.Message}");
                return null;
            }
        }

        public async Task<bool> LoadSessionAsync()
        {
            if (_lcuClient == null) return false;
            using HttpResponseMessage resp = await _lcuClient.GetAsync("lol-login/v1/session");
            if (!resp.IsSuccessStatusCode) return false;

            JObject obj = JObject.Parse(await resp.Content.ReadAsStringAsync());
            _puuid = obj["puuid"]?.ToString();
            _summonerId = obj["summonerId"]?.ToString();
            _leagueSessionToken = obj["idToken"]?.ToString();

            return !string.IsNullOrEmpty(_puuid) && !string.IsNullOrEmpty(_leagueSessionToken);
        }

        public async Task<bool> LoadEntitlementsTokenAsync()
        {
            if (_lcuClient is not { } client) return false;
            using HttpResponseMessage resp = await client.GetAsync("entitlements/v1/token");
            if (!resp.IsSuccessStatusCode) return false;

            JObject obj = JObject.Parse(await resp.Content.ReadAsStringAsync());
            if (!ReferenceEquals(client,_lcuClient)) return false;
            _accessToken = obj["accessToken"]?.ToString();
            _entitlementsToken = obj["token"]?.ToString();

            return !string.IsNullOrEmpty(_accessToken);
        }

        
        /// <summary>
        /// 国服：PlayerPreferences.ServiceEndpoint 即战绩 SGP。
        /// Riot 服：该项常是偏好服务，查战绩会 403；改用 client_settings.player_platform_edge.url。
        /// </summary>
        public async Task<string?> LoadSgpEndpointAsync()
        {
            if (_lcuClient == null) return null;
            string? configured = await LoadConfiguredEndpointAsync();

            // 国服：直接用配置里的 qq.com 地址
            if (IsTencentHost(configured))
            {
                //Debug.WriteLine($"[SGP] 国服 Endpoint: {configured}");
                return configured;
            }

            // 外服：优先 player_platform_edge（日服已验证）
            string? edge = await LoadPlatformEdgeAsync();
            string? chosen = edge ?? configured;
            Debug.WriteLine($"[SGP] 战绩服务地址: {chosen} (edge={edge}, configured={configured})");
            return chosen;
        }

        /// <summary>
        /// lol.client_settings → player_platform_edge.url
        /// </summary>
        private async Task<string?> LoadPlatformEdgeAsync()
        {
            if (_lcuClient == null) return null;
            try
            {
                using HttpResponseMessage resp = await _lcuClient.GetAsync(
                    "lol-client-config/v3/client-config/lol.client_settings");
                if (!resp.IsSuccessStatusCode) return null;

                string raw = await resp.Content.ReadAsStringAsync();
                // 调试时可打开；JSON 可能较长
                // Debug.WriteLine($"[SGP] client_settings raw: {raw}");

                JObject settings = JObject.Parse(raw);
                string? platformEdge = settings["player_platform_edge"]?["url"]?.ToString();
                if (string.IsNullOrEmpty(platformEdge)) return null;

                platformEdge = platformEdge.TrimEnd('/');
                Debug.WriteLine($"[SGP] player_platform_edge: {platformEdge}");
                return platformEdge;
            }
            catch (Exception ex) when (ex is HttpRequestException or Newtonsoft.Json.JsonException)
            {
                Debug.WriteLine($"[SGP] 读取 player_platform_edge 失败: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// 原逻辑：namespaces 里的 ServiceEndpoint / CapOrdersUrl
        /// </summary>
        private async Task<string?> LoadConfiguredEndpointAsync()
        {
            if (_lcuClient == null) return null;
            try
            {
                using HttpResponseMessage resp = await _lcuClient.GetAsync("lol-platform-config/v1/namespaces");
                if (!resp.IsSuccessStatusCode) return null;

                string json = await resp.Content.ReadAsStringAsync();
                JObject obj = JObject.Parse(json);

                string? sgpUrl = obj["PlayerPreferences"]?["ServiceEndpoint"]?.ToString();

                if (string.IsNullOrEmpty(sgpUrl))
                {
                    string? capUrl = obj["LcuPurchaseWidget"]?["CapOrdersUrl"]?.ToString();
                    if (!string.IsNullOrEmpty(capUrl))
                    {
                        var match = Regex.Match(capUrl, @"(https?://[^/]+)");
                        if (match.Success)
                            sgpUrl = match.Groups[1].Value;
                    }
                }

                if (!string.IsNullOrEmpty(sgpUrl))
                {
                    //Debug.WriteLine($"[SGP] 配置 Endpoint: {sgpUrl}");
                    return sgpUrl.TrimEnd('/');
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[SGP] 获取配置 Endpoint 异常: {ex.Message}");
            }
            return null;
        }

        private readonly SharedRequests<(CancellationToken,string,int,int,string),JArray?> pending = new();
        private CancellationTokenSource session = new();
        internal void CancelQueries()
        {
            var old = Interlocked.Exchange(ref session,new CancellationTokenSource());
            old.Cancel();
        }

        public async Task<JArray?> SgpFetchLatestMatches(string puuid,int startIndex = 0,int count = 19,string? tag = null)
        {
            var token = Volatile.Read(ref session).Token;
            try
            {
                var result = await pending.Get((token,puuid,startIndex,count,tag ?? ""),
                    () => Fetch(puuid,startIndex,count,tag,token));
                return token.IsCancellationRequested ? null : (JArray?)result?.DeepClone();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
        }

        internal async Task<JArray?> FetchArchiveAsync(string puuid,int index,int count,CancellationToken cancellation)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(Volatile.Read(ref session).Token,cancellation);
            var result = await Fetch(puuid,index,count,null,linked.Token);
            linked.Token.ThrowIfCancellationRequested();
            return result;
        }

        private async Task<JArray?> Fetch(string puuid,int startIndex,int count,string? tag,CancellationToken token)
        {
            if (!Uri.TryCreate(_sgpUrl,UriKind.Absolute,out var endpoint) || endpoint.Scheme != Uri.UriSchemeHttps)
            {
                Debug.WriteLine("❌ _sgpUrl 为空");
                return null; // 配置/初始化失败，视为不可用
            }

            if (string.IsNullOrWhiteSpace(_accessToken))
            {
                Debug.WriteLine("❌ accessToken 为空，尝试刷新");
                if (!await LoadEntitlementsTokenAsync())
                    return null;
            }

            string path = $"/match-history-query/v1/products/lol/player/{puuid}/SUMMARY";
            var queries = new List<string> { $"startIndex={startIndex}", $"count={count}" };
            if (!string.IsNullOrEmpty(tag)) queries.Add($"tag={tag}");
            string fullUrl = _sgpUrl.TrimEnd('/') + path + "?" + string.Join("&", queries);

            for (int attempt = 1; attempt <= 3; attempt++)
            {
                await _sgpLimiter.WaitAsync(startIndex == 0 && count < 50,token);
                var started = Stopwatch.GetTimestamp();
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, fullUrl);
                    request.Headers.Authorization =
                        new AuthenticationHeaderValue("Bearer", _accessToken);

                    token.ThrowIfCancellationRequested();

                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
                    cts.CancelAfter(TimeSpan.FromSeconds(RequestTimeoutSeconds));
                    var watch = Stopwatch.StartNew();
                    using HttpResponseMessage response =
                        await _sharedSgpClient.SendAsync(request, cts.Token);
                    watch.Stop();

                    Debug.WriteLine($"SGP 查询状态: {response.StatusCode} 耗时: {watch.ElapsedMilliseconds}ms");

                    if (response.IsSuccessStatusCode)
                    {
                        string content = await response.Content.ReadAsStringAsync();
                        JObject json = JObject.Parse(content);

                        // ★ 成功：有 games 就返回，没有就返回空数组（不要返回 null）
                        var games = json["games"] as JArray;
                        return games ?? new JArray();
                    }

                    token.ThrowIfCancellationRequested();
                    //Debug.WriteLine($"请求失败: {response.StatusCode} - {errorContent}");

                    // 401/403 再刷新 token
                    if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                    {
                        if (!await LoadEntitlementsTokenAsync())
                        {
                            Debug.WriteLine("刷新 Token 失败");
                            return null;
                        }
                    }
                    else if ((int)response.StatusCode < 500 && (int)response.StatusCode != 429) return null;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (TaskCanceledException tce)
                {
                    Debug.WriteLine($"SGP 查询超时（尝试 {attempt}/3）: {tce.Message}");
                }
                catch (HttpRequestException hre)
                {
                    Debug.WriteLine($"HTTP 请求异常: {hre.Message} (Inner: {hre.InnerException?.Message})");
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"其他异常: {ex.Message}");
                }
                finally
                {
                    _sgpLimiter.Release();
                    League.Infrastructure.RuntimeMetrics.Request(Stopwatch.GetElapsedTime(started));
                }

                if (attempt < 3)
                {
                    await Task.Delay(400 * attempt,token);
                }
            }

            Debug.WriteLine("SGP 多次重试后仍失败（服务器异常或网络不可用）");
            return null; // ★ 明确表示：请求失败，不是「没有战绩」
        }
    }
}
