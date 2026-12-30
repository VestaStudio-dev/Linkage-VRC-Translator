namespace VrcTranslator.Tests;

public class CurrentProxyTests
{
    [Theory]
    [InlineData("http://192.168.1.20:1234/v1")]
    [InlineData("ws://10.0.0.5/heart")]
    [InlineData("http://localhost:11434/v1")]
    public void Nothing_unencrypted_at_home_goes_through_a_proxy(string url) =>
        Assert.Null(new CurrentProxy().GetProxy(new Uri(url)));

    [Theory]
    [InlineData("https://api.example.com/v1", "127.0.0.1:7890", "", "http://127.0.0.1:7890/")]
    [InlineData("https://api.example.com/v1", "http=a:1;https=b:2;socks=c:3", "", "http://b:2/")]
    [InlineData("wss://api.example.com/v1", "http=a:1;https=b:2;socks=c:3", "", "http://b:2/")]
    [InlineData("ws://api.example.com/v1", "http=a:1;https=b:2;socks=c:3", "", "http://a:1/")]
    [InlineData("wss://api.example.com/v1", "http=a:1", "", null)]
    [InlineData("ws://api.example.com/v1", "https=b:2", "", null)]
    [InlineData("https://api.example.com/v1", "socks=127.0.0.1:1080", "", "socks5://127.0.0.1:1080")]
    [InlineData("https://api.example.com/v1", "http=a:1", "", null)]
    [InlineData("https://api.example.com/v1", "http://a:1", "", "http://a:1/")]
    [InlineData("https://api.example.com/v1", "", "", null)]
    [InlineData("https://api.example.com/v1", "a:1", "localhost;*.example.com;<local>", null)]
    [InlineData("https://api.example.com/v1", "a:1", "example.com;192.168.*", "http://a:1/")]
    public void Follows_what_is_set_in_Windows(string url, string servers, string exceptions, string? expected) =>
        Assert.Equal(expected is null ? null : new Uri(expected), CurrentProxy.Choose(new Uri(url), servers, exceptions));

    [Theory]
    [InlineData("http://localhost:11434/v1")]
    [InlineData("http://127.0.0.1:11434/v1")]
    public void Never_sends_what_stays_on_this_PC_through_a_proxy(string address) =>
        Assert.True(new CurrentProxy().IsBypassed(new Uri(address)));
}
