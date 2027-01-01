using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace VrcTranslator;

/// <summary>The part of the window for the first use: the speech model, and the ways to translate.</summary>
public partial class MainWindow
{
    private enum ServicePrompt { None, WantsTone, UnsupportedLanguage }
    private enum ServiceLayout { NarrowCard, Card, TightTable, WideTable }

    private static readonly Dictionary<string, ImageSource> TierPictures = [];

    private UsedLanguages? _languagesBefore;
    /// <summary>Whether these are only what most people with this Windows speak, and not what was chosen before.</summary>
    private bool _languagesGuessed;
    private UIElement? _beforeService;
    private LocalModel? _setupModel;
    private bool _setupFromLanguageChange;
    private bool _offersSmallModel;
    private ServicePrompt _servicePrompt;
    private bool _revertOnServiceBack;
    private ServiceLayout? _serviceLayout;
    private bool _comparing;
    private CancellationTokenSource? _download;
    /// <summary>Set when somebody wants to look around, or only to type, before the speech model is there.</summary>
    private bool _speechPutOff;

    private sealed record UsedLanguages(string From, string To, bool OnlySubtitles = false);

    /// <summary>Whoever only wants subtitles needs nothing that translates.</summary>
    private bool Undecided => !_config.OnlySubtitles && Tiers.IsUndecided(_config);

    private bool CanTranslate() => _config.OnlySubtitles || LocalModel.InUse(_config) is not { } model || model.IsReady(_config);

    /// <summary>Offers a missing speech or local translation model, or the table when the tiny model does not know a language.</summary>
    private bool ShowSetupIfNeeded()
    {
        _setupModel = null;
        _setupFromLanguageChange = _offersSmallModel = false;
        var local = Undecided || _config.OnlySubtitles ? null : LocalModel.InUse(_config);
        if (local != null && Tiers.UnsupportedLanguage(local, _config.From, _config.To) != null)
        {
            ShowServicePage(_languagesBefore != null ? MainPage : null, ServicePrompt.UnsupportedLanguage, revertOnBack: _languagesBefore != null);
            return true;
        }
        var (models, package) = (new ModelFiles(_config.Speech.ModelDir), ModelFiles.For(_config.From));
        if (!_speechPutOff && !models.Has(package))
        {
            ServicePage.Visibility = MainPage.Visibility = Visibility.Collapsed;
            SetupPage.Visibility = Visibility.Visible;
            ShowSpeechSetup(models, package);
            return true;
        }
        if (local != null && !local.IsReady(_config))
        {
            ShowTranslationSetup(local, fromLanguageChange: _languagesBefore != null);
            return true;
        }
        SetupPage.Visibility = ServicePage.Visibility = Visibility.Collapsed;
        MainPage.Visibility = Visibility.Visible;
        return false;
    }

    private void ShowSpeechSetup(ModelFiles models, ModelPackage package)
    {
        SetupTitle.Text = T("先让它听懂你说话");
        SetupText.Text = (package == ModelFiles.Fast
            ? T($"要下载 {package.Megabytes} MB 的语音模型，只要一次。")
            : T($"听懂{Languages.Name(_config.From)}要下载大一点的语音模型，{package.Megabytes} MB，只要一次。用的时候大约占 1.6 GB 内存。"))
            + "\n" + T("你的录音不会离开这台电脑。");
        ShowDownloadControls(T("下载语音模型"));
        var hasChanged = _languagesBefore != null && !_languagesGuessed;
        // Only the very first time, when both questions follow each other.
        SetupStep.Text = T("第 1 步，一共 2 步");
        SetupStep.Visibility = Undecided && !hasChanged && _beforeService == null ? Visibility.Visible : Visibility.Collapsed;

        // Somebody who only looked at another language must be able to go back without downloading.
        _languagesGuessed = !hasChanged && models.Has(ModelFiles.Fast);
        if (_languagesGuessed)
        {
            var usual = AppConfig.DefaultFor(Texts.Language);
            _languagesBefore = new(usual.From, _config.To == usual.From ? usual.To : _config.To, _config.OnlySubtitles);
        }
        // Windows is in a language that needs the large model, and not everybody wants that.
        _offersSmallModel = _languagesBefore == null && package != ModelFiles.Fast;
        SetupBack.Visibility = _languagesBefore == null && !_offersSmallModel ? Visibility.Collapsed : Visibility.Visible;
        SetupLater.Visibility = hasChanged ? Visibility.Collapsed : Visibility.Visible;
        if (_languagesBefore is { } before) SetupBack.Content = T($"不下载，换回{Languages.Name(before.From)}");
        else if (_offersSmallModel) SetupBack.Content = T($"我说{Languages.Name(AppConfig.DefaultFor(Texts.Language).From)}，只下载 {ModelFiles.Fast.Megabytes} MB");
    }

