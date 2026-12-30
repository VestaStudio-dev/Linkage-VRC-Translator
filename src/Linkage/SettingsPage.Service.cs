using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace VrcTranslator;

/// <summary>The part of the settings about who translates.</summary>
public partial class SettingsPage
{
    private const string Custom = "custom";

    private Action? _help;
    private CancellationTokenSource? _download;
    private LocalModel _localModel = LocalModel.Standard;
    private LocalModel? _downloadingModel;
    private bool _confirmDelete;

    private TranslationConfig Translation => _config.Translation;

    private Service? Chosen => Service.Find(Translation.BaseUrl);

    private void ChangeService(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || ServiceBox.SelectedItem is not Choice service) return;
        ChangeKey(this, null);
        // Going back to a service of one's own brings back its address.
        UseAddress(service.Value != Custom ? service.Value : Translation.Saved.Keys.LastOrDefault(address => address.Length > 0 && Service.Find(address) == null) ?? "");
    }

    private void ChangeAddress(object sender, RoutedEventArgs? e)
    {
        var address = TranslationConfig.CleanAddress(AddressInput.Text);
        if (AddressPanel.Visibility != Visibility.Visible || address == Translation.BaseUrl) return;
        // Correcting the address must not empty the other boxes, but a key only goes to the site it was meant for.
        var before = Translation.BaseUrl;
        var isCorrection = before.Length == 0 || IsSameSite(before, address);
        if (isCorrection)
        {
            var saved = Translation.SavedFor(address);
            if (saved.ApiKey.Length == 0) saved.ApiKey = KeyInput.Password.Trim();
            if (saved.Model.Length == 0) saved.Model = ModelBox.Text.Trim();
        }
        UseAddress(address);
        // The key would stay behind under an address that nobody can see any more.
        if (isCorrection && address.Length > 0) Translation.Saved.Remove(before);
        if (!TranslationConfig.IsAddress(address)) TestResult.Text = T("这个地址不对。一般长这样：https://api.example.com/v1");

        static bool IsSameSite(string one, string other) =>
            Uri.TryCreate(one, UriKind.Absolute, out var a) && Uri.TryCreate(other, UriKind.Absolute, out var b) &&
            a.Authority == b.Authority && (a.Scheme == b.Scheme || b.Scheme == "https");
    }

    private void UseAddress(string address)
    {
        Translation.Model = ModelBox.Text.Trim();
        Translation.SwitchTo(address);
        // A key without an address must not go to whichever one is entered next.
        if (address.Length > 0) Translation.Saved.Remove("");
        TestResult.Text = "";
        ShowService();
    }

    private void ChangeKey(object sender, RoutedEventArgs? e)
    {
        if (KeyPanel.Visibility != Visibility.Visible || KeyInput.Password == Translation.SavedFor(Translation.BaseUrl).ApiKey) return;
        Translation.SavedFor(Translation.BaseUrl).ApiKey = KeyInput.Password.Trim();
        // An environment variable would go before the key that has just been entered.
        if (KeyInput.Password.Trim().Length > 0) Translation.ApiKeyEnv = "";
        ShowForgetKey();
        ShowNow();
        if (e != null) _ = LoadModelsAsync();
    }

    private void PickModel(string model) => ModelBox.Text = model;

    private void MarkModel(object sender, TextChangedEventArgs e)
    {
        ModelChoices.Mark(ModelBox.Text.Trim());
        // What it costs depends on the model.
        if (_filling || Chosen is { IsLocal: true }) return;
        Translation.Model = ModelBox.Text.Trim();
        ShowNow();
        ShowUsage();
    }

    /// <summary>The way in use at the top of the page, so that nobody has to know what a service or a model is.</summary>
    private void ShowNow()
    {
        var (service, undecided) = (Chosen, Tiers.IsUndecided(_config));
        var tier = Tiers.All(_config).FirstOrDefault(tier => tier.IsInUse);
        var picture = tier?.Picture ?? (undecided ? "Art/worried.png" : service is { NeedsKey: true } ? "Art/key.png" : "Art/robot.png");
        NowPicture.Source = MainWindow.LoadPicture(picture);
        NowName.Text = undecided ? T("还没选翻译方式")
            : tier is { NeedsKey: false } ? tier.Name
            : service == Service.BuiltIn ? Tiers.NameOf(_localModel)
            : service == null ? T("其他（OpenAI 兼容接口）") : T(service.Name);
        NowText.Text = undecided ? T("点下面的按钮选一个，马上就能用。")
            : tier is { NeedsKey: false } ? tier.Quality
            : service is { NeedsKey: true } && Translation.ResolveApiKey().Length == 0 ? T("还没有 API key，在下面贴上就能用。")
            : Translation.FindMissing() ?? (Translation.IsLocal && service == Service.BuiltIn ? T("模型还没下载。") : Translation.Model);
        ModeButton.Content = undecided ? T("选一种翻译方式") : T("换一种翻译方式");
        TestButton.Visibility = undecided ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowUsage()
    {
        UsageSection.Visibility = Translation.IsLocal || Translation.BaseUrl.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (UsageSection.Visibility == Visibility.Visible) Usage.Show(_config);
    }

    private void ShowForgetKey() =>
        ForgetKeyButton.Visibility = Translation.SavedFor(Translation.BaseUrl).ApiKey.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    private void ForgetKey(object sender, RoutedEventArgs e)
    {
        KeyInput.Password = Translation.SavedFor(Translation.BaseUrl).ApiKey = Translation.ApiKey = Translation.ApiKeyEnv = "";
        ShowForgetKey();
        // Whoever takes a key away does not want to find it in the file, however the program ends.
        TestResult.Text = AppFolder.IsStored(_config)
            ? T("已经从这台电脑上删掉了。它在官网上还能用，不要了就去那里也删掉。")
            : T("设置文件现在写不进去，key 还在里面。重启翻译器，再删一次。");
    }

    private void ShowService()
    {
        _confirmDelete = false;
        var service = Chosen;
        var isBuiltIn = service == Service.BuiltIn;
        AddressPanel.Visibility = service == null ? Visibility.Visible : Visibility.Collapsed;
        AddressInput.Text = Translation.BaseUrl;
        KeyPanel.Visibility = service is { NeedsKey: false } ? Visibility.Collapsed : Visibility.Visible;
        KeyInput.Password = Translation.SavedFor(Translation.BaseUrl).ApiKey;
        ModelBox.ItemsSource = null;
        // Where there are several to choose from, the recommended one is chosen already.
        if (Translation.Model.Length == 0 && service is { Choices.Count: > 0 } or { IsOpen: true }) Translation.Model = service.DefaultModel;
        if (isBuiltIn)
        {
            _localModel = _downloadingModel
                ?? LocalModel.Find(Translation.Model)
                ?? LocalModel.Find(Translation.Saved.GetValueOrDefault(Service.BuiltIn.BaseUrl)?.Model ?? "")
                ?? LocalModel.Standard;
            // Without the model this is not a choice yet, and the first question comes back.
            ModelBox.Text = _localModel.IsReady(_config) ? _localModel.Name : "";
        }
        else ModelBox.Text = Translation.Model;
        ModelChoices.Show(service, Translation.Model, Translation.Usage);

        // Where there is only one good model, nobody has to see its name.
        ModelPanel.Visibility = isBuiltIn || service is { IsOpen: true } ? Visibility.Collapsed : Visibility.Visible;
        LocalModelPanel.Visibility = isBuiltIn ? Visibility.Visible : Visibility.Collapsed;
        ShowLocalModels();
        ShowDownload();
        ShowNow();
        // Whoever still has to fill something in should not have to look for it.
        if (!Tiers.IsUndecided(_config) && (Translation.FindMissing() != null || isBuiltIn && !_localModel.IsReady(_config))) ServiceFold.IsOpen = true;

        ShowForgetKey();
        ShowServiceHint();
        ShowUsage();
        Preview.Text = SampleText();
        Offer(service is { NeedsKey: true } ? T("去官网领 API key") : service is { IsOpen: true } ? T("看官网的介绍") : null, () =>
        {
            if (service is { IsOpen: true })
            {
                OpenPage(service.KeyPage);
                return;
            }
            Store();
            GetKeyRequested?.Invoke(service!);
        });
        _ = LoadModelsAsync();
    }

    private void ShowLocalModels()
    {
        LocalModelList.Children.Clear();
        if (Chosen != Service.BuiltIn) return;

        var models = new ModelFiles(_config.Speech.ModelDir);
        var active = LocalModel.InUse(_config);
        var ink = (Brush)FindResource("Ink");
        var softInk = (Brush)FindResource("SoftInk");
        var paper = (Brush)FindResource("Paper");

        foreach (var model in Tiers.LocalOrder)
        {
            var package = model.Package(_config);
            var available = package != null;
            var ready = available && models.Has(package!);
            var onDisk = models.HasAny(model);
            var selected = model == _localModel;
            var inUse = model == active && ready;

            var header = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            header.Children.Add(new Ellipse
            {
                Width = 12,
                Height = 12,
                Stroke = ink,
                StrokeThickness = 2,
                Fill = selected ? ink : Brushes.Transparent,
                Margin = new Thickness(0, 0, 8, 2),
                VerticalAlignment = VerticalAlignment.Center,
            });
            header.Children.Add(new TextBlock
            {
                Text = Tiers.NameOf(model),
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 8, 2),
                VerticalAlignment = VerticalAlignment.Center,
            });
            if (available || onDisk)
                header.Children.Add(new TextBlock
                {
                    Text = available ? Tiers.FormatSize(package!.Megabytes) : Tiers.FormatSize(models.MegabytesOnDisk(model)),
                    FontSize = 13,
                    FontWeight = FontWeights.Normal,
                    Foreground = softInk,
                    Margin = new Thickness(0, 0, 8, 2),
                    VerticalAlignment = VerticalAlignment.Center,
                });
            if (inUse || ready || onDisk)
            {
                var badge = new Border
                {
                    BorderBrush = ink,
                    BorderThickness = new Thickness(1.5),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(7, 1, 7, 1),
                    Margin = new Thickness(0, 0, 6, 2),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = inUse ? T("正在用") : T("已下载"),
                        Foreground = ink,
                        FontSize = 11.5,
                        FontWeight = FontWeights.Bold,
                        TextWrapping = TextWrapping.NoWrap,
                    },
                };
                if (inUse) badge.SetResourceReference(Border.BackgroundProperty, "Field");
                else badge.Background = paper;
                header.Children.Add(badge);
            }

            var content = new StackPanel();
            content.Children.Add(header);
            content.Children.Add(new TextBlock
            {
                Style = (Style)FindResource("Hint"),
                Foreground = ink,
                FontWeight = FontWeights.Normal,
                FontSize = 13,
                LineHeight = 19,
                Margin = new Thickness(20, 3, 0, 0),
                Text = available ? Tiers.QualityOf(model) : T("只会中、英、日、韩"),
            });

            var button = new Button
            {
                Style = (Style)FindResource("Option"),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 0, 0, 8),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                // Allow selecting an unavailable tiny model when its files are still on disk, so it can be deleted.
                IsEnabled = _download == null && (available || onDisk),
                Content = content,
            };
            button.SetResourceReference(BackgroundProperty, selected ? "Glow" : "Paper");
            AutomationProperties.SetName(button, Tiers.NameOf(model));
            button.Click += (_, _) => PickLocalModel(model);
            LocalModelList.Children.Add(button);
        }
    }

    private void PickLocalModel(LocalModel model)
    {
        if (_download != null) return;
        _localModel = model;
        _confirmDelete = false;
        ModelBox.Text = model.IsReady(_config) ? model.Name : "";
        TestResult.Text = "";
        ShowLocalModels();
        ShowDownload();
        ShowServiceHint();
    }

    private void ShowServiceHint()
    {
        var service = Chosen;
        ServiceHint.Text = service switch
        {
            null => T("填任何兼容 OpenAI 的接口，地址写到 /v1 为止。"),
            _ when service == Service.BuiltIn => T($"免费，不用注册，断网也能用。只用处理器，不占显卡，翻译时大约要 {_localModel.MemoryGb:0.0} GB 内存。云端服务翻得更好。") +
                (Hardware.Detect().HasRoomForModel(PlaysInHeadset, _localModel) ? "" : T("你的电脑可能有点吃力，更推荐云端服务。")),
            { IsOpen: true } => T(service.Note),
            { IsLocal: true } => T("给已经在用 Ollama 的人。它用显卡翻译，玩 VRChat 可能会掉帧。"),
            { WorksInChina: true } => T($"不用下载东西，中国大陆可以直接连。{T(service.Note)}先去官网领一个 API key，再贴到下面。"),
            { IsClosedToChina: true } => T($"不用下载东西。{T(service.Note)}先去官网领一个 API key，再贴到下面。"),
            _ => T($"不用下载东西，在中国大陆需要代理。{T(service.Note)}先去官网领一个 API key，再贴到下面。"),
        };
    }

    private void Offer(string? action, Action help)
    {
        HelpButton.Visibility = action == null ? Visibility.Collapsed : Visibility.Visible;
        HelpButton.Content = action;
        HelpButton.IsEnabled = true;
        _help = help;
    }

    private void HelpWithService(object sender, RoutedEventArgs e) => _help?.Invoke();

    private void ChangeMode(object sender, RoutedEventArgs e) => ChangeModeRequested?.Invoke();

    private static void OpenPage(string address) => Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });

    /// <summary>Fills the list of models, so that nobody has to know their names. Says so when that does not work.</summary>
    /// <param name="isAsked">Whether the player wants to try the key, whatever it looks like.</param>
    private async Task LoadModelsAsync(bool isAsked = false)
    {
        var (address, service, key) = (Translation.BaseUrl, Chosen, Translation.ResolveApiKey());
        if (service == Service.BuiltIn)
        {
            ModelBox.Text = _localModel.IsReady(_config) ? _localModel.Name : "";
            return;
        }
        if (!TranslationConfig.IsAddress(address)) return;
        if (service is null or { NeedsKey: true } && key.Length == 0) return;
        // Pasted before the right service was picked. This one must not see it.
        if (service is { NeedsKey: true } && !isAsked && KeyShape.IsOfAnother(key, service))
        {
            TestResult.Text = T($"这个 key 不像是 {T(service.Name)} 的，所以还没发出去。检查一下上面选的服务。确定没错就点“试翻一句”。");
            return;
        }
        try
        {
            using var translator = new ChatTranslator(_config);
            var models = await translator.ListModelsAsync(CancellationToken.None);
            // The player may have moved on to another service meanwhile.
            if (address != Translation.BaseUrl) return;

            var typed = ModelBox.Text;
            ModelBox.ItemsSource = models;
            ModelBox.Text = typed.Length > 0 ? typed : service?.Suggest(models) ?? service?.DefaultModel ?? "";
            if (service == Service.Ollama)
            {
                if (!models.Contains(ModelBox.Text)) ModelBox.Text = service.Suggest(models) ?? models.FirstOrDefault() ?? "";
                if (models.Count == 0) TestResult.Text = T("Ollama 里还没有模型。先在 Ollama 里下载一个，比如 qwen3.5:4b。");
            }
        }
        catch (UserFacingException) when (service == Service.Ollama)
        {
            if (address != Translation.BaseUrl) return;
            TestResult.Text = T("没找到 Ollama。打开它之后，再点“试翻一句”。");
        }
        catch (UserFacingException e)
        {
            if (address != Translation.BaseUrl) return;
            // Not every service lists its models, and the test shows whether this one works.
            if (ModelBox.Text.Length == 0) ModelBox.Text = service?.DefaultModel ?? "";
            if (e.KeyRejected || ModelBox.Text.Length == 0) TestResult.Text = e.Message;
        }
    }

    public bool IsDownloadingModel => _download != null;

    /// <summary>Shows the download and delete buttons for the chosen local model.</summary>
    private void ShowDownload()
    {
        var isBuiltIn = Chosen == Service.BuiltIn;
        var models = new ModelFiles(_config.Speech.ModelDir);
        var package = isBuiltIn ? _localModel.Package(_config) : null;
        var missing = isBuiltIn && (_download != null || package != null && !models.Has(package));
        DownloadButton.Visibility = missing ? Visibility.Visible : Visibility.Collapsed;
        if (missing)
        {
            if (_download != null) DownloadButton.Content = T("先停下，下好的会留着");
            else
            {
                var megabytes = models.MissingMegabytes(package!);
                var size = Tiers.FormatSize(megabytes > 0 ? megabytes : package!.Megabytes);
                DownloadButton.Content = T($"下载“{Tiers.NameOf(_localModel)}”模型（{size}）");
            }
        }

        var canDelete = isBuiltIn && _download == null && models.HasAny(_localModel);
        DeleteModelButton.Visibility = canDelete ? Visibility.Visible : Visibility.Collapsed;
        if (canDelete)
        {
            DeleteModelButton.Content = _confirmDelete
                ? T("真的删掉？再点一下")
                : T($"删掉这个模型，腾出 {Tiers.FormatSize(models.MegabytesOnDisk(_localModel))}");
            DeleteModelButton.SetResourceReference(BackgroundProperty, _confirmDelete ? "Glow" : "Veil");
        }
        ModeButton.IsEnabled = _download == null;
    }

    private async void DownloadModel(object sender, RoutedEventArgs e)
    {
        if (_download != null)
        {
            _download.Cancel();
            return;
        }
        var model = _localModel;
        if (model.Package(_config) is not { } package) return;
        _confirmDelete = false;
        _downloadingModel = model;
        using var download = _download = new CancellationTokenSource();
        Tell(T("正在下载…"));
        ShowLocalModels();
        ShowDownload();
        string? problem = null;
        try
        {
            await new ModelFiles(_config.Speech.ModelDir).DownloadAsync(package, new Progress<double>(done =>
            {
                if (_download == download && !download.IsCancellationRequested) Tell(T($"正在下载… {done * package.Megabytes:0} / {package.Megabytes} MB"));
            }), download.Token);
        }
        catch (Exception) when (download.IsCancellationRequested)
        {
            problem = "";
        }
        catch (Exception error)
        {
            problem = error.Message;
        }
        _download = null;
        _downloadingModel = null;
        if (problem == null && Chosen == Service.BuiltIn)
        {
            ModelBox.Text = Translation.Model = Translation.SavedFor(Translation.BaseUrl).Model = model.Name;
            AppFolder.SaveConfig(_config);
            Downloaded?.Invoke();
        }
        ShowLocalModels();
        ShowDownload();
        Tell(problem ?? T("翻译模型下载好了。"));

        // By now the player may be looking at another service.
        void Tell(string text)
        {
            if (Chosen == Service.BuiltIn) TestResult.Text = text;
        }
    }

    private async void DeleteModel(object sender, RoutedEventArgs e)
    {
        if (_download != null || Chosen != Service.BuiltIn) return;
        if (!_confirmDelete)
        {
            _confirmDelete = true;
            ShowDownload();
            return;
        }
        _confirmDelete = false;
        var model = _localModel;
        var active = LocalModel.InUse(_config);
        var wasInUse = active == model;
        DeleteModelButton.IsEnabled = false;
        try
        {
            if (wasInUse)
            {
                if (ActiveModelDeleting != null) await ActiveModelDeleting();
                LocalEngine.End();
            }
            else if (active == null)
            {
                // The engine may still be lingering from an earlier local model.
                LocalEngine.End();
            }
            await Task.Run(() => new ModelFiles(_config.Speech.ModelDir).Delete(model));
            if (wasInUse)
            {
                ModelBox.Text = Translation.Model = Translation.SavedFor(Service.BuiltIn.BaseUrl).Model = "";
                AppFolder.SaveConfig(_config);
                TestResult.Text = T("已经删掉了。要再翻译的话，重新选一个模型或者换用云端服务。");
            }
            else
            {
                // Keep the model that is actually in use selected so deleting a spare one does not unset it.
                if (active != null && active.IsReady(_config))
                {
                    _localModel = active;
                    ModelBox.Text = active.Name;
                }
                else ModelBox.Text = "";
                TestResult.Text = T("已经删掉了。");
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            TestResult.Text = T("模型文件删不掉，可能正被别的程序占用。重启翻译器再试一次。");
        }
        finally
        {
            DeleteModelButton.IsEnabled = true;
            ShowLocalModels();
            ShowDownload();
            ShowServiceHint();
        }
    }

    private async void TestTranslation(object sender, RoutedEventArgs e)
    {
        if (Chosen == Service.BuiltIn && Tiers.UnsupportedLanguage(_localModel, _config.From, _config.To) is { } unsupported)
        {
            TestResult.Text = T($"超轻量的模型不会{unsupported}，选一个别的。");
            return;
        }
        Store();
        TestButton.IsEnabled = false;
        try
        {
            TestResult.Text = "";
            // What Ollama has may have changed since the page was opened, or it was only just started.
            if (Chosen?.IsLocal == true || ModelBox.Text.Length == 0) await LoadModelsAsync(isAsked: true);
            Translation.Model = Translation.SavedFor(Translation.BaseUrl).Model = ModelBox.Text.Trim();
            if (Translation.Model.Length == 0 && TestResult.Text.Length > 0) return;
            if (Translation.FindMissing() is { } missing)
            {
                TestResult.Text = Chosen == Service.BuiltIn ? T("先下载翻译模型，按钮就在上面。") : missing;
                return;
            }

            var address = Translation.BaseUrl;
            TestResult.Text = T("正在翻译…");
            using var translator = new ChatTranslator(_config);
            var sentence = Languages.Sample(_config.From);
            // The first answer includes connecting or loading the model, which happens before talking starts.
            if (translator.IsLocal) await translator.WarmUpAsync(CancellationToken.None);
            else await translator.ConnectAsync();
            var time = Stopwatch.StartNew();
            var translation = await translator.TranslateAsync(sentence, null, CancellationToken.None);
            var speed = time.Elapsed.TotalSeconds;
            var isStored = AppFolder.IsStored(_config);
            if (address != Translation.BaseUrl) return;
            TestResult.Text = $"{sentence}\n{translation}\n" + T($"用了 {speed:0.0} 秒。{(speed <= 1.5 ? T("速度可以。") : Chosen == Service.BuiltIn ? T("有点慢，用云端服务会快很多。") : T("有点慢，聊天时会跟不上，换个更小更快的模型试试。"))}") +
                (isStored ? CopiedKey.Remove(Translation.SavedFor(address).ApiKey) : "");
        }
        catch (Exception error)
        {
            TestResult.Text = T($"没成功：{error.Message}");
        }
        finally
        {
            TestButton.IsEnabled = true;
        }
    }
}
