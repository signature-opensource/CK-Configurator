using CK.Core;
using CK.Cris;
using CK.IO.LocalFileSystem;
using System.Collections.Generic;

namespace CK.IO.Configurator;

/// <summary>
/// The view of the solution that a command of the editor targets: the central configuration (null) or a deployment (its
/// name, "#Production"). The view of a deployment is its merged configuration, and its edits are written in its overlay
/// ("Deployment/#Production/ckonf.jsonc"). The returned state is the one of this view.
/// </summary>
public partial interface ICommandEditorView : ICommandPart
{
    /// <summary>
    /// Gets or sets the deployment of the view (its name: "#Production", "Paris/Shop/#Staging"), null for the central
    /// configuration.
    /// </summary>
    string? Deployment { get; set; }
}

/// <summary>
/// Opens a solution: its central configuration ("ckonf.jsonc") and its deployments (the overlays of its "Deployment"
/// folder), the documents of the editor. The backend holds one solution: an opened one (and its unsaved edits) is closed.
/// </summary>
public partial interface IOpenSolutionCommand : ICommand<IEditorState>
{
    /// <summary>
    /// Gets or sets the folder of the solution: its "ckonf.jsonc" is opened.
    /// </summary>
    string Folder { get; set; }
}

/// <summary>
/// Gets the state of a view (a closed state when no solution is opened).
/// </summary>
public partial interface IGetEditorStateQCommand : ICommand<IEditorState>, ICommandEditorView
{
}

/// <summary>
/// Closes the opened solution (its unsaved edits are lost).
/// </summary>
public partial interface ICloseSolutionCommand : ICommand<IEditorState>
{
}

/// <summary>
/// Sets the value of a property. The comments around it are kept. In the view of a deployment, the value is written in
/// its overlay (with the objects of its path that the overlay doesn't have yet).
/// </summary>
public partial interface ISetValueCommand : ICommand<IEditorState>, ICommandEditorView
{
    /// <summary>
    /// Gets or sets the path of the property: its names separated by ':' ("AppContexts:Front:App:Local:HttpEndpoint").
    /// The names are case insensitive, like the configuration keys.
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets the new value (JSON text: <c>"text"</c>, <c>12</c>, <c>true</c>, <c>{ ... }</c>...).
    /// </summary>
    string Json { get; set; }

    /// <summary>
    /// Gets or sets whether a missing property is added with the objects of its path that don't exist (a section that is
    /// <c>true</c> becomes an object): the form of a model writes any of its keys. Always the case in a deployment.
    /// </summary>
    bool CreatePath { get; set; }

    /// <summary>
    /// Gets or sets whether <see cref="Json"/> starts with the comments of the property (the text of
    /// <see cref="IGetValueTextQCommand"/>): they replace the comments above it, no comment removes them ("Edit as JSON").
    /// False keeps them (a form edits a value).
    /// </summary>
    bool WithLeadingComments { get; set; }
}

/// <summary>
/// Sets the comment of a property: the comment of its page, on the lines above it. It is written as <c>//</c> lines (an
/// empty line separates the paragraphs), wrapped at 120 columns; the comments above the property are replaced, an empty
/// comment removes them. One undo step. In the view of a deployment, only a property that its overlay writes has its
/// comment there (the comment of an inherited property is the one of the document that writes it).
/// </summary>
public partial interface ISetCommentCommand : ICommand<IEditorState>, ICommandEditorView
{
    /// <summary>
    /// Gets or sets the path of the property: its names separated by ':' ("AppContexts:Front:App").
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets the comment (its lines, without the comment markers). Null or empty removes the comment.
    /// </summary>
    string? Comment { get; set; }

    /// <summary>
    /// Gets or sets whether the property is written as an empty object (its section, with the missing objects of its
    /// path) when the central configuration doesn't write it: the page of a configurable type that is there by its type
    /// only (an "Implicit" node) gets its comment. Not in the view of a deployment.
    /// </summary>
    bool CreateSection { get; set; }
}

/// <summary>
/// Sets or removes several properties in one edit (one undo step): unplugging a feature unplugs the ones that require it,
/// plugging one plugs its requirements. A value is written with the missing objects of its path (as <see cref="ISetValueCommand.CreatePath"/>); a null
/// value removes the property (in a deployment, as <see cref="IRemovePropertyCommand"/>: it reverts what its overlay
/// writes, or writes null to remove what it inherits). It applies the edits of an <see cref="IPlugImpact"/>.
/// </summary>
public partial interface ISetValuesCommand : ICommand<IEditorState>, ICommandEditorView
{
    /// <summary>
    /// Gets the values to set, in order.
    /// </summary>
    IList<IPropertyValue> Values { get; }
}

/// <summary>
/// A value of an <see cref="ISetValuesCommand"/>.
/// </summary>
public partial interface IPropertyValue : IPoco
{
    /// <summary>
    /// Gets or sets the path of the property: its names separated by ':'.
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets the new value (JSON text), null to remove the property.
    /// </summary>
    string? Json { get; set; }
}

/// <summary>
/// Gets the source text of the value of a property, preceded by the comments above it, with a zero base indentation:
/// "Edit as JSON" (an <see cref="IEditorNode"/> of an object has no value, its comment is not the source text). In the
/// view of a deployment, it is the text that its overlay writes (a <see cref="ISetValueCommand"/> writes there). Null
/// when the document doesn't write the property.
/// </summary>
public partial interface IGetValueTextQCommand : ICommand<string?>, ICommandEditorView
{
    /// <summary>
    /// Gets or sets the path of the property.
    /// </summary>
    string Path { get; set; }
}

/// <summary>
/// Gets the commands of an App as its last build describes them: the <c>"architecture.json"</c> of its host, written by
/// the build after the engine run (the Cris engine says whether the App handles a command; the configurator never
/// computes it). In the view of a deployment, the one of the host that the build of the deployment generates.
/// </summary>
public partial interface IGetAppCommandsQCommand : ICommand<IAppCommands>, ICommandEditorView
{
    /// <summary>
    /// Gets or sets the path of the App ("AppContexts:Front:App").
    /// </summary>
    string AppPath { get; set; }
}

/// <summary>
/// The commands of an App as its last build describes them (<see cref="IGetAppCommandsQCommand"/>).
/// </summary>
public partial interface IAppCommands : IPoco
{
    /// <summary>
    /// Gets or sets the "architecture.json" read (or expected).
    /// </summary>
    string File { get; set; }

    /// <summary>
    /// Gets or sets the write time of the file (UTC, ISO 8601), null when the App has never been built (no file).
    /// </summary>
    string? BuiltAt { get; set; }

    /// <summary>
    /// Gets or sets whether the configuration of the App (its saved documents, its App project) changed since its build.
    /// </summary>
    bool ChangedSince { get; set; }

    /// <summary>
    /// Gets or sets the reason why the file can't be read, null when it is read.
    /// </summary>
    string? Error { get; set; }

    /// <summary>
    /// Gets the commands of the App, handled or not, ordered by name.
    /// </summary>
    IList<IAppCommand> Commands { get; }

    /// <summary>
    /// Gets the events of the App, ordered by name.
    /// </summary>
    IList<IAppEvent> Events { get; }

    /// <summary>
    /// Gets the remotes of the parties of the App that have the Cris channel, ordered by path.
    /// </summary>
    IList<IAppRemote> Remotes { get; }

    /// <summary>
    /// Gets the client applications of the App that send Cris commands, ordered by name.
    /// </summary>
    IList<IAppClient> Clients { get; }
}

/// <summary>
/// A command of an App (<see cref="IAppCommands.Commands"/>): what its build says, and what the catalog says of it.
/// </summary>
public partial interface IAppCommand : IPoco
{
    /// <summary>
    /// Gets or sets the name of the command.
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets or sets its kind: "Command", "CommandWithResult"...
    /// </summary>
    string Kind { get; set; }

    /// <summary>
    /// Gets or sets who may send it: "Public", "Internal" or "Private".
    /// </summary>
    string Exposure { get; set; }

    /// <summary>
    /// Gets or sets the C# name of its result type, null for a command without result.
    /// </summary>
    string? Result { get; set; }

    /// <summary>
    /// Gets or sets whether it carries sensitive data.
    /// </summary>
    bool Sensitive { get; set; }

    /// <summary>
    /// Gets its ambient value fields.
    /// </summary>
    IList<string> AmbientValues { get; }

    /// <summary>
    /// Gets or sets its handler in the App, null when the App doesn't handle it.
    /// </summary>
    IAppHandler? Handler { get; set; }

    /// <summary>
    /// Gets its incoming validators.
    /// </summary>
    IList<IAppHandler> IncomingValidators { get; }

    /// <summary>
    /// Gets its handling validators.
    /// </summary>
    IList<IAppHandler> HandlingValidators { get; }

    /// <summary>
    /// Gets its ambient service configurators.
    /// </summary>
    IList<IAppHandler> Configurators { get; }

    /// <summary>
    /// Gets its ambient service restorers.
    /// </summary>
    IList<IAppHandler> Restorers { get; }

    /// <summary>
    /// Gets its post handlers.
    /// </summary>
    IList<IAppHandler> PostHandlers { get; }

    /// <summary>
    /// Gets or sets the route that receives it from the clients, null when the App has none.
    /// </summary>
    string? Route { get; set; }

    /// <summary>
    /// Gets the paths of the remotes that can send it (<see cref="IAppRemote.Commands"/>).
    /// </summary>
    IList<string> Remotes { get; }

    /// <summary>
    /// Gets the names of the client applications that can send it (<see cref="IAppClient.Commands"/>).
    /// </summary>
    IList<string> Clients { get; }

    /// <summary>
    /// Gets or sets the summary of its primary interface (Markdown), null when the catalog doesn't know it.
    /// </summary>
    string? Summary { get; set; }

    /// <summary>
    /// Gets or sets the package of its primary interface, null when the catalog doesn't know it.
    /// </summary>
    string? Package { get; set; }

    /// <summary>
    /// Gets or sets whether its package is the local code of an App.
    /// </summary>
    bool IsLocal { get; set; }
}

/// <summary>
/// A handler, a validator, a configurator, a restorer or a post handler of a command or of an event of an App: a method.
/// </summary>
public partial interface IAppHandler : IPoco
{
    /// <summary>
    /// Gets or sets the C# name of its owner class.
    /// </summary>
    string Type { get; set; }

    /// <summary>
    /// Gets or sets the name of the method.
    /// </summary>
    string Method { get; set; }

    /// <summary>
    /// Gets or sets the name of the assembly of its owner class, null when the build of the App predates it.
    /// </summary>
    string? Assembly { get; set; }

    /// <summary>
    /// Gets or sets the C# name of the type of its command, event or part parameter (it identifies an overload), null
    /// when the build of the App predates it.
    /// </summary>
    string? Parameter { get; set; }
}

/// <summary>
/// Gets the source files of the handlers of an App (<see cref="IAppHandler"/>): the file and the line that the attribute
/// of the method captured. The workers of the configurator read them (the first call may start one):
/// <see cref="IGetAppCommandsQCommand"/> doesn't wait for them.
/// </summary>
public partial interface IGetHandlerSourcesQCommand : ICommand<IAppHandlerSources>, ICommandEditorView
{
    /// <summary>
    /// Gets or sets the path of the App ("AppContexts:Front:App").
    /// </summary>
    string AppPath { get; set; }
}

/// <summary>
/// The source files of the handlers of an App (<see cref="IGetHandlerSourcesQCommand"/>).
/// </summary>
public partial interface IAppHandlerSources : IPoco
{
    /// <summary>
    /// Gets the sources that are found.
    /// </summary>
    IList<IAppHandlerSource> Sources { get; }

    /// <summary>
    /// Gets or sets whether a handler of the local code has no source: the worker of the local code runs after a check of
    /// the builders (<see cref="ICheckSolutionCommand"/>).
    /// </summary>
    bool LocalUnavailable { get; set; }
}

