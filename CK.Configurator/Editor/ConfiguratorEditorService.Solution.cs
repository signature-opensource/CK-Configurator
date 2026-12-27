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
using System.Text.RegularExpressions;

namespace CK.Configurator;

// The solution itself (D6): its creation, its AppContexts and its Apps. These commands write the files at once (git is
// their undo: a removal makes a commit point first when the repository is dirty); the documents are read again (the
// undo history restarts) and the Builders check the configuration (their restore uses the feeds of the solution).
public sealed partial class ConfiguratorEditorService
{
    static readonly Regex _name = new( "^[A-Za-z0-9_-]+$", RegexOptions.CultureInvariant );

    /// <summary>
    /// Creates a solution in a new (or empty) folder and opens it: its <c>.slnx</c>, its <c>ckonf.jsonc</c> (its domain,
    /// the source of its catalog, no AppContext), its <c>nuget.config</c> (the feeds of the profile, never a credential),
    /// <c>global.json</c>, <c>Directory.Build.props</c> and <c>.gitignore</c>; then <c>git init</c> and a first commit. The
    /// catalog must be opened: the versions of its profile are the ones of the packages.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="folder">The folder of the solution: it doesn't exist or it is empty.</param>
    /// <param name="domain">The domain of the solution ("Acme/Shop": '/' separated segments).</param>
    /// <param name="globalDomainPrefix">
    /// The prefix of the domain that the names of the projects leave out: the domain or one of its prefixes, the domain
    /// itself when null (the projects are named after their party).
    /// </param>
    /// <param name="world">The World of the catalog.</param>
    /// <param name="version">The version of its profile.</param>
    /// <returns>The state of the opened solution.</returns>
    public System.Threading.Tasks.Task<EditorSnapshot> CreateSolutionAsync( IActivityMonitor monitor,
                                                                           string folder,
                                                                           string domain,
                                                                           string? globalDomainPrefix,
                                                                           string world,
                                                                           string version )
    {
        return RunAsync( monitor, null, () =>
        {
            Throw.CheckNotNullOrWhiteSpaceArgument( folder );
            var full = Path.GetFullPath( folder.Trim() );
            if( Directory.Exists( full ) && Directory.EnumerateFileSystemEntries( full ).Any() )
            {
                Throw.CKException( $"The folder '{full}' is not empty: a solution is created in a new or empty folder." );
            }
            var source = CheckNewSolution( ref domain, ref globalDomainPrefix, world, version ).Source;
            Directory.CreateDirectory( full );
            var name = Path.GetFileName( full.TrimEnd( Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar ) );
            WriteNewFile( monitor, Path.Combine( full, name + ".slnx" ), SolutionFiles.Slnx() );
            WriteNewFile( monitor, Path.Combine( full, CK.Packaging.Abstractions.CKonfFile.FileName ), SolutionFiles.Central( domain, globalDomainPrefix!, world, version ) );
            WriteNewFile( monitor, Path.Combine( full, "nuget.config" ), SolutionFiles.NuGetConfig( source.Feeds ) );
            WriteNewFile( monitor, Path.Combine( full, "global.json" ), SolutionFiles.GlobalJson() );
            WriteNewFile( monitor, Path.Combine( full, "Directory.Build.props" ), SolutionFiles.DirectoryBuildProps() );
            WriteNewFile( monitor, Path.Combine( full, ".gitignore" ), SolutionFiles.GitIgnore() );
            var gitProblem = Git( full, "init" ) is { Success: false } init
                                ? $"'git init' failed: {init.Output}"
                                : CommitAll( full, "Created by the configurator." );
            Load( monitor, full );
            if( gitProblem != null )
            {
                monitor.Warn( gitProblem );
                _folderProblems.Add( new EditorProblemData( "", "Warning", $"The solution is created but not committed: {gitProblem}" ) );
            }
            monitor.Info( $"Created the solution '{full}'." );
            return null;
        } );
    }