    /// <summary>Offers a local translation model on the same page as the speech model.</summary>
    private void ShowTranslationSetup(LocalModel model, bool fromLanguageChange = false)
    {
        var package = model.Package(_config);
        if (package == null)
        {
            ShowServicePage(_beforeService, ServicePrompt.UnsupportedLanguage, _revertOnServiceBack);
            return;
        }
        _setupModel = model;
        _setupFromLanguageChange = fromLanguageChange;
        ServicePage.Visibility = Settings.Visibility = MainPage.Visibility = Visibility.Collapsed;
        SetupPage.Visibility = Visibility.Visible;
        SetupStep.Visibility = SetupLater.Visibility = Visibility.Collapsed;

        var missing = new ModelFiles(_config.Speech.ModelDir).MissingMegabytes(package);
        var size = Tiers.FormatSize(missing > 0 ? missing : package.Megabytes);
        var expect = Tiers.QualityOf(model);
        SetupTitle.Text = T($"先下载“{Tiers.NameOf(model)}”模型");
        SetupText.Text = (fromLanguageChange
            ? T($"翻译{Languages.Name(_config.From)}和{Languages.WrittenName(_config.To)}还需要下载大约 {size}。{expect}。")
            : T($"大约 {size}，只要下载一次。{expect}。"))
            + "\n" + T("有了它，翻译就在这台电脑上完成，免费，不用注册，断网也能用。")
            + (Hardware.Detect().HasRoomForModel(_config.Chatbox.OnHeadset, model) ? ""
                : "\n\n" + T("你的电脑跑这个模型可能会有点慢，用 key 会更顺畅。想先试试也可以直接下载。"));
        ShowDownloadControls(T("下载翻译模型"));
        SetupBack.Visibility = Visibility.Visible;
        SetupBack.Content = fromLanguageChange && _languagesBefore is { } before
            ? BackToOldLanguageLabel(before)
            : T("换一种翻译方式");
    }

    private string BackToOldLanguageLabel(UsedLanguages before)
    {
        if (before.OnlySubtitles) return T("不下载，还是只出字幕");
        if (before.From != _config.From && before.To != _config.To) return T("不下载，换回原来的语言");
        var previous = before.From != _config.From ? Languages.Name(before.From) : Languages.WrittenName(before.To);
        return T($"不下载，换回{previous}");
    }

    private void ShowDownloadControls(string label)
    {
        SetupButton.Content = _download == null ? label : T("正在下载…");
        SetupButton.IsEnabled = _download == null;
        SetupProgress.Visibility = _download == null ? Visibility.Collapsed : Visibility.Visible;
        if (_download == null) SetupProgress.Value = 0;
        HideByHand();
        ShowMeanwhile();
    }

    /// <summary>
    /// The download takes a few minutes, just right to do what has to be done in VRChat. In a low window there is no
    /// room for the picture beside it.
    /// </summary>
    private void ShowMeanwhile()
    {
        SetupMeanwhile.Visibility = _download != null && Undecided ? Visibility.Visible : Visibility.Collapsed;
        if (IsLoaded) Arrange();
    }

    // ---- The table of ways to translate ----

    private ServiceLayout ServiceLayoutFor(double width) =>
        width >= 760 ? ServiceLayout.WideTable
        : width >= 640 ? ServiceLayout.TightTable
        : width >= 400 ? ServiceLayout.Card
        : ServiceLayout.NarrowCard;

