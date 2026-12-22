using League.Controls;
using League.Models;
using Newtonsoft.Json.Linq;
using System.Diagnostics;

namespace League.Parsers
{
    public class MatchParserSgp
    {
        private const int MAX_CONCURRENT_PARSING = 10;  // 增加到10

        private static readonly SemaphoreSlim _semaphore = new SemaphoreSlim(MAX_CONCURRENT_PARSING, MAX_CONCURRENT_PARSING);

        public event Action<string>? PlayerIconClicked;

        // 修改解析方法，使用 SemaphoreSlim 替代 lock
        public async Task<Panel?> ParseGameToPanelFromSgpAsync(JObject game, string summonerId, string gameName, string tagLine, int index)
        {
            // 使用 SemaphoreSlim 控制并发，而不是直接跳过
            await _semaphore.WaitAsync();
            try
            {
                if (game == null)
                {
                    return null;
                }

                var matchInfo = await ParseGameDataLightweight(game, summonerId, gameName, tagLine, index);
                if (matchInfo == null)
                {
                    return null;
                }

                MatchListPanel panel = new MatchListPanel(matchInfo);
                panel.PlayerIconClicked += delegate (string summonerId)
                {
                    PlayerIconClicked?.Invoke(summonerId);
                };
                return panel;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"解析异常: {ex}");
                return null;
            }
            finally
            {
                _semaphore.Release();
            }
        }

        private async Task<MatchInfo?> ParseGameDataLightweight(JObject game, string summonerId, string gameName, string tagLine, int index)
        {
            var (gameJson, participants) = ParseJsonStructure(game);
            if (participants == null || participants.Count == 0)
            {
                return null;
            }
            var allParticipants = participants.OfType<JObject>().ToList();
            var selfParticipant = FindSelfParticipant(allParticipants, summonerId, gameName, tagLine);
            if (selfParticipant == null || selfParticipant.Value<bool?>("win") is not bool won) return null;
            var info = gameJson["info"] as JObject ?? gameJson;
            var gameId = info.Value<long?>("gameId") ?? gameJson.Value<long?>("gameId") ?? 0;
            var stamp = info.Value<long?>("gameStartTimestamp") ?? info.Value<long>("gameCreation");
            var start = stamp <= 0 ? "未知时间" : (stamp < 10000000000
                ? DateTimeOffset.FromUnixTimeSeconds(stamp) : DateTimeOffset.FromUnixTimeMilliseconds(stamp))
                .LocalDateTime.ToString("yyyy-MM-dd HH:mm");
            var (mode, queueId) = ExtractGameMode(info);
            var currPuuid = selfParticipant["puuid"]?.ToString() ?? "";
            // Avoid a spurious first place when the response is partial or a metric is unavailable.
            string Metric(Func<JObject, double?> select, bool percent = false)
            {
                if (select(selfParticipant) is not double own || !double.IsFinite(own)) return "—";
                var text = percent ? $"{own:P0}" : $"{own / 1000:0.#}K";
                var values = allParticipants.Select(select).OfType<double>().Where(double.IsFinite).ToArray();
                if (values.Length < 2 || values.Length != participants.Count ||
                    (queueId is "q_420" or "q_440" or "q_450" && values.Length != 10)) return text;
                return $"{text} |{1 + values.Count(n => n > own + 1E-06)}";
            }
            var resources = await LoadEssentialResourcesSimple(selfParticipant);
            var augments = await LoadAllPlayersAugmentsAsync(allParticipants);
            var matchInfo = new MatchInfo
            {
                Index = index, GameId = gameId, CurrPuuid = currPuuid,
                CurrSummonerId = selfParticipant["summonerId"]?.ToString() ?? "",
                ResultText = won ? "胜利" : "失败", Mode = mode, QueueId = queueId, GameTime = start,
                DurationText = FormatDuration(info.Value<int?>("gameDuration") ?? info.Value<int>("gameLength")),
                HeroIcon = resources.champIcon, ChampionName = resources.champName,
                Kills = selfParticipant.Value<int>("kills"), Deaths = selfParticipant.Value<int>("deaths"),
                Assists = selfParticipant.Value<int>("assists"),
                DamageText = Metric(p => p.Value<double?>("totalDamageDealtToChampions")),
                GoldText = Metric(p => p.Value<double?>("goldEarned")),
                KPPercentage = Metric(p => (p["challenges"] as JObject)?.Value<double?>("killParticipation")
                    ?? p.Value<double?>("killParticipation"), true),
                DamageTakenText = Metric(p => p.Value<double?>("totalDamageTaken")),
                SummonerSpells = [resources.spellImg1, resources.spellImg2],
                SpellNames = [resources.spellName1, resources.spellName2],
                SpellDescriptions = [resources.spellDesc1, resources.spellDesc2],
                Items = resources.items, PrimaryRunes = resources.primaryRunes,
                SecondaryRunes = resources.secondaryRunes, StatRunes = resources.statRunes,
                AllPlayersAugments = augments, Augments = augments.GetValueOrDefault(currPuuid) ?? [],
                AllParticipants = allParticipants,
                SelfPlayer = new PlayerInfo
                {
                    FullName = gameName.Split('#')[0], Puuid = currPuuid, Avatar = resources.champIcon,
                    TeamId = selfParticipant.Value<int>("teamId"), IsSelf = true
                }
            };
            await LoadTeamMembers(matchInfo, allParticipants, selfParticipant);
            return matchInfo;
        }

