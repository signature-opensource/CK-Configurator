using CK.Core;
using CK.Packaging.Abstractions;
using CK.Setup;
using CK.Transform.Core;
using CK.TypeScript.Transform;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CK.Configurator;

/// <summary>
/// The documents of the editor: the central configuration ("ckonf.jsonc") of a solution and the overlays of its deployments
/// ("Deployment/#Production/ckonf.jsonc"), held by the backend (one solution).
/// <para>
/// The texts are edited with the JSON language of CK.TypeScript.Transform: an edit changes only its tokens, the comments
/// and the layout are kept. The undo history is one list for the solution, in the order of the edits: the document and
/// its text before the edit (an undo shows the view of the document it changed). A file is read and written as bytes (its
/// encoding, with or without BOM, is kept); its SHA-256 detects a change on disk since it was read or saved.
/// </para>
/// <para>
/// A view is the central configuration or a deployment: the view of a deployment is its merged configuration (the
/// central one, its bases, its overlay) and its edits are written in its overlay. The property names are case insensitive
/// (like the configuration keys). The commands are serialized.
/// </para>
/// <para>
/// Once saved, the configuration is checked by the builders of the solution (<see cref="SolutionCheckRunner"/>).
/// </para>
/// </summary>
public sealed partial class ConfiguratorEditorService : ISingletonAutoService
{
    const StringComparison _comparison = StringComparison.OrdinalIgnoreCase;
    static readonly UTF8Encoding _utf8NoBom = new( encoderShouldEmitUTF8Identifier: false );

    readonly ConfiguratorCatalogService _catalogs;
    readonly SemaphoreSlim _lock = new( 1, 1 );
    readonly SolutionCheckRunner _check = new();
    readonly List<Document> _documents = new();
    // The development secrets ("#Dev/Secrets.json"): a document of the solution (undo, save), not a view.
    Document? _secrets;
    // The App projects that the commands of the App packages read (PackageReference): documents of the solution (undo,
    // save), not views. Loaded by the first command that edits one.
    readonly List<Document> _projects = new();
    readonly List<UndoEntry> _undo = new();
    readonly List<UndoEntry> _redo = new();
    readonly List<EditorProblemData> _folderProblems = new();
    // The sets of the Apps, computed by the worker of the catalog.
    readonly EditorAppSets _appSets = new();
    readonly EditorPluginReports _pluginReports = new();
    // The reports on the merged configuration of a deployment, for its drawings: updated when its architecture is read.
    readonly EditorPluginReports _deploymentReports = new();
    // The local code of the Apps, analyzed by the check of the builders: in the catalog of the solution.
    readonly EditorLocalCode _localCode = new();
    // The commands of the Apps, as their last build describes them (read on demand).
    readonly EditorAppCommands _appCommands = new();

    /// <summary>
    /// Gets the local code of the opened solution (the tests set its analyses).
    /// </summary>
    internal EditorLocalCode LocalCode => _localCode;
    string? _folder;
    // The texts that the running (or last) check of the builders checked.
    string? _checkedTexts;

    // A document: the central configuration (Name is null) or the overlay of a deployment.
    sealed class Document
    {
        public required string? Name { get; init; }
        // A configuration file of the former name ("ckonf.json") is moved when it is written (see WriteDocument).
        public required string FilePath { get; set; }
        public string Text { get; set; } = "";
        // Null for a new document (its file doesn't exist yet).
        public string? SavedText { get; set; }
        public byte[] DiskHash { get; set; } = [];
        public bool HasBom { get; set; }

        public bool IsNew => SavedText == null;
        public bool IsDirty => Text != SavedText;
        // The development secrets are listed in the files of the state once a command changed them.
        public bool IsEdited { get; set; }
    }

    /// <summary>
    /// The name of the document of the development secrets in the undo history (never a deployment: "#Dev" is refused).
    /// </summary>
    const string _secretsName = "#Dev/Secrets.json";

    // An entry of the undo (or redo) history: the documents that an edit changed, their text before it (null: the
    // document didn't exist), and the view to show.
    sealed record UndoEntry( IReadOnlyList<(string? Name, string? Text)> Changes, string? View );

    /// <summary>
    /// Initializes a new editor service.
    /// </summary>
    /// <param name="catalogs">The opened catalogs: the one of the solution types and checks its documents.</param>
    public ConfiguratorEditorService( ConfiguratorCatalogService catalogs )
    {
        _catalogs = catalogs;
    }

    /// <summary>
    /// Checks the folder of a solution to open: an existing folder with a <see cref="CKonfFile.FileName"/> (or a
    /// <see cref="CKonfFile.FallbackFileName"/>, its former name, but not both).
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <returns>Null when the folder can be opened, else the error.</returns>
    public static string? CheckSolutionFolder( string? folder )
    {
        if( string.IsNullOrWhiteSpace( folder ) ) return "The folder of the solution is required.";
        var full = Path.GetFullPath( folder );
        if( !Directory.Exists( full ) ) return $"The folder '{full}' doesn't exist.";
        if( !CKonfFile.TryFind( full, out var file, out var error ) ) return error;
        if( file == null )
        {
            return $"The folder '{full}' has no '{CKonfFile.FileName}': it is not the root of a solution with a central configuration.";
        }
        return null;
    }

    /// <summary>
    /// Opens a solution: its "ckonf.jsonc" and the overlays of its deployments (an opened solution is closed).
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="folder">The solution folder.</param>
    /// <returns>The state of the central view.</returns>
    public Task<EditorSnapshot> OpenAsync( IActivityMonitor monitor, string folder )
    {
        return RunAsync( monitor, null, () =>
        {
            Throw.CheckNotNullOrWhiteSpaceArgument( folder );
            if( CheckSolutionFolder( folder ) is string error ) Throw.CKException( error );
            var full = Path.GetFullPath( folder );
            _profile = null;
            Load( monitor, full );
            monitor.Info( $"Opened '{GetCentral().FilePath}' ({_documents.Count - 1} deployment(s))." );
            return null;
        } );
    }

    /// <summary>
    /// Gets the state of a view.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="view">The deployment of the view, null for the central configuration.</param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> GetStateAsync( IActivityMonitor monitor, string? view = null ) => RunAsync( monitor, view, () => view );

    /// <summary>
    /// Closes the solution (its unsaved edits are lost).
    /// </summary>
    /// <returns>The (closed) state.</returns>
    public Task<EditorSnapshot> CloseAsync( IActivityMonitor monitor )
    {
        return RunAsync( monitor, null, () =>
        {
            _folder = null;
            _secrets = null;
            _projects.Clear();
            _documents.Clear();
            _folderProblems.Clear();
            _undo.Clear();
            _redo.Clear();
            _check.Reset();
            _checkedTexts = null;
            _appSets.Clear();
            _pluginReports.Clear();
            _deploymentReports.Clear();
            _localCode.Clear();
            return null;
        } );
    }

