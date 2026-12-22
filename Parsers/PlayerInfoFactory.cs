using League.Managers;
using League.Models;

namespace League.Parsers
{
    public class PlayerInfoFactory
    {
        private readonly PlayerCardManager _playerCardManager;

        public PlayerInfoFactory(PlayerCardManager playerCardManager)
        {
            _playerCardManager = playerCardManager;
        }

        public PlayerMatchInfo CreateHiddenPlayerInfo(long summonerId, int championId)
        {
            return _playerCardManager._factory.CreateHiddenPlayerInfo(summonerId,championId);
        }

        public PlayerMatchInfo CreateFailedPlayerInfo(long summonerId, int championId)
        {
            return _playerCardManager.CreateFailedPlayerInfo(summonerId, championId);
        }

    }
}
