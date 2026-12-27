using System;
using System.IO;
using System.Text.RegularExpressions;
using SherpaOnnx;

// One bounded utterance. Only the UI thread owns the VAD and the capture buffer.
internal sealed class Dictation : IDisposable
{
    private const int Rate = WakeDetector.SampleRate;
    internal const int WaitSeconds = 7;
    internal const int LimitSeconds = 30;
    private readonly VoiceActivityDetector vad;
    private readonly float[] audio = new float[(WaitSeconds + LimitSeconds) * Rate];
    private int length, onset = -1;
    internal int Level { get; private set; }
    internal bool Speaking { get { return onset >= 0; } }
    internal int SecondsLeft {
        get {
            int remaining = Speaking ? LimitSeconds * Rate - (length - onset) : WaitSeconds * Rate - length;
            return Math.Max(0, (remaining + Rate - 1) / Rate);
        }
    }

    internal Dictation()
    {
        if (!File.Exists("silero_vad.onnx") || !File.Exists("dictation.onnx") || !File.Exists("dictation.tokens"))
            throw new FileNotFoundException("语音输入模型缺失，请重新安装。");
        var config = Activator.CreateInstance<VadModelConfig>();
        config.SampleRate = Rate;
        config.Provider = "cpu";
        config.NumThreads = 1;
        config.SileroVad.Model = "silero_vad.onnx";
        config.SileroVad.WindowSize = 512;
        config.SileroVad.Threshold = 0.45f;
        config.SileroVad.MinSpeechDuration = 0.18f;
        config.SileroVad.MinSilenceDuration = 1.6f;
        config.SileroVad.MaxSpeechDuration = LimitSeconds + 1;
        vad = new VoiceActivityDetector(config, WaitSeconds + LimitSeconds + 2);
    }

    internal bool Accept(byte[] pcm)
    {
        int count = Math.Min(pcm.Length / 2, audio.Length - length);
        if (count == 0) return length == audio.Length;
        var block = new float[count];
        float peak = 0;
        for (int i = 0; i < count; i++) {
            block[i] = BitConverter.ToInt16(pcm, i * 2) / 32768f;
            peak = Math.Max(peak, Math.Abs(block[i]));
        }
        Level = Math.Min(100, (int)(Math.Sqrt(peak) * 155));
        Array.Copy(block, 0, audio, length, count);
        length += count;
        vad.AcceptWaveform(block);
        if (!Speaking && (vad.IsSpeechDetected() || !vad.IsEmpty())) onset = length;
        return !vad.IsEmpty() || SecondsLeft == 0 || length == audio.Length;
    }

    internal float[] Finish()
    {
        // Keep the first syllable even if it took VAD several frames to decide.
        if (!Speaking) return new float[0];
        int start = Math.Max(0, onset - Rate);
        var speech = new float[length - start];
        Array.Copy(audio, start, speech, 0, speech.Length);
        return speech;
    }

    // Load the larger recognizer only for actual speech. It is not needed at idle.
    internal static string Transcribe(float[] speech)
    {
        if (speech.Length == 0) return "";
        try {
            var config = Activator.CreateInstance<OfflineRecognizerConfig>();
            config.FeatConfig.SampleRate = Rate;
            config.FeatConfig.FeatureDim = 80;
            config.ModelConfig.Tokens = "dictation.tokens";
            config.ModelConfig.SenseVoice.Model = "dictation.onnx";
            config.ModelConfig.SenseVoice.Language = "auto";
            config.ModelConfig.SenseVoice.UseInverseTextNormalization = 1;
            config.ModelConfig.Provider = "cpu";
            config.ModelConfig.NumThreads = Math.Min(4, Environment.ProcessorCount);
            config.DecodingMethod = "greedy_search";
            using (var recognizer = new OfflineRecognizer(config))
            using (var stream = recognizer.CreateStream()) {
                stream.AcceptWaveform(Rate, speech);
                recognizer.Decode(stream);
                return Regex.Replace(stream.Result.Text ?? "", @"<\|[^|]*\|>", "").Trim();
            }
        } finally { Array.Clear(speech, 0, speech.Length); }
    }

    public void Dispose()
    {
        Array.Clear(audio, 0, audio.Length);
        vad.Dispose();
    }
}

internal static class DraftLink
{
    internal static Uri Create(string text)
    {
        const string url = "codex://threads/new?mode=codex";
        return new Uri(String.IsNullOrWhiteSpace(text) ? url : url + "&prompt=" + Uri.EscapeDataString(text));
    }
}