    /// <summary>
    /// Sets the value of a property. In the view of a deployment, the value is written in its overlay (with the objects of
    /// its path that the overlay doesn't have yet).
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The deployment of the view, null for the central configuration.</param>
    /// <param name="path">The path of the property.</param>
    /// <param name="json">The value.</param>
    /// <param name="createPath">
    /// Whether a missing property is added, with the objects of its path that don't exist (a section that is <c>true</c>
    /// becomes an object). Always the case in the view of a deployment (its overlay).
    /// </param>
    /// <param name="withLeadingComments">
    /// True when <paramref name="json"/> starts with the comments of the property (the text of <see cref="GetValueTextAsync"/>):
    /// they replace the comments above it (no comment removes them). False keeps them.
    /// </param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> SetValueAsync( IActivityMonitor monitor,
                                               string? view,
                                               string path,
                                               string json,
                                               bool createPath = false,
                                               bool withLeadingComments = false )
    {
        return EditAsync( monitor, view, ( d, e ) => view == null && !createPath
                                                     ? e.SetJsonValue( monitor, path, json, _comparison, withLeadingComments )
                                                     : WriteInOverlay( monitor, e, path, json, withLeadingComments ) );
    }

    /// <summary>
    /// Sets or removes several properties in one edit (one undo step). A value is written with the missing objects of its
    /// path; a null value removes the property (in a deployment, as <see cref="RemovePropertyAsync"/>).
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The deployment of the view, null for the central configuration.</param>
    /// <param name="values">The paths and their values (JSON text, null to remove), in order.</param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> SetValuesAsync( IActivityMonitor monitor, string? view, IReadOnlyList<(string Path, string? Json)> values )
    {
        Throw.CheckArgument( values.Count > 0 );
        return EditAsync( monitor, view, ( d, e ) =>
        {
            bool done = false;
            foreach( var (path, json) in values )
            {
                // A value is written with the missing objects of its path (as SetValueAsync with createPath).
                if( json != null ) done |= WriteInOverlay( monitor, e, path, json );
                else if( view == null )
                {
                    done |= e.RemoveJsonProperty( monitor, path, _comparison );
                }
                else
                {
                    done |= GetInheritedTree( d ).Find( path ) != null ? WriteInOverlay( monitor, e, path, "null" ) : RevertInOverlay( monitor, d, e, path );
                }
            }
            return done;
        } );
    }

    /// <summary>
    /// The width of the comments that the configurator writes (<see cref="SetCommentAsync"/>), their indentation included.
    /// </summary>
    public const int CommentWidth = 120;

    /// <summary>
    /// Sets the comment of a property (the comment of its page): <c>//</c> lines above it, wrapped at
    /// <see cref="CommentWidth"/> columns, that replace its comments; null or white space removes them. In the view of a
    /// deployment, the property must be written by its overlay.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The deployment of the view, null for the central configuration.</param>
    /// <param name="path">The path of the property.</param>
    /// <param name="comment">The comment (its lines, without the comment markers), or null.</param>
    /// <param name="createSection">
    /// True to write the missing property of the central configuration as an empty object (its section, with the missing
    /// objects of its path) first: the page of a configurable type that is there by its type only. In the same edit.
    /// </param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> SetCommentAsync( IActivityMonitor monitor, string? view, string path, string? comment, bool createSection = false )
    {
        Throw.CheckNotNullOrWhiteSpaceArgument( path );
        Throw.CheckArgument( "A deployment never writes a section for its comment.", !createSection || view == null );
        return EditAsync( monitor, view, ( d, e ) =>
        {
            if( e.Code.FindJsonProperty( path, _comparison ) == null )
            {
                // C4: the page of a type that is there by its type only: its section is written with the comment.
                if( createSection )
                {
                    // One level at a time: an empty object becomes a multi-line one when a property is added to it.
                    var segments = path.Split( ':' );
                    for( int i = 1; i <= segments.Length; ++i )
                    {
                        var prefix = string.Join( ':', segments, 0, i );
                        var existing = e.Code.FindJsonProperty( prefix, _comparison );
                        if( (existing == null || (i < segments.Length && existing.ObjectValue == null)) && !WriteInOverlay( monitor, e, prefix, "{}" ) ) return false;
                    }
                    return e.SetJsonComment( monitor, path, comment, _comparison, CommentWidth );
                }
                Throw.CKException( view == null
                                    ? $"The property '{path}' doesn't exist: it has no comment."
                                    : $"The deployment '{view}' doesn't write '{path}': its comment is the one of the document that writes it." );
            }
            return e.SetJsonComment( monitor, path, comment, _comparison, CommentWidth );
        } );
    }

    /// <summary>
    /// Gets the source text of the value of a property, preceded by the comments above it, with a zero base indentation
    /// (what <see cref="SetValueAsync"/> expects with its withLeadingComments): "Edit as JSON". In the view of a
    /// deployment, it is the text that its overlay writes (an edit is written there).
    /// </summary>
    /// <param name="view">The deployment of the view, null for the central configuration.</param>
    /// <param name="path">The path of the property.</param>
    /// <returns>The text (its lines end with '\n'), null when the document doesn't write the property.</returns>
    public async Task<string?> GetValueTextAsync( string? view, string path )
    {
        await _lock.WaitAsync().ConfigureAwait( false );
        try
        {
            var d = GetDocument( view );
            var code = new JsonAnalyzer().ParseOrThrow( d.Text );
            var p = code.FindJsonProperty( path, _comparison );
            return p != null ? code.GetJsonValueText( p, withLeadingComments: true ).Replace( "\r\n", "\n" ) : null;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Gets the commands of an App as its last build describes them: the <c>"architecture.json"</c> of its host (in the
    /// view of a deployment, the one of the host that the build of the deployment generates, see
    /// <see cref="CentralDeployment.GetGeneratedHostFolder"/>). The catalog of the solution, when it is opened, gives the
    /// summary and the package of each command.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="view">The deployment of the view, null for the central configuration.</param>
    /// <param name="appPath">The path of the App ("AppContexts:Front:App").</param>
    /// <returns>The commands.</returns>
    public async Task<AppCommandsData> GetAppCommandsAsync( IActivityMonitor monitor, string? view, string appPath )
    {
        await _lock.WaitAsync().ConfigureAwait( false );
        try
        {
            var d = GetDocument( view );
            var centralDocument = GetCentral();
            var (app, file, description) = ReadAppDescription( d, centralDocument, appPath );
            if( description == null ) return new AppCommandsData( file, null, false, null, [], [], [], [] );
            var changedSince = HasChangedSince( description.Date, d, centralDocument, app );
            var catalog = GetCatalog( monitor, EditorTree.Parse( centralDocument.Text ) ).Catalog;
            var commands = description.Commands
                                      .Select( c =>
                                      {
                                          var f = catalog?.Commands.GetValueOrDefault( c.Name )
                                                  ?? catalog?.Commands.Values.FirstOrDefault( x => x.Primary.Type.FullName == c.Name );
                                          return new AppCommandData( c, f?.Primary.Type.Summary, f?.Primary.Package.PackageId, f?.Primary.Package.IsLocal ?? false );
                                      } )
                                      .ToList();
            return new AppCommandsData( file, description.Date, changedSince, description.Error, commands, description.Events, description.Remotes, description.Clients );
        }
        finally
        {
            _lock.Release();
        }
    }

    // What the build of an App read and that changed since: the saved configuration of the view, the App project.
    bool HasChangedSince( DateTime built, Document d, Document centralDocument, CentralApp app )
        => new[] { centralDocument.FilePath, d.FilePath, ProjectFile( app.AppProjectFolder ) }
           .Any( f => File.Exists( f ) && File.GetLastWriteTimeUtc( f ) > built );

    /// <summary>
    /// Gets the architecture of the System in a view (<see cref="EditorPartytecture"/>): the AppContexts, the parties with
    /// their clients and their tenant domains, their connections with the Cris frontier of each end. The frontiers are the
    /// ones of the edited configuration, their number of commands is the one of the last build of their App.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="view">The deployment of the view, null for the central configuration.</param>
    /// <returns>The architecture.</returns>
    public async Task<PartytectureData> GetPartytectureAsync( IActivityMonitor monitor, string? view )
    {
        await _lock.WaitAsync().ConfigureAwait( false );
        try
        {
            var d = GetDocument( view );
            var centralDocument = GetCentral();
            // An invalid central configuration has its own problem.
            var central = TryParseCentral( centralDocument.Text, out _ );
            if( central == null ) return new PartytectureData( [], [] );
            var centralTree = EditorTree.Parse( centralDocument.Text );
            var (catalog, world, version) = GetCatalog( monitor, centralTree );
            var (nodes, _) = CreateView( d, centralTree, catalog, world, version );
            var isDirty = d.IsDirty || centralDocument.IsDirty;
            var reports = _pluginReports;
            if( d.Name != null )
            {
                reports = _deploymentReports;
                await UpdateDeploymentReportsAsync( monitor, d, catalog, world, version ).ConfigureAwait( false );
            }
            return EditorPartytecture.Compute( central, nodes, EditorParties.Compute( central, d.Name, nodes ), app =>
            {
                var description = _appCommands.Read( GetHostFolder( d, app ) );
                return description == null ? null : (description, isDirty || HasChangedSince( description.Date, d, centralDocument, app ));
            }, reports.Reports, reports.RealObjectApps );
        }
        finally
        {
            _lock.Release();
        }
    }

    // The folder of the host of an App in a view: a deployment generates its own.
    string GetHostFolder( Document d, CentralApp app )
        => Full( d.Name == null ? app.HostProjectFolder : CentralDeployment.GetGeneratedHostFolder( d.Name, app ) );

    // The description of an App by its last build in a view.
    (CentralApp App, string File, EditorAppCommands.Description? Description) ReadAppDescription( Document d, Document centralDocument, string appPath )
    {
        var central = TryParseCentral( centralDocument.Text, out var error )
                      ?? Throw.CKException<CentralConfiguration>( $"The central configuration is invalid: {error}" );
        var app = central.AllApps.FirstOrDefault( a => DocumentPath( a ).Equals( appPath, _comparison ) )
                  ?? Throw.CKException<CentralApp>( $"'{appPath}' is not an App of the solution." );
        var hostFolder = GetHostFolder( d, app );
        return (app, Path.Combine( hostFolder, EditorAppCommands.FileName ), _appCommands.Read( hostFolder ));
    }

    /// <summary>
    /// Finds the source files of the handlers of an App (the methods that <see cref="GetAppCommandsAsync"/> describes): the
    /// worker of the local code of its AppContext when it runs (it has the packages of the App and its local code), the
    /// worker of the catalog for the packages otherwise. A handler that an older build describes (without its assembly) has
    /// no source.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="view">The deployment of the view, null for the central configuration.</param>
    /// <param name="appPath">The path of the App ("AppContexts:Front:App").</param>
    /// <returns>The sources that are found.</returns>
    public async Task<AppHandlerSourcesData> GetHandlerSourcesAsync( IActivityMonitor monitor, string? view, string appPath )
    {
        List<Catalog.HandlerIdentity> handlers;
        List<string> localAssemblies;
        Catalog.CatalogWorkerServer? localServer;
        ConfiguratorCatalogService.OpenedCatalog? opened;
        string folder;
        await _lock.WaitAsync().ConfigureAwait( false );
        try
        {
            var centralDocument = GetCentral();
            var (app, _, description) = ReadAppDescription( GetDocument( view ), centralDocument, appPath );
            if( description == null ) return new AppHandlerSourcesData( [], false );
            folder = _folder!;
            handlers = description.Commands
                                  .SelectMany( c => c.IncomingValidators.Concat( c.HandlingValidators )
                                                                        .Concat( c.Configurators )
                                                                        .Concat( c.Restorers )
                                                                        .Concat( c.PostHandlers )
                                                                        .Append( c.Handler ) )
                                  .Concat( description.Events.SelectMany( e => e.Handlers ) )
                                  .Where( h => h?.Assembly != null && h.Parameter != null )
                                  .Select( h => new Catalog.HandlerIdentity( h!.Assembly!, h.Type, h.Method, h.Parameter! ) )
                                  .Distinct()
                                  .ToList();
            var appContext = app.AppContext.Name;
            localAssemblies = _appSets.Current.Where( s => appContext.Equals( EditorLocalCode.AppContextOf( s ), _comparison ) )
                                              .SelectMany( s => s.LocalProjects )
                                              .Distinct( StringComparer.OrdinalIgnoreCase )
                                              .ToList();
            localServer = _localCode.FindServer( appContext ).Server?.Server;
            var (_, world, version) = GetCatalog( monitor, EditorTree.Parse( centralDocument.Text ) );
            opened = world != null && version != null ? _catalogs.TryGetOpened( world, version ) : null;
        }
        finally
        {
            _lock.Release();
        }
        // The workers are called without the lock: starting the one of the catalog takes seconds.
        var found = new Dictionary<Catalog.HandlerIdentity, Catalog.HandlerSource>();
        if( localServer != null && handlers.Count > 0 )
        {
            Add( await localServer.GetHandlerSourcesAsync( monitor, new Catalog.HandlerSourcesRequest { Handlers = handlers, LocalAssemblies = localAssemblies } )
                                  .ConfigureAwait( false ) );
        }
        var remaining = handlers.Where( h => !found.ContainsKey( h ) && !IsLocal( h ) ).ToList();
        if( remaining.Count > 0 && opened != null )
        {
            var request = new Catalog.HandlerSourcesRequest { Handlers = remaining };
            if( opened.HandlerSources != null ) Add( opened.HandlerSources( request ) );
            else if( await opened.GetServerAsync( monitor ).ConfigureAwait( false ) is { } server )
            {
                Add( await server.GetHandlerSourcesAsync( monitor, request ).ConfigureAwait( false ) );
            }
        }
        return new AppHandlerSourcesData( handlers.Where( found.ContainsKey ).Select( h => found[h] ).ToList(),
                                          handlers.Any( h => IsLocal( h ) && !found.ContainsKey( h ) ) );

        bool IsLocal( Catalog.HandlerIdentity h ) => localAssemblies.Contains( h.Assembly, StringComparer.OrdinalIgnoreCase );

        // A local file is a file of the folder of the solution.
        void Add( Catalog.HandlerSourcesResult? r )
        {
            foreach( var s in r?.Sources ?? [] )
            {
                found[s.Handler] = s.Path != null && !IsInFolder( s.Path, folder ) ? s with { Path = null } : s;
            }
        }
    }

    /// <summary>
    /// Opens the source file of a handler of the local code of an App with the operating system. The path is never given:
    /// the handler must be described by the last build of the App and its file be in the folder of the solution.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="view">The deployment of the view, null for the central configuration.</param>
    /// <param name="appPath">The path of the App ("AppContexts:Front:App").</param>
    /// <param name="handler">The handler.</param>
    /// <returns>The awaitable.</returns>
    public async Task OpenHandlerSourceAsync( IActivityMonitor monitor, string? view, string appPath, Catalog.HandlerIdentity handler )
    {
        var sources = (await GetHandlerSourcesAsync( monitor, view, appPath ).ConfigureAwait( false )).Sources;
        var path = sources.FirstOrDefault( s => s.Handler == handler )?.Path
                   ?? Throw.CKException<string>( $"'{handler.Type}.{handler.Method}' has no source file in the folder of the solution." );
        if( !File.Exists( path ) ) Throw.CKException( $"'{path}' doesn't exist." );
        monitor.Info( $"Opening '{path}'." );
        SystemOpen( path );
    }

    /// <summary>
    /// Adds a property at the end of an object (an error if the view already has it). In the view of a deployment, it is
    /// written in its overlay.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The deployment of the view, null for the central configuration.</param>
    /// <param name="objectPath">The path of the object (empty for the root object).</param>
    /// <param name="name">The property name.</param>
    /// <param name="json">The value.</param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> AddPropertyAsync( IActivityMonitor monitor, string? view, string objectPath, string name, string json )
    {
        if( view == null ) return EditAsync( monitor, view, ( d, e ) => e.AddJsonProperty( monitor, objectPath, name, json, _comparison ) );
        var path = objectPath.Length == 0 ? name : $"{objectPath}:{name}";
        return EditAsync( monitor, view, ( d, e ) =>
        {
            var existing = GetMergedTree( d ).Find( path );
            if( existing != null && existing.Origin != EditorTree.RemovedOrigin )
            {
                Throw.CKException( $"The deployment '{view}' already has '{path}'." );
            }
            return WriteInOverlay( monitor, e, path, json );
        } );
    }

    /// <summary>
    /// Adds a remote to an App of the central configuration: its entry <c>"AppIdentity:Remotes:{name}": {}</c>. A remote
    /// whose key is the <see cref="EditorPartyData.RemoteKey"/> of another App is that App (<see cref="EditorParties"/>):
    /// this App gets the App as a remote too (when it doesn't have it), in the same edit: a connection between two Apps has
    /// two sides.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="appPath">The path of the App ("AppContexts:Front:App").</param>
    /// <param name="name">The key of the remote.</param>
    /// <returns>The state of the central view.</returns>
    public Task<EditorSnapshot> AddRemoteAsync( IActivityMonitor monitor, string appPath, string name )
    {
        Throw.CheckNotNullOrWhiteSpaceArgument( appPath );
        Throw.CheckNotNullOrWhiteSpaceArgument( name );
        name = name.Trim();
        return EditAsync( monitor, null, ( d, e ) =>
        {
            if( name.Contains( ':' ) || name.StartsWith( '$' ) || name.Equals( "Defaults", _comparison ) )
            {
                Throw.CKException( $"Invalid remote name '{name}': the party name without its '$' (\"Defaults\" is not a remote)." );
            }
            var central = TryParseCentral( d.Text, out var error ) ?? Throw.CKException<CentralConfiguration>( error! );
            var tree = EditorTree.Parse( d.Text );
            var parties = EditorParties.Compute( central, null, tree.Flatten( withOrigin: false ) ).Parties;
            var app = parties.FirstOrDefault( p => p.AppPath.Equals( appPath, _comparison ) )
                      ?? Throw.CKException<EditorPartyData>( $"'{appPath}' is not an App." );
            if( app.RemoteKey.Equals( name, _comparison ) )
            {
                Throw.CKException( $"The remote '{name}' is the App itself: an App is not a remote of its own parties." );
            }
            var path = $"{appPath}:AppIdentity:Remotes:{name}";
            if( tree.Find( path ) != null ) Throw.CKException( $"The App already has the remote '{name}'." );
            if( !WriteInOverlay( monitor, e, path, "{}" ) ) return false;
            var connection = FindConnection( d, e.Code.ToString(), path );
            return connection?.MissingPath == null || WriteInOverlay( monitor, e, connection.MissingPath, connection.MissingJson! );
        } );
    }

    /// <summary>
    /// Adds the missing side of a connection between two Apps (<see cref="EditorProblemData.AddReverseRemoteFix"/>): the App
    /// that the remote is gets the party that declares it (the App, or its tenant domain with its <c>"DomainName"</c>) as a
    /// remote.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The deployment of the view, null for the central configuration.</param>
    /// <param name="path">The path of the remote whose other side is missing.</param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> AddReverseRemoteAsync( IActivityMonitor monitor, string? view, string path )
    {
        Throw.CheckNotNullOrWhiteSpaceArgument( path );
        return EditAsync( monitor, view, ( d, e ) =>
        {
            var connection = FindConnection( d, d.Text, path );
            if( connection?.MissingPath == null ) Throw.CKException( $"The remote '{path}' has no missing side to add." );
            return WriteInOverlay( monitor, e, connection.MissingPath, connection.MissingJson! );
        } );
    }

    // The connection of a remote that is an App in the view of a document with this text, null when it is not one (or when
    // the central configuration can't be read).
    EditorConnectionData? FindConnection( Document d, string text, string remotePath )
    {
        var central = TryParseCentral( d.Name == null ? text : GetCentral().Text, out _ );
        if( central == null ) return null;
        var tree = d.Name == null ? EditorTree.Parse( text ) : GetMergedTree( d, text );
        return EditorParties.Compute( central, d.Name, tree.Flatten( withOrigin: d.Name != null ) )
                            .Connections.FirstOrDefault( c => c.Path.Equals( remotePath, _comparison ) );
    }

    /// <summary>
    /// Removes a property. In the view of a deployment, an inherited property is removed by a <c>null</c> in its overlay;
    /// a property that only the overlay writes is removed from it. A remote that is an App is removed with its other side
    /// (<see cref="EditorConnectionData.ReversePaths"/>), in the same edit.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The deployment of the view, null for the central configuration.</param>
    /// <param name="path">The path of the property.</param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> RemovePropertyAsync( IActivityMonitor monitor, string? view, string path )
    {
        return EditAsync( monitor, view, ( d, e ) =>
        {
            var reverses = FindConnection( d, d.Text, path )?.ReversePaths ?? [];
            return Remove( d, e, path ) && reverses.All( r => Remove( d, e, r ) );
        } );

        bool Remove( Document d, SourceCodeEditor e, string p )
        {
            if( d.Name == null ) return e.RemoveJsonProperty( monitor, p, _comparison );
            if( GetInheritedTree( d ).Find( p ) != null ) return WriteInOverlay( monitor, e, p, "null" );
            return RevertInOverlay( monitor, d, e, p );
        }
    }

    /// <summary>
    /// Renames a property (an entry of a dictionary): its value and its comments are kept. In the view of a deployment,
    /// only a property that its overlay writes and that it doesn't inherit can be renamed.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The deployment of the view, null for the central configuration.</param>
    /// <param name="path">The path of the property.</param>
    /// <param name="newName">Its new name.</param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> RenamePropertyAsync( IActivityMonitor monitor, string? view, string path, string newName )
    {
        newName = newName?.Trim() ?? "";
        if( newName.Length == 0 || newName.Contains( ':' ) || newName.StartsWith( '$' ) || newName.Equals( "Defaults", StringComparison.OrdinalIgnoreCase ) )
        {
            Throw.CKException( $"Invalid name '{newName}': no ':', no leading '$', and \"Defaults\" is reserved." );
        }
        int i = path.LastIndexOf( ':' );
        var siblingPath = i < 0 ? newName : $"{path.Substring( 0, i )}:{newName}";
        return EditAsync( monitor, view, ( d, e ) =>
        {
            var tree = EditorTree.Parse( d.Text );
            if( tree.Find( path ) == null )
            {
                Throw.CKException( view == null ? $"'{path}' doesn't exist." : $"'{path}' is not written by the deployment '{view}': it is renamed where it is written." );
            }
            if( view != null && GetInheritedTree( d ).Find( path ) != null )
            {
                Throw.CKException( $"'{path}' is inherited by the deployment '{view}': it is renamed where it is written." );
            }
            if( !siblingPath.Equals( path, _comparison ) && (tree.Find( siblingPath ) != null || (view != null && GetInheritedTree( d ).Find( siblingPath ) != null)) )
            {
                Throw.CKException( $"'{siblingPath}' already exists." );
            }
            return e.RenameJsonProperty( monitor, path, newName, _comparison );
        } );
    }

    /// <summary>
    /// In the view of a deployment, removes a property from its overlay: the deployment inherits it again. The objects of
    /// its path that become empty are removed too when they have no comment and the deployment inherits an object there.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The deployment of the view.</param>
    /// <param name="path">The path of the property.</param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> RevertPropertyAsync( IActivityMonitor monitor, string? view, string path )
    {
        if( view == null ) Throw.CKException( "Only a property of a deployment can be reverted to the inherited one." );
        return EditAsync( monitor, view, ( d, e ) => RevertInOverlay( monitor, d, e, path ) );
    }

    /// <summary>
    /// Creates a deployment: its overlay is written at the next save.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="name">The name of the deployment ("#Staging", "Paris/Shop/#Production").</param>
    /// <param name="baseName">The deployment that it overlays, null for the central configuration.</param>
    /// <param name="writeValuesPerDeployment">
    /// Whether the values per deployment that it would inherit are written in its overlay (their inherited value): the
    /// ones that the static checks find (the markers and the declarations of the types of the catalog).
    /// </param>
    /// <returns>The state of the view of the new deployment.</returns>
    public Task<EditorSnapshot> CreateDeploymentAsync( IActivityMonitor monitor, string name, string? baseName, bool writeValuesPerDeployment = false )
    {
        return RunAsync( monitor, null, () =>
        {
            CheckOpened();
            Throw.CheckNotNullOrWhiteSpaceArgument( name );
            name = name.Replace( '\\', '/' ).Trim().Trim( '/' );
            var error = CentralDeployment.ValidateName( name, ReadDomain(), out _, out _ );
            if( error != null ) Throw.CKException( $"Invalid deployment name '{name}': {error}" );
            if( FindDocument( name ) is { } existing ) Throw.CKException( $"The deployment '{existing.Name}' already exists." );
            if( baseName != null )
            {
                var b = FindDocument( baseName ) ?? Throw.CKException<Document>( $"The deployment '{baseName}' doesn't exist." );
                baseName = b.Name;
            }
            var nl = Environment.NewLine;
            var text = $"{{{nl}"
                       + $"  // The \"{name}\" deployment: an overlay of {(baseName != null ? $"the \"{baseName}\" deployment" : "the central ckonf.jsonc")} (a JSON Merge Patch: an object{nl}"
                       + $"  // merges, null removes, any other value, an array included, replaces). It writes the values per deployment.{nl}"
                       + (baseName != null ? $"  \"$BASE\": {System.Text.Json.JsonSerializer.Serialize( baseName )}{nl}" : "")
                       + $"}}{nl}";
            var d = new Document
            {
                Name = name,
                FilePath = Path.Combine( _folder!, CentralDeployment.FolderName, name.Replace( '/', Path.DirectorySeparatorChar ), CKonfFile.FileName ),
                Text = text
            };
            InsertDocument( d );
            if( writeValuesPerDeployment ) WriteValuesPerDeployment( monitor, d );
            // One edit: undone, the deployment disappears.
            _undo.Add( new UndoEntry( [(name, null)], name ) );
            _redo.Clear();
            monitor.Info( $"Deployment '{name}' created (written at the next save)." );
            return d.Name;
        } );
    }

    /// <summary>
    /// Sets the source of the catalog of the solution: the <c>"$configurator"</c> root key of its central configuration
    /// (an edit).
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The view of the returned state.</param>
    /// <param name="world">The World.</param>
    /// <param name="version">The version of the profile.</param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> SetCatalogSourceAsync( IActivityMonitor monitor, string? view, string world, string version )
    {
        // A local profile is the World as CKli last built it on this machine: no one else has it.
        if( _catalogs.IsLocalProfile( world, version ) )
        {
            Throw.CKException( LocalProfileError( version ) );
        }
        var value = CatalogSourceValue( world, version );
        return EditAsync( monitor, null, ( d, e ) => e.EnsureJsonValue( monitor, "$configurator", value, _comparison ), view );
    }

    /// <summary>
    /// Undoes the last edit (nothing when there is none).
    /// </summary>
    /// <returns>The state of the view of the changed document.</returns>
    public Task<EditorSnapshot> UndoAsync( IActivityMonitor monitor ) => RunAsync( monitor, null, () => Swap( _undo, _redo ) );

    /// <summary>
    /// Redoes the last undone edit (nothing when there is none).
    /// </summary>
    /// <returns>The state of the view of the changed document.</returns>
    public Task<EditorSnapshot> RedoAsync( IActivityMonitor monitor ) => RunAsync( monitor, null, () => Swap( _redo, _undo ) );

    // Restores the texts of the last entry of "from" and pushes the current ones in "to". Returns the view to show.
    string? Swap( List<UndoEntry> from, List<UndoEntry> to )
    {
        CheckOpened();
        if( from.Count == 0 ) return null;
        var entry = from[^1];
        from.RemoveAt( from.Count - 1 );
        var reverse = new List<(string?, string?)>();
        foreach( var (name, text) in entry.Changes )
        {
            var d = FindAnyDocument( name );
            reverse.Add( (name, d?.Text) );
            if( text == null )
            {
                // Back before the creation of the document.
                if( d != null ) _documents.Remove( d );
                continue;
            }
            if( d == null )
            {
                // Back after the creation of the document.
                InsertDocument( d = new Document
                {
                    Name = name,
                    FilePath = Path.Combine( _folder!, CentralDeployment.FolderName, name!.Replace( '/', Path.DirectorySeparatorChar ), CKonfFile.FileName )
                } );
            }
            d.Text = text;
        }
        to.Add( new UndoEntry( reverse, entry.View ) );
        return entry.View;
    }

    /// <summary>
    /// Saves the documents that have unsaved edits. When one of them changed on disk, nothing is saved unless
    /// <paramref name="overwrite"/> is true. Once saved, the builders of the solution check the configuration.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The view of the returned state.</param>
    /// <param name="overwrite">Whether a file that changed on disk is overwritten.</param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> SaveAsync( IActivityMonitor monitor, string? view, bool overwrite )
    {
        return RunAsync( monitor, view, () =>
        {
            CheckOpened();
            var dirty = AllDocuments.Where( d => d.IsDirty ).ToList();
            if( !overwrite && dirty.FirstOrDefault( IsChangedOnDisk ) is { } changed )
            {
                Throw.CKException( $"'{changed.FilePath}' changed on disk since it was read: reload the solution, or overwrite it." );
            }
            foreach( var d in dirty )
            {
                var bytes = (d.HasBom ? Encoding.UTF8.GetPreamble() : []).Concat( _utf8NoBom.GetBytes( d.Text ) ).ToArray();
                WriteDocument( monitor, d, bytes );
                d.DiskHash = SHA256.HashData( bytes );
                d.SavedText = d.Text;
                monitor.Info( $"Saved '{d.FilePath}'." );
            }
            StartCheck( monitor );
            return view;
        } );
    }

    /// <summary>
    /// Checks the saved configuration again with the builders of the solution.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="view">The view of the returned state.</param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> CheckAsync( IActivityMonitor monitor, string? view )
    {
        return RunAsync( monitor, view, () =>
        {
            CheckOpened();
            StartCheck( monitor );
            return view;
        } );
    }

    void StartCheck( IActivityMonitor monitor )
    {
        var centralTree = EditorTree.Parse( GetCentral().Text );
        var builders = centralTree.Find( "AppContexts" )?.Children?
                       .Select( c => (c.Name, BuilderPath( c )) )
                       .ToList() ?? [];
        _checkedTexts = SavedTexts();
        // After the build of each Builder, its App projects are fresh: the local code of its Apps is analyzed (with the
        // opened catalog of the solution: its feeds and its analyzer).
        var (_, world, version) = GetCatalog( monitor, centralTree );
        var opened = world != null && version != null ? _catalogs.TryGetOpened( world, version ) : null;
        var folder = _folder!;
        var local = new Dictionary<string, (List<string> Projects, List<string> Assemblies)>( StringComparer.OrdinalIgnoreCase );
        foreach( var set in _appSets.Current )
        {
            if( set.ProjectFile == null || EditorLocalCode.AppContextOf( set ) is not string appContext ) continue;
            if( !local.TryGetValue( appContext, out var l ) ) local.Add( appContext, l = ([], []) );
            l.Projects.Add( set.ProjectFile );
            foreach( var a in set.LocalProjects )
            {
                if( !l.Assemblies.Contains( a, StringComparer.OrdinalIgnoreCase ) ) l.Assemblies.Add( a );
            }
        }
        // The worker of the local code of an AppContext references its Builder (its App projects and its engines: the
        // App builder contributors of the plugins), the App projects when it has none, and the packages of the plugins.
        var builderProjects = builders.ToDictionary( b => b.Name,
                                                     b => Path.GetFullPath( Path.Combine( folder, b.Item2, Path.GetFileName( b.Item2 ) + ".csproj" ) ),
                                                     StringComparer.OrdinalIgnoreCase );
        _check.Start( folder,
                      builders,
                      opened == null
                        ? null
                        : ( monitor, appContext, cancel ) => local.TryGetValue( appContext, out var l )
                                                                ? AnalyzeLocalCodeAsync( monitor, opened, folder, appContext, l.Projects, l.Assemblies, builderProjects.GetValueOrDefault( appContext ), cancel )
                                                                : Task.CompletedTask );
    }

    async Task AnalyzeLocalCodeAsync( IActivityMonitor monitor,
                                      ConfiguratorCatalogService.OpenedCatalog opened,
                                      string folder,
                                      string appContext,
                                      IReadOnlyList<string> appProjects,
                                      IReadOnlyList<string> localAssemblies,
                                      string? builderProject,
                                      CancellationToken cancel )
    {
        var pluginPackages = await _pluginReports.GetPluginPackagesAsync( monitor, opened ).ConfigureAwait( false );
        IReadOnlyList<string> projects = builderProject != null && File.Exists( builderProject ) ? [builderProject] : appProjects;
        await _localCode.AnalyzeAsync( monitor, opened, folder, appContext, projects, localAssemblies, pluginPackages, cancel ).ConfigureAwait( false );
    }

    // The Builder of an AppContext is "{RootPath}/{Name}.Builder" (relative to the folder of the solution).
    static string BuilderPath( EditorTree.Node appContext )
    {
        var rootPath = ReadString( appContext.Children?.FirstOrDefault( k => k.Name.Equals( CentralConfiguration.RootPathKey, StringComparison.OrdinalIgnoreCase ) ) );
        rootPath = rootPath?.Replace( '\\', '/' ).Trim().Trim( '/' );
        return string.IsNullOrEmpty( rootPath ) ? $"{appContext.Name}.Builder" : $"{rootPath}/{appContext.Name}.Builder";
    }

    string SavedTexts() => string.Join( "\0", AllDocuments.Select( d => $"{d.Name}\0{d.SavedText}" ) );

    // The documents of the solution: its views, its development secrets and the App projects that the commands read.
    IEnumerable<Document> AllDocuments => (_secrets != null ? _documents.Append( _secrets ) : _documents).Concat( _projects );

    Document? FindAnyDocument( string? name )
    {
        if( name == _secretsName ) return _secrets;
        return _projects.FirstOrDefault( p => p.Name == name ) ?? FindDocument( name );
    }

    /// <summary>
    /// Reads the documents again and finds the deployments again (the edits and their history are lost).
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The view of the returned state (the central one if the deployment doesn't exist anymore).</param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> ReloadAsync( IActivityMonitor monitor, string? view )
    {
        return RunAsync( monitor, view, () =>
        {
            CheckOpened();
            if( CheckSolutionFolder( _folder ) is string error ) Throw.CKException( error );
            // The profile is resolved again: the World may have published a profile that carries the versions.
            _profile = null;
            Load( monitor, _folder! );
            monitor.Info( $"Reloaded '{_folder}'." );
            return view;
        } );
    }

    void Load( IActivityMonitor monitor, string folder )
    {
        if( !CKonfFile.TryFind( folder, out var centralFile, out var centralError ) ) Throw.CKException( centralError );
        var central = new Document
        {
            Name = null,
            FilePath = centralFile ?? Throw.CKException<string>( $"The folder '{folder}' has no '{CKonfFile.FileName}'." )
        };
        Read( central );
        var documents = new List<Document> { central };
        var problems = new List<EditorProblemData>();
        foreach( var f in CentralDeployment.DiscoverFolders( folder, ReadDomain( central.Text ) ) )
        {
            if( f.Error != null )
            {
                problems.Add( new EditorProblemData( "", "Error", $"Invalid deployment folder '{f.Folder}': {f.Error}" ) );
                continue;
            }
            if( !CKonfFile.TryFind( f.Folder, out var file, out var error ) )
            {
                problems.Add( new EditorProblemData( "", "Error", error ) );
                continue;
            }
            if( file == null )
            {
                problems.Add( new EditorProblemData( "", "Error", $"The deployment folder '{f.Folder}' has no '{CKonfFile.FileName}'." ) );
                continue;
            }
            var d = new Document { Name = f.Name, FilePath = Path.GetFullPath( file ) };
            Read( d );
            documents.Add( d );
        }
        // The development secrets: an absent file is an empty document (written when a secret is added).
        var secrets = new Document { Name = _secretsName, FilePath = Path.Combine( folder, "#Dev", ConfigurationSecret.DevFileName ) };
        if( File.Exists( secrets.FilePath ) )
        {
            Read( secrets );
        }
        else
        {
            secrets.Text = secrets.SavedText = "";
        }
        _folder = folder;
        _secrets = secrets;
        _projects.Clear();
        _documents.Clear();
        _documents.AddRange( documents );
        _folderProblems.Clear();
        _folderProblems.AddRange( problems );
        _undo.Clear();
        _redo.Clear();
        _check.Reset();
        _checkedTexts = null;
        _localCode.Open( monitor, _catalogs.Cache.Root, folder );
    }

    // Writes the bytes of a document. A configuration file of the former name ("ckonf.json") is moved: the "ckonf.jsonc" is
    // written, the former one is deleted (CKonfFile.Write), the document takes the new path and the .slnx follows.
    void WriteDocument( IActivityMonitor monitor, Document d, byte[] bytes )
    {
        if( Path.GetFileName( d.FilePath ).Equals( CKonfFile.FallbackFileName, _comparison ) )
        {
            var former = d.FilePath;
            d.FilePath = CKonfFile.Write( Path.GetDirectoryName( former )!, bytes );
            monitor.Info( $"'{former}' moved to '{d.FilePath}' (its former name)." );
            if( FindSolutionFile() is string slnx )
            {
                var text = File.ReadAllText( slnx );
                var renamed = SolutionFiles.RenameSlnxFile( monitor, text, Path.GetRelativePath( _folder!, former ), Path.GetRelativePath( _folder!, d.FilePath ) );
                if( renamed != text ) File.WriteAllText( slnx, renamed );
            }
        }
        else
        {
            Directory.CreateDirectory( Path.GetDirectoryName( d.FilePath )! );
            File.WriteAllBytes( d.FilePath, bytes );
        }
    }

    // Reads a document (a JSON one is checked).
    static void Read( Document d, bool isJson = true )
    {
        var bytes = File.ReadAllBytes( d.FilePath );
        var preamble = Encoding.UTF8.GetPreamble();
        bool bom = bytes.AsSpan().StartsWith( preamble );
        var text = _utf8NoBom.GetString( bom ? bytes.AsSpan( preamble.Length ) : bytes );
        var r = isJson ? new JsonAnalyzer().Parse( text.AsMemory() ) : null;
        if( r != null && !r.Success )
        {
            // The position of the error (a missing token at the end has no text: Token.GetSourcePosition can't be used).
            var p = r.FirstError.SourcePosition;
            Throw.CKException( $"'{d.FilePath}' is not a valid JSON(C) document: {r.FirstError.ErrorMessage} (line {p.Line}, column {p.Column})." );
        }
        d.Text = d.SavedText = text;
        d.DiskHash = SHA256.HashData( bytes );
        d.HasBom = bom;
    }

    string? ReadDomain() => ReadDomain( GetCentral().Text );

    static string? ReadDomain( string centralText )
    {
        var v = EditorTree.Parse( centralText ).Find( "Domain" );
        return v?.Kind == "String" ? System.Text.Json.JsonSerializer.Deserialize<string>( v.Value! ) : null;
    }

    Document GetCentral() => _documents[0];

    Document? FindDocument( string? name ) => _documents.FirstOrDefault( d => string.Equals( d.Name, name, _comparison ) );

    void InsertDocument( Document d )
    {
        int i = 1;
        while( i < _documents.Count && string.Compare( _documents[i].Name, d.Name, _comparison ) < 0 ) ++i;
        _documents.Insert( i, d );
    }

    Document GetDocument( string? view )
    {
        CheckOpened();
        return FindDocument( view ) ?? Throw.CKException<Document>( $"The deployment '{view}' doesn't exist." );
    }

    Task<EditorSnapshot> EditAsync( IActivityMonitor monitor, string? view, Func<Document, SourceCodeEditor, bool> edit, string? resultView = null )
    {
        resultView ??= view;
        return RunAsync( monitor, resultView, () =>
        {
            var d = GetDocument( view );
            var analyzer = new JsonAnalyzer();
            var code = analyzer.ParseOrThrow( d.Text );
            string result;
            using( var editor = new SourceCodeEditor( code, analyzer ) )
            {
                if( !edit( d, editor ) )
                {
                    Throw.CKException( "The edit failed (see the logs)." );
                }
                result = editor.Code.ToString();
            }
            if( result != d.Text )
            {
                CheckAppContextsKeepAnApp( d, result );
                _undo.Add( new UndoEntry( [(d.Name, d.Text)], d.Name ) );
                _redo.Clear();
                d.Text = result;
            }
            return resultView;
        } );
    }

    // Where the secrets of a view are resolved, as the builders do: the central view is "Dev" in the central "Domain", a
    // deployment is its environment in its domain (CentralDeployment.ValidateName).
    EditorAnnotations.SecretScope GetSecretScope( Document d )
    {
        var centralDomain = ReadDomain();
        var environment = "Dev";
        var domain = centralDomain;
        if( d.Name != null && CentralDeployment.ValidateName( d.Name, centralDomain, out var deploymentDomain, out var e ) == null )
        {
            environment = e.TrimStart( '#' );
            domain = deploymentDomain;
        }
        var apps = _appSets.For( d.Name );
        return new EditorAnnotations.SecretScope( environment,
                                                  domain,
                                                  p => apps.FirstOrDefault( a => a.AppPath.Equals( p, _comparison ) )?.AppName );
    }

    // The names of the development secrets (the paths of the values of "#Dev/Secrets.json").
    HashSet<string> ReadDevSecrets()
    {
        var names = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        if( _secrets == null || string.IsNullOrWhiteSpace( _secrets.Text ) ) return names;
        try
        {
            foreach( var n in EditorTree.Parse( _secrets.Text ).Flatten( withOrigin: false ) )
            {
                if( n.Kind != "Object" ) names.Add( n.Path );
            }
        }
        catch( Exception )
        {
            // An invalid file: the build reports it.
        }
        return names;
    }

    // The annotated properties of a view (its roles, locks, capabilities and secrets).
    IReadOnlyList<EditorNodeData> GetViewNodes( IActivityMonitor monitor, Document d )
    {
        var centralTree = EditorTree.Parse( GetCentral().Text );
        var (catalog, world, version) = GetCatalog( monitor, centralTree );
        return CreateView( d, centralTree, catalog, world, version ).Nodes;
    }

    /// <summary>
    /// Locks a property (central view): an entry of the <c>"$LOCK"</c> of the App or of the configurable real object that contains
    /// it, its path relative to it as the pattern. The level can't be above the capability of the code (when the catalog
    /// gives it).
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The view (only the central one).</param>
    /// <param name="path">The path of the property.</param>
    /// <param name="level">"Compile", "Init" or "Run".</param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> LockPropertyAsync( IActivityMonitor monitor, string? view, string path, string level )
    {
        if( view != null ) Throw.CKException( "The locks are edited in the central configuration." );
        return EditAsync( monitor, null, ( d, e ) =>
        {
            if( EditorAnnotations.Rank( level ) < 0 ) Throw.CKException( $"Invalid level '{level}': \"Compile\", \"Init\" or \"Run\" is expected." );
            var nodes = GetViewNodes( monitor, d );
            var n = nodes.FirstOrDefault( x => x.Path.Equals( path, _comparison ) ) ?? Throw.CKException<EditorNodeData>( $"'{path}' doesn't exist." );
            // A lock lowers a level (L1, L2): "Run" restricts nothing, and neither does the level of the value or of its lock.
            if( level == "Run" ) Throw.CKException( "A lock lowers the level of a value: \"Run\" restricts nothing." );
            var allowed = EditorAnnotations.LockLevels( n );
            if( !allowed.Contains( level ) )
            {
                Throw.CKException( allowed.Count == 0
                                    ? $"'{path}' can't be locked at '{level}': a lock lowers its level, and nothing is below it."
                                    : $"'{path}' can't be locked at '{level}': a lock lowers its level ({string.Join( " or ", allowed.Select( l => $"'{l}'" ) )})." );
            }
            var container = FindLockContainer( nodes, path ) ?? Throw.CKException<string>( $"'{path}' is not in an App or a configurable real object: it can't be locked." );
            var pattern = path.Substring( container.Length + 1 );
            var lockPath = container.Split( ':' ).Append( "$LOCK" ).ToList();
            var levelJson = System.Text.Json.JsonSerializer.Serialize( level );
            var lockObject = e.Code.FindJsonObject( lockPath, _comparison );
            if( lockObject == null )
            {
                return e.AddJsonProperty( monitor, container.Split( ':' ), "$LOCK", $"{{ {System.Text.Json.JsonSerializer.Serialize( pattern )}: {levelJson} }}", _comparison );
            }
            return lockObject.FindProperty( pattern, _comparison ) != null
                    ? e.SetJsonValue( monitor, lockPath.Append( pattern ).ToList(), levelJson, _comparison )
                    : e.AddJsonProperty( monitor, lockPath, pattern, levelJson, _comparison );
        } );
    }

    /// <summary>
    /// Unlocks a property (central view): removes the literal pattern of a <c>"$LOCK"</c> that names it (and the
    /// <c>"$LOCK"</c> when it becomes empty). A property locked by a wildcard pattern or by a package is not unlocked.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The view (only the central one).</param>
    /// <param name="path">The path of the property.</param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> UnlockPropertyAsync( IActivityMonitor monitor, string? view, string path )
    {
        if( view != null ) Throw.CKException( "The locks are edited in the central configuration." );
        return EditAsync( monitor, null, ( d, e ) =>
        {
            var n = GetViewNodes( monitor, d ).FirstOrDefault( x => x.Path.Equals( path, _comparison ) ) ?? Throw.CKException<EditorNodeData>( $"'{path}' doesn't exist." );
            EditorAnnotations.Annotate( GetViewNodes( monitor, d ), null, null, out var locks );
            if( !n.CanUnlock || !locks.TryGetValue( path, out var l ) || l.Container == null || l.Pattern == null )
            {
                return Throw.CKException<bool>( n.LockSource != null ? $"'{path}' is locked by {n.LockSource}: it is not unlocked here." : $"'{path}' is not locked." );
            }
            return RemoveLockEntry( monitor, e, l.Container, l.Pattern );
        } );
    }

    /// <summary>
    /// Removes an entry of a <c>"$LOCK"</c> (central view), even one that names no property (it burns an absence), and
    /// the <c>"$LOCK"</c> when it becomes empty.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The view (only the central one).</param>
    /// <param name="objectPath">The path of the object that holds the "$LOCK" (an App, a configurable real object...).</param>
    /// <param name="pattern">The pattern: the key of the entry.</param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> RemoveLockEntryAsync( IActivityMonitor monitor, string? view, string objectPath, string pattern )
    {
        if( view != null ) Throw.CKException( "The locks are edited in the central configuration." );
        return EditAsync( monitor, null, ( d, e ) =>
        {
            var lockObject = e.Code.FindJsonObject( SplitObjectPath( objectPath ).Append( "$LOCK" ).ToList(), _comparison );
            if( lockObject?.FindProperty( pattern, _comparison ) == null )
            {
                Throw.CKException( $"'{objectPath}' has no \"$LOCK\" entry '{pattern}'." );
            }
            return RemoveLockEntry( monitor, e, objectPath, pattern );
        } );
    }

    static IEnumerable<string> SplitObjectPath( string objectPath ) => objectPath.Length == 0 ? [] : objectPath.Split( ':' );

    // Removes the entry of a "$LOCK" (its key is a pattern: a ':' path), then the "$LOCK" if it became empty.
    static bool RemoveLockEntry( IActivityMonitor monitor, SourceCodeEditor e, string container, string pattern )
    {
        var lockPath = SplitObjectPath( container ).Append( "$LOCK" ).ToList();
        if( !e.RemoveJsonProperty( monitor, lockPath.Append( pattern ).ToList(), _comparison ) ) return false;
        var lockProperty = e.Code.FindJsonProperty( lockPath, _comparison );
        if( lockProperty?.ObjectValue != null && e.Code.GetJsonValueText( lockProperty ).Trim() == "{}" )
        {
            return e.RemoveJsonProperty( monitor, lockPath, _comparison );
        }
        return true;
    }

    // The App ("AppContexts:{b}:App", "Defaults:App") or the configurable real object that contains a property
    // (structural).
    static string? FindLockContainer( IReadOnlyList<EditorNodeData> nodes, string path )
    {
        var p = path;
        while( true )
        {
            int i = p.LastIndexOf( ':' );
            if( i < 0 ) return null;
            p = p.Substring( 0, i );
            if( EditorAnnotations.IsAppPath( p, withDefaults: true ) || EditorAnnotations.IsRealObjectPath( p ) ) return p;
        }
    }

    /// <summary>
    /// Sets a development secret (<c>#Dev/Secrets.json</c>, created if needed, a document of the solution saved with the
    /// others): the value of a secret name for the build and the run of the development.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="name">The name of the secret.</param>
    /// <param name="value">Its value.</param>
    /// <returns>The state of the central view.</returns>
    public Task<EditorSnapshot> SetDevSecretAsync( IActivityMonitor monitor, string name, string value )
    {
        Throw.CheckNotNullArgument( value );
        return EditDevSecretsAsync( monitor, name, e => WriteInOverlay( monitor, e, name, System.Text.Json.JsonSerializer.Serialize( value ) ), $"The development secret '{name}' is set." );
    }

    /// <summary>
    /// Removes a development secret (<c>#Dev/Secrets.json</c>).
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="name">The name of the secret.</param>
    /// <returns>The state of the central view.</returns>
    public Task<EditorSnapshot> RemoveDevSecretAsync( IActivityMonitor monitor, string name )
    {
        return EditDevSecretsAsync( monitor, name, e => e.RemoveJsonProperty( monitor, name, _comparison ), $"The development secret '{name}' is removed." );
    }

    /// <summary>
    /// Gets the value of a development secret (<c>#Dev/Secrets.json</c>), null when it has none.
    /// </summary>
    /// <param name="name">The name of the secret.</param>
    /// <returns>The value (a string, or the JSON text of another value), or null.</returns>
    public async Task<string?> GetDevSecretAsync( string name )
    {
        await _lock.WaitAsync().ConfigureAwait( false );
        try
        {
            if( _secrets == null || string.IsNullOrWhiteSpace( _secrets.Text ) ) return null;
            var n = EditorTree.Parse( _secrets.Text ).Find( name );
            return n == null || n.Kind == "Object" ? null : n.Kind == "String" ? System.Text.Json.JsonSerializer.Deserialize<string>( n.Value! ) : n.Value;
        }
        finally
        {
            _lock.Release();
        }
    }

    Task<EditorSnapshot> EditDevSecretsAsync( IActivityMonitor monitor, string name, Func<SourceCodeEditor, bool> edit, string info )
    {
        return RunAsync( monitor, null, () =>
        {
            if( !ConfigurationSecret.IsValidName( name ) )
            {
                Throw.CKException( $"Invalid secret name '{name}': segments separated by ':' made of letters, digits, '_' and '-' are expected." );
            }
            var secrets = _secrets ?? Throw.CKException<Document>( "No solution is opened." );
            var text = string.IsNullOrWhiteSpace( secrets.Text ) ? "{" + Environment.NewLine + "}" + Environment.NewLine : secrets.Text;
            var newText = Apply( monitor, text, edit );
            if( newText != secrets.Text )
            {
                _undo.Add( new UndoEntry( [(_secretsName, secrets.Text)], null ) );
                _redo.Clear();
                secrets.Text = newText;
                secrets.IsEdited = true;
                monitor.Info( info );
            }
            return null;
        } );
    }

    // Applies an edit to a JSON(C) text.
    static string Apply( IActivityMonitor monitor, string text, Func<SourceCodeEditor, bool> edit )
    {
        var analyzer = new JsonAnalyzer();
        using var editor = new SourceCodeEditor( analyzer.ParseOrThrow( text ), analyzer );
        if( !edit( editor ) ) Throw.CKException( "The edit failed (see the logs)." );
        return editor.Code.ToString();
    }


    /// <summary>
    /// Adds a package of the catalog to an App: the packages of an App are the references of its App project. Nothing is
    /// written in the App project when the App references it already (a head brings it, or it is one); otherwise its
    /// <c>PackageReference</c> (at the version of the catalog) is added and the heads that it brings are optimized out
    /// (their <c>PackageReference</c> is removed: it brings them). Its exclusions leave the <c>"ExcludedTypes"</c> and
    /// its entries the <c>"Types"</c> (a package written there: <see cref="EditorProblemData.MakeReferenceFix"/>). One
    /// edit of the central configuration and of the App project. A package that an exclusion cuts (and that is not excluded
    /// itself) is refused: adding it can't bring it back (<see cref="EditorAppCandidate.CutBy"/>).
    /// <para>
    /// In the view of a deployment, the package is added to the deployment, never to the App project: to its
    /// <c>"Deployment": { "Apps": { "$Name": { "Packages": [...] } } }</c>, in one edit of its document (when it has no
    /// array of its own, the array is written with the packages that it inherits: an array replaces the inherited one).
    /// </para>
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The view of the returned state.</param>
    /// <param name="path">The path of the App or of a property in it ("AppContexts:Front:App:Types").</param>
    /// <param name="packageId">The package identifier.</param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> AddAppPackageAsync( IActivityMonitor monitor, string? view, string path, string packageId )
    {
        return RunAsync( monitor, view, () =>
        {
            if( FindDocument( view ) is { Name: not null } deployment )
            {
                AddDeploymentPackage( monitor, deployment, path, packageId );
                return view;
            }
            var (set, package, catalog) = GetAppPackage( monitor, path, packageId );
            if( !AddPackages( monitor, set, catalog, [package] ) )
            {
                monitor.Info( $"The App '{set.AppName}' already has the package '{package.PackageId}'." );
            }
            return view;
        } );
    }

    /// <summary>
    /// Adds several packages to an App (J5), in one edit: the ones that no other of them brings become heads (their
    /// <c>PackageReference</c>, <see cref="GetAppPackagesImpactAsync"/> tells them before), the others come with them; each
    /// one as <see cref="AddAppPackageAsync"/> adds it (the heads that it brings optimized out, its exclusions and its
    /// entries of the <c>"Types"</c> removed). The central configuration only.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The view of the returned state.</param>
    /// <param name="path">The path of the App or of a property in it.</param>
    /// <param name="packageIds">The package identifiers.</param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> AddAppPackagesAsync( IActivityMonitor monitor, string? view, string path, IReadOnlyList<string> packageIds )
    {
        return RunAsync( monitor, view, () =>
        {
            if( FindDocument( view ) is { Name: not null } )
            {
                Throw.CKException( "Several packages are added in the central configuration only." );
            }
            var (set, catalog) = GetAppSet( monitor, path );
            var packages = FindPackages( catalog, packageIds );
            if( !AddPackages( monitor, set, catalog, packages ) )
            {
                monitor.Info( $"The App '{set.AppName}' already has the packages." );
            }
            return view;
        } );
    }

    /// <summary>
    /// Adds a client to the party of an App, with the packages that it needs, in one edit (one undo): the packages as
    /// <see cref="AddAppPackagesAsync"/> adds them, the entry of the client in the <c>"PartyClient"</c> of the party and,
    /// when the App has none, the <c>"HttpEndpoint"</c> of the party. The central configuration only.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="path">The path of the App or of a property in it.</param>
    /// <param name="name">The name of the client.</param>
    /// <param name="packageIds">The packages that the client needs.</param>
    /// <param name="json">The section of the client (a JSON object).</param>
    /// <param name="httpEndpointJson">The section of the "HttpEndpoint" that the client needs, or null.</param>
    /// <returns>The state of the central view.</returns>
    public Task<EditorSnapshot> AddClientAsync( IActivityMonitor monitor,
                                                string path,
                                                string name,
                                                IReadOnlyList<string> packageIds,
                                                string json,
                                                string? httpEndpointJson )
    {
        return RunAsync( monitor, null, () =>
        {
            name = name?.Trim() ?? "";
            if( name.Length == 0 || name.Contains( ':' ) || name.StartsWith( '$' ) || name.Equals( "Defaults", _comparison ) )
            {
                Throw.CKException( $"Invalid client name '{name}'." );
            }
            var (set, catalog) = GetAppSet( monitor, path );
            // The App may have them all.
            var packages = packageIds.Count == 0 ? [] : FindPackages( catalog, packageIds );
            var local = $"{set.AppPath}:AppIdentity:Local";
            AddPackages( monitor, set, catalog, packages, e =>
            {
                var tree = EditorTree.Parse( e.Code.ToString() );
                if( tree.Find( $"{local}:PartyClient:{name}" ) != null ) Throw.CKException( $"The App '{set.AppName}' already has the client '{name}'." );
                return WriteInOverlay( monitor, e, $"{local}:PartyClient:{name}", json )
                       && (httpEndpointJson == null
                           || tree.Find( $"{local}:HttpEndpoint" ) != null
                           || WriteInOverlay( monitor, e, $"{local}:HttpEndpoint", httpEndpointJson ));
            } );
            return null;
        } );
    }

    // Adds packages to an App in one edit of the central configuration (their exclusions and their entries of the
    // "Types" removed), of the App project (the PackageReferences of the new heads, the heads that they bring optimized
    // out) and of the Builder (its engines), with an optional other edit of the central configuration. False when nothing
    // changes.
    bool AddPackages( IActivityMonitor monitor,
                      EditorAppSet set,
                      Catalog.Catalog catalog,
                      IReadOnlyList<Catalog.PackageAnalysis> packages,
                      Func<SourceCodeEditor, bool>? centralEdit = null )
    {
        var excluded = new List<string>();
        var written = new List<string>();
        foreach( var package in packages )
        {
            var pExcluded = set.ExcludedPackages.Where( e => e.Equals( package.PackageId, StringComparison.OrdinalIgnoreCase ) ).ToList();
            var pWritten = set.WrittenPackages.Where( w => w.Equals( package.PackageId, StringComparison.OrdinalIgnoreCase ) ).ToList();
            var cutBy = EditorAppSets.CutBy( set, catalog, package );
            if( cutBy.Count > 0 )
            {
                Throw.CKException( $"'{package.PackageId}' is cut by the exclusion of {EditorAppSets.Names( cutBy )}: only what it excludes brings it. Include it again, or exclude its types instead of the package." );
            }
            if( pExcluded.Count == 0 && pWritten.Count == 0 && !package.IsModel )
            {
                Throw.CKException( $"The package '{package.PackageId}' is not a Model: it brings no type to an App." );
            }
            excluded.AddRange( pExcluded );
            written.AddRange( pWritten );
        }
        var central = GetCentral();
        var centralText = excluded.Count == 0 && written.Count == 0 && centralEdit == null
                            ? central.Text
                            : Apply( monitor, central.Text, e =>
                            {
                                foreach( var x in excluded ) RemoveAppEntries( monitor, e, set.AppPath, "ExcludedTypes", $"*, {x}" );
                                foreach( var w in written ) RemoveAppEntries( monitor, e, set.AppPath, "Types", $"*, {w}" );
                                return centralEdit == null || centralEdit( e );
                            } );
        var dependencies = EditorAppSets.CatalogDependencies( catalog );
        var newHeads = NewHeads( set, packages, dependencies );
        Document? project = null;
        string? projectText = null;
        if( newHeads.Count > 0 )
        {
            if( set.ProjectFile == null ) Throw.CKException( $"The project of the App '{set.AppName}' is not found: its PackageReference can't be added." );
            project = GetProjectDocument( set.ProjectFile );
            projectText = project.Text;
            foreach( var h in newHeads )
            {
                projectText = ProjectFileEditor.AddPackageReference( monitor, projectText, h.PackageId, h.Version );
                foreach( var brought in BroughtHeads( set, h, dependencies ) )
                {
                    projectText = ProjectFileEditor.RemovePackageReference( monitor, projectText, brought ) ?? projectText;
                }
            }
        }
        // The engines of the Builder follow the packages of the Apps (P6, L10').
        var (builder, builderText) = projectText == null
                                        ? (null, null)
                                        : SyncBuilderEngines( monitor, set, catalog, set.References.Concat( newHeads.Select( h => h.PackageId ) ) );
        return Commit( central, centralText, project, projectText, builder, builderText );
    }

    // Adds a package to an App in a deployment ("Deployment:Apps:$Name:Packages"): nothing when its set has it already.
    void AddDeploymentPackage( IActivityMonitor monitor, Document deployment, string path, string packageId )
    {
        var (set, package, catalog) = GetAppPackage( monitor, path, packageId, deployment.Name );
        var cutBy = EditorAppSets.CutBy( set, catalog, package );
        if( cutBy.Count > 0 )
        {
            Throw.CKException( $"'{package.PackageId}' is cut by the exclusion of {EditorAppSets.Names( cutBy )}: only what it excludes brings it. Include it again, or exclude its types instead of the package." );
        }
        if( set.References.Contains( package.PackageId, StringComparer.OrdinalIgnoreCase ) )
        {
            monitor.Info( $"The App '{set.AppName}' already has the package '{package.PackageId}' in the deployment '{deployment.Name}'." );
            return;
        }
        if( !package.IsModel )
        {
            Throw.CKException( $"The package '{package.PackageId}' is not a Model: it brings no type to an App." );
        }
        var arrayPath = $"{CentralDeployment.SettingsKey}:Apps:{set.AppName}:Packages";
        var json = System.Text.Json.JsonSerializer.Serialize( package.PackageId );
        var newText = Apply( monitor, deployment.Text, e =>
        {
            var own = e.Code.FindJsonProperty( arrayPath, _comparison );
            if( own?.Value is JsonArraySpan ) return e.AddJsonArrayItem( monitor, arrayPath, json, _comparison );
            if( own != null ) Throw.CKException( $"'{arrayPath}' of the deployment '{deployment.Name}' is not an array." );
            var all = set.DeploymentPackages.Select( p => System.Text.Json.JsonSerializer.Serialize( p ) ).Append( json );
            return WriteInOverlay( monitor, e, arrayPath, $"[ {string.Join( ", ", all )} ]" );
        } );
        _undo.Add( new UndoEntry( [(deployment.Name, deployment.Text)], deployment.Name ) );
        _redo.Clear();
        deployment.Text = newText;
    }

    /// <summary>
    /// Removes a head of an App: the <c>PackageReference</c> of its App project. What only it brings leaves the set
    /// (<see cref="GetAppPackageImpactAsync"/> tells it before). A redundant head (another head brings it) is optimized
    /// out: the set is the same. The engines that the Apps of the AppContext don't require anymore leave its Builder (L10'), and the exclusions of a
    /// removed head that nothing else brought leave the <c>"ExcludedTypes"</c>, in the same edit.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The view of the returned state.</param>
    /// <param name="path">The path of the App or of a property in it.</param>
    /// <param name="packageId">The package identifier: a <c>PackageReference</c> of the App project.</param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> RemoveAppPackageAsync( IActivityMonitor monitor, string? view, string path, string packageId )
    {
        return RunAsync( monitor, view, () =>
        {
            var (set, catalog) = GetAppSet( monitor, path );
            var head = FindHead( set, packageId );
            var project = GetProjectDocument( set.ProjectFile! );
            var projectText = ProjectFileEditor.RemovePackageReference( monitor, project.Text, head )
                              ?? Throw.CKException<string>( $"The project '{project.FilePath}' has no PackageReference '{head}'." );
            var (builder, builderText) = SyncBuilderEngines( monitor, set, catalog, RemainingReferences( set, head ) );
            // The exclusions of a removed head that nothing else brings match nothing anymore: they go with it.
            var dead = set.ExcludedPackages.Where( p => set.FindRootHead( p ) is { } h && h.Equals( head, StringComparison.OrdinalIgnoreCase ) )
                                           .ToList();
            var central = GetCentral();
            var centralText = dead.Count == 0
                                ? central.Text
                                : Apply( monitor, central.Text, e =>
                                {
                                    foreach( var p in dead ) RemoveAppEntries( monitor, e, set.AppPath, "ExcludedTypes", $"*, {p}" );
                                    return true;
                                } );
            Commit( central, centralText, project, projectText, builder, builderText );
            return view;
        } );
    }

    // The references of an App without a head: its other heads and what its local heads bring.
    static IEnumerable<string> RemainingReferences( EditorAppSet set, string removedHead )
        => set.Heads.Where( h => !h.Equals( removedHead, StringComparison.OrdinalIgnoreCase ) )
                    .Concat( set.BroughtBy.Where( kv => kv.Value.Any( b => set.LocalHeads.Contains( b, StringComparer.OrdinalIgnoreCase ) ) )
                                          .Select( kv => kv.Key ) );

    // The head of an App (a PackageReference of its App project): an error that says what the package is otherwise.
    internal static string FindHead( EditorAppSet set, string packageId )
    {
        var head = set.Heads.FirstOrDefault( h => h.Equals( packageId, StringComparison.OrdinalIgnoreCase ) );
        if( head != null && set.ProjectFile != null ) return head;
        if( set.BroughtBy.TryGetValue( packageId, out var by ) )
        {
            Throw.CKException( $"'{packageId}' is brought by {EditorAppSets.Names( by )}: it is not a PackageReference of the project of the App '{set.AppName}' (exclude it, or remove the heads that bring it)." );
        }
        return Throw.CKException<string>( $"'{packageId}' is not a PackageReference of the project of the App '{set.AppName}'." );
    }

    /// <summary>
    /// Adds a single type to the <c>"Types"</c> of an App (Q6): its assembly qualified name only. A package is not a
    /// type (its <c>PackageReference</c> is added with <see cref="AddAppPackageAsync"/>), and the kind of an external type
    /// is declared by an adapter package, never here.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The view of the returned state.</param>
    /// <param name="path">The path of the App or of a property in it.</param>
    /// <param name="typeName">The assembly qualified name: <c>"Namespace.Type, Assembly"</c>.</param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> AddAppTypeAsync( IActivityMonitor monitor, string? view, string path, string typeName )
    {
        return RunAsync( monitor, view, () =>
        {
            var (set, _) = GetAppSet( monitor, path );
            var entry = CheckTypeEntry( typeName );
            var central = GetCentral();
            if( set.WrittenTypes.Contains( entry, StringComparer.Ordinal ) )
            {
                monitor.Info( $"'{entry}' is already in the \"Types\" of the App '{set.AppName}'." );
                return view;
            }
            Commit( central, Apply( monitor, central.Text, e => AddAppEntry( monitor, e, set.AppPath, "Types", entry ) ), null, null );
            return view;
        } );
    }

    // A single type entry of the "Types": "Namespace.Type, Assembly" (trimmed).
    internal static string CheckTypeEntry( string typeName )
    {
        if( !TypeNamePattern.TryGetPackageName( typeName, out var assembly, out var error ) ) Throw.CKException( error );
        if( assembly != null )
        {
            Throw.CKException( $"'{typeName.Trim()}' is a package: its PackageReference is added to the App project (\"Add a package...\")." );
        }
        var comma = typeName.IndexOf( ',' );
        if( comma <= 0 || typeName[(comma + 1)..].Trim().Length == 0 || typeName[..comma].Trim().Length == 0 )
        {
            Throw.CKException( $"'{typeName.Trim()}' is not an assembly qualified name: a type is \"Namespace.Type, Assembly\"." );
        }
        return $"{typeName[..comma].Trim()}, {typeName[(comma + 1)..].Trim()}";
    }

    /// <summary>
    /// Gets the names that <see cref="AddAppTypeAsync"/> suggests: the public types of the assemblies of the catalog
    /// packages that the App references (every role), by the worker of the catalog, without the ones of its <c>"Types"</c>.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="path">The path of the App or of a property in it.</param>
    /// <returns>The assembly qualified names.</returns>
    public async Task<IReadOnlyList<string>> GetAppTypeCandidatesAsync( IActivityMonitor monitor, string path )
    {
        await _lock.WaitAsync().ConfigureAwait( false );
        try
        {
            var (set, _) = GetAppSet( monitor, path );
            var (_, world, version) = GetCatalog( monitor, EditorTree.Parse( GetCentral().Text ) );
            var opened = _catalogs.TryGetOpened( world!, version! ) ?? Throw.CKException<ConfiguratorCatalogService.OpenedCatalog>( "The catalog of the solution is not opened." );
            var server = await opened.GetServerAsync( monitor ).ConfigureAwait( false )
                         ?? Throw.CKException<Catalog.CatalogWorkerServer>( "The worker of the catalog can't be started (see the logs)." );
            var types = await server.GetPublicTypesAsync( monitor, set.References ).ConfigureAwait( false )
                        ?? Throw.CKException<IReadOnlyList<string>>( "The worker failed to list the public types (see the logs)." );
            var written = new HashSet<string>( set.WrittenTypes, StringComparer.Ordinal );
            return types.Where( t => !written.Contains( t ) ).ToList();
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Gets what the frontier editor offers for the frontiers of an App: its named frontiers (the entries of the
    /// dictionaries of frontiers that the App reads: <see cref="ConfigurationChecker.NamedFrontiers"/>) and the commands of
    /// the catalog packages of its set, without the excluded packages and types.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="path">The path of the App or of a property in it.</param>
    /// <returns>The named frontiers (ordered by name, with their entries) and the commands (ordered by name).</returns>
    public async Task<(IReadOnlyList<EditorNamedFrontier> NamedFrontiers, IReadOnlyList<EditorFrontierCommand> Commands)> GetFrontierCandidatesAsync( IActivityMonitor monitor, string path )
    {
        await _lock.WaitAsync().ConfigureAwait( false );
        try
        {
            var (set, catalog) = GetAppSet( monitor, path );
            // The named frontiers are found by their model, as the checker types the document.
            var nodes = EditorAppSets.AddImplicit( ReadNodes( GetCentral().Text ), _appSets.Current, catalog );
            var named = ConfigurationChecker.NamedFrontiers( nodes, catalog, EditorAppSets.ImplicitFeatures( nodes, _appSets.Current, catalog ), set.AppPath );
            return (named, GetFrontierCommands( set, catalog ));
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Gets all the Poco types of a frontier, as the CKonf plugins compiled it at the last edit
    /// (<see cref="EditorPluginReports.GetFrontierTypes"/>).
    /// </summary>
    /// <param name="path">The path of the frontier.</param>
    /// <returns>The types, empty when the plugins don't report on the section.</returns>
    public async Task<IReadOnlyList<Catalog.ReportPreview>> GetFrontierTypesAsync( string path )
    {
        await _lock.WaitAsync().ConfigureAwait( false );
        try
        {
            return _pluginReports.GetFrontierTypes( path );
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Gets what the <c>"Types"</c> of a client offers in "Add..." (DS4): the types of the catalog packages of the set of
    /// an App that are in a space, without the excluded packages and types, with the client features whose space covers them.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="path">The path of the App or of a property in it.</param>
    /// <returns>The types, ordered by their least feature, then by name.</returns>
    public async Task<IReadOnlyList<EditorClientType>> GetClientTypeCandidatesAsync( IActivityMonitor monitor, string path )
    {
        await _lock.WaitAsync().ConfigureAwait( false );
        try
        {
            var (set, catalog) = GetAppSet( monitor, path );
            return GetClientTypes( set, catalog );
        }
        finally
        {
            _lock.Release();
        }
    }

    // The types in a space of the catalog packages of the set of an App (an excluded package, "*, Assembly", or type
    // leaves) that a client feature covers (all their spaces are in its space), with these features: the least first.
    // An assembly that has such types is offered as "*, Assembly" (P6: the types of the assembly in the spaces of the
    // client's features), with the features that cover one of them.
    internal static IReadOnlyList<EditorClientType> GetClientTypes( EditorAppSet set, Catalog.Catalog catalog )
    {
        var references = new HashSet<string>( set.References, StringComparer.OrdinalIgnoreCase );
        var excluded = new HashSet<string>( set.ExcludedPackages.Concat( set.ExcludedTypes ).Select( e => e.Replace( " ", "" ) ), StringComparer.Ordinal );
        var order = catalog.SpaceFeatures.Select( f => f.Name ).ToList();
        var result = new List<EditorClientType>();
        foreach( var p in catalog.Packages )
        {
            if( p.Assembly is not { } a || !references.Contains( p.PackageId ) || excluded.Contains( $"*,{a.Name}" ) ) continue;
            var features = new HashSet<string>( StringComparer.Ordinal );
            foreach( var t in a.Types )
            {
                // A client feature is declared by its key (DS7).
                if( t.Spaces.Count == 0 || t.Configurable?.Kind == "PartyClientFeature" ) continue;
                var typeName = $"{t.FullName}, {a.Name}";
                if( excluded.Contains( typeName.Replace( " ", "" ) ) ) continue;
                var covering = catalog.GetCoveringFeatures( t );
                if( covering.Count == 0 ) continue;
                result.Add( new EditorClientType( t.CSharpName, typeName, covering ) );
                features.UnionWith( covering );
            }
            if( features.Count > 0 )
            {
                var glob = $"*, {a.Name}";
                result.Add( new EditorClientType( glob, glob, features.OrderBy( order.IndexOf ).ToList() ) );
            }
        }
        // By their least feature (the features of a smaller space first), the assemblies first, then by name.
        return result.OrderBy( t => order.IndexOf( t.Features[0] ) )
                     .ThenBy( t => t.Name.StartsWith( '*' ) ? 0 : 1 )
                     .ThenBy( t => t.Name, StringComparer.Ordinal )
                     .ToList();
    }

    // The commands of the catalog packages of the set of an App (an excluded package, "*, Assembly", or type leaves).
    internal static IReadOnlyList<EditorFrontierCommand> GetFrontierCommands( EditorAppSet set, Catalog.Catalog catalog )
    {
        var references = new HashSet<string>( set.References, StringComparer.OrdinalIgnoreCase );
        var excluded = new HashSet<string>( set.ExcludedPackages.Concat( set.ExcludedTypes ).Select( e => e.Replace( " ", "" ) ), StringComparer.Ordinal );
        return catalog.Commands.Values
                      .Where( c => references.Contains( c.Primary.Package.PackageId ) && c.Primary.Package.Assembly != null )
                      .Select( c =>
                      {
                          var assembly = c.Primary.Package.Assembly!.Name;
                          return new EditorFrontierCommand( c.Name, $"{c.Primary.Type.FullName}, {assembly}", assembly, c.Exposure, c.Primary.Type.Summary );
                      } )
                      .Where( c => !excluded.Contains( $"*,{c.Assembly}" ) && !excluded.Contains( c.TypeName.Replace( " ", "" ) ) )
                      .OrderBy( c => c.Name, StringComparer.Ordinal )
                      .ToList();
    }

    /// <summary>
    /// Removes an entry of the <c>"Types"</c> of an App: a single type, or a package written there (an error).
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The view of the returned state.</param>
    /// <param name="path">The path of the App or of a property in it.</param>
    /// <param name="entry">The entry: a type name or <c>"*, Assembly"</c>.</param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> RemoveAppTypeAsync( IActivityMonitor monitor, string? view, string path, string entry )
    {
        return RunAsync( monitor, view, () =>
        {
            var (set, _) = GetAppSet( monitor, path );
            var central = GetCentral();
            var centralText = Apply( monitor, central.Text, e =>
            {
                if( RemoveAppEntries( monitor, e, set.AppPath, "Types", entry ) == 0 )
                {
                    Throw.CKException( $"'{entry}' is not in the \"Types\" of the App '{set.AppName}'." );
                }
                return true;
            } );
            Commit( central, centralText, null, null );
            return view;
        } );
    }

    /// <summary>
    /// Removes an entry of a list of type names in the central configuration (the <c>"Types"</c> or
    /// <c>"ExcludedTypes"</c> of a client): the fix <see cref="EditorProblemData.RemoveEntryFix"/>.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The view of the returned state.</param>
    /// <param name="path">The path of the list.</param>
    /// <param name="entry">The entry: a type name or <c>"*, Assembly"</c>.</param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> RemoveEntryAsync( IActivityMonitor monitor, string? view, string path, string entry )
    {
        return RunAsync( monitor, view, () =>
        {
            int sep = path.LastIndexOf( ':' );
            if( sep <= 0 ) Throw.CKException( $"'{path}' is not the path of a list of types." );
            var central = GetCentral();
            var centralText = Apply( monitor, central.Text, e =>
            {
                if( RemoveAppEntries( monitor, e, path[..sep], path[(sep + 1)..], entry ) == 0 )
                {
                    Throw.CKException( $"'{entry}' is not in \"{path}\"." );
                }
                return true;
            } );
            Commit( central, centralText, null, null );
            return view;
        } );
    }

    /// <summary>
    /// Excludes a package (<c>"*, Assembly"</c>) or a single type from an App: an entry of its <c>"ExcludedTypes"</c>.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The view of the returned state.</param>
    /// <param name="path">The path of the App or of a property in it.</param>
    /// <param name="entry">The entry: <c>"*, Assembly"</c> or a type name.</param>
    /// <param name="requirers">
    /// The types that require what the entry excludes, excluded with it in the same edit
    /// (<see cref="EditorExclusionImpact.Requirers"/>).
    /// </param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> ExcludeAppPackageAsync( IActivityMonitor monitor, string? view, string path, string entry, IReadOnlyList<string>? requirers = null )
    {
        return RunAsync( monitor, view, () =>
        {
            var (set, catalog) = GetAppSet( monitor, path );
            // The entry, then the single types that require what it excludes (Q2: "Exclude with what requires it").
            var entries = new List<string>();
            foreach( var x in requirers == null ? [entry] : requirers.Prepend( entry ) )
            {
                var normalized = NormalizeExclusion( x );
                CheckNotRootHead( set, catalog, normalized );
                if( IsExcluded( set, normalized ) || entries.Contains( normalized, StringComparer.OrdinalIgnoreCase ) )
                {
                    monitor.Info( $"'{x}' is already excluded from the App '{set.AppName}'." );
                    continue;
                }
                entries.Add( normalized );
            }
            if( entries.Count == 0 ) return view;
            var central = GetCentral();
            Commit( central, Apply( monitor, central.Text, e => entries.All( x => AddAppEntry( monitor, e, set.AppPath, "ExcludedTypes", x ) ) ), null, null );
            return view;
        } );
    }

    // A head that nothing else brings is removed, never excluded (the engine warns on an excluded root).
    static void CheckNotRootHead( EditorAppSet set, Catalog.Catalog catalog, string normalized )
    {
        if( !normalized.StartsWith( "*,", StringComparison.Ordinal ) ) return;
        var package = normalized[2..].Trim();
        var head = set.FindRootHead( package );
        if( head == null ) return;
        Throw.CKException( set.LocalHeads.Contains( head, StringComparer.OrdinalIgnoreCase )
                            ? $"'{package}' is a local project that the project of the App '{set.AppName}' references: remove its ProjectReference rather than excluding it."
                            : $"'{head}' is a PackageReference of the project of the App '{set.AppName}' that nothing else brings: remove it rather than excluding it." );
    }

    // An entry of the "ExcludedTypes": "*, Assembly" or a type name.
    static string NormalizeExclusion( string entry )
    {
        if( !TypeNamePattern.TryGetPackageName( entry, out var assembly, out var error ) ) Throw.CKException( error );
        return assembly != null ? $"*, {assembly}" : entry.Trim();
    }

    static bool IsExcluded( EditorAppSet set, string normalized )
    {
        return normalized.StartsWith( "*,", StringComparison.Ordinal )
                ? set.ExcludedPackages.Contains( normalized[2..].Trim(), StringComparer.OrdinalIgnoreCase )
                : set.ExcludedTypes.Contains( normalized, StringComparer.Ordinal );
    }

    /// <summary>
    /// The maximal number of rounds of the worker to find what requires an exclusion (<see cref="GetExclusionImpactAsync"/>).
    /// </summary>
    public const int MaxRequirerRounds = 10;

    /// <summary>
    /// Computes what an exclusion takes out of the set of an App before doing it (Q2): the set with the exclusion, by the
    /// worker of the catalog. When it breaks requirements, the single types that require what it excludes are excluded
    /// too, round after round until nothing breaks (<see cref="MaxRequirerRounds"/> at most): the
    /// <see cref="EditorExclusionImpact.Requirers"/> of "Exclude with what requires it".
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="path">The path of the App or of a property in it.</param>
    /// <param name="entry">The entry: <c>"*, Assembly"</c> or a type name.</param>
    /// <returns>The impact.</returns>
    public async Task<EditorExclusionImpact> GetExclusionImpactAsync( IActivityMonitor monitor, string path, string entry )
    {
        await _lock.WaitAsync().ConfigureAwait( false );
        try
        {
            var (set, catalog) = GetAppSet( monitor, path );
            var normalized = NormalizeExclusion( entry );
            CheckNotRootHead( set, catalog, normalized );
            var (_, world, version) = GetCatalog( monitor, EditorTree.Parse( GetCentral().Text ) );
            var opened = _catalogs.TryGetOpened( world!, version! ) ?? Throw.CKException<ConfiguratorCatalogService.OpenedCatalog>( "The catalog of the solution is not opened." );
            if( IsExcluded( set, normalized ) ) return new EditorExclusionImpact( normalized, [], [], [$"'{normalized}' is already excluded."], [] );
            Catalog.AppSetRequest Request( IEnumerable<string> entries )
            {
                var packages = new List<string>( set.ExcludedPackages );
                var types = new List<string>( set.ExcludedTypes );
                foreach( var x in entries )
                {
                    if( x.StartsWith( "*,", StringComparison.Ordinal ) ) packages.Add( x[2..].Trim() );
                    else types.Add( x );
                }
                return new Catalog.AppSetRequest { References = set.References, ExcludedPackages = packages, ExcludedTypes = types };
            }
            var (result, error) = await EditorAppSets.ComputeAsync( monitor, opened, Request( [normalized] ) ).ConfigureAwait( false );
            if( result == null ) return new EditorExclusionImpact( normalized, [], [], [error!], null );
            var after = new HashSet<string>( result.Kept, StringComparer.OrdinalIgnoreCase );
            var leaving = (set.Result?.Kept ?? []).Where( k => !after.Contains( k ) ).ToList();
            var typesAfter = new HashSet<string>( EditorAppSets.ConfigurableTypesOf( catalog, result ), StringComparer.Ordinal );
            var leavingTypes = set.ConfigurableTypes.Where( t => !typesAfter.Contains( t ) ).ToList();
            var known = new HashSet<string>( (set.Result?.BrokenRequirements ?? []).Select( b => $"{b.Type}>{b.Target}" ), StringComparer.Ordinal );
            var broken = result.BrokenRequirements.Where( b => !known.Contains( $"{b.Type}>{b.Target}" ) ).ToList();
            var problems = broken.Select( b => $"'{b.Type}' requires '{b.Target}' ({b.Relation}) that '{b.ExcludedBy}' excludes." ).ToList();
            // "Exclude with what requires it": the requiring types, until nothing breaks.
            List<string>? requirers = [];
            for( int round = 0; broken.Count > 0; ++round )
            {
                if( round == MaxRequirerRounds ) { requirers = null; break; }
                foreach( var b in broken )
                {
                    if( catalog.FindType( b.Type ) is not { } found ) { requirers = null; break; }
                    var x = $"{b.Type}, {found.Assembly.Name}";
                    if( !requirers.Contains( x, StringComparer.Ordinal ) ) requirers.Add( x );
                }
                if( requirers == null ) break;
                var (next, nextError) = await EditorAppSets.ComputeAsync( monitor, opened, Request( requirers.Prepend( normalized ) ) ).ConfigureAwait( false );
                if( next == null ) { problems.Add( nextError! ); requirers = null; break; }
                broken = next.BrokenRequirements.Where( b => !known.Contains( $"{b.Type}>{b.Target}" ) ).ToList();
            }
            return new EditorExclusionImpact( normalized, leaving, leavingTypes, problems, requirers );
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Includes again an excluded package (<c>"*, Assembly"</c>) or single type: removes its entry from the
    /// <c>"ExcludedTypes"</c> of the App.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The view of the returned state.</param>
    /// <param name="path">The path of the App or of a property in it.</param>
    /// <param name="entry">The entry: <c>"*, Assembly"</c> or a type name.</param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> IncludeAgainAsync( IActivityMonitor monitor, string? view, string path, string entry )
    {
        return RunAsync( monitor, view, () =>
        {
            var (set, _) = GetAppSet( monitor, path );
            var central = GetCentral();
            var centralText = Apply( monitor, central.Text, e =>
            {
                if( RemoveAppEntries( monitor, e, set.AppPath, "ExcludedTypes", entry ) == 0 )
                {
                    Throw.CKException( $"'{entry}' is not in the \"ExcludedTypes\" of the App '{set.AppName}'." );
                }
                return true;
            } );
            Commit( central, centralText, null, null );
            return view;
        } );
    }

    /// <summary>
    /// Gets the packages of the catalog that can be added to an App (C5): the Model packages that are not in its set
    /// (but CK.AppHost, <see cref="EditorAppSets.IsHostOnly"/>), ranked: the packages of a configurable singleton or real object first ("Aspect"), then the ones whose
    /// requirements are in the set and open them ("Satisfied"), in the set but not all of them open it ("Unopened"),
    /// partly in the set ("PartlySatisfied"), the others ("Other"). The requirements of a package are the first Model
    /// packages of the catalog that its dependencies reach, through the other ones
    /// (<see cref="EditorAppSets.ModelRequirements"/>: the infrastructure packages are ignored, what they bring is not).
    /// A package of the set opens the packages that require it (J1): by its presence, or, when it brings features (party
    /// features, client features), once one of them is declared in the App (<see cref="EditorAppSets.ClosedPackages"/>).
    /// In a rank, the packages that the App references come first.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="path">The path of the App or of a property in it.</param>
    /// <returns>The ranked candidates.</returns>
    public async Task<IReadOnlyList<EditorAppCandidate>> GetAppPackageCandidatesAsync( IActivityMonitor monitor, string path )
    {
        await _lock.WaitAsync().ConfigureAwait( false );
        try
        {
            var (set, catalog) = GetAppSet( monitor, path );
            // Without the computed set: the Models of the references but the excluded packages.
            var kept = EditorAppSets.InSet( set, catalog );
            var byId = catalog.Packages.ToDictionary( p => p.PackageId, StringComparer.OrdinalIgnoreCase );
            var closed = EditorAppSets.ClosedPackages( set.AppPath, catalog, kept, GetViewNodes( monitor, GetCentral() ), _comparison );
            var result = new List<EditorAppCandidate>();
            foreach( var p in catalog.Packages )
            {
                if( !p.IsModel || kept.Contains( p.PackageId ) || EditorAppSets.IsHostOnly( p.PackageId ) ) continue;
                // A local project of the App is its code: a PackageReference of the same name would duplicate it.
                if( set.LocalProjects.Contains( p.PackageId, StringComparer.OrdinalIgnoreCase ) ) continue;
                var requirements = EditorAppSets.ModelRequirements( p, byId );
                var missing = requirements.Where( r => !kept.Contains( r ) ).ToList();
                var closedBy = requirements.Where( closed.ContainsKey ).Select( r => new EditorClosedRequirement( r, closed[r] ) ).ToList();
                var types = p.Types;
                string rank = types.Any( t => t.Singleton != null || t.RealObject != null )
                                ? "Aspect"
                                : missing.Count == 0
                                    ? (closedBy.Count == 0 ? "Satisfied" : "Unopened")
                                    : missing.Count < requirements.Count ? "PartlySatisfied" : "Other";
                result.Add( new EditorAppCandidate( p.PackageId,
                                                    p.Version,
                                                    p.Description,
                                                    rank,
                                                    set.References.Contains( p.PackageId, StringComparer.OrdinalIgnoreCase ),
                                                    types.Where( t => t.Configurable != null ).Select( t => t.Configurable!.Name ).Distinct().Order( StringComparer.Ordinal ).ToList(),
                                                    missing,
                                                    EditorAppSets.CutBy( set, catalog, p ) )
                {
                    Requirements = requirements,
                    ClosedBy = closedBy
                } );
            }
            string[] ranks = ["Aspect", "Satisfied", "Unopened", "PartlySatisfied", "Other"];
            return result.OrderBy( c => Array.IndexOf( ranks, c.Rank ) )
                         .ThenBy( c => c.IsReferenced ? 0 : 1 )
                         .ThenBy( c => c.PackageId, StringComparer.OrdinalIgnoreCase )
                         .ToList();
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Computes what adding a package to an App brings (C6), or what removing a head takes away, before doing it: the
    /// set of the App with (or without) the package, by the worker of the catalog, compared to its current one.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="path">The path of the App or of a property in it.</param>
    /// <param name="packageId">The package identifier (a removed head can be out of the catalog).</param>
    /// <param name="removal">True for the removal of a head (<see cref="RemoveAppPackageAsync"/>).</param>
    /// <returns>The impact.</returns>
    public async Task<EditorAppPackageImpact> GetAppPackageImpactAsync( IActivityMonitor monitor, string path, string packageId, bool removal = false )
    {
        await _lock.WaitAsync().ConfigureAwait( false );
        try
        {
            // A removal needs no package of the catalog: a head can be out of it.
            var (set, catalog) = GetAppSet( monitor, path );
            var package = removal ? FindPackage( catalog, packageId ) : GetAddablePackage( catalog, packageId );
            var id = package?.PackageId ?? packageId;
            var (_, world, version) = GetCatalog( monitor, EditorTree.Parse( GetCentral().Text ) );
            var opened = _catalogs.TryGetOpened( world!, version! ) ?? Throw.CKException<ConfiguratorCatalogService.OpenedCatalog>( "The catalog of the solution is not opened." );
            if( !removal ) return await ComputeAddImpactAsync( monitor, set, catalog, opened, [package!] ).ConfigureAwait( false );
            var dependencies = EditorAppSets.CatalogDependencies( catalog );
            var request = new Catalog.AppSetRequest
            {
                References = EditorAppSets.CloseReferences( RemainingReferences( set, FindHead( set, id ) ), dependencies ),
                ExcludedPackages = set.ExcludedPackages,
                ExcludedTypes = set.ExcludedTypes
            };
            var (result, error) = await EditorAppSets.ComputeAsync( monitor, opened, request ).ConfigureAwait( false );
            if( result == null ) return new EditorAppPackageImpact( id, false, [], [], [], [], [error!], [], [], [] );
            var before = new HashSet<string>( set.Result?.Kept ?? [], StringComparer.OrdinalIgnoreCase );
            var after = new HashSet<string>( result.Kept, StringComparer.OrdinalIgnoreCase );
            var added = result.Kept.Where( k => !before.Contains( k ) ).ToList();
            var leaving = (set.Result?.Kept ?? []).Where( k => !after.Contains( k ) ).ToList();
            var optOut = EditorAppSets.OptOutTypes( catalog, added );
            var known = new HashSet<string>( (set.Result?.BrokenRequirements ?? []).Select( b => $"{b.Type}>{b.Target}" ), StringComparer.Ordinal );
            var problems = result.BrokenRequirements.Where( b => !known.Contains( $"{b.Type}>{b.Target}" ) )
                                 .Select( b => $"'{b.Type}' requires '{b.Target}' ({b.Relation}) that '{b.ExcludedBy}' excludes." )
                                 .ToList();
            return new EditorAppPackageImpact( id, false, [], added, leaving, optOut, problems, [], [], [] );
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Computes what adding several packages to an App brings, before doing it (J5, <see cref="AddAppPackagesAsync"/>): the
    /// ones that no other of them brings become heads (<see cref="EditorAppPackageImpact.NewHeads"/>), the others come with
    /// them.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="path">The path of the App or of a property in it.</param>
    /// <param name="packageIds">The package identifiers.</param>
    /// <returns>The impact.</returns>
    public async Task<EditorAppPackageImpact> GetAppPackagesImpactAsync( IActivityMonitor monitor, string path, IReadOnlyList<string> packageIds )
    {
        await _lock.WaitAsync().ConfigureAwait( false );
        try
        {
            var (set, catalog) = GetAppSet( monitor, path );
            var packages = FindPackages( catalog, packageIds );
            var (_, world, version) = GetCatalog( monitor, EditorTree.Parse( GetCentral().Text ) );
            var opened = _catalogs.TryGetOpened( world!, version! ) ?? Throw.CKException<ConfiguratorCatalogService.OpenedCatalog>( "The catalog of the solution is not opened." );
            return await ComputeAddImpactAsync( monitor, set, catalog, opened, packages ).ConfigureAwait( false );
        }
        finally
        {
            _lock.Release();
        }
    }

    // What adding packages to an App brings: the ones that no other of them brings become heads (their PackageReference),
    // with the heads that they bring optimized out; their exclusions are removed.
    async Task<EditorAppPackageImpact> ComputeAddImpactAsync( IActivityMonitor monitor,
                                                              EditorAppSet set,
                                                              Catalog.Catalog catalog,
                                                              ConfiguratorCatalogService.OpenedCatalog opened,
                                                              IReadOnlyList<Catalog.PackageAnalysis> packages )
    {
        var id = string.Join( ", ", packages.Select( p => p.PackageId ) );
        var dependencies = EditorAppSets.CatalogDependencies( catalog );
        var newHeads = NewHeads( set, packages, dependencies );
        var optimizedOut = newHeads.SelectMany( h => BroughtHeads( set, h, dependencies ) ).Distinct( StringComparer.OrdinalIgnoreCase ).ToList();
        var ids = packages.Select( p => p.PackageId ).ToList();
        var request = new Catalog.AppSetRequest
        {
            References = newHeads.Count > 0
                            ? EditorAppSets.CloseReferences( set.References.Concat( newHeads.Select( h => h.PackageId ) ), dependencies )
                            : set.References,
            ExcludedPackages = set.ExcludedPackages.Where( e => !ids.Contains( e, StringComparer.OrdinalIgnoreCase ) ).ToList(),
            ExcludedTypes = set.ExcludedTypes
        };
        var heads = newHeads.Select( h => h.PackageId ).ToList();
        var (result, error) = await EditorAppSets.ComputeAsync( monitor, opened, request ).ConfigureAwait( false );
        if( result == null ) return new EditorAppPackageImpact( id, heads.Count > 0, optimizedOut, [], [], [], [error!], [], [], heads );
        var before = new HashSet<string>( set.Result?.Kept ?? [], StringComparer.OrdinalIgnoreCase );
        var after = new HashSet<string>( result.Kept, StringComparer.OrdinalIgnoreCase );
        var added = result.Kept.Where( k => !before.Contains( k ) ).ToList();
        var leaving = (set.Result?.Kept ?? []).Where( k => !after.Contains( k ) ).ToList();
        var optOut = EditorAppSets.OptOutTypes( catalog, added );
        var known = new HashSet<string>( (set.Result?.BrokenRequirements ?? []).Select( b => $"{b.Type}>{b.Target}" ), StringComparer.Ordinal );
        var problems = result.BrokenRequirements.Where( b => !known.Contains( $"{b.Type}>{b.Target}" ) )
                             .Select( b => $"'{b.Type}' requires '{b.Target}' ({b.Relation}) that '{b.ExcludedBy}' excludes." )
                             .ToList();
        // Q4: what the new assemblies make available to declare (the opt-in configurable types: features, options,
        // singletons; a real object belongs to the AppContext), and the other Apps that already have the packages.
        var optIn = EditorAppSets.OptInTypes( catalog, added );
        var otherApps = packages.SelectMany( p => EditorAppSets.OtherAppsWith( _appSets.Current, set, p ) ).Distinct().ToList();
        return new EditorAppPackageImpact( id, heads.Count > 0, optimizedOut, added, leaving, optOut, problems, optIn, otherApps, heads );
    }

    // The packages that become heads of an App: the ones that no other of them brings (J5), and that the App doesn't
    // reference yet.
    internal static List<Catalog.PackageAnalysis> NewHeads( EditorAppSet set,
                                                            IReadOnlyList<Catalog.PackageAnalysis> packages,
                                                            IReadOnlyDictionary<string, IReadOnlyList<string>> dependencies )
    {
        return packages.Where( p => !set.References.Contains( p.PackageId, StringComparer.OrdinalIgnoreCase )
                                    && !packages.Any( o => o != p
                                                           && EditorAppSets.CloseReferences( [o.PackageId], dependencies )
                                                                           .Contains( p.PackageId, StringComparer.OrdinalIgnoreCase ) ) )
                       .ToList();
    }

    // The packages of the catalog of identifiers (once each): an unknown one is an error.
    static List<Catalog.PackageAnalysis> FindPackages( Catalog.Catalog catalog, IReadOnlyList<string> packageIds )
    {
        var packages = packageIds.Select( id => GetAddablePackage( catalog, id ) )
                                 .DistinctBy( p => p.PackageId, StringComparer.OrdinalIgnoreCase )
                                 .ToList();
        if( packages.Count == 0 ) Throw.CKException( "No package to add." );
        return packages;
    }

    /// <summary>
    /// Gets the items of a level (S18): the configurable types of its kind in the set of its App (all of
    /// them when the set is not computed) or excluded from it, with their state there and where it comes from. What the
    /// level inherits is found in its levels (<see cref="EditorLevels"/>: its "Defaults" above, the central
    /// "Defaults:App"), as the run time finds it.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="view">The view: null for the central configuration, or the name of a deployment (its merged configuration).</param>
    /// <param name="path">The path of the level (a party, a "Defaults", a client, a feature).</param>
    /// <param name="levelKind">"Features", "ClientFeatures", "Options" or "ClientOptions".</param>
    /// <param name="ownerTypeName">For the options of a feature, the full name of the type of the feature.</param>
    /// <returns>The items.</returns>
    public async Task<IReadOnlyList<EditorLevelItem>> GetLevelItemsAsync( IActivityMonitor monitor, string? view, string path, string levelKind, string? ownerTypeName )
    {
        await _lock.WaitAsync().ConfigureAwait( false );
        try
        {
            CheckOpened();
            var typeKind = EditorLevelItems.TypeKindOf( levelKind )
                           ?? Throw.CKException<string>( $"Invalid level kind '{levelKind}': \"Features\", \"ClientFeatures\", \"Options\" or \"ClientOptions\" is expected." );
            var d = FindDocument( view ) ?? Throw.CKException<Document>( $"The deployment '{view}' doesn't exist." );
            var centralTree = EditorTree.Parse( GetCentral().Text );
            var (opened, world, version) = GetCatalog( monitor, centralTree );
            var catalog = opened ?? Throw.CKException<Catalog.Catalog>( "The catalog of the solution is not opened: the items of a level are its types." );
            var (nodes, _) = CreateView( d, centralTree, catalog, world, version );
            var set = _appSets.For( d.Name ).Where( s => path.Equals( s.AppPath, _comparison ) || path.StartsWith( s.AppPath + ":", _comparison ) )
                                            .MaxBy( s => s.AppPath.Length );
            return EditorLevelItems.Compute( nodes, catalog, set, path, typeKind, ownerTypeName );
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Gets what plugging or unplugging an item of a level changes (<see cref="EditorPlugImpact"/>): the edits (that
    /// <see cref="SetValuesAsync"/> applies in one undo step) and, when plugging, the requirements that remain to be chosen.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="view">The view: null for the central configuration, or the name of a deployment.</param>
    /// <param name="path">The path of the level of the item (a party, a client, a feature).</param>
    /// <param name="levelKind">"Features", "ClientFeatures", "Options" or "ClientOptions".</param>
    /// <param name="ownerTypeName">For the options of a feature, the full name of the type of the feature.</param>
    /// <param name="typeName">The full name of the type of the item.</param>
    /// <param name="plug">True to plug the item, false to unplug it.</param>
    /// <param name="chosen">The full names of the items chosen for the requirements to choose.</param>
    /// <returns>The impact.</returns>
    public async Task<EditorPlugImpactData> GetPlugImpactAsync( IActivityMonitor monitor, string? view,
                                                                string path,
                                                                string levelKind,
                                                                string? ownerTypeName,
                                                                string typeName,
                                                                bool plug,
                                                                IReadOnlyCollection<string> chosen )
    {
        await _lock.WaitAsync().ConfigureAwait( false );
        try
        {
            CheckOpened();
            var typeKind = EditorLevelItems.TypeKindOf( levelKind )
                           ?? Throw.CKException<string>( $"Invalid level kind '{levelKind}': \"Features\", \"ClientFeatures\", \"Options\" or \"ClientOptions\" is expected." );
            var d = FindDocument( view ) ?? Throw.CKException<Document>( $"The deployment '{view}' doesn't exist." );
            var centralTree = EditorTree.Parse( GetCentral().Text );
            var (opened, world, version) = GetCatalog( monitor, centralTree );
            var catalog = opened ?? Throw.CKException<Catalog.Catalog>( "The catalog of the solution is not opened: the items of a level are its types." );
            var (nodes, _) = CreateView( d, centralTree, catalog, world, version );
            var set = _appSets.For( d.Name ).Where( s => path.Equals( s.AppPath, _comparison ) || path.StartsWith( s.AppPath + ":", _comparison ) )
                                            .MaxBy( s => s.AppPath.Length );
            return EditorPlugImpact.Compute( nodes, catalog, set, path, typeKind, ownerTypeName, typeName, plug, chosen );
        }
        finally
        {
            _lock.Release();
        }
    }

    // The set of the App of a path (the App or a property in it) and the catalog: the central one, or the one of a
    // deployment.
    (EditorAppSet Set, Catalog.Catalog Catalog) GetAppSet( IActivityMonitor monitor, string path, string? deployment = null )
    {
        CheckOpened();
        var catalog = GetCatalog( monitor, EditorTree.Parse( GetCentral().Text ) ).Catalog
                      ?? Throw.CKException<Catalog.Catalog>( "The catalog of the solution is not opened: the packages of an App are edited with it." );
        var set = _appSets.For( deployment ).Where( s => path.Equals( s.AppPath, _comparison ) || path.StartsWith( s.AppPath + ":", _comparison ) )
                                  .MaxBy( s => s.AppPath.Length )
                  ?? Throw.CKException<EditorAppSet>( $"'{path}' is not in an App." );
        return (set, catalog);
    }

    (EditorAppSet Set, Catalog.PackageAnalysis Package, Catalog.Catalog Catalog) GetAppPackage( IActivityMonitor monitor, string path, string packageId, string? deployment = null )
    {
        var (set, catalog) = GetAppSet( monitor, path, deployment );
        return (set, GetAddablePackage( catalog, packageId ), catalog);
    }

    // A package of the catalog by its identifier (S16: the name of one of its assemblies is not a package, never guessed).
    internal static Catalog.PackageAnalysis? FindPackage( Catalog.Catalog catalog, string packageId )
    {
        packageId = packageId.Trim();
        return catalog.Packages.FirstOrDefault( p => p.PackageId.Equals( packageId, StringComparison.OrdinalIgnoreCase ) );
    }

    // A package of the catalog that can be added to an App: an unknown one is an error, a tombstone of the profile
    // (it fails the build of its consumers) is never added, nor CK.AppHost (the package of a Host: an App may have it
    // only through a package that brings it, CK.AppHost.Desktop for instance).
    internal static Catalog.PackageAnalysis GetAddablePackage( Catalog.Catalog catalog, string packageId )
    {
        var package = FindPackage( catalog, packageId )
                      ?? Throw.CKException<Catalog.PackageAnalysis>( $"The package '{packageId}' is not in the catalog." );
        if( catalog.Source.Chain.IsTombstone( package.PackageId ) )
        {
            Throw.CKException( $"The package '{package.PackageId}' is a tombstone of the profile '{catalog.Source.Chain.GetProducer( package.PackageId )!.Version}': it is retired{Because( package.Description )}." );
        }
        if( EditorAppSets.IsHostOnly( package.PackageId ) )
        {
            Throw.CKException( $"'{package.PackageId}' is the package of a Host: it is never added to an App." );
        }
        return package;
    }

    // The reason of a retirement: the description of the tombstone, when it is known.
    static string Because( string? description ) => string.IsNullOrWhiteSpace( description ) ? "" : $" ({description.Trim().TrimEnd( '.' )})";

    // The heads of an App that a package brings (its closure in the catalog).
    static IReadOnlyList<string> BroughtHeads( EditorAppSet set, Catalog.PackageAnalysis package, IReadOnlyDictionary<string, IReadOnlyList<string>> dependencies )
    {
        var closure = EditorAppSets.CloseReferences( [package.PackageId], dependencies );
        return set.Heads.Where( h => !h.Equals( package.PackageId, StringComparison.OrdinalIgnoreCase ) && closure.Contains( h, StringComparer.OrdinalIgnoreCase ) ).ToList();
    }

    // The document of a project file (loaded once).
    Document GetProjectDocument( string projectFile )
    {
        var full = Path.GetFullPath( projectFile );
        var d = _projects.FirstOrDefault( p => p.FilePath.Equals( full, StringComparison.OrdinalIgnoreCase ) );
        if( d == null )
        {
            d = new Document { Name = Path.GetRelativePath( _folder!, full ).Replace( '\\', '/' ), FilePath = full };
            Read( d, isJson: false );
            _projects.Add( d );
        }
        return d;
    }

    // The Builder of the AppContext of an App with its engines synchronized with the references of its Apps, the ones of
    // this App being given (L10'): (null, null) when they don't change, or when the Builder is not found.
    (Document? Builder, string? Text) SyncBuilderEngines( IActivityMonitor monitor, EditorAppSet set, Catalog.Catalog catalog, IEnumerable<string> appReferences )
    {
        var appContext = set.AppPath.Split( ':' )[1];
        var builderFile = TryParseCentral( GetCentral().Text, out _ )?.AppContexts
                                                                      .FirstOrDefault( c => c.Name.Equals( appContext, _comparison ) ) is { } c
                            ? BuilderFile( c )
                            : null;
        if( builderFile == null || !File.Exists( builderFile ) ) return (null, null);
        if( NotComputedSet( appContext ) is { } notComputed )
        {
            monitor.Warn( EnginesLeftAsTheyAre( notComputed ) );
            return (null, null);
        }
        var builder = GetProjectDocument( builderFile );
        var others = AppContextReferences( appContext, exceptApp: set.AppName );
        var text = SyncEngines( monitor, catalog, builder.Text, others.Concat( References( catalog, appReferences ) ) );
        return text == builder.Text ? (null, null) : (builder, text);
    }

    /// <summary>
    /// Synchronizes the engines of the Builder of an AppContext with the packages of its Apps (L10', the fix
    /// <see cref="EditorProblemData.SyncEnginesFix"/>): one edit of the Builder project.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The view of the returned state.</param>
    /// <param name="appContextName">The name of the AppContext.</param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> SyncBuilderEnginesAsync( IActivityMonitor monitor, string? view, string appContextName )
    {
        return RunAsync( monitor, view, () =>
        {
            CheckOpened();
            var catalog = GetCatalog( monitor, EditorTree.Parse( GetCentral().Text ) ).Catalog
                          ?? Throw.CKException<Catalog.Catalog>( "The catalog of the solution is not opened: the engines are the ones of its profile." );
            var appContext = ParseCentral( GetCentral().Text ).AppContexts.FirstOrDefault( c => c.Name.Equals( appContextName?.Trim(), _comparison ) )
                             ?? Throw.CKException<CentralAppContext>( $"The AppContext '{appContextName}' doesn't exist." );
            var builderFile = BuilderFile( appContext );
            if( !File.Exists( builderFile ) ) Throw.CKException( $"The Builder '{builderFile}' of the AppContext '{appContext.Name}' doesn't exist." );
            if( NotComputedSet( appContext.Name ) is { } notComputed ) Throw.CKException( EnginesLeftAsTheyAre( notComputed ) );
            var builder = GetProjectDocument( builderFile );
            var text = SyncEngines( monitor, catalog, builder.Text, AppContextReferences( appContext.Name ) );
            if( !Commit( GetCentral(), GetCentral().Text, null, null, builder, text ) )
            {
                monitor.Info( $"The engines of the Builder of the AppContext '{appContext.Name}' are the required ones." );
            }
            return view;
        } );
    }

    // L10': a Builder whose engines are not the ones that the Apps of its AppContext require (a hand edit, another
    // profile) is a warning on the AppContext, with the fix SyncEngines. An AppContext with an App whose project is not
    // found is skipped (its references are unknown), and one with an App whose set is not computed (see NotComputedSet).
    void CheckBuilderEngines( Catalog.Catalog catalog, IReadOnlyList<EditorNodeData> nodes, List<EditorProblemData> problems )
    {
        var central = TryParseCentral( GetCentral().Text, out _ );
        if( central == null ) return;
        foreach( var c in central.AppContexts )
        {
            var prefix = $"{CentralConfiguration.AppContextsKey}:{c.Name}:";
            var sets = _appSets.Current.Where( s => s.AppPath.StartsWith( prefix, _comparison ) ).ToList();
            if( sets.Count == 0 || sets.Any( s => s.ProjectFile == null || s.Error != null ) ) continue;
            var builderFile = Path.GetFullPath( BuilderFile( c ) );
            var builderText = _projects.FirstOrDefault( p => p.FilePath.Equals( builderFile, StringComparison.OrdinalIgnoreCase ) )?.Text
                              ?? (File.Exists( builderFile ) ? File.ReadAllText( builderFile ) : null);
            if( builderText == null ) continue;
            var appPackages = AppContextReferences( c.Name ).ToList();
            var builderReferences = ProjectFileEditor.GetPackageReferences( builderText );
            var (added, removed) = SolutionFiles.EngineChanges( catalog, builderReferences, appPackages );
            // An engine that no profile produces can't be added (a World that records no upstream).
            added = added.Where( e => catalog.Source.Chain.ProducedPackages.ContainsKey( e ) ).ToList();
            if( added.Count == 0 && removed.Count == 0 ) continue;
            // A removed engine that another reference brings (or that the Apps require: a missing engine brings it) is
            // redundant: it can be optimized out, like a redundant head. Only a missing or an unrequired engine is a warning.
            var required = SolutionFiles.RequiredEngines( catalog, appPackages );
            var brought = SolutionFiles.BroughtEngines( catalog, builderReferences, removed );
            var redundant = removed.Where( e => required.Contains( e ) || brought.Contains( e, StringComparer.OrdinalIgnoreCase ) ).ToList();
            var unrequired = removed.Except( redundant, StringComparer.OrdinalIgnoreCase ).ToList();
            var what = new List<string>();
            if( added.Count > 0 ) what.Add( $"missing: {EditorAppSets.Names( added )}" );
            if( unrequired.Count > 0 ) what.Add( $"not required: {EditorAppSets.Names( unrequired )}" );
            if( redundant.Count > 0 ) what.Add( $"brought by another engine: {EditorAppSets.Names( redundant )}" );
            var path = $"{CentralConfiguration.AppContextsKey}:{c.Name}";
            path = nodes.FirstOrDefault( n => n.Path.Equals( path, _comparison ) )?.Path ?? path;
            problems.Add( new EditorProblemData( path, added.Count > 0 || unrequired.Count > 0 ? "Warning" : "Info",
                                                 $"The engines of the Builder '{Path.GetFileName( builderFile )}' are not the ones that the Apps of the AppContext '{c.Name}' require ({string.Join( "; ", what )}): synchronize them.",
                                                 Fix: EditorProblemData.SyncEnginesFix, FixArgument: c.Name ) );
        }
    }

    // Applies the new texts of the central configuration and of an App project (and of the Builder): one entry of the
    // undo history. False when nothing changes.
    bool Commit( Document central, string centralText, Document? project, string? projectText, Document? builder = null, string? builderText = null )
    {
        var changes = new List<(string?, string?)>();
        if( centralText != central.Text )
        {
            changes.Add( (central.Name, central.Text) );
            central.Text = centralText;
        }
        if( project != null && projectText != null && projectText != project.Text )
        {
            changes.Add( (project.Name, project.Text) );
            project.Text = projectText;
        }
        if( builder != null && builderText != null && builderText != builder.Text )
        {
            changes.Add( (builder.Name, builder.Text) );
            builder.Text = builderText;
        }
        if( changes.Count == 0 ) return false;
        _undo.Add( new UndoEntry( changes, null ) );
        _redo.Clear();
        return true;
    }

    // Adds an entry at the end of the "Types" or "ExcludedTypes" of an App (the array is created when needed).
    static bool AddAppEntry( IActivityMonitor monitor, SourceCodeEditor e, string appPath, string key, string entry )
    {
        var json = System.Text.Json.JsonSerializer.Serialize( entry );
        var p = e.Code.FindJsonProperty( $"{appPath}:{key}", _comparison );
        if( p == null ) return e.AddJsonProperty( monitor, appPath, key, $"[ {json} ]", _comparison );
        if( p.Value is not JsonArraySpan ) Throw.CKException( $"'{appPath}:{key}' is not an array." );
        return e.AddJsonArrayItem( monitor, $"{appPath}:{key}", json, _comparison );
    }

    // Removes the entries of the "Types" or "ExcludedTypes" of an App that are an entry (the same package, or the same
    // type name). Returns the number of removed entries.
    static int RemoveAppEntries( IActivityMonitor monitor, SourceCodeEditor e, string appPath, string key, string entry )
    {
        if( !TypeNamePattern.TryGetPackageName( entry, out var assembly, out var error ) ) Throw.CKException( error );
        int count = 0;
        while( e.Code.FindJsonProperty( $"{appPath}:{key}", _comparison )?.Value is JsonArraySpan array )
        {
            var items = e.Code.GetJsonArrayItems( array );
            int index = -1;
            for( int i = items.Count - 1; i >= 0; --i )
            {
                var name = ReadEntryName( e.Code.GetJsonText( items[i] ) );
                if( name == null ) continue;
                bool match = assembly != null
                                ? TypeNamePattern.TryGetPackageName( name, out var n, out _ ) && n != null && n.Equals( assembly, StringComparison.OrdinalIgnoreCase )
                                : name == entry.Trim();
                if( match )
                {
                    index = i;
                    break;
                }
            }
            if( index < 0 ) break;
            if( !e.RemoveJsonArrayItem( monitor, $"{appPath}:{key}", index, _comparison ) ) Throw.CKException( "The edit failed (see the logs)." );
            ++count;
        }
        return count;
    }

    // The name of an entry of "Types" or "ExcludedTypes": a string (an object is a problem).
    static string? ReadEntryName( string json )
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse( json, new System.Text.Json.JsonDocumentOptions
            {
                CommentHandling = System.Text.Json.JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            } );
            var root = doc.RootElement;
            if( root.ValueKind == System.Text.Json.JsonValueKind.String ) return root.GetString()?.Trim();
        }
        catch( System.Text.Json.JsonException )
        {
        }
        return null;
    }

    // Writes in the overlay of a deployment the inherited values per deployment (the problems that "WriteHere" fixes),
    // with their current value in its view.
    void WriteValuesPerDeployment( IActivityMonitor monitor, Document d )
    {
        var centralTree = EditorTree.Parse( GetCentral().Text );
        var (catalog, world, version) = GetCatalog( monitor, centralTree );
        var (nodes, problems) = CreateView( d, centralTree, catalog, world, version );
        var values = problems.Where( p => p.Fix == EditorProblemData.WriteHereFix )
                             .Select( p => nodes.FirstOrDefault( n => n.Path.Equals( p.Path, _comparison ) ) )
                             .Where( n => n?.Value != null )
                             .ToList();
        foreach( var n in values )
        {
            var analyzer = new JsonAnalyzer();
            using var editor = new SourceCodeEditor( analyzer.ParseOrThrow( d.Text ), analyzer );
            if( !WriteInOverlay( monitor, editor, n!.Path, n.Value! ) ) Throw.CKException( $"Unable to write '{n.Path}' in the deployment '{d.Name}' (see the logs)." );
            d.Text = editor.Code.ToString();
        }
        monitor.Info( $"{values.Count} value(s) per deployment written in '{d.Name}'." );
    }

    // The catalog of the solution, when it is opened: the one of the World of its "$configurator" and of the version of its
    // profile (see ResolveProfileAsync), with the local code of its AppContexts.
    (Catalog.Catalog? Catalog, string? World, string? Version) GetCatalog( IActivityMonitor monitor, EditorTree centralTree )
    {
        var (world, stored) = ReadConfigurator( centralTree );
        var version = EffectiveVersion( world, stored );
        var catalog = world != null && version != null ? _catalogs.TryGetOpened( world, version )?.Catalog : null;
        if( catalog != null )
        {
            var appContexts = centralTree.Find( "AppContexts" )?.Children?.Select( a => a.Name ) ?? [];
            catalog = _localCode.Combine( monitor, catalog, appContexts );
        }
        return (catalog, world, version);
    }

    // Writes a value in an overlay: the objects of its path that the overlay doesn't have are added with it. With its
    // leading comments, the property is created first: the comments go above it.
    static bool WriteInOverlay( IActivityMonitor monitor, SourceCodeEditor e, string path, string json, bool withLeadingComments = false )
    {
        if( withLeadingComments )
        {
            return (e.Code.FindJsonProperty( path, _comparison ) != null || WriteInOverlay( monitor, e, path, "null" ))
                   && e.SetJsonValue( monitor, path, json, _comparison, withLeadingComments: true );
        }
        var segments = path.Split( ':' );
        var o = e.Code.GetJsonRootObject() ?? Throw.CKException<JsonObjectSpan>( "The overlay is not a JSON object." );
        for( int i = 0; i < segments.Length; ++i )
        {
            var p = o.FindProperty( segments[i], _comparison );
            if( p == null )
            {
                var value = json;
                for( int j = segments.Length - 1; j > i; --j )
                {
                    value = $"{{ {System.Text.Json.JsonSerializer.Serialize( segments[j] )}: {value} }}";
                }
                return e.AddJsonProperty( monitor, string.Join( ':', segments, 0, i ), segments[i], value, _comparison );
            }
            if( i == segments.Length - 1 ) return e.SetJsonValue( monitor, path, json, _comparison );
            if( p.ObjectValue == null )
            {
                var prefix = string.Join( ':', segments, 0, i + 1 );
                // A configurable type enabled by true: its section with the value (true is its defaults).
                if( e.Code.GetJsonValueText( p ).Trim() == "true" )
                {
                    var value = json;
                    for( int j = segments.Length - 1; j > i; --j )
                    {
                        value = $"{{ {System.Text.Json.JsonSerializer.Serialize( segments[j] )}: {value} }}";
                    }
                    return e.SetJsonValue( monitor, prefix, value, _comparison );
                }
                Throw.CKException( $"'{prefix}' is not a section: edit its value." );
            }
            o = p.ObjectValue;
        }
        return false;
    }

    // Removes a property from the overlay, then the objects of its path that became empty "{}" (no comment) when the
    // deployment inherits an object there (an empty object would otherwise create it).
    bool RevertInOverlay( IActivityMonitor monitor, Document d, SourceCodeEditor e, string path )
    {
        if( e.Code.FindJsonProperty( path, _comparison ) == null )
        {
            Throw.CKException( $"The deployment '{d.Name}' doesn't write '{path}': it inherits it." );
        }
        if( !e.RemoveJsonProperty( monitor, path, _comparison ) ) return false;
        var inherited = GetInheritedTree( d );
        var parent = path;
        while( true )
        {
            int i = parent.LastIndexOf( ':' );
            if( i < 0 ) break;
            parent = parent.Substring( 0, i );
            var p = e.Code.FindJsonProperty( parent, _comparison );
            if( p?.ObjectValue == null || e.Code.GetJsonValueText( p ).Trim() != "{}" ) break;
            if( inherited.Find( parent )?.Kind != "Object" ) break;
            if( !e.RemoveJsonProperty( monitor, parent, _comparison ) ) return false;
        }
        return true;
    }

    // The layers of a deployment: its bases, the farthest first. Null (and the problem) when its "$BASE" is invalid.
    List<(Document Base, EditorTree Tree)>? GetBases( Document d, List<EditorProblemData>? problems )
    {
        var result = new List<(Document, EditorTree)>();
        var visited = new List<string> { d.Name! };
        var current = d;
        while( true )
        {
            var b = EditorTree.Parse( current.Text ).Root.FirstOrDefault( n => n.Name.Equals( CentralDeployment.BaseKey, _comparison ) );
            if( b == null ) break;
            // The problems of the chain are on the "$BASE" of the view.
            var path = CentralDeployment.BaseKey;
            string? baseName = b.Kind == "String" ? System.Text.Json.JsonSerializer.Deserialize<string>( b.Value! )?.Replace( '\\', '/' ).Trim().Trim( '/' ) : null;
            if( string.IsNullOrWhiteSpace( baseName ) )
            {
                problems?.Add( new EditorProblemData( path, "Error", $"Invalid \"{CentralDeployment.BaseKey}\" of '{current.Name}': the name of a deployment (\"#Production\") is expected." ) );
                return null;
            }
            var baseDocument = FindDocument( baseName );
            if( baseDocument == null )
            {
                problems?.Add( new EditorProblemData( path, "Error", $"The \"{CentralDeployment.BaseKey}\" of the deployment '{current.Name}' is '{baseName}': there is no such deployment ('{string.Join( "', '", _documents.Skip( 1 ).Select( x => x.Name ) )}')." ) );
                return null;
            }
            if( visited.Contains( baseDocument.Name!, StringComparer.OrdinalIgnoreCase ) )
            {
                problems?.Add( new EditorProblemData( path, "Error", $"The deployments '{string.Join( "' -> '", visited )}' -> '{baseDocument.Name}' overlay each other (\"{CentralDeployment.BaseKey}\")." ) );
                return null;
            }
            visited.Add( baseDocument.Name! );
            result.Insert( 0, (baseDocument, EditorTree.Parse( baseDocument.Text )) );
            current = baseDocument;
        }
        return result;
    }

    // The merged view of a deployment.
    EditorTree GetMergedTree( Document d ) => GetMergedTree( d, d.Text );

    // The merged view of a deployment with a text of its overlay.
    EditorTree GetMergedTree( Document d, string overlay )
    {
        var bases = GetBases( d, null ) ?? [];
        return EditorTree.Merge( EditorTree.Parse( GetCentral().Text ), bases.Select( b => (b.Base.Name!, b.Tree) ), EditorTree.Parse( overlay ) );
    }

    // An edit never leaves an AppContext without App (CkonfReader.ReadApps): an App is removed with its projects ("Destroy
    // this App"), the last one with its AppContext; a deployment that doesn't deploy an AppContext leaves it out of its
    // "Deployment:AppContexts". Only what the edit changes is refused: an AppContext that has no App before it (a file
    // edited by hand) is reported by the checker, and any edit can fix it.
    void CheckAppContextsKeepAnApp( Document d, string text )
    {
        EditorTree View( string t ) => d.Name == null ? EditorTree.Parse( t ) : GetMergedTree( d, t );
        var before = AppContextsWithoutApp( View( d.Text ) );
        var lost = AppContextsWithoutApp( View( text ) ).FirstOrDefault( c => !before.Contains( c ) );
        if( lost != null )
        {
            Throw.CKException( d.Name == null
                                ? $"The AppContext '{lost}' would have no App: an App is removed with its projects (\"Destroy this App...\"), the last one with its AppContext."
                                : $"The AppContext '{lost}' would have no App in the deployment '{d.Name}': a deployment that doesn't deploy an AppContext leaves it out of its \"Deployment\": {{ \"AppContexts\": [ ... ] }}." );
        }
    }

    // The AppContexts of a view that have neither an "App" nor an "Apps" with an App (a null of the viewed overlay
    // removes them). A value instead of an object is an error of its own (the checker).
    static HashSet<string> AppContextsWithoutApp( EditorTree tree )
    {
        static bool Present( EditorTree.Node? n ) => n != null && n.Kind != "Null";
        var result = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        var appContexts = tree.Root.FirstOrDefault( n => n.Name.Equals( CentralConfiguration.AppContextsKey, _comparison ) );
        foreach( var c in appContexts?.Children ?? [] )
        {
            if( c.Children == null ) continue;
            var app = c.Find( "App" );
            var apps = c.Find( "Apps" );
            if( !Present( app ) && !(Present( apps ) && (apps!.Children == null || apps.Children.Any( Present ))) ) result.Add( c.Name );
        }
        return result;
    }

    // What a deployment inherits: the merged view of its bases, without its own overlay.
    EditorTree GetInheritedTree( Document d )
    {
        var bases = GetBases( d, null ) ?? [];
        return EditorTree.Merge( EditorTree.Parse( GetCentral().Text ), bases.Select( b => (b.Base.Name!, b.Tree) ), new EditorTree( [] ) );
    }

    async Task<EditorSnapshot> RunAsync( IActivityMonitor monitor, string? view, Func<string?> action )
    {
        await _lock.WaitAsync().ConfigureAwait( false );
        try
        {
            view = action();
            await ResolveProfileAsync( monitor ).ConfigureAwait( false );
            await UpdateAppSetsAsync( monitor ).ConfigureAwait( false );
            await UpdatePluginReportsAsync( monitor ).ConfigureAwait( false );
            return CreateSnapshot( monitor, view );
        }
        finally
        {
            _lock.Release();
        }
    }

    // The sets of the Apps: the worker of the catalog computes the ones that changed (the first one starts it).
    Task UpdateAppSetsAsync( IActivityMonitor monitor )
    {
        if( _folder == null ) return Task.CompletedTask;
        var central = GetCentral();
        var (catalog, world, version) = GetCatalog( monitor, EditorTree.Parse( central.Text ) );
        var opened = world != null && version != null ? _catalogs.TryGetOpened( world, version ) : null;
        // The layers of each deployment (a deployment whose "$BASE" chain is invalid has no sets: its checker says why).
        var deployments = new List<(string, IReadOnlyList<string>)>();
        foreach( var d in _documents )
        {
            if( d.Name == null || GetBases( d, null ) is not { } bases ) continue;
            deployments.Add( (d.Name, bases.Select( b => b.Base.Text ).Append( d.Text ).ToList()) );
        }
        return _appSets.UpdateAsync( monitor, central.FilePath, central.Text, opened, catalog, ReadProjectText, deployments );
    }

    // The analysis of the sections of the Apps of the central view by the CKonf plugins of the profile.
    Task UpdatePluginReportsAsync( IActivityMonitor monitor )
    {
        if( _folder == null ) return Task.CompletedTask;
        var central = GetCentral();
        var (catalog, world, version) = GetCatalog( monitor, EditorTree.Parse( central.Text ) );
        var opened = world != null && version != null ? _catalogs.TryGetOpened( world, version ) : null;
        return _pluginReports.UpdateAsync( monitor, opened, catalog, central.FilePath, central.Text, _appSets.Current, _localCode );
    }

    // The analysis of the merged configuration of a deployment: nothing when it is invalid (its checker says why). The same
    // configuration is not analyzed again.
    Task UpdateDeploymentReportsAsync( IActivityMonitor monitor, Document d, Catalog.Catalog? catalog, string? world, string? version )
    {
        var central = GetCentral();
        var opened = world != null && version != null ? _catalogs.TryGetOpened( world, version ) : null;
        var merged = GetBases( d, null ) is { } bases
                        ? EditorAppSets.MergeDeployment( central.Text, bases.Select( b => b.Base.Text ).Append( d.Text ).ToList() )
                        : null;
        return _deploymentReports.UpdateAsync( monitor,
                                               opened,
                                               catalog,
                                               central.FilePath,
                                               merged?.ToJsonString() ?? "{}",
                                               merged == null ? [] : _appSets.For( d.Name ),
                                               _localCode );
    }

    // A project file: the text of its document when a command loaded it, otherwise the file.
    string? ReadProjectText( string path )
    {
        var full = Path.GetFullPath( path );
        var d = _projects.FirstOrDefault( p => p.FilePath.Equals( full, StringComparison.OrdinalIgnoreCase ) );
        if( d != null ) return d.Text;
        return File.Exists( full ) ? File.ReadAllText( full ) : null;
    }

    void CheckOpened()
    {
        if( _folder == null ) Throw.CKException( "No solution is opened." );
    }

    static bool IsChangedOnDisk( Document d )
    {
        if( d.IsNew ) return false;
        // A file that was absent when it was read (the development secrets) changes when it appears.
        if( !File.Exists( d.FilePath ) ) return d.DiskHash.Length > 0;
        if( d.DiskHash.Length == 0 ) return true;
        try
        {
            return !SHA256.HashData( File.ReadAllBytes( d.FilePath ) ).AsSpan().SequenceEqual( d.DiskHash );
        }
        catch( IOException )
        {
            // Being written by another process: it changes.
            return true;
        }
    }

    EditorSnapshot CreateSnapshot( IActivityMonitor monitor, string? view )
    {
        if( _folder == null ) return EditorSnapshot.Closed;
        var current = FindDocument( view ) ?? GetCentral();
        var centralTree = EditorTree.Parse( GetCentral().Text );
        var (catalog, catalogWorld, catalogVersion) = GetCatalog( monitor, centralTree );
        var (checkStatus, checkResults) = _check.Get();
        var documents = new List<EditorDocumentData>();
        IReadOnlyList<EditorNodeData> nodes = [];
        IReadOnlyList<EditorProblemData> problems = [];
        IReadOnlyList<EditorDefaultedValueData> defaulted = [];
        var central = TryParseCentral( GetCentral().Text, out _ );
        EditorParties.Result? parties = null;
        foreach( var d in _documents )
        {
            var (dNodes, dProblems) = CreateView( d, centralTree, catalog, catalogWorld, catalogVersion );
            dProblems.AddRange( GetBuildProblems( d, dNodes, checkResults ) );
            var dParties = central != null ? EditorParties.Compute( central, d.Name, dNodes ) : null;
            if( dParties != null ) dProblems.AddRange( dParties.Problems );
            if( d == current )
            {
                parties = dParties;
                nodes = dNodes;
                problems = dProblems;
                if( catalog != null ) defaulted = EditorDefaults.Compute( dNodes.Where( n => n.Kind != EditorAnnotations.AbsentKind ).ToList(), catalog );
            }
            documents.Add( new EditorDocumentData( d.Name,
                                                   d.Name != null ? ReadBaseName( d ) : null,
                                                   d.FilePath,
                                                   d.IsDirty,
                                                   d.IsNew,
                                                   IsChangedOnDisk( d ),
                                                   dProblems.Count( p => p.Severity == "Error" ),
                                                   dProblems.Count( p => p.Severity == "Warning" ) ) );
        }
        return new EditorSnapshot( _folder,
                                   current.Name,
                                   current.FilePath,
                                   AllDocuments.Any( d => d.IsDirty ),
                                   _undo.Count > 0,
                                   _redo.Count > 0,
                                   AllDocuments.Any( IsChangedOnDisk ),
                                   catalogWorld,
                                   catalogVersion,
                                   IsLocalProfile( catalogWorld, catalogVersion ),
                                   checkStatus,
                                   checkStatus != "None" && _checkedTexts != null && (_checkedTexts != SavedTexts() || AllDocuments.Any( d => d.IsDirty )),
                                   documents,
                                   nodes,
                                   problems )
        {
            Catalog = catalog,
            DefaultedValues = defaulted,
            DevSecrets = current.Name == null ? ReadDevSecrets().Order( StringComparer.OrdinalIgnoreCase ).ToList() : [],
            Apps = _appSets.For( current.Name ),
            SectionReports = current.Name == null ? _pluginReports.Reports : [],
            AppContexts = CreateAppContexts( centralTree, central ),
            Parties = parties?.Parties ?? [],
            Connections = parties?.Connections ?? [],
            Files = (_secrets is { IsEdited: true } ? _projects.Prepend( _secrets ) : _projects)
                    .Select( d => new EditorFileData( d.Name!,
                                                      d.FilePath,
                                                      d.IsDirty,
                                                      d.IsNew,
                                                      IsChangedOnDisk( d ) ) )
                    .ToList()
        };
    }

    // The AppContexts of the central configuration: their Builder, and the projects of their Apps when it is valid.
    IReadOnlyList<EditorAppContextData> CreateAppContexts( EditorTree centralTree, CentralConfiguration? central )
    {
        return centralTree.Find( "AppContexts" )?.Children?
               .Select( c =>
               {
                   var builder = Path.GetFullPath( Path.Combine( _folder!, BuilderPath( c ) ) );
                   var apps = central?.FindAppContext( c.Name )?.Apps
                              .Select( a =>
                              {
                                  var app = ProjectFile( a.AppProjectFolder );
                                  var host = ProjectFile( a.HostProjectFolder );
                                  return new EditorAppProjectsData( DocumentPath( a ), app, File.Exists( app ), host, File.Exists( host ) );
                              } )
                              .ToList();
                   return new EditorAppContextData( $"AppContexts:{c.Name}", builder, Directory.Exists( builder ), apps ?? [] );
               } )
               .ToList() ?? [];
    }

    // The nodes and the static problems of the view of a document.
    (IReadOnlyList<EditorNodeData> Nodes, List<EditorProblemData> Problems) CreateView( Document d,
                                                                                        EditorTree centralTree,
                                                                                        Catalog.Catalog? catalog,
                                                                                        string? catalogWorld,
                                                                                        string? catalogVersion )
    {
        var problems = new List<EditorProblemData>();
        IReadOnlyList<EditorNodeData> nodes;
        if( d.Name == null )
        {
            nodes = centralTree.Flatten( withOrigin: false );
            problems.AddRange( _folderProblems );
            CheckProfile( centralTree, catalogVersion, problems );
            if( catalog != null )
            {
                // The real objects and the singletons that are there without a section.
                nodes = EditorAppSets.AddImplicit( nodes, _appSets.Current, catalog );
                // The checker checks the party features that are active in a party without being written there as
                // declared ones (their requirements, their options); then the view has them.
                (nodes, var p) = ConfigurationChecker.Check( nodes, catalog, implicitFeatures: EditorAppSets.ImplicitFeatures( nodes, _appSets.Current, catalog ) );
                problems.AddRange( p );
                nodes = EditorAppSets.AddImplicitParties( nodes, _appSets.Current, catalog );
                EditorAppSets.Check( _appSets.Current, nodes, catalog, isCentral: true, problems );
                _localCode.Check( _appSets.Current, problems );
                _pluginReports.AddProblems( nodes, problems );
                CheckBuilderEngines( catalog, nodes, problems );
                CheckPackageVersions( catalog, nodes, problems );
            }
        }
        else
        {
            var bases = GetBases( d, problems ) ?? [];
            var selfTree = EditorTree.Parse( d.Text );
            var merged = EditorTree.Merge( centralTree, bases.Select( b => (b.Base.Name!, b.Tree) ), selfTree );
            nodes = merged.Flatten( withOrigin: true );
            if( catalog != null )
            {
                nodes = EditorAppSets.AddImplicit( nodes, _appSets.For( d.Name ), catalog );
                // The removed properties are not in the merged configuration. The checker checks the party features that
                // are active in a party without being written there as declared ones.
                var present = nodes.Where( n => n.Origin != EditorTree.RemovedOrigin ).ToList();
                var (typed, p) = ConfigurationChecker.Check( present, catalog, isDeployment: true,
                                                             implicitFeatures: EditorAppSets.ImplicitFeatures( present, _appSets.For( d.Name ), catalog ) );
                var roles = typed.ToDictionary( n => n.Path, StringComparer.OrdinalIgnoreCase );
                nodes = nodes.Select( n => roles.TryGetValue( n.Path, out var t ) ? n with { Role = t.Role, TypeName = t.TypeName } : n ).ToList();
                problems.AddRange( p );
                nodes = EditorAppSets.AddImplicitParties( nodes, _appSets.For( d.Name ), catalog );
                EditorAppSets.Check( _appSets.For( d.Name ), nodes.Where( n => n.Origin != EditorTree.RemovedOrigin ).ToList(), catalog, isCentral: false, problems );
            }
            DeploymentChecker.Check( GetCentral().Text,
                                     bases.Select( b => new DeploymentChecker.Layer( b.Base.Name!, b.Base.Text ) ).ToList(),
                                     new DeploymentChecker.Layer( d.Name, d.Text ),
                                     selfTree,
                                     nodes.Where( n => n.Origin != EditorTree.RemovedOrigin ).ToList(),
                                     catalog,
                                     problems );
        }
        // The locks, the capabilities and the secrets (their status in the central view only: the development secrets).
        nodes = EditorAnnotations.Annotate( nodes, catalog, d.Name == null ? ReadDevSecrets() : null, out _, GetSecretScope( d ) );
        if( catalogWorld == null || catalogVersion == null )
        {
            problems.Add( new EditorProblemData( "", "Info", "The solution has no catalog (the \"$configurator\" root key of its central configuration): choose one to check the documents." ) );
        }
        else if( catalog == null )
        {
            problems.Add( new EditorProblemData( "", "Info", $"The catalog of the solution (the profile '{catalogVersion}' of '{catalogWorld}') is not opened: the documents are not checked." ) );
        }
        return (nodes, problems);
    }

    string? ReadBaseName( Document d )
    {
        var b = EditorTree.Parse( d.Text ).Root.FirstOrDefault( n => n.Name.Equals( CentralDeployment.BaseKey, _comparison ) );
        return b?.Kind == "String" ? System.Text.Json.JsonSerializer.Deserialize<string>( b.Value! ) : null;
    }

    static string? ReadString( EditorTree.Node? n ) => n?.Kind == "String" ? System.Text.Json.JsonSerializer.Deserialize<string>( n.Value! ) : null;

    // The problems of the check by the Builders that belong to a view: the ones about a deployment ("The deployment
    // '#Production' ...") to its view, the others to the central one. A problem is put on the property that starts its
    // message ("\"AppContexts:...\": ..." or a path of the projection of the AppContext), otherwise on its AppContext.
    static IEnumerable<EditorProblemData> GetBuildProblems( Document d, IReadOnlyList<EditorNodeData> nodes, IReadOnlyList<SolutionCheckRunner.BuilderCheck> results )
    {
        if( results.Count == 0 ) yield break;
        var paths = new HashSet<string>( nodes.Select( n => n.Path ), StringComparer.OrdinalIgnoreCase );
        foreach( var r in results )
        {
            var appContextPath = r.AppContext.Length > 0 ? $"AppContexts:{r.AppContext}" : "";
            if( !paths.Contains( appContextPath ) ) appContextPath = "";
            if( r.Failure != null )
            {
                if( d.Name == null )
                {
                    yield return new EditorProblemData( appContextPath,
                                                        "Error",
                                                        r.AppContext.Length > 0
                                                            ? $"The Builder of '{r.AppContext}' can't check the configuration: {r.Failure}"
                                                            : $"The check by the Builders failed: {r.Failure}",
                                                        "Build" );
                }
                continue;
            }
            foreach( var (level, text) in r.Entries )
            {
                var deployment = DeploymentOf( text );
                if( !string.Equals( deployment, d.Name, StringComparison.OrdinalIgnoreCase ) ) continue;
                var severity = level is "Error" or "Fatal" ? "Error" : "Warning";
                yield return new EditorProblemData( FindPath( paths, text, r.AppContext ) ?? appContextPath, severity, $"{r.AppContext}: {text}", "Build" );
            }
        }
    }

    static string? DeploymentOf( string text )
    {
        const string prefix = "The deployment '";
        int i = text.IndexOf( prefix, StringComparison.Ordinal );
        if( i < 0 ) return null;
        int end = text.IndexOf( '\'', i + prefix.Length );
        return end < 0 ? null : text.Substring( i + prefix.Length, end - i - prefix.Length );
    }

    // The first quoted configuration path of a message ("\"AppIdentity:Local:X\": ..." or "inherits \"AppContexts:...\""),
    // mapped to the deepest property of the view: as is, in the AppContext, or in its App (the paths of the App's
    // sections, "AppIdentity:..." included).
    static string? FindPath( HashSet<string> paths, string text, string appContext )
    {
        int start = text.IndexOf( '"' );
        if( start < 0 ) return null;
        int end = text.IndexOf( '"', start + 1 );
        if( end < 0 ) return null;
        var quoted = text.Substring( start + 1, end - start - 1 );
        if( !quoted.Contains( ':' ) || quoted.Contains( ' ' ) ) return null;
        string[] candidates = [quoted, $"AppContexts:{appContext}:{quoted}", $"AppContexts:{appContext}:App:{quoted}"];
        string? best = null;
        foreach( var c in candidates )
        {
            var p = c;
            while( p.Length > 0 && !paths.Contains( p ) )
            {
                int i = p.LastIndexOf( ':' );
                p = i < 0 ? "" : p.Substring( 0, i );
            }
            if( p.Length > (best?.Length ?? 0) ) best = p;
        }
        return best;
    }

    /// <summary>
    /// Reads the properties of a document (tests).
    /// </summary>
    /// <param name="text">The JSON(C) text.</param>
    /// <returns>The properties, in document order.</returns>
    internal static IReadOnlyList<EditorNodeData> ReadNodes( string text ) => EditorTree.Parse( text ).Flatten( withOrigin: false );
}

/// <summary>
/// The state of a view of the solution (see <see cref="ConfiguratorEditorService"/>).
/// </summary>
/// <param name="Folder">The solution folder, null when no solution is opened.</param>
/// <param name="View">The deployment of the view, null for the central configuration.</param>
/// <param name="FilePath">The file path of the view.</param>
/// <param name="IsDirty">Whether a document has unsaved edits.</param>
/// <param name="CanUndo">Whether an edit can be undone.</param>
/// <param name="CanRedo">Whether an undone edit can be redone.</param>
/// <param name="ChangedOnDisk">Whether a file changed on disk since it was read or saved.</param>
/// <param name="CatalogWorld">The World of the "$configurator" root key.</param>
/// <param name="CatalogVersion">The version of the profile of the solution: the Version of the "$configurator" root key, or the
/// latest profile of its World that carries the versions of the projects when that one doesn't (the fix "UseProfile").</param>
/// <param name="CatalogIsLocal">Whether the profile of the solution is the local profile of its World: no published profile
/// carries the versions of the projects, the World as CKli last built it on this machine does.</param>
/// <param name="CheckStatus">The check by the builders: "None", "Running", "Succeeded" or "Failed".</param>
/// <param name="CheckIsStale">Whether the documents changed since the check.</param>
/// <param name="Documents">The documents of the solution.</param>
/// <param name="Nodes">The properties of the view, in document order.</param>
/// <param name="Problems">The problems of the view.</param>
public sealed record EditorSnapshot( string? Folder,
                                     string? View,
                                     string? FilePath,
                                     bool IsDirty,
                                     bool CanUndo,
                                     bool CanRedo,
                                     bool ChangedOnDisk,
                                     string? CatalogWorld,
                                     string? CatalogVersion,
                                     bool CatalogIsLocal,
                                     string CheckStatus,
                                     bool CheckIsStale,
                                     IReadOnlyList<EditorDocumentData> Documents,
                                     IReadOnlyList<EditorNodeData> Nodes,
                                     IReadOnlyList<EditorProblemData> Problems )
{
    /// <summary>
    /// The state when no solution is opened.
    /// </summary>
    public static readonly EditorSnapshot Closed = new( null, null, null, false, false, false, false, null, null, false, "None", false, [], [], [] );

    /// <summary>
    /// Gets the catalog of the solution when it is opened: the one of its source with the local code of its Apps (its
    /// pseudo packages, <see cref="Catalog.PackageAnalysis.IsLocal"/>).
    /// </summary>
    public Catalog.Catalog? Catalog { get; init; }

    /// <summary>
    /// Gets the values that the absent keys of the modeled sections of the view take from another level (the "Defaults").
    /// </summary>
    public IReadOnlyList<EditorDefaultedValueData> DefaultedValues { get; init; } = [];

    /// <summary>
    /// Gets the names of the development secrets (<c>#Dev/Secrets.json</c>), sorted: the central view only (empty in the
    /// view of a deployment). The values are never given (<see cref="ConfiguratorEditorService.GetDevSecretAsync"/>).
    /// </summary>
    public IReadOnlyList<string> DevSecrets { get; init; } = [];

    /// <summary>
    /// Gets the sets of the Apps of the view (empty while the catalog is not opened): in the view of a deployment, with the
    /// packages that it adds.
    /// </summary>
    public IReadOnlyList<EditorAppSet> Apps { get; init; } = [];

    /// <summary>
    /// Gets what the CKonf plugins of the profile report on the sections of the Apps (the central view only): their
    /// entries and their previews (their problems are in the <see cref="EditorSnapshot.Problems"/>, the layer "Plugin").
    /// </summary>
    public IReadOnlyList<Catalog.SectionReport> SectionReports { get; init; } = [];

    /// <summary>
    /// Gets the files that the commands edit besides the views: the loaded projects, and the development secrets once a
    /// command changed them.
    /// </summary>
    public IReadOnlyList<EditorFileData> Files { get; init; } = [];

    /// <summary>
    /// Gets the AppContexts of the solution (of its central configuration), in document order.
    /// </summary>
    public IReadOnlyList<EditorAppContextData> AppContexts { get; init; } = [];

    /// <summary>
    /// Gets the parties of the Apps of the view (<see cref="EditorParties"/>): their party name and their full name.
    /// </summary>
    public IReadOnlyList<EditorPartyData> Parties { get; init; } = [];

    /// <summary>
    /// Gets the remotes of the view that are Apps of the solution, with their other side (<see cref="EditorParties"/>).
    /// </summary>
    public IReadOnlyList<EditorConnectionData> Connections { get; init; } = [];
}

/// <summary>
/// An AppContext of the solution: its Builder is the folder "{RootPath}/{Name}.Builder" of the solution.
/// </summary>
/// <param name="Path">The path of the AppContext ("AppContexts:Front").</param>
/// <param name="BuilderFolder">The full path of the folder of its Builder.</param>
/// <param name="BuilderExists">Whether the folder of its Builder exists.</param>
public sealed record EditorAppContextData( string Path, string BuilderFolder, bool BuilderExists, IReadOnlyList<EditorAppProjectsData> Apps );

/// <summary>
/// The projects of an App (<see cref="EditorAppContextData.Apps"/>).
/// </summary>
/// <param name="Path">The path of the App ("AppContexts:Front:App").</param>
/// <param name="AppProject">The full path of its ".App" project file.</param>
/// <param name="AppExists">Whether the ".App" project file exists.</param>
/// <param name="HostProject">The full path of its ".Host" project file.</param>
/// <param name="HostExists">Whether the ".Host" project file exists.</param>
public sealed record EditorAppProjectsData( string Path, string AppProject, bool AppExists, string HostProject, bool HostExists );

/// <summary>
/// The commands of an App as its last build describes them (<see cref="ConfiguratorEditorService.GetAppCommandsAsync"/>).
/// </summary>
/// <param name="File">The "architecture.json" read (or expected).</param>
/// <param name="BuiltAt">The write time of the file (UTC), null when the App has never been built (no file).</param>
/// <param name="ChangedSince">Whether the configuration of the App (a saved document, its App project) changed since.</param>
/// <param name="Error">The reason why the file can't be read, null when it is read.</param>
/// <param name="Commands">The commands, ordered by name.</param>
/// <param name="Events">The events, ordered by name.</param>
/// <param name="Remotes">The remotes that have the Cris channel, ordered by path.</param>
/// <param name="Clients">The client applications that send Cris commands, ordered by name.</param>
public sealed record AppCommandsData( string File,
                                      DateTime? BuiltAt,
                                      bool ChangedSince,
                                      string? Error,
                                      IReadOnlyList<AppCommandData> Commands,
                                      IReadOnlyList<EditorAppCommands.Event> Events,
                                      IReadOnlyList<EditorAppCommands.Remote> Remotes,
                                      IReadOnlyList<EditorAppCommands.Client> Clients );

/// <summary>
/// The source files of the handlers of an App (<see cref="ConfiguratorEditorService.GetHandlerSourcesAsync"/>).
/// </summary>
/// <param name="Sources">The sources that are found.</param>
/// <param name="LocalUnavailable">
/// Whether a handler of the local code has no source: the worker of the local code runs after a check of the builders.
/// </param>
public sealed record AppHandlerSourcesData( IReadOnlyList<Catalog.HandlerSource> Sources, bool LocalUnavailable );

/// <summary>
/// A command of an App (<see cref="AppCommandsData.Commands"/>): its description and what the catalog says of it.
/// </summary>
/// <param name="Command">What the build says.</param>
/// <param name="Summary">The summary of its primary interface, null when the catalog doesn't know it.</param>
/// <param name="Package">The package of its primary interface, null when the catalog doesn't know it.</param>
/// <param name="IsLocal">Whether its package is the local code of an App.</param>
public sealed record AppCommandData( EditorAppCommands.Command Command, string? Summary, string? Package, bool IsLocal );

/// <summary>
/// A file that the commands edit besides the views: a project (loaded by the first command that edits it) or the
/// development secrets.
/// </summary>
/// <param name="Name">The path of the file relative to the folder of the solution.</param>
/// <param name="FilePath">The file path.</param>
/// <param name="IsDirty">Whether it has unsaved edits.</param>
/// <param name="IsNew">Whether its file is written at the next save.</param>
/// <param name="ChangedOnDisk">Whether its file changed on disk since it was read or saved.</param>
public sealed record EditorFileData( string Name, string FilePath, bool IsDirty, bool IsNew, bool ChangedOnDisk );

/// <summary>
/// A package that can be added to an App (<see cref="ConfiguratorEditorService.GetAppPackageCandidatesAsync"/>).
/// </summary>
/// <param name="PackageId">The package identifier.</param>
/// <param name="Version">The version of the catalog.</param>
/// <param name="Description">The description of the package.</param>
/// <param name="Rank">"Aspect", "Satisfied", "Unopened", "PartlySatisfied" or "Other".</param>
/// <param name="IsReferenced">Whether the App references it (a head brings it, or it is one): no <c>PackageReference</c> to add.</param>
/// <param name="ConfigurableTypes">The names of its configurable types.</param>
/// <param name="MissingRequirements">Its requirements that are not in the set of the App.</param>
/// <param name="CutBy">
/// The exclusions (<c>"*, Assembly"</c>) that cut it from the set: it can't be added (include them again, or exclude their
/// types instead). Empty when it is not cut.
/// </param>
public sealed record EditorAppCandidate( string PackageId,
                                         string Version,
                                         string? Description,
                                         string Rank,
                                         bool IsReferenced,
                                         IReadOnlyList<string> ConfigurableTypes,
                                         IReadOnlyList<string> MissingRequirements,
                                         IReadOnlyList<string> CutBy )
{
    /// <summary>
    /// Gets its requirements: the first packages of the catalog with a Model assembly that its dependencies reach
    /// (<see cref="EditorAppSets.ModelRequirements"/>).
    /// </summary>
    public IReadOnlyList<string> Requirements { get; init; } = [];

    /// <summary>
    /// Gets its requirements that are in the set of the App but don't open it: none of their features is declared.
    /// </summary>
    public IReadOnlyList<EditorClosedRequirement> ClosedBy { get; init; } = [];
}

/// <summary>
/// A requirement of a candidate that is in the set of the App but doesn't open it (J1): none of its features is declared.
/// </summary>
/// <param name="PackageId">The package of the requirement.</param>
/// <param name="Features">The names of its features, one of them to declare.</param>
public sealed record EditorClosedRequirement( string PackageId, IReadOnlyList<string> Features );

/// <summary>
/// What an exclusion takes out of the set of an App (<see cref="ConfiguratorEditorService.GetExclusionImpactAsync"/>).
/// </summary>
/// <param name="Entry">The entry of the <c>"ExcludedTypes"</c>: <c>"*, Assembly"</c> or a type name.</param>
/// <param name="Leaving">The Model assemblies that leave the set (excluded or cut).</param>
/// <param name="LeavingTypes">The configurable types that leave the set.</param>
/// <param name="Problems">The requirements that it breaks, or why the set is not computed.</param>
/// <param name="Requirers">
/// The single types to exclude with it so that nothing breaks ("Exclude with what requires it"): empty when nothing breaks,
/// null when they are not found (more than <see cref="ConfiguratorEditorService.MaxRequirerRounds"/> rounds, a type that is
/// not in the catalog).
/// </param>
public sealed record EditorExclusionImpact( string Entry,
                                            IReadOnlyList<string> Leaving,
                                            IReadOnlyList<string> LeavingTypes,
                                            IReadOnlyList<string> Problems,
                                            IReadOnlyList<string>? Requirers );

/// <summary>
/// What adding a package to an App brings, or what removing a head takes away
/// (<see cref="ConfiguratorEditorService.GetAppPackageImpactAsync"/>).
/// </summary>
/// <param name="PackageId">The package identifier.</param>
/// <param name="AddsReference">Whether its <c>PackageReference</c> is added to the App project.</param>
/// <param name="OptimizedOut">The heads that it brings: their <c>PackageReference</c> is removed from the App project.</param>
/// <param name="NewPackages">The Model assemblies that enter the set of the App.</param>
/// <param name="LeavingPackages">The Model assemblies that leave the set of the App (a removed head).</param>
/// <param name="OptOutComponents">
/// The opt-out configurable types that come on with the new assemblies ("Name (Kind)", <see cref="EditorAppSets.OptOutTypes"/>).
/// </param>
/// <param name="Problems">The new problems (a requirement that an exclusion breaks), or why the set is not computed.</param>
/// <param name="OptInTypes">
/// The opt-in configurable types of the new assemblies, available to declare ("Name (Kind)": the features, the options, the
/// singletons). Empty for a removal.
/// </param>
/// <param name="OtherApps">The other Apps of the solution whose set already has the package. Empty for a removal.</param>
/// <param name="NewHeads">
/// The packages whose <c>PackageReference</c> is added (several packages: the ones that no other of them brings). Empty
/// for a removal.
/// </param>
public sealed record EditorAppPackageImpact( string PackageId,
                                             bool AddsReference,
                                             IReadOnlyList<string> OptimizedOut,
                                             IReadOnlyList<string> NewPackages,
                                             IReadOnlyList<string> LeavingPackages,
                                             IReadOnlyList<string> OptOutComponents,
                                             IReadOnlyList<string> Problems,
                                             IReadOnlyList<string> OptInTypes,
                                             IReadOnlyList<string> OtherApps,
                                             IReadOnlyList<string> NewHeads );

/// <summary>
/// A document of the solution.
/// </summary>
/// <param name="Name">The name of the deployment, null for the central configuration.</param>
/// <param name="Base">The deployment that it overlays, or null.</param>
/// <param name="FilePath">The file path.</param>
/// <param name="IsDirty">Whether it has unsaved edits.</param>
/// <param name="IsNew">Whether its file is written at the next save.</param>
/// <param name="ChangedOnDisk">Whether its file changed on disk since it was read or saved.</param>
/// <param name="Errors">The number of errors of its view.</param>
/// <param name="Warnings">The number of warnings of its view.</param>
public sealed record EditorDocumentData( string? Name, string? Base, string FilePath, bool IsDirty, bool IsNew, bool ChangedOnDisk, int Errors, int Warnings );

/// <summary>
/// A property of a view.
/// </summary>
/// <param name="Path">The path (names separated by ':').</param>
/// <param name="Name">The name.</param>
/// <param name="Depth">The depth (0 for a property of the root object).</param>
/// <param name="Kind">
/// "Object", "Array", "String", "Number", "Boolean" or "Null"; "Absent" (<see cref="EditorAnnotations.AbsentKind"/>) or
/// "Implicit" (<see cref="EditorAppSets.ImplicitKind"/>) for a property that the document doesn't write.
/// </param>
/// <param name="Value">The JSON text of the value (null for an object).</param>
/// <param name="Comment">The comments above the property, or null.</param>
/// <param name="Role">
/// What the property is in the configuration, given by the catalog: "AppContext", "RealObject", "App", "Singleton", "HostSection", "Party", "Remote", "PartyDefaults", "PartyFeature", "PartyFeatureOption", "Client",
/// "ClientFeature", "ClientFeatureOption", or null (a key).
/// </param>
/// <param name="TypeName">The configuration name of the configurable type of the property (the section name of a singleton, the name of a real object), or null.</param>
/// <param name="Origin">
/// Where the property comes from in the view of a deployment (null in the central view): "Central", the name of a base
/// deployment, "Deployment" (written by its overlay) or "Removed" (a <c>null</c> of its overlay removes it).
/// </param>
public sealed record EditorNodeData( string Path,
                                     string Name,
                                     int Depth,
                                     string Kind,
                                     string? Value,
                                     string? Comment,
                                     string? Role = null,
                                     string? TypeName = null,
                                     string? Origin = null )
{
    /// <summary>
    /// Gets the lowest level of the locks of the property ("Compile", "Init" or "Run"), or null when it is not locked.
    /// </summary>
    public string? LockLevel { get; init; }

    /// <summary>
    /// Gets what locks the property: a "$LOCK" (its object and its pattern) or a package's [ConfigurationLock].
    /// </summary>
    public string? LockSource { get; init; }

    /// <summary>
    /// Gets the path of the object whose <c>"$LOCK"</c> holds the entry that locks the property (where it is unlocked, or
    /// removed for a pattern): the root is "", a lock of the code (<c>[ConfigurationLock]</c>) has none (null).
    /// </summary>
    public string? LockContainer { get; init; }

    /// <summary>
    /// Gets whether the property is named by a literal pattern of a "$LOCK": it can be unlocked.
    /// </summary>
    public bool CanUnlock { get; init; }

    /// <summary>
    /// Gets the highest level that the code supports for the property (its [ConfigurationLevel]), null when the catalog
    /// doesn't say.
    /// </summary>
    public string? MaxLevel { get; init; }

    /// <summary>
    /// Gets the name of the secret when the value of the property is a handle.
    /// </summary>
    public string? SecretName { get; init; }

    /// <summary>
    /// Gets, in the central view, whether the development secrets have the value of the handle: "Set", "Default" (missing,
    /// the development default of the handle is used), "Missing" or "MissingOptional" (an optional handle); null otherwise.
    /// </summary>
    public string? SecretStatus { get; init; }

    /// <summary>
    /// Gets, in the central view, the development default of the handle (<c>"$DEV_DEFAULT"</c>): a known, risk-free value
    /// that the development uses when no source gives the secret, or the template of the code
    /// (<c>[ConfigurationDevDefault]</c>) expanded when the handle has none (<see cref="SecretCodeDevDefault"/>). Null otherwise.
    /// </summary>
    public string? SecretDevDefault { get; init; }

    /// <summary>
    /// Gets whether the handle has the automatic name (<c>"(auto)"</c>): <see cref="SecretName"/> is the name that the
    /// builders resolve (the environment, the domain and the path), null when it can't be resolved.
    /// </summary>
    public bool SecretIsAuto { get; init; }

    /// <summary>
    /// Gets, in the central view, the development default of the code (<c>[ConfigurationDevDefault]</c>, its template
    /// expanded), even when the handle overrides it with its own <c>"$DEV_DEFAULT"</c>: the builder of the development
    /// writes it when the handle has none. Null otherwise.
    /// </summary>
    public string? SecretCodeDevDefault { get; init; }
}

/// <summary>
/// A command that a Cris frontier of an App can name (<see cref="ConfiguratorEditorService.GetFrontierCandidatesAsync"/>).
/// </summary>
/// <param name="Name">The name of the command.</param>
/// <param name="TypeName">The assembly qualified name of its primary interface.</param>
/// <param name="Assembly">The assembly of its primary interface.</param>
/// <param name="Exposure">"Public", "Internal" or "Private".</param>
/// <param name="Summary">The summary of its primary interface (Markdown), or null.</param>
public sealed record EditorFrontierCommand( string Name, string TypeName, string Assembly, string Exposure, string? Summary = null );

/// <summary>
/// A named frontier of an App (<see cref="ConfiguratorEditorService.GetFrontierCandidatesAsync"/>): its entries, so that
/// the preview of a frontier expands a name as the build does (FE4-a).
/// </summary>
/// <param name="Name">Its name.</param>
/// <param name="Types">Its "Types".</param>
/// <param name="ExcludedTypes">Its "ExcludedTypes".</param>
public sealed record EditorNamedFrontier( string Name, IReadOnlyList<string> Types, IReadOnlyList<string> ExcludedTypes );

/// <summary>
/// A type that the <c>"Types"</c> of a client can name (<see cref="ConfiguratorEditorService.GetClientTypeCandidatesAsync"/>).
/// </summary>
/// <param name="Name">The C# name of the type.</param>
/// <param name="TypeName">Its assembly qualified name.</param>
/// <param name="Features">The client features whose space covers it, the least first.</param>
public sealed record EditorClientType( string Name, string TypeName, IReadOnlyList<string> Features );

/// <summary>
/// A problem of a view.
/// </summary>
/// <param name="Path">The path of the property (empty for the document).</param>
/// <param name="Severity">"Error", "Warning" or "Info".</param>
/// <param name="Message">The message.</param>
/// <param name="Layer">
/// "Static" (the rules, from the catalog), "Plugin" (the CKonf plugins of the profile, <see cref="EditorPluginReports"/>)
/// or "Build" (the check by the builders).
/// </param>
/// <param name="Fix">The fix that the editor offers, or null: <see cref="WriteHereFix"/>, <see cref="AddPackageFix"/>...</param>
/// <param name="FixArgument">The argument of the fix, when it needs one.</param>
public sealed record EditorProblemData( string Path, string Severity, string Message, string Layer = "Static", string? Fix = null, string? FixArgument = null )
{
    /// <summary>
    /// The fix of a package that an App needs: the package (the <see cref="FixArgument"/>) is added to the App
    /// (<see cref="ConfiguratorEditorService.AddAppPackageAsync"/>).
    /// </summary>
    public const string AddPackageFix = "AddPackage";

    /// <summary>
    /// The fix of a package written in the <c>"Types"</c> of an App: the package (the <see cref="FixArgument"/>) becomes a
    /// reference of the App project and its entries leave the <c>"Types"</c>
    /// (<see cref="ConfiguratorEditorService.AddAppPackageAsync"/>).
    /// </summary>
    public const string MakeReferenceFix = "MakeReference";

    /// <summary>
    /// The fix of a <c>PackageReference</c> of the App project that another head brings: it is removed, the set is the
    /// same (<see cref="ConfiguratorEditorService.RemoveAppPackageAsync"/>, the package is the <see cref="FixArgument"/>).
    /// </summary>
    public const string OptimizeOutFix = "OptimizeOut";

    /// <summary>
    /// The fix of an excluded <c>PackageReference</c> of the App project that nothing else brings: it is removed, with its
    /// exclusion (<see cref="ConfiguratorEditorService.RemoveAppPackageAsync"/>, the package is the <see cref="FixArgument"/>).
    /// </summary>
    public const string RemoveReferenceFix = "RemoveReference";

    /// <summary>
    /// The fix of a Builder whose engines are not the ones that the Apps of its AppContext require: they are synchronized
    /// (<see cref="ConfiguratorEditorService.SyncBuilderEnginesAsync"/>, the AppContext is the <see cref="FixArgument"/>).
    /// </summary>
    public const string SyncEnginesFix = "SyncEngines";

    /// <summary>
    /// The fix of a project of the solution that references packages of the profile with other versions: they are
    /// aligned on the profile (<see cref="ConfiguratorEditorService.AlignPackageVersionsAsync"/>, the project is the
    /// <see cref="FixArgument"/>).
    /// </summary>
    public const string AlignVersionsFix = "AlignVersions";

    /// <summary>
    /// The fix of a solution whose projects reference the versions of another profile than the one that its
    /// <c>"$configurator"</c> names: the profile of the versions (the <see cref="FixArgument"/>), on which the catalog is
    /// opened, is named (<see cref="ConfiguratorEditorService.SetCatalogSourceAsync"/>).
    /// </summary>
    public const string UseProfileFix = "UseProfile";

    /// <summary>
    /// The fix of a solution whose World published a newer profile than the one it uses: the "Upgrade the profile" dialog
    /// opens on it (the <see cref="FixArgument"/>), its impact first (<see cref="ConfiguratorEditorService.GetProfileChangeImpactAsync"/>).
    /// </summary>
    public const string ChangeProfileFix = "ChangeProfile";

    /// <summary>
    /// The fix of an entry of the <c>"Types"</c> of an App (the <see cref="FixArgument"/>): it is removed.
    /// </summary>
    public const string RemoveTypesEntryFix = "RemoveTypesEntry";

    /// <summary>
    /// The fix of an entry of the <c>"ExcludedTypes"</c> of an App (the <see cref="FixArgument"/>): it is removed.
    /// </summary>
    public const string RemoveExclusionFix = "RemoveExclusion";

    /// <summary>
    /// The fix of a type of the set that requires an excluded one: it is excluded as well (the <see cref="FixArgument"/>
    /// is its assembly qualified name).
    /// </summary>
    public const string ExcludeFix = "Exclude";

    /// <summary>
    /// The fix of an inherited value per deployment: the inherited value of the property is written in the overlay of
    /// the deployment (a <see cref="ConfiguratorEditorService.SetValueAsync"/> of its current value in the view).
    /// </summary>
    public const string WriteHereFix = "WriteHere";

    /// <summary>
    /// The fix of a key that must not be written (a derived value, <see cref="EditorParties"/>): the property (the
    /// <see cref="EditorProblemData.Path"/>) is removed (<see cref="ConfiguratorEditorService.RemovePropertyAsync"/>).
    /// </summary>
    public const string RemoveFix = "Remove";

    /// <summary>
    /// The fix of an entry of a list of type names (the <c>"Types"</c> or <c>"ExcludedTypes"</c> of a client, the
    /// <see cref="EditorProblemData.Path"/>): the entry (the <see cref="FixArgument"/>) is removed
    /// (<see cref="ConfiguratorEditorService.RemoveEntryAsync"/>).
    /// </summary>
    public const string RemoveEntryFix = "RemoveEntry";

    /// <summary>
    /// The fix of a feature that requires another one that its scope doesn't have (R2): the <see cref="FixArgument"/> is
    /// the path where the required feature is declared (<c>true</c>, with the missing objects of its path).
    /// </summary>
    public const string DeclareFix = "Declare";

    /// <summary>
    /// The fix of a required secret that is missing: its handle, with the automatic name (<c>{ "$SECRET": "(auto)" }</c>),
    /// is written at the path of the <see cref="FixArgument"/> (with the missing objects of its path).
    /// </summary>
    public const string ConfigureSecretFix = "ConfigureSecret";

    /// <summary>
    /// The fix of a remote that is an App without its other side (the remote is the <see cref="EditorProblemData.Path"/>):
    /// the App that it is gets the missing remote, whose key is the <see cref="FixArgument"/>
    /// (<see cref="ConfiguratorEditorService.AddReverseRemoteAsync"/>).
    /// </summary>
    public const string AddReverseRemoteFix = "AddReverseRemote";
}
