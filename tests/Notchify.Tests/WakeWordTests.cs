using Notchify.Core.Ai;

namespace Notchify.Tests;

public class WakeWordTests
{
    [Theory]
    [InlineData("Silex, qual é a capital da Austrália?", "Qual é a capital da Austrália")]
    [InlineData("Sílex qual é a capital da Austrália", "Qual é a capital da Austrália")]
    [InlineData("silex. Quanto é 17 vezes 23?", "Quanto é 17 vezes 23")]
    [InlineData("Ei, Silex, me conta uma piada.", "Me conta uma piada")]
    [InlineData("Ô Sílex, que horas são em Tóquio?", "Que horas são em Tóquio")]
    [InlineData("Celex, que dia é hoje?", "Que dia é hoje")]
    [InlineData("Si lex, toca uma música", "Toca uma música")]
    // What Whisper actually wrote when it heard "Silex" in our tests:
    [InlineData("SELECT, qual é a capital da Austrália", "Qual é a capital da Austrália")]
    [InlineData("selects, qual é a capital da Austrália?", "Qual é a capital da Austrália")]
    [InlineData("Selec, me contou uma curiosidade sobre o espaço.", "Me contou uma curiosidade sobre o espaço")]
    [InlineData("Selex, qual a hora?", "Qual a hora")]
    [InlineData("Cilex, conta 17 vezes 20 e 3.", "Conta 17 vezes 20 e 3")]
    [InlineData("Se elex, me conta uma curiosidade", "Me conta uma curiosidade")]
    [InlineData("H Celix, qual é a capital do Japão?", "Qual é a capital do Japão")]
    [InlineData("Silics, qual é a capital da Itália?", "Qual é a capital da Itália")]
    [InlineData("SILETS, qual é a capital da Itália", "Qual é a capital da Itália")]
    [InlineData("8 Celix, qual é a capital do Japão", "Qual é a capital do Japão")]
    // What Parakeet wrote for "Silex" in our tests:
    [InlineData("CX, quanto é 17 vezes 23?", "Quanto é 17 vezes 23")]
    [InlineData("A CLEX.", "")]
    [InlineData("8 CX.", "")]
    [InlineData("Silate, quem escreveu Dom Casmurro", "Quem escreveu Dom Casmurro")]
    [InlineData("Sirete, me conta uma curiosidade.", "Me conta uma curiosidade")]
    [InlineData("Eight CX.", "")]
    [InlineData("Cs, quanto é 17 vezes 23?", "Quanto é 17 vezes 23")]
    [InlineData("Silete, me conta uma curiosidade.", "Me conta uma curiosidade")]
    [InlineData("Siriek, qual é a capital do Japão?", "Qual é a capital do Japão")]
    [InlineData("SILEX!", "")]
    [InlineData("Silex.", "")]
    public void Wake_word_is_found_and_the_question_split_off(string heard, string question)
    {
        var m = WakeWord.Match(heard);
        Assert.True(m.Matched, heard);
        Assert.Equal(question, m.Question);
    }

    [Theory]
    [InlineData("Qual é a capital da Austrália?")]
    [InlineData("Sim, pode ser amanhã.")]
    [InlineData("Silas, vem jantar!")]
    [InlineData("Simplex é um método de otimização.")]
    [InlineData("Eu acho que o Silex é legal")]   // not at the start
    [InlineData("Obrigado por assistir.")]          // a typical Whisper hallucination on noise
    [InlineData("Selecione o arquivo e clique em abrir")]
    [InlineData("Sales e marketing")]
    [InlineData("Seleção brasileira jogou bem")]
    [InlineData("Alex, vem cá")]
    [InlineData("Se ele vier, me avisa")]
    [InlineData("Sim, como se diz bom dia em inglês?")]
    [InlineData("Sir, como se diz bom dia em inglês?")]
    [InlineData("Sexta-feira tem jogo")]
    [InlineData("")]
    [InlineData(null)]
    public void Ordinary_speech_does_not_wake_it(string? heard) =>
        Assert.False(WakeWord.Match(heard).Matched, heard);

    [Fact]
    public void Only_wake_word_means_wait_for_the_question()
    {
        var m = WakeWord.Match("Silex");
        Assert.True(m.Matched);
        Assert.False(m.HasQuestion);
    }

    [Theory]
    [InlineData("silex", "silex", 0)]
    [InlineData("celex", "silex", 2)]
    [InlineData("silas", "silex", 2)]
    public void Levenshtein_counts_edits(string a, string b, int d) => Assert.Equal(d, WakeWord.Levenshtein(a, b));

    [Theory]
    [InlineData("celex", "selex")]
    [InlineData("silecs", "silex")]
    [InlineData("zilex", "silex")]
    [InlineData("syllex", "sillex")]
    public void Phonetic_folds_sound_alike_spellings(string word, string folded) => Assert.Equal(folded, WakeWord.Phonetic(word));

    [Theory]
    [InlineData("H C X, qual é a capital do Japão?", "Qual é a capital do Japão")]
    [InlineData("estrel. Quanto é 2 mais 2?", "Quanto é 2 mais 2")]
    [InlineData("Sywat quanto 17 vezes 23?", "Quanto 17 vezes 23")]
    [InlineData("C#", "")]
    [InlineData("", "")]
    public void Garbled_wake_word_is_dropped_when_the_spotter_heard_it(string heard, string question) =>
        Assert.Equal(question, WakeWord.QuestionAfterGarbledWake(heard));
}
