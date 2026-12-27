using System;
using System.IO;
using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using System.Threading;
using NAudio.Wave;

internal static class TestWake
{
    static byte[] Speech(string voice, string phrase, int rate)
    {
        using (var synth = new SpeechSynthesizer())
        using (var buffer = new MemoryStream()) {
            synth.SelectVoice(voice);
            synth.Rate = rate;
            synth.SetOutputToAudioStream(buffer, new SpeechAudioFormatInfo(16000, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
            synth.Speak(phrase);
            synth.SetOutputToNull();
            return buffer.ToArray();
        }
    }

    static bool Detect(WakeDetector detector, byte[] audio)
    {
        detector.Reset();
        var silence = new byte[32000];
        detector.Accept(silence, silence.Length);
        var block = new byte[2560];
        for (int i = 0; i < audio.Length; i += block.Length) {
            int size = Math.Min(block.Length, audio.Length - i);
            Buffer.BlockCopy(audio, i, block, 0, size);
            if (detector.Accept(block, size)) return true;
        }
        return detector.Accept(silence, silence.Length);
    }

    static int Microphone()
    {
        using (var detector = new WakeDetector())
        using (var mic = new WaveInEvent()) {
            mic.WaveFormat = new WaveFormat(16000, 16, 1);
            mic.DeviceNumber = -1;
            mic.BufferMilliseconds = 80;
            int frames = 0, peak = 0, hits = 0;
            mic.DataAvailable += delegate(object sender, WaveInEventArgs e) {
                for (int i = 0; i < e.BytesRecorded; i += 2)
                    peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(e.Buffer, i)));
                if (detector.Accept(e.Buffer, e.BytesRecorded)) hits++;
                frames++;
            };
            mic.StartRecording();
            Thread.Sleep(3000);
            mic.StopRecording();
            Console.WriteLine("Default microphone: {0} buffers, peak {1}, matches {2}", frames, peak, hits);
            return frames > 10 && peak > 0 ? 0 : 1;
        }
    }

    static int Main(string[] args)
    {
        Directory.SetCurrentDirectory(AppDomain.CurrentDomain.BaseDirectory);
        if (args.Length > 0 && args[0] == "--mic") return Microphone();
        const string en = "Microsoft Zira Desktop";
        const string zh = "Microsoft Huihui Desktop";
        if (args.Length > 0 && args[0] == "--custom") return CustomTests(en, zh);
        var score = args.Length > 0 ? Single.Parse(args[0]) : 1.5f;
        var threshold = args.Length > 1 ? Single.Parse(args[1]) : 0.25f;
        int failures = 0;
        using (var detector = new WakeDetector(score, threshold)) {
            failures += Check(detector, en, true, "Codex", "Hey Codex", "code decks");
            failures += Check(detector, en, false, "Code", "Hello computer", "Could you please open the window?", "Windows", "Context", "Cody", "complex", "The code is correct");
            failures += Check(detector, zh, true, "扣得克斯", "扣戴克斯", "扣德克斯", "科德克斯", "扣的克斯", "扣代克斯", "扣迪克斯", "口袋科四");
            failures += Check(detector, zh, false, "我在", "打开聊天", "可不可以", "口袋里", "扣多少", "可以开始了", "你好小助手", "你在做什么", "我想写一个小程序", "今天的天气怎么样");
            Console.WriteLine("Additional pronunciation probes (informational)");
            Check(detector, en, null, "Codec");
            Check(detector, zh, null, "Codex");
        }
        Console.WriteLine("Failed expectations: " + failures);
        return failures == 0 ? 0 : 1;
    }

    static int CustomTests(string en, string zh)
    {
        int failures = 0;
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".txt");
        try {
            using (var detector = new WakeDetector()) {
                foreach (string phrase in new [] { "小助手", "你好小智", "Hello Computer", "小爱同学", "你好 Jarvis" }) {
                    var custom = WakePhrase.Parse(phrase);
                    custom.Save(path);
                    var saved = WakePhrase.Load(path);
                    Console.WriteLine(saved.Text + " " + saved.Keyword);
                    if (saved.Keyword != custom.Keyword || saved.Text != phrase) failures++;
                    detector.SetPhrase(saved);
                    if (phrase != "你好 Jarvis") {
                        bool hit = Detect(detector, Speech(phrase == "Hello Computer" ? en : zh, phrase, 0));
                        if (!hit || detector.LastMatch != "Custom") {
                            Console.WriteLine("Missed custom phrase: " + phrase);
                            failures++;
                        }
                    }
                    if (!Detect(detector, Speech(en, "Codex", 0)) || detector.LastMatch != "Codex") {
                        Console.WriteLine("Default stopped working");
                        failures++;
                    }
                    if (Detect(detector, Speech(zh, "我在", 0))) failures++;
                }
                WakePhrase.None.Save(path);
                detector.SetPhrase(WakePhrase.Load(path));
                if (File.Exists(path) || Detect(detector, Speech(zh, "小爱同学", 0))) failures++;
                var sample = Speech(en, "Codex", 0);
                var padded = new byte[3 * 32000];
                Buffer.BlockCopy(sample, 0, padded, 16000, Math.Min(sample.Length, 64000));
                var readings = Pronunciation.Empty.Learn(padded);
                readings.Save(path);
                var loaded = Pronunciation.Load(path);
                if (loaded.Count != 1) failures++;
                detector.SetPhrase(WakePhrase.Parse("小助手"), loaded);
                if (!Detect(detector, sample) || !Detect(detector, Speech(zh, "小助手", 0))) failures++;
                if (Detect(detector, Speech(zh, "我在", 0))) failures++;
                try { readings.Learn(new byte[96000]); failures++; }
                catch (ArgumentException) { }
                Pronunciation.Empty.Save(path);
                if (File.Exists(path)) failures++;
                Console.WriteLine("Pronunciation learning and reset tested");
                if (WakePhrase.Parse("  ") != WakePhrase.None) failures++;
                foreach (string invalid in new [] { "嗨", "qzxzxq", "x @X", "Codex", "1234", new string('天', 40) }) {
                    try { WakePhrase.Parse(invalid); failures++; }
                    catch (ArgumentException) { }
                }
            }
        } finally { File.Delete(path); }
        Console.WriteLine("Custom test failures: " + failures);
        return failures == 0 ? 0 : 1;
    }

    static int Check(WakeDetector detector, string voice, bool? expected, params string[] phrases)
    {
        int failures = 0;
        foreach (string phrase in phrases) {
            Console.Write(phrase + " ");
            foreach (int rate in new [] { -2, 0, 2 }) {
                bool detected = Detect(detector, Speech(voice, phrase, rate));
                if (expected.HasValue && detected != expected.Value) failures++;
                Console.Write(detected ? "Y" : "-");
            }
            Console.WriteLine();
        }
        return failures;
    }
}
