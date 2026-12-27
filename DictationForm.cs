using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

// A transient microphone indicator that never takes keyboard focus on its own.
internal sealed class DictationForm : Form
{
    private readonly Label heading = new Label();
    private readonly Label detail = new Label();
    private readonly ProgressBar meter = new ProgressBar();
    private readonly Button finish = new Button();
    private readonly TaskCompletionSource<float[]> result =
        new TaskCompletionSource<float[]>(TaskCreationOptions.RunContinuationsAsynchronously);
    private Dictation capture;
    internal bool Cancelled { get; private set; }
    protected override bool ShowWithoutActivation { get { return true; } }

    internal DictationForm()
    {
        Text = "Codex 语音输入";
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.White;
        Font = new Font("Microsoft YaHei UI", 10);
        ForeColor = Color.FromArgb(26, 46, 50);
        ClientSize = new Size(420, 146);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        heading.SetBounds(17, 12, 390, 30);
        heading.Font = new Font(Font.FontFamily, 13, FontStyle.Bold);
        heading.Text = "我在，准备听写…";
        meter.SetBounds(20, 48, 380, 7);
        detail.SetBounds(17, 65, 390, 24);
        detail.Text = "文字将填入新聊天，由你确认发送。";
        var cancel = new Button { Text = "取消" };
        cancel.SetBounds(221, 96, 84, 34);
        cancel.Click += (s, e) => Close();
        CancelButton = cancel;
        finish.SetBounds(316, 96, 84, 34);
        finish.Text = "完成";
        finish.Enabled = false;
        finish.FlatStyle = FlatStyle.Flat;
        finish.FlatAppearance.BorderSize = 0;
        finish.BackColor = Color.FromArgb(13, 112, 105);
        finish.ForeColor = Color.White;
        finish.Click += (s, e) => Finish();
        Controls.AddRange(new Control[] { heading, meter, detail, cancel, finish });
        Shown += (s, e) => {
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(area.Left + (area.Width - Width) / 2, area.Bottom - Height - 38);
        };
        FormClosed += (s, e) => {
            Cancelled = true;
            result.TrySetResult(null);
        };
    }

    internal Task<float[]> StartCapture()
    {
        if (Cancelled) return result.Task;
        capture = new Dictation();
        heading.Text = "请说话";
        finish.Enabled = true;
        return result.Task;
    }

    internal void Accept(byte[] pcm)
    {
        if (capture == null || Cancelled) return;
        try {
            bool done = capture.Accept(pcm);
            meter.Value = capture.Level;
            heading.Text = (capture.Speaking ? "正在听写" : "请说话") + "    " + capture.SecondsLeft + " 秒";
            detail.Text = "停顿 1.6 秒后转为草稿，不会自动发送。";
            if (done) Finish();
        } catch (Exception e) { result.TrySetException(e); }
    }

    private void Finish()
    {
        if (capture == null) return;
        float[] samples = capture.Finish();
        capture.Dispose();
        capture = null;
        finish.Enabled = false;
        meter.Value = 0;
        heading.Text = samples.Length == 0 ? "未听到语音，正在打开聊天…" : "正在本地转写…";
        detail.Text = "文字将填入新聊天，由你确认发送。";
        result.TrySetResult(samples);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && capture != null) {
            capture.Dispose();
            capture = null;
        }
        base.Dispose(disposing);
    }
}