    /// <summary>Updates the table's layout when the window crosses a width step.</summary>
    private void ArrangeService(double width, double height)
    {
        var effectiveWidth = width > 0 ? width : Width;
        var layout = ServiceLayoutFor(effectiveWidth);
        var narrow = layout == ServiceLayout.NarrowCard;
        var table = layout is ServiceLayout.TightTable or ServiceLayout.WideTable;

        ServiceBody.MaxWidth = table ? 960 : 460;
        ServiceBody.Margin = layout is ServiceLayout.NarrowCard or ServiceLayout.TightTable
            ? new Thickness(12, 8, 12, 16) : new Thickness(20, 8, 20, 16);
        ServiceBack.Margin = height < 460 ? new Thickness(0, 6, 0, 8) : new Thickness(0, 8, 0, 16);
        ServiceTitle.Margin = new Thickness(0, 0, 0, ServiceNote.Visibility == Visibility.Visible ? 6 : narrow ? 14 : 18);
        ServiceNote.Margin = new Thickness(0, 0, 0, narrow ? 12 : 16);
        (AiPicture.Height, AiPicture.Margin) = narrow ? (42, new Thickness(6, -18, -4, -4)) : (50, new Thickness(8, -24, -4, -4));
        AiButton.Margin = new Thickness(0, narrow ? 16 : 20, 0, 0);

        if (_serviceLayout != layout) ShowServiceChoices(layout);
    }

    /// <summary>Draws the tiers and top texts for the current languages, region and window width.</summary>
    private void ShowServiceChoices() => ShowServiceChoices(ServiceLayoutFor(ActualWidth > 0 ? ActualWidth : Width));

    private void ShowServiceChoices(ServiceLayout layout)
    {
        _serviceLayout = layout;
        var returning = _beforeService != null;
        // Whoever is new gets one good answer. The table is for those who want to know, or who are looking for another one.
        var hero = !returning && !_comparing && _servicePrompt == ServicePrompt.None;
        ServiceTitle.Text = returning ? T("换一种翻译方式") : hero ? T("推荐你用这个") : T("想用什么来翻译？");
        ServiceStep.Visibility = hero ? Visibility.Visible : Visibility.Collapsed;
        ServiceBack.Visibility = returning || _comparing ? Visibility.Visible : Visibility.Collapsed;
        Hero.Visibility = CompareButton.Visibility = hero ? Visibility.Visible : Visibility.Collapsed;
        TierList.Visibility = SpeechModelNote.Visibility = AiButton.Visibility = hero ? Visibility.Collapsed : Visibility.Visible;
        ServiceFooter.Visibility = returning ? Visibility.Collapsed : Visibility.Visible;
        if (hero) ShowHeroFacts();

        var note = _servicePrompt switch
        {
            ServicePrompt.WantsTone => T("语气要用下面有“语气”的档位。"),
            ServicePrompt.UnsupportedLanguage when Tiers.UnsupportedLanguage(LocalModel.Tiny, _config.From, _config.To) is { } language
                => T($"超轻量的模型不会{language}，选一个别的。"),
            _ => "",
        };
        ServiceNote.Text = note;
        ServiceNote.Visibility = note.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var narrow = layout == ServiceLayout.NarrowCard;
        ServiceTitle.Margin = new Thickness(0, 0, 0, note.Length > 0 ? 6 : narrow ? 14 : 18);

        var table = layout is ServiceLayout.TightTable or ServiceLayout.WideTable;
        var padX = layout == ServiceLayout.TightTable ? 10 : 14;
        TierHeader.Visibility = table && !hero ? Visibility.Visible : Visibility.Collapsed;
        // Option buttons have a 3 px border plus padX padding, so the header aligns with the row columns.
        TierHeader.Margin = new Thickness(3 + padX, 0, 3 + padX, 6);

        var tiers = Tiers.All(_config);
        TierList.Children.Clear();
        for (var i = 0; i < tiers.Count; i++)
            TierList.Children.Add(BuildTierRow(tiers[i], layout, padX, isFirst: i == 0));
    }

    /// <summary>What stops people everywhere else, and does not here.</summary>
    private void ShowHeroFacts()
    {
        HeroFacts.Children.Clear();
        foreach (var fact in new[] { T("不用注册"), T("不用 key"), T("不用下载"), T("不花钱") })
        {
            var pill = new Border
            {
                BorderBrush = (Brush)FindResource("Ink"),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(13),
                Padding = new Thickness(10, 3, 10, 4),
                Margin = new Thickness(3),
                Child = new TextBlock { Text = fact, FontSize = 13, FontWeight = FontWeights.Bold },
            };
            pill.SetResourceReference(Border.BackgroundProperty, "Field");
            HeroFacts.Children.Add(pill);
        }
    }

    private void ChooseHero(object sender, RoutedEventArgs e) => UseWithoutKey(Service.Open, Service.Open.DefaultModel);