/// <summary>
/// The source of a handler (<see cref="IAppHandlerSources.Sources"/>).
/// </summary>
public partial interface IAppHandlerSource : IPoco
{
    /// <summary>
    /// Gets or sets the <see cref="IAppHandler.Assembly"/>.
    /// </summary>
    string Assembly { get; set; }

    /// <summary>
    /// Gets or sets the <see cref="IAppHandler.Type"/>.
    /// </summary>
    string Type { get; set; }

    /// <summary>
    /// Gets or sets the <see cref="IAppHandler.Method"/>.
    /// </summary>
    string Method { get; set; }

    /// <summary>
    /// Gets or sets the <see cref="IAppHandler.Parameter"/>.
    /// </summary>
    string Parameter { get; set; }

    /// <summary>
    /// Gets or sets the line of the attribute of the method.
    /// </summary>
    int Line { get; set; }

    /// <summary>
    /// Gets or sets the local file of a handler of the local code (<see cref="IOpenHandlerSourceCommand"/> opens it), null
    /// for a handler of a package.
    /// </summary>
    string? Path { get; set; }

    /// <summary>
    /// Gets or sets the URL of the page of the file at the line, in the commit of the build of its assembly, null when it
    /// is unknown.
    /// </summary>
    string? Url { get; set; }
}

/// <summary>
/// Opens the source file of a handler of the local code of an App (<see cref="IAppHandlerSource.Path"/>) with the
/// operating system of the backend: a handler that the last build of the App describes, a file of the folder of the
/// solution only.
/// </summary>
public partial interface IOpenHandlerSourceCommand : ICommand, ICommandLocalCallerOnly, ICommandEditorView
{
    /// <summary>
    /// Gets or sets the path of the App ("AppContexts:Front:App").
    /// </summary>
    string AppPath { get; set; }

    /// <summary>
    /// Gets or sets the <see cref="IAppHandler.Assembly"/>.
    /// </summary>
    string Assembly { get; set; }

    /// <summary>
    /// Gets or sets the <see cref="IAppHandler.Type"/>.
    /// </summary>
    string Type { get; set; }

    /// <summary>
    /// Gets or sets the <see cref="IAppHandler.Method"/>.
    /// </summary>
    string Method { get; set; }

    /// <summary>
    /// Gets or sets the <see cref="IAppHandler.Parameter"/>.
    /// </summary>
    string Parameter { get; set; }
}

/// <summary>
/// A remote of a party of an App that has the Cris channel (<see cref="IAppCommands.Remotes"/>): what its frontier lets
/// it make the App execute.
/// </summary>
public partial interface IAppRemote : IPoco
{
    /// <summary>
    /// Gets or sets its path in the App ("AppIdentity:Remotes:Worker").
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets the name of its compiled frontier ("AllExchangeable", "Frontier:Who"...).
    /// </summary>
    string Frontier { get; set; }

    /// <summary>
    /// Gets or sets whether it is a remote template: its instances are declared at run time.
    /// </summary>
    bool IsTemplate { get; set; }

    /// <summary>
    /// Gets or sets whether it is inside the System, null for a template.
    /// </summary>
    bool? InsideSystem { get; set; }

    /// <summary>
    /// Gets the commands it can send: the ones of its frontier that the App accepts from it. A template is counted inside
    /// the System (its [Internal] commands reach the App from its instances inside the System only).
    /// </summary>
    IList<string> Commands { get; }

    /// <summary>
    /// Gets the commands named in its frontier that it can't send ("Command: reason").
    /// </summary>
    IList<string> Refused { get; }
}

/// <summary>
/// A client application of an App that sends Cris commands to its "/.cris" endpoint (<see cref="IAppCommands.Clients"/>):
/// what its frontier lets it send. There is no verdict: a command that the App doesn't handle may be relayed by its host.
/// </summary>
public partial interface IAppClient : IPoco
{
    /// <summary>
    /// Gets or sets its name ("App").
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets or sets its frontier, as it could be written (<c>{ "Types": [ "*, Acme.Front" ] }</c>).
    /// </summary>
    string Frontier { get; set; }

    /// <summary>
    /// Gets or sets the name of its run time filter ("Client:App").
    /// </summary>
    string Filter { get; set; }

    /// <summary>
    /// Gets the commands it can send, ordered.
    /// </summary>
    IList<string> Commands { get; }
}

/// <summary>
/// An event of an App (<see cref="IAppCommands.Events"/>).
/// </summary>
public partial interface IAppEvent : IPoco
{
    /// <summary>
    /// Gets or sets the name of the event.
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets or sets its kind: "LocalEvent", "RoutedEvent"...
    /// </summary>
    string Kind { get; set; }

    /// <summary>
    /// Gets or sets who may receive it: "Public", "Internal" or "Private".
    /// </summary>
    string Exposure { get; set; }

    /// <summary>
    /// Gets its handlers.
    /// </summary>
    IList<IAppHandler> Handlers { get; }
}

/// <summary>
/// Adds a property at the end of an object, with the indentation of its siblings (an error if it exists). Enabling an
/// option or a feature is adding its key (<c>true</c> or a section). In the view of a deployment, it is written in its
/// overlay.
/// </summary>
public partial interface IAddPropertyCommand : ICommand<IEditorState>, ICommandEditorView
{
    /// <summary>
    /// Gets or sets the path of the object (empty for the root object).
    /// </summary>
    string ObjectPath { get; set; }

    /// <summary>
    /// Gets or sets the name of the property.
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets or sets the value (JSON text).
    /// </summary>
    string Json { get; set; }
}

/// <summary>
/// Removes a property with its comma, the comments above it and the comment that follows it on its line. In the view of
/// a deployment, an inherited property is removed by a <c>null</c> in the overlay ("Remove here"); a property that only
/// the overlay writes is removed from it. A remote that is an App is removed with its other side
/// (<see cref="IEditorConnection.ReversePaths"/>).
/// </summary>
public partial interface IRemovePropertyCommand : ICommand<IEditorState>, ICommandEditorView
{
    /// <summary>
    /// Gets or sets the path of the property.
    /// </summary>
    string Path { get; set; }
}

/// <summary>
/// Renames a property (an entry of a dictionary), its value and its comments kept. In the view of a deployment, only a
/// property that its overlay writes and that it doesn't inherit can be renamed (an inherited one is renamed where it is
/// written).
/// </summary>
public partial interface IRenamePropertyCommand : ICommand<IEditorState>, ICommandEditorView
{
    /// <summary>
    /// Gets or sets the path of the property.
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets its new name: no ':', not starting with '$', not "Defaults", and not the name of another property
    /// of its object.
    /// </summary>
    string NewName { get; set; }
}

/// <summary>
/// In the view of a deployment, removes a property from its overlay: the deployment inherits it again ("Revert to
/// inherited"). The objects of its path that become empty are removed too when they have no comment and the deployment
/// inherits an object there (an empty object would otherwise create it).
/// </summary>
public partial interface IRevertPropertyCommand : ICommand<IEditorState>, ICommandEditorView
{
    /// <summary>
    /// Gets or sets the path of the property.
    /// </summary>
    string Path { get; set; }
}

/// <summary>
/// Locks a property in the central configuration: an entry of the <c>"$LOCK"</c> of the App or of the configurable real
/// object that contains it (its path relative to it as the pattern). A lock lowers the level of a value: the level is below
/// the capability of the code (<see cref="IEditorNode.MaxLevel"/>, "Init" by default for a value), never "Run", below the
/// level of a lock that the property can't change and not the level of its own entry.
/// </summary>
public partial interface ILockPropertyCommand : ICommand<IEditorState>, ICommandEditorView
{
    /// <summary>
    /// Gets or sets the path of the property.
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets the level: "Compile", "Init" or "Run".
    /// </summary>
    string Level { get; set; }
}

/// <summary>
/// Unlocks a property in the central configuration: removes the literal pattern of a <c>"$LOCK"</c> that names it
/// (<see cref="IEditorNode.CanUnlock"/>).
/// </summary>
public partial interface IUnlockPropertyCommand : ICommand<IEditorState>, ICommandEditorView
{
    /// <summary>
    /// Gets or sets the path of the property.
    /// </summary>
    string Path { get; set; }
}

/// <summary>
/// Removes an entry of a <c>"$LOCK"</c> in the central configuration, even one that names no property (a literal pattern
/// that matches no value burns its absence): the <c>"$LOCK"</c> is removed when it becomes empty.
/// </summary>
public partial interface IRemoveLockEntryCommand : ICommand<IEditorState>, ICommandEditorView
{
    /// <summary>
    /// Gets or sets the path of the object that holds the <c>"$LOCK"</c> (an App, a configurable real object...).
    /// </summary>
    string ObjectPath { get; set; }

    /// <summary>
    /// Gets or sets the pattern: the key of the entry.
    /// </summary>
    string Pattern { get; set; }
}

/// <summary>
/// Sets a development secret: the value of a secret name in <c>#Dev/Secrets.json</c> (a document of the solution, saved
/// with the others), for the build and the run of the development. The returned state is the central view.
/// </summary>
public partial interface ISetDevSecretCommand : ICommand<IEditorState>
{
    /// <summary>
    /// Gets or sets the name of the secret: segments separated by ':' made of letters, digits, '_' and '-'.
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets or sets the value.
    /// </summary>
    string Value { get; set; }
}

/// <summary>
/// Removes a development secret from <c>#Dev/Secrets.json</c>. The returned state is the central view.
/// </summary>
public partial interface IRemoveDevSecretCommand : ICommand<IEditorState>
{
    /// <summary>
    /// Gets or sets the name of the secret.
    /// </summary>
    string Name { get; set; }
}

/// <summary>
/// Gets the value of a development secret (<c>#Dev/Secrets.json</c>), null when it has none: the editor shows it when it
/// is asked to. Local callers only.
/// </summary>
public partial interface IGetDevSecretQCommand : ICommand<string?>, ICommandLocalCallerOnly
{
    /// <summary>
    /// Gets or sets the name of the secret.
    /// </summary>
    string Name { get; set; }
}

/// <summary>
/// Creates a deployment: its overlay ("Deployment/{Name}/ckonf.jsonc") is written at the next save. The returned state is
/// the view of the new deployment.
/// </summary>
public partial interface ICreateDeploymentCommand : ICommand<IEditorState>
{
    /// <summary>
    /// Gets or sets the name of the deployment: its path in the "Deployment" folder, its environment ('#' and a name) after
    /// the parts of its domain ("#Staging", "Paris/Shop/#Production").
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets or sets the deployment that the new one overlays (its <c>"$BASE"</c>), null for the central configuration.
    /// </summary>
    string? Base { get; set; }

    /// <summary>
    /// Gets or sets whether the values per deployment that the new deployment would inherit are written in its overlay,
    /// with their inherited value (to change where they differ): the ones that the static checks find (the
    /// <c>"$PER_DEPLOYMENT"</c> markers and the declarations of the types of the catalog). The ones that only the code
    /// declares are reported by the check of the builders.
    /// </summary>
    bool WriteValuesPerDeployment { get; set; }
}

/// <summary>
/// The App whose packages a command edits: the App, or a property in it (the path of a problem). The packages of an App are
/// edited in the central configuration and in the App project, with the catalog of the solution.
/// </summary>
public partial interface ICommandAppPath : ICommandPart
{
    /// <summary>
    /// Gets or sets the path of the App ("AppContexts:Front:App") or of a property in it ("AppContexts:Front:App:Types").
    /// </summary>
    string AppPath { get; set; }
}

/// <summary>
/// Adds a package of the catalog to an App: the packages of an App are the references of its App project. Nothing is
/// written in the App project when the App references it already (a head brings it, or it is one); otherwise its
/// <c>PackageReference</c> (at the version of the catalog) is added and the heads that it brings are optimized out. Its
/// exclusions leave the <c>"ExcludedTypes"</c> and its entries the <c>"Types"</c>. One edit of the two documents (one
/// undo). In the view of a deployment, the package is added to the deployment instead (its
/// <c>"Deployment:Apps:$Name:Packages"</c>), never to the App project.
/// </summary>
public partial interface IAddAppPackageCommand : ICommand<IEditorState>, ICommandEditorView, ICommandAppPath
{
    /// <summary>
    /// Gets or sets the package identifier.
    /// </summary>
    string PackageId { get; set; }
}

