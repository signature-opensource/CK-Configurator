# CK.LocalFileSystem

The handlers of the [CK.IO.LocalFileSystem](../CK.IO.LocalFileSystem/README.md) commands: they list and create the
folders of the machine of the backend, for a caller on that machine only. The App that serves a folder browser
(CK.Ng.LocalFileSystemBrowser) references it.

## The local caller

`LocalFileSystemHandlers.ValidateLocalCaller` is the incoming validator of the `ICommandLocalCallerOnly` commands: it
refuses a command (the error `LocalFileSystem.NotLocalCaller`) whose HTTP request (`ScopedHttpContext`) is not local
for `LocalCaller.IsLocalRequest`. A request is local when:

- its remote address is a loopback address, **and** its `Host` is a loopback name (`localhost` or a loopback address),
  **and** its `Origin`, when it has one, is a loopback one.
  - The `Host` check refuses a page of another site whose name resolves to a loopback address (DNS rebinding).
  - The `Origin` check refuses a page of another site that posts a command: a "simple" cross-site request (a
    `text/plain` POST) is sent by the browser without a preflight.
- **or** it has no remote address: the in-process endpoint of a desktop window (no port is opened, only the page of the
  window calls it) or a local transport (a named pipe, a unix socket).

A reverse proxy on the machine that forwards the requests of other machines without their forwarded headers makes them
local: such a proxy must forward them (the "ForwardedHeaders" option of the HTTP endpoint).

## The folders

`LocalFolders` lists, checks and creates the folders (`LocalFileSystemHandlers` calls it):

- `LocalFolders.CheckFolder`, `LocalFolders.CheckMarkerPatterns` and `LocalFolders.CheckNewFolder` are the checks of
  the handling validators (the errors `LocalFileSystem.InvalidFolder`, `LocalFileSystem.InvalidMarkerPattern` and
  `LocalFileSystem.InvalidNewFolder`): a folder to list is a full path of an existing folder; a marker pattern is a file
  name with `*` and `?` only (no separator, no `..`); a new folder is a single name, not a reserved one (`CON`,
  `NUL`, `COM1`...), that doesn't exist in an existing parent.
- `LocalFolders.List` lists a folder (`LocalFolderListing`): its `dottedNamesAreHidden` and `ignoreHiddenFolders`
  parameters are the flags of the command (on Unix, .NET already gives the hidden attribute to a dotted name).
  `LocalFolders.CreateFolder` creates a folder.
