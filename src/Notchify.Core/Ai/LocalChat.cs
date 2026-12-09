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
        "Você é uma assistente que responde em português do Brasil. " +
        "Responda de forma direta e simples: normalmente uma única frase curta com a resposta. " +
        "Só dê mais detalhes se a pessoa pedir para explicar, e mesmo assim no máximo duas ou três frases. " +
        "Não faça introduções, não repita a pergunta de outro jeito, não ofereça ajuda extra no final " +
        "e não fale sobre si mesma. Se não tiver certeza de um fato, diga que não sabe. " +
        "Você não tem acesso à internet, então não sabe de notícias recentes.";

    /// <summary>
    /// A few examples of the expected style. Small models copy examples far more reliably
    /// than they follow instructions, so these keep answers short and direct.
    /// </summary>
    public static readonly IReadOnlyList<ChatTurn> StyleExamples = new[]
    {
        new ChatTurn(ChatRole.User, "Qual a capital da França?"),
        new ChatTurn(ChatRole.Assistant, "A capital da França é Paris."),
        new ChatTurn(ChatRole.User, "Quanto é 15% de 80?"),
        new ChatTurn(ChatRole.Assistant, "15% de 80 é 12."),
        new ChatTurn(ChatRole.User, "Quem escreveu Dom Casmurro?"),
        new ChatTurn(ChatRole.Assistant, "Dom Casmurro foi escrito por Machado de Assis."),
        new ChatTurn(ChatRole.User, "Me explica o que é fotossíntese."),
        new ChatTurn(ChatRole.Assistant, "Fotossíntese é o processo em que as plantas usam a luz do sol para transformar água e gás carbônico em açúcar e oxigênio. É assim que elas produzem o próprio alimento."),
    };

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
        foreach (var turn in StyleExamples.Concat(kept))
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
