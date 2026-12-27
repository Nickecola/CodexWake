using System;
using System.Drawing;
using System.Windows.Forms;

internal sealed class PhraseForm : Form
{
    private readonly TextBox text = new TextBox();
    private readonly Label result = new Label();
    private readonly ProgressBar volume = new ProgressBar();
    private readonly Action<WakePhrase, bool> apply;
    private readonly Color teal = Color.FromArgb(13, 112, 105);
    private int hits;

    internal PhraseForm(WakePhrase saved, Action<WakePhrase, bool> apply, bool listening)
    {
        this.apply = apply;
        Text = "Codex 语音唤醒";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Font = new Font("Microsoft YaHei UI", 10);
        BackColor = Color.White;
        ForeColor = Color.FromArgb(26, 46, 50);
        ClientSize = new Size(478, 335);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);

        var title = Caption("自定义唤醒词", 22, 18, 430, 35);
        title.Font = new Font(Font.FontFamily, 15, FontStyle.Bold);
        Caption("“Codex” 始终可用。另加一个中英文唤醒词，留空可移除。", 23, 57, 438, 27);
        text.SetBounds(26, 94, 338, 34);
        text.Font = new Font(Font.FontFamily, 12);
        text.Text = saved.Text;
        Controls.Add(text);
        var clear = MakeButton("清空", 374, 92, 78);
        clear.Click += (s, e) => { text.Clear(); text.Focus(); };
        Caption("建议用 3 至 6 个汉字，例如“小助手”，也可用 Hello Luna。", 23, 134, 445, 26);
        volume.SetBounds(26, 172, 426, 8);
        Controls.Add(volume);
        result.SetBounds(23, 193, 434, 62);
        Controls.Add(result);
        result.Text = listening ? "现在可以试喊 Codex。修改后点“试喊”测试新词。\n窗口打开时只显示识别结果，不会新建聊天。" :
            "监听已暂停。可以先保存唤醒词，恢复监听后再试喊。";
        var test = MakeButton("试喊", 26, 273, 100);
        test.Enabled = listening;
        test.Click += (s, e) => TryApply(false);
        var cancel = MakeButton("取消", 254, 273, 92);
        cancel.Click += (s, e) => Close();
        var save = MakeButton("保存", 358, 273, 94);
        save.FlatStyle = FlatStyle.Flat;
        save.FlatAppearance.BorderSize = 0;
        save.ForeColor = Color.White;
        save.BackColor = teal;
        save.Click += (s, e) => TryApply(true);
        CancelButton = cancel;
        AcceptButton = save;
    }

    private Label Caption(string value, int x, int y, int width, int height)
    {
        var label = new Label { Text = value };
        label.SetBounds(x, y, width, height);
        Controls.Add(label);
        return label;
    }

    private Button MakeButton(string value, int x, int y, int width)
    {
        var button = new Button { Text = value, UseVisualStyleBackColor = true };
        button.SetBounds(x, y, width, 36);
        Controls.Add(button);
        return button;
    }

    private void TryApply(bool save)
    {
        try {
            var candidate = WakePhrase.Parse(text.Text);
            apply(candidate, save);
            if (save) { Close(); return; }
            hits = 0;
            result.ForeColor = teal;
            result.Text = "请试喊 Codex" + (candidate == WakePhrase.None ? "" : " 或 “" + candidate.Text + "”") +
                "。\n这里只测试识别，点“保存”后生效。";
        } catch (Exception e) {
            result.ForeColor = Color.Firebrick;
            result.Text = e.Message;
        }
    }

    internal void UpdateVolume(byte[] samples)
    {
        int peak = 0;
        for (int i = 0; i + 1 < samples.Length; i += 2)
            peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(samples, i)));
        volume.Value = Math.Min(100, (int)(Math.Sqrt(peak / 14000.0) * 100));
    }

    internal void Heard(string word)
    {
        result.ForeColor = teal;
        result.Text = String.Format("听到了 “{0}”    ·    第 {1} 次    {2:HH:mm:ss}\n可以继续试喊，关闭此窗口后恢复正常唤醒。", word, ++hits, DateTime.Now);
    }
}
