using System.Windows;

namespace VrcTranslator;

/// <summary>The part of the window that opens the two pages which help a player to set it up: the way to an API key, and their own AI.</summary>
public partial class MainWindow
{
    private UIElement? _beforeGuide;
    private UIElement? _beforeAi;
    private string _serviceBeforeAi = "";
    private bool _undecidedBeforeAi;
    private string _modelBeforeAi = "";
    /// <summary>What goes on translating when the player does not get the key for what the AI has suggested.</summary>
    private (string BaseUrl, string Model)? _worksWithoutKey;

    private void ConnectHelpers()
    {
        Settings.GetKeyRequested += service => OpenGuide(service, Settings);
        Settings.ChangeModeRequested += () => ShowServicePage(Settings);
        Settings.AiRequested += () => OpenAi(Settings);
        Settings.ActiveModelDeleting += async () =>
        {
            await StopAsync();
            if (_others != null)
            {
                _othersEnd = _others.StopAsync();
                (_others, _listener, _othersStatus, _overhearing) = (null, null, null, false);
            }
            await _othersEnd;
        };
        Settings.Downloaded += async () =>
        {
            // While the settings are open, closing them does this.
            if (Settings.Visibility == Visibility.Visible) return;
            Save();
            await RestartAsync();
        };
        Guide.Done += FinishGuide;
        Guide.Skipped += SkipGuide;
        Guide.AiRequested += (problem, trying) => OpenAi(Guide, problem, trying);
        Ai.Applied += UseAnswer;
        Ai.Closed += () =>
        {
            Ai.Visibility = Visibility.Collapsed;
            _beforeAi!.Visibility = Visibility.Visible;
        };
    }

    private void OpenGuide(Service service, UIElement? from = null)
    {
        _beforeGuide = from;
        _beforeService = null;
        _worksWithoutKey = null;
        ServicePage.Visibility = Settings.Visibility = MainPage.Visibility = Visibility.Collapsed;
        Guide.Open(_config, service);
        Guide.Visibility = Visibility.Visible;
    }

    private async void FinishGuide(Service service)
    {
        var back = _beforeGuide;
        _beforeGuide = null;
        _servicePrompt = ServicePrompt.None;
        _revertOnServiceBack = false;
        _languagesBefore = null;
        Guide.Visibility = Visibility.Collapsed;
        if (back == Settings)
        {
            ApplyTone();
            Settings.RefreshService();
            Save();
            Settings.Visibility = Visibility.Visible;
        }
        else OpenMain();
        if (MainPage.Visibility == Visibility.Visible) await RestartAsync();
        else await StopAsync();
    }

    private async void SkipGuide()
    {
        // A key that worked is kept, whatever button came after it.
        if (Guide.HasStoredKey)
        {
            FinishGuide(Service.Find(_config.Translation.BaseUrl)!);
            return;
        }
        if (_worksWithoutKey is { } old)
        {
            _worksWithoutKey = null;
            _config.Translation.SwitchTo(old.BaseUrl, old.Model);
            Save();
        }
        var back = _beforeGuide;
        var reverted = _revertOnServiceBack;
        _beforeGuide = null;
        _servicePrompt = ServicePrompt.None;
        if (reverted) RevertLanguages();
        Guide.Visibility = Visibility.Collapsed;
        if (back != null)
        {
            back.Visibility = Visibility.Visible;
            if (reverted)
            {
                ApplyOthers();
                ShowTalkHint();
            }
            if (back == MainPage) Arrange();
            return;
        }
        OpenMain();
        if (MainPage.Visibility == Visibility.Visible) await RestartAsync();
        else await StopAsync();
    }

    private void AskAiFirst(object sender, RoutedEventArgs e) => OpenAi(ServicePage);

    private void AskAiAboutNotice(object sender, RoutedEventArgs e) => OpenAi(MainPage, NoticeText.Text);

    private void OpenAi(UIElement from, string? problem = null, Service? trying = null)
    {
        (_beforeAi, _serviceBeforeAi, _undecidedBeforeAi, _modelBeforeAi) = (from, _config.Translation.BaseUrl, Undecided, _config.Translation.Model);
        from.Visibility = Visibility.Collapsed;
        Ai.Open(_config, problem, Undecided, trying);
        Ai.Visibility = Visibility.Visible;
    }

    /// <summary>Goes on with whatever the settings from the player's AI still need.</summary>
    private async void UseAnswer(SetupCode setup)
    {
        Ai.Visibility = Visibility.Collapsed;
        var language = Texts.Language;
        Wording.Use(_config.Interface.Language);
        if (Texts.Language != language) Settings.ShowLanguage();
        ShowLanguage();
        ApplyTone();
        if (_undecidedBeforeAi && setup.Chosen == null && _beforeAi != MainPage && !_config.OnlySubtitles)
        {
            // The question what translates is still open, and a model alone does not answer it.
            _config.Translation.Model = _config.Translation.SavedFor(_config.Translation.BaseUrl).Model = "";
            // The page would write what it still shows over the answer.
            if (_beforeAi == Settings) Settings.Open(_config);
            _beforeAi!.Visibility = Visibility.Visible;
            return;
        }
        _beforeService = null;
        _servicePrompt = ServicePrompt.None;
        _revertOnServiceBack = false;
        _languagesBefore = null;
        // What only translates can wait while nothing gets translated.
        var service = _config.OnlySubtitles ? null : Service.Find(_config.Translation.BaseUrl);
        var local = service == Service.BuiltIn ? LocalModel.InUse(_config) ?? LocalModel.Standard : null;
        var unsupportedTiny = local != null && (setup.Chosen == Service.BuiltIn || !_undecidedBeforeAi) && local.Package(_config) == null;
        var needsBuiltIn = local != null && !unsupportedTiny && (setup.Chosen == Service.BuiltIn || !_undecidedBeforeAi) && !local.IsReady(_config);
        // Ollama and its model may have to be set up in the settings.
        var needsOllama = service == Service.Ollama &&
            (_undecidedBeforeAi || service.BaseUrl != _serviceBeforeAi || _config.Translation.Model.Length == 0);
        if (setup.NeedsKey == null && !needsBuiltIn && !unsupportedTiny && !needsOllama)
        {
            if (local != null && setup.Chosen == Service.BuiltIn && _config.Translation.Model.Length == 0)
                _config.Translation.Model = _config.Translation.SavedFor(service!.BaseUrl).Model = local.Name;
            OpenMain();
        }
        else
        {
            // Closing before the download finishes leaves the first-use choice open.
            if ((needsBuiltIn || unsupportedTiny) && _undecidedBeforeAi)
                _config.Translation.Model = _config.Translation.SavedFor(service!.BaseUrl).Model = "";
            Save();
            if (setup.NeedsKey != null)
            {
                OpenGuide(setup.NeedsKey);
                if (!_undecidedBeforeAi) _worksWithoutKey = (_serviceBeforeAi, _modelBeforeAi);
            }
            else if (unsupportedTiny) ShowServicePage(prompt: ServicePrompt.UnsupportedLanguage);
            else if (needsBuiltIn) ShowTranslationSetup(local!);
            else SetUp(service!);
        }
        ApplyExtras();
        ApplyOthers();
        if (!CanHear(_config.From) || needsBuiltIn || unsupportedTiny ||
            setup.NeedsKey == null && !needsOllama && MainPage.Visibility != Visibility.Visible) await StopAsync();
        // Without a key for the new service, the old one goes on until the guide is finished.
        else if (setup.NeedsKey == null) await RestartAsync();
    }
}
