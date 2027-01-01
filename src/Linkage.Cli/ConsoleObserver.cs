namespace VrcTranslator.Cli;

internal sealed class ConsoleObserver(AppConfig config) : ISessionObserver
{
    private readonly object _lock = new();
    private bool _live;
    private bool _muteKnown;

    public void LoadingTranslator() => Write("正在加载本机翻译模型，第一次可能要几十秒…");
    public void Listening(string microphone)
    {
        if (microphone.Length > 0) Write($"正在听：{microphone}（{config.From}{(config.OnlySubtitles ? "，只出字幕" : $" → {config.To}")}），按 Ctrl+C 退出");
    }
    public void Level(float peak) { }
    public bool WantsHearing => !Console.IsOutputRedirected;
    public void Problem(string message) => Write("[!] " + message);

    public void Translated(Translated result) => Write($"""
        {(result.Original.Length > 0 ? $"{result.Original}\n  → {result.Text}" : result.Text)}
          （识别 {result.Source.RecognitionTime.TotalMilliseconds:0} ms，出第一个字 {result.FirstWord.TotalMilliseconds:0} ms，完成 {result.Total.TotalMilliseconds:0} ms）
        """);

    public void VrchatReceiving(bool receiving) => Write(receiving
        ? "VRChat 已经在接收了，译文会显示在聊天框里。"
        : $"[!] VRChat 没有在接收（端口 {config.Chatbox.Port}）。请确认 VRChat 已打开，并在圆盘菜单里启用了 OSC。");

    public void Muted(bool? muted)
    {
        if (muted != null && !_muteKnown) Write("已连上 VRChat：在游戏里静音时会暂停翻译。");
        else if (muted == null) Write("VRChat 断开了，先暂停翻译，连上后自动继续。");
        _muteKnown = muted != null;
        // Push-to-talk changes this with every sentence, so show it on the live line instead of filling the window.
        if (muted != null) Hearing(muted.Value ? "（VRChat 已静音，暂停翻译）" : "（正在听…）");
    }

    /// <summary>Shows the unfinished sentence on one line that keeps being replaced.</summary>
    public void Hearing(string text)
    {
        if (Console.IsOutputRedirected) return;
        lock (_lock)
        {
            // Chinese and Japanese characters are two columns wide; keep the end, where the news is.
            var room = Math.Max(10, Console.WindowWidth / 2 - 3);
            if (text.Length > room) text = "…" + text[^room..];
            Console.Write($"\r\x1b[2K\x1b[90m{text}\x1b[0m");
            _live = true;
        }
    }

    private void Write(string text)
    {
        lock (_lock)
        {
            if (_live) Console.Write("\r\x1b[2K");
            _live = false;
            Console.WriteLine(text);
        }
    }
}