/// <summary>
/// Adds several packages to an App (J5), in one edit: the ones that no other of them brings become heads (their
/// <c>PackageReference</c>, <see cref="IGetAppPackagesImpactQCommand"/> tells them before), the others come with them. The
/// central configuration only.
/// </summary>
public partial interface IAddAppPackagesCommand : ICommand<IEditorState>, ICommandEditorView, ICommandAppPath
{
    /// <summary>
    /// Gets the package identifiers.
    /// </summary>
    IList<string> PackageIds { get; }
}

/// <summary>
/// Adds a client to the party of an App with the packages that it needs, in one edit (one undo): the packages that the App
/// lacks (as <see cref="IAddAppPackagesCommand"/>), the entry <c>"AppIdentity:Local:PartyClient:{Name}"</c>, and the
/// "HttpEndpoint" of the party when the client needs one. The central configuration only.
/// </summary>
public partial interface IAddClientCommand : ICommand<IEditorState>, ICommandAppPath
{
    /// <summary>
    /// Gets or sets the name of the client.
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets the packages that the client needs: the ones that the App has already are left as they are.
    /// </summary>
    IList<string> PackageIds { get; }

    /// <summary>
    /// Gets or sets the section of the client (a JSON object: its features).
    /// </summary>
    string Json { get; set; }

    /// <summary>
    /// Gets or sets the section of the "HttpEndpoint" of the party (JSON), null when the client needs none. It is written
    /// only when the App has no "HttpEndpoint".
    /// </summary>
    string? HttpEndpointJson { get; set; }
}

/// <summary>
/// Removes a head of an App: the <c>PackageReference</c> of its App project. What only it brings leaves the set
/// (<see cref="IGetAppPackageImpactQCommand"/> with <see cref="IGetAppPackageImpactQCommand.Removal"/> tells it before).
/// </summary>
public partial interface IRemoveAppPackageCommand : ICommand<IEditorState>, ICommandEditorView, ICommandAppPath
{
    /// <summary>
    /// Gets or sets the package identifier: a <c>PackageReference</c> of the App project.
    /// </summary>
    string PackageId { get; set; }
}

/// <summary>
/// Synchronizes the engines of the Builder of an AppContext with the packages of its Apps: the smallest set of the
/// engines that their Models require (<c>[RequiredEngine]</c>), the missing ones added, the others removed. One edit of
/// the Builder project. The fix "SyncEngines".
/// </summary>
public partial interface ISyncBuilderEnginesCommand : ICommand<IEditorState>, ICommandEditorView
{
    /// <summary>
    /// Gets or sets the name of the AppContext.
    /// </summary>
    string AppContext { get; set; }
}

/// <summary>
/// Adds a single type to the <c>"Types"</c> of an App: its assembly qualified name only (a package is added with
/// <see cref="IAddAppPackageCommand"/>; the kind of an external type is declared by an adapter package).
/// </summary>
public partial interface IAddAppTypeCommand : ICommand<IEditorState>, ICommandEditorView, ICommandAppPath
{
    /// <summary>
    /// Gets or sets the assembly qualified name: <c>"Namespace.Type, Assembly"</c>.
    /// </summary>
    string TypeName { get; set; }
}

/// <summary>
/// Gets the names that <see cref="IAddAppTypeCommand"/> suggests: the public types of the assemblies of the catalog
/// packages that the App references, without the ones of its <c>"Types"</c>.
/// </summary>
public partial interface IGetAppTypeCandidatesQCommand : ICommand<IList<string>>, ICommandAppPath
{
}

/// <summary>
/// Gets what the frontier editor offers in "Add..." for the Cris frontiers of an App (the <c>"Types"</c> and
/// <c>"ExcludedTypes"</c> of a <c>CK.Cris.CrisFrontierConfiguration</c>): the named frontiers of the App and the commands
/// of the catalog packages of its set (an excluded package or type leaves), with their exposure and their assembly (an
/// assembly is offered as its glob, <c>"*, Assembly"</c>). The build stays the reference: it compiles the closure.
/// </summary>
public partial interface IGetFrontierCandidatesQCommand : ICommand<IFrontierCandidates>, ICommandAppPath
{
}

/// <summary>
/// Gets all the Poco types of a Cris frontier, as the CKonf plugins of the profile compiled it at the last edit: the
/// preview group "All types" (<see cref="IEditorSectionReport.TypeCount"/>), that the frontier editor shows on demand.
/// Empty when the plugins don't report on the section.
/// </summary>
public partial interface IGetFrontierTypesQCommand : ICommand<IList<IEditorReportPreview>>
{
    /// <summary>
    /// Gets or sets the path of the frontier (<see cref="IEditorSectionReport.Path"/>).
    /// </summary>
    string Path { get; set; }
}

/// <summary>
/// The candidates of the frontiers of an App (<see cref="IGetFrontierCandidatesQCommand"/>).
/// </summary>
public partial interface IFrontierCandidates : IPoco
{
    /// <summary>
    /// Gets the named frontiers that the App reads (its <c>"Cris": { "Frontiers": { ... } }</c> and the one of the central
    /// <c>"Defaults:App"</c>: the entries of the dictionaries of frontiers, found by their model), ordered by name.
    /// </summary>
    IList<INamedFrontier> NamedFrontiers { get; }

    /// <summary>
    /// Gets the commands of the packages of the set of the App, ordered by name.
    /// </summary>
    IList<IFrontierCommand> Commands { get; }
}

/// <summary>
/// A named frontier of an App (<see cref="IFrontierCandidates.NamedFrontiers"/>): the preview of a frontier that names it
/// expands its entries.
/// </summary>
public partial interface INamedFrontier : IPoco
{
    /// <summary>
    /// Gets or sets its name.
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets its "Types".
    /// </summary>
    IList<string> Types { get; }

    /// <summary>
    /// Gets its "ExcludedTypes".
    /// </summary>
    IList<string> ExcludedTypes { get; }
}

/// <summary>
/// A command that a frontier can name (<see cref="IFrontierCandidates.Commands"/>).
/// </summary>
public partial interface IFrontierCommand : IPoco
{
    /// <summary>
    /// Gets or sets the name of the command (its <c>[ExternalName]</c> or its C# name).
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets or sets the entry that names it: the assembly qualified name of its primary interface
    /// (<c>"Acme.ICreateOrderCommand, Acme"</c>).
    /// </summary>
    string TypeName { get; set; }

    /// <summary>
    /// Gets or sets the assembly of its primary interface: <c>"*, Assembly"</c> brings it.
    /// </summary>
    string Assembly { get; set; }

    /// <summary>
    /// Gets or sets its exposure: "Public", "Internal" or "Private" (a private command is never in a frontier, an internal
    /// one is never sent by a client application).
    /// </summary>
    string Exposure { get; set; }

    /// <summary>
    /// Gets or sets the summary of its primary interface (Markdown), null when it has none.
    /// </summary>
    string? Summary { get; set; }
}

/// <summary>
/// Gets what the <c>"Types"</c> of a client offers in "Add..." (DS4): the types of the catalog packages of the set of the
/// App that are in a space (an excluded package or type leaves), with the client features whose space covers them, and
/// their assemblies (<c>"*, Assembly"</c>: the types of the assembly in the spaces of the client's features). The editor
/// offers the ones that a feature of the client covers, grouped by the least feature ("TypeScript" packages, "NgApp"
/// packages). A client's features are not offered: their keys declare them.
/// </summary>
public partial interface IGetClientTypeCandidatesQCommand : ICommand<IList<IClientTypeCandidate>>, ICommandAppPath
{
}

/// <summary>
/// A type that the <c>"Types"</c> of a client can name (<see cref="IGetClientTypeCandidatesQCommand"/>).
/// </summary>
public partial interface IClientTypeCandidate : IPoco
{
    /// <summary>
    /// Gets or sets the C# name of the type (or <c>"*, Acme"</c> for an assembly).
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets or sets the entry that names it: its assembly qualified name (<c>"Acme.AcmePackage, Acme"</c>) or
    /// <c>"*, Acme"</c>.
    /// </summary>
    string TypeName { get; set; }

    /// <summary>
    /// Gets the names of the client features whose space covers it (all its spaces), the least first: a client has the
    /// type when it declares one of them.
    /// </summary>
    IList<string> Features { get; }
}

/// <summary>
/// Removes an entry of the <c>"Types"</c> of an App: a single type, or a package written there (an error).
/// </summary>
public partial interface IRemoveAppTypeCommand : ICommand<IEditorState>, ICommandEditorView, ICommandAppPath
{
    /// <summary>
    /// Gets or sets the entry: a type name or <c>"*, Assembly"</c>.
    /// </summary>
    string Entry { get; set; }
}

/// <summary>
/// Removes an entry of a list of type names in the central configuration (the <c>"Types"</c> or <c>"ExcludedTypes"</c>
/// of a client): the fix "RemoveEntry".
/// </summary>
public partial interface IRemoveEntryCommand : ICommand<IEditorState>, ICommandEditorView
{
    /// <summary>
    /// Gets or sets the path of the list.
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets the entry: a type name or <c>"*, Assembly"</c>.
    /// </summary>
    string Entry { get; set; }
}

/// <summary>
/// Excludes a package (<c>"*, Assembly"</c>) or a single type from an App: an entry of its <c>"ExcludedTypes"</c>.
/// </summary>
public partial interface IExcludeAppPackageCommand : ICommand<IEditorState>, ICommandEditorView, ICommandAppPath
{
    /// <summary>
    /// Gets or sets the entry: <c>"*, Assembly"</c> or a type name.
    /// </summary>
    string Entry { get; set; }

    /// <summary>
    /// Gets the single types excluded with it, in the same edit: the <see cref="IExclusionImpact.Requirers"/> of its
    /// preview ("Exclude with what requires it").
    /// </summary>
    IList<string> Requirers { get; }
}

/// <summary>
/// Computes what an exclusion takes out of the set of an App before doing it: the set with the exclusion, by the worker of
/// the catalog, and the single types that require what it excludes.
/// </summary>
public partial interface IGetExclusionImpactQCommand : ICommand<IExclusionImpact>, ICommandAppPath
{
    /// <summary>
    /// Gets or sets the entry: <c>"*, Assembly"</c> or a type name.
    /// </summary>
    string Entry { get; set; }
}

/// <summary>
/// What an exclusion takes out of the set of an App.
/// </summary>
public partial interface IExclusionImpact : IPoco
{
    /// <summary>
    /// Gets or sets the entry of the <c>"ExcludedTypes"</c>: <c>"*, Assembly"</c> or a type name.
    /// </summary>
    string Entry { get; set; }

    /// <summary>
    /// Gets the Model assemblies that leave the set (excluded or cut).
    /// </summary>
    IList<string> Leaving { get; }

    /// <summary>
    /// Gets the full names of the configurable types that leave the set.
    /// </summary>
    IList<string> LeavingTypes { get; }

    /// <summary>
    /// Gets the requirements that it breaks, or why the set is not computed.
    /// </summary>
    IList<string> Problems { get; }

    /// <summary>
    /// Gets or sets whether <see cref="Requirers"/> are found: false when more than 10 rounds of the worker are needed or a
    /// requiring type is not in the catalog (the exclusion can then only be done alone).
    /// </summary>
    bool HasRequirers { get; set; }

    /// <summary>
    /// Gets the single types to exclude with it so that nothing breaks ("Exclude with what requires it"): empty when
    /// nothing breaks.
    /// </summary>
    IList<string> Requirers { get; }
}

/// <summary>
/// Includes again an excluded package (<c>"*, Assembly"</c>) or single type: removes its entry from the
/// <c>"ExcludedTypes"</c> of the App.
/// </summary>
public partial interface IIncludeAgainCommand : ICommand<IEditorState>, ICommandEditorView, ICommandAppPath
{
    /// <summary>
    /// Gets or sets the entry: <c>"*, Assembly"</c> or a type name.
    /// </summary>
    string Entry { get; set; }
}

