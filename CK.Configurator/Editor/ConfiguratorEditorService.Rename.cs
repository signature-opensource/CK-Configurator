using CK.Core;
using CK.Setup;
using CK.Transform.Core;
using CK.TypeScript.Transform;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace CK.Configurator;

public sealed partial class ConfiguratorEditorService
{
    /// <summary>
    /// Opens an item of the solution with the operating system: a folder in its file manager, a file with its application.
    /// The path of the item is resolved here: an arbitrary path is never opened (a program would run). The source file
    /// of a type of the local code is the one that its analysis has (the PDB of its assembly), a file of the folder of the
    /// solution only.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The view (its file is the "ViewFile").</param>
    /// <param name="item">
    /// "Folder", "ViewFile", "Builder", "BuilderProject", "App", "AppProject", "Host", "HostProject", "TypeSource" (the
    /// source file of a type of the local code) or "ModelSource" (the source file of its configuration model).
    /// </param>
    /// <param name="path">The path of the AppContext or of the App of the item, the full name of the type of the local code.</param>
    /// <returns>The awaitable.</returns>
    public async Task OpenItemAsync( IActivityMonitor monitor, string? view, string item, string? path )
    {
        string target;
        await _lock.WaitAsync().ConfigureAwait( false );
        try
        {
            CheckOpened();
            target = ResolveItem( monitor, view, item, path );
        }
        finally
        {
            _lock.Release();
        }
        if( !Directory.Exists( target ) && !File.Exists( target ) ) Throw.CKException( $"'{target}' doesn't exist." );
        monitor.Info( $"Opening '{target}'." );
        SystemOpen( target );
    }

    /// <summary>
    /// Gets or sets what opens an item with the operating system (the tests replace it: nothing is opened).
    /// </summary>
    internal Action<string> SystemOpen { get; set; } = OpenWithSystem;

    static void OpenWithSystem( string target )
    {
        // Windows: the shell opens a folder in the explorer, a file with the application of its extension.
        var info = OperatingSystem.IsWindows()
                    ? new ProcessStartInfo( target ) { UseShellExecute = true }
                    : new ProcessStartInfo( OperatingSystem.IsMacOS() ? "open" : "xdg-open" ) { ArgumentList = { target } };
        using var _ = Process.Start( info );
    }

    string ResolveItem( IActivityMonitor monitor, string? view, string item, string? path )
    {
        switch( item )
        {
            case "Folder": return _folder!;
            case "ViewFile": return (FindDocument( view ) ?? GetCentral()).FilePath;
            case "TypeSource" or "ModelSource": return ResolveLocalSource( monitor, item, path );
        }
        var central = ParseCentral( GetCentral().Text );
        if( item is "Builder" or "BuilderProject" )
        {
            var c = central.AppContexts.FirstOrDefault( c => AppContextPath( c ).Equals( path, _comparison ) )
                    ?? Throw.CKException<CentralAppContext>( $"The AppContext '{path}' doesn't exist." );
            return item == "Builder" ? Full( c.BuilderFolder ) : BuilderFile( c );
        }
        var app = central.AllApps.FirstOrDefault( a => DocumentPath( a ).Equals( path, _comparison ) )
                  ?? Throw.CKException<CentralApp>( $"The App '{path}' doesn't exist." );
        return item switch
        {
            "App" => Full( app.AppProjectFolder ),
            "AppProject" => ProjectFile( app.AppProjectFolder ),
            "Host" => Full( app.HostProjectFolder ),
            "HostProject" => ProjectFile( app.HostProjectFolder ),
            _ => Throw.CKException<string>( $"Unknown item '{item}': \"Folder\", \"ViewFile\", \"Builder\", \"BuilderProject\", \"App\", \"AppProject\", \"Host\", \"HostProject\", \"TypeSource\" or \"ModelSource\" are expected." )
        };
    }

    // The source file of a type of the local code (or of its configuration model): the path that its analysis has, a
    // file of the folder of the solution only.
    string ResolveLocalSource( IActivityMonitor monitor, string item, string? typeName )
    {
        var catalog = GetCatalog( monitor, EditorTree.Parse( GetCentral().Text ) ).Catalog
                      ?? Throw.CKException<Catalog.Catalog>( "The catalog of the solution is not opened." );
        var type = catalog.Packages.Where( p => p.IsLocal ).SelectMany( p => p.Types ).FirstOrDefault( t => t.FullName == typeName )
                   ?? Throw.CKException<Catalog.TypeAnalysis>( $"'{typeName}' is not a type of the local code." );
        var path = (item == "TypeSource" ? type.SourcePath : type.ConfigurationModelSourcePath)
                   ?? Throw.CKException<string>( item == "TypeSource"
                                                    ? $"'{typeName}' has no local source file (a deterministic build of its assembly)."
                                                    : $"The configuration model of '{typeName}' has no local source file (it is not a type of the local code)." );
        if( !IsInFolder( path, _folder! ) ) Throw.CKException( $"'{path}' is not in the folder of the solution: it is not opened." );
        return path;
    }

