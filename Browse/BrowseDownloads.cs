using System;
using System.IO;
using System.Threading.Tasks;
using Haki.Contracts;
using Microsoft.Web.WebView2.Core;

namespace Haki.Browse;

/// <summary>
/// Downloads from the browse view: each one is confirmed by the operator first, then saved to his
/// Downloads folder under a name that does not overwrite anything. Process P13.
/// </summary>
public sealed class BrowseDownloads
{
    private readonly Func<string, string, Task<bool>> _confirm;

    /// <param name="confirm">Asks the operator about a file name from a site; true to save it.</param>
    public BrowseDownloads(Func<string, string, Task<bool>> confirm)
    {
        _confirm = confirm;
    }

    /// <summary>Raised with a tool message for a download that was refused or could not be placed.</summary>
    public event Action<ToolMessage>? Reported;

    /// <summary>Handler for the browse view's DownloadStarting event.</summary>
    public async void OnDownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs args)
    {
        CoreWebView2Deferral deferral = args.GetDeferral();
        try
        {
            string name = Path.GetFileName(args.ResultFilePath);
            string source = args.DownloadOperation.Uri;
            bool save;
            try
            {
                save = await _confirm(name, source);
            }
            catch (Exception ex) when (ex is InvalidOperationException or TaskCanceledException)
            {
                save = false;
            }

            if (!save)
            {
                args.Cancel = true;
                Reported?.Invoke(new ToolMessage(name, "not downloaded", "The download was not confirmed.", "Start it again if you want it."));
                return;
            }

            try
            {
                string folder = DownloadsFolder();
                Directory.CreateDirectory(folder);
                args.ResultFilePath = FreeName(folder, name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                args.Cancel = true;
                Reported?.Invoke(new ToolMessage(name, "not downloaded", $"The Downloads folder could not be used ({ex.Message}).", "Check the folder, then download again."));
            }
        }
        finally
        {
            deferral.Complete();
        }
    }

    private static string DownloadsFolder()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    /// <summary>"name.ext", or "name (1).ext" and so on when that is taken.</summary>
    private static string FreeName(string folder, string name)
    {
        string safe = string.IsNullOrWhiteSpace(name) ? "download" : name;
        string path = Path.Combine(folder, safe);
        string stem = Path.GetFileNameWithoutExtension(safe);
        string extension = Path.GetExtension(safe);
        for (int n = 1; File.Exists(path); n++)
        {
            path = Path.Combine(folder, $"{stem} ({n}){extension}");
        }

        return path;
    }
}
