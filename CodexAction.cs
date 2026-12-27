using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Media;
using System.Speech.Synthesis;
using System.Threading.Tasks;
using Windows.System;

internal static class CodexAction
{
    private const string Package = "OpenAI.Codex_2p2nqsd0c76g0";

    internal static Task OpenSkydive()
    {
        // Only the Skydive Start menu entry requests background host activation.
        // Do not fall back to the codex URI handler, which raises the main window.
        var entry = new ProcessStartInfo(@"shell:AppsFolder\" + Package + "!Skydive") { UseShellExecute = true };
        using (Process.Start(entry)) { }
        return Task.CompletedTask;
    }

    internal static async Task OpenChat(string draft = "")
    {
        Uri link = DraftLink.Create(draft);
        // The beta and release packages can both register the codex protocol.
        try {
            var options = new LauncherOptions { TargetApplicationPackageFamilyName = Package };
            var launch = Launcher.LaunchUriAsync(link, options);
            var result = new TaskCompletionSource<bool>();
            launch.Completed = (op, status) => {
                try {
                    result.TrySetResult(status == Windows.Foundation.AsyncStatus.Completed && op.GetResults());
                } catch (Exception error) { result.TrySetException(error); }
            };
            if (await result.Task) return;
        } catch (Exception e) {
            Program.Log("Launcher: " + e.GetType().Name);
        }
        // Keep a private draft out of command-line arguments and third-party URI handlers.
        if (!String.IsNullOrEmpty(draft)) throw new InvalidOperationException("无法将草稿交给 Codex。");
        string alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", Package, "chatgpt-desktop.exe");
        var start = File.Exists(alias)
            ? new ProcessStartInfo(alias, link.AbsoluteUri) { UseShellExecute = false }
            : new ProcessStartInfo(link.AbsoluteUri) { UseShellExecute = true };
        using (Process.Start(start)) { }
    }

    internal static void Respond()
    {
        try {
            using (var synth = new SpeechSynthesizer()) {
                synth.SelectVoiceByHints(VoiceGender.Female, VoiceAge.NotSet, 0, new CultureInfo("zh-CN"));
                synth.SetOutputToDefaultAudioDevice();
                synth.Speak("我在。");
            }
        } catch (Exception e) {
            Program.Log("Voice: " + e.Message);
            SystemSounds.Asterisk.Play();
        }
    }
}
