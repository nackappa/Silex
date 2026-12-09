using System.IO;
using Notchify.Core;

namespace Notchify.App.Ai;

/// <summary>
/// The voice models, downloaded once into %LOCALAPPDATA%\Notchify\models\voice the first
/// time the voice assistant is turned on. All are freely licensed and pinned by hash:
/// Silero VAD (MIT), Whisper (MIT) exported by sherpa-onnx, and Piper pt-BR voices whose
/// training data is CC0.
/// </summary>
public static class VoiceModels
{
    public const string DefaultVoice = "faber-medium";

    public const string VadFile = "silero_vad.onnx";
    public const string WhisperFolder = "whisper-base";
    public const string WhisperEncoder = "base-encoder.int8.onnx";
    public const string WhisperDecoder = "base-decoder.int8.onnx";
    public const string WhisperTokens = "base-tokens.txt";

    // Keyword spotter (streaming zipformer, Apache-2.0): listens for "Silex" continuously and cheaply.
    public const string KwsFolder = "kws";
    public const string KwsEncoder = "encoder-epoch-12-avg-2-chunk-16-left-64.int8.onnx";
    public const string KwsDecoder = "decoder-epoch-12-avg-2-chunk-16-left-64.onnx";
    public const string KwsJoiner = "joiner-epoch-12-avg-2-chunk-16-left-64.int8.onnx";
    public const string KwsTokens = "tokens.txt";

    /// <summary>Ways "Silex" can be spelled with the model's sub-word units (all map to one keyword).</summary>
    public static readonly string[] SilexKeywords =
    {
        "▁S I LE X @SILEX", "▁S IL E X @SILEX", "▁SE LE X @SILEX", "▁SEE ▁LE X @SILEX", "▁S I L E X @SILEX",
        "▁S E LE X @SILEX", "▁C E LE X @SILEX", "▁SE L E X @SILEX", "▁S I LE K S @SILEX", "▁SEE L E X @SILEX",
    };

    private const string Release = "https://github.com/k2-fsa/sherpa-onnx/releases/download/";

    private static readonly ModelFile Vad = new(Release + "asr-models/silero_vad.onnx", 643_854,
        "9e2449e1087496d8d4caba907f23e0bd3f78d91fa552479bb9c23ac09cbb1fd6");

    // Whisper "base": fast on any CPU (~0.5 s per sentence) and good with Portuguese questions.
    private static readonly ModelFile Whisper = new(Release + "asr-models/sherpa-onnx-whisper-base.tar.bz2", 207_557_382,
        "911b2083efd7c0dca2ac3b358b75222660dc09fb716d64fbfc417ba6c99ff3de");

    private static readonly ModelFile Kws = new(Release + "kws-models/sherpa-onnx-kws-zipformer-gigaspeech-3.3M-2024-01-01.tar.bz2", 17_626_723,
        "f170013b4716e41b62b9bfd809687c207cef798ef9bc6534d524e17af9b6561a");

    /// <summary>Selectable neural voices (Piper, pt-BR, CC0 data).</summary>
    public static readonly IReadOnlyDictionary<string, (string Label, ModelFile File)> Voices = new Dictionary<string, (string, ModelFile)>
    {
        ["faber-medium"] = ("Faber", new(Release + "tts-models/vits-piper-pt_BR-faber-medium.tar.bz2", 67_183_065,
            "7add3f923ad6bc25ca8a192805fd1a64d1b3893e4611c4a9719545a825039a83")),
        ["cadu-medium"] = ("Cadu", new(Release + "tts-models/vits-piper-pt_BR-cadu-medium.tar.bz2", 67_207_562,
            "aba78157d4b89acc17ddef15a70f4b2474f4c189d4de6035002ac7fec9d5d303")),
        ["jeff-medium"] = ("Jeff", new(Release + "tts-models/vits-piper-pt_BR-jeff-medium.tar.bz2", 67_207_052,
            "da4c870fc7b20600c74261b3e1dd1c816da2ce063e18c46e1f2cd86dea88f3f0")),
    };

    public static string Root => Path.Combine(AppPaths.ModelsDirectory, "voice");
    public static string VoiceDirectory(string voice) => Path.Combine(Root, "voices", voice);

    public static bool IsReady(string voice) =>
        File.Exists(Path.Combine(Root, VadFile))
        && File.Exists(Path.Combine(Root, WhisperFolder, WhisperEncoder))
        && File.Exists(Path.Combine(Root, KwsFolder, KwsEncoder))
        && File.Exists(Path.Combine(VoiceDirectory(voice), $"pt_BR-{voice}.onnx"));

    /// <summary>Approximate size of what still has to be downloaded.</summary>
    public static long PendingBytes(string voice)
    {
        long total = 0;
        if (!File.Exists(Path.Combine(Root, VadFile))) total += Vad.SizeBytes;
        if (!File.Exists(Path.Combine(Root, WhisperFolder, WhisperEncoder))) total += Whisper.SizeBytes;
        if (!File.Exists(Path.Combine(Root, KwsFolder, KwsEncoder))) total += Kws.SizeBytes;
        if (!File.Exists(Path.Combine(VoiceDirectory(voice), $"pt_BR-{voice}.onnx"))) total += Voices[voice].File.SizeBytes;
        return total;
    }

    /// <summary>Downloads and unpacks whatever is missing. Reports overall progress 0..1.</summary>
    public static async Task<string> EnsureAsync(string voice, Action<double> progress, CancellationToken ct)
    {
        var root = Root;
        Directory.CreateDirectory(root);
        var total = Math.Max(1, PendingBytes(voice));
        long done = 0;
        IProgress<long> Track() { var start = done; return new Progress<long>(b => progress(Math.Clamp((start + b) / (double)total, 0, 1))); }

        if (!File.Exists(Path.Combine(root, VadFile)))
        {
            await ModelDownloader.DownloadAsync(Vad, root, Track(), ct);
            done += Vad.SizeBytes;
        }

        var whisperDir = Path.Combine(root, WhisperFolder);
        if (!File.Exists(Path.Combine(whisperDir, WhisperEncoder)))
        {
            var archive = await ModelDownloader.DownloadAsync(Whisper, root, Track(), ct);
            done += Whisper.SizeBytes;
            // Keep only the quantised model and tokens (skips the float weights).
            await Task.Run(() => ModelDownloader.ExtractTarBz2(archive, whisperDir,
                name => name is WhisperEncoder or WhisperDecoder or WhisperTokens), ct);
            File.Delete(archive);
        }

        var kwsDir = Path.Combine(root, KwsFolder);
        if (!File.Exists(Path.Combine(kwsDir, KwsEncoder)))
        {
            var archive = await ModelDownloader.DownloadAsync(Kws, root, Track(), ct);
            done += Kws.SizeBytes;
            await Task.Run(() => ModelDownloader.ExtractTarBz2(archive, kwsDir,
                name => name is KwsEncoder or KwsDecoder or KwsJoiner or KwsTokens), ct);
            File.Delete(archive);
        }

        var voiceDir = VoiceDirectory(voice);
        if (!File.Exists(Path.Combine(voiceDir, $"pt_BR-{voice}.onnx")))
        {
            var archive = await ModelDownloader.DownloadAsync(Voices[voice].File, root, Track(), ct);
            await Task.Run(() => ModelDownloader.ExtractTarBz2(archive, voiceDir), ct);
            File.Delete(archive);
        }

        progress(1);
        return root;
    }
}