    private void CompareTiers(object sender, RoutedEventArgs e) => Compare(true);

    private void Compare(bool comparing)
    {
        _comparing = comparing;
        ShowServiceChoices();
        ArrangeService(ActualWidth, ActualHeight);
        ServiceScroll.ScrollToTop();
    }

    private Button BuildTierRow(Tier tier, ServiceLayout layout, int padX, bool isFirst)
    {
        var table = layout is ServiceLayout.TightTable or ServiceLayout.WideTable;
        var narrow = layout == ServiceLayout.NarrowCard;
        var button = new Button
        {
            Style = (Style)FindResource("Option"),
            IsEnabled = tier.Available,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = table ? new Thickness(padX, 10, padX, 10) : narrow ? new Thickness(12, 10, 12, 10) : new Thickness(16, 12, 16, 12),
            Margin = new Thickness(0, isFirst ? 0 : table ? 8 : narrow ? 12 : 16, 0, 0),
            Content = table ? BuildTableRow(tier, layout == ServiceLayout.TightTable) : BuildCardRow(tier, narrow),
        };
        button.SetResourceReference(BackgroundProperty, tier.IsRecommended ? "Glow" : "Paper");
        AutomationProperties.SetName(button, tier.Name);
        AutomationProperties.SetHelpText(button, $"{tier.DotsLabel} {tier.Quality}");
        button.Click += (_, _) => ChooseTier(tier);
        return button;
    }

