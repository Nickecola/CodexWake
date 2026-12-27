using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SherpaOnnx;

// Each built-in word has its own list of optional, local phoneme sequences.
internal sealed class Pronunciation
{
    internal static readonly Pronunciation Empty = new Pronunciation(new string[0], new string[0]);
    private readonly string[] variants;
    private readonly string[] skydiveVariants;
    internal int Count { get { return variants.Length; } }
    internal int SkydiveCount { get { return skydiveVariants.Length; } }

    private Pronunciation(string[] variants, string[] skydiveVariants)
    {
        this.variants = variants;
        this.skydiveVariants = skydiveVariants;
    }

    internal Pronunciation Clear(bool skydive)
    {
        return skydive ? new Pronunciation(variants, new string[0]) : new Pronunciation(new string[0], skydiveVariants);
    }

    internal string Keywords(WakePhrase phrase)
    {
        var lines = new List<string>();
        if (phrase != WakePhrase.None) lines.Add(phrase.Keyword);
        foreach (var phones in variants) lines.Add(phones + " :2.15 #0.16 @Codex");
        foreach (var phones in skydiveVariants) lines.Add(phones + " :2.15 #0.16 @Skydive");
        return String.Join("/", lines);
    }

    private static bool Valid(string[] phones, bool skydive)
    {
        // Reject silence, very short sounds, unrelated speech and model directives.
        if (phones.Length < 5 || phones.Length > 11) return false;
        var allowed = new HashSet<string>(File.ReadLines("tokens.txt").Select(l => l.Split(' ')[0]));
        if (phones.Any(p => !allowed.Contains(p) || p.StartsWith("<"))) return false;
        if (skydive)
            return (phones[0] == "S" || phones[0] == "s")
                && phones.Take(4).Any(p => p == "K" || p == "k" || p == "G" || p == "g")
                && phones.Any(p => p == "D" || p == "d" || p == "T" || p == "t")
                && !phones.Contains("R")
                && phones.Skip(phones.Length - 2).Any(p => p == "V" || p == "F" || p == "f");
        return new [] { "K", "k", "G", "g" }.Contains(phones[0])
            && phones.Any(p => p == "d" || p == "D" || p == "t" || p == "T")
            && phones.Skip(phones.Length - 2).Any(p => p == "S" || p == "s" || p == "Z" || p == "z");
    }

    internal Pronunciation Learn(byte[] audio, bool skydive = false)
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
            if (!Valid(phones, skydive))
                throw new ArgumentException(skydive
                    ? "没有听清 Skydive。请靠近麦克风，只说一次 Sky Dive，读清结尾的 v 音。"
                    : "没有听清完整的 Codex。请靠近麦克风，点学习后只读一次，读出结尾的 ks 音。");
            var updated = new [] { String.Join(" ", phones) }
                .Concat(skydive ? skydiveVariants : variants).Distinct().Take(3).ToArray();
            return skydive ? new Pronunciation(variants, updated) : new Pronunciation(updated, skydiveVariants);
        }
    }

    private static string[] ReadVariants(string path, bool skydive)
    {
        if (!File.Exists(path)) return new string[0];
        return File.ReadLines(path).Where(p => Valid(p.Split(' '), skydive)).Distinct().Take(3).ToArray();
    }

    internal static Pronunciation Load(string path, string skydivePath)
    {
        return new Pronunciation(ReadVariants(path, false), ReadVariants(skydivePath, true));
    }

    internal void Save(string path, string skydivePath)
    {
        WakePhrase.SaveText(path, String.Join(Environment.NewLine, variants));
        WakePhrase.SaveText(skydivePath, String.Join(Environment.NewLine, skydiveVariants));
    }
}
