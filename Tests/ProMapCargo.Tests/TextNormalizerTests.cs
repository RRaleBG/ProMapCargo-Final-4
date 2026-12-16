using ProMapCargo.OfflineRouting;

namespace ProMapCargo.Tests;

public sealed class TextNormalizerTests
{
    [Theory]
    [InlineData("Нови Сад", "Novi Sad")]
    [InlineData("Ћуприја", "Ćuprija")]
    [InlineData("Џеп", "Džep")]
    [InlineData("Москва", "Moskva")]
    [InlineData("Ярославль", "Jaroslavl")]
    [InlineData("Київ", "Kijiv")]
    [InlineData("Ѓорче Петров", "Đorče Petrov")]
    [InlineData("Кичево", "Kičevo")]
    [InlineData("Novi Sad", "Novi Sad")]
    public void ToSerbianLatin_TransliteratesCyrillic(string input, string expected)
        => Assert.Equal(expected, TextNormalizer.ToSerbianLatin(input));

    [Theory]
    [InlineData("Нови Сад", "novi sad")]
    [InlineData("Čačak", "cacak")]
    [InlineData("Бул. краља Александра", "bul kralja aleksandra")]
    public void Key_MatchesLatinAndCyrillic(string input, string expected)
        => Assert.Equal(expected, TextNormalizer.Key(input));
}
