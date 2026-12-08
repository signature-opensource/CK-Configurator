# CK.LocalFileSystem

The handlers of the CK.IO.LocalFileSystem commands: they list and create the folders of the machine of the backend and
refuse a caller that is not on that machine.

`LocalFileSystemHandlers` holds the handlers and the incoming validator of the `ICommandLocalCallerOnly` commands;
`LocalCaller.IsLocalRequest` is its rule; `LocalFolders` lists, checks and creates the folders.

See the [README](https://github.com/signature-opensource/CK-Configurator/blob/stable/CK.LocalFileSystem/README.md).
