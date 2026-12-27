using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using NAudio.Wave;

internal sealed class WakeTray : ApplicationContext
{
    private readonly Control ui = new Control();
    private readonly Timer timer = new Timer { Interval = 500 };
    private readonly NotifyIcon tray = new NotifyIcon();
    private readonly ContextMenuStrip menu = new ContextMenuStrip();
    private readonly ToolStripMenuItem status = new ToolStripMenuItem { Enabled = false };
    private readonly ToolStripMenuItem pause = new ToolStripMenuItem("暂停监听");
    private readonly ToolStripMenuItem startup = new ToolStripMenuItem("登录时启动");
    private readonly ToolStripMenuItem sensitive = new ToolStripMenuItem("提高灵敏度");
    private readonly ToolStripMenuItem dictate = new ToolStripMenuItem("唤醒 Codex 后自动语音输入");
    private readonly string noDictation = Path.Combine(Program.Data, "disable-dictation");
    private DictationForm dictation;
    private long captureStart;
    private int operation;
    private readonly string sensitivityFile = Path.Combine(Program.Data, "sensitive");
    private readonly string phraseFile = Path.Combine(Program.Data, "wake-phrase.txt");
    private readonly string profileFile = Path.Combine(Program.Data, "codex-phones.txt");
    private readonly string skydiveProfileFile = Path.Combine(Program.Data, "skydive-phones.txt");
    private Pronunciation profile = Pronunciation.Empty, trial = Pronunciation.Empty;
    private WakePhrase saved = WakePhrase.None, active = WakePhrase.None;
    private PhraseForm editor;
    private readonly Icon icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly System.Threading.WaitHandle stop, show;
    private WaveInEvent input;
    private WakeDetector detector;
    private bool paused, locked, suspended, closing, announced, busy, waitingForInput;
    private long retryAt, lastBuffer, blockedUntil, streamStart;
    private int failures, quietFrames;