/// <summary>
/// Sets the source of the catalog of the solution: the <c>"$configurator"</c> root key of its central configuration (an
/// edit). The catalog types and checks the documents once it is opened (<see cref="IOpenCatalogCommand"/>).
/// </summary>
public partial interface ISetCatalogSourceCommand : ICommand<IEditorState>, ICommandCatalogSource, ICommandEditorView
{
}

/// <summary>
/// Gets what changing the profile of the solution (<see cref="IChangeProfileCommand"/>) changes, without changing
/// anything: the <c>PackageReference</c>s of its projects to the packages of the new profile that move to its version,
/// and the ones to the packages of the current profile that the new one doesn't produce (each one a problem). The other
/// packages (third-party ones) are never touched.
/// </summary>
public partial interface IGetProfileChangeImpactQCommand : ICommand<IProfileImpact>, ICommandCatalogSource
{
}

/// <summary>
/// Changes the profile of the solution: its <c>"$configurator"</c> and the versions of the <c>PackageReference</c>s of
/// its projects to the packages that the new profile produces (see <see cref="IGetProfileChangeImpactQCommand"/>). One
/// edit (one undo); the documents must be saved. The catalog of the new profile checks the solution once it is opened
/// (<see cref="IOpenCatalogCommand"/>): the engines of the Builders are the fix "SyncEngines".
/// </summary>
public partial interface IChangeProfileCommand : ICommand<IEditorState>, ICommandCatalogSource, ICommandEditorView
{
}

/// <summary>
/// Aligns the versions of the <c>PackageReference</c>s of a project of the solution (or of all of them) to the packages
/// that the profile of the opened catalog produces. One edit (one undo). The fix "AlignVersions".
/// </summary>
public partial interface IAlignPackageVersionsCommand : ICommand<IEditorState>, ICommandEditorView
{
    /// <summary>
    /// Gets or sets the project (its path relative to the solution folder), null for all the projects of the solution.
    /// </summary>
    string? Project { get; set; }
}

/// <summary>
/// What changing the profile of the solution changes (<see cref="IGetProfileChangeImpactQCommand"/>).
/// </summary>
public partial interface IProfileImpact : IPoco
{
    /// <summary>
    /// Gets or sets why the profile can't be changed (it can't be read), null when it can.
    /// </summary>
    string? Error { get; set; }

    /// <summary>
    /// Gets or sets the version of the current profile, null when the solution has none or when it can't be read (the
    /// packages that the new profile doesn't produce are then unknown).
    /// </summary>
    string? CurrentVersion { get; set; }

    /// <summary>
    /// Gets the changes, by project.
    /// </summary>
    IList<IProfileChange> Changes { get; }
}

/// <summary>
/// A <c>PackageReference</c> that a change of profile changes, or that the new profile doesn't produce
/// (<see cref="IProfileImpact.Changes"/>).
/// </summary>
public partial interface IProfileChange : IPoco
{
    /// <summary>
    /// Gets or sets the project (its path relative to the solution folder).
    /// </summary>
    string Project { get; set; }

    /// <summary>
    /// Gets or sets the package.
    /// </summary>
    string PackageId { get; set; }

    /// <summary>
    /// Gets or sets its current version.
    /// </summary>
    string Version { get; set; }

    /// <summary>
    /// Gets or sets its version in the new profile, null when the new profile doesn't produce it (a problem: the reference
    /// is not changed).
    /// </summary>
    string? NewVersion { get; set; }

    /// <summary>
    /// Gets or sets the version of the tombstone of the package when the new profile retired it (no <see cref="NewVersion"/>:
    /// the reference is not changed and fails the build until it is removed).
    /// </summary>
    string? RetiredSince { get; set; }

    /// <summary>
    /// Gets or sets the description of its tombstone (what replaces it), when the catalog of the new profile is opened
    /// (otherwise the problems of the solution give it once the profile is changed).
    /// </summary>
    string? RetiredReason { get; set; }
}

/// <summary>
/// Lists the published profiles of a branch of the World of the solution (by default the branch of its profile), the
/// latest first (the deprecated ones and the ones without feeds are not listed): the choices of "Upgrade the profile".
/// Empty when the solution has no profile or uses the local profile of its World.
/// </summary>
public partial interface IGetSolutionProfilesQCommand : ICommand<IList<IProfileInfo>>
{
    /// <summary>
    /// Gets or sets the branch whose profiles are listed: "stable", "alpha" to "zulu", "explo/{name}" (the branches of
    /// the World: see <see cref="IGetBranchesQCommand"/>). Null for the branch of the profile of the solution.
    /// </summary>
    string? Branch { get; set; }
}

/// <summary>
/// Undoes the last edit, in any document: the returned state is the view of the document that it changed.
/// </summary>
public partial interface IUndoCommand : ICommand<IEditorState>
{
}

/// <summary>
/// Redoes the last undone edit: the returned state is the view of the document that it changed.
/// </summary>
public partial interface IRedoCommand : ICommand<IEditorState>
{
}

/// <summary>
/// Saves the documents that have unsaved edits. When one of them changed on disk since it was read
/// (<see cref="IEditorDocument.ChangedOnDisk"/>), the save is refused unless <see cref="Overwrite"/> is true. Once
/// saved, the builders of the solution check the configuration (<see cref="IEditorState.CheckStatus"/>).
/// </summary>
public partial interface ISaveCommand : ICommand<IEditorState>, ICommandEditorView
{
    /// <summary>
    /// Gets or sets whether the files that changed on disk are overwritten.
    /// </summary>
    bool Overwrite { get; set; }
}

/// <summary>
/// Reads the documents again (and finds the deployments again): the edits (and their undo history) are lost.
/// </summary>
public partial interface IReloadCommand : ICommand<IEditorState>, ICommandEditorView
{
}

/// <summary>
/// Checks the saved configuration again with the builders of the solution (see <see cref="IEditorState.CheckStatus"/>).
/// </summary>
public partial interface ICheckSolutionCommand : ICommand<IEditorState>, ICommandEditorView
{
}

/// <summary>
/// Creates a solution in a new (or empty) folder and opens it: its ".slnx", its "ckonf.jsonc" (its domain, the source of
/// its catalog, no AppContext), its "nuget.config" (the feeds of the profile, never a credential), "global.json",
/// "Directory.Build.props" and ".gitignore"; then "git init" and a first commit. The catalog (<see cref="ICommandCatalogSource"/>)
/// must be opened: the packages are written at the versions of its profile.
/// </summary>
public partial interface ICreateSolutionCommand : ICommand<IEditorState>, ICommandCatalogSource
{
    /// <summary>
    /// Gets or sets the folder of the solution: it doesn't exist or it is empty.
    /// </summary>
    string Folder { get; set; }

    /// <summary>
    /// Gets or sets the domain of the solution ("Acme/Shop": '/' separated segments): the domain of its parties.
    /// </summary>
    string Domain { get; set; }

    /// <summary>
    /// Gets or sets the prefix of the domain that the names of the projects leave out: the domain or one of its prefixes,
    /// the domain itself when null (the projects of an App are named after its party: "Shop.App").
    /// </summary>
    string? GlobalDomainPrefix { get; set; }
}

/// <summary>
/// Adds an AppContext with its first App ("$Name"): its entry in the "AppContexts" (its "RootPath" is its name), its
/// Builder (CK.AppBuilder and the engines that the packages require), the ".App" project of the App (the packages are its
/// PackageReferences) and its ".Host" project, in a folder of the ".slnx". The files are written at once (the solution must
/// have no unsaved edit), then the Builder checks the configuration.
/// </summary>
public partial interface IAddAppContextCommand : ICommand<IEditorState>
{
    /// <summary>
    /// Gets or sets the name of the AppContext (letters, digits, '_' and '-').
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets the packages of its App (at least one).
    /// </summary>
    IList<string> Packages { get; }

    /// <summary>
    /// Gets or sets whether the parties accept every exchangeable command of their remotes when their configuration says
    /// nothing else: "AllExchangeable" is written as the frontier of the "CrisChannel" in the central defaults of the Apps
    /// ("Defaults:App:AppIdentity:Defaults"), unless they have a frontier.
    /// </summary>
    bool AcceptAllExchangeable { get; set; }
}

/// <summary>
/// Adds an App to an AppContext: its entry in "Apps", keyed by its name (a single "App" becomes the first one), its ".App" project (the
/// packages are its PackageReferences) and its ".Host" project, in the folder of the Builder in the ".slnx"; the Builder
/// references the new App project and gets the engines that it lacks. The files are written at once (the solution must have
/// no unsaved edit), then the Builder checks the configuration.
/// </summary>
public partial interface IAddAppCommand : ICommand<IEditorState>
{
    /// <summary>
    /// Gets or sets the name of the AppContext.
    /// </summary>
    string AppContext { get; set; }

    /// <summary>
    /// Gets or sets the party of the App ("Jobs" or "$Jobs": letters, digits, '_' and '-').
    /// </summary>
    string Party { get; set; }

    /// <summary>
    /// Gets the packages of the App (at least one).
    /// </summary>
    IList<string> Packages { get; }

    /// <summary>
    /// Gets or sets whether the parties accept every exchangeable command of their remotes when their configuration says
    /// nothing else: "AllExchangeable" is written as the frontier of the "CrisChannel" in the central defaults of the Apps
    /// ("Defaults:App:AppIdentity:Defaults"), unless they have a frontier.
    /// </summary>
    bool AcceptAllExchangeable { get; set; }
}

/// <summary>
/// Adds a remote to an App of the central configuration: its entry <c>"AppIdentity:Remotes:{Name}": {}</c>. A remote whose
/// key is the <see cref="IEditorParty.RemoteKey"/> of another App is that App: this App gets the App as a remote too (when
/// it doesn't have it), the two sides of a connection in one edit (one undo). A connection between two Apps with one side is
/// an error.
/// </summary>
public partial interface IAddRemoteCommand : ICommand<IEditorState>
{
    /// <summary>
    /// Gets or sets the path of the App ("AppContexts:Front:App").
    /// </summary>
    string AppPath { get; set; }

    /// <summary>
    /// Gets or sets the key of the remote ("Auth3", the party name of an App without its '$', or the name of another party).
    /// </summary>
    string Name { get; set; }
}

/// <summary>
/// Adds the missing side of a connection between two Apps (the fix "AddReverseRemote"): the App that the remote is gets the
/// party that declares it (the App, or its tenant domain with its "DomainName") as a remote.
/// </summary>
public partial interface IAddReverseRemoteCommand : ICommand<IEditorState>, ICommandEditorView
{
    /// <summary>
    /// Gets or sets the path of the remote whose other side is missing.
    /// </summary>
    string Path { get; set; }
}

/// <summary>
/// Removes an App: its entry (and its entries in the deployments), its ".App" and ".Host" projects (their folders are deleted), their entries in the ".slnx" and
/// the reference of the Builder. The single App of an AppContext is removed with the AppContext. A commit point is made
/// first when the repository is dirty: git is the undo.
/// </summary>
public partial interface IRemoveAppCommand : ICommand<IEditorState>
{
    /// <summary>
    /// Gets or sets the name of the App ("$Jobs").
    /// </summary>
    string AppName { get; set; }
}

/// <summary>
/// Removes an AppContext: its entry (and its entries in the deployments), its Builder and the projects of its Apps (their
/// folders are deleted), their entries in the ".slnx". A commit point is made first when the repository is dirty: git is the
/// undo.
/// </summary>
public partial interface IRemoveAppContextCommand : ICommand<IEditorState>
{
    /// <summary>
    /// Gets or sets the name of the AppContext.
    /// </summary>
    string Name { get; set; }
}