    /// <summary>
    /// Creates a solution in a new repository of a CKli stack and opens it (CL1-CL9): "ckli repo create" creates the
    /// remote repository, adds it to the default World (a commit of the Stack repository, pushed later by "ckli push")
    /// and clones it in its folder, on the "dev/" branch of its root branch; "ckli issue --fix" brings the common files of
    /// the stack (its <c>.slnx</c>, <c>Directory.Build.props</c>, <c>global.json</c>, <c>.gitignore</c>,
    /// <c>nuget.config</c>...). The configurator then writes only the <c>ckonf.jsonc</c> (in the <c>.slnx</c>) and commits
    /// it. The catalog must be opened: the versions of its profile are the ones of the packages.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="stackPath">The folder of the stack.</param>
    /// <param name="worldFolder">The folder of the repository in the World, relative to the stack folder ("" or "Sample").</param>
    /// <param name="repositoryUrl">The URL of the repository to create (its last part is its name).</param>
    /// <param name="domain">The domain of the solution ("Acme/Shop": '/' separated segments).</param>
    /// <param name="globalDomainPrefix">The prefix of the domain that the names of the projects leave out (the domain when null).</param>
    /// <param name="world">The World of the catalog.</param>
    /// <param name="version">The version of its profile.</param>
    /// <returns>The state of the opened solution.</returns>
    public System.Threading.Tasks.Task<EditorSnapshot> CreateCKliSolutionAsync( IActivityMonitor monitor,
                                                                               string stackPath,
                                                                               string? worldFolder,
                                                                               string repositoryUrl,
                                                                               string domain,
                                                                               string? globalDomainPrefix,
                                                                               string world,
                                                                               string version )
    {
        return RunAsync( monitor, null, () =>
        {
            Throw.CheckNotNullOrWhiteSpaceArgument( stackPath );
            CheckNewSolution( ref domain, ref globalDomainPrefix, world, version );
            if( CKli.CheckVersion( out _ ) is { } ckliProblem ) Throw.CKException( ckliProblem );
            var ckliWorld = CKli.GetWorld( Path.GetFullPath( stackPath.Trim() ) );
            var folder = CKli.CheckNewRepository( ckliWorld, worldFolder, repositoryUrl, out var name );
            repositoryUrl = repositoryUrl.Trim();
            var repositoryFolder = Path.Combine( folder, name );
            // A new folder of the World is created for CKli to run in it (removed when CKli fails).
            var created = new List<string>();
            for( var d = folder; !Directory.Exists( d ); d = Path.GetDirectoryName( d )! ) created.Add( d );
            Directory.CreateDirectory( folder );
            using( monitor.OpenInfo( $"Creating the repository '{repositoryUrl}' in '{folder}' (ckli repo create)." ) )
            {
                var r = CKli.Run( folder, "repo", "create", repositoryUrl, "--ckli-screen", "no-color" );
                monitor.Info( $"{r.Output}{Environment.NewLine}{r.Error}".Trim() );
                if( !r.Success )
                {
                    foreach( var d in created.Where( d => Directory.Exists( d ) && !Directory.EnumerateFileSystemEntries( d ).Any() ) ) Directory.Delete( d );
                    // CKli can fail after the creation of the repository (its first push): it is then in the World.
                    var state = Directory.Exists( repositoryFolder )
                                    ? $"CKli failed after it cloned the repository in '{repositoryFolder}' (see its output): the configurator writes nothing in it."
                                    : "Nothing is written.";
                    Throw.CKException( $"'ckli repo create {repositoryUrl}' failed. {state}{Environment.NewLine}{r.Output}{Environment.NewLine}{r.Error}".Trim() );
                }
            }
            if( !Directory.Exists( repositoryFolder ) ) Throw.CKException( $"'ckli repo create' succeeded but the folder '{repositoryFolder}' doesn't exist." );
            using( monitor.OpenInfo( $"Bringing the common files of the stack (ckli issue --fix)." ) )
            {
                CKli.RunJson( repositoryFolder, "issue", "--fix", "--json" );
            }
            var branch = CurrentBranch( repositoryFolder );
            if( !CKli.CanCommitOn( branch ) ) Throw.CKException( $"The repository '{repositoryFolder}' is on the branch '{branch}': the configurator commits on a 'dev/' branch only. Nothing is written." );
            const string fileName = CK.Packaging.Abstractions.CKonfFile.FileName;
            WriteNewFile( monitor, Path.Combine( repositoryFolder, fileName ), SolutionFiles.Central( domain, globalDomainPrefix!, world, version ) );
            var slnx = Directory.GetFiles( repositoryFolder, "*.slnx" ) is [var single] ? single : null;
            if( slnx != null ) File.WriteAllText( slnx, SolutionFiles.AddSlnxFiles( monitor, File.ReadAllText( slnx ), SolutionFiles.SolutionItemsFolder, [fileName] ) );
            else monitor.Warn( $"The repository '{repositoryFolder}' has no single .slnx: the {fileName} is not added to it." );
            var gitProblem = CommitAll( repositoryFolder, "Created by the configurator." );
            Load( monitor, repositoryFolder );
            if( gitProblem != null )
            {
                monitor.Warn( gitProblem );
                _folderProblems.Add( new EditorProblemData( "", "Warning", $"The solution is created but not committed: {gitProblem}" ) );
            }
            monitor.Info( $"Created the solution '{repositoryFolder}' in the World '{ckliWorld.World}' (on '{branch}'). The Stack repository is pushed by 'ckli push'." );
            return null;
        } );
    }

