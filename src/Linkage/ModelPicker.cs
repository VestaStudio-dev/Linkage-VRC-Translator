using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace VrcTranslator;

/// <summary>The models of a service that are worth choosing between, as buttons. Below them stands what sets the chosen one apart.</summary>
public sealed class ModelPicker : StackPanel
{
    private readonly WrapPanel _buttons = new() { Margin = new Thickness(-3, 0, -3, 0) };
    private readonly TextBlock _about = new() { Margin = new Thickness(2, 4, 0, 0) };
    private Service? _service;
    private UsageMode _mode;

    /// <summary>The player has clicked on another model.</summary>
    public event Action<string>? Picked;

    /// <summary>The model whose button is pressed, or null when it is none of them.</summary>
    public string? Chosen { get; private set; }

    public ModelPicker()
    {
        _about.SetResourceReference(StyleProperty, "Hint");
        _about.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        Children.Add(_buttons);
        Children.Add(_about);
        Visibility = Visibility.Collapsed;
    }

    /// <summary>Shows the choices of a service, or nothing at all if it has none.</summary>
    /// <param name="mode">How much is used for each sentence, which decides how far money goes.</param>
    public void Show(Service? service, string model, UsageMode mode = UsageMode.Normal)
    {
        (_service, _mode) = (service, mode);
        _buttons.Children.Clear();
        foreach (var choice in service?.Choices ?? [])
        {
            var button = new RadioButton { Content = choice.Name, Tag = choice.Id };
            AutomationProperties.SetName(button, choice.Name);
            AutomationProperties.SetHelpText(button, T(choice.About));
            button.Click += (_, _) =>
            {
                if (Chosen == choice.Id) return;
                Mark(choice.Id);
                Picked?.Invoke(choice.Id);
            };
            _buttons.Children.Add(button);
        }
        Visibility = _buttons.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Mark(model);
    }

    private string PriceOf(ModelChoice choice) =>
        Prices.Of(_service, choice.Id) is { IsGuess: false } price ? price.InWords(_mode) : "";

    /// <summary>Presses the button of a model, or none if it is another one.</summary>
    public void Mark(string model)
    {
        var choice = _service?.FindChoice(model);
        Chosen = choice?.Id;
        foreach (RadioButton button in _buttons.Children) button.IsChecked = (string)button.Tag == choice?.Id;
        _about.Text = choice == null ? "" : T(choice.About) + PriceOf(choice);
        _about.Visibility = choice == null ? Visibility.Collapsed : Visibility.Visible;
    }
}