/// <summary>
/// Opens an item of the solution with the operating system: a folder in its file manager, a file with its application
/// (a ".csproj" in the IDE, a "ckonf.jsonc" in the JSON editor, a source file). The backend resolves the path of the
/// item: an arbitrary path is never opened (a program would run).
/// </summary>
public partial interface IOpenSolutionItemCommand : ICommand, ICommandLocalCallerOnly, ICommandEditorView
{
    /// <summary>
    /// Gets or sets the item: "Folder" (the folder of the solution), "ViewFile" (the file of the view), "Builder" and
    /// "BuilderProject" (of an AppContext), "App", "AppProject", "Host" and "HostProject" (of an App): a folder or its
    /// project file; "TypeSource" and "ModelSource": the source file of a type of the local code or of its configuration
    /// model (<see cref="IConfigurableTypeInfo.SourcePath"/>), a file of the folder of the solution only.
    /// </summary>
    string Item { get; set; }

    /// <summary>
    /// Gets or sets the path of the AppContext ("AppContexts:Front") or of the App ("AppContexts:Front:App") of the item,
    /// the full name of the type of the local code for "TypeSource" and "ModelSource".
    /// </summary>
    string? Path { get; set; }
}

/// <summary>
/// Gets what renaming an AppContext or an App changes (<see cref="IRenameCommand"/>), without changing anything. Unsaved
/// edits are fine: it is computed on the documents of the editor (the rename itself needs them saved).
/// </summary>
public partial interface IGetRenameImpactQCommand : ICommand<IRenameImpact>, ICommandRename
{
}

/// <summary>
/// Renames an AppContext or an App: the folders and the files of its projects, their references (the ".slnx", the
/// "ProjectReference"s, the launch profile of a host), its entries in the central configuration and in the deployments
/// and, when the name of a party changes, the references to it ("$Front" values and keys, the remotes that are the App
/// keyed by its party name: "Front"). The documents must be saved. A
/// commit point is made first when the repository is dirty: git is the undo.
/// </summary>
public partial interface IRenameCommand : ICommand<IEditorState>, ICommandRename
{
}

/// <summary>
/// What is renamed (<see cref="IGetRenameImpactQCommand"/>, <see cref="IRenameCommand"/>).
/// </summary>
public partial interface ICommandRename : ICommandPart
{
    /// <summary>
    /// Gets or sets the path of the AppContext ("AppContexts:Front") or of the App ("AppContexts:Back:Apps:$Jobs").
    /// The single App of an AppContext, named after it, is renamed with its AppContext.
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets the new name: letters, digits, '_' and '-' (the party name of an App, without its '$').
    /// </summary>
    string NewName { get; set; }

    /// <summary>
    /// Gets or sets whether the "RootPath" folder of an AppContext is renamed too, when it is named after it
    /// (<see cref="IRenameImpact.CanRenameFolder"/>).
    /// </summary>
    bool RenameFolder { get; set; }
}

/// <summary>
/// Gets what renaming the domain of the solution changes (<see cref="IRenameDomainCommand"/>), without changing anything.
/// Unsaved edits are fine: it is computed on the documents of the editor (the rename itself needs them saved).
/// </summary>
public partial interface IGetDomainRenameImpactQCommand : ICommand<IRenameImpact>, ICommandDomainRename
{
}

/// <summary>
/// Renames the domain of the solution: its "Domain" and "GlobalDomainPrefix" in the central configuration and, when the
/// prefix of the projects of the Apps changes, their projects and their references (as <see cref="IRenameCommand"/> moves
/// the projects of an App). The full name of every party changes with the domain. The documents must be saved. A commit
/// point is made first when the repository is dirty: git is the undo.
/// </summary>
public partial interface IRenameDomainCommand : ICommand<IEditorState>, ICommandDomainRename
{
}

/// <summary>
/// The new domain of the solution (<see cref="IGetDomainRenameImpactQCommand"/>, <see cref="IRenameDomainCommand"/>).
/// </summary>
public partial interface ICommandDomainRename : ICommandPart
{
    /// <summary>
    /// Gets or sets the new "Domain": '/' separated names (letters, digits, '_' and '-'), "Acme/Europe/Paris".
    /// </summary>
    string Domain { get; set; }

    /// <summary>
    /// Gets or sets the new "GlobalDomainPrefix": the <see cref="Domain"/> or its first names ("Acme/Europe"), that the
    /// names of the projects of the Apps leave out. Null for none.
    /// </summary>
    string? GlobalDomainPrefix { get; set; }
}

/// <summary>
/// What a rename changes (<see cref="IGetRenameImpactQCommand"/>, <see cref="IGetDomainRenameImpactQCommand"/>).
/// </summary>
public partial interface IRenameImpact : IPoco
{
    /// <summary>
    /// Gets or sets why the rename is impossible (an invalid or existing name, a folder that exists), null when it can be done.
    /// </summary>
    string? Error { get; set; }

    /// <summary>
    /// Gets or sets the path of the renamed item once renamed (the editor selects it).
    /// </summary>
    string? NewPath { get; set; }

    /// <summary>
    /// Gets or sets whether the "RootPath" folder of the AppContext is named after it (its last folder): it can be renamed with it.
    /// </summary>
    bool CanRenameFolder { get; set; }

    /// <summary>
    /// Gets or sets the party whose name changes ("$Front"), null when no party is renamed: its identity changes.
    /// </summary>
    string? Party { get; set; }

    /// <summary>
    /// Gets or sets the new name of the <see cref="Party"/> ("$Shop").
    /// </summary>
    string? NewParty { get; set; }

    /// <summary>
    /// Gets or sets the number of parties whose full name changes (a rename of the domain): their identity changes.
    /// </summary>
    int FullNameChanges { get; set; }

    /// <summary>
    /// Gets the changes, in the order they are made.
    /// </summary>
    IList<IRenameChange> Changes { get; }
}

/// <summary>
/// A change of a rename (<see cref="IRenameImpact.Changes"/>).
/// </summary>
public partial interface IRenameChange : IPoco
{
    /// <summary>
    /// Gets or sets the kind: "Move" (a folder or a file, <see cref="From"/> to <see cref="To"/>), "Entry" (a key of a
    /// document: <see cref="From"/> is the document, <see cref="To"/> the change), "References" (the file whose references
    /// are updated), "Delete" (a generated folder or file), "Kept" (a project that doesn't follow the naming convention:
    /// not moved), "Left" (the development state of the party, not renamed).
    /// </summary>
    string Kind { get; set; }

    /// <summary>
    /// Gets or sets the path (a folder, a file, a document).
    /// </summary>
    string From { get; set; }

    /// <summary>
    /// Gets or sets the new path or the change, when the kind has one.
    /// </summary>
    string? To { get; set; }
}

/// <summary>
/// The state of a view of the solution, returned by every command of the editor. It is the standard result of the
/// command: a command that doesn't apply to the solution as it is (a folder that is not empty, a package that is not in
/// the catalog...) changes nothing and is not <see cref="IStandardResultPart.Success"/>: its
/// <see cref="IStandardResultPart.UserMessages"/> say why.
/// </summary>
public partial interface IEditorState : IStandardResultPart
{
    /// <summary>
    /// Gets or sets the folder of the opened solution (null when no solution is opened).
    /// </summary>
    string? Folder { get; set; }

    /// <summary>
    /// Gets or sets the deployment of this view (null for the central configuration).
    /// </summary>
    string? View { get; set; }

    /// <summary>
    /// Gets or sets the path of the file of this view (the central "ckonf.jsonc" or the overlay of the deployment).
    /// </summary>
    string? FilePath { get; set; }

    /// <summary>
    /// Gets or sets whether a document of the solution has unsaved edits.
    /// </summary>
    bool IsDirty { get; set; }

    /// <summary>
    /// Gets or sets whether an edit can be undone.
    /// </summary>
    bool CanUndo { get; set; }

    /// <summary>
    /// Gets or sets whether an undone edit can be redone.
    /// </summary>
    bool CanRedo { get; set; }

    /// <summary>
    /// Gets or sets whether a document changed on disk (or disappeared) since it was read or saved: a save must
    /// overwrite it, or the solution is reloaded.
    /// </summary>
    bool ChangedOnDisk { get; set; }

    /// <summary>
    /// Gets or sets the World of the catalog of the solution (the <c>"$configurator"</c> root key of its central
    /// configuration), or null.
    /// </summary>
    string? CatalogWorld { get; set; }

    /// <summary>
    /// Gets or sets the version of the catalog of the solution, or null: the profile that the <c>"$configurator"</c> root
    /// key of its central configuration names, or the latest profile of its World that carries the versions of the
    /// projects when the named one doesn't (a warning with the fix "UseProfile" offers to name it).
    /// </summary>
    string? CatalogVersion { get; set; }

    /// <summary>
    /// Gets or sets whether the <see cref="CatalogVersion"/> is the one of the local profile of the World: no published
    /// profile carries the versions of the projects, the World as CKli last built it on this machine does (the solution is
    /// in a clone of the Stack of its World). It is never named in the <c>"$configurator"</c>.
    /// </summary>
    bool CatalogIsLocal { get; set; }

    /// <summary>
    /// Gets or sets the check of the saved configuration by the builders of the solution: "None" (not run since the
    /// solution was opened), "Running", "Succeeded" or "Failed". Its problems are the ones of <see cref="IEditorProblem.Layer"/> "Build".
    /// </summary>
    string CheckStatus { get; set; }

    /// <summary>
    /// Gets or sets whether the documents changed since the check: its problems may be outdated.
    /// </summary>
    bool CheckIsStale { get; set; }

    /// <summary>
    /// Gets the documents of the solution: the central configuration first (its <see cref="IEditorDocument.Name"/> is
    /// null), then the deployments sorted by name.
    /// </summary>
    IList<IEditorDocument> Documents { get; }

    /// <summary>
    /// Gets the properties of the view, in document order (a property is followed by the ones of its value).
    /// </summary>
    IList<IEditorNode> Nodes { get; }

    /// <summary>
    /// Gets the values that the absent keys of the modeled sections of the view take from another level: the
    /// <c>"Defaults"</c>, key by key as the reader of the models does.
    /// </summary>
    IList<IEditorDefaultedValue> DefaultedValues { get; }

    /// <summary>
    /// Gets the names of the development secrets (<c>#Dev/Secrets.json</c>), sorted: the central view only. The values
    /// are never given here (<see cref="IGetDevSecretQCommand"/>).
    /// </summary>
    IList<string> DevSecrets { get; }

    /// <summary>
    /// Gets the problems of the view.
    /// </summary>
    IList<IEditorProblem> Problems { get; }

    /// <summary>
    /// Gets the sets of the Apps of the view (empty while the catalog is not opened): in the view of a deployment, with
    /// the packages that it adds.
    /// </summary>
    IList<IEditorApp> Apps { get; }

    /// <summary>
    /// Gets what the CKonf plugins of the profile report on the sections of the Apps (the central view only): their
    /// entries and their previews. Their problems are in the <see cref="Problems"/> (the layer "Plugin"). Empty while the
    /// catalog is not opened, or when the profile has no plugins.
    /// </summary>
    IList<IEditorSectionReport> SectionReports { get; }

    /// <summary>
    /// Gets the configurable types of the local code of the Apps (the projects of the solution, analyzed by the check of
    /// the builders): the types of the catalog are the ones of its source (<see cref="IGetConfigurableTypesQCommand"/>).
    /// Empty while the catalog is not opened or the local code is not analyzed.
    /// </summary>
    IList<IConfigurableTypeInfo> LocalTypes { get; }

    /// <summary>
    /// Gets the assemblies of the local code of the Apps (the projects of the solution, analyzed by the check of the
    /// builders) with their CKomposable Types. Empty while the catalog is not opened or the local code is not analyzed.
    /// </summary>
    IList<IEditorLocalAssembly> LocalAssemblies { get; }

    /// <summary>
    /// Gets the files that the commands edit besides the views: the projects that they loaded (App projects, Builder
    /// projects) since the solution was opened or reloaded, and the development secrets once a command changed them.
    /// Saving writes the dirty ones with the views.
    /// </summary>
    IList<IEditorFile> Files { get; }

    /// <summary>
    /// Gets the AppContexts of the solution (of its central configuration), in document order.
    /// </summary>
    IList<IEditorAppContext> AppContexts { get; }