    // A NormalizedPath ('/' separated) as a full path of the system.
    static string Full( NormalizedPath p ) => Path.GetFullPath( p.Path );

    static string AppContextPath( CentralAppContext c ) => $"{CentralConfiguration.AppContextsKey}:{c.Name}";

    // The path of an App in the document ("AppContexts:Front:App"): its section path without the key of the root.
    internal static string DocumentPath( CentralApp app )
    {
        var root = app.AppContext.Central.Configuration.Path.ToString();
        var p = app.Configuration.Path.ToString();
        return p.StartsWith( root + ":", StringComparison.Ordinal ) ? p[(root.Length + 1)..] : p;
    }

    // The single App of an AppContext without "Name": it is named after its AppContext ("$Front").
    static bool IsNamedAfterAppContext( CentralApp app )
        => app.AppContext.Apps.Count == 1
           && DocumentPath( app ).EndsWith( ":App", StringComparison.OrdinalIgnoreCase )
           && app.Configuration["Name"] == null;

    /// <summary>
    /// Gets what renaming an AppContext or an App changes, without changing anything. Unsaved edits are fine: it is
    /// computed on the documents of the editor (what the save writes), the rename itself needs them saved.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="path">The path of the AppContext or of the App.</param>
    /// <param name="newName">The new name.</param>
    /// <param name="renameFolder">Whether the "RootPath" folder named after the AppContext is renamed too.</param>
    /// <returns>The impact.</returns>
    public async Task<EditorRenameImpact> GetRenameImpactAsync( IActivityMonitor monitor, string path, string newName, bool renameFolder )
    {
        await _lock.WaitAsync().ConfigureAwait( false );
        try
        {
            CheckOpened();
            var plan = PlanRename( monitor, path, newName, renameFolder );
            return ToImpact( plan );
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Renames an AppContext or an App: the folders and the files of its projects, their references (the <c>.slnx</c>, the
    /// <c>ProjectReference</c>s, the launch profile of a host), its entries in the central configuration and in the
    /// deployments and, when the name of a party changes, the references to it (the <c>"$Front"</c> values and keys).
    /// The build outputs ("obj" and "bin" folders) of the moved projects and the party manifest of a renamed host are deleted. The
    /// documents must be saved; a commit point is made first when the repository is dirty (git is the undo). When a move
    /// fails (a file is held by a process), the moves done are reverted.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="path">The path of the AppContext or of the App.</param>
    /// <param name="newName">The new name.</param>
    /// <param name="renameFolder">Whether the "RootPath" folder named after the AppContext is renamed too.</param>
    /// <returns>The state of the central view.</returns>
    public Task<EditorSnapshot> RenameAsync( IActivityMonitor monitor, string path, string newName, bool renameFolder )
    {
        return RunAsync( monitor, null, () =>
        {
            CheckStructuralEdit( monitor, catalogRequired: false );
            Execute( monitor, PlanRename( monitor, path, newName, renameFolder ), $"Before renaming '{path}' to '{newName}' (the configurator)." );
            return null;
        } );
    }

    /// <summary>
    /// Gets what renaming the domain of the solution changes, without changing anything. Unsaved edits are fine (see
    /// <see cref="GetRenameImpactAsync"/>).
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="domain">The new "Domain".</param>
    /// <param name="globalDomainPrefix">The new "GlobalDomainPrefix", null for none.</param>
    /// <returns>The impact.</returns>
    public async Task<EditorRenameImpact> GetDomainRenameImpactAsync( IActivityMonitor monitor, string domain, string? globalDomainPrefix )
    {
        await _lock.WaitAsync().ConfigureAwait( false );
        try
        {
            CheckOpened();
            return ToImpact( PlanDomainRename( monitor, domain, globalDomainPrefix ) );
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Renames the domain of the solution: its "Domain" and "GlobalDomainPrefix" in the central configuration and, when the
    /// prefix of the projects of the Apps changes, their projects and their references (as <see cref="RenameAsync"/> moves
    /// the projects of an App). The full name of every party changes with the domain; their development state is left as
    /// is. The documents must be saved; a commit point is made first when the repository is dirty (git is the undo).
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="domain">The new "Domain".</param>
    /// <param name="globalDomainPrefix">The new "GlobalDomainPrefix", null for none.</param>
    /// <returns>The state of the central view.</returns>
    public Task<EditorSnapshot> RenameDomainAsync( IActivityMonitor monitor, string domain, string? globalDomainPrefix )
    {
        return RunAsync( monitor, null, () =>
        {
            CheckStructuralEdit( monitor, catalogRequired: false );
            Execute( monitor, PlanDomainRename( monitor, domain, globalDomainPrefix ), $"Before renaming the domain to '{domain}' (the configurator)." );
            return null;
        } );
    }

    static EditorRenameImpact ToImpact( RenamePlan plan )
        => new EditorRenameImpact( plan.Error, plan.NewPath, plan.CanRenameFolder, plan.Party, plan.NewParty, plan.FullNameChanges, plan.Changes );

    // Does a rename: the moves, the deletes, the writes, then the documents.
    void Execute( IActivityMonitor monitor, RenamePlan plan, string commitMessage )
    {
        if( plan.Error != null ) Throw.CKException( plan.Error );
        CommitPoint( commitMessage );
        // A running check of the Builders holds files of the projects.
        _check.Stop();
        Move( monitor, plan.Moves );
        foreach( var d in plan.Deletes )
        {
            if( Directory.Exists( d ) ) DeleteFolders( monitor, new NormalizedPath( d ) );
            else if( File.Exists( d ) ) File.Delete( d );
        }
        foreach( var (file, text) in plan.Writes )
        {
            File.WriteAllText( file, text );
            monitor.Trace( $"Written '{file}'." );
        }
        foreach( var (d, text) in plan.Documents ) WriteCentral( monitor, d, text, reload: false );
        Load( monitor, _folder! );
        StartCheck( monitor );
    }

    // Moves the folders and the files in order. On a failure, the moves done are reverted.
    static void Move( IActivityMonitor monitor, IReadOnlyList<(string From, string To)> moves )
    {
        var done = new List<(string From, string To)>();
        try
        {
            foreach( var m in moves )
            {
                MoveOne( m.From, m.To );
                done.Add( m );
                monitor.Info( $"Moved '{m.From}' to '{m.To}'." );
            }
        }
        catch( Exception ex ) when( ex is IOException or UnauthorizedAccessException )
        {
            for( int i = done.Count - 1; i >= 0; --i )
            {
                try
                {
                    MoveOne( done[i].To, done[i].From );
                }
                catch( Exception revert )
                {
                    monitor.Error( $"Unable to move '{done[i].To}' back to '{done[i].From}'.", revert );
                }
            }
            Throw.CKException( $"The rename failed, nothing is renamed: {ex.Message} (a process may hold a file: a running host, a build, an IDE)." );
        }

        static void MoveOne( string from, string to )
        {
            // A process that just exited (a build, an IDE) may still hold a file for a moment.
            for( int attempt = 1; ; ++attempt )
            {
                try
                {
                    if( Directory.Exists( from ) ) Directory.Move( from, to );
                    else File.Move( from, to );
                    return;
                }
                catch( Exception ex ) when( attempt < 4 && ex is IOException or UnauthorizedAccessException )
                {
                    System.Threading.Thread.Sleep( 300 * attempt );
                }
            }
        }
    }

    // A rename: what it changes (for the impact) and what it does.
    sealed class RenamePlan
    {
        public string? Error;
        public string? NewPath;
        public bool CanRenameFolder;
        public string? Party;
        public string? NewParty;
        public int FullNameChanges;
        public readonly List<EditorRenameChange> Changes = new();
        // The folders and the files to move, in order (a path is the one at the time of its move).
        public readonly List<(string From, string To)> Moves = new();
        // The folders and the files to delete, once moved.
        public readonly List<string> Deletes = new();
        // The files to write (their path once moved).
        public readonly List<(string File, string Text)> Writes = new();
        public readonly List<(Document Document, string Text)> Documents = new();

        public RenamePlan Fail( string error )
        {
            Error = error;
            return this;
        }
    }

    // The plan of a rename: on the documents of the editor (the rename checks first that they are saved, CheckStructuralEdit).
    RenamePlan PlanRename( IActivityMonitor monitor, string path, string newName, bool renameFolder )
    {
        var plan = new RenamePlan();
        var central = TryParseCentral( GetCentral().Text, out var parseError );
        if( central == null ) return plan.Fail( $"The central configuration is invalid: {parseError}" );
        path = (path ?? "").Trim();
        newName = (newName ?? "").Trim().TrimStart( '$' );
        var appContext = central.AppContexts.FirstOrDefault( c => AppContextPath( c ).Equals( path, _comparison ) );
        CentralApp? renamedApp = null;
        if( appContext == null )
        {
            renamedApp = central.AllApps.FirstOrDefault( a => DocumentPath( a ).Equals( path, _comparison ) );
            if( renamedApp == null ) return plan.Fail( $"'{path}' is neither an AppContext nor an App." );
            // The single App named after its AppContext is renamed with it.
            if( IsNamedAfterAppContext( renamedApp ) )
            {
                appContext = renamedApp.AppContext;
                renamedApp = null;
            }
        }
        if( !_name.IsMatch( newName ) ) return plan.Fail( $"Invalid name '{newName}': letters, digits, '_' and '-'." );
        bool contextRenamed = appContext != null;
        appContext ??= renamedApp!.AppContext;
        if( contextRenamed )
        {
            if( appContext.Name.Equals( newName, StringComparison.OrdinalIgnoreCase ) ) return plan.Fail( "The new name is the current one (a change of case is not a rename)." );
            if( central.AppContexts.Any( c => c.Name.Equals( newName, _comparison ) ) ) return plan.Fail( $"The AppContext '{newName}' already exists." );
            renamedApp = appContext.Apps.FirstOrDefault( IsNamedAfterAppContext );
            plan.NewPath = $"{CentralConfiguration.AppContextsKey}:{newName}";
        }
        if( renamedApp != null )
        {
            plan.Party = renamedApp.Name;
            // The segments of the relative domain of the party ("Customers.$Acme") are kept.
            int iDollar = renamedApp.Name.IndexOf( '$' );
            plan.NewParty = (iDollar > 0 ? renamedApp.Name[..iDollar] : "") + '$' + newName;
            if( plan.Party.Equals( plan.NewParty, StringComparison.OrdinalIgnoreCase ) ) return plan.Fail( "The new name is the current one (a change of case is not a rename)." );
            if( central.AllApps.Any( a => a != renamedApp && a.Name.Equals( plan.NewParty, _comparison ) ) ) return plan.Fail( $"The App '{plan.NewParty}' already exists." );
            if( !contextRenamed )
            {
                var appPath = DocumentPath( renamedApp );
                plan.NewPath = appPath.EndsWith( ":App", StringComparison.OrdinalIgnoreCase )
                                ? appPath
                                : $"{AppContextPath( appContext )}:Apps:{plan.NewParty}";
            }
        }

        // The "RootPath" folder, when it is named after the AppContext (and holds no other AppContext).
        var folder = Full( appContext.Folder );
        var rootSegments = appContext.RootPath.Split( '/', StringSplitOptions.RemoveEmptyEntries );
        plan.CanRenameFolder = contextRenamed
                               && rootSegments.Length > 0
                               && rootSegments[^1].Equals( appContext.Name, StringComparison.OrdinalIgnoreCase )
                               && !central.AppContexts.Any( c => c != appContext && IsInFolder( Full( c.Folder ), folder ) );
        bool moveFolder = renameFolder && plan.CanRenameFolder;
        var newFolder = moveFolder ? Path.Combine( Path.GetDirectoryName( folder )!, newName ) : folder;
        var newRootPath = moveFolder ? string.Join( '/', rootSegments[..^1].Append( newName ) ) : null;
        if( moveFolder )
        {
            if( Directory.Exists( newFolder ) ) return plan.Fail( $"The folder '{newFolder}' already exists." );
            plan.Moves.Add( (folder, newFolder) );
            plan.Changes.Add( new EditorRenameChange( "Move", folder, newFolder ) );
        }
        // Where a path of the AppContext folder is once it is renamed.
        string Relocate( string p ) => moveFolder && IsInFolder( p, folder ) ? Path.Combine( newFolder, Path.GetRelativePath( folder, p ) ) : p;

        // The projects: the Builder and the projects of the renamed App (named after the party without its '$').
        var apps = new List<(CentralApp, string, string)>();
        if( renamedApp != null )
        {
            var bare = plan.NewParty!.Replace( "$", "" );
            apps.Add( (renamedApp, central.RelativeDomain is string d ? $"{d}.{bare}" : bare, newFolder) );
        }
        PlanProjects( monitor,
                      plan,
                      Relocate,
                      contextRenamed && Directory.Exists( appContext.BuilderFolder ) ? (BuilderFile( appContext ), Path.Combine( newFolder, $"{newName}.Builder" )) : null,
                      apps,
                      contextRenamed ? ($"/{appContext.Name}/", $"/{newName}/") : null );
        if( plan.Error != null ) return plan;
        // The development state of the party (its keys, what it knows of the others) is not renamed.
        if( renamedApp != null && central.Domain != null )
        {
            var store = Path.Combine( [_folder!, "#Dev", "Store", "#Dev", .. central.Domain.Split( '/' ), plan.Party!] );
            if( Directory.Exists( store ) ) plan.Changes.Add( new EditorRenameChange( "Left", store, null ) );
        }

        // The remotes that are the renamed App and are keyed by its remote key ("Jobs", a fleet "Jobs-{Name}") follow it:
        // a remote is the App by its party name (EditorParties, in the view of each document).
        string? renamedAppPath = null, oldRemoteKey = null, newRemoteKey = null;
        if( renamedApp != null )
        {
            renamedAppPath = DocumentPath( renamedApp );
            var party = PartyOf( null, EditorTree.Parse( GetCentral().Text ).Flatten( withOrigin: false ) );
            var oldName = party.Party[1..];
            if( party.RemoteKey.StartsWith( oldName, StringComparison.OrdinalIgnoreCase ) )
            {
                oldRemoteKey = party.RemoteKey;
                newRemoteKey = newName + party.RemoteKey[oldName.Length..];
            }
        }
        EditorPartyData PartyOf( string? view, IReadOnlyList<EditorNodeData> nodes )
            => EditorParties.Compute( central, view, nodes ).Parties.First( p => p.AppPath.Equals( renamedAppPath, _comparison ) );

        // The documents: the central configuration, then the deployments.
        foreach( var d in _documents.Where( d => d.Name == null || d.Text.Length > 0 ) )
        {
            var text = d.Text;
            var document = Path.GetRelativePath( _folder!, d.FilePath ).Replace( Path.DirectorySeparatorChar, '/' );
            void Edit( string change, Func<SourceCodeEditor, bool> edit )
            {
                text = Apply( monitor, text, edit );
                plan.Changes.Add( new EditorRenameChange( "Entry", document, change ) );
            }
            var tree = EditorTree.Parse( text );
            if( contextRenamed )
            {
                var contextPath = AppContextPath( appContext );
                if( tree.Find( contextPath ) != null )
                {
                    Edit( $"{contextPath} → {newName}", e => e.RenameJsonProperty( monitor, contextPath, newName, _comparison ) );
                    if( newRootPath != null && d.Name == null )
                    {
                        Edit( $"RootPath: \"{appContext.RootPath}\" → \"{newRootPath}\"",
                              e => e.EnsureJsonValue( monitor, $"{CentralConfiguration.AppContextsKey}:{newName}:{CentralConfiguration.RootPathKey}", JsonSerializer.Serialize( newRootPath ), _comparison ) );
                    }
                }
                // The AppContexts that a deployment deploys.
                const string deployed = "Deployment:AppContexts";
                if( tree.Find( deployed ) is { Kind: "Array" } )
                {
                    int count = 0;
                    text = Apply( monitor, text, e => e.ReplaceJsonStrings( monitor, deployed, s => s.Equals( appContext.Name, _comparison ) ? newName : null, out count, _comparison ) );
                    if( count > 0 ) plan.Changes.Add( new EditorRenameChange( "Entry", document, $"{deployed}: \"{appContext.Name}\" → \"{newName}\"" ) );
                }
            }
            else if( renamedApp != null && d.Name == null )
            {
                var appPath = DocumentPath( renamedApp );
                if( appPath.EndsWith( ":App", StringComparison.OrdinalIgnoreCase ) )
                {
                    Edit( $"{appPath}:Name → \"{plan.NewParty}\"", e => e.SetJsonValue( monitor, $"{appPath}:Name", JsonSerializer.Serialize( plan.NewParty ), _comparison ) );
                }
            }
            if( renamedApp != null )
            {
                if( oldRemoteKey != null )
                {
                    var nodes = d.Name == null ? EditorTree.Parse( d.Text ).Flatten( withOrigin: false ) : GetMergedTree( d ).Flatten( withOrigin: true );
                    var own = EditorTree.Parse( text );
                    foreach( var r in PartyOf( d.Name, nodes ).RemotePaths )
                    {
                        if( !r.EndsWith( ':' + oldRemoteKey, StringComparison.OrdinalIgnoreCase ) || own.Find( r ) == null ) continue;
                        Edit( $"{r} → {newRemoteKey}", e => e.RenameJsonProperty( monitor, r, newRemoteKey!, _comparison ) );
                    }
                }
                // The keys named after the party (its entry in "Apps", "Deployment:Apps"...), the deepest first.
                var keys = new List<string>();
                CollectKeys( EditorTree.Parse( text ).Root, "", plan.Party!, keys );
                foreach( var k in keys.OrderByDescending( k => k.Length ) )
                {
                    Edit( $"{k} → {plan.NewParty}", e => e.RenameJsonProperty( monitor, k, plan.NewParty!, _comparison ) );
                }
                // The values that name the party (a "PartyName" of a remote...).
                int count = 0;
                text = Apply( monitor, text, e => e.ReplaceJsonStrings( monitor, "", s => s.Equals( plan.Party, _comparison ) ? plan.NewParty : null, out count, _comparison ) );
                if( count > 0 ) plan.Changes.Add( new EditorRenameChange( "Entry", document, $"\"{plan.Party}\" → \"{plan.NewParty}\" ({count})" ) );
            }
            if( text != d.Text ) plan.Documents.Add( (d, text) );
        }
        // The central configuration is written last: it reads the solution again.
        plan.Documents.Sort( ( a, b ) => (a.Document.Name == null ? 1 : 0) - (b.Document.Name == null ? 1 : 0) );
        return plan;

        static void CollectKeys( List<EditorTree.Node>? nodes, string prefix, string name, List<string> keys )
        {
            if( nodes == null ) return;
            foreach( var n in nodes )
            {
                var p = prefix.Length == 0 ? n.Name : $"{prefix}:{n.Name}";
                if( n.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) ) keys.Add( p );
                CollectKeys( n.Children, p, name, keys );
            }
        }
    }

    // The moves of projects (a Builder, the App and Host projects of Apps, in their AppContext folder once moved) and the
    // updates of their references: the .slnx (a renamed folder of the .slnx follows), the ProjectReferences of the
    // projects of the solution, the launch profiles of the hosts. The party manifests of the renamed hosts are deleted.
    void PlanProjects( IActivityMonitor monitor,
                       RenamePlan plan,
                       Func<string, string> relocate,
                       (string OldFile, string NewFolder)? builder,
                       IReadOnlyList<(CentralApp App, string NewProjectName, string ContextFolder)> apps,
                       (string Old, string New)? slnxFolder )
    {
        // The projects: their file (before) and their file (after).
        var projects = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
        void MoveProject( string oldFile, string newProjectFolder )
        {
            var oldFolder = Path.GetDirectoryName( oldFile )!;
            var newFile = Path.Combine( newProjectFolder, Path.GetFileName( newProjectFolder ) + ".csproj" );
            if( Directory.Exists( newProjectFolder ) && !newProjectFolder.Equals( relocate( oldFolder ), StringComparison.OrdinalIgnoreCase ) )
            {
                plan.Error ??= $"The folder '{newProjectFolder}' already exists.";
                return;
            }
            projects.Add( oldFile, newFile );
            plan.Moves.Add( (relocate( oldFolder ), newProjectFolder) );
            plan.Changes.Add( new EditorRenameChange( "Move", oldFolder, newProjectFolder ) );
            if( File.Exists( oldFile ) )
            {
                plan.Moves.Add( (Path.Combine( newProjectFolder, Path.GetFileName( oldFile ) ), newFile) );
                plan.Changes.Add( new EditorRenameChange( "Move", Path.GetFileName( oldFile ), Path.GetFileName( newFile ) ) );
            }
            // The build outputs are named after the project: the old assemblies would stay next to the new ones (a Builder
            // loads the assemblies of its folder).
            foreach( var output in new[] { "obj", "bin" } )
            {
                var o = Path.Combine( oldFolder, output );
                if( Directory.Exists( o ) )
                {
                    plan.Deletes.Add( Path.Combine( newProjectFolder, output ) );
                    plan.Changes.Add( new EditorRenameChange( "Delete", o, null ) );
                }
            }
        }
        if( builder is { } b ) MoveProject( b.OldFile, b.NewFolder );
        // The renamed hosts: their App, their project name before and after.
        var hosts = new List<(CentralApp App, string OldName, string NewName)>();
        foreach( var (app, newProjectName, contextFolder) in apps )
        {
            foreach( var (key, suffix) in new[] { ("AppProject", ".App"), ("HostProject", ".Host") } )
            {
                var projectFolder = Full( suffix == ".App" ? app.AppProjectFolder : app.HostProjectFolder );
                if( app.Configuration[key] != null )
                {
                    plan.Changes.Add( new EditorRenameChange( "Kept", projectFolder, $"\"{key}\"" ) );
                    continue;
                }
                if( !Directory.Exists( projectFolder ) ) continue;
                var newProjectFolder = Path.Combine( contextFolder, newProjectName + suffix );
                if( newProjectFolder.Equals( relocate( projectFolder ), StringComparison.OrdinalIgnoreCase ) ) continue;
                if( suffix == ".Host" ) hosts.Add( (app, Path.GetFileName( projectFolder ), Path.GetFileName( newProjectFolder )) );
                MoveProject( ProjectFile( new NormalizedPath( projectFolder ) ), newProjectFolder );
            }
        }
        if( plan.Error != null ) return;

        // The references: the .slnx, the ProjectReferences of the projects of the solution, the launch profile of a host.
        string NewProjectFile( string file ) => projects.TryGetValue( file, out var n ) ? n : relocate( file );
        var slnx = FindSolutionFile();
        var solutionProjects = new List<string>();
        if( slnx != null )
        {
            var text = File.ReadAllText( slnx );
            solutionProjects.AddRange( SolutionFiles.GetSlnxProjects( text ).Select( p => Path.GetFullPath( Path.Combine( _folder!, p ) ) ) );
            var moved = solutionProjects.Where( p => !NewProjectFile( p ).Equals( p, StringComparison.OrdinalIgnoreCase ) ).ToList();
            if( moved.Count > 0 )
            {
                var folders = moved.Select( p => SolutionFiles.FindSlnxFolder( text, Path.GetRelativePath( _folder!, p ) ) ).ToList();
                var newText = SolutionFiles.RemoveSlnxProjects( monitor, text, moved.Select( p => Path.GetRelativePath( _folder!, p ) ) );
                foreach( var g in moved.Zip( folders ).GroupBy( m => m.Second, StringComparer.OrdinalIgnoreCase ) )
                {
                    var folder = g.Key;
                    if( slnxFolder is { } f && folder != null && folder.Equals( f.Old, StringComparison.OrdinalIgnoreCase ) ) folder = f.New;
                    newText = SolutionFiles.AddSlnxProjects( monitor, newText, folder, g.Select( m => Path.GetRelativePath( _folder!, NewProjectFile( m.First ) ) ) );
                }
                plan.Writes.Add( (slnx, newText) );
                plan.Changes.Add( new EditorRenameChange( "References", slnx, null ) );
            }
        }
        foreach( var project in solutionProjects.Union( projects.Keys, StringComparer.OrdinalIgnoreCase ) )
        {
            if( !File.Exists( project ) ) continue;
            var text = File.ReadAllText( project );
            var updated = text;
            var oldProjectFolder = Path.GetDirectoryName( project )!;
            var newProjectFolder = Path.GetDirectoryName( NewProjectFile( project ) )!;
            foreach( var include in ProjectFileEditor.GetProjectReferences( text ) )
            {
                var target = Path.GetFullPath( Path.Combine( oldProjectFolder, include.Replace( '\\', Path.DirectorySeparatorChar ) ) );
                var newInclude = SolutionFiles.RelativeProjectPath( newProjectFolder, NewProjectFile( target ) );
                if( !newInclude.Equals( include.Replace( '/', '\\' ), StringComparison.OrdinalIgnoreCase ) )
                {
                    updated = ProjectFileEditor.ReplaceProjectReference( monitor, updated, include, newInclude ) ?? updated;
                }
            }
            if( updated != text )
            {
                plan.Writes.Add( (NewProjectFile( project ), updated) );
                plan.Changes.Add( new EditorRenameChange( "References", project, null ) );
            }
        }
        foreach( var (app, oldHostName, newHostName) in hosts )
        {
            var settings = Path.Combine( Full( app.HostProjectFolder ), "Properties", "launchSettings.json" );
            if( File.Exists( settings ) )
            {
                var text = File.ReadAllText( settings );
                if( EditorTree.Parse( text ).Find( $"profiles:{oldHostName}" ) != null )
                {
                    plan.Writes.Add( (Path.Combine( Path.GetDirectoryName( NewProjectFile( ProjectFile( app.HostProjectFolder ) ) )!, "Properties", "launchSettings.json" ),
                                      Apply( monitor, text, e => e.RenameJsonProperty( monitor, ["profiles", oldHostName], newHostName, _comparison ) )) );
                    plan.Changes.Add( new EditorRenameChange( "References", settings, null ) );
                }
            }
            // The party manifest of the host ("#Dev/Parties"): written again by the build of the Builder.
            var manifest = Path.Combine( _folder!, "#Dev", "Parties", oldHostName + ".json" );
            if( File.Exists( manifest ) )
            {
                plan.Deletes.Add( manifest );
                plan.Changes.Add( new EditorRenameChange( "Delete", manifest, null ) );
            }
        }
    }

    // The plan of a domain rename: on the documents of the editor (the rename checks first that they are saved).
    RenamePlan PlanDomainRename( IActivityMonitor monitor, string domain, string? globalDomainPrefix )
    {
        var plan = new RenamePlan();
        var central = TryParseCentral( GetCentral().Text, out var parseError );
        if( central == null ) return plan.Fail( $"The central configuration is invalid: {parseError}" );
        domain = (domain ?? "").Trim().Trim( '/' );
        var prefix = string.IsNullOrWhiteSpace( globalDomainPrefix ) ? null : globalDomainPrefix.Trim().Trim( '/' );
        if( !IsValidDomain( domain ) )
        {
            return plan.Fail( $"Invalid domain '{domain}': '/' separated names (letters, digits, '_' and '-'), \"Acme/Europe/Paris\"." );
        }
        if( prefix != null
            && !domain.Equals( prefix, StringComparison.OrdinalIgnoreCase )
            && !domain.StartsWith( prefix + '/', StringComparison.OrdinalIgnoreCase ) )
        {
            return plan.Fail( $"Invalid prefix '{prefix}': the domain '{domain}' or one of its first names is expected." );
        }
        var oldDomain = central.Domain;
        var oldPrefix = central.Configuration[CentralConfiguration.GlobalDomainPrefixKey];
        bool domainChanged = !domain.Equals( oldDomain, StringComparison.Ordinal );
        bool prefixChanged = !string.Equals( prefix, oldPrefix, StringComparison.Ordinal );
        if( !domainChanged && !prefixChanged ) return plan.Fail( "The domain and its prefix are the current ones." );
        if( (domainChanged && domain.Equals( oldDomain, StringComparison.OrdinalIgnoreCase ))
            || (prefixChanged && string.Equals( prefix, oldPrefix, StringComparison.OrdinalIgnoreCase )) )
        {
            return plan.Fail( "A change of case is not a rename." );
        }
        if( domainChanged )
        {
            // A deployment under a domain path that spells the new domain would be an error.
            foreach( var f in CentralDeployment.DiscoverFolders( new NormalizedPath( _folder! ), oldDomain ) )
            {
                if( f.Error == null && CentralDeployment.ValidateName( f.Name, domain, out _, out _ ) != null )
                {
                    return plan.Fail( $"The deployment '{f.Name}' spells the domain '{domain}': move or rename it first." );
                }
            }
            plan.FullNameChanges = central.AllApps.Count();
        }

        // The projects of the Apps are named after the domain without its prefix.
        var relative = prefix == null ? domain : domain.Length == prefix.Length ? "" : domain[(prefix.Length + 1)..];
        var projectPrefix = relative.Length > 0 ? relative.Replace( '/', '.' ) : null;
        var apps = new List<(CentralApp, string, string)>();
        if( !string.Equals( projectPrefix, central.RelativeDomain, StringComparison.Ordinal ) )
        {
            foreach( var app in central.AllApps )
            {
                var bare = app.Name.Replace( "$", "" );
                apps.Add( (app, projectPrefix != null ? $"{projectPrefix}.{bare}" : bare, Full( app.AppContext.Folder )) );
            }
        }
        PlanProjects( monitor, plan, p => p, null, apps, null );
        if( plan.Error != null ) return plan;
        // The development state of the parties (their keys, what they know of the others) is not renamed.
        if( domainChanged && oldDomain != null )
        {
            var store = Path.Combine( [_folder!, "#Dev", "Store", "#Dev", .. oldDomain.Split( '/' )] );
            if( Directory.Exists( store ) ) plan.Changes.Add( new EditorRenameChange( "Left", store, null ) );
        }

        // The central configuration.
        var c = GetCentral();
        var document = Path.GetRelativePath( _folder!, c.FilePath ).Replace( Path.DirectorySeparatorChar, '/' );
        var text = c.Text;
        if( domainChanged )
        {
            text = Apply( monitor, text, e => e.EnsureJsonValue( monitor, CentralConfiguration.DomainKey, JsonSerializer.Serialize( domain ), _comparison ) );
            plan.Changes.Add( new EditorRenameChange( "Entry", document, $"{CentralConfiguration.DomainKey}: \"{oldDomain}\" → \"{domain}\"" ) );
        }
        if( prefixChanged )
        {
            text = prefix == null
                    ? Apply( monitor, text, e => e.RemoveJsonProperty( monitor, CentralConfiguration.GlobalDomainPrefixKey, _comparison ) )
                    : Apply( monitor, text, e => e.EnsureJsonValue( monitor, CentralConfiguration.GlobalDomainPrefixKey, JsonSerializer.Serialize( prefix ), _comparison, after: CentralConfiguration.DomainKey ) );
            plan.Changes.Add( new EditorRenameChange( "Entry", document, $"{CentralConfiguration.GlobalDomainPrefixKey}: {Quote( oldPrefix )} → {Quote( prefix )}" ) );
        }
        plan.Documents.Add( (c, text) );
        return plan;

        static string Quote( string? s ) => s == null ? "(none)" : $"\"{s}\"";

        // As the central configuration reads it: '/' separated names (no '.': the projects map '/' to '.').
        static bool IsValidDomain( string s ) => s.Split( '/' ).All( p => p.Length > 0 && p.All( c => char.IsAsciiLetterOrDigit( c ) || c == '_' || c == '-' ) );
    }

    static bool IsInFolder( string path, string folder )
    {
        var rel = Path.GetRelativePath( folder, path );
        return rel == "." || (!rel.StartsWith( "..", StringComparison.Ordinal ) && !Path.IsPathRooted( rel ));
    }
}

/// <summary>
/// What a rename changes (<see cref="ConfiguratorEditorService.GetRenameImpactAsync"/>).
/// </summary>
/// <param name="Error">Why the rename is impossible, null when it can be done.</param>
/// <param name="NewPath">The path of the renamed item once renamed.</param>
/// <param name="CanRenameFolder">Whether the "RootPath" folder is named after the AppContext.</param>
/// <param name="Party">The party whose name changes, null when none.</param>
/// <param name="NewParty">The new name of the party.</param>
/// <param name="FullNameChanges">The number of parties whose full name changes (a rename of the domain).</param>
/// <param name="Changes">The changes, in order.</param>
public sealed record EditorRenameImpact( string? Error,
                                         string? NewPath,
                                         bool CanRenameFolder,
                                         string? Party,
                                         string? NewParty,
                                         int FullNameChanges,
                                         IReadOnlyList<EditorRenameChange> Changes );

/// <summary>
/// A change of a rename.
/// </summary>
/// <param name="Kind">"Move", "Entry", "References", "Delete", "Kept" or "Left".</param>
/// <param name="From">The path (a folder, a file, a document).</param>
/// <param name="To">The new path or the change.</param>
public sealed record EditorRenameChange( string Kind, string From, string? To );
