# CK.Ng.Configurator

The Angular side of the configurator: the TypeScript package `NgConfiguratorPackage` (it requires the Cris endpoint of
CK.Ng.Cris.AspNet, the ng-zorro components of CK.Ng.Zorro, the Markdown component of CK.Ng.Markdown and the folder
browser of [CK.Ng.LocalFileSystemBrowser](../CK.Ng.LocalFileSystemBrowser/README.md), and registers the commands of
[CK.IO.Configurator](../CK.IO.Configurator/README.md)): the opened catalog of the application, its picker, the catalog
page and the editor page.

## The opened catalog: `CatalogSource` and its picker

`CatalogSource` (`catalog-source.ts`, a root service) is the opened catalog of the application and the choice of its
source. The pages of the configurator read it: switching between them reloads nothing.

The picker `<ck-catalog-source-picker>` (`CatalogSourcePickerComponent`) chooses a profile of a World, one field per row (it fits a dialog or a narrow window):

- the World (the URL of the GitHub repository of a Stack, followed by `/tree/main/@{LTS}` for an LTS World, or a local
  folder): "Load" lists the Worlds of its Stack (`IGetWorldsQCommand`: a World list appears when the Stack has LTS
  Worlds) and the branches of the World (`IGetBranchesQCommand`), each with the date of its latest profile;
- the branch: its profiles are listed (`IGetProfilesQCommand`), the latest first, the CI builds tagged "CI";
- the profile: the latest one that has feeds is selected, the ones without feeds are disabled. The deprecated profiles
  are shown only when asked for.

"Open" (`CatalogSource.openAsync`) sends `IOpenCatalogCommand` and reads the configurable types, the commands and the
packages of the catalog (`info`, `types`, `commands`, `packages`). `CatalogSource.source( command )` sets the opened
source on a command.

`<ck-catalog-source-selector>` (`CatalogSourceSelectorComponent`) shows the opened catalog on one line,
`[Stack url - World - profile]` (or `<no catalog>`), with an "Edit" button that opens the picker in a dialog (closed once
a catalog is opened). The shell of an application shows it in its header and sets `CatalogSource.pickerInShell`;
otherwise the pages show the picker.

`<ck-activity-indicator [active]="...">` (`ActivityIndicatorComponent`) shows a spinner with the long activities of the
backend (`IGetActivitiesQCommand`), their step and their elapsed seconds ("Computing the set of the App $Auth3 (12 s)",
"Starting the worker of the catalog - the worker loads its packages... (11 s)"). While `active` is true, it queries them
after half a second, then every second; it shows nothing when the backend runs none. The catalog page and the dialog of
the selector show it while a catalog is opened; the editor page in its bar, while a command runs, a catalog is opened
or the builders check the solution.

## The catalog page

`CatalogPageComponent` is routed at `ckomposable/catalog` (the `ckomposable/` prefix leaves the other routes to the
application: a web application can host the page as it is). It shows the opened catalog:

- **the configurable types**, by level (the configurable real objects, the configurable singletons, the party features,
  the client features),
  each option under its owner (`IConfigurableTypeInfo.OptionOwners`) in the level of its owner, with a detail panel
  (section, values per deployment, secrets, restrictions, levels of the properties);
- **what a selection brings in:** the checked types are the roots of `IGetClosureQCommand` (the candidates are the
  packages of the configurable types);
- **the commands**, with their summary, their exposure and their packages;
- **the packages**, with their description (a tooltip), their direct dependencies and what they contain (links to the
  other tabs); an opened package shows its readme.

The detail panel shows the summary and the remarks of a type, and a package name opens its readme
(`IGetPackageQCommand`). The Markdown is rendered by the `<ck-markdown>` component of CK.Ng.Markdown (CK-TS-Angular).

The page is read-only: its own state (the selection, the closure, the opened packages) is reset when another catalog
is opened. A type that has a configuration model shows its keys as a table (`schemaKeys` of `config-schema.ts`: their
path, type, default, flags and documentation) and its raw JSON Schema. The texts are in the `Res/ts-locales` of the
page, of the picker, of the form and of the package (the names of the
pages: "CK.Configurator.CatalogPage", "CK.Configurator.EditorPage"), default and French.

## The editor page

