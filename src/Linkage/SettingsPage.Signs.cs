using System.Windows;

namespace VrcTranslator;

/// <summary>The part of the settings about translating signs in the game.</summary>
public partial class SettingsPage
{
    /// <summary>Windows 10 and 11 both show their languages here.</summary>
    internal static void OpenLanguageSettings() => OpenPage("ms-settings:regionlanguage");

    private void OpenLanguageSettings(object sender, RoutedEventArgs e) => OpenLanguageSettings();

    private async void ShowSigns()
    {
        SignHotkeyInput.Text = _config.Signs.Hotkey;
        var installed = await Task.Run(SignLanguages.Installed);
        var advice = SignLanguages.Advice(installed, _config);
        var megabytes = new ModelFiles(_config.Speech.ModelDir).MissingMegabytes(ModelFiles.Signs);
        SignLanguagesText.Text = (megabytes == 0 ? "" : T($"第一次用的时候，会先问你要不要下载认字的模型（{megabytes} MB）。") + "\n") + T($"中文、英语、日语、韩语和用拉丁字母写的语言都能认。还认不出：{SignLanguages.Missing(installed)}。")
            + (advice == null ? "" : "\n" + advice + T("只要认字的话，安装时其他的勾都可以去掉。"));
        SignLanguagesButton.Visibility = advice == null ? Visibility.Collapsed : Visibility.Visible;
    }
}
