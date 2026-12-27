using System.Windows;
using DohSwitcher.Core;

namespace DohSwitcher.Views;

public partial class ProfileDialog : Window
{
    public DnsProfile Result { get; private set; }

    public ProfileDialog(DnsProfile profile, bool isNew)
    {
        InitializeComponent();
        Result = profile;
        Title = isNew ? "プロファイルを追加" : "プロファイルを編集";
        NameBox.Text = profile.Name;
        IPv4Box.Text = string.Join(Environment.NewLine, profile.IPv4);
        IPv6Box.Text = string.Join(Environment.NewLine, profile.IPv6);
        TemplateBox.Text = profile.DohTemplate;
        FallbackBox.IsChecked = profile.AllowFallback;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var profile = (Result with
        {
            Name = NameBox.Text,
            IPv4 = Split(IPv4Box.Text),
            IPv6 = Split(IPv6Box.Text),
            DohTemplate = TemplateBox.Text,
            AllowFallback = FallbackBox.IsChecked == true,
        }).Normalize();

        var errors = profile.Validate();
        if (errors.Count > 0)
        {
            ErrorText.Text = string.Join(Environment.NewLine, errors);
            ErrorText.Visibility = Visibility.Visible;
            return;
        }
        Result = profile;
        DialogResult = true;
    }

    private static string[] Split(string text) =>
        text.Split(['\r', '\n', ',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
}
