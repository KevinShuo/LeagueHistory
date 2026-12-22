using League.Controls;
using League.Infrastructure;
using System.Diagnostics;

namespace League.UIState
{
    /// <summary>
    /// 管理主窗体的UI状态，包括LCU连接状态、加载提示、Tab切换等
    /// </summary>
    public class FormUiStateManager
    {
        private readonly FormMain _form;
        private Panel? _loadingOverlay;
        private Task<List<WaitingScene.Launcher>>? _launchers;
        private ToolTip _toolTip = new ToolTip();
        private int _lastIndex = -1;

        public bool IsGame { get; set; }
        public bool LcuReady { get; set; }

        public FormUiStateManager(FormMain form)
        {
            _form = form;
            InitializeToolTip();
            _form.Disposed += (_, _) => _toolTip.Dispose();
        }

        private void InitializeToolTip()
        {
            _toolTip.AutoPopDelay = 5000;
            _toolTip.InitialDelay = 100;
            _toolTip.ReshowDelay = 100;
            _toolTip.ShowAlways = true;
        }

        public void ShowLoadingIndicator()
        {
            SafeInvoke(_form, () =>
            {
                if (_loadingOverlay is { IsDisposed: false }) return;
                _loadingOverlay = new WaitingScene(WaitingScene.State.Loading);
                _form.panelMatchList.Controls.Add(_loadingOverlay);
                _loadingOverlay.BringToFront();
            });
        }

        public void HideLoadingIndicator()
        {
            SafeInvoke(_form, () =>
            {
                _loadingOverlay?.Dispose();
                _loadingOverlay = null;
            });
        }

        public void SetLcuUiState(bool connected, bool inGame)
        {
            SafeInvoke(_form, () =>
            {
                if (!connected)
                {
                    // Both tabs share one launcher scan. Repeated state polling never
                    // re-creates a focused button or re-scans the disks.
                    _launchers ??= Task.Run(WaitingScene.FindLaunchers);
                    HideLoadingIndicator();
                }
                else _launchers = null;
                SetScene(_form.panelMatchList, connected ? null : WaitingScene.State.Offline);
                SetScene(_form.penalGameMatchData, !connected ? WaitingScene.State.Offline :
                    inGame ? null : WaitingScene.State.Lobby);
            });
        }

        private void SetScene(Panel host, WaitingScene.State? state)
        {
            var old = host.Controls.OfType<WaitingScene>().FirstOrDefault(x => x != _loadingOverlay);
            if (state == old?.Kind) return;
            old?.Dispose();
            if (state == null) return;
            if (host == _form.penalGameMatchData) _form.tableLayoutPanel1.Visible = false;
            else if (state == WaitingScene.State.Offline) host.Controls.Clear();
            var scene = new WaitingScene(state.Value);
            host.Controls.Add(scene);
            scene.BringToFront();
            if (state == WaitingScene.State.Offline && _launchers != null) scene.LoadLaunchers(_launchers);
        }

        #region Tab控制相关

        public void HandleImageTabControlMouseMove(object? sender, MouseEventArgs e)
        {
            var tabControl = sender as ImageTabControl;
            if (tabControl == null) return;

            for (int i = 0; i < tabControl.TabPages.Count; i++)
            {
                Rectangle r = tabControl.GetTabRect(i);
                if (r.Contains(e.Location))
                {
                    if (_lastIndex != i)
                    {
                        _lastIndex = i;
                        Point clientPos = tabControl.PointToClient(Cursor.Position);
                        _toolTip.Show(tabControl.TabPages[i].Text, tabControl,
                            clientPos.X + 10, clientPos.Y + 10, 1500);
                    }
                    return;
                }
            }

            _toolTip.SetToolTip(tabControl, null);
            _lastIndex = -1;
        }

        public void HandleTabSelectionChanged(int selectedIndex, Poller tab1Poller)
        {
            switch (selectedIndex)
            {
                case 0:
                    tab1Poller.Stop();
                    break;
                case 1:
                    StartTab1Polling(tab1Poller);
                    break;
                default:
                    tab1Poller.Stop();
                    break;
            }
        }

        private void StartTab1Polling(Poller poller)
        {
            poller.Start(async () =>
            {
                try
                {
                    SetLcuUiState(LcuReady, IsGame);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Tab1Poller轮询异常: {ex}");
                }
            }, 3000);
        }

        #endregion

        #region 工具方法

        public static void SafeInvoke(Control? control, Action action)
        {
            if (control == null || control.IsDisposed || action == null)
                return;

            if (control.IsHandleCreated)
            {
                if (control.InvokeRequired)
                {
                    try
                    {
                        control.BeginInvoke(action);
                    }
                    catch { }
                }
                else
                {
                    try { action(); }
                    catch (Exception ex) { Debug.WriteLine($"[SafeInvoke] {ex.Message}"); }
                }
            }
            else
            {
                try { action(); }
                catch (Exception ex) { Debug.WriteLine($"[SafeInvoke] {ex.Message}"); }
            }
        }

        // 同步执行 UI方法
        public static void SafeInvokeSync(Control? control, Action action)
        {
            if (control == null || control.IsDisposed || action == null)
                return;
            if (control.IsHandleCreated && control.InvokeRequired)
            {
                try { control.Invoke(action); }
                catch (Exception ex) { Debug.WriteLine($"[SafeInvokeSync] {ex.Message}"); }
            }
            else
            {
                try { action(); }
                catch (Exception ex) { Debug.WriteLine($"[SafeInvokeSync] {ex.Message}"); }
            }
        }

        public static void SafeInvoke(Form form, Action action)
        {
            SafeInvoke((Control)form, action);
        }

        #endregion
    }
}