using System.Text.Json;
using Nova.Core;
using Nova.Core.Store;
using Nova.Service;
using SherpaOnnx;

namespace Nova.Voice;

public sealed record SpeakerCheck(bool Verified, double Score, bool Active, string Reason);

/// <summary>
/// Optional on-device speaker verification (voiceprint ID) powered by sherpa-onnx.
/// Place a compatible ONNX speaker embedding model (e.g. 3dspeaker_speech_campplus_sv_en_voxceleb_16k.onnx)
/// in models/audio/speaker.onnx to enroll the owner's voice and guard spoken approvals / wake-word triggers.
/// </summary>
public sealed class SpeakerId : IDisposable
{
    readonly string _storePath;
    readonly Settings _settings;
    readonly Lock _gate = new();
    SpeakerEmbeddingExtractor? _extractor;
    float[]? _ownerEmbedding;
    int _samples;

    public SpeakerId(Settings settings, string? dataDir = null)
    {
        _settings = settings;
        _storePath = Path.Combine(dataDir ?? Paths.Data, "voice", "voiceprint.json");
        LoadProfile();
    }

    public static string ModelPath
    {
        get
        {
            foreach (var name in new[]
            {
                "speaker.onnx",
                "3dspeaker_speech_campplus_sv_en_voxceleb_16k.onnx",
                "wespeaker_en_voxceleb_resnet34_LM.onnx",
                "nemo_en_titanet_small.onnx",
            })
            {
                var p = Path.Combine(Paths.Models, "audio", name);
                if (File.Exists(p)) return p;
            }
            return Path.Combine(Paths.Models, "audio", "speaker.onnx");
        }
    }

    public static bool ModelInstalled => File.Exists(ModelPath);
    public bool Enrolled { get { lock (_gate) return _ownerEmbedding is { Length: > 0 }; } }
    public int EnrolledClips { get { lock (_gate) return _samples; } }
    public double Threshold => Math.Clamp(_settings.Number("voice.speaker.threshold", 0.60), 0.30, 0.92);
    /// <summary>off | approvals | strict</summary>
    public string Mode => _settings.Get("voice.speaker.mode", "approvals").ToLowerInvariant();
    public bool Ready => ModelInstalled && Enrolled && Mode != "off";

    public object Status() => new
    {
        modelInstalled = ModelInstalled,
        modelPath = ModelPath,
        enrolled = Enrolled,
        clips = EnrolledClips,
        mode = Mode,
        threshold = Threshold,
        active = Ready,
    };

    /// <summary>Computes normalized cosine similarity between two equal-length embeddings (-1..1).</summary>
    public static double Cosine(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length == 0 || a.Length != b.Length) return 0;
        double dot = 0, na = 0, nb = 0;
        for (int i = 0; i < a.Length; i++) { dot += a[i] * b[i]; na += a[i] * a[i]; nb += b[i] * b[i]; }
        var denom = Math.Sqrt(na) * Math.Sqrt(nb);
        return denom < 1e-12 ? 0 : Math.Clamp(dot / denom, -1, 1);
    }

    /// <summary>Running normalized average of embeddings so multi-clip enrollment stabilizes the voiceprint.</summary>
    public static float[] MergeEmbeddings(float[]? current, float[] incoming, int priorCount)
    {
        if (current == null || current.Length != incoming.Length || priorCount <= 0) return Normalize(incoming);
        var merged = new float[incoming.Length];
        for (int i = 0; i < merged.Length; i++) merged[i] = (current[i] * priorCount + incoming[i]) / (priorCount + 1);
        return Normalize(merged);
    }

    static float[] Normalize(float[] v)
    {
        double sum = 0;
        foreach (var x in v) sum += x * x;
        var n = Math.Sqrt(sum);
        var outV = new float[v.Length];
        if (n < 1e-12) return outV;
        for (int i = 0; i < v.Length; i++) outV[i] = (float)(v[i] / n);
        return outV;
    }

    void EnsureExtractor()
    {
        if (_extractor != null) return;
        if (!ModelInstalled) throw new InvalidOperationException("Speaker verification model isn't installed. Place a compatible ONNX model at models/audio/speaker.onnx.");
        var cfg = new SpeakerEmbeddingExtractorConfig { Model = ModelPath, NumThreads = 2, Debug = 0, Provider = "cpu" };
        _extractor = new SpeakerEmbeddingExtractor(cfg);
    }

    public float[] Extract(float[] samples, int sampleRate = Mic.Rate)
    {
        if (samples.Length < sampleRate / 2) throw new ArgumentException("Speak for at least half a second.");
        lock (_gate)
        {
            EnsureExtractor();
            using var stream = _extractor!.CreateStream();
            stream.AcceptWaveform(sampleRate, samples);
            stream.InputFinished();
            if (!_extractor.IsReady(stream)) throw new InvalidOperationException("Not enough speech to extract a voiceprint.");
            return _extractor.Compute(stream);
        }
    }

    /// <summary>Enrolls or refines the owner's voiceprint from an audio clip (16 kHz mono float PCM).</summary>
    public object Enroll(float[] samples, int sampleRate = Mic.Rate)
    {
        var emb = Extract(samples, sampleRate);
        lock (_gate)
        {
            _ownerEmbedding = MergeEmbeddings(_ownerEmbedding, emb, _samples);
            _samples++;
            SaveProfile();
            return new { enrolled = true, clips = _samples, dim = _ownerEmbedding.Length };
        }
    }

    /// <summary>Checks whether an audio clip matches the enrolled owner voiceprint.</summary>
    public SpeakerCheck Verify(float[] samples, int sampleRate = Mic.Rate)
    {
        float[]? target;
        lock (_gate) target = _ownerEmbedding;
        if (target == null || target.Length == 0) return new(true, 1.0, false, "no voiceprint enrolled");
        if (!ModelInstalled) return new(true, 1.0, false, "speaker model not installed");
        if (samples.Length < sampleRate * 2 / 5) return new(true, 0.0, false, "clip too short");
        try
        {
            var emb = Extract(samples, sampleRate);
            var score = Cosine(target, emb);
            var ok = score >= Threshold;
            return new(ok, Math.Round(score, 3), true, ok ? "owner voice verified" : $"voice mismatch ({score:0.00} < {Threshold:0.00})");
        }
        catch (Exception e)
        {
            Log.Error("speaker verify", e);
            return new(true, 0.0, false, "verification unavailable");
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _ownerEmbedding = null;
            _samples = 0;
            try { if (File.Exists(_storePath)) File.Delete(_storePath); } catch (IOException) { }
        }
    }

    sealed record ProfileData(int Clips, float[] Embedding);

    void SaveProfile()
    {
        if (_ownerEmbedding == null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(_storePath)!);
        File.WriteAllText(_storePath, JsonSerializer.Serialize(new ProfileData(_samples, _ownerEmbedding)));
    }

    void LoadProfile()
    {
        try
        {
            if (!File.Exists(_storePath)) return;
            var data = JsonSerializer.Deserialize<ProfileData>(File.ReadAllText(_storePath));
            if (data?.Embedding is { Length: > 0 } emb) { _ownerEmbedding = Normalize(emb); _samples = Math.Max(1, data.Clips); }
        }
        catch (Exception e) when (e is IOException or JsonException) { Log.Error("speaker load", e); }
    }

    public void Dispose() { lock (_gate) { _extractor?.Dispose(); _extractor = null; } }
}