`EditorPageComponent` is routed at `ckomposable/editor`. It edits the central configuration (`ckonf.jsonc`) of a
solution and its deployments, held by the backend: every action is an editor command that returns the whole state of
a view (`IEditorState`, see [CK.IO.Configurator](../CK.IO.Configurator/README.md#the-editor)).

- **Opening:** without an opened solution, the page shows only the selector of its folder ("Open", "Browse",
  "New solution..."); it is hidden once a solution is opened. The folder of the solution is typed (the last one is remembered in the browser) or chosen with "Browse"
  (`pickFolderAsync`, the same dialog in a browser and in a desktop window): the folders that hold a
  `ckonf.jsonc` or a `*.slnx` are marked, the hidden folders (and the names that start with a dot) are not shown unless
  "Show hidden folders" is checked, a folder can be created, and the chosen one is opened. A folder that is not a
  solution (it has no `ckonf.jsonc`) is refused with this message.
- **The catalog of the document** (its `"$configurator"`) is opened with `CatalogSource.openSourceAsync`: it types and
  checks the document. Without one, "Use the profile {version}..." uses the opened catalog of the picker for the
  document; an opened catalog that is not the one of the document is a warning, with "Open its catalog" and "Change the
  profile of the solution to {version}...". Both open a dialog that shows the impact
  first (`IGetProfileChangeImpactQCommand`: the versions that move by project, the packages of the current profile that
  the new one doesn't produce, the references to the packages that it retired with the version of their tombstone and,
  when its catalog is opened, what replaces them), then changes it (`IChangeProfileCommand`: the `"$configurator"` and
  the versions, one edit). A catalog opened
  by the user stays opened: the catalog of the document is opened again only when it changes. A project whose versions
  are not the ones of the profile is a warning with the fix "Align the versions of {project} on the profile"
  (`IAlignPackageVersionsCommand`).
- **Upgrading the profile:** the home shows the profile of the solution first and "Upgrade the profile...": the same dialog,
  with the choice of the profile among the published profiles of its branch (`IGetSolutionProfilesQCommand`): the
  regular ones, the CI ones with "Show CI profiles" (checked when the solution uses a CI profile; a CI profile's packages
  come from the CI feed, which the `nuget.config` of the solution must list). It opens on the latest regular profile.
  A "Branch" select lists the branches of the World (`IGetBranchesQCommand`, the solution's one selected): choosing
  another branch lists its profiles (a solution moves to the prereleases of an exploratory branch, or back), with a
  warning that the solution follows that branch from then on.
  When the World published a newer profile of its branch (a regular one, or any one for a solution on a CI profile; never
  one of another branch), `"$configurator"`
  has an Info whose fix "Upgrade the profile to {version}..." opens the dialog on it; it is read once per opening (or
  Reload), and never for a solution in a clone of the Stack of its World (CKli owns its versions).
- **The home** (the house of the path, or its view; it is shown when a solution is opened or closed): the profile of
  the solution first (see "Upgrading the profile"), the folder of the solution (the file of the view relative to it; both are links that the operating system opens:
  `IOpenSolutionItemCommand`), the view selector and "New deployment", the files edited
  besides the views, the structure of the solution (its AppContexts, Apps, parties and clients, nested as in the
  document; an item selects its property; the roles come from the check of the document by its catalog: without it,
  the structure says so) and "+ Add an AppContext" (in the central view). "Close" is in the toolbar, after "Check":
  with unsaved edits it is confirmed, "Save and close" (a failed save doesn't close) or "Close without saving".
- **The view:** the central configuration ("Development", "#Dev" in the path) or a deployment, each with its counts of
  errors and warnings and its "new" tag; "New deployment" creates one (its name, the deployment it overlays and "Write its values per
  deployment", checked by default). In the view of a deployment, what it inherits is dimmed (the name of the base it
  comes from), what its overlay writes is marked and what it removes is struck through; the selected property says its
  origin and offers "Write it here" (inherited) or "Revert to inherited" (written), and "Remove this..." is "Remove here...". An
  inherited value per deployment has "Write it here" in the problems too. An undo shows the view of the document it changed.
- **The rows of the tree** are the properties of the view but the entries of a `"$LOCK"` (the lock counter of their
  object), the `"RootPath"` of an AppContext ("Rename..." changes it, with its folders), the `"Apps"` of an AppContext
  (an AppContext has few Apps and `"Apps"` has nothing of its own: its Apps are the rows below the AppContext, one level
  up, and in the path; a link to it selects the AppContext; an `"Apps"` that is not an object stays, with its error)
  and the **folded** properties. The single `"App"` of an AppContext shows the name of its App (`"$Front"`: its
  `"Name"`, or the name of the AppContext with a `$`), in the tree, the path and the structure of the home, as the Apps
  of `"Apps"` show their name (their key).
  A typed property (a singleton, a real object, a party, a feature, an option) is always a row. An untyped property
  inside a model is folded into the page of its owner when it is flat (`ModelSchema.isFlat`, decided on the model, never
  on the value: the tree doesn't change while typing): its values are values, enums, durations, secrets or lists of
  strings, or a dictionary of them, or a nested model or a dictionary of models whose properties are all of them
  (`SqlServer:Databases` is folded). A list, an opaque section, a `"Defaults"` and an open model (the slots of a party)
  are not flat: the `"Local"`, the `"Remotes"` and the `"Tenants"` of an `"AppIdentity"` are rows. A folded property
  and its descendants leave the tree (and the path); their problems count on the row of the owner, and selecting
  one (a problem, a link) selects the page of the owner and scrolls to its row in the form, which flashes.
- **The contextual menu** of a row of the tree (a right click, or Shift+F10 and the menu key on the selected row): the
  actions that apply to it: Collapse/Expand, Edit as JSON..., Comment... (a key that is not the selected page),
  Rename... (an entry of a dictionary), Write it here, Revert to inherited, Lock (the levels that lower the one of
  the property: below the capability of the code, "Init" by default, never "Run"; no Lock when none does) and Unlock,
  then what ends the property: "Plug" or "Unplug..." for a feature or an option (none in a `"Defaults"`: its page
  declares it or not), "Reset to default" for a value (a secret has no default: "Remove"; central view, no
  confirmation), "Remove this {role}..." for a thing (an object, an entry, a party...: "Destroy this..." for an
  AppContext or an App, "Remove here..." in a deployment), then Copy the path. The same menu is the "..." after the path
  (the selected page) and the "..." at the end of the label of each written key of a form; a required key has no
  removal.
- **The "#Dev secrets" node** (central view, after the properties): the development secrets (`#Dev/Secrets.json`), every
  name that a handle resolves to with its status and the properties that use it, its value hidden until "Show" (it is
  set by "Set", removed by "Remove"), then the names of the file that no handle uses ("Remove").
- **The tree** (left): the properties in document order, the ones that have children in the tree collapsible (the keys
  folded into the page of their owner are not rows: a client feature whose keys are flat has no toggle), the typed ones (an AppContext,
  a real object, a party, a feature, a client, an option) with their role, the counts of their errors and warnings, a lock mark (its
  level and what locks it in a tooltip) and a key mark on a secret. The `"$LOCK"` are not rows: the object that holds
  one (an App, a real object) has a lock counter (its patterns and levels in a tooltip) and lists its entries in the
  detail pane: a literal pattern selects the property that it names (its Unlock removes the entry), a pattern (a `*` or
  `[*]` segment) names none: it has "Remove" (`IRemoveLockEntryCommand`). An absent value that a literal pattern locks
  is an "(absent)" row in italic at its place (its detail says what its lock means), with Unlock. A property that the
  `"$LOCK"` of another object locks (a `"Defaults"`: the central `"Defaults:App"` locks the Apps, the `"Defaults"` of an
  `"AppIdentity"` its local party; a pattern above it) has no Unlock: its lock says "from" that object
  (`IEditorNode.LockContainer`) with a link to it, where the entry is unlocked or removed. The paths are shown
  without their "AppContexts:" prefix; the keys of the document don't change. The three panes are the panels of a
  splitter (`nz-splitter`): they take the height of the window, scroll on their own and are resized by their bars; the
  tree collapses (the button before the path, or the arrows of its bar). Their sizes are kept in the local storage.
- **The path** of the selected property, above the panes (`ck-backoffice-breadcrumb`, CK.Ng.Zorro.Breadcrumb): the
  home (the separator after it lists the views: one is selected there), the view ("#Dev" or the name of the deployment:
  the separator after it lists the top of the document, the AppContexts instead of "AppContexts"), then the ancestors
  of the property without "AppContexts" and the "Apps" of an AppContext, and itself. The home and the view select the home, an item selects its
  property; the separator after an item lists its children.
- **The selected property** (centre): no header (the path names it, the tree gives its role). A page of a configurable
  type starts with **its type**: "CrisChannel (CK.AppIdentity.Cris)", the tooltip of the package is its description, its
  name opens its readme (its `docs/Package.md`) in a dialog; a local type shows its assembly; a page without a type (the
  AppContexts, an AppContext, an App) has none. Then **its comment**: the comment written above the property, or a
  default one, dimmed and never written (the comment of its configurable type, its summary and remarks in Markdown;
  "{n} AppContexts exist in this solution." for the AppContexts, "AppContext '{name}' contains {n} Apps." for an
  AppContext); without either, an "Add a comment" link. The pencil
  edits it in place (Save, the closing cross cancels): the text box starts with the written comment (empty without one)
  and the default one stays below it. `ISetCommentCommand` writes it as `//` lines above the property, an empty line
  between the paragraphs, wrapped at 120 columns; an empty comment removes it; one undo step. A type that is there by
  its type only (an implicit page) gets its section `{}` with its comment (`CreateSection`). In a deployment, only a
  property that its overlay writes has its comment edited there. Then an App starts with its "Application folder" and its "Host folder" (each one with its project
  file, `IEditorAppContext.Apps`; links that the operating system opens, the IDE for a project file). The
  `"AppIdentity"` of an App has a fixed structure, always in the tree (written or "Implicit"): its "Local", its
  "Remotes" and its "Tenants"; a tenant has its "Local" and its "Remotes". A party (a "Local", a remote) also has the
  features that are active there without being written (opt-out, or declared in a "Defaults" above), "Implicit" too.
  Each part has its page, and its form is its
  model in the schema of the `"AppIdentity"` (`ck-model-form`'s `submodel`): the page of the `"AppIdentity"` has the
  settings of the level (the store, the strictness, its "Defaults"), the one of a tenant or of a remote its own keys.
  These pages are the general ones: any property that is not folded has its page, its form is the submodel of its
  owner's model (a nested model, an entry of a dictionary: the model of its entries), and a form shows a property that
  is a page by its name, a link to its page (a dictionary also links its entries; "Create" when it is absent).
  **A dictionary that is a page** lists its entries ("+ Add an entry", each entry with its keys that are pages), then
  its "Defaults" (a link, or "Add defaults" in the central view). **An entry's page** is its form with "Rename..."
  (`IRenamePropertyCommand`: its value and its comments are kept; in a deployment, only an entry that its overlay
  writes and doesn't inherit); it is removed at its bottom, as any thing. A page lists, under "Below", its child
  pages that nothing else links (an untyped key that the model doesn't declare).
  The page of the "Local" of an App starts with its "Full name" (`IEditorState.Parties`: derived from the name of the
  App, the domain and the environment of the view, or written: no domain, a fleet) and "Names...": its domain, its
  party and its environment, where each one comes from and how to change it ("Rename the domain...", "Rename..." of
  the App, or of the AppContext of a single App; a deployment's path can't be changed there), and the full name when
  it is written (no domain, the pattern of a fleet); the names stay where the run time reads them (the
  `"AppIdentity"`). The lists: the "Remotes", the "Tenants" and the clients of a "PartyClient" feature (an opt-out
  feature that has its page before anything is written), each entry with its keys (its features), all of them
  selectable (an entry is removed from its page), then "+ Add a client", "+ Add a
  tenant" or "+ Add a remote" that writes `"{Name}": {}` (the sections above it when they are implicit) and selects it.
  A remote that is an App of the solution (`IEditorParty.RemotePaths`) has a tag "The App $X" that selects the App;
  "+ Add a remote" of an App writes `"Remotes:{Name}": {}` (`IAddRemoteCommand`): it lists the Apps that the App
  doesn't have as remotes yet (their `RemoteKey`), and for a remote that is an App, the
  other side of the connection is written in the same edit, unless $Y has it already (the dialog says it). A connection
  with one side is an error, with the fix "Add the remote X to $Y" (`IAddReverseRemoteCommand`); removing a remote that is
  an App removes its two sides, the confirmation names the other one (`IEditorConnection.ReversePaths`). Then its problems, its value (a switch for a boolean, but a feature or an option
  written `true` or `false`: its bottom plugs it; a text for a string, JSON text otherwise; "Edit as JSON" replaces it by
  any value, for a boolean, a string or an object: the comment above the property then the source text of the value with
  its comments, read when the section opens, `IGetValueTextQCommand`; Apply writes both, the comment of the text
  replacing the one of the property; in a deployment, the text that its overlay writes). The bottom of the page is, in
  this order: the specializations of its type (its name and its comment are at the top), what ends the thing, then
  "Edit as JSON". What ends a thing is at the bottom of its page, and in its "..." menus (the page, the rows of a form,
  the tree), never in the lists that show it: a feature or an option is its line of the list of its level (its state,
  its cause, "Plug" or "Unplug..."; in a `"Defaults"`, its three states); an AppContext or an App of the central view
  has "Destroy this AppContext..."/"Destroy this App..." (destroyed with its projects, see below); any other thing (an
  object, an entry of a dictionary, a party, a client...) has "Remove this {role}..." ("Remove this entry...", "Remove
  this property..." without a role), that asks for a confirmation (Undo restores it); in a deployment, "Revert to
  inherited" (what its overlay writes) and "Remove here...". A value is reset from its "..." menu. A configurable real
  object or singleton of the central view is never removed: its section is its configuration, and its exclusion is not
  offered: its consumers would stay. The properties
  are added by the form of the model and the list of a level (its features, its options), or in the JSON text of their object.
- **The editor of a duration** (`ck-timespan-editor`, `TimeSpanEditorComponent`): the days, hours, minutes and seconds of a
  `TimeSpan` in four fields. What overflows is carried (90 minutes are 1 h 30 min) and decimals are accepted. The whole
  value (`"d.hh:mm:ss"`) is written once, when the focus leaves the four fields or on Enter, and only when the duration
  changed. The fields of an absent value show in grey the one that applies; emptying the four fields writes nothing. A value
  that the fields can't show (invalid, negative) is edited as a text.
- **The documentation of a key** (`ck-documentation-text`, `DocumentationTextComponent`), in the form and in the table of the
  keys of the catalog: its first paragraph, the "More" link opens the other ones and the lists.
- **The form of a modeled section** (`ck-model-form`, `ModelFormComponent`: the selected section's type has a
  configuration model, its JSON Schema in the catalog): every property of the model, present or not (never the ones that
  the build writes, `[ConfigurationBuildOutput]`: the catalog ignores them too), its editor by
  kind (a switch, a number, a select for an `enum`, tags for a list of strings, the duration editor for a time span, a text for a string, a uuid
  or an uri, a fieldset for a flat nested model, one fieldset per entry of a flat dictionary (its name and its "..."
  menu: "Remove this entry...") and "Add an entry", the name of a property that is a page as its link (and the links of its entries for a dictionary), the JSON editor
  for another list and an opaque section with a link to its schema), "required", its level (a Compile key is burnt in
  the binary, a Compile secret's value included), secret and per deployment flags, its lock and its origin, its documentation, and for an absent key the value that it takes from a `Defaults`
  level or the default of the model; the page can hide keys (`hidden`: the ones that it edits elsewhere). While an edit is written only its key is disabled (`writing`): the other
  fields stay editable, their edits wait for their turn and are done on the new state of the document, and a page that is
  selected meanwhile is shown once they are emitted. A number is written when its field is left or on Enter, never at each
  digit. The
  `"SealedSection"` that the schema declares in every object is shown only in a section of a `Defaults` (elsewhere it
  seals nothing), and the catalog's table of the keys never shows it. An edit writes the key (`ISetValueCommand` with
  `CreatePath`); clearing a text, a number, the select of an `enum` or the tags of a list removes it, and "Reset to
  default" in its "..." menu removes any value ("Revert to inherited" in a deployment); a secret property is a handle: its name (empty: the automatic
  name, shown as a placeholder), its "#Dev default" (central view: the one of the code is the line above it,
  "#Dev default (from code)", shown even when the input overrides it; an absent secret shows the template of the code) and its status; a missing one has "Configure"
  and a plain value (an error) "Replace it by a handle", both with the automatic name. A required key has no removal
  in its "..." menu; a secret has no default: the menu of an optional one has "Remove". A new entry of a
  dictionary of models gets the automatic name for its required secrets (`ModelSchema.newSection`), and any write of the
  form in a section fills silently the required secrets that it lacks (unless a "Defaults" gives them), in the same
  edit (`ISetValuesCommand`, one undo step); a document that is not edited shows a missing required secret as an error
  whose fix ("Configure X (automatic name)", `ConfigureSecret`) writes its handle (opening never writes). The form is driven by
  `ModelSchema` (`config-schema.ts`, shared with the catalog page's table of the keys, `schemaKeys`). A list of type
  names (`[ConfigurationTypeNames]`: its strings are `x-ck-format: "typeName"`, as the `"Types"` of a client) never
  splits its string on its comma: it is one entry.
- **The `"Types"` of a client** (DS4, the unified type set's declared spaces): its select offers the types of the
  packages of the set of the App that are in a space and that an active client feature of the client covers (written
  and not off, or active without being written), grouped by the least feature that covers them ("TypeScript types",
  "NgApp types"), shown by their C# name (`IGetClientTypeCandidatesQCommand`, loaded by the page for the App of a selected
  client). A client without such a feature has nothing to choose: the form says which features to declare. An entry
  is still typed freely; the checker reports an entry outside the spaces of the client's features as the build does
  (an error, fixed by declaring the feature). A Poco type is an error too: the `"Types"` of a client are packages, a
  Poco type travels by the frontier of the client (add it there) or a package of the client registers it. There is no
  `"TypeScript": { "Types" }`: the TypeScript settings of a type are its `[TypeScriptType]`.
- **The frontier editor** (`ck-frontier-editor`, `FrontierEditorComponent`, FE1): the form shows it for every property,
  and every entry of a dictionary, whose model is `CK.Cris.CrisFrontierConfiguration` (recognized by its model, never by
  the name of a key): the `"Frontier"` of a remote's `"CrisChannel"` (and of its "Defaults"), of a client's `"Cris"`,
  and the named frontiers of an App (its `"Cris": { "Frontiers" }`, a dictionary of frontier editors with "Add an
  entry"). Its `"Types"` and its `"ExcludedTypes"` are rows: a name ("AllExchangeable", "None", a named frontier of
  the App), the glob of an assembly (`"*, Assembly"`) or a type. What each entry is comes from the **CKonf plugins** of
  the profile (KW7): the worker of the catalog configures the App as its build does and runs the analyzers of the
  frontier (`IEditorState.SectionReports`, the problems of the layer "Plugin"): the kind and the exposure of a type, the
  count of the types of a glob; an unknown or refused entry is red, with the message of its problem (an internal command
  in the frontier of a client application: "/.cris" receives the public commands only). The other problems of the
  plugins are under the rows, their fixes on the lists applied there ("AddEntry": a type that a TypeScript package of
  the client needs). Without the plugins (the catalog is not opened, a profile that has none, an inherited frontier),
  the rows say what the candidates know. A type shows its short name and the first sentence of its summary, a click
  unfolds its full name and its whole summary; an assembly unfolds to its commands, each with its summary and why the
  owner of the frontier doesn't get it (excluded, internal, private, or not in the compiled frontier). The summaries are
  the ones of the candidates (`IFrontierCommand.Summary`: the catalog and the local code), also shown by the options. "Add..." and "Exclude..." take a typed entry or an option of the candidates of
  the App (`IGetFrontierCandidatesQCommand`, FE3, loaded by the page for the App of a page whose model has a frontier:
  its named frontiers, the assemblies and the commands of the packages of its set, never a private command). The
  frontier of a client application (the owner of the form is a client feature: the page knows it) offers the public
  commands only. A frontier is written whole (an object, its `"ExcludedTypes"` only when it has some); removing its
  last entry removes it. A frontier that is not written shows the one of a "Defaults" level and "Write it here"; adding
  an entry writes it here. "Edit as JSON" is the fallback, and the only editor of a value that is not an object (a
  string or a list: an error, a frontier is an object). The checker adds an "Info" on a frontier written identically in
  two places of an App (its clients, its remotes): "make it a named frontier of the App" (FE5).
  Under the rows, the **previews** of the plugins (FE4), closed, one per group: "Commands" (the commands that the
  frontier lets its owner send, as the build compiles it: its closure, minus its exclusions; for a client application,
  its public commands), by assembly with the full name as tooltip, and the other groups of the plugins ("Needed by its
  packages", with their fixes). "All types" lists every Poco type of the frontier with its kind, for the diagnosis: the
  state only has its count, the list is read when it is opened (`IGetFrontierTypesQCommand`) and again by the edits
  while it stays opened. A filter box is above the list (every word is in the name, the kind or "protocol"), and the types that every client
  application has, whatever its frontier is, have the tag "protocol". The page reads the commands of the App of the selected node (`IGetAppCommandsQCommand`,
  the App's last build) and gives each editor the build's list of its owner (a client by its name, a remote by its
  path; none for a named frontier): the preview "Commands" says "the build (date): M commands", the commands of the
  preview that are not in the build and the ones of the build that are not in the preview (changed since the build),
  and that the App was never built or changed since its build.
- **The types** of the page are the ones of the opened catalog and the ones of the local code of the Apps
  (`IEditorState.LocalTypes`, once the check by the builders analyzed it): a type of the local code shows "local code
  (Assembly)" where a package type shows its package. At the top of a page, the name of the type opens the page of its
  source file (`SourceUrl`), followed by the page of the source file of its configuration model when it is another file
  (`ConfigurationModelSourceUrl`); a type of the local code adds its source files (the name of the file, its path as
  tooltip), that the operating system opens (`IOpenSolutionItemCommand` "TypeSource" and "ModelSource"): its page is the
  one of the commit of its build, that exists once the commit is pushed.
- **The form of a real object or of a singleton** has the keys of the type that declares it; its documentation lists the keys of its specializations in the catalog, each with its
  package (a key of a specialization is valid only if the AppContext holds it: a warning).
- **The problems** of the document (right): a click selects the property.
- **The packages of an App** (central view: the App, its `"Types"` or its `"ExcludedTypes"` selected): its project file
  (the first line of the pane), "+ Add Package", its packages (below) and its local code: the App project and the local projects that it references, analyzed from their build (their configurable types are marked "local code"). "Local code in {App project} contains N CKomposable Types" (or "has no CKomposable Types"; without a count while it is not analyzed, `IEditorState.LocalAssemblies`) opens their list, closed by default: their short C# names, under their project when the App project references some. The page writes no
  single type in the `"Types"` and no exclusion in the `"ExcludedTypes"`, nor removes one: they are edited as
  properties. The exclusions come back with the refactoring of the engine (the constructor parameters of a type require
  it); until then, an exclusion of the configuration only shows (an excluded or cut package, an excluded type of a
  level). Its packages are a table, as the ones of an
  AppContext (below) with the single column of the App (`IEditorState.Apps`): its heads, "Remove" on each (the
  `PackageReference` of its App project: a dialog that shows what leaves the set and says when the App has no package
  left), then, below a toggle row, the others (brought, excluded or cut by an exclusion).
  "+ Add Package" opens a panel in the page, in place of its button: a filter (a search field: no autofill) and the Model packages of the catalog
  (but CK.AppHost, the package of a Host), alphabetically. Each typed character filters them (their identifier contains the text, its match
  highlighted). The Model packages of the set are grayed, with their head or transitive icon; an excluded one
  ("excluded": adding it would include it again) or a cut one ("cut by") can't be selected; the tooltip of a package is the package tooltip (below), the names of its configurable types follow it, then its spaces as tags, named by the least client feature that covers them ("TypeScript", "NgApp": `ICatalogPackageInfo.Spaces`). A
  click selects a package (the head icon) or unselects it; the impact of the selection
  (`IGetAppPackagesImpactQCommand`) grays at once the packages that it brings (the transitive icon) and says the heads
  optimized out, the opt-out configurable types that come on and the new problems. "Add N packages" (the selected ones
  and what they bring, on the line of the filter) adds the selection in one edit (`IAddAppPackagesCommand`: the ones that no other brings become
  heads); the closing cross after it (Cancel), or a click outside the panel, closes it. The candidates are the ones of `IGetAppPackageCandidatesQCommand`; the packages of
  the set come from the computed set of the App. The fixes of the set of an App ("Add the
  package", "Make it a reference", "Optimize out", "Remove from the Types", and on an AppContext
  "Synchronize the engines of the Builder")
  are buttons on the problems of the selected property and links in the problems pane. The App panel has two
  sections, "Configurable Singletons" (the ones of the set) then "Packages". A singleton comes with its package (no
  checkbox): its name selects its configuration (written or not), its package follows in parentheses. The AppContext panel has the same structure, "Configurable Real Objects" (the ones in the computed set of
  one of its Apps, "in $X" when not all its Apps hold it) then "Packages".
- **The "Partytecture"** (`ck-partytecture-view`, `PartytectureViewComponent`, in any view): the architecture of the System
  as the parties see it, in a panel above the panes. The panel is shown until its button (next to the one of
  the tree) collapses it, and each time the solution has no AppContext; its height and whether it is shown are remembered in the browser, another button gives it the whole
  height. The drawing is read by `IGetPartytectureQCommand` when it is shown, then each time the state changes; its layout is computed
  (`layoutPartytecture`), never stored: the most connected party is in the center column, the others on its left then on
  its right, in document order.

  - "+ Add a party" (next to the buttons of the panel, and in the menu of the background) opens the dialog of a new App: in a
    new AppContext by default, or in an existing one. The "+" of a drawn AppContext chooses it. The new party is selected.
  - The "+" of a party (and "Add a client" of its menu) adds a client: "Angular" (`NgApp`: the
    `TypeScript` that it requires comes with it), "TypeScript only" or "Empty". An Angular client can be served by its party (`Hosting`: its party gets an
    `HttpEndpoint` when it has none). `newClient` ([new-client.ts](Res/new-client.ts)) computes what is written and the packages
    that it needs; `IAddClientCommand` writes them in one edit.
  - Both need the opened catalog and the central view.
  - A party is a box with its tenant domains, a stacked one for a fleet (`× 2..4`), dashed for a party outside the
    solution. A red number counts its errors. Its clients are the small nodes. An AppContext is drawn around its Apps when it
    has several ones or a configured real object (known once the catalog is opened).
  - An arrow enters the node that executes the commands. Its label is the frontier: what the other end can send, its
    name ("All" for `AllExchangeable`; none for several types) then its number of commands. The name is the one of the configuration, the number is the one
    of the last build of the App: dimmed when the configuration changed since, absent when it was never built.
  - The CKonf plugins of the profile draw the sections that they know
    ([CKonfReport.Draw](https://github.com/signature-opensource/CK-Engine/blob/stable/CK.CKonf.Abstractions/README.md#the-drawing)):
    a plugin names a shape, a text, a size and items, this component has the shapes (`shapePath`: an unknown one is a simple
    box). A real object is a node in its AppContext, with its items (the databases of the "SQL Server"); when the
    AppContext has several Apps, it is linked to the ones that have it. A section of a party is a badge under its name
    ("AuthCenter", its URL), one of a client or of a tenant domain is an icon in it. A section inherited from a `"Defaults"` has its badge too: its
    tooltip says where it is written. Without a plugin, a real object is a
    simple box and there is no badge.
  - A connection with a missing side is dashed, with "Missing" at this side: a click on it adds this side (in a deployment too).
  - In the central view the drawing edits the structure (`[editable]`). When the pointer is on a party, a handle on each side
    of it draws a connection: dropped on another party (the ones that can't be a target are dimmed), it adds the two
    remotes in one edit (Undo removes them), or the missing side of a one-sided connection. Escape cancels. A right click
    opens the menu of the tree for the thing: for an App "Add a remote" and "Add a client", for a connection "Remove this connection..."; on
    the background, "Add an AppContext". Delete asks to remove the selected connection or client, never an App. The boxes
    can't be moved. The component edits nothing itself: it emits `connect`, `repair`, `remove` and `menu`.
  - A click selects what the panes edit (a party: its `"Local"`), and the selected property highlights what it belongs to. A click on a label shows
    the commands by package, with links to the frontier (in the page of the `"CrisChannel"` of the remote or of the `"Cris"` of the client,
    written or inherited) and to the "Cris Handling" page.
- **The "Cris Handling" page of an App** (`ck-cris-handling`, `CrisHandlingComponent`, in any view): a virtual node, the last
  child of each App (but the ones whose computed set has no `CK.Cris`; the catalog is not needed). It is no property: never written, without menu, comment nor lock.
  The page shows the `architecture.json` of its host as its last build wrote it (`IGetAppCommandsQCommand`; in a deployment
  view, the one of the host that the build of the deployment generates), "as of its last build (date)", and a note when
  the configuration changed since. The configurator never computes whether a command is handled: the Cris engine says it.
  A block per command: its exposure, its result, its package and its summary (from the catalog), then the methods that
  handle it in the order of their execution (incoming validators, configurators, restorers, handling validators, handler,
  post handlers), its ambient values, its route and who can send it (the client applications, the remotes). A filter
  (commands and handlers) and "Handled here only" (on by default).

  A method links to its source, at the line of its attribute (`IGetHandlerSourcesQCommand`, read after the commands: it may
  start a worker): the page of the file in the commit of its package, or the local file, opened by the backend
  (`IOpenHandlerSourceCommand`: the page never sends a path). The links to the local code need a "Check" (its worker runs
  after it). An App built before its engine described the assembly of the handlers has no links until its next build.
- **An AppContext** (the AppContext selected) starts with the folder of its Builder ("{RootPath}/{Name}.Builder",
  `IEditorState.AppContexts`; "not found" when it doesn't exist) and its project file, links too.
- **"Rename..."** (central view: on an AppContext, on an App, and in their contextual menu) opens a dialog: the name
  with the fixed parts of the project name around it (the prefix that the domain of the solution gives, ".App" or
  ".Builder", explained under it), then what the rename changes, computed as the name is typed
  (`IGetRenameImpactQCommand`): why it is impossible, or the moves, the updated references, the entries of the
  documents, what is deleted (generated), kept (a project of its own path) or left as is (the development state of the
  party). "Also rename the folder" when the "RootPath" is named after the AppContext (checked by default). When a party
  is renamed, a warning says that its identity changes. The single App of an AppContext, named after it, opens the
  dialog of its AppContext. Once renamed (`IRenameCommand`), the renamed item is selected.
- **The domain** (the home: the domain and the prefix that it gives to the project names) has its own "Rename..."
  (central view): the domain and its "GlobalDomainPrefix" (empty for none), the resulting project prefix, then what
  the rename changes (`IGetDomainRenameImpactQCommand`): a warning when the full names of the parties change, and the
  moves of the projects of the Apps when their prefix changes (`IRenameDomainCommand`).
- **The "+" buttons**: a button that opens a dialog or a panel to add something ("+ Add Package", "+ Add an App",
  "+ Add a client", "+ Add a remote", "+ Add an AppContext") starts with the plus icon; a button that confirms an
  addition ("Add N packages", "Add" in a dialog) has none.
- **The package tooltip** (the packages of an AppContext and of an App, "+ Add Package", the packages of a new App):
  "({n} CKomposable Types)" (`ICatalogPackageInfo.CKomposableTypeCount`), then the description of the package.
- **The packages of an AppContext** (central view, the AppContext selected): one row per package that one of its Apps
  references, one column per App, first (the head icon: "head"; the transitive icon, grayed: "Transitive (brought by
  ...)" in its tooltip; excluded or cut; or empty), then the package (the package tooltip); the heads (in any App) first, then, below a
  toggle row ("Transitive dependencies (n)", closed by default), the others. It is read only: a package is added to an App or removed from it on the page of the App only. A last column
  "+ Add an App" (its header) adds an App (its party name; its .App project references CK.AppIdentity only).
- **The packages that a feature opens:** a package that brings features opens the packages that require it once one
  of them is declared (J1). This concerns the packages of the App, not the feature: a feature page says nothing of it.
  The packages are added on the page of the App only; in its "+ Add Package", a selected candidate that a package of
  the set doesn't open says which one and the features to declare.
- **The list of a level** (the page of a party, a remote, a `"Defaults"` of parties or a client: its features; of a
  feature or a client feature: its options): the configurable types of its kind that the App has (in its set, every
  type of the catalog when the set is not computed; a party lists the features of its side: a local party never has a
  feature of the remotes) and the excluded ones, each with what it requires ("requires TypeScript": a client
  feature that another one requires is on without being written, "required by NgApp", and can't be unplugged), its problems and
  a link to its property when it is written or active (an implicit feature, in a local party or a remote). A declared
  feature, or an active one that is not written, whose requirement is
  missing has an error with "Plug TypeScript", that declares it (`true`) where its scope has it. A party (or a feature,
  for its options) plugs an item or not: a "Plug" or "Unplug" button (an unplugged item is dimmed), that writes `true`
  or `false` where the level differs from what it inherits and removes what it writes otherwise (its declaration or its
  section); several items change in one edit (`ISetValuesCommand`, one undo step). Unplugging an item that others
  require (transitively, in the clients of a party too: the run time doesn't unplug a feature whose requirement is
  missing, its party fails) asks for a confirmation that lists them and unplugs them with it. Plugging an item whose
  requirements are not plugged asks for a confirmation that plugs them with it (a requirement that a single available
  item satisfies, transitively, in the party for a client feature) and lets the user choose the others (an abstraction
  that several items implement, or a requirement that only another package brings: "Add the package" closes the
  dialog); a choice is followed by the requirements of the chosen item, that may have to be chosen in turn. The backend
  computes the impact (`IGetPlugImpactQCommand`, again after each choice); an item of another level says where it is.
  Each item says its state, an icon whose shape and fill differ (not only its color): a filled green check when it is on,
  an empty grey ring with a dash when it is off (the ones that another package brings have none: the App doesn't have
  them), and its cause: its type ("by default (opt-out)", "by default (opt-in)"), the level above that gives it ("from"
  with a link to its property), the level itself ("plugged here", "unplugged here"), an exclusion of the App ("excluded
  by the App" with its entry, or its package cut), or a requirement that is off: an option enabled by default is
  disabled with its requirement, as the run time does ("requires PasswordLost, which is off"; plugging it writes it
  with its requirement). A `"Defaults"` declares an item or not: "not declared",
  "on" or "off". The page of an item (its property, written or implicit) ends with its line: its state, its cause and
  "Plug"/"Unplug..." (its three states in a `"Defaults"`); its "..." menu plugs or unplugs it too (an item that its level
  doesn't have, an unknown name, is removed). The backend computes them (`IGetLevelItemsQCommand`), as the run time finds what a level inherits (the
  central `"Defaults:App"` too, and the options of a feature in a `"Defaults"`); they are read again when the state
  changes. An excluded type is greyed, with the entry of the `"ExcludedTypes"` that excludes it, or "cut" when another
  exclusion cuts its package. Then, folded, "{n} more features with a package": the types that another package brings
  (the item state "Package"), each with its package and, in the central view, "Add the package" (`IAddAppPackageCommand`).
- **The structure of the solution:** "New solution..." (by "Open") creates the solution "In a CKli stack" (offered when
  CKli is available: the stack, the folder of the repository in its World, its URL whose last part is its name, a name
  that the World has is refused, and the confirmation that a remote repository is created) or in an "Independent
  folder" (a new or empty folder, typed or chosen with "Browse"), with the domain and the optional global domain prefix, and the catalog to use. "+ Add an AppContext" (in the home, and on the
  page of the `"AppContexts"` node, that lists the AppContexts with their Apps as the home does; not in the contextual
  menu), "+ Add an App" and "Destroy this AppContext..."/"Destroy this App..." (the detail pane and
  the contextual menu of an AppContext or an App) are dialogs:
  a name (a new App, the first App of a new AppContext too, references CK.AppIdentity.Cris, or CK.AppIdentity only
  without the `"CrisChannel"`: its other packages are added on its page; when the central defaults have no frontier, the
  dialog offers to write `AllExchangeable` there), or a confirmation. They write the projects at once (the server refuses unsaved edits): opened
  with unsaved edits, such a dialog says so at its top and its button is "Save and add", "Save and rename" or "Save and
  destroy" (the save of "Save", then the operation; a failed save, a file changed on disk, keeps the dialog open with
  what was typed and the error). The impact of a rename is computed with unsaved edits (on the documents of the editor).
- **Undo, Redo, Save**, the "Not saved" tag (the bar above the path); a file that changed on disk offers "Reload" or
  "Overwrite" (above the path, whatever is selected). The home lists the files that the commands edited besides the
  views (the projects, the development secrets): an unsaved one ends with `*`.
- **The check by the builders:** its status after a save (running, checked, problems found, "changed since") and
  "Check"; the state is polled while it runs, and its problems are tagged "build".

The backend of these commands is [CK.Configurator](../CK.Configurator/README.md): an application that references both
serves the pages.