    /// <summary>
    /// Gets the parties of the Apps of the view (CK.AppIdentity): the name of an App is its party name, its full name is
    /// <c>"{Domain}[/{segments}]/{Party}/{Environment}"</c> (the environment and the domain of a deployment come from its
    /// path).
    /// </summary>
    IList<IEditorParty> Parties { get; }

    /// <summary>
    /// Gets the remotes of the view that are Apps of the solution, with their other side.
    /// </summary>
    IList<IEditorConnection> Connections { get; }
}

/// <summary>
/// What the CKonf plugins of the profile report on a section (<see cref="IEditorState.SectionReports"/>): the worker of
/// the catalog configures the App as its build does and runs the analyzers of the model of the section.
/// </summary>
public partial interface IEditorSectionReport : IPoco
{
    /// <summary>
    /// Gets or sets the path of the section.
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets what the values of the section are.
    /// </summary>
    IList<IEditorReportEntry> Entries { get; }

    /// <summary>
    /// Gets the preview items, by group ("Commands"...), without the group "All types" of a frontier: see
    /// <see cref="TypeCount"/>.
    /// </summary>
    IList<IEditorReportPreview> Previews { get; }

    /// <summary>
    /// Gets or sets the count of the Poco types of the frontier (the preview group "All types"): 0 when the section is not
    /// a frontier or when the plugins don't list them. The list is long: <see cref="IGetFrontierTypesQCommand"/> gets it.
    /// </summary>
    int TypeCount { get; set; }
}

/// <summary>
/// What a value of a section is (<see cref="IEditorSectionReport.Entries"/>).
/// </summary>
public partial interface IEditorReportEntry : IPoco
{
    /// <summary>
    /// Gets or sets the path of the value (an entry of a list: "...:Types:0").
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets its kind ("Type", "Glob", "Name"...).
    /// </summary>
    string Kind { get; set; }

    /// <summary>
    /// Gets or sets its detail (what it is), or null.
    /// </summary>
    string? Detail { get; set; }

    /// <summary>
    /// Gets or sets its state: "Known", "Unknown" or "Refused".
    /// </summary>
    string State { get; set; }
}

/// <summary>
/// An item of the preview of a section (<see cref="IEditorSectionReport.Previews"/>).
/// </summary>
public partial interface IEditorReportPreview : IPoco
{
    /// <summary>
    /// Gets or sets its group.
    /// </summary>
    string Group { get; set; }

    /// <summary>
    /// Gets or sets its text.
    /// </summary>
    string Text { get; set; }

    /// <summary>
    /// Gets or sets its detail, or null.
    /// </summary>
    string? Detail { get; set; }

    /// <summary>
    /// Gets or sets the path of the value that it comes from, or null.
    /// </summary>
    string? Path { get; set; }

    /// <summary>
    /// Gets or sets its fix ("AddEntry", "RemoveEntry", "SetValue"), or null.
    /// </summary>
    string? Fix { get; set; }

    /// <summary>
    /// Gets or sets the argument of its fix, or null.
    /// </summary>
    string? FixArgument { get; set; }
}

/// <summary>
/// An AppContext of the solution (<see cref="IEditorState.AppContexts"/>): its Builder is the folder
/// "{RootPath}/{Name}.Builder" of the solution.
/// </summary>
public partial interface IEditorAppContext : IPoco
{
    /// <summary>
    /// Gets or sets the path of the AppContext ("AppContexts:Front").
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets the full path of the folder of its Builder.
    /// </summary>
    string BuilderFolder { get; set; }

    /// <summary>
    /// Gets or sets whether the folder of its Builder exists.
    /// </summary>
    bool BuilderExists { get; set; }

    /// <summary>
    /// Gets the projects of its Apps (from the central configuration: without the catalog).
    /// </summary>
    IList<IEditorAppProjects> Apps { get; }
}

/// <summary>
/// The projects of an App (<see cref="IEditorAppContext.Apps"/>): its ".App" and ".Host" project files.
/// </summary>
public partial interface IEditorAppProjects : IPoco
{
    /// <summary>
    /// Gets or sets the path of the App ("AppContexts:Front:App").
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets the full path of the ".App" project file.
    /// </summary>
    string AppProject { get; set; }

    /// <summary>
    /// Gets or sets whether the ".App" project file exists.
    /// </summary>
    bool AppExists { get; set; }

    /// <summary>
    /// Gets or sets the full path of the ".Host" project file.
    /// </summary>
    string HostProject { get; set; }

    /// <summary>
    /// Gets or sets whether the ".Host" project file exists.
    /// </summary>
    bool HostExists { get; set; }
}

/// <summary>
/// The set of an App: what its central configuration and its App project say, and the set that the worker of the catalog
/// computes from them. The packages of an App are the references of its App project: its heads and what they bring. The
/// assemblies of the set are named as the packages of the <c>"ExcludedTypes"</c> (<c>"*, Assembly"</c>).
/// </summary>
public partial interface IEditorApp : IPoco
{
    /// <summary>
    /// Gets or sets the path of the App ("AppContexts:Front:App").
    /// </summary>
    string AppPath { get; set; }

    /// <summary>
    /// Gets or sets the name of the App ("$Front").
    /// </summary>
    string AppName { get; set; }

    /// <summary>
    /// Gets or sets the project file of the App project, null when it is not found.
    /// </summary>
    string? ProjectFile { get; set; }

    /// <summary>
    /// Gets the assembly names of the local code: the App project and the local projects that it references.
    /// </summary>
    IList<string> LocalProjects { get; }

    /// <summary>
    /// Gets the heads of the App: the <c>PackageReference</c>s of its App project.
    /// </summary>
    IList<string> Heads { get; }

    /// <summary>
    /// Gets the local heads of the App: the assembly names of the local projects that its App project references.
    /// </summary>
    IList<string> LocalHeads { get; }

    /// <summary>
    /// Gets the catalog packages that the App references (its project and its local projects) and what they bring.
    /// </summary>
    IList<string> References { get; }

    /// <summary>
    /// Gets the catalog packages that a head brings, with the heads that bring them. A head in it is redundant: its
    /// <c>PackageReference</c> can be optimized out.
    /// </summary>
    IList<IEditorBroughtPackage> Brought { get; }

    /// <summary>
    /// Gets the excluded packages (one package is one assembly: the <c>"*, X"</c> entries name the packages).
    /// </summary>
    IList<string> ExcludedPackages { get; }

    /// <summary>
    /// Gets the excluded single types.
    /// </summary>
    IList<string> ExcludedTypes { get; }

    /// <summary>
    /// Gets or sets whether the set is computed (see <see cref="Error"/>).
    /// </summary>
    bool IsComputed { get; set; }

    /// <summary>
    /// Gets the Model packages of the set, with why they are in it.
    /// </summary>
    IList<IEditorKeptPackage> Kept { get; }

    /// <summary>
    /// Gets the Model packages that an exclusion cuts.
    /// </summary>
    IList<string> Cut { get; }

    /// <summary>
    /// Gets or sets why the set is not computed, null when it is.
    /// </summary>
    string? Error { get; set; }

    /// <summary>
    /// Gets the full names of the configurable types of the set.
    /// </summary>
    IList<string> ConfigurableTypes { get; }

    /// <summary>
    /// Gets the configurable types that the exclusions take out of the set.
    /// </summary>
    IList<IEditorExcludedType> ExcludedConfigurableTypes { get; }
}

/// <summary>
/// An analyzed assembly of the local code (a project of the solution) and its CKomposable Types: the types of interest of
/// the configurator, that the engine handles (real objects, auto services and their implementations, Poco interfaces,
/// resource groups, configuration models).
/// </summary>
public partial interface IEditorLocalAssembly : IPoco
{
    /// <summary>
    /// Gets or sets the assembly name.
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets the C# names of its CKomposable Types, ordered.
    /// </summary>
    IList<string> Types { get; }
}

/// <summary>
/// A Model package of the set of an App, with why it is in it: the local code, a head, or the heads that bring it.
/// </summary>
public partial interface IEditorKeptPackage : IPoco
{
    /// <summary>
    /// Gets or sets the package identifier (the assembly name of a local project).
    /// </summary>
    string PackageId { get; set; }

    /// <summary>
    /// Gets or sets whether it is the local code of the App (its project or a local project).
    /// </summary>
    bool IsLocal { get; set; }

    /// <summary>
    /// Gets or sets whether it is a head of the App (a <c>PackageReference</c> of its App project).
    /// </summary>
    bool IsHead { get; set; }

    /// <summary>
    /// Gets the heads that bring it (package identifiers, or the assembly names of local projects).
    /// </summary>
    IList<string> BroughtBy { get; }
}

/// <summary>
/// A catalog package that a head of an App brings.
/// </summary>
public partial interface IEditorBroughtPackage : IPoco
{
    /// <summary>
    /// Gets or sets the package identifier.
    /// </summary>
    string PackageId { get; set; }

    /// <summary>
    /// Gets the heads that bring it (package identifiers, or the assembly names of local projects).
    /// </summary>
    IList<string> BroughtBy { get; }
}

/// <summary>
/// A configurable type that the exclusions of an App take out of its set.
/// </summary>
public partial interface IEditorExcludedType : IPoco
{
    /// <summary>
    /// Gets or sets the full name of the type.
    /// </summary>
    string TypeName { get; set; }

    /// <summary>
    /// Gets or sets the entry of the <c>"ExcludedTypes"</c> that excludes it (the type or its package), null when its
    /// package is cut by the exclusion of another one.
    /// </summary>
    string? Entry { get; set; }
}

/// <summary>
/// Gets the items of a level (S18): the configurable types of its kind (the features of a party, the options
/// of a feature, the same for a client) in the set of its App (all of them when the set is not computed) or excluded
/// from it, with their state there and where it comes from. What the level inherits is found as the run time finds it:
/// its "Defaults" above, the central "Defaults:App". The items are by name, the excluded ones last.
/// </summary>
public partial interface IGetLevelItemsQCommand : ICommand<IList<IEditorLevelItem>>, ICommandEditorView
{
    /// <summary>
    /// Gets or sets the path of the level (a party, a "Defaults", a client, a feature).
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets what the level edits: "Features", "ClientFeatures", "Options" or "ClientOptions".
    /// </summary>
    string Kind { get; set; }

    /// <summary>
    /// Gets or sets, for the options of a feature, the full name of the type of the feature.
    /// </summary>
    string? OwnerTypeName { get; set; }
}

/// <summary>
/// Gets what plugging or unplugging an item of a level changes (the "Plug"/"Unplug" confirmations). The run time never
/// unplugs a feature whose requirement is missing: its party fails to start. Unplugging an item unplugs the items that
/// lose a requirement (transitively); plugging an item plugs its requirements: the one that a single available item
/// satisfies, or the one chosen in <see cref="Chosen"/> (the others are in <see cref="IPlugImpact.Choices"/>). A local
/// party and its clients are one scope: a client feature can require a party feature of its party.
/// </summary>
public partial interface IGetPlugImpactQCommand : ICommand<IPlugImpact>, ICommandEditorView
{
    /// <summary>
    /// Gets or sets the path of the level of the item (a party, a client, a feature).
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets what the level edits: "Features", "ClientFeatures", "Options" or "ClientOptions".
    /// </summary>
    string Kind { get; set; }

    /// <summary>
    /// Gets or sets, for the options of a feature, the full name of the type of the feature.
    /// </summary>
    string? OwnerTypeName { get; set; }

    /// <summary>
    /// Gets or sets the full name of the type of the item.
    /// </summary>
    string TypeName { get; set; }

    /// <summary>
    /// Gets or sets whether the item is plugged (true) or unplugged (false).
    /// </summary>
    bool Plug { get; set; }

    /// <summary>
    /// Gets the full names of the items chosen for the requirements to choose: they are plugged with their own
    /// requirements, that may have to be chosen in turn.
    /// </summary>
    IList<string> Chosen { get; }
}

/// <summary>
/// The impact of plugging or unplugging an item (<see cref="IGetPlugImpactQCommand"/>).
/// </summary>
public partial interface IPlugImpact : IPoco
{
    /// <summary>
    /// Gets the edits: the item first, then the ones that are plugged or unplugged with it (an <see cref="ISetValuesCommand"/>
    /// applies them in one undo step). Incomplete while a requirement remains to be chosen.
    /// </summary>
    IList<IPlugEdit> Edits { get; }

