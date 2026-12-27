using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SherpaOnnx;

// An optional, local set of phoneme sequences for the word Codex.
internal sealed class Pronunciation
{
    internal static readonly Pronunciation Empty = new Pronunciation(new string[0]);
    private readonly string[] variants;
    internal int Count { get { return variants.Length; } }

    private Pronunciation(string[] variants) { this.variants = variants; }

    internal string Keywords(WakePhrase phrase)
    {
        var lines = new List<string>();
        if (phrase != WakePhrase.None) lines.Add(phrase.Keyword);
        foreach (var phones in variants) lines.Add(phones + " :2.15 #0.16 @Codex");
        return String.Join("/", lines);
    }

    private static bool Valid(string[] phones)
    {
        // Reject silence, very short sounds, unrelated speech and model directives.
        if (phones.Length < 5 || phones.Length > 11) return false;
        var allowed = new HashSet<string>(File.ReadLines("tokens.txt").Select(l => l.Split(' ')[0]));
        if (phones.Any(p => !allowed.Contains(p) || p.StartsWith("<"))) return false;
        return new [] { "K", "k", "G", "g" }.Contains(phones[0])
            && phones.Any(p => p == "d" || p == "D" || p == "t" || p == "T")
            && phones.Skip(phones.Length - 2).Any(p => p == "S" || p == "s" || p == "Z" || p == "z");
    }

    internal Pronunciation Learn(byte[] audio)
    {
        var config = Activator.CreateInstance<OnlineRecognizerConfig>();
        config.FeatConfig.SampleRate = WakeDetector.SampleRate;
        config.FeatConfig.FeatureDim = 80;
        config.ModelConfig = WakeDetector.Model();
        config.DecodingMethod = "modified_beam_search";
        config.MaxActivePaths = 8;
        config.BlankPenalty = 1.5f;
        config.EnableEndpoint = 0;
        using (var recognizer = new OnlineRecognizer(config))
        using (var stream = recognizer.CreateStream()) {
            var samples = new float[audio.Length / 2 + WakeDetector.SampleRate];
            for (int i = 0; i < audio.Length / 2; i++)
                samples[i] = BitConverter.ToInt16(audio, 2 * i) / 32768f;
            stream.AcceptWaveform(WakeDetector.SampleRate, samples);
            stream.InputFinished();
            while (recognizer.IsReady(stream)) recognizer.Decode(stream);
            var phones = recognizer.GetResult(stream).Tokens;
            if (!Valid(phones))
                throw new ArgumentException("没有听清完整的 Codex。请靠近麦克风，点学习后只读一次，读出结尾的 ks 音。");
            return new Pronunciation(new [] { String.Join(" ", phones) }.Concat(variants).Distinct().Take(3).ToArray());
        }
    }

    internal static Pronunciation Load(string path)
    {
        if (!File.Exists(path)) return Empty;
        return new Pronunciation(File.ReadLines(path).Where(p => Valid(p.Split(' '))).Distinct().Take(3).ToArray());
    }

    internal void Save(string path)
    {
        WakePhrase.SaveText(path, String.Join(Environment.NewLine, variants));
    }
}
