using System.Windows;
using System.Windows.Controls;

namespace QAHub.Shell;

/// <summary>Diálogo mínimo de texto (WPF no trae InputBox). Usado para nombrar CPMs.</summary>
public sealed class PromptWindow : Window
{
    private readonly TextBox _input;

    /// <summary>Texto ingresado, sin espacios en los extremos.</summary>
    public string Value => _input.Text.Trim();

    public PromptWindow(string title, string label, string initialValue = "")
    {
        Title = title;
        Width = 400;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = ThemeManager.Get("Theme.Window");
        Foreground = ThemeManager.Get("Theme.Text");

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 8) });

        _input = new TextBox { Text = initialValue, Padding = new Thickness(4, 3, 4, 3) };
        panel.Children.Add(_input);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0)
        };

        var ok = new Button { Content = "Aceptar", IsDefault = true, Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) =>
        {
            if (Value.Length > 0)
                DialogResult = true;
        };
        var cancel = new Button { Content = "Cancelar", IsCancel = true, Padding = new Thickness(14, 5, 14, 5) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);

        Content = panel;
        Loaded += (_, _) =>
        {
            _input.Focus();
            _input.SelectAll();
        };
    }
}