        //添加一个方法来加载所有玩家的海克斯符文
        private async Task<Dictionary<string, RuneInfo[]>> LoadAllPlayersAugmentsAsync(List<JObject> allParticipants)
        {
            var allAugments = new Dictionary<string, RuneInfo[]>();

            // 使用信号量限制并发数
            using var semaphore = new SemaphoreSlim(5);
            var tasks = allParticipants.Select(async participant =>
            {
                await semaphore.WaitAsync();
                try
                {
                    var puuid = participant["puuid"]?.ToString();
                    if (!string.IsNullOrEmpty(puuid))
                    {
                        int[] augmentIds = ExtractAugments(participant);
                        var augments = await LoadAugmentsAsync(augmentIds);
                        lock (allAugments) allAugments[puuid] = augments;
                    }
                }
                finally
                {
                    semaphore.Release();
                }
            });

            await Task.WhenAll(tasks);
            return allAugments;
        }

        // 修改海克斯符文加载方法，确保正确处理空值
        private async Task<RuneInfo[]> LoadAugmentsAsync(int[] augmentIds)
        {
            if (augmentIds == null || augmentIds.Length == 0)
            {
                return Array.Empty<RuneInfo>();
            }

            // 使用并发加载，但限制并发数避免过多网络请求
            using var semaphore = new SemaphoreSlim(3); // 限制同时下载3个图标
            var tasks = augmentIds.Where(id => id > 0).Select(async id =>
            {
                await semaphore.WaitAsync();
                try
                {
                    var (img, name, desc) = await FormMain.Globals.resLoading.GetAugmentInfoAsync(id);
                    if (img != null)
                    {
                        return new RuneInfo
                        {
                            id = id,
                            Icon = img,
                            name = name,
                            longDesc = desc
                        };
                    }
                    return null;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"加载海克斯符文 {id} 失败: {ex.Message}");
                    return null;
                }
                finally
                {
                    semaphore.Release();
                }
            });

