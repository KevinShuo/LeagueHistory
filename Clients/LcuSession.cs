using League.Models;
using League.PrimaryElection;
using Newtonsoft.Json.Linq;
using System.Diagnostics;
using static League.FormMain;

namespace League.Clients
{
    /// <summary>
    /// LCU会话管理器 - 提供向后兼容的接口
    /// </summary>
    public class LcuSession : IDisposable
    {
        private readonly LcuConnectionManager _connectionManager = new();

        // Reconnect publishes the client and all of its dependent services together.
        private sealed class Services
        {
            public LcuClient Client { get; }
            public MessageServiceManager Messages { get; }
            public SummonerService Summoner { get; }
            public MatchService Match { get; }
            public RankedService Ranked { get; }
            public GameflowService Gameflow { get; }
            public ReplayService Replay { get; }
            public ChampionSelectService ChampionSelect { get; }
            public ChatService Chat { get; }
            public ChampionMasteryService ChampionMastery { get; }

            public Services(LcuClient client)
            {
                Client = client;
                var factory = new ServiceFactory();
                Gameflow = factory.CreateGameflowService(client);
                Summoner = factory.CreateSummonerService(client);
                Match = factory.CreateMatchService(client);
                Ranked = factory.CreateRankedService(client);
                Replay = factory.CreateReplayService(client);
                ChampionSelect = factory.CreateChampionSelectService(client, Gameflow);
                Chat = factory.CreateChatService(client);
                ChampionMastery = factory.CreateChampionMasteryService(client);
                Messages = new MessageServiceManager(Chat);
            }
        }

        private volatile Services? _services;
        public ChatService? ChatService => _services?.Chat;
        public HttpClient? Client => _services?.Client.HttpClient;

        public async Task<bool> InitializeAsync()
        {
            var (success, client) = await _connectionManager.InitializeAsync();
            return success && AttachExistingClient(client);
        }

        public bool AttachExistingClient(LcuClient? client)
        {
            if (client == null) return false;
            try
            {
                _services = new Services(client);
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[LcuSession] 注入失败: {ex.GetType().Name}");
                return false;
            }
        }

        #region 自动接受对局

        /// <summary>
        /// 接受 Ready Check（自动确认匹配）
        /// </summary>
        public async Task<bool> AcceptReadyCheckAsync()
        {
            if (_services is not { } services) return false;
            return await services.Messages.AcceptReadyCheckAsync(services.Client);
        }

        #endregion

        #region 发送战绩 - 增强版

        /// <summary>
        /// 选人阶段发送消息
        /// </summary>
        public async Task<bool> SendChampSelectMessageAsync(string message)
        {
            if (_services is not { } services) return false;
            return await services.Messages.SendChampSelectMessageAsync(message);
        }

        /// <summary>
        /// 游戏内发送消息
        /// </summary>
        public async Task<bool> SendInGameMessageAsync(string message)
        {
            if (_services is not { } services) return false;
            return await services.Messages.SendInGameMessageAsync(message);
        }

        #endregion

        #region 向后兼容的方法包装器

        /// <summary>
        /// 根据玩家的名称查询返回个人信息
        /// </summary>
        public async Task<JObject?> GetSummonerByNameAsync(string summonerName)
        {
            if (_services is not { } services) return null;
            return await services.Summoner.GetSummonerByNameAsync(summonerName);
        }

        /// <summary>
        /// 根据summonerId查询玩家的名称等信息
        /// </summary>
        public async Task<JObject?> GetGameNameBySummonerId(string summonerId)
        {
            if (_services is not { } services) return null;
            return await services.Summoner.GetSummonerByIdAsync(summonerId);
        }

        /// <summary>
        /// 根据puuid查询玩家的名称等级信息
        /// </summary>
        /// <param name="puuid"></param>
        /// <returns></returns>
        public async Task<JObject?> GetGameNameByPuuid(string puuid)
        {
            if (_services is not { } services) return null;
            return await services.Summoner.GetSummonerByPuuidAsync(puuid);
        }

        /// <summary>
        /// 获取当前登录玩家的等级隐私信息
        /// </summary>
        public async Task<JObject?> GetCurrentSummoner()
        {
            if (_services is not { } services) return null;
            return await services.Summoner.GetCurrentSummonerAsync();
        }

        /// <summary>
        /// 获取当前排位统计数据
        /// </summary>
        public async Task<JObject> GetCurrentRankedStatsAsync(string puuid)
        {
            if (_services is not { } services) return new JObject();
            return await services.Ranked.GetCurrentRankedStatsAsync(puuid);
        }

        /// <summary>
        /// 获取英雄熟练度列表
        /// </summary>
        /// <param name="puuid"></param>
        /// <returns></returns>
        public async Task<JArray> GetChampionMasteryAsync(string puuid)
        {
            if (_services is not { } services) return new JArray();
            return await services.ChampionMastery.GetChampionMasteryAsync(puuid);
        }