    /// <summary>
    /// Gets the requirements that remain to be chosen (when plugging).
    /// </summary>
    IList<IPlugChoice> Choices { get; }
}

/// <summary>
/// An item that is plugged or unplugged, and what it writes.
/// </summary>
public partial interface IPlugEdit : IPoco
{
    /// <summary>
    /// Gets or sets the path of its level (a party, a client, a feature).
    /// </summary>
    string LevelPath { get; set; }

    /// <summary>
    /// Gets or sets the full name of its type.
    /// </summary>
    string TypeName { get; set; }

    /// <summary>
    /// Gets or sets its name (the property in its level).
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets or sets the path of the property.
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets the value written (<c>true</c> or <c>false</c>), null when the property is removed (the level inherits the state).
    /// </summary>
    string? Json { get; set; }
}

/// <summary>
/// A requirement to choose when an item is plugged.
/// </summary>
public partial interface IPlugChoice : IPoco
{
    /// <summary>
    /// Gets or sets the path of the level of the item that requires it.
    /// </summary>
    string LevelPath { get; set; }

    /// <summary>
    /// Gets or sets the name of the requirement ("IWebAppBuild (NgApp, Vite)").
    /// </summary>
    string Requirement { get; set; }

    /// <summary>
    /// Gets the items that satisfy it, in any state (only an "Off" one can be chosen).
    /// </summary>
    IList<IPlugCandidate> Candidates { get; }
}

/// <summary>
/// A candidate of a requirement to choose.
/// </summary>
public partial interface IPlugCandidate : IPoco
{
    /// <summary>
    /// Gets or sets the path of its level.
    /// </summary>
    string LevelPath { get; set; }

    /// <summary>
    /// Gets or sets the full name of its type.
    /// </summary>
    string TypeName { get; set; }

    /// <summary>
    /// Gets or sets its name.
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets or sets its state: "Off" (it can be chosen), "Excluded" or "Package" (another package brings it).
    /// </summary>
    string State { get; set; }

    /// <summary>
    /// Gets or sets the entry of the <c>"ExcludedTypes"</c> that excludes it.
    /// </summary>
    string? ExcludedBy { get; set; }
}

/// <summary>
/// An item of a level: a configurable type and its state there.
/// </summary>
public partial interface IEditorLevelItem : IPoco
{
    /// <summary>
    /// Gets or sets the full name of the type.
    /// </summary>
    string TypeName { get; set; }

    /// <summary>
    /// Gets or sets "On", "Off", "Excluded" (the exclusions of the App take it out of its set) or "Package" (not in the set
    /// of the App: another package brings it, the App must reference it).
    /// </summary>
    string State { get; set; }

    /// <summary>
    /// Gets or sets where the state comes from: "Here" (written on the level), "Defaults" (a level above:
    /// <see cref="From"/>), "Type" (opt-out: on, opt-in: off), "RequiredBy" (a client feature that another feature of the
    /// client requires: <see cref="RequiredBy"/>) or "Requirement" (an option enabled by default that a requirement that
    /// is off disables: <see cref="DisabledBy"/>).
    /// </summary>
    string Source { get; set; }

    /// <summary>
    /// Gets or sets the path of the property of the level above that gives the state, when <see cref="Source"/> is "Defaults".
    /// </summary>
    string? From { get; set; }

    /// <summary>
    /// Gets or sets the state without what the level writes (a level above, the type, or a requirement that is off): a
    /// toggle to it removes what the level writes.
    /// </summary>
    bool InheritedOn { get; set; }

    /// <summary>
    /// Gets or sets the name of the requirement that is off when <see cref="Source"/> is "Requirement" (an option enabled
    /// by default is disabled with its requirement, as the run time does).
    /// </summary>
    string? DisabledBy { get; set; }

    /// <summary>
    /// Gets or sets the name of the feature that requires this one when <see cref="Source"/> is "RequiredBy": it is on
    /// without being written, as long as this feature is.
    /// </summary>
    string? RequiredBy { get; set; }

    /// <summary>
    /// Gets or sets the entry of the "ExcludedTypes" that excludes it, null when its package is cut by another exclusion
    /// (or it is not excluded).
    /// </summary>
    string? ExcludedBy { get; set; }

    /// <summary>
    /// Gets what the type requires (R4): the names of the required features, or of the required abstractions with the
    /// features that implement them ("IWebAppBuild (NgApp)").
    /// </summary>
    IList<string> Requires { get; }
}

/// <summary>
/// Gets the packages of the catalog that can be added to an App, ranked (C5): the packages of a configurable singleton or
/// real object, then the ones whose requirements (their dependencies that are Model packages of the catalog) are in the
/// set, partly, the others. In a rank, the packages that the App references come first.
/// </summary>
public partial interface IGetAppPackageCandidatesQCommand : ICommand<IList<IAppPackageCandidate>>, ICommandAppPath
{
}

/// <summary>
/// A package that can be added to an App.
/// </summary>
public partial interface IAppPackageCandidate : IPoco
{
    /// <summary>
    /// Gets or sets the package identifier.
    /// </summary>
    string PackageId { get; set; }

    /// <summary>
    /// Gets or sets the version of the catalog.
    /// </summary>
    string Version { get; set; }

    /// <summary>
    /// Gets or sets the description of the package.
    /// </summary>
    string? Description { get; set; }

    /// <summary>
    /// Gets or sets the rank: "Aspect", "Satisfied" (its requirements are in the set and open it), "Unopened" (they are in
    /// the set, but one of them brings features none of which is declared), "PartlySatisfied" or "Other".
    /// </summary>
    string Rank { get; set; }

    /// <summary>
    /// Gets or sets whether the App references it (no <c>PackageReference</c> to add).
    /// </summary>
    bool IsReferenced { get; set; }

    /// <summary>
    /// Gets the names of its configurable types.
    /// </summary>
    IList<string> ConfigurableTypes { get; }

    /// <summary>
    /// Gets its requirements that are not in the set of the App.
    /// </summary>
    IList<string> MissingRequirements { get; }

    /// <summary>
    /// Gets the exclusions ("*, Assembly") that cut it from the set: it can't be added (include them again, or exclude
    /// their types instead). Empty when it is not cut.
    /// </summary>
    IList<string> CutBy { get; }

    /// <summary>
    /// Gets its requirements: the first packages of the catalog with a Model assembly that its dependencies reach.
    /// </summary>
    IList<string> Requirements { get; }

    /// <summary>
    /// Gets its requirements that are in the set of the App but don't open it: none of their features is declared.
    /// </summary>
    IList<IAppPackageClosedRequirement> ClosedBy { get; }
}

/// <summary>
/// A requirement of a candidate that is in the set of the App but doesn't open it (J1): none of its features is declared.
/// </summary>
public partial interface IAppPackageClosedRequirement : IPoco
{
    /// <summary>
    /// Gets or sets the package of the requirement.
    /// </summary>
    string PackageId { get; set; }

    /// <summary>
    /// Gets the names of its features, one of them to declare.
    /// </summary>
    IList<string> Features { get; }
}

/// <summary>
/// Computes what adding several packages to an App brings (J5, <see cref="IAddAppPackagesCommand"/>), before doing it.
/// </summary>
public partial interface IGetAppPackagesImpactQCommand : ICommand<IAppPackageImpact>, ICommandAppPath
{
    /// <summary>
    /// Gets the package identifiers.
    /// </summary>
    IList<string> PackageIds { get; }
}

/// <summary>
/// Computes what adding a package to an App brings (C6), or what removing a head takes away, before doing it.
/// </summary>
public partial interface IGetAppPackageImpactQCommand : ICommand<IAppPackageImpact>, ICommandAppPath
{
    /// <summary>
    /// Gets or sets the package identifier (a removed head can be out of the catalog).
    /// </summary>
    string PackageId { get; set; }

    /// <summary>
    /// Gets or sets whether this is the removal of a head (<see cref="IRemoveAppPackageCommand"/>).
    /// </summary>
    bool Removal { get; set; }
}

/// <summary>
/// What adding a package to an App brings, or what removing a head takes away.
/// </summary>
public partial interface IAppPackageImpact : IPoco
{
    /// <summary>
    /// Gets or sets the package identifier.
    /// </summary>
    string PackageId { get; set; }

    /// <summary>
    /// Gets or sets whether its <c>PackageReference</c> is added to the App project.
    /// </summary>
    bool AddsReference { get; set; }

    /// <summary>
    /// Gets the heads that it brings: their <c>PackageReference</c> is removed from the App project (optimized out).
    /// </summary>
    IList<string> OptimizedOut { get; }

    /// <summary>
    /// Gets the Model assemblies that enter the set of the App.
    /// </summary>
    IList<string> NewPackages { get; }

    /// <summary>
    /// Gets the Model assemblies that leave the set of the App (a removed head).
    /// </summary>
    IList<string> LeavingPackages { get; }

    /// <summary>
    /// Gets the opt-out configurable types that come on with them ("Name (Kind)": party features and options, client
    /// feature options, optional resource groups... whatever their kind).
    /// </summary>
    IList<string> OptOutComponents { get; }

    /// <summary>
    /// Gets the new problems (a requirement that an exclusion breaks), or why the set is not computed.
    /// </summary>
    IList<string> Problems { get; }

    /// <summary>
    /// Gets the opt-in configurable types of the new assemblies, available to declare ("Name (Kind)": the features, the
    /// options, the singletons). Empty for a removal.
    /// </summary>
    IList<string> OptInTypes { get; }

    /// <summary>
    /// Gets the other Apps of the solution whose set already has the package. Empty for a removal.
    /// </summary>
    IList<string> OtherApps { get; }

    /// <summary>
    /// Gets the packages whose <c>PackageReference</c> is added (several packages: the ones that no other of them
    /// brings). Empty for a removal.
    /// </summary>
    IList<string> NewHeads { get; }
}

/// <summary>
/// A document of the solution: the central configuration or the overlay of a deployment.
/// </summary>
public partial interface IEditorDocument : IPoco
{
    /// <summary>
    /// Gets or sets the name of the deployment, null for the central configuration.
    /// </summary>
    string? Name { get; set; }

    /// <summary>
    /// Gets or sets the deployment that this one overlays (its <c>"$BASE"</c>), or null.
    /// </summary>
    string? Base { get; set; }

    /// <summary>
    /// Gets or sets the path of the file.
    /// </summary>
    string FilePath { get; set; }

    /// <summary>
    /// Gets or sets whether the document has unsaved edits.
    /// </summary>
    bool IsDirty { get; set; }

    /// <summary>
    /// Gets or sets whether the document is created by the editor: its file is written at the next save.
    /// </summary>
    bool IsNew { get; set; }

    /// <summary>
    /// Gets or sets whether the file changed on disk since it was read or saved.
    /// </summary>
    bool ChangedOnDisk { get; set; }

    /// <summary>
    /// Gets or sets the number of errors of its view.
    /// </summary>
    int Errors { get; set; }

    /// <summary>
    /// Gets or sets the number of warnings of its view.
    /// </summary>
    int Warnings { get; set; }
}

/// <summary>
/// A file that the commands edit besides the views (<see cref="IEditorState.Files"/>): a project or the development
/// secrets.
/// </summary>
public partial interface IEditorFile : IPoco
{
    /// <summary>
    /// Gets or sets the path of the file relative to the folder of the solution ("Front.App/Front.App.csproj").
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets or sets the path of the file.
    /// </summary>
    string FilePath { get; set; }

    /// <summary>
    /// Gets or sets whether the file has unsaved edits.
    /// </summary>
    bool IsDirty { get; set; }

    /// <summary>
    /// Gets or sets whether the file is created by the editor: it is written at the next save.
    /// </summary>
    bool IsNew { get; set; }

    /// <summary>
    /// Gets or sets whether the file changed on disk since it was read or saved.
    /// </summary>
    bool ChangedOnDisk { get; set; }
}

