using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace Haki.Shell;

/// <summary>
/// The Windows file picker behind Choose file on the package drop zone. Process P22 (D7-01 3). Runs on the window's
/// thread, owned by the installer window. Shows *.haki-package.zip files only and returns the file picked, or null when
/// the operator cancels. Built into .NET 9, no package. The package reader (P19) decides whether the file is a package.
/// </summary>
public sealed class PackagePicker
{
    private readonly Window _owner;

    /// <param name="owner">The installer window, so the picker opens over it.</param>
    public PackagePicker(Window owner)
    {
        _owner = owner;
    }

    /// <summary>Shows the picker, starting in startFolder when it exists. Returns the file's full path, or null.</summary>
    public string? Pick(string? startFolder)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose a tool package",
            Filter = "Haki tool package (*.haki-package.zip)|*.haki-package.zip",
            CheckFileExists = true,
            DereferenceLinks = false,
            Multiselect = false,
        };
        if (startFolder is not null && Directory.Exists(startFolder))
        {
            dialog.InitialDirectory = startFolder;
        }

        return dialog.ShowDialog(_owner) == true ? dialog.FileName : null;
    }
}
