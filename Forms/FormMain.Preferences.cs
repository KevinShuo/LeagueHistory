using League.Controls;
using League.Insights;
using League.Managers;
using League.Models;

namespace League;

public partial class FormMain
{
    private bool _syncingPreferences;
    private Action? _syncPreferenceControls;

    internal void TransferPreferences()
    {
        using var dialog = new PreferenceDialog(_appConfig, NightMode, incoming => incoming.Apply(_appConfig));
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            _syncingPreferences = true;
            checkBoxFilterMode.CheckedChanged -= checkBoxFilterMode_CheckedChanged;
            cboCardMatchCount.SelectedIndexChanged -= cboCardMatchCount_SelectedIndexChanged;
            try
            {
                _syncPreferenceControls?.Invoke();
                checkBoxFilterMode.Checked = _appConfig.FilterByGameMode;
                cboCardMatchCount.SelectedIndex = _appConfig.CardMatchHistoryCount switch
                {
                    10 => 0, 30 => 2, 50 => 3, _ => 1
                };
            }
            finally
            {
                checkBoxFilterMode.CheckedChanged += checkBoxFilterMode_CheckedChanged;
                cboCardMatchCount.SelectedIndexChanged += cboCardMatchCount_SelectedIndexChanged;
                _syncingPreferences = false;
            }
            txtHotkeyChampSelect.Text = _appConfig.HotkeyChampSelect;
            txtHotkeyMyTeam.Text = _appConfig.HotkeyMyTeam;
            txtHotkeyFullTeam.Text = _appConfig.HotkeyFullTeam;
            txtChatHotkeyShow.Text = _appConfig.HotkeyChatShow;
            txtChatHotkeyHide.Text = _appConfig.HotkeyChatHide;
            txtChatHotkeyCalibrate.Text = _appConfig.HotkeyChatCalibrate;
            _hotkeyManager?.ApplyConfig(_appConfig);
            _matchQueryProcessor?.SetFilterMode(_appConfig.FilterByGameMode);
            _matchQueryProcessor?.SetMatchHistoryCount(_appConfig.CardMatchHistoryCount);
            _matchQueryProcessor?.ClearPlayerMatchCache();
            if (_searchButton != null) _searchButton.Text = $"搜索  Ctrl+{Shortcut}";
            RailSize(_appConfig.CompactRail);
            ApplyPalette();
            RefreshHome();
        }
        catch (Exception)
        {
            MessageBox.Show(this, "偏好已保存，部分控件未刷新。请重启联盟视界以应用全部设置。", "便携偏好",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}

internal sealed class PreferenceDialog : Form
{
    private const string Filter = "联盟视界便携偏好 (*.json)|*.json";
    private readonly LeagueConfig config;
    private readonly Label status;
    private readonly TextBox preview;
    private PreferenceTransfer? incoming;
    internal Button ApplyButton { get; }

    internal PreferenceDialog(LeagueConfig config, bool dark, Action<PreferenceTransfer> save)
    {
        this.config = config;
        Text = "便携偏好迁移";
        ClientSize = new Size(740, 540);
        MinimumSize = new Size(560, 460);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        Padding = new Padding(20);
        BackColor = Studio.Background(dark);
        ForeColor = Studio.Ink(dark);
        ThemeDrawing.Caption(this, dark);
        var heading = new Label
        {
            Dock = DockStyle.Top, Height = 62, ForeColor = Studio.Muted(dark),
            Text = "仅迁移外观、首页布局、快捷键和战绩卡片偏好。\r\n账号、凭据、聊天内容、图片、分析模型和自动操作设置均留在本机。"
        };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 10, 0, 0) };
        var export = Review.ActionButton(actions, "导出偏好");
        var choose = Review.ActionButton(actions, "选择文件预览");
        ApplyButton = Review.ActionButton(actions, "确认导入");
        var close = Review.ActionButton(actions, "关闭");
        close.DialogResult = DialogResult.Cancel;
        CancelButton = close;
        status = new Label { Dock = DockStyle.Top, Height = 48, ForeColor = ThemeDrawing.Accent(dark) };
        preview = new TextBox
        {
            Dock = DockStyle.Fill, AccessibleName = "偏好变更预览", Multiline = true, ReadOnly = true,
            ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None,
            BackColor = Studio.Background(dark), ForeColor = ForeColor, TabStop = true
        };
        Controls.AddRange([preview, status, heading, actions]);
        ResetPreview("便携偏好 v1  ·  导出到 JSON 文件，或选择其他电脑导出的文件进行预览。");
        preview.Text = "导入前会逐项列出本机值和新值。\r\n请特别核对发送消息和聊天截图的快捷键。\r\n\r\n" +
            "迁移对局记录、计划和按账号保存的布局，请在档案管理中使用完整档案迁移。";
        choose.Click += (_, _) =>
        {
            using var picker = new OpenFileDialog { Filter = Filter, RestoreDirectory = true };
            if (picker.ShowDialog(this) == DialogResult.OK) Preview(picker.FileName);
        };
        export.Click += (_, _) =>
        {
            using var picker = new SaveFileDialog
            {
                Filter = Filter, FileName = "联盟视界-偏好-v1.json", DefaultExt = "json",
                RestoreDirectory = true, OverwritePrompt = true
            };
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                PreferenceTransfer.Export(config, picker.FileName);
                ResetPreview("导出成功。可在另一台电脑上打开便携偏好迁移，选择该文件。");
            }
            catch (InvalidDataException ex) { ResetPreview(ex.Message); }
            catch (Exception) { ResetPreview("导出失败，请检查保存位置和写入权限。"); }
        };
        ApplyButton.Click += (_, _) =>
        {
            if (incoming == null || MessageBox.Show(this,
                "立即应用预览中的偏好？发送消息和截图的快捷键也将按预览更新。",
                "确认导入偏好", MessageBoxButtons.OKCancel, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            try { save(incoming); }
            catch (Exception)
            {
                status.Text = "保存失败，本机设置已保留。请检查配置目录权限后重试。";
                return;
            }
            DialogResult = DialogResult.OK;
        };
    }

    private void ResetPreview(string message)
    {
        incoming = null;
        ApplyButton.Enabled = false;
        preview.Clear();
        status.Text = message;
    }

    internal void Preview(string file)
    {
        try
        {
            var package = PreferenceTransfer.Read(file);
            var changes = package.Changes(config);
            if (changes.Count == 0) { ResetPreview("文件中的偏好与本机相同。"); return; }
            incoming = package;
            status.Text = $"将更新 {changes.Count} 项    本机 → 导入后    请核对发送消息和截图快捷键";
            preview.Text = string.Join("\r\n\r\n", changes);
            ApplyButton.Enabled = true;
        }
        catch (InvalidDataException ex) { ResetPreview(ex.Message); }
        catch (Exception) { ResetPreview("文件读取失败，请检查路径和访问权限。"); }
    }
}