    // Checks the domain and the global domain prefix of a new solution (the prefix is the domain when empty), and that
    // its catalog is opened.
    Catalog.Catalog CheckNewSolution( ref string domain, ref string? globalDomainPrefix, string world, string version )
    {
        domain = domain?.Trim() ?? "";
        var segments = domain.Split( '/' );
        if( segments.Any( s => !_name.IsMatch( s ) ) )
        {
            Throw.CKException( $"Invalid domain '{domain}': '/' separated segments of letters, digits, '_' and '-' (\"Acme/Shop\")." );
        }
        globalDomainPrefix = string.IsNullOrWhiteSpace( globalDomainPrefix ) ? domain : globalDomainPrefix.Trim();
        if( globalDomainPrefix != domain && !domain.StartsWith( globalDomainPrefix + "/", StringComparison.Ordinal ) )
        {
            Throw.CKException( $"Invalid global domain prefix '{globalDomainPrefix}': it is the domain '{domain}' or one of its prefixes." );
        }
        var opened = _catalogs.TryGetOpened( world, version )
                     ?? Throw.CKException<ConfiguratorCatalogService.OpenedCatalog>( $"The catalog '{world}' ({version}) is not opened: a solution is created with the versions of its profile." );
        return opened.Catalog;
    }

    // Whether a repository is one of a CKli World: it is in a stack and has the root branch of the branch model ("stable",
    // local or remote). A repository that "git init" created in a stack (an independent solution) is not.
    internal static bool IsWorldRepository( string folder )
        => CKli.IsInStack( folder ) && Git( folder, "show-ref", "--quiet", "refs/heads/stable", "refs/remotes/origin/stable" ).Success;

    // The current branch of a repository.
    static string CurrentBranch( string folder )
    {
        var r = Git( folder, "rev-parse", "--abbrev-ref", "HEAD" );
        return r.Success ? r.Output : Throw.CKException<string>( $"The branch of '{folder}' is unknown: {r.Output}" );
    }

    /// <summary>
    /// Adds an AppContext with its first App ("$Name"): its entry in the <c>"AppContexts"</c> (its "RootPath" is its
    /// name), its Builder (CK.AppBuilder and the engines that the packages require), the <c>.App</c> project (the packages
    /// are its <c>PackageReference</c>s) and the <c>.Host</c> project of the App, in a folder of the <c>.slnx</c>. Then the
    /// Builder checks the configuration.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="name">The name of the AppContext (letters, digits, '_' and '-').</param>
    /// <param name="packages">The packages of its App (at least one).</param>
    /// <param name="acceptAllExchangeable">
    /// True to write "AllExchangeable" as the frontier of the "CrisChannel" in the central defaults of the Apps, unless they
    /// have a frontier.
    /// </param>
    /// <returns>The state.</returns>
    public System.Threading.Tasks.Task<EditorSnapshot> AddAppContextAsync( IActivityMonitor monitor, string name, IReadOnlyList<string> packages, bool acceptAllExchangeable = false )
    {
        return RunAsync( monitor, null, () =>
        {
            var catalog = CheckStructuralEdit( monitor );
            name = name?.Trim() ?? "";
            if( !_name.IsMatch( name ) ) Throw.CKException( $"Invalid AppContext name '{name}': letters, digits, '_' and '-'." );
            var central = GetCentral();
            // A new solution has no AppContext: the builders refuse it (null).
            var current = TryParseCentral( central.Text, out _ );
            if( current != null )
            {
                if( current.AppContexts.Any( c => c.Name.Equals( name, _comparison ) ) ) Throw.CKException( $"The AppContext '{name}' already exists." );
                if( current.AllApps.Any( a => a.Name.Equals( '$' + name, _comparison ) ) ) Throw.CKException( $"The App '${name}' already exists." );
            }
            var references = ResolvePackages( catalog, packages );
            var text = Apply( monitor, central.Text, e =>
            {
                if( e.Code.FindJsonProperty( CentralConfiguration.AppContextsKey, _comparison ) == null
                    && !e.AddJsonProperty( monitor, "", CentralConfiguration.AppContextsKey, "{}", _comparison ) )
                {
                    return false;
                }
                return e.AddJsonProperty( monitor, CentralConfiguration.AppContextsKey,
                                          name,
                                          $$"""
                                          {
                                            "RootPath": {{JsonSerializer.Serialize( name )}},
                                            "App": {}
                                          }
                                          """,
                                          _comparison );
            } );
            if( acceptAllExchangeable ) text = WriteDefaultFrontier( monitor, text );
            var appContext = ParseCentral( text ).AppContexts.Single( c => c.Name.Equals( name, _comparison ) );
            var app = appContext.Apps[0];
            var builderFile = BuilderFile( appContext );
            var appFile = ProjectFile( app.AppProjectFolder );
            CheckNew( builderFile, appFile, ProjectFile( app.HostProjectFolder ) );
            var engines = SolutionFiles.MissingEngines( catalog, [SolutionFiles.AppBuilderPackage], References( catalog, references.Select( r => r.Id ) ) );
            WriteNewFile( monitor, builderFile, SolutionFiles.BuilderProject( ProfileVersion( catalog, SolutionFiles.AppBuilderPackage ),
                                                                               Versions( monitor, catalog, engines ),
                                                                               [SolutionFiles.RelativeProjectPath( Path.GetDirectoryName( builderFile )!, appFile )] ) );
            WriteNewFile( monitor, Path.Combine( Path.GetDirectoryName( builderFile )!, "Program.cs" ), SolutionFiles.BuilderProgram() );
            WriteApp( monitor, catalog, app, builderFile, references );
            AddToSolution( monitor, $"/{name}/", [builderFile, appFile, ProjectFile( app.HostProjectFolder )] );
            WriteCentral( monitor, central, text );
            return null;
        } );
    }

