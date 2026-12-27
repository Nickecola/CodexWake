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
    internal string LastMatch { get; private set; }

    internal WakeDetector(float score = 1.5f, float threshold = 0.25f)
    {
        var config = Activator.CreateInstance<KeywordSpotterConfig>();
        config.FeatConfig.SampleRate = SampleRate;
        config.FeatConfig.FeatureDim = 80;
        config.ModelConfig.Transducer.Encoder = "encoder-epoch-13-avg-2-chunk-16-left-64.int8.onnx";
        config.ModelConfig.Transducer.Decoder = "decoder-epoch-13-avg-2-chunk-16-left-64.onnx";
        config.ModelConfig.Transducer.Joiner = "joiner-epoch-13-avg-2-chunk-16-left-64.int8.onnx";
        config.ModelConfig.Tokens = "tokens.txt";
        config.ModelConfig.NumThreads = 1;
        config.ModelConfig.Provider = "cpu";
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
        SetPhrase(phrase);
    }

    internal void SetPhrase(WakePhrase next)
    {
        var replacement = next == WakePhrase.None ? spotter.CreateStream() : spotter.CreateStream(next.Keyword);
        if (replacement == null || replacement.Handle == IntPtr.Zero)
            throw new InvalidOperationException("无法加载唤醒词，请换个读音再试。");
        if (stream != null) stream.Dispose();
        stream = replacement;
        phrase = next;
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
                LastMatch = match;
                Reset();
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