/// <summary>
/// A property of a view.
/// </summary>
public partial interface IEditorNode : IPoco
{
    /// <summary>
    /// Gets or sets the path of the property (its names separated by ':').
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets the name of the property.
    /// </summary>
    string Name { get; set; }

    /// <summary>
    /// Gets or sets the depth of the property (0 for a property of the root object).
    /// </summary>
    int Depth { get; set; }

    /// <summary>
    /// Gets or sets the kind of the value: "Object", "Array", "String", "Number", "Boolean" or "Null"; or "Absent" for a
    /// value that is not in the document but that a literal pattern of a <c>"$LOCK"</c> locks (at Compile, the build burns
    /// its absence: no configuration can set it). An absent property is below the deepest property of its path that
    /// exists: its name is the rest of its path. "Implicit" for a configurable real object or singleton that the document
    /// doesn't write while its type is in the computed set of an App: it is there with its defaults (it has no activation);
    /// also for a party feature that is active in a local party (an opt-out one, or one that a "Defaults" above declares)
    /// without being written there, and for the "Local" that holds it when it is not written: each feature has its page.
    /// </summary>
    string Kind { get; set; }

    /// <summary>
    /// Gets or sets the JSON text of the value, except for an object (null): its properties are the next nodes.
    /// </summary>
    string? Value { get; set; }

    /// <summary>
    /// Gets or sets the comments written on the lines above the property (their text, without the comment markers), or null.
    /// </summary>
    string? Comment { get; set; }

    /// <summary>
    /// Gets or sets what the property is in the configuration, given by the catalog: "AppContext", "RealObject", "App",
    /// "Singleton", "HostSection", "Party" (the local party), "Remote", "PartyDefaults", "PartyFeature", "PartyFeatureOption",
    /// "Client", "ClientFeature", "ClientFeatureOption", or null (a key of a section, or no catalog). A "RealObject" is a root
    /// key of an AppContext, a "Singleton" or a "HostSection" a root key of an App (the parties are in its "AppIdentity").
    /// </summary>
    string? Role { get; set; }

    /// <summary>
    /// Gets or sets the configuration name of the configurable type of the property (its documentation is in the
    /// catalog), or null.
    /// </summary>
    string? TypeName { get; set; }

    /// <summary>
    /// Gets or sets where the property comes from in the view of a deployment (null in the central view): "Central"
    /// (inherited from the central configuration), the name of a base deployment (inherited from it), "Deployment"
    /// (written by the overlay of the deployment: a value, or an object that it writes in, whose properties have their own
    /// origin) or "Removed" (a <c>null</c> of the overlay removes it).
    /// </summary>
    string? Origin { get; set; }

    /// <summary>
    /// Gets or sets the lowest level of the locks of the property ("Compile", "Init" or "Run"), or null when it is not
    /// locked: the <c>"$LOCK"</c> patterns that cover it and the <c>[ConfigurationLock]</c> of the packages.
    /// </summary>
    string? LockLevel { get; set; }

    /// <summary>
    /// Gets or sets what locks the property (for the user).
    /// </summary>
    string? LockSource { get; set; }

    /// <summary>
    /// Gets or sets the path of the object whose <c>"$LOCK"</c> holds the entry that locks the property: where it is
    /// unlocked (or removed, for a pattern). The root is "", a lock of the code (<c>[ConfigurationLock]</c>) has none.
    /// </summary>
    string? LockContainer { get; set; }

    /// <summary>
    /// Gets or sets whether a literal pattern of a <c>"$LOCK"</c> names the property: <see cref="IUnlockPropertyCommand"/> applies.
    /// </summary>
    bool CanUnlock { get; set; }

    /// <summary>
    /// Gets or sets the highest level that the code supports for the property (its <c>[ConfigurationLevel]</c>; "Init" by
    /// default for a value of a configurable type), null for a section without a level of its own (its values may differ)
    /// or when the catalog doesn't say.
    /// </summary>
    string? MaxLevel { get; set; }

    /// <summary>
    /// Gets or sets the name of the secret when the value of the property is a handle.
    /// </summary>
    string? SecretName { get; set; }

    /// <summary>
    /// Gets or sets, in the central view, whether the development secrets (<c>#Dev/Secrets.json</c>) have the value of the
    /// handle: "Set", "Default" (missing, the development default is used), "Missing" or "MissingOptional"; null otherwise.
    /// The value itself is never given.
    /// </summary>
    string? SecretStatus { get; set; }

    /// <summary>
    /// Gets or sets, in the central view, the development default of the handle (<c>"$DEV_DEFAULT"</c>): a known,
    /// risk-free value, not a secret; or, when the handle has none, the development default of the code
    /// (<see cref="SecretCodeDevDefault"/>). Null otherwise.
    /// </summary>
    string? SecretDevDefault { get; set; }

    /// <summary>
    /// Gets or sets whether the handle has the automatic name (<c>"(auto)"</c>): <see cref="SecretName"/> is the name
    /// that the builders resolve (the environment, the domain and the path), null when it can't be resolved.
    /// </summary>
    bool SecretIsAuto { get; set; }

    /// <summary>
    /// Gets or sets, in the central view, the development default of the code (<c>[ConfigurationDevDefault]</c>, its
    /// template expanded), even when the handle overrides it with its own <c>"$DEV_DEFAULT"</c> (the form shows it above
    /// the one of the handle): the builder of the development writes it when the handle has none. Null otherwise.
    /// </summary>
    string? SecretCodeDevDefault { get; set; }
}

/// <summary>
/// A remote of the view that is an App of the solution (<see cref="IEditorState.Connections"/>), seen from the party that
/// declares it.
/// </summary>
public partial interface IEditorConnection : IPoco
{
    /// <summary>
    /// Gets or sets the path of the remote, in the "Remotes" of an App or of one of its tenant domains.
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets the path of the App that the remote is.
    /// </summary>
    string AppPath { get; set; }

    /// <summary>
    /// Gets the paths of the other side: the remotes of this App that are the party that declares the remote. Empty when the
    /// side is missing (an error on the <see cref="Path"/>), or for a remote of an Opened tenant template (it has none).
    /// </summary>
    IList<string> ReversePaths { get; }
}

/// <summary>
/// The party of an App in the view (<see cref="IEditorState.Parties"/>).
/// </summary>
public partial interface IEditorParty : IPoco
{
    /// <summary>
    /// Gets or sets the path of the App ("AppContexts:Front:App").
    /// </summary>
    string AppPath { get; set; }

    /// <summary>
    /// Gets or sets its party name ("$Front").
    /// </summary>
    string Party { get; set; }

    /// <summary>
    /// Gets or sets its domain: the <c>"Domain"</c> of the view (a deployment's path can give it) and the segments of its
    /// name ("Customers.$Acme"); null without a domain.
    /// </summary>
    string? Domain { get; set; }

    /// <summary>
    /// Gets or sets the environment of the view: the <c>"Environment"</c> of the central configuration ("#Dev" by
    /// default), or the last part of the path of a deployment.
    /// </summary>
    string Environment { get; set; }

    /// <summary>
    /// Gets or sets its full name ("Sample/$Front/#Dev"), null when it has no domain and doesn't write it.
    /// </summary>
    string? FullName { get; set; }

    /// <summary>
    /// Gets or sets whether the full name is derived (otherwise it is written: no domain, a fleet).
    /// </summary>
    bool IsDerived { get; set; }

    /// <summary>
    /// Gets or sets whether the App is a fleet ("InstanceCount", "Instances" or "MaxInstanceCount"): its written
    /// <c>"AppIdentity:FullName"</c> chooses the pattern of its party name ("$Trolley-{Name}" by default).
    /// </summary>
    bool IsFleet { get; set; }

    /// <summary>
    /// Gets or sets the key of a remote that is the App in a <c>"Remotes"</c>: its party name without its '$' ("Front";
    /// a fleet: "Trolley-{Name}"). A remote with this key is the App (unless it writes another domain).
    /// </summary>
    string RemoteKey { get; set; }

    /// <summary>
    /// Gets the paths of the remotes of the view that are this App (in the "Remotes" of the other Apps and of their tenant
    /// domains).
    /// </summary>
    IList<string> RemotePaths { get; }
}

/// <summary>
/// The value that an absent key of a modeled section takes from another level (a <c>"Defaults"</c>).
/// </summary>
public partial interface IEditorDefaultedValue : IPoco
{
    /// <summary>
    /// Gets or sets the path of the absent key.
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets the JSON text of the value (null for a section).
    /// </summary>
    string? Value { get; set; }

    /// <summary>
    /// Gets or sets the path of the property that gives it.
    /// </summary>
    string From { get; set; }
}

/// <summary>
/// A problem of a view.
/// </summary>
public partial interface IEditorProblem : IPoco
{
    /// <summary>
    /// Gets or sets the path of the property that has the problem (empty for the document).
    /// </summary>
    string Path { get; set; }

    /// <summary>
    /// Gets or sets the severity: "Error", "Warning" or "Info".
    /// </summary>
    string Severity { get; set; }

    /// <summary>
    /// Gets or sets the message.
    /// </summary>
    string Message { get; set; }

    /// <summary>
    /// Gets or sets the layer of the validation: "Static" (the rules of the configuration, from the catalog, at every
    /// edit), "Plugin" (the CKonf plugins of the profile, at every edit: <see cref="IEditorState.SectionReports"/>) or
    /// "Build" (the check of the saved configuration by the builders of the solution).
    /// </summary>
    string Layer { get; set; }

    /// <summary>
    /// Gets or sets the fix that the editor offers, or null. "WriteHere": the property is a value per deployment that
    /// the deployment inherits; its inherited value (the <see cref="IEditorNode.Value"/> of the property in the view) is
    /// written in its overlay by an <see cref="ISetValueCommand"/>, then changed where it differs. The fixes of the set of
    /// an App take a <see cref="FixArgument"/> and the <see cref="Path"/> as the <see cref="ICommandAppPath.AppPath"/>:
    /// "AddPackage" and "MakeReference" (<see cref="IAddAppPackageCommand"/>, the argument is the package identifier),
    /// "OptimizeOut" (<see cref="IRemoveAppPackageCommand"/>, the redundant head), "RemoveTypesEntry"
    /// (<see cref="IRemoveAppTypeCommand"/>, the entry), "RemoveExclusion" (<see cref="IIncludeAgainCommand"/>, the
    /// entry), "Exclude" (<see cref="IExcludeAppPackageCommand"/>, the type). "SyncEngines" (on an AppContext): its
    /// Builder's engines are synchronized (<see cref="ISyncBuilderEnginesCommand"/>, the argument is the AppContext).
    /// "AlignVersions" (on an App, an AppContext or the document): the versions of the packages of the profile that a
    /// project references are aligned on it (<see cref="IAlignPackageVersionsCommand"/>, the argument is the project).
    /// "UseProfile" (on <c>"$configurator"</c>): the projects reference the versions of another profile than the one it
    /// names, the catalog is the one of that profile; it is named (<see cref="ISetCatalogSourceCommand"/> with the World
    /// of the solution, the argument is the version). "RemoveEntry": the entry (the argument) is removed from the list of
    /// type names at the <see cref="Path"/>, the "Types" or "ExcludedTypes" of a client (<see cref="IRemoveEntryCommand"/>).
    /// "AddReverseRemote": the App that the remote (the <see cref="Path"/>) is gets the missing side of the connection
    /// (<see cref="IAddReverseRemoteCommand"/>, the argument is the key of the remote to add).
    /// The fixes of the CKonf plugins: "AddEntry" (the argument is added to the list of type names at the <see cref="Path"/>)
    /// and "SetValue" (the argument is the JSON value written at the <see cref="Path"/>, <see cref="ISetValueCommand"/>),
    /// that is also the one of an ambiguous duration ("24:00:00" is 24 days).
    /// </summary>
    string? Fix { get; set; }

    /// <summary>
    /// Gets or sets the argument of the <see cref="Fix"/>, when it needs one (the package to add, the entry to remove...).
    /// </summary>
    string? FixArgument { get; set; }
}
