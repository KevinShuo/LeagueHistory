using League.ChampionSkin;
using League.Insights;

namespace League;

public partial class FormMain
{
    internal Profile? CollectionAccount =>
        _activeProfile is { } p && p.Key.EndsWith("/" + Globals.CurrentPuuid, StringComparison.Ordinal) ? p : null;

    internal CollectionPlans ReadPlans(Profile profile) => _archive?.LoadPlans(profile.Key) ?? new();

    internal void ShowCollection(bool skins)
    {
        if (CollectionAccount is not { } profile || _archive == null || Globals.lcuClient.Client is not { } http)
        {
            MessageBox.Show(this, "请先登录游戏客户端，等待区服和账号档案载入。", "英雄与皮肤");
            return;
        }
        try
        {
            using var browser = new ChampionSkinBrowser(_appConfig, profile, _archive, _liveData.Games, http,
                () => ReferenceEquals(CollectionAccount, profile) && ReferenceEquals(Globals.lcuClient.Client, http), skins);
            browser.ShowDialog(this);
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.WriteLine("收藏中心 " + e.GetType().Name);
            MessageBox.Show(this, "打开收藏中心失败，请检查本地档案。", "英雄与皮肤");
        }
    }
}
