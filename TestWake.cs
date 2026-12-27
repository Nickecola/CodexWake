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
        if (args.Length > 0 && args[0] == "--skydive") return TestSkydive(en, zh, args.Length > 1 && args[1] == "--sensitive");
        if (args.Length > 0 && args[0] == "--dictation") return TestDictation(en, zh);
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

    static int TestSkydive(string en, string zh, bool sensitive)
    {
        int failures = 0;
        using (var detector = sensitive ? new WakeDetector(1.8f, 0.21f) : new WakeDetector()) {
            foreach (string phrase in new [] { "Skydive", "Sky Dive", "Hey Skydive", "斯凯戴夫", "斯盖戴夫" }) {
                Console.Write(phrase + " ");
                foreach (int rate in new [] { -2, 0, 2 }) {
                    bool hit = Detect(detector, Speech(phrase[0] < 128 ? en : zh, phrase, rate));
                    Console.Write((hit ? detector.LastMatch : "-") + " ");
                    if (!hit || detector.LastMatch != "Skydive") failures++;
                }
                Console.WriteLine();
            }
            failures += Check(detector, en, false, "Sky", "Dive", "Skyline", "The sky is blue", "Skype", "Drive");
            failures += Check(detector, zh, false, "打开网盘", "我在", "现在开始");
            failures += Check(detector, en, false, "SkyDrive");
            failures += Check(detector, zh, true, "Skydive");
            detector.SetPhrase(WakePhrase.Parse("小助手"));
            if (!Detect(detector, Speech(en, "Skydive", 0)) || detector.LastMatch != "Skydive") failures++;
            if (!Detect(detector, Speech(en, "Codex", 0)) || detector.LastMatch != "Codex") failures++;
            if (!Detect(detector, Speech(zh, "小助手", 0)) || detector.LastMatch != "Custom") failures++;
        }
        Console.WriteLine("Skydive failures: " + failures);
        return failures == 0 ? 0 : 1;
    }

    static int TestDictation(string en, string zh)
    {
        int failures = 0;
        string special = "中文 a+b &mode=work #?% /\n下一行";
        Uri draft = DraftLink.Create(special);
        string prefix = "codex://threads/new?mode=codex&prompt=";
        if (!draft.AbsoluteUri.StartsWith(prefix) ||
            draft.AbsoluteUri.Substring(prefix.Length).Contains("&") ||
            Uri.UnescapeDataString(draft.AbsoluteUri.Substring(prefix.Length)) != special ||
            DraftLink.Create("").AbsoluteUri != "codex://threads/new?mode=codex") failures++;
        var block = new byte[2560];
        using (var session = new Dictation()) {
            int steps = 0;
            while (!session.Accept(block) && steps < 100) steps++;
            if (steps < 85 || steps > 89 || session.Speaking || session.Finish().Length != 0) failures++;
            Console.WriteLine("Silence timeout at frame " + (steps + 1));
        }
        foreach (string voice in new [] { zh, en }) {
            byte[] data = Speech(voice, voice == zh ? "请帮我写一个计算器程序。" : "Please help me write a computer program.", 0);
            using (var session = new Dictation()) {
                bool finished = false;
                Array.Clear(block, 0, block.Length);
                for (int i = 0; i < 8; i++) session.Accept(block);
                for (int i = 0; !finished && i < data.Length; i += block.Length) {
                    Array.Clear(block, 0, block.Length);
                    Buffer.BlockCopy(data, i, block, 0, Math.Min(block.Length, data.Length - i));
                    finished = session.Accept(block);
                }
                Array.Clear(block, 0, block.Length);
                int trailing = 0;
                while (!finished && trailing++ < 35) finished = session.Accept(block);
                var samples = session.Finish();
                var text = Dictation.Transcribe(samples);
                Console.WriteLine("{0} / tail={1} / {2}", voice, trailing, text);
                if (!finished || !session.Speaking || text.IndexOf(voice == zh ? "计算器" : "program",
                    StringComparison.OrdinalIgnoreCase) < 0 || Array.Exists(samples, v => v != 0)) failures++;
            }
        }
        Console.WriteLine("Dictation failures: " + failures);
        return failures == 0 ? 0 : 1;
    }

    static int CustomTests(string en, string zh)
    {
        int failures = 0;
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".txt");
        var skyPath = path + ".sky";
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
                var sky = Speech(en, "Skydive", 0);
                Array.Clear(padded, 0, padded.Length);
                Buffer.BlockCopy(sky, 0, padded, 16000, Math.Min(sky.Length, 64000));
                readings = readings.Learn(padded, true);
                readings.Save(path, skyPath);
                var loaded = Pronunciation.Load(path, skyPath);
                if (loaded.Count != 1 || loaded.SkydiveCount != 1) failures++;
                if (loaded.Clear(true).Count != 1 || loaded.Clear(true).SkydiveCount != 0) failures++;
                if (loaded.Clear(false).SkydiveCount != 1 || loaded.Clear(false).Count != 0) failures++;
                detector.SetPhrase(WakePhrase.Parse("小助手"), loaded);
                if (!Detect(detector, sky) || detector.LastMatch != "Skydive") failures++;
                if (!Detect(detector, sample) || !Detect(detector, Speech(zh, "小助手", 0))) failures++;
                if (Detect(detector, Speech(zh, "我在", 0))) failures++;
                try { readings.Learn(new byte[96000]); failures++; }
                catch (ArgumentException) { }
                Pronunciation.Empty.Save(path, skyPath);
                if (File.Exists(path) || File.Exists(skyPath)) failures++;
                Console.WriteLine("Pronunciation learning and reset tested");
                if (WakePhrase.Parse("  ") != WakePhrase.None) failures++;
                foreach (string invalid in new [] { "嗨", "qzxzxq", "x @X", "Codex", "Skydive", "sky dive", "1234", new string('天', 40) }) {
                    try { WakePhrase.Parse(invalid); failures++; }
                    catch (ArgumentException) { }
                }
            }
        } finally { File.Delete(path); File.Delete(skyPath); }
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
