using System.Diagnostics;

namespace League.Clients
{
    /// <summary>
    /// LCU 连接管理器 - 负责连接和初始化
    /// </summary>
    public class LcuConnectionManager
    {
        private LcuClient? _lcuClient;

        public LcuClient? Client => _lcuClient;

        public async Task<(bool success, LcuClient? client)> InitializeAsync()
        {
            var connector = new LcuConnector();

            var (success, port, token) = await connector.InitializeAsync();

            if (!success || port == null || token == null)
            {
                Debug.WriteLine("[LCU] 连接初始化失败");
                return (false, null);
            }

            try
            {
                var candidate = new LcuClient(port, token);

                // 测试连接
                if (await TestConnectionAsync(candidate))
                {
                    _lcuClient?.HttpClient.Dispose();
                    _lcuClient = candidate;
                    Debug.WriteLine("[LCU] 初始化成功，已连接 LCU API");
                    return (true, candidate);
                }
                candidate.HttpClient.Dispose();

                return (false, null);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[LCU] 初始化异常: {ex.Message}");
                return (false, null);
            }
        }

        private static async Task<bool> TestConnectionAsync(LcuClient client)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                using var response = await client.HttpClient.GetAsync("/lol-summoner/v1/current-summoner", cts.Token);

                if (response.IsSuccessStatusCode)
                {
                    return true;
                }

                Debug.WriteLine($"[LCU] LCU 返回异常状态码: {response.StatusCode}");
                return false;
            }
            catch (TaskCanceledException ex)
            {
                Debug.WriteLine($"[LCU] 请求超时: {ex.Message}");
                return false;
            }
            catch (HttpRequestException)
            {
                Debug.WriteLine($"[LCU] 由于目标计算机积极拒绝，无法连接。");
                return false;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[LCU] 其他异常: {ex}");
                return false;
            }
        }

        public void Dispose()
        {
            _lcuClient?.HttpClient?.Dispose();
        }
    }
}