    private Grid BuildTableRow(Tier tier, bool tight)
    {
        var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var column in TierHeader.ColumnDefinitions)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = column.Width });

        // Column 0: cat picture, large name and status badges.
        var nameColumn = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        var titleRow = new DockPanel();
        var cat = new Sticker
        {
            Source = LoadPicture(tier.Picture),
            Height = tight ? 32 : 40,
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(cat, Dock.Left);
        titleRow.Children.Add(cat);
        titleRow.Children.Add(new TextBlock
        {
            Text = tier.Name,
            FontSize = tight ? 15 : 17,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center,
        });
        nameColumn.Children.Add(titleRow);
        if (BuildBadges(tier) is { } badges)
        {
            badges.Margin = new Thickness(0, 4, 0, 0);
            nameColumn.Children.Add(badges);
        }
        grid.Children.Add(nameColumn);

        // Column 1: download size.
        AddCell(grid, 1, CellText(tier.Download, marginRight: 6));

        // Column 2: quality dots and honest note.
        var quality = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        var dots = BuildDots(tier);
        dots.Margin = new Thickness(0, 0, 0, 4);
        quality.Children.Add(dots);
        quality.Children.Add(new TextBlock { Text = tier.Quality, FontSize = 12.5, LineHeight = 18, FontWeight = FontWeights.Normal });
        AddCell(grid, 2, quality);

        // Columns 3-6: speed, tone & slang, key, cost.
        AddCell(grid, 3, CellText(tier.Speed, marginRight: 6));
        AddCell(grid, 4, CellText(tier.ToneText, marginRight: 6, bold: tier.HasTone));
        AddCell(grid, 5, CellText(tier.KeyText, marginRight: 6));
        AddCell(grid, 6, CellText(tier.Cost, marginRight: 0));
        return grid;

        static void AddCell(Grid target, int column, UIElement content)
        {
            Grid.SetColumn(content, column);
            target.Children.Add(content);
        }

        static TextBlock CellText(string text, double marginRight, bool bold = false) => new()
        {
            Text = text,
            FontSize = 13,
            LineHeight = 19,
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, marginRight, 0),
        };
    }

    private StackPanel BuildCardRow(Tier tier, bool narrow)
    {
        var card = new StackPanel();
        var top = new DockPanel();
        // The cats look out over the upper edge of their card without touching the card above.
        var cat = new Sticker
        {
            Source = LoadPicture(tier.Picture),
            Height = narrow ? 44 : 52,
            Margin = narrow ? new Thickness(6, -18, -4, -4) : new Thickness(8, -24, -4, -4),
        };
        DockPanel.SetDock(cat, Dock.Right);
        top.Children.Add(cat);

        var header = new WrapPanel { VerticalAlignment = VerticalAlignment.Bottom };
        header.Children.Add(new TextBlock
        {
            Text = tier.Name,
            FontSize = 17,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 8, 2),
            VerticalAlignment = VerticalAlignment.Center,
        });
        var dots = BuildDots(tier);
        dots.Margin = new Thickness(0, 0, 8, 2);
        header.Children.Add(dots);
        if (BuildBadges(tier) is { } badges)
            foreach (UIElement badge in badges.Children.Cast<UIElement>().ToArray())
            {
                badges.Children.Remove(badge);
                header.Children.Add(badge);
            }
        top.Children.Add(header);
        card.Children.Add(top);

        card.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("Hint"),
            Foreground = (Brush)FindResource("Ink"),
            FontWeight = FontWeights.Normal,
            FontSize = 13.5,
            LineHeight = 20,
            Margin = new Thickness(0, 4, 0, 0),
            Text = tier.Quality,
        });

        var facts = new WrapPanel { Margin = new Thickness(0, 7, 0, 0) };
        foreach (var fact in tier.Facts)
            facts.Children.Add(new Border
            {
                Background = (Brush)FindResource("Paper"),
                BorderBrush = (Brush)FindResource("SoftInk"),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(0, 0, 6, 5),
                Child = new TextBlock
                {
                    Text = fact,
                    Foreground = (Brush)FindResource("Ink"),
                    FontSize = 12,
                    FontWeight = FontWeights.Normal,
                },
            });
        card.Children.Add(facts);
        return card;
    }

    private StackPanel BuildDots(Tier tier)
    {
        var ink = (Brush)FindResource("Ink");
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(panel, tier.DotsLabel);
        for (var i = 0; i < Tier.MaxDots; i++)
            panel.Children.Add(new Ellipse
            {
                Width = 9,
                Height = 9,
                Stroke = ink,
                StrokeThickness = 1.5,
                Fill = i < tier.Dots ? ink : Brushes.Transparent,
                Margin = new Thickness(0, 0, i < Tier.MaxDots - 1 ? 4 : 0, 0),
            });
        return panel;
    }

    private WrapPanel? BuildBadges(Tier tier)
    {
        var badges = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        if (tier.IsRecommended)
            badges.Children.Add(Badge(T("推荐"), "Ink", "Paper", border: false));
        if (tier.IsInUse)
            badges.Children.Add(Badge(T("正在用"), "Field", "Ink", border: true, dynamicBackground: true));
        else if (tier.IsDownloaded)
            badges.Children.Add(Badge(T("已下载"), "Paper", "Ink", border: true));
        return badges.Children.Count > 0 ? badges : null;

        Border Badge(string label, string background, string foreground, bool border, bool dynamicBackground = false)
        {
            var pill = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(0, 0, 6, 2),
                VerticalAlignment = VerticalAlignment.Center,
                BorderBrush = border ? (Brush)FindResource("Ink") : null,
                BorderThickness = new Thickness(border ? 1.5 : 0),
                Child = new TextBlock
                {
                    Text = label,
                    Foreground = (Brush)FindResource(foreground),
                    FontSize = 11.5,
                    FontWeight = FontWeights.Bold,
                },
            };
            if (dynamicBackground) pill.SetResourceReference(Border.BackgroundProperty, background);
            else pill.Background = (Brush)FindResource(background);
            return pill;
        }
    }

    internal static ImageSource LoadPicture(string path)
    {
        if (TierPictures.TryGetValue(path, out var cached)) return cached;
        var image = new BitmapImage(new Uri($"pack://application:,,,/VrcTranslator;component/{path}"));
        image.Freeze();
        return TierPictures[path] = image;
    }

    /// <summary>Asks a new player how to translate.</summary>
    private void AskForService() => ShowServicePage();

    /// <summary>Opens the ways to translate, either as the first question or when switching.</summary>
    private void ShowServicePage(UIElement? back = null, ServicePrompt prompt = ServicePrompt.None, bool revertOnBack = false)
    {
        _beforeService = back;
        _servicePrompt = prompt;
        _comparing = false;
        _revertOnServiceBack = revertOnBack;
        ShowServiceChoices();
        MainPage.Visibility = Settings.Visibility = SetupPage.Visibility = Visibility.Collapsed;
        ServicePage.Visibility = Visibility.Visible;
        ServiceScroll.ScrollToTop();
        ArrangeService(ActualWidth, ActualHeight);
    }

    private void ChangeModeFromMain(object sender, RoutedEventArgs e) => ShowServicePage(MainPage, ServicePrompt.WantsTone);

    private void GoBackFromService(object sender, RoutedEventArgs e)
    {
        if (_beforeService == null) Compare(false);
        else LeaveService();
    }

    private void LeaveService()
    {
        if (_beforeService is not { } back) return;
        var reverted = _revertOnServiceBack;
        _beforeService = null;
        _servicePrompt = ServicePrompt.None;
        if (reverted) RevertLanguages();
        ServicePage.Visibility = Visibility.Collapsed;
        back.Visibility = Visibility.Visible;
        if (reverted)
        {
            ApplyOthers();
            ShowTalkHint();
        }
        if (back == MainPage) Arrange();
    }

    private void RevertLanguages()
    {
        _revertOnServiceBack = false;
        if (_languagesBefore is not { } before) return;
        _languagesBefore = null;
        (_config.From, _config.To, _config.OnlySubtitles) = (before.From, before.To, before.OnlySubtitles);
        ShowLanguages();
        ShowMode();
    }

    // ---- The language of these pages ----

    /// <summary>Until the first questions are answered nobody has seen the settings, where it can be changed later.</summary>
    private void ShowFirstLanguage()
    {
        var first = Undecided && _beforeService == null && (SetupPage.Visibility == Visibility.Visible || ServicePage.Visibility == Visibility.Visible);
        FirstLanguage.Visibility = first ? Visibility.Visible : Visibility.Collapsed;
        if (!first) return;
        _filling = true;
        FirstLanguage.ItemsSource = Texts.Choices.Select(choice => new Choice(choice.Code, choice.Name)).ToList();
        FirstLanguage.SelectedItem = FirstLanguage.Items.Cast<Choice>().First(choice => choice.Value == Texts.Language);
        _filling = false;
    }

    private void ChangeFirstLanguage(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || FirstLanguage.SelectedItem is not Choice language || language.Value == Texts.Language) return;
        // The window is filled again, which must not happen while the list is still choosing.
        Dispatcher.BeginInvoke(() =>
        {
            _config.Interface.Language = language.Value;
            Wording.Use(language.Value);
            // Most people speak the language they read.
            var beforeSpeech = ModelFiles.For(_config.From);
            var beforeModel = _setupModel?.Package(_config);
            var usual = AppConfig.DefaultFor(Texts.Language, Texts.Language == Texts.OfWindows ? Texts.SpokenOfWindows : null);
            (_config.From, _config.To) = (usual.From, usual.To);
            if (_setupModel == null ? ModelFiles.For(_config.From) != beforeSpeech : !SamePackage(_setupModel.Package(_config), beforeModel))
            {
                // What is on its way is for a language that nobody wants any more.
                _download?.Cancel();
                _download = null;
            }
            Settings.ShowLanguage();
            ShowLanguage();
            if (SetupPage.Visibility == Visibility.Visible)
            {
                if (_setupModel is { } model) ShowTranslationSetup(model, _setupFromLanguageChange);
                else ShowSetupIfNeeded();
            }
            // The next question may not be answered today.
            Save();
        });

        static bool SamePackage(ModelPackage? one, ModelPackage? other) =>
            one != null && other != null && one.Files.Select(file => file.Path).SequenceEqual(other.Files.Select(file => file.Path));
    }

    private void ChooseTier(Tier tier)
    {
        if (!tier.Available) return;
        if (tier.Model is { } model)
        {
            if (_beforeService != null && tier.IsInUse)
            {
                LeaveService();
                return;
            }
            if (model.IsReady(_config)) UseWithoutKey(Service.BuiltIn, model.Name);
            else ShowTranslationSetup(model);
            return;
        }
        if (tier.Kind == TierKind.Open)
        {
            if (_beforeService != null && tier.IsInUse) LeaveService();
            else UseWithoutKey(Service.Open, Service.Open.DefaultModel);
        }
        else if (tier.Kind == TierKind.Free)
            OpenGuide(Service.Find(_config.Translation.BaseUrl) is { NeedsKey: true } picked && !picked.IsPaid ? picked : Service.Free, _beforeService);
        else
            OpenGuide(Service.Find(_config.Translation.BaseUrl) is { IsPaid: true } paid ? paid : Service.Best, _beforeService);
    }

    /// <summary>Goes on with a service that has everything it needs.</summary>
    private async void UseWithoutKey(Service service, string model)
    {
        var back = _beforeService;
        _beforeService = null;
        _setupModel = null;
        _setupFromLanguageChange = false;
        _servicePrompt = ServicePrompt.None;
        _revertOnServiceBack = false;
        _languagesBefore = null;
        ServicePage.Visibility = SetupPage.Visibility = Visibility.Collapsed;
        _config.Translation.SwitchTo(service.BaseUrl, model);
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

    private void SetUp(Service service)
    {
        _beforeService = null;
        _servicePrompt = ServicePrompt.None;
        _revertOnServiceBack = false;
        ServicePage.Visibility = Visibility.Collapsed;
        Settings.Open(_config, service);
        Settings.Visibility = Visibility.Visible;
    }

    private void LeaveSetup(object sender, RoutedEventArgs e)
    {
        _download?.Cancel();
        _download = null;
        if (_setupModel != null && !_setupFromLanguageChange)
        {
            _setupModel = null;
            SetupPage.Visibility = Visibility.Collapsed;
            ShowServicePage(_beforeService, _servicePrompt, _revertOnServiceBack);
            return;
        }
        _setupModel = null;
        _setupFromLanguageChange = false;
        if (_languagesBefore == null)
        {
            if (!_offersSmallModel) return;
            var usual = AppConfig.DefaultFor(Texts.Language);
            _languagesBefore = new(usual.From, _config.To == usual.From ? usual.To : _config.To, _config.OnlySubtitles);
        }
        RevertLanguages();
        ShowSetupIfNeeded();
        // The language that is given up here may have been saved already, when an AI had suggested it.
        Save();
        ApplyOthers();
        ShowTalkHint();
    }

    private void PutOffSetup(object sender, RoutedEventArgs e)
    {
        _download?.Cancel();
        _download = null;
        _speechPutOff = true;
        _languagesBefore = null;
        SetupPage.Visibility = Visibility.Collapsed;
        if (Undecided && !Settings.IsDownloadingModel) AskForService();
        else OpenMain();
        // Another speech model that is there is enough for that.
        ApplyOthers();
    }

    private async void DownloadModel(object sender, RoutedEventArgs e)
    {
        using var download = _download = new CancellationTokenSource();
        var model = _setupModel;
        var package = model != null ? model.Package(_config) : ModelFiles.For(_config.From);
        if (package == null)
        {
            _download = null;
            ShowServicePage(_beforeService, ServicePrompt.UnsupportedLanguage, _revertOnServiceBack);
            return;
        }
        SetupButton.IsEnabled = false;
        SetupProgress.Value = 0;
        SetupProgress.Visibility = Visibility.Visible;
        SetupButton.Content = T("正在下载…");
        ShowMeanwhile();
        _stuck.Start();
        try
        {
            await new ModelFiles(_config.Speech.ModelDir).DownloadAsync(package, new Progress<double>(done =>
            {
                if (_download != download || download.IsCancellationRequested) return;
                SetupProgress.Value = done;
                SetupButton.Content = $"{done * package.Megabytes:0} / {package.Megabytes} MB";
                // Moving again, so the wait starts over.
                if (_stuck.IsEnabled) (_stuck.IsEnabled, _stuck.IsEnabled) = (false, true);
            }), download.Token, new Progress<string>(site =>
            {
                if (_download == download && !download.IsCancellationRequested) SetupButton.Content = T($"正在连接 {site}…");
            }));
            if (download.IsCancellationRequested || _download != download) return;
            _download = null;
            FinishSetup(model);
        }
        catch (Exception) when (download.IsCancellationRequested)
        {
            // Whatever has arrived is kept and continued next time.
        }
        catch (Exception error)
        {
            if (download.IsCancellationRequested || _download != download) return;
            SetupText.Text = error.Message;
            SetupButton.Content = T("继续下载");
            SetupButton.IsEnabled = true;
            OfferByHand();
        }
        finally
        {
            if (_download == download)
            {
                _download = null;
                _stuck.Stop();
            }
            ShowMeanwhile();
        }
    }

    /// <summary>Goes on once the model is there, however it got there.</summary>
    private void FinishSetup(LocalModel? model)
    {
        HideByHand();
        if (model != null)
        {
            UseWithoutKey(Service.BuiltIn, model.Name);
            return;
        }
        _languagesBefore = null;
        if (ShowSetupIfNeeded()) return;
        if (Undecided && !Settings.IsDownloadingModel) AskForService();
        else
        {
            Save();
            ApplyOthers(again: true);
        }
    }
}