    // The default frontier of the remotes of every App, unless there is one.
    static string WriteDefaultFrontier( IActivityMonitor monitor, string text )
    {
        const string path = "Defaults:App:AppIdentity:Defaults:CrisChannel:Frontier";
        return EditorTree.Parse( text ).Find( path ) != null
                ? text
                : Apply( monitor, text, e => WriteInOverlay( monitor, e, path, """{ "Types": [ "AllExchangeable" ] }""" ) );
    }

    /// <summary>
    /// Adds an App to an AppContext: its entry in <c>"Apps"</c>, keyed by its name (the single <c>"App"</c> of an AppContext
    /// becomes the first one, keyed by its name, without its <c>"Name"</c>), its
    /// <c>.App</c> project (the packages are its <c>PackageReference</c>s) and its <c>.Host</c> project, in the folder of
    /// the Builder in the <c>.slnx</c>; the Builder references the new App project and gets the engines that it lacks.
    /// Then the Builder checks the configuration.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="appContextName">The name of the AppContext.</param>
    /// <param name="party">The party of the App ("Jobs" or "$Jobs": letters, digits, '_' and '-').</param>
    /// <param name="packages">The packages of the App (at least one).</param>
    /// <param name="acceptAllExchangeable">
    /// True to write "AllExchangeable" as the frontier of the "CrisChannel" in the central defaults of the Apps, unless they
    /// have a frontier.
    /// </param>
    /// <returns>The state.</returns>
    public System.Threading.Tasks.Task<EditorSnapshot> AddAppAsync( IActivityMonitor monitor, string appContextName, string party, IReadOnlyList<string> packages, bool acceptAllExchangeable = false )
    {
        return RunAsync( monitor, null, () =>
        {
            var catalog = CheckStructuralEdit( monitor );
            party = (party ?? "").Trim().TrimStart( '$' );
            if( !_name.IsMatch( party ) ) Throw.CKException( $"Invalid party name '{party}': letters, digits, '_' and '-'." );
            var appName = '$' + party;
            var central = GetCentral();
            var current = ParseCentral( central.Text );
            var appContext = current.AppContexts.FirstOrDefault( c => c.Name.Equals( appContextName, _comparison ) )
                             ?? Throw.CKException<CentralAppContext>( $"The AppContext '{appContextName}' doesn't exist." );
            if( current.AllApps.Any( a => a.Name.Equals( appName, _comparison ) ) ) Throw.CKException( $"The App '{appName}' already exists." );
            var references = ResolvePackages( catalog, packages );
            var contextPath = $"{CentralConfiguration.AppContextsKey}:{appContext.Name}";
            var text = Apply( monitor, central.Text, e =>
            {
                if( e.Code.FindJsonProperty( $"{contextPath}:Apps", _comparison ) != null ) return e.AddJsonProperty( monitor, $"{contextPath}:Apps", appName, "{}", _comparison );
                // The single App of the AppContext becomes the first one of its "Apps": its name is its key.
                if( e.Code.FindJsonProperty( $"{contextPath}:App:Name", _comparison ) != null
                    && !e.RemoveJsonProperty( monitor, $"{contextPath}:App:Name", _comparison ) )
                {
                    return false;
                }
                var single = e.Code.FindJsonProperty( $"{contextPath}:App", _comparison );
                var first = single == null ? null : Rebase( e.Code.GetJsonValueText( single ) );
                if( single != null && !e.RemoveJsonProperty( monitor, $"{contextPath}:App", _comparison ) ) return false;
                var entry = $"{JsonSerializer.Serialize( appName )}: {{}}";
                var items = first == null
                                ? $"  {entry}"
                                : $"  {JsonSerializer.Serialize( appContext.Apps[0].Name )}: {Indent( first, "  " )},\n  {entry}";
                return e.AddJsonProperty( monitor, contextPath, "Apps", $"{{\n{items}\n}}", _comparison );
            } );
            if( acceptAllExchangeable ) text = WriteDefaultFrontier( monitor, text );
            var app = ParseCentral( text ).AllApps.Single( a => a.Name.Equals( appName, _comparison ) );
            var builderFile = BuilderFile( app.AppContext );
            if( !File.Exists( builderFile ) ) Throw.CKException( $"The Builder '{builderFile}' of the AppContext '{appContext.Name}' doesn't exist." );
            var appFile = ProjectFile( app.AppProjectFolder );
            var hostFile = ProjectFile( app.HostProjectFolder );
            CheckNew( appFile, hostFile );
            // The Builder: the new App project, and the engines that the Apps of the AppContext require.
            var builderText = ProjectFileEditor.AddProjectReference( monitor, File.ReadAllText( builderFile ),
                                                                     SolutionFiles.RelativeProjectPath( Path.GetDirectoryName( builderFile )!, appFile ) );
            if( NotComputedSet( appContext.Name ) is { } notComputed )
            {
                monitor.Warn( EnginesLeftAsTheyAre( notComputed ) );
            }
            else
            {
                var appPackages = AppContextReferences( appContext.Name ).Concat( References( catalog, references.Select( r => r.Id ) ) );
                builderText = SyncEngines( monitor, catalog, builderText, appPackages );
            }
            WriteApp( monitor, catalog, app, builderFile, references );
            File.WriteAllText( builderFile, builderText );
            AddToSolution( monitor, null, [appFile, hostFile], builderFile );
            WriteCentral( monitor, central, text );
            return null;
        } );
    }