            var results = await Task.WhenAll(tasks);
            return results.OfType<RuneInfo>().ToArray();
        }
        

        // 修改 ExtractAugments 方法，确保正确处理空值
        private int[] ExtractAugments(JObject participant)
        {
            if (participant == null)
            {
                return Array.Empty<int>();
            }

            int[] augIds = new int[]
            {
                participant["playerAugment1"]?.Value<int>() ?? 0,
                participant["playerAugment2"]?.Value<int>() ?? 0,
                participant["playerAugment3"]?.Value<int>() ?? 0,
                participant["playerAugment4"]?.Value<int>() ?? 0,
                participant["playerAugment5"]?.Value<int>() ?? 0,
                participant["playerAugment6"]?.Value<int>() ?? 0
            };

            return augIds.Where(x => x > 0).ToArray();
        }


        private static (JObject gameJson, JArray? participants) ParseJsonStructure(JObject game)
        {
            var data = game["json"] as JObject ?? game;
            var players = data["participants"] as JArray ?? (data["info"] as JObject)?["participants"] as JArray;
            return (data, players);
        }

        private static JObject? FindSelfParticipant(List<JObject> participants, string account, string gameName, string tagLine)
        {
            // Only accept a unique identity. Renamed or hidden players must not inherit the first row.
            static bool Equal(JObject p, string key, string expected) =>
                string.Equals(p[key]?.ToString(), expected, StringComparison.OrdinalIgnoreCase);
            JObject? Unique(Func<JObject, bool> match)
            {
                var candidates = participants.Where(match).Take(2).ToArray();
                return candidates.Length == 1 ? candidates[0] : null;
            }

            if (Insights.Game.Known(account))
            {
                var byId = Unique(p => Equal(p, "puuid", account) || Equal(p, "summonerId", account));
                if (byId != null) return byId;
                if (!long.TryParse(account, out _) && participants.Any(p => Insights.Game.Known(p["puuid"]?.ToString())))
                    return null;
            }
            if (string.IsNullOrWhiteSpace(gameName)) return null;
            return Unique(p =>
                (Equal(p, "riotIdGameName", gameName) || Equal(p, "summonerName", gameName)) &&
                (string.IsNullOrWhiteSpace(tagLine) || string.IsNullOrWhiteSpace(p["riotIdTagline"]?.ToString()) ||
                    Equal(p, "riotIdTagline", tagLine)));
        }

        /// <summary>
        /// 战绩列表中显示模式信息
        /// </summary>
        private (string mode, string queueId) ExtractGameMode(JObject gameJson)
        {
            int queue = gameJson["queueId"]?.Value<int>()
                ?? gameJson["info"]?["queueId"]?.Value<int>()
                ?? 0;
            string queueId = queue > 0 ? $"q_{queue}" : "";
            var gameMode = gameJson["gameMode"]?.ToString()
                ?? gameJson["info"]?["gameMode"]?.ToString();
            var gameType = gameJson["gameType"]?.ToString()
                ?? gameJson["info"]?["gameType"]?.ToString();

            /* =========================
             * 1️⃣ 自定义（最高优先级）
             * ========================= */
            if (gameType == "CUSTOM_GAME")
            {
                if (queue == 4310 ||
                    string.Equals(gameMode, "JADE", StringComparison.OrdinalIgnoreCase))
                {
                    return ("经典峡谷", queueId);
                }
                if (queue == 3270 ||
                    string.Equals(gameMode, "KIWI", StringComparison.OrdinalIgnoreCase))
                {
                    return ("自定义海克斯", queueId);
                }
                if (string.Equals(gameMode, "PRACTICETOOL", StringComparison.OrdinalIgnoreCase))
                    return ("训练模式", queueId);

                return gameMode?.ToLower() switch
                {
                    "classic" => ("自定义峡谷", queueId),
                    "aram" => ("自定义大乱斗", queueId),
                    "cherry" => ("自定义海克斯", queueId),
                    _ => ("自定义", queueId)
                };
            }

            /* =========================
             * 2️⃣ 官方匹配 / 排位 / 特殊模式
             * ========================= */
            switch (queue)
            {
                // ========== 排位 ==========
                case 420: return ("单双排", queueId);
                case 440: return ("灵活排位", queueId);

                // ========== 匹配 ==========
                case 400: return ("匹配征召", queueId);
                case 430: return ("匹配盲选", queueId);

                // ========== 大乱斗 & 无限 ==========
                case 450: return ("大乱斗", queueId);
                case 900: return ("无限乱斗", queueId);
                case 1900: return ("自选无限火力", queueId);

                // ========== 快速模式 ==========
                case 480: return ("快速模式", queueId);

                // ========== 斗魂 / 海克斯 ==========
                case 1700: return ("斗魂竞技场", queueId);
                case 2400: return ("海克斯乱斗", queueId);
                case 2450: return ("经典海克斯乱斗", queueId);

                // ========== 其他特殊模式 ==========
                case 1020: return ("克隆大作战", queueId);
                case 1300: return ("极限闪击", queueId);
                case 1400: return ("终极魔典", queueId);
                case 700: return ("冠军杯赛", queueId);

                // ========== 人机（完整） ==========
                case 830: return ("人机入门", queueId);
                case 840: return ("人机新手", queueId);
                case 850: return ("人机中等", queueId);
                case 870: return ("人机入门", queueId);
                case 880: return ("人机新手", queueId);
                case 890: return ("人机中等", queueId);

                // ========== 新手教程 ==========
                case 2000: return ("新手教程1", queueId);
                case 2010: return ("新手教程2", queueId);
                case 2020: return ("新手教程3", queueId);

                // ========== 云顶之弈 ==========
                case 1090: return ("云顶匹配", queueId);
                case 1100: return ("云顶排位", queueId);
                case 1130: return ("云顶疾速", queueId);
                case 1160: return ("云顶双人", queueId);

                // ========== 自定义 / 训练 / 经典 ==========
                case 0: return ("自定义", queueId);
                case 3100: return ("自定义峡谷", queueId);
                case 3140: return ("训练模式", queueId);
                case 3270: return ("自定义海克斯", queueId);
                case 4310: return ("经典峡谷", queueId);
                case 4320: return ("经典人机", queueId);

                // ========== 末日人机 ==========
                case 950:
                case 960: return ("末日人机", queueId);
            }

            /* =========================
             * 3️⃣ queue = 0 且非自定义
             * ========================= */
            if (queue == 0)
                return ("未知模式", queueId);

            /* =========================
             * 4️⃣ gameMode 最终兜底
             * ========================= */
            if (!string.IsNullOrEmpty(gameMode))
            {
                return gameMode.ToLower() switch
                {
                    "classic" => ("召唤师峡谷", queueId),
                    "aram" => ("大乱斗", queueId),
                    "cherry" => ("斗魂竞技场", queueId),
                    "jade" => ("经典峡谷", queueId),
                    "urf" => ("无限乱斗", queueId),
                    "tutorial" => ("新手教程", queueId),
                    _ => ($"未知模式({queue})", queueId)
                };
            }

            return ($"未知模式({queue})", queueId);
        }

        private async Task<RuneInfo[]> LoadStatRunesAsync(JObject participant)
        {
            if (participant["perks"] is not JObject perks || perks["statPerks"] is not JObject statPerks)
                return [];
            int[] statRuneIds = new int[3]
            {
                statPerks["offense"]?.Value<int>() ?? 0,
                statPerks["flex"]?.Value<int>() ?? 0,
                statPerks["defense"]?.Value<int>() ?? 0
            };
            IEnumerable<Task<RuneInfo>> statRuneTasks = statRuneIds.Select(async delegate (int runeId, int index)
            {
                if (runeId <= 0)
                {
                    return new RuneInfo();
                }
                var (image, name, description) = await FormMain.Globals.resLoading.GetRuneInfoAsync(runeId);
                return new RuneInfo
                {
                    id = runeId,          // 或 RuneId = runeId
                    RuneId = runeId,
                    Icon = image,
                    name = name,          // 补上小写
                    Name = name,
                    longDesc = description,
                    Description = description
                };
            });
            return await Task.WhenAll(statRuneTasks);
        }

        private async Task<(Image? champIcon, string champName, Image? spellImg1, Image? spellImg2, string spellName1, string spellDesc1, string spellName2, string spellDesc2, RuneInfo[] primaryRunes, RuneInfo[] secondaryRunes, RuneInfo[] statRunes, Item[] items)> LoadEssentialResourcesSimple(JObject participant)
        {
            int championId = participant["championId"]?.Value<int>() ?? 0;
            int spell1Id = participant["spell1Id"]?.Value<int>() ?? 0;
            int spell2Id = participant["spell2Id"]?.Value<int>() ?? 0;
            var championTask = FormMain.Globals.resLoading.GetChampionInfoAsync(championId);
            var spell1Task = FormMain.Globals.resLoading.GetSpellInfoAsync(spell1Id);
            var spell2Task = FormMain.Globals.resLoading.GetSpellInfoAsync(spell2Id);
            Task<(RuneInfo[] Primary, RuneInfo[] Secondary)> runesTask = LoadRunesSimpleAsync(participant);
            Task<RuneInfo[]> statRunesTask = LoadStatRunesAsync(participant);
            Task<Item[]> itemsTask = LoadItemsSimpleAsync(participant);
            await Task.WhenAll(championTask, spell1Task, spell2Task, runesTask, statRunesTask, itemsTask);
            var (champIcon, champName, _) = await championTask;
            var (spellImg1, spellName1, spellDesc1) = await spell1Task;
            var (spellImg2, spellName2, spellDesc2) = await spell2Task;
            RuneInfo[] primaryRunes;
            RuneInfo[] secondaryRunes;
            (primaryRunes, secondaryRunes) = await runesTask;
            return (champIcon, champName, spellImg1, spellImg2, spellName1, spellDesc1, spellName2, spellDesc2, primaryRunes, secondaryRunes, statRunes: await statRunesTask, items: await itemsTask);
        }

        private async Task<(RuneInfo[] Primary, RuneInfo[] Secondary)> LoadRunesSimpleAsync(JObject participant)
        {
            if (participant["perks"] is not JObject perks || perks["styles"] is not JArray styles)
                return ([], []);
            JObject? Style(string name) => styles.OfType<JObject>().FirstOrDefault(s => s["description"]?.ToString() == name);
            return (await LoadRuneStyleAsync(Style("primaryStyle"), 4), await LoadRuneStyleAsync(Style("subStyle"), 2));
        }

        private async Task<RuneInfo[]> LoadRuneStyleAsync(JObject? style, int maxCount)
        {
            if (style?["selections"] is not JArray selections) return [];
            var runeTasks = selections.OfType<JObject>().Take(maxCount).Select(async delegate (JObject selection)
            {
                int runeId = selection["perk"]?.Value<int>() ?? 0;
                if (runeId <= 0)
                {
                    return null;
                }
                var (image, name, description) = await FormMain.Globals.resLoading.GetRuneInfoAsync(runeId);
                return new RuneInfo
                {
                    id = runeId,          // 或 RuneId = runeId
                    RuneId = runeId,
                    Icon = image,
                    name = name,          // 补上小写
                    Name = name,
                    longDesc = description,
                    Description = description
                };
            });
            return (await Task.WhenAll(runeTasks)).OfType<RuneInfo>().ToArray();
        }

        private async Task<Item[]> LoadItemsSimpleAsync(JObject participant)
        {
            var itemTasks = Enumerable.Range(0, 6).Select(async delegate (int i)
            {
                int itemId = participant[$"item{i}"]?.Value<int>() ?? 0;
                if (itemId <= 0)
                {
                    return null;
                }
                var (image, name, desc) = await FormMain.Globals.resLoading.GetItemInfoAsync(itemId);
                return new Item
                {
                    Id = itemId,
                    Icon = image,
                    Name = name,
                    Description = desc
                };
            });
            return (await Task.WhenAll(itemTasks)).OfType<Item>().ToArray();
        }

        private async Task LoadTeamMembers(MatchInfo matchInfo, List<JObject> participants, JObject self)
        {
            List<PlayerInfo> blueTeam = new List<PlayerInfo>();
            List<PlayerInfo> redTeam = new List<PlayerInfo>();

            foreach (JObject participant in participants)
            {
                var player = await CreatePlayerInfo(participant, ReferenceEquals(participant, self));
                if (player != null)
                {
                    if (player.TeamId == 100)
                    {
                        blueTeam.Add(player);
                    }
                    else if (player.TeamId == 200)
                    {
                        redTeam.Add(player);
                    }
                }
            }

            matchInfo.BlueTeam = blueTeam.OrderBy((p) => p.FullName).ToList();
            matchInfo.RedTeam = redTeam.OrderBy((p) => p.FullName).ToList();
        }

        // 更新CreatePlayerInfo方法签名
        private async Task<PlayerInfo?> CreatePlayerInfo(JObject participant, bool isSelf)
        {
            try
            {
                string fullName = GetDisplayNameFromParticipant(participant);
                int champId = participant["championId"]?.Value<int>() ?? 0;
                int teamId = participant["teamId"]?.Value<int>() ?? 0;
                long participantSummonerId = participant["summonerId"]?.Value<long>() ?? 0;

                var tuple = await FormMain.Globals.resLoading.GetChampionInfoAsync(champId);
                var (champIcon, _, _) = tuple;

                return new PlayerInfo
                {
                    FullName = fullName,
                    ChampionId = champId,
                    Puuid = participant["puuid"]?.ToString() ?? "",
                    Avatar = champIcon,
                    SummonerId = participantSummonerId,
                    TeamId = teamId,
                    IsSelf = isSelf
                };
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"创建玩家信息异常: {ex.Message}");
                return null;
            }
        }


        private string GetDisplayNameFromParticipant(JObject p)
        {
            if (p == null)
            {
                return "Unknown";
            }
            var riotName = p["riotIdGameName"]?.ToString();
            var summonerName = p["summonerName"]?.ToString();
            if (!string.IsNullOrWhiteSpace(riotName))
            {
                return riotName;
            }
            if (!string.IsNullOrWhiteSpace(summonerName))
            {
                return summonerName;
            }
            return "Unknown";
        }


        private string FormatDuration(int duration)
        {
            if (duration <= 0)
            {
                return "0分0秒";
            }
            int minutes = duration / 60;
            int seconds = duration % 60;
            return $"{minutes}分{seconds}秒";
        }

    }
}
