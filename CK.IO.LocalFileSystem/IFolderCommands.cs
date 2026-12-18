using CK.Core;
using CK.Cris;
using System.Collections.Generic;

namespace CK.IO.LocalFileSystem;

/// <summary>
/// Lists a folder of the machine of the backend: its subfolders (the unreadable ones are skipped, the hidden ones when
/// <see cref="IgnoreHiddenFolders"/> is true), its parent and the roots of the file system. The folders whose files match <see cref="MarkerPatterns"/> carry the matched
/// names: a client marks them (the folders of a solution, for instance).
/// </summary>
public partial interface IGetFoldersQCommand : ICommand<IFolderListing>, ICommandLocalCallerOnly
{
    /// <summary>
    /// Gets or sets the folder to list. Null or empty for the home folder of the user of the backend.
    /// </summary>
    string? Folder { get; set; }

    /// <summary>
    /// Gets the file name patterns that mark a folder: a name ("ckonf.jsonc") or a pattern with <c>*</c> and <c>?</c>
    /// ("*.slnx"), matched against the files of the folder only (not of its subfolders).
    /// </summary>
    IList<string> MarkerPatterns { get; }

    /// <summary>
    /// Gets or sets whether a folder whose name starts with a dot is hidden. A folder with the hidden or the system
    /// attribute always is.
    /// </summary>
    bool DottedNamesAreHidden { get; set; }

    /// <summary>
    /// Gets or sets whether the hidden folders are skipped. By default, they are listed (see <see cref="ILocalFolder.IsHidden"/>).
    /// </summary>
    bool IgnoreHiddenFolders { get; set; }
}

/// <summary>
/// A folder of a <see cref="IFolderListing"/>.
/// </summary>
public partial interface ILocalFolder : IPoco
{
    /// <summary>
    /// Gets or sets the name of the folder (the path of a root).
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets or sets the full path of the folder.
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets the names of the files of the folder that match a <see cref="IGetFoldersQCommand.MarkerPatterns"/>, sorted.
    /// </summary>
    IList<string> Matches { get; }

    /// <summary>
    /// Gets or sets whether the folder is hidden (see <see cref="IGetFoldersQCommand.DottedNamesAreHidden"/>).
    /// </summary>
    bool IsHidden { get; set; }
}

/// <summary>
/// The result of a <see cref="IGetFoldersQCommand"/>.
/// </summary>
public partial interface IFolderListing : IPoco
{
    /// <summary>
    /// Gets or sets the listed folder (its full path).
    /// </summary>
    string Folder { get; set; }

    /// <summary>
    /// Gets the names of the files of the listed folder that match a <see cref="IGetFoldersQCommand.MarkerPatterns"/>.
    /// </summary>
    IList<string> Matches { get; }

    /// <summary>
    /// Gets or sets the parent of the listed folder, null for a root.
    /// </summary>
    string? Parent { get; set; }

    /// <summary>
    /// Gets the subfolders of the listed folder, sorted by name.
    /// </summary>
    IList<ILocalFolder> Folders { get; }

    /// <summary>
    /// Gets the roots of the file system: the ready drives on Windows, "/" elsewhere.
    /// </summary>
    IList<string> Roots { get; }

    /// <summary>
    /// Gets or sets the home folder of the user of the backend.
    /// </summary>
    string Home { get; set; }
}

/// <summary>
/// Creates a folder in an existing folder of the machine of the backend. Returns the full path of the new folder.
/// </summary>
public partial interface ICreateFolderCommand : ICommand<string>, ICommandLocalCallerOnly
{
    /// <summary>
    /// Gets or sets the folder in which the new one is created.
    /// </summary>
    string Parent { get; set; }

    /// <summary>
    /// Gets or sets the name of the new folder: a single name (no separator), that doesn't exist in <see cref="Parent"/>.
    /// </summary>
    string Name { get; set; }
}