    /// <summary>
    /// Removes an App: its entry (and its entries in the deployments), its <c>.App</c> and <c>.Host</c> projects (their folders are deleted), their entries in
    /// the <c>.slnx</c> and the reference of the Builder; the engines that only it required leave the Builder (when the
    /// catalog is opened). The single App of an AppContext is removed with the AppContext.
    /// A commit point is made first when the repository is dirty (git is the undo).
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="appName">The name of the App ("$Jobs").</param>
    /// <returns>The state.</returns>
    public System.Threading.Tasks.Task<EditorSnapshot> RemoveAppAsync( IActivityMonitor monitor, string appName )
    {
        return RunAsync( monitor, null, () =>
        {
            var catalog = CheckStructuralEdit( monitor, catalogRequired: false );
            var central = GetCentral();
            var current = ParseCentral( central.Text );
            var app = current.AllApps.FirstOrDefault( a => a.Name.Equals( appName?.Trim(), _comparison ) )
                      ?? Throw.CKException<CentralApp>( $"The App '{appName}' doesn't exist." );
            var appContext = app.AppContext;
            if( appContext.Apps.Count == 1 ) Throw.CKException( $"The App '{app.Name}' is the only App of the AppContext '{appContext.Name}': remove the AppContext." );
            var path = $"{CentralConfiguration.AppContextsKey}:{appContext.Name}:Apps:{app.Name}";
            var text = Apply( monitor, central.Text, e => e.RemoveJsonProperty( monitor, path, _comparison ) );
            CommitPoint( $"Before removing the App '{app.Name}' (the configurator)." );
            // A running check of the Builders holds files of the projects.
            _check.Stop();
            // Its entries in the deployments.
            foreach( var d in _documents.Where( d => d.Name != null && d.Text.Length > 0 ) )
            {
                if( EditorTree.Parse( d.Text ).Find( path ) == null ) continue;
                WriteCentral( monitor, d, Apply( monitor, d.Text, e => e.RemoveJsonProperty( monitor, path, _comparison ) ), reload: false );
            }
            var appFile = ProjectFile( app.AppProjectFolder );
            var hostFile = ProjectFile( app.HostProjectFolder );
            var builderFile = BuilderFile( appContext );
            if( File.Exists( builderFile ) )
            {
                var original = File.ReadAllText( builderFile );
                var builderText = ProjectFileEditor.RemoveProjectReference( monitor, original,
                                                                            SolutionFiles.RelativeProjectPath( Path.GetDirectoryName( builderFile )!, appFile ) )
                                  ?? original;
                if( catalog != null )
                {
                    if( NotComputedSet( appContext.Name ) is { } notComputed ) monitor.Warn( EnginesLeftAsTheyAre( notComputed ) );
                    else builderText = SyncEngines( monitor, catalog, builderText, AppContextReferences( appContext.Name, exceptApp: app.Name ) );
                }
                if( builderText != original ) File.WriteAllText( builderFile, builderText );
            }
            RemoveFromSolution( monitor, [appFile, hostFile] );
            DeleteFolders( monitor, app.AppProjectFolder, app.HostProjectFolder );
            WriteCentral( monitor, central, text );
            return null;
        } );
    }