        /// <summary>
        /// 根据获取到的熟练度列表提取前8名
        /// </summary>
        /// <param name="puuid"></param>
        /// <param name="topN"></param>
        /// <returns></returns>
        public async Task<List<ChampionMasteryInfo>> GetTopChampionMasteryAsync(string puuid, int topN = 8)
        {
            var result = new List<ChampionMasteryInfo>();
            if (string.IsNullOrEmpty(puuid)) return result;

            try
            {
                var arr = await GetChampionMasteryAsync(puuid);
                int take = Math.Min(topN, arr.Count);

                for (int i = 0; i < take; i++)
                {
                    var item = arr[i];
                    int cid = item["championId"]?.Value<int>() ?? 0;
                    if (cid <= 0) continue;

                    string name = Globals.resLoading.GetChampionById(cid)?.Name ?? $"英雄{cid}";
                    Image? icon = null;
                    try { icon = await Globals.resLoading.GetChampionIconAsync(cid); } catch { }

                    result.Add(new ChampionMasteryInfo
                    {
                        ChampionId = cid,
                        ChampionName = name,
                        ChampionLevel = item["championLevel"]?.Value<int>() ?? 0,
                        ChampionPoints = item["championPoints"]?.Value<long>() ?? 0,
                        HighestGrade = item["highestGrade"]?.ToString() ?? "-",
                        LastPlayTime = item["lastPlayTime"]?.Value<long>() ?? 0,
                        Icon = icon
                    });
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[LcuSession] GetTopChampionMasteryAsync: {ex.Message}");
            }

            return result;
        }

        // ============ 游戏流程相关方法 ============

        /// <summary>
        /// 获取游戏流程阶段（增加空保护）
        /// </summary>
        public async Task<string?> GetGameflowPhase()
        {
            if (_services is not { } services) return null;
            return await services.Gameflow.GetGameflowPhaseAsync();
        }

        /// <summary>
        /// 获取英雄选择会话信息
        /// </summary>
        public async Task<JObject?> GetChampSelectSession()
        {
            if (_services is not { } services) return null;
            return await services.Gameflow.GetChampSelectSessionAsync();
        }

        /// <summary>
        /// 返回完整的游戏信息，包括 queueId！
        /// </summary>
        public async Task<JObject?> GetGameSession()
        {
            if (_services is not { } services) return null;
            return await services.Gameflow.GetGameSessionAsync();
        }

        /// <summary>
        /// 下载游戏回放（返回详细结果）
        /// </summary>
        public async Task<ReplayDownloadResult> DownloadReplayAsync(long gameId, string contextData = "match-history")
        {
            if (_services is not { } services) return ReplayDownloadResult.Failed;
            return await services.Replay.DownloadReplayAsync(gameId, contextData);
        }

        /// <summary>
        /// 播放游戏回放
        /// </summary>
        public async Task<bool> PlayReplayAsync(long gameId, string contextData = "match-history")
        {
            if (_services is not { } services) return false;
            return await services.Replay.PlayReplayAsync(gameId, contextData);
        }

        /// <summary>
        /// 自动预选英雄（根据优先级列表）
        /// </summary>
        public async Task<bool> AutoDeclareIntentAsync(List<PreliminaryHero> preSelectedHeroes)
        {
            if (_services is not { } services) return false;
            return await services.ChampionSelect.AutoDeclareIntentAsync(preSelectedHeroes);
        }

        /// <summary>
        /// 选人阶段按偏好切换皮肤
        /// </summary>
        public Task<bool> TryApplyPreferredSkinAsync(int championId,int skinId,int? lastAppliedSkinId = null)
        {
            if (_services is not { } services) return Task.FromResult(false);
            return services.ChampionSelect.TryApplyPreferredSkinAsync(championId, skinId, lastAppliedSkinId);
        }

        /// <summary>
        /// ARAM 大乱斗自动抢英雄（极致贪婪版）
        /// </summary>
        public async Task AutoSwapToHighestPriorityAsync(List<PreliminaryHero> preSelectedHeroes)
        {
            if (_services is not { } services) return;
            await services.ChampionSelect.AutoSwapToHighestPriorityAsync(preSelectedHeroes);
        }

        /// <summary>
        /// 查询历史战绩，带分页
        /// </summary>
        public async Task<JArray?> FetchMatchesWithRetry(string puuid, int begIndex, int endIndex, bool isPreheat = false)
        {
            if (_services is not { } services) return null;
            return await services.Match.FetchMatchesWithRetryAsync(puuid, begIndex, endIndex, isPreheat);
        }

        /// <summary>
        /// 查询历史战绩，不分页，默认返回20局记录
        /// </summary>
        public async Task<JArray?> FetchLatestMatches(string puuid, bool isPreheat = false)
        {
            if (_services is not { } services) return null;
            return await services.Match.FetchLatestMatchesAsync(puuid, isPreheat);
        }

        /// <summary>
        /// 获取历史战绩详情信息
        /// </summary>
        public async Task<JObject?> GetFullMatchByGameIdAsync(long gameId)
        {
            if (_services is not { } services) return null;
            return await services.Match.GetFullMatchByGameIdAsync(gameId);
        }

        #endregion

        #region 新方法 - 获取服务实例

        /// <summary>
        /// 获取召唤师服务实例
        /// </summary>
        public SummonerService? GetSummonerService()
        {
            return _services?.Summoner;
        }

        /// <summary>
        /// 获取对战记录服务实例
        /// </summary>
        public MatchService? GetMatchService()
        {
            return _services?.Match;
        }

        /// <summary>
        /// 获取排位服务实例
        /// </summary>
        public RankedService? GetRankedService()
        {
            return _services?.Ranked;
        }

        /// <summary>
        /// 获取游戏流程服务实例
        /// </summary>
        public GameflowService? GetGameflowService()
        {
            return _services?.Gameflow;
        }

        /// <summary>
        /// 获取回放服务实例
        /// </summary>
        public ReplayService? GetReplayService()
        {
            return _services?.Replay;
        }

        /// <summary>
        /// 获取英雄选择服务实例
        /// </summary>
        public ChampionSelectService? GetChampionSelectService()
        {
            return _services?.ChampionSelect;
        }

        #endregion

        /// <summary>
        /// 释放资源
        /// </summary>
        public void Dispose()
        {
            _connectionManager.Dispose();
            _services?.Client.HttpClient.Dispose();
            _services = null;
        }
    }
}
