# CK.Ng.LocalFileSystemBrowser

An Angular folder browser of the machine of the backend. A page served by a local backend (a development host on
`localhost`, a desktop window) can't open the folder dialog of the operating system, and the one of a desktop host
doesn't exist in a regular browser: this browser asks the backend instead, the same way in both. It sends the
[CK.IO.LocalFileSystem](../CK.IO.LocalFileSystem/README.md) commands; the App references
[CK.LocalFileSystem](../CK.LocalFileSystem/README.md), their handlers, that accept a
[local caller](../CK.LocalFileSystem/README.md#the-local-caller) only.

## The dialog

`pickFolderAsync` opens the browser in a modal and resolves with the chosen folder (its full path), or null when the
dialog is cancelled. It is a function, not a root service: its modal service is the `NzModalService` of the calling
component, that `NzModalModule` provides to the component that imports it.

```ts
// In a component that imports NzModalModule: readonly #modal = inject( NzModalService );
const folder = await pickFolderAsync( this.#modal, {
    title: 'Choose the folder of a solution',
    folder: current,
    markerPatterns: ['ckonf.jsonc', '*.slnx'],
    allowCreate: true,
    dottedNamesAreHidden: true,
    ignoreHiddenFolders: true
} );
```

| `FolderPickerOptions` | |
|---|---|
| `title` | The title of the dialog (by default, "Choose a folder"). |
| `folder` | The folder shown first (by default, or when it doesn't exist, the home folder). |
| `markerPatterns` | The file names (with `*` and `?`) that mark a folder. |
| `isMarked` | What decides the mark of a folder (by default, `markedWhenMatched`: a file matches a marker pattern). |
| `allowCreate` | Whether a folder can be created in the current one. |
| `dottedNamesAreHidden` | Whether a folder whose name starts with a dot is hidden (a folder with the hidden or system attribute always is). |
| `ignoreHiddenFolders` | Whether the hidden folders are ignored at first: "Show hidden folders" starts unchecked. |

A double click on a folder chooses it; "Select this folder" chooses the current one.

## The component

`FolderBrowser` (`ck-folder-browser`) is the browser itself: the current folder (a path that can be typed), its parent,
the home folder and the roots (the drives), its subfolders (a click enters one), the marks, "Show hidden folders" (the
hidden folders that are shown are dimmed) and, when `allowCreate` is true, the creation of a folder in the current one
(which is then entered).

| Member | |
|---|---|
| `folder` | A model: the current folder (null starts at the home folder). |
| `markerPatterns`, `isMarked`, `allowCreate`, `dottedNamesAreHidden`, `ignoreHiddenFolders` | The inputs (see the options of the dialog). |
| `chosen` | An output: the folder that is double clicked. |

A mark is a `FolderMarkPredicate`: it receives a `MarkedFolderInfo` (the `path` and `name` of a folder and its files that
match the marker patterns, `matches`). With no marker pattern, `markedWhenMatched` marks nothing; a predicate can
still mark folders by their path or name.
