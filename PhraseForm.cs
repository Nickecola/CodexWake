using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class PhraseForm : Form
{
    private readonly TextBox text = new TextBox();
    private readonly Label result = new Label();
    private readonly ProgressBar volume = new ProgressBar();
    private readonly Action<WakePhrase, Pronunciation, bool> apply;
    private readonly Button learn, reset, test, save;
    private readonly Label count;
    private readonly ComboBox target = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
    private bool IsSkydive { get { return target.SelectedIndex == 1; } }
    private Pronunciation readings;
    private byte[] recording;
    private int recordedBytes;
    private bool processing;
    private readonly Color teal = Color.FromArgb(13, 112, 105);
    private int hits;

    internal PhraseForm(WakePhrase saved, Pronunciation previous,
        Action<WakePhrase, Pronunciation, bool> apply, bool listening)
    {
        this.apply = apply;
        readings = previous;
        Text = "Codex 语音唤醒";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Font = new Font("Microsoft YaHei UI", 10);
        BackColor = Color.White;
        ForeColor = Color.FromArgb(26, 46, 50);
        ClientSize = new Size(478, 426);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);

        var title = Caption("自定义唤醒词", 22, 18, 430, 35);
        title.Font = new Font(Font.FontFamily, 15, FontStyle.Bold);
        Caption("下方的额外唤醒词用于 Codex。说 Skydive 可单独打开它。", 23, 57, 440, 27);
        text.SetBounds(26, 94, 338, 34);
        text.Font = new Font(Font.FontFamily, 12);
        text.Text = saved.Text;
        Controls.Add(text);
        var clear = MakeButton("清空", 374, 92, 78);
        clear.Click += (s, e) => { text.Clear(); text.Focus(); };
        Caption("建议用 3 至 6 个汉字，例如“小助手”，也可用 Hello Luna。", 23, 134, 445, 26);
        target.Items.AddRange(new object[] { "Codex", "Skydive" });
        target.SelectedIndex = 0;
        target.SetBounds(26, 176, 110, 32);
        Controls.Add(target);
        learn = MakeButton("学习我的读法", 146, 173, 126);
        reset = MakeButton("重置读法", 282, 173, 105);
        count = Caption("", 398, 181, 64, 26);
        target.SelectedIndexChanged += (s, e) => UpdateCount();
        learn.Click += (s, e) => {
            recording = new byte[3 * WakeDetector.SampleRate * 2];
            recordedBytes = 0;
            SetBusy(true);
            result.ForeColor = teal;
            result.Text = "请现在说一次 " + target.Text + "。";
        };
        reset.Click += (s, e) => {
            readings = readings.Clear(IsSkydive);
            TryApply(false);
            UpdateCount();
        };
        UpdateCount();
        Caption("先选应用再学习。每次听 3 秒，每个应用可保留 3 种读法。", 23, 217, 447, 27);
        volume.SetBounds(26, 255, 426, 8);
        Controls.Add(volume);
        result.SetBounds(23, 276, 434, 72);
        Controls.Add(result);
        result.Text = listening ? "现在可以试喊 Codex 或 Skydive。修改后点“试喊”测试新词。\n此窗口打开时只显示识别结果，不会启动应用。" :
            "监听已暂停。可以先保存唤醒词，恢复监听后再试喊。";
        test = MakeButton("试喊", 26, 363, 100);
        test.Enabled = learn.Enabled = listening;
        test.Click += (s, e) => TryApply(false);
        var cancel = MakeButton("取消", 254, 363, 92);
        cancel.Click += (s, e) => Close();
        save = MakeButton("保存", 358, 363, 94);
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
            apply(candidate, readings, save);
            if (save) { Close(); return; }
            hits = 0;
            result.ForeColor = teal;
            result.Text = "请试喊 Codex、Skydive" + (candidate == WakePhrase.None ? "" : " 或 “" + candidate.Text + "”") +
                "。\n这里只测试识别，点“保存”后生效。";
        } catch (Exception e) {
            result.ForeColor = Color.Firebrick;
            result.Text = e.Message;
        }
    }

    private void UpdateCount()
    {
        count.Text = (IsSkydive ? readings.SkydiveCount : readings.Count) + " / 3";
    }

    private void SetBusy(bool busy)
    {
        target.Enabled = learn.Enabled = save.Enabled = test.Enabled = reset.Enabled = !busy;
    }

    internal void InputStopped()
    {
        if (recording != null) {
            recording = null;
            SetBusy(false);
        }
        volume.Value = 0;
        learn.Enabled = test.Enabled = false;
        result.Text = "麦克风已暂停。恢复监听后再试喊。";
    }

    internal bool HandleAudio(byte[] samples)
    {
        int peak = 0;
        for (int i = 0; i + 1 < samples.Length; i += 2)
            peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(samples, i)));
        volume.Value = Math.Min(100, (int)(Math.Sqrt(peak / 14000.0) * 100));
        if (processing) return true;
        if (recording == null) {
            if (!learn.Enabled) {
                test.Enabled = learn.Enabled = true;
                result.Text = "麦克风已恢复。请试喊 Codex 或 Skydive。";
            }
            return false;
        }
        int bytes = Math.Min(recording.Length - recordedBytes, samples.Length);
        Buffer.BlockCopy(samples, 0, recording, recordedBytes, bytes);
        recordedBytes += bytes;
        result.Text = "请现在说一次 " + target.Text + "。剩余 " +
            ((recording.Length - recordedBytes) / 32000.0).ToString("0.0") + " 秒。\n声音仅在本机内存里处理，不保存录音。";
        if (recordedBytes == recording.Length) FinishLearning(recording);
        return true;
    }

    private async void FinishLearning(byte[] sample)
    {
        recording = null;
        processing = true;
        result.Text = "正在分析这次读法…";
        try {
            bool skydive = IsSkydive;
            var learned = await Task.Run(() => readings.Learn(sample, skydive));
            if (IsDisposed) return;
            apply(WakePhrase.Parse(text.Text), learned, false);
            readings = learned;
            UpdateCount();
            hits = 0;
            result.ForeColor = teal;
            result.Text = "已学到读法。再喊一次 " + target.Text + " 测试，或再学习一次。\n点“保存”保留读法，点“取消”放弃更改。";
        } catch (Exception e) {
            if (IsDisposed) return;
            result.ForeColor = Color.Firebrick;
            result.Text = e.Message;
        } finally {
            Array.Clear(sample, 0, sample.Length);
            processing = false;
            if (!IsDisposed) SetBusy(false);
        }
    }

    internal void Heard(string word)
    {
        result.ForeColor = teal;
        result.Text = String.Format("听到了 “{0}”    ·    第 {1} 次    {2:HH:mm:ss}\n可以继续试喊，关闭此窗口后恢复正常唤醒。", word, ++hits, DateTime.Now);
    }
}
