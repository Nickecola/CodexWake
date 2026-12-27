using System;
using SherpaOnnx;

// All native file names are relative to the program directory, including on
// machines with a non-ASCII Windows profile name.
internal sealed class WakeDetector : IDisposable
{
    internal const int SampleRate = 16000;
    private readonly KeywordSpotter spotter;
    private OnlineStream stream;
    private WakePhrase phrase = WakePhrase.None;
    private Pronunciation pronunciation = Pronunciation.Empty;
    internal string LastMatch { get; private set; }

    internal static OnlineModelConfig Model()
    {
        var model = Activator.CreateInstance<OnlineModelConfig>();
        model.Transducer.Encoder = "encoder-epoch-13-avg-2-chunk-16-left-64.int8.onnx";
        model.Transducer.Decoder = "decoder-epoch-13-avg-2-chunk-16-left-64.onnx";
        model.Transducer.Joiner = "joiner-epoch-13-avg-2-chunk-16-left-64.int8.onnx";
        model.Tokens = "tokens.txt";
        model.NumThreads = 1;
        model.Provider = "cpu";
        return model;
    }

    internal WakeDetector(float score = 1.5f, float threshold = 0.25f)
    {
        var config = Activator.CreateInstance<KeywordSpotterConfig>();
        config.FeatConfig.SampleRate = SampleRate;
        config.FeatConfig.FeatureDim = 80;
        config.ModelConfig = Model();
        config.MaxActivePaths = 12;
        config.NumTrailingBlanks = 2;
        config.KeywordsScore = score;
        config.KeywordsThreshold = threshold;
        config.KeywordsFile = "keywords.txt";
        spotter = new KeywordSpotter(config);
        Reset();
    }

    internal void Reset()
    {
        SetPhrase(phrase, pronunciation);
    }

    internal void SetPhrase(WakePhrase next, Pronunciation readings = null)
    {
        readings = readings ?? Pronunciation.Empty;
        string extra = readings.Keywords(next);
        var replacement = extra.Length == 0 ? spotter.CreateStream() : spotter.CreateStream(extra);
        if (replacement == null || replacement.Handle == IntPtr.Zero)
            throw new InvalidOperationException("无法加载唤醒词，请换个读音再试。");
        if (stream != null) stream.Dispose();
        stream = replacement;
        phrase = next;
        pronunciation = readings;
    }

    internal bool Accept(byte[] bytes, int count)
    {
        var samples = new float[count / 2];
        for (int i = 0; i < samples.Length; ++i)
            samples[i] = BitConverter.ToInt16(bytes, 2 * i) / 32768f;
        stream.AcceptWaveform(SampleRate, samples);
        while (spotter.IsReady(stream)) {
            spotter.Decode(stream);
            string match = spotter.GetResult(stream).Keyword;
            if (!String.IsNullOrEmpty(match)) {
                Reset();
                // A competing SkyDrive pronunciation absorbs the near-homophone.
                if (match != "Codex" && match != "Skydive" && match != "Custom") return false;
                LastMatch = match;
                return true;
            }
        }
        return false;
    }

    public void Dispose()
    {
        if (stream != null) stream.Dispose();
        spotter.Dispose();
    }
}