    /// <summary>
    /// Removes an AppContext: its entry (and its entries in the deployments), its Builder and the projects of its Apps
    /// (their folders are deleted, its "RootPath" folder when it becomes empty), their entries in the <c>.slnx</c>. A commit
    /// point is made first when the repository is dirty (git is the undo).
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="name">The name of the AppContext.</param>
    /// <returns>The state.</returns>
    public System.Threading.Tasks.Task<EditorSnapshot> RemoveAppContextAsync( IActivityMonitor monitor, string name )
    {
        return RunAsync( monitor, null, () =>
        {
            CheckStructuralEdit( monitor, catalogRequired: false );
            var central = GetCentral();
            var current = ParseCentral( central.Text );
            var appContext = current.AppContexts.FirstOrDefault( c => c.Name.Equals( name?.Trim(), _comparison ) )
                             ?? Throw.CKException<CentralAppContext>( $"The AppContext '{name}' doesn't exist." );
            var path = $"{CentralConfiguration.AppContextsKey}:{appContext.Name}";
            var text = Apply( monitor, central.Text, e => e.RemoveJsonProperty( monitor, path, _comparison ) );
            CommitPoint( $"Before removing the AppContext '{appContext.Name}' (the configurator)." );
            // A running check of the Builders holds files of the projects.
            _check.Stop();
            // Its entries in the deployments.
            foreach( var d in _documents.Where( d => d.Name != null && d.Text.Length > 0 ) )
            {
                if( EditorTree.Parse( d.Text ).Find( path ) == null ) continue;
                WriteCentral( monitor, d, Apply( monitor, d.Text, e => e.RemoveJsonProperty( monitor, path, _comparison ) ), reload: false );
            }
            var folders = appContext.Apps.SelectMany( a => new[] { a.AppProjectFolder, a.HostProjectFolder } ).Prepend( appContext.BuilderFolder ).ToList();
            RemoveFromSolution( monitor, folders.Select( f => ProjectFile( f ) ).ToList() );
            DeleteFolders( monitor, folders.ToArray() );
            if( appContext.RootPath.Length > 0
                && Directory.Exists( appContext.Folder )
                && !Directory.EnumerateFileSystemEntries( appContext.Folder ).Any() )
            {
                Directory.Delete( appContext.Folder );
            }
            WriteCentral( monitor, central, text );
            return null;
        } );
    }

    // The catalog of the solution, checked before a command that writes the files: no unsaved edit (they would be
    // lost: the documents are read again after it).
    Catalog.Catalog CheckStructuralEdit( IActivityMonitor monitor, bool catalogRequired = true )
    {
        CheckOpened();
        if( AllDocuments.Any( d => d.IsDirty ) ) Throw.CKException( "The solution has unsaved edits: save them first (the projects are written at once, the documents are read again)." );
        var catalog = GetCatalog( monitor, EditorTree.Parse( GetCentral().Text ) ).Catalog;
        if( catalog == null && catalogRequired ) Throw.CKException( "The catalog of the solution is not opened: the versions of the packages are the ones of its profile." );
        return catalog!;
    }

    // A text of the central configuration of the solution (the folders of its projects are relative to its file), or
    // null and its first error when it is invalid (an empty "AppContexts" is invalid: the builders have nothing to build).
    CentralConfiguration? TryParseCentral( string text, out string? error )
    {
        var monitor = new ActivityMonitor( ActivityMonitorOptions.SkipAutoConfiguration );
        using( monitor.CollectEntries( out var errors, LogLevelFilter.Error ) )
        {
            var c = CentralConfiguration.Parse( monitor, new NormalizedPath( GetCentral().FilePath ), text );
            error = c == null ? (errors.Count > 0 ? errors[0].Text : "The central configuration is invalid.") : null;
            return c;
        }
    }

    CentralConfiguration ParseCentral( string text )
        => TryParseCentral( text, out var error ) ?? Throw.CKException<CentralConfiguration>( $"The central configuration is invalid: {error}" );

    // The packages of the catalog (their identifiers, S16), with their version.
    internal static IReadOnlyList<(string Id, string Version)> ResolvePackages( Catalog.Catalog catalog, IReadOnlyList<string> packages )
    {
        if( packages == null || packages.Count == 0 ) Throw.CKException( "An App has at least one package." );
        var result = new List<(string, string)>();
        foreach( var p in packages )
        {
            var package = GetAddablePackage( catalog, p );
            if( !result.Any( r => r.Item1.Equals( package.PackageId, StringComparison.OrdinalIgnoreCase ) ) ) result.Add( (package.PackageId, package.Version) );
        }
        return result;
    }

    // The closure of packages in the catalog.
    static IReadOnlyList<string> References( Catalog.Catalog catalog, IEnumerable<string> packages )
        => EditorAppSets.CloseReferences( packages, EditorAppSets.CatalogDependencies( catalog ) );

    // The references of the Apps of an AppContext (their computed sets), without the ones of an App.
    IEnumerable<string> AppContextReferences( string appContext, string? exceptApp = null )
    {
        var prefix = $"{CentralConfiguration.AppContextsKey}:{appContext}:";
        return _appSets.Current.Where( s => s.AppPath.StartsWith( prefix, _comparison ) && !s.AppName.Equals( exceptApp, _comparison ) )
                               .SelectMany( s => s.References );
    }

    // The first App of an AppContext whose set is not computed (the worker failed), or null. The engines of its Builder
    // are then left as they are: the packages of a profile that the worker can't handle may also predate the
    // [RequiredEngine] of their models (CK.AppIdentity declares CK.AppIdentity.Engine since 2026-12-05), what the catalog
    // says of the required engines is not reliable.
    EditorAppSet? NotComputedSet( string appContext )
    {
        var prefix = $"{CentralConfiguration.AppContextsKey}:{appContext}:";
        return _appSets.Current.FirstOrDefault( s => s.AppPath.StartsWith( prefix, _comparison ) && s.Error != null );
    }

