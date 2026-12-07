using CK.Core;
using CK.TS.Angular;

namespace CK.Ng.LocalFileSystemBrowser;

/// <summary>
/// The browser of the folders of the machine of the backend (<c>ck-folder-browser</c>): a path that can be typed, the
/// parent, the home folder and the roots, the subfolders (a click enters one), the marks of the folders whose files match
/// the marker patterns and, when it is allowed, the creation of a folder. Its <c>folder</c> (a model) is the current
/// folder.
/// </summary>
[NgComponent]
[Package<NgLocalFileSystemBrowserPackage>]
public sealed class FolderBrowserComponent : NgComponent
{
}
