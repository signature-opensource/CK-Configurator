# CK.IO.LocalFileSystem

The commands that browse the folders of the machine of a backend. A browser can't show the folders of the machine
it runs on, but a backend on the same machine can list them: a client application that edits local files (a solution,
a configuration) asks its backend which folders exist. These commands do that, for a caller on that machine only. They
are handled by [CK.LocalFileSystem](../CK.LocalFileSystem/README.md).

## The local caller

`ICommandLocalCallerOnly` is the command part (an `ICommandEndpointOnly`) of the commands that a caller on another
machine must not send: its incoming validator in CK.LocalFileSystem refuses them when the HTTP request doesn't come
from the machine of the backend (see [the rule](../CK.LocalFileSystem/README.md#the-local-caller)).

## The commands

| Command | Result |
|---|---|
| `IGetFoldersQCommand` (`Folder`, `MarkerPatterns`, `DottedNamesAreHidden`, `IgnoreHiddenFolders`) | `IFolderListing`: the listed folder, its parent, its subfolders, the roots of the file system and the home folder. |
| `ICreateFolderCommand` (`Parent`, `Name`) | `string`: the full path of the new folder. |

`IGetFoldersQCommand.Folder` is a full path, or null (or empty) for the home folder of the user of the backend. The
unreadable subfolders are skipped. A subfolder with the hidden or the system attribute is hidden, and so is a name that
starts with a dot when `IGetFoldersQCommand.DottedNamesAreHidden` is true. The hidden subfolders are listed (their
`ILocalFolder.IsHidden` is true) unless `IGetFoldersQCommand.IgnoreHiddenFolders` is true.

`IGetFoldersQCommand.MarkerPatterns` are the file names that mark a folder: a name (`ckonf.jsonc`) or a pattern with
`*` and `?` (`*.slnx`), at most 32 of them, matched against the files of a folder only (not of its subfolders). The
listed folder (`IFolderListing.Matches`) and each subfolder (`ILocalFolder.Matches`) carry the names of their files
that match: a client marks these folders (the folders of a solution, for instance).

| `IFolderListing` | |
|---|---|
| `Folder` | The listed folder (its full path). |
| `Matches` | The names of its files that match a marker pattern. |
| `Parent` | Its parent, null for a root. |
| `Folders` | Its subfolders (`ILocalFolder`: `Name`, `Path`, `Matches`, `IsHidden`), sorted by name. |
| `Roots` | The roots of the file system: the ready drives on Windows, `/` elsewhere. |
| `Home` | The home folder of the user of the backend. |

`ICreateFolderCommand.Name` is a single name (no separator, not a reserved name) that doesn't exist in the existing
folder `Parent`.