    // Why the engines of a Builder are left as they are.
    static string EnginesLeftAsTheyAre( EditorAppSet notComputed )
        => $"The engines of the Builder are left as they are: the set of the App '{notComputed.AppName}' is not computed ({notComputed.Error}).";

    // The version of a package of the profile or of an upstream profile (CK.AppBuilder is not a package of the catalog).
    static string ProfileVersion( Catalog.Catalog catalog, string packageId )
    {
        return catalog.Source.Chain.ProducedPackages.TryGetValue( packageId, out var p )
                ? p.Version.ToString()
                : Throw.CKException<string>( $"The profile '{catalog.Source.Chain}' has no package '{packageId}'." );
    }

    // The versions of engines, from the profile or an upstream profile (an engine that no profile produces is skipped: a
    // World that records no upstream).
    static IReadOnlyList<(string Id, string Version)> Versions( IActivityMonitor monitor, Catalog.Catalog catalog, IReadOnlyList<string> engines )
    {
        var result = new List<(string, string)>();
        foreach( var e in engines )
        {
            if( catalog.Source.Chain.ProducedPackages.TryGetValue( e, out var p ) ) result.Add( (p.PackageId, p.Version.ToString()) );
            else monitor.Warn( $"The engine '{e}' is not a package of the profile '{catalog.Source.Chain}': it is not added to the Builder." );
        }
        return result;
    }

    // Synchronizes the engines of a Builder with the packages of its Apps (L10'): the missing ones are added, the ones
    // that no App requires anymore (or that another required engine brings) are removed.
    static string SyncEngines( IActivityMonitor monitor, Catalog.Catalog catalog, string builderText, IEnumerable<string> appPackages )
    {
        var (added, removed) = SolutionFiles.EngineChanges( catalog, ProjectFileEditor.GetPackageReferences( builderText ), appPackages );
        foreach( var e in removed )
        {
            builderText = ProjectFileEditor.RemovePackageReference( monitor, builderText, e ) ?? builderText;
            monitor.Info( $"The Builder loses the engine '{e}': the Apps of its AppContext don't require it." );
        }
        foreach( var (id, version) in Versions( monitor, catalog, added ) )
        {
            builderText = ProjectFileEditor.AddPackageReference( monitor, builderText, id, version );
            monitor.Info( $"The Builder gets the engine '{id}'." );
        }
        return builderText;
    }

    // Writes the .App and .Host projects of an App.
    static void WriteApp( IActivityMonitor monitor, Catalog.Catalog catalog, CentralApp app, string builderFile, IReadOnlyList<(string Id, string Version)> packages )
    {
        var appFile = ProjectFile( app.AppProjectFolder );
        var hostFile = ProjectFile( app.HostProjectFolder );
        var hostFolder = Path.GetDirectoryName( hostFile )!;
        WriteNewFile( monitor, appFile, SolutionFiles.AppProject( packages ) );
        WriteNewFile( monitor, hostFile, SolutionFiles.HostProject( ProfileVersion( catalog, SolutionFiles.AppHostPackage ),
                                                                   SolutionFiles.RelativeProjectPath( hostFolder, appFile ),
                                                                   SolutionFiles.RelativeProjectPath( hostFolder, builderFile ) ) );
        WriteNewFile( monitor, Path.Combine( hostFolder, "Program.cs" ), SolutionFiles.HostProgram() );
        WriteNewFile( monitor, Path.Combine( hostFolder, "Properties", "launchSettings.json" ), SolutionFiles.LaunchSettings( Path.GetFileNameWithoutExtension( hostFile ) ) );
    }

    static string BuilderFile( CentralAppContext appContext ) => ProjectFile( appContext.BuilderFolder );

    // The project file of a project folder: "{folder}/{folder name}.csproj".
    static string ProjectFile( NormalizedPath folder ) => Path.GetFullPath( Path.Combine( folder, folder.LastPart + ".csproj" ) );

    static void CheckNew( params string[] projectFiles )
    {
        foreach( var f in projectFiles )
        {
            var folder = Path.GetDirectoryName( f )!;
            if( Directory.Exists( folder ) ) Throw.CKException( $"The folder '{folder}' already exists: the project '{Path.GetFileName( f )}' is not written." );
        }
    }

    static void WriteNewFile( IActivityMonitor monitor, string path, string content )
    {
        if( File.Exists( path ) ) Throw.CKException( $"The file '{path}' already exists." );
        Directory.CreateDirectory( Path.GetDirectoryName( path )! );
        File.WriteAllText( path, content );
        monitor.Trace( $"Written '{path}'." );
    }

    static void DeleteFolders( IActivityMonitor monitor, params NormalizedPath[] folders )
    {
        foreach( var f in folders )
        {
            // A process that just exited (a build, an IDE) may still hold a file for a moment.
            for( int attempt = 1; Directory.Exists( f ); ++attempt )
            {
                try
                {
                    Directory.Delete( f, recursive: true );
                    monitor.Info( $"Deleted '{f}'." );
                }
                catch( Exception ex ) when( attempt < 5 && ex is IOException or UnauthorizedAccessException )
                {
                    System.Threading.Thread.Sleep( 300 * attempt );
                }
            }
        }
    }

