# CK.IO.LocalFileSystem

The commands that browse the folders of the machine of a backend, for a caller on that machine only: list a folder
(its subfolders, the ones marked by file name patterns) and create a folder.

`IGetFoldersQCommand` (result `IFolderListing`) and `ICreateFolderCommand` are `ICommandLocalCallerOnly` commands.
CK.LocalFileSystem handles them.

See the [README](https://github.com/signature-opensource/CK-Configurator/blob/stable/CK.IO.LocalFileSystem/README.md).
