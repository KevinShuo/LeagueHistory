namespace League.Controls;

// Keep owner/keyboard/default-button semantics when replacing the main window prompts.
internal static class Notice
{
    internal static DialogResult Show(string text, string caption = "联盟视界",
        MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.None,
        MessageBoxDefaultButton focus = MessageBoxDefaultButton.Button1) =>
        Show(Form.ActiveForm,text,caption,buttons,icon,focus);

    internal static DialogResult Show(IWin32Window? owner, string text, string caption = "联盟视界",
        MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.None,
        MessageBoxDefaultButton focus = MessageBoxDefaultButton.Button1)
    {
        if (owner is Control c && c.InvokeRequired)
            return (DialogResult)c.Invoke(() => Show(owner,text,caption,buttons,icon,focus))!;
        if (buttons is not (MessageBoxButtons.OK or MessageBoxButtons.OKCancel or MessageBoxButtons.YesNo))
            return MessageBox.Show(owner,text,caption,buttons,icon,focus);
        bool dark = (owner as FormMain)?.NightMode ?? (owner as Form)?.Owner is not FormMain { NightMode:false };
        float dpi = owner is Control host ? host.DeviceDpi : GraphicsDpi();
        int D(int n) => (int)Math.Round(n*dpi/96f);
        using var dialog = new Form
        {
            Text = caption, ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = owner == null ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent,
            BackColor = ThemeDrawing.Card(dark), ForeColor = ThemeDrawing.Text(dark),
            MaximizeBox = false, MinimizeBox = false
        };
        using var font = new Font("Microsoft YaHei UI",10f);
        using var bold = new Font(font.FontFamily,13f,FontStyle.Bold);
        int width = D(452);
        var hint = TextRenderer.MeasureText(text,font,new Size(width-D(56),int.MaxValue),TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        int height = Math.Clamp(hint.Height+D(16),D(65),D(265));
        dialog.ClientSize = new Size(width,height+D(121));
        dialog.Controls.Add(new Label { Text=caption,Font=bold,ForeColor=dark ? ThemeDrawing.Gold : ThemeDrawing.Bronze,
            Bounds=new Rectangle(D(24),D(15),width-D(48),D(34)),UseMnemonic=false });
        dialog.Controls.Add(new TextBox { Text=text.ReplaceLineEndings(),Font=font,ReadOnly=true,Multiline=true,
            ForeColor=dialog.ForeColor,BackColor=dialog.BackColor,BorderStyle=BorderStyle.None,TabStop=false,
            ScrollBars=hint.Height>D(230) ? ScrollBars.Vertical : ScrollBars.None,Bounds=new Rectangle(D(24),D(58),width-D(48),height) });
        Button Action(string label,int right,DialogResult result)
        {
            var button = new Button { Text=label, DialogResult=result, Cursor=Cursors.Hand,FlatStyle=FlatStyle.Flat,
                ForeColor=dark ? ThemeDrawing.Gold : ThemeDrawing.Bronze,
                Bounds=new Rectangle(width-D(right),height+D(66),D(92),D(34)) };
            button.FlatAppearance.BorderColor=ThemeDrawing.GoldLine(dark);
            button.FlatAppearance.MouseOverBackColor=ThemeDrawing.Selected(dark);
            dialog.Controls.Add(button);
            return button;
        }
        bool yes = buttons == MessageBoxButtons.YesNo;
        var ok = Action(yes ? "是" : "确定",buttons == MessageBoxButtons.OK ? 116 : 218,yes ? DialogResult.Yes : DialogResult.OK);
        var cancel = buttons == MessageBoxButtons.OK ? ok : Action(yes ? "否" : "取消",116,yes ? DialogResult.No : DialogResult.Cancel);
        dialog.CancelButton=cancel;
        dialog.AcceptButton=focus == MessageBoxDefaultButton.Button2 ? cancel : ok;
        dialog.ActiveControl=(Button)dialog.AcceptButton;
        ThemeDrawing.Caption(dialog,dark);
        return dialog.ShowDialog(owner);
    }

    private static float GraphicsDpi()
    {
        using var g = Graphics.FromHwnd(IntPtr.Zero);
        return g.DpiX;
    }
}
