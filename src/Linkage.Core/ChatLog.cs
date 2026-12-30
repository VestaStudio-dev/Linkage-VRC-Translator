namespace VrcTranslator;

/// <summary>Keeps what was said in one text file per day, on this PC only.</summary>
public static class ChatLog
{
    public static string Folder => Path.GetFullPath("history");

    /// <param name="who">Who said it, such as "我".</param>
    public static void Add(string who, string main, string sub)
    {
        Directory.CreateDirectory(Folder);
        var now = DateTime.Now;
        var text = $"{now:HH:mm:ss} {T($"{who}：{main.Replace('\n', ' ')}")}{(sub.Length > 0 ? T($"（{sub}）") : "")}{Environment.NewLine}";
        File.AppendAllText(Path.Combine(Folder, $"{now:yyyy-MM-dd}.txt"), text);
    }
}
