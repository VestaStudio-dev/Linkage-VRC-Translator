using System.Diagnostics;

namespace VrcTranslator.Tests;

public class EchoTests
{
    [Fact]
    public void What_was_read_aloud_is_known_again_when_the_microphone_hears_it()
    {
        var echo = new Echo();
        Assert.False(IsEcho(echo, "Do you want to go to another world?"));
        Read(echo, "Do you want to go to another world?");
        Assert.True(IsEcho(echo, "do you want to go to another world"));
        Assert.True(IsEcho(echo, "Do you want to go to an other word."));
        Assert.True(IsEcho(echo, "go to another world"));
        Assert.False(IsEcho(echo, "你想去别的地图吗？"));
        Assert.False(IsEcho(echo, "I would rather stay here with you."));
        Assert.False(IsEcho(echo, "do"));
        for (var i = 0; i < 5; i++) Read(echo, $"Something else, number {i}");
        Assert.False(IsEcho(echo, "Do you want to go to another world?"));
    }

    [Fact]
    public void Before_and_afterwards_the_player_can_say_the_same()
    {
        var echo = new Echo();
        var before = Stopwatch.GetTimestamp() - 1;
        echo.Started("Hello everyone, nice to meet you!");
        Assert.False(echo.IsEcho("Hello everyone", before));
        Assert.True(echo.IsEcho("Hello everyone", Stopwatch.GetTimestamp() + 60 * Stopwatch.Frequency));
        echo.Ended();
        Assert.True(echo.IsEcho("Hello everyone", Stopwatch.GetTimestamp() + Stopwatch.Frequency));
        Assert.False(echo.IsEcho("Hello everyone", Stopwatch.GetTimestamp() + 3 * Stopwatch.Frequency));

        echo.Started("Not to be heard.");
        echo.Forget();
        Assert.False(IsEcho(echo, "Not to be heard."));
    }

    private static bool IsEcho(Echo echo, string text) => echo.IsEcho(text, Stopwatch.GetTimestamp());

    private static void Read(Echo echo, string text)
    {
        echo.Started(text);
        echo.Ended();
    }
}
