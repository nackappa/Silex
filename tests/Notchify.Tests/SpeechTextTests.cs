using Notchify.Core.Ai;

namespace Notchify.Tests;

public class SpeechTextTests
{
    [Fact]
    public void Markdown_lists_and_emoji_are_removed()
    {
        var spoken = SpeechText.ForSpeech("**Dicas** 😊\n- Beba água\n- Durma bem\n1. Caminhe");
        Assert.Equal("Dicas. Beba água. Durma bem. Caminhe.", spoken);
    }

    [Fact]
    public void Links_are_not_read_letter_by_letter() =>
        Assert.Equal("Veja o link na tela.", SpeechText.ForSpeech("Veja https://exemplo.com/abc?x=1"));

    [Fact]
    public void Long_answers_are_cut_at_a_sentence_end()
    {
        var text = string.Concat(Enumerable.Repeat("Esta é uma frase de exemplo. ", 60));
        var spoken = SpeechText.ForSpeech(text, maxChars: 200);
        Assert.True(spoken.Length <= 200);
        Assert.EndsWith(".", spoken);
    }

    [Fact]
    public void Empty_stays_empty() => Assert.Equal(string.Empty, SpeechText.ForSpeech("  \n "));
}