    [DllImport("Wtsapi32.dll", CharSet = CharSet.Unicode)]
    private static extern bool WTSQuerySessionInformation(IntPtr server, int sessionId, int infoClass,
        out IntPtr data, out int size);
    [DllImport("Wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr data);

    private static bool SessionLocked()
    {
        // WTSSessionInfoEx level 1, x64. The union starts on an 8-byte boundary.
        IntPtr data;
        int size;
        if (!WTSQuerySessionInformation(IntPtr.Zero, -1, 25, out data, out size)) return false;
        try {
            return size >= 20 && Marshal.ReadInt32(data) == 1 &&
                (Marshal.ReadInt32(data, 12) != 0 || Marshal.ReadInt32(data, 16) == 0);
        } finally { WTSFreeMemory(data); }
    }

    internal WakeTray(System.Threading.WaitHandle stop, System.Threading.WaitHandle show, bool announce)
    {
        this.stop = stop;
        this.show = show;
        announced = !announce;
        ui.CreateControl();
        menu.Items.Add(status);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("自定义唤醒词与试喊…", null, (s, e) => EditPhrase());
        menu.Items.Add(dictate);
        menu.Items.Add("测试回应并新建聊天", null, (s, e) => Wake(true));
        menu.Items.Add("测试打开 Skydive", null, (s, e) => Wake(true, true));
        menu.Items.Add(pause);
        menu.Items.Add(sensitive);
        menu.Items.Add(startup);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (s, e) => ExitThread());
        dictate.Checked = !File.Exists(noDictation);
        dictate.Click += (s, e) => {
            try {
                if (dictate.Checked) File.WriteAllText(noDictation, "1");
                else File.Delete(noDictation);
                dictate.Checked = !dictate.Checked;
                if (!dictate.Checked) CancelPendingWake();
            } catch (Exception error) { Notice(error.Message); }
        };
        pause.Click += (s, e) => {
            paused = !paused;
            pause.Text = paused ? "恢复监听" : "暂停监听";
            RefreshInput();
        };
        sensitive.Checked = File.Exists(sensitivityFile);
        sensitive.Click += (s, e) => {
            try {
                if (sensitive.Checked) File.Delete(sensitivityFile);
                else File.WriteAllText(sensitivityFile, "1");
                sensitive.Checked = !sensitive.Checked;
                StopInput();
                if (detector != null) detector.Dispose();
                detector = null;
                RefreshInput();
            } catch (Exception error) { Notice(error.Message); }
        };
        startup.Checked = File.Exists(Program.Startup);
        startup.Click += (s, e) => {
            try {
                if (File.Exists(Program.Startup)) File.Delete(Program.Startup);
                else File.Copy(Program.Shortcut, Program.Startup);
            } catch (Exception error) { Notice(error.Message); }
            startup.Checked = File.Exists(Program.Startup);
        };
        tray.Icon = icon;
        tray.ContextMenuStrip = menu;
        tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) menu.Show(Cursor.Position); };
        tray.Visible = true;
        try { active = saved = WakePhrase.Load(phraseFile); }
        catch (Exception) { Notice("自定义唤醒词读取失败，仍可使用 Codex。请重新设置。"); }
        try { trial = profile = Pronunciation.Load(profileFile, skydiveProfileFile); }
        catch (Exception) { Notice("个人读法读取失败，已使用内置发音。"); }
        SystemEvents.SessionSwitch += OnSession;
        SystemEvents.PowerModeChanged += OnPower;
        locked = SessionLocked();
        timer.Tick += Tick;
        timer.Start();
        RefreshInput();
    }

    private void EditPhrase()
    {
        if (busy) CancelPendingWake();
        if (editor != null) {
            editor.WindowState = FormWindowState.Normal;
            editor.Show();
            editor.Activate();
            return;
        }
        editor = new PhraseForm(saved, profile, ApplyPhrase, ListeningAllowed && input != null);
        editor.FormClosed += (sender, e) => {
            Program.Log("Test window closed");
            editor = null;
            if (closing) return;
            active = saved;
            trial = profile;
            if (detector != null) detector.SetPhrase(saved, profile);
            blockedUntil = clock.ElapsedMilliseconds + 500;
            if (input != null) ShowListening();
        };
        editor.Show();
        // A hidden startup can override the first ShowWindow call on Windows.
        if (!editor.Visible) editor.Show();
        editor.Activate();
        Program.Log("Test window opened, visible=" + editor.Visible);
        if (input != null) State("试喊模式 · 不会新建聊天");
    }

    private void ApplyPhrase(WakePhrase phrase, Pronunciation readings, bool save)
    {
        if (detector != null) detector.SetPhrase(phrase, readings);
        active = phrase;
        trial = readings;
        if (save) {
            phrase.Save(phraseFile);
            readings.Save(profileFile, skydiveProfileFile);
            saved = phrase;
            profile = readings;
            Notice(saved == WakePhrase.None ? "已保存设置，正在监听 Codex 和 Skydive。" : "设置已保存，自定义词用于唤醒 Codex。");
        }
    }

    private void ShowListening()
    {
        if (editor != null) State("试喊模式 · 不会新建聊天");
        else State("正在监听 Codex、Skydive" + (saved == WakePhrase.None ? "" : " 和 “" + saved.Text + "”"));
    }

    private void Notice(string message)
    {
        tray.ShowBalloonTip(3500, "Codex 语音唤醒", message, ToolTipIcon.Info);
    }

    private void State(string message)
    {
        string tooltip = "Codex 语音唤醒 · " + message;
        tray.Text = tooltip.Length > 63 ? tooltip.Substring(0, 62) + "…" : tooltip;
        status.Text = message;
        tray.Icon = ListeningAllowed ? icon : SystemIcons.Information;
    }

    private bool ListeningAllowed { get { return !paused && !locked && !suspended && !closing; } }

    private void OnSession(object sender, SessionSwitchEventArgs e)
    {
        Post(() => {
            switch (e.Reason) {
                case SessionSwitchReason.SessionLock:
                case SessionSwitchReason.ConsoleDisconnect:
                case SessionSwitchReason.RemoteDisconnect:
                    locked = true; break;
                case SessionSwitchReason.SessionUnlock:
                    locked = false; break;
                case SessionSwitchReason.ConsoleConnect:
                case SessionSwitchReason.RemoteConnect:
                    locked = SessionLocked(); break;
                default: return;
            }
            RefreshInput();
        });
    }

    private void OnPower(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.StatusChange) return;
        Post(() => {
            suspended = e.Mode == PowerModes.Suspend;
            if (!suspended) locked = SessionLocked();
            RefreshInput();
        });
    }

    private void Post(Action action)
    {
        try { ui.BeginInvoke(action); }
        catch (InvalidOperationException) { /* UI disposed during shutdown */ }
    }

    private void Tick(object sender, EventArgs args)
    {
        if (stop.WaitOne(0)) { ExitThread(); return; }
        if (show.WaitOne(0)) EditPhrase();
        if (!ListeningAllowed) return;
        if (input == null && clock.ElapsedMilliseconds >= retryAt) RefreshInput();
        else if (input != null && clock.ElapsedMilliseconds - lastBuffer > 5000)
            Retry("No microphone data");
    }

    private void RefreshInput()
    {
        StopInput();
        if (!ListeningAllowed) {
            State(paused ? "已暂停" : "等待解锁或唤醒");
            Program.Log("Microphone released");
            return;
        }
        State("正在连接麦克风");
        try {
            if (detector == null) {
                detector = sensitive.Checked ? new WakeDetector(1.8f, 0.21f) : new WakeDetector();
            }
            detector.SetPhrase(active, trial);
            input = new WaveInEvent {
                DeviceNumber = -1, WaveFormat = new WaveFormat(WakeDetector.SampleRate, 16, 1),
                BufferMilliseconds = 80, NumberOfBuffers = 4
            };
            input.DataAvailable += Audio;
            input.RecordingStopped += Stopped;
            waitingForInput = true;
            quietFrames = 0;
            streamStart = lastBuffer = clock.ElapsedMilliseconds;
            input.StartRecording();
        } catch (Exception e) { Retry(e.Message); }
    }

    private void Retry(string reason)
    {
        StopInput();
        State("麦克风暂不可用，正在重试");
        retryAt = clock.ElapsedMilliseconds + 5000;
        if (++failures == 1) {
            Program.Log("Input error: " + reason);
            Notice("未能读取麦克风，将自动重试。请检查默认输入设备和麦克风权限。");
        }
    }

    private void StopInput()
    {
        CancelPendingWake();
        if (input == null) return;
        if (editor != null) editor.InputStopped();
        var old = input;
        input = null;
        old.DataAvailable -= Audio;
        old.RecordingStopped -= Stopped;
        try { old.Dispose(); } catch (Exception e) { Program.Log("Close input: " + e.Message); }
    }

    private void Stopped(object sender, StoppedEventArgs e)
    {
        Post(() => {
            if (input == sender) Retry(e.Exception == null ? "Device stopped" : e.Exception.Message);
        });
    }

    private void Audio(object sender, WaveInEventArgs e)
    {
        // NAudio reuses this buffer. Serialize recognition and disposal on the UI thread.
        var data = new byte[e.BytesRecorded];
        Buffer.BlockCopy(e.Buffer, 0, data, 0, data.Length);
        long captured = clock.ElapsedMilliseconds;
        Post(() => {
            if (sender != input || !ListeningAllowed || data.Length == 0) return;
            if (waitingForInput) {
                waitingForInput = false;
                failures = 0;
                ShowListening();
                Program.Log("Listening on default microphone");
                if (!announced) {
                    announced = true;
                    Notice("说 “Codex” 新建聊天，说 “Skydive” 打开 Skydive。");
                }
            }
            lastBuffer = captured;
            if (dictation != null && captured >= captureStart) {
                dictation.Accept(data);
                return;
            }
            if (editor != null && editor.HandleAudio(data)) return;
            if (busy || (editor == null && captured < blockedUntil) || clock.ElapsedMilliseconds - captured > 1000) return;
            try {
                // Periodically release long-lived decoding history at a quiet point.
                if (captured - streamStart > 300000) {
                    quietFrames = Quiet(data) ? quietFrames + 1 : 0;
                    if (quietFrames >= 6 || captured - streamStart > 900000) {
                        detector.Reset();
                        streamStart = captured;
                        quietFrames = 0;
                    }
                }
                if (detector.Accept(data, data.Length)) {
                    string match = detector.LastMatch;
                    if (editor != null) editor.Heard(match == "Custom" ? active.Text : match);
                    else Wake(false, match == "Skydive");
                }
            } catch (Exception error) { Retry(error.Message); }
        });
    }

    private static bool Quiet(byte[] data)
    {
        for (int i = 0; i + 1 < data.Length; i += 2)
            if (Math.Abs((int)BitConverter.ToInt16(data, i)) > 700) return false;
        return true;
    }

    private void CancelPendingWake()
    {
        operation++;
        if (dictation != null && !dictation.IsDisposed) dictation.Close();
    }

    private async void Wake(bool manual, bool skydive = false)
    {
        if (busy || locked || suspended || closing || editor != null || SessionLocked()) return;
        int request = ++operation;
        bool fallback = false;
        busy = true;
        blockedUntil = clock.ElapsedMilliseconds + 4000;
        Program.Log(manual ? "Manual test" : "Wake word detected");
        try {
            if (skydive) {
                await Task.WhenAll(CodexAction.OpenSkydive(), Task.Run((Action)CodexAction.Respond));
                Program.Log("Skydive requested");
                return;
            }
            if (!dictate.Checked || !ListeningAllowed || input == null) {
                await Task.WhenAll(CodexAction.OpenChat(), Task.Run((Action)CodexAction.Respond));
                Program.Log("New chat requested");
                return;
            }
            captureStart = Int64.MaxValue;
            dictation = new DictationForm();
            dictation.Show();
            State("语音输入中");
            await Task.Run((Action)CodexAction.Respond);
            if (request != operation || dictation.Cancelled || SessionLocked()) return;
            // Ignore queued audio from the spoken acknowledgement.
            captureStart = clock.ElapsedMilliseconds + 80;
            float[] audio = await dictation.StartCapture();
            if (audio == null || request != operation || dictation.Cancelled) return;
            string draft = await Task.Run(() => Dictation.Transcribe(audio));
            if (request != operation || dictation.Cancelled || !ListeningAllowed || SessionLocked()) return;
            dictation.Hide();
            await CodexAction.OpenChat(draft);
            Program.Log(draft.Length == 0 ? "New chat requested (silence)" : "Dictation draft requested");
        } catch (Exception error) {
            Program.Log("Wake error: " + error.GetType().Name);
            if (request == operation && !closing && !SessionLocked()) {
                Notice(skydive ? "无法直接打开 Skydive。请检查 Windows 开始菜单中是否有 Skydive。" :
                    "语音输入未完成。请检查麦克风和 Codex 桌面应用。");
                fallback = !skydive && dictation != null && !dictation.Cancelled;
            }
        } finally {
            if (dictation != null) dictation.Dispose();
            dictation = null;
            busy = false;
            blockedUntil = Math.Max(blockedUntil, clock.ElapsedMilliseconds + 500);
            if (ListeningAllowed && input != null) ShowListening();
        }
        if (fallback && request == operation && ListeningAllowed && !SessionLocked()) {
            try { await CodexAction.OpenChat(); }
            catch (Exception e) { Program.Log("Launch failed: " + e.GetType().Name); }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !closing) {
            closing = true;
            if (editor != null) editor.Close();
            SystemEvents.SessionSwitch -= OnSession;
            SystemEvents.PowerModeChanged -= OnPower;
            timer.Dispose();
            StopInput();
            if (detector != null) detector.Dispose();
            tray.Visible = false;
            tray.Dispose();
            menu.Dispose();
            icon.Dispose();
            ui.Dispose();
            Program.Log("Stopped");
        }
        base.Dispose(disposing);
    }
}
