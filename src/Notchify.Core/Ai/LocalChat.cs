using System.Text;

namespace Notchify.Core.Ai;

public enum ChatRole
{
    User,
    Assistant,
}

public readonly record struct ChatTurn(ChatRole Role, string Text);

/// <summary>The model file the app downloads on first use (pinned to an exact revision and hash).</summary>
public sealed record LocalModelInfo(string FileName, string Url, long SizeBytes, string Sha256, string DisplayName)
{
    /// <summary>
    /// Qwen3 1.7B (Apache-2.0), 8-bit GGUF from the official Qwen repository: small enough for
    /// any recent PC, good in Portuguese, free to download and redistribute.
    /// </summary>
    public static readonly LocalModelInfo Default = new(
        "Qwen3-1.7B-Q8_0.gguf",
        "https://huggingface.co/Qwen/Qwen3-1.7B-GGUF/resolve/90862c4b9d2787eaed51d12237eafdfe7c5f6077/Qwen3-1.7B-Q8_0.gguf",
        1_834_426_016,
        "061b54daade076b5d3362dac252678d17da8c68f07560be70818cace6590cb1a",
        "Qwen3 1.7B");
}

/// <summary>
/// Builds prompts in the ChatML format used by Qwen models and cleans what comes back.
/// Pure logic, unit-tested.
/// </summary>
public static class LocalChat
{
    public const string EndOfTurn = "<|im_end|>";

    public const string SystemPrompt =
        "Você é uma assistente que responde perguntas em português do Brasil. " +
        "Responda direto ao ponto, de forma curta, clara e simpática (no máximo alguns parágrafos curtos). " +
        "Não fale sobre si mesma nem explique como sabe as coisas, a menos que perguntem. " +
        "Se não tiver certeza de um fato, diga isso em vez de inventar. " +
        "Você não tem acesso à internet, então não sabe de notícias recentes.";

    /// <summary>
    /// Prompt for the next answer. Keeps only the most recent turns that fit in
    /// <paramref name="maxChars"/> (a cheap proxy for the context window) and turns
    /// Qwen3's thinking mode off with an empty think block, so answers start right away.
    /// </summary>
    public static string BuildPrompt(IReadOnlyList<ChatTurn> history, string question, int maxChars = 6000)
    {
        var kept = new List<ChatTurn>();
        var budget = maxChars - question.Length;
        for (var i = history.Count - 1; i >= 0 && budget > 0; i--)
        {
            budget -= history[i].Text.Length;
            if (budget < 0) break;
            kept.Insert(0, history[i]);
        }
        // Never start the kept history with a dangling assistant turn.
        while (kept.Count > 0 && kept[0].Role == ChatRole.Assistant) kept.RemoveAt(0);

        var sb = new StringBuilder();
        sb.Append("<|im_start|>system\n").Append(SystemPrompt).Append(EndOfTurn).Append('\n');
        foreach (var turn in kept)
        {
            sb.Append("<|im_start|>").Append(turn.Role == ChatRole.User ? "user" : "assistant").Append('\n')
              .Append(Sanitize(turn.Text)).Append(EndOfTurn).Append('\n');
        }
        sb.Append("<|im_start|>user\n").Append(Sanitize(question)).Append(EndOfTurn).Append('\n');
        sb.Append("<|im_start|>assistant\n<think>\n\n</think>\n\n");
        return sb.ToString();
    }

    /// <summary>Removes control tokens a user might type, so they can't break the prompt structure.</summary>
    public static string Sanitize(string text) =>
        text.Replace("<|im_start|>", string.Empty).Replace(EndOfTurn, string.Empty).Trim();

    /// <summary>Cleans the streamed answer for display (end token, stray think tags, extra spacing).</summary>
    public static string CleanAnswer(string raw)
    {
        var text = raw.Replace(EndOfTurn, string.Empty);
        var thinkEnd = text.IndexOf("</think>", StringComparison.Ordinal);
        if (thinkEnd >= 0) text = text[(thinkEnd + "</think>".Length)..];
        text = text.Replace("<think>", string.Empty);
        return text.Trim();
    }
}