    // Writes a document (the central configuration or a deployment) with its encoding, then reads the solution again and
    // starts the check by the Builders.
    void WriteCentral( IActivityMonitor monitor, Document d, string text, bool reload = true )
    {
        var bytes = (d.HasBom ? System.Text.Encoding.UTF8.GetPreamble() : []).Concat( _utf8NoBom.GetBytes( text ) ).ToArray();
        WriteDocument( monitor, d, bytes );
        monitor.Info( $"Saved '{d.FilePath}'." );
        if( !reload ) return;
        Load( monitor, _folder! );
        StartCheck( monitor );
    }

    // The .slnx of the solution: the only one at its root (or the one named after its folder), null when there is none.
    string? FindSolutionFile()
    {
        var files = Directory.GetFiles( _folder!, "*.slnx" );
        if( files.Length <= 1 ) return files.FirstOrDefault();
        return files.FirstOrDefault( f => Path.GetFileNameWithoutExtension( f ).Equals( Path.GetFileName( _folder ), _comparison ) ) ?? files[0];
    }

    // Adds projects to the .slnx: in a folder, or in the folder of another project of the solution (the Builder).
    void AddToSolution( IActivityMonitor monitor, string? folder, IReadOnlyList<string> projectFiles, string? sibling = null )
    {
        var slnx = FindSolutionFile();
        if( slnx == null )
        {
            monitor.Warn( $"The solution has no .slnx: the projects are not added to it." );
            return;
        }
        var text = File.ReadAllText( slnx );
        if( sibling != null ) folder = SolutionFiles.FindSlnxFolder( text, Path.GetRelativePath( _folder!, sibling ) );
        File.WriteAllText( slnx, SolutionFiles.AddSlnxProjects( monitor, text, folder, projectFiles.Select( p => Path.GetRelativePath( _folder!, p ) ) ) );
    }

    void RemoveFromSolution( IActivityMonitor monitor, IReadOnlyList<string> projectFiles )
    {
        var slnx = FindSolutionFile();
        if( slnx == null ) return;
        File.WriteAllText( slnx, SolutionFiles.RemoveSlnxProjects( monitor, File.ReadAllText( slnx ), projectFiles.Select( p => Path.GetRelativePath( _folder!, p ) ) ) );
    }

    // A commit of the changes of the repository before a removal (git is its undo). The solution must be in a git
    // repository.
    void CommitPoint( string message )
    {
        if( Git( _folder!, "rev-parse", "--is-inside-work-tree" ) is not { Success: true } ) Throw.CKException( "The solution is not in a git repository: git is the undo of a removal." );
        var status = Git( _folder!, "status", "--porcelain" );
        if( !status.Success ) Throw.CKException( $"'git status' failed: {status.Output}" );
        if( status.Output.Length == 0 ) return;
        // In a repository of a CKli World, never on a bare branch of the branch model.
        if( IsWorldRepository( _folder! ) && CurrentBranch( _folder! ) is var branch && !CKli.CanCommitOn( branch ) )
        {
            Throw.CKException( $"The solution is a repository of a CKli World, on the branch '{branch}': the commit point before the removal is made on a 'dev/' branch only (checkout 'dev/{branch}' first)." );
        }
        if( CommitAll( _folder!, message ) is { } error ) Throw.CKException( $"The commit point before the removal failed: {error}" );
    }

    // Commits all the changes of a repository: null on success, otherwise the error.
    static string? CommitAll( string folder, string message )
    {
        var add = Git( folder, "add", "-A" );
        if( !add.Success ) return $"'git add' failed: {add.Output}";
        var commit = Git( folder, "commit", "-q", "-m", message );
        return commit.Success ? null : $"'git commit' failed: {commit.Output}";
    }

    static (bool Success, string Output) Git( string folder, params string[] args )
    {
        var info = new ProcessStartInfo( "git" )
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach( var a in args ) info.ArgumentList.Add( a );
        try
        {
            using var p = Process.Start( info )!;
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEnd();
            p.WaitForExit();
            return (p.ExitCode == 0, (stdout.Result + stderr).Trim());
        }
        catch( System.ComponentModel.Win32Exception ex )
        {
            return (false, $"git can't be started: {ex.Message}");
        }
    }

    // A JSON object written at a zero base indentation: the indentation of its closing brace is removed from its lines.
    static string Rebase( string json )
    {
        var lines = json.Replace( "\r\n", "\n" ).Split( '\n' );
        if( lines.Length == 1 ) return json.Trim();
        var last = lines[^1];
        int indent = last.Length - last.TrimStart().Length;
        for( int i = 1; i < lines.Length; ++i )
        {
            var l = lines[i];
            int n = Math.Min( indent, l.Length - l.TrimStart().Length );
            lines[i] = l[n..];
        }
        return string.Join( "\n", lines ).Trim();
    }

    static string Indent( string text, string indent ) => text.Replace( "\n", "\n" + indent );
}
