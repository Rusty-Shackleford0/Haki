using System.Threading.Tasks;
using System.Windows;
using Haki.Contracts;
using Microsoft.Web.WebView2.Core;

namespace Haki.Shell;

/// <summary>
/// The three choice permission prompt, owned by site permissions (P12). Deny is the default button and
/// the Esc key; closing the window counts as Deny (H-02 R10).
/// </summary>
public partial class PermissionPrompt : Window
{
    private PermissionChoice _choice = PermissionChoice.Deny;

    private PermissionPrompt(string site, CoreWebView2PermissionKind kind)
    {
        InitializeComponent();
        Question.Text = $"{site} asks to use {Describe(kind)}.";
    }

    /// <summary>
    /// Shows the prompt over the owner and returns the choice. Queued on the window's dispatcher, so the
    /// WebView2 event that asked has returned before the prompt opens.
    /// </summary>
    public static Task<PermissionChoice> AskAsync(Window owner, string site, CoreWebView2PermissionKind kind)
    {
        return owner.Dispatcher.InvokeAsync(() =>
        {
            var prompt = new PermissionPrompt(site, kind) { Owner = owner };
            prompt.ShowDialog();
            return prompt._choice;
        }).Task;
    }

    private void OnAllowSessionClick(object sender, RoutedEventArgs e)
    {
        _choice = PermissionChoice.AllowSession;
        DialogResult = true;
    }

    private void OnAllowDays25Click(object sender, RoutedEventArgs e)
    {
        _choice = PermissionChoice.AllowDays25;
        DialogResult = true;
    }

    private static string Describe(CoreWebView2PermissionKind kind)
    {
        return kind switch
        {
            CoreWebView2PermissionKind.Camera => "your camera",
            CoreWebView2PermissionKind.Microphone => "your microphone",
            CoreWebView2PermissionKind.Geolocation => "your location",
            CoreWebView2PermissionKind.Notifications => "notifications",
            CoreWebView2PermissionKind.OtherSensors => "your sensors",
            CoreWebView2PermissionKind.ClipboardRead => "your clipboard",
            CoreWebView2PermissionKind.MultipleAutomaticDownloads => "several downloads at once",
            CoreWebView2PermissionKind.FileReadWrite => "your files",
            CoreWebView2PermissionKind.Autoplay => "autoplay",
            CoreWebView2PermissionKind.LocalFonts => "your fonts",
            CoreWebView2PermissionKind.MidiSystemExclusiveMessages => "MIDI devices",
            _ => kind.ToString(),
        };
    }
}
