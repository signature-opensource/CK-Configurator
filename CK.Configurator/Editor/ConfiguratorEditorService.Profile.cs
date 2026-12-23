using CK.Configurator.Catalog;
using CK.Core;
using CK.Packaging.Abstractions;
using CK.Setup;
using CK.Transform.Core;
using CK.TypeScript.Transform;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace CK.Configurator;

// The profile of the solution ("$configurator") and the versions of the PackageReferences of its projects: the
// identifiers that a profile produces are anchored by it, the other ones (third-party packages) are never touched.
public sealed partial class ConfiguratorEditorService
{
    /// <summary>
    /// Gets what changing the profile of the solution changes, without changing anything: the <c>PackageReference</c>s
    /// of the projects of the solution to the packages of the new profile that move to its version, and the ones to the
    /// packages of the current profile that the new one doesn't produce (each one a problem: they are not changed).
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="world">The World of the new profile.</param>
    /// <param name="version">The version of the new profile.</param>
    /// <returns>The impact.</returns>
    public async Task<EditorProfileImpact> GetProfileChangeImpactAsync( IActivityMonitor monitor, string world, string version )
    {
        var (_, current, target, error) = await ReadProfilesAsync( monitor, world, version ).ConfigureAwait( false );
        if( error != null ) return new EditorProfileImpact( error, current?.Version.ToString(), [] );
        // The description of a tombstone says what replaces it: only the catalog of the new profile has it (it is not
        // opened for an impact: once the profile is changed, the problems of the retired references give it).
        var targetCatalog = _catalogs.TryGetOpened( world, version )?.Catalog;
        await _lock.WaitAsync().ConfigureAwait( false );
        try
        {
            CheckOpened();
            var changes = PlanVersions( target!, current, null, includeRetired: true );
            if( targetCatalog != null )
            {
                changes = changes.Select( c => c.RetiredSince != null && target!.IsTombstone( c.PackageId )
                                                ? c with { RetiredReason = FindPackage( targetCatalog, c.PackageId )?.Description?.Trim() }
                                                : c ).ToList();
            }
            return new EditorProfileImpact( null, current?.Version.ToString(), changes );
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Lists the published profiles of a branch of the World of the solution, by default the branch of its profile (the
    /// one that its catalog uses), the latest first: the deprecated ones and the ones without feeds (a catalog can't be
    /// opened on them) are not listed. Empty when the solution has no profile or when the profile is the local one of its
    /// World.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="branch">The branch ("stable", "alpha"..."zulu", "explo/{name}"), null for the one of the solution's profile.</param>
    /// <returns>The World and its profiles, null on error (logged).</returns>
    public async Task<(string? World, IReadOnlyList<CatalogProfileEntry> Profiles)?> GetSolutionProfilesAsync( IActivityMonitor monitor, string? branch = null )
    {
        string? world, version;
        await _lock.WaitAsync().ConfigureAwait( false );
        try
        {
            CheckOpened();
            (_, world, version) = GetCatalog( monitor, EditorTree.Parse( GetCentral().Text ) );
            if( world == null || version == null || IsLocalProfile( world, version ) ) return (world, []);
        }
        finally
        {
            _lock.Release();
        }
        if( !TimeVersion.TryParse( version, out var v ) )
        {
            monitor.Error( $"Invalid profile version '{version}'." );
            return null;
        }
        // B1: another branch of the World can be chosen (a solution moves to the prereleases of an exploratory branch).
        var profiles = await _catalogs.GetProfilesAsync( monitor, world, branch ?? v.BranchName, includeDeprecated: false ).ConfigureAwait( false );
        return profiles == null ? null : (world, profiles.Where( p => p.HasFeeds ).ToList());
    }

    // U2: the latest published profile of the branch of a profile that is newer than it: among the regular ones, or among
    // all of them for a CI profile. Null when there is none, when the solution is in a clone of the Stack of its World
    // (CKli owns its versions), or when the profiles can't be listed (offline: logged).
    async Task<string?> FindNewerProfileAsync( IActivityMonitor monitor, string world, string version )
    {
        if( !TimeVersion.TryParse( version, out var v ) ) return null;
        if( await _catalogs.ReadLocalProfileAsync( monitor, world, _folder! ).ConfigureAwait( false ) != null ) return null;
        var profiles = await _catalogs.GetProfilesAsync( monitor, world, v.BranchName, includeDeprecated: false ).ConfigureAwait( false );
        return profiles?.Where( p => p.HasFeeds && (v.IsCI || !p.Version.IsCI) && p.Version > v )
                        .MaxBy( p => p.Version )?.Version.ToString();
    }

    /// <summary>
    /// Changes the profile of the solution: its <c>"$configurator"</c> and the versions of the <c>PackageReference</c>s
    /// of its projects to the packages that the new profile produces (see <see cref="GetProfileChangeImpactAsync"/>). One
    /// edit (one undo), the documents must be saved. The engines of the Builders are then checked against the catalog of
    /// the new profile (the fix "SyncEngines"). A solution that names no profile receives one ("Use the profile"): only the
    /// packages that it produces move. The local profile of the World is never named: it is refused.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The view of the returned state.</param>
    /// <param name="world">The World of the new profile.</param>
    /// <param name="version">The version of the new profile.</param>
    /// <returns>The state.</returns>
    public async Task<EditorSnapshot> ChangeProfileAsync( IActivityMonitor monitor, string? view, string world, string version )
    {
        var (currentVersion, current, target, error) = await ReadProfilesAsync( monitor, world, version ).ConfigureAwait( false );
        if( error != null ) Throw.CKException( error );
        return await RunAsync( monitor, view, () =>
        {
            CheckOpened();
            if( GetCatalog( monitor, EditorTree.Parse( GetCentral().Text ) ).Version != currentVersion )
            {
                Throw.CKException( "The profile of the solution changed while the new one was read: change it again." );
            }
            var central = GetCentral();
            var analyzer = new JsonAnalyzer();
            string centralText;
            using( var e = new SourceCodeEditor( analyzer.ParseOrThrow( central.Text ), analyzer ) )
            {
                if( !e.EnsureJsonValue( monitor, "$configurator", CatalogSourceValue( world, version ), _comparison ) ) Throw.CKException( "The edit failed (see the logs)." );
                centralText = e.Code.ToString();
            }
            var changes = PlanVersions( target!, current, null );
            ApplyVersions( monitor, changes, (central, centralText) );
            monitor.Info( $"The profile of the solution is now '{version}' ({changes.Count( c => c.NewVersion != null )} version(s) changed, {changes.Count( c => c.NewVersion == null )} package(s) absent from it)." );
            return view;
        } ).ConfigureAwait( false );
    }

    /// <summary>
    /// Aligns the versions of the <c>PackageReference</c>s of a project (or of all the projects of the solution) to the
    /// packages that the profile of the opened catalog produces: the fix <see cref="EditorProblemData.AlignVersionsFix"/>.
    /// One edit (one undo).
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="view">The view of the returned state.</param>
    /// <param name="project">The project (its path relative to the solution folder), null for all of them.</param>
    /// <returns>The state.</returns>
    public Task<EditorSnapshot> AlignPackageVersionsAsync( IActivityMonitor monitor, string? view, string? project )
    {
        return RunAsync( monitor, view, () =>
        {
            CheckOpened();
            var catalog = GetCatalog( monitor, EditorTree.Parse( GetCentral().Text ) ).Catalog
                          ?? Throw.CKException<Catalog.Catalog>( "The catalog of the solution is not opened: the versions are the ones of its profile." );
            var profile = catalog.Source.Chain;
            var changes = PlanVersions( profile, profile, project );
            if( project != null && !SolutionProjects().Any( p => ProjectName( p ).Equals( project.Trim(), _comparison ) ) )
            {
                Throw.CKException( $"The project '{project}' is not a project of the solution." );
            }
            if( !ApplyVersions( monitor, changes, null ) )
            {
                monitor.Info( $"The versions are the ones of the profile '{profile.Version}'." );
            }
            return view;
        } );
    }

    // The profile of the solution, resolved after each action (RunAsync): the "$configurator" names a profile (the stored
    // version) that is checked against the versions of the projects. When its profile doesn't carry them (or can't be
    // read), the latest profile of the World that carries them is the effective one (B4): the catalog is opened on it, and
    // a warning offers to name it (UseProfileFix). When no published profile carries them and the solution is in a clone of
    // the Stack of its World, the local profile (the World as CKli last built it on this machine) is the last candidate:
    // the warning says so, without a fix (a local profile is never named). When no profile carries them, the stored one
    // stays (P1 and P2 say why).
    // Cached by the World, the stored version and the references: the profile files are read once per machine anyway. A
    // local profile changes with each build: while it is the effective one, its file is read again at each resolution.
    (string World, string Stored, string References, string Effective, bool IsLocal, string? Newer)? _profile;

    // The World and the version that the "$configurator" of the central configuration names.
    static (string? World, string? Version) ReadConfigurator( EditorTree centralTree )
    {
        return centralTree.Find( "$configurator" ) is { Kind: "Object" } c
                ? (ReadString( c.Find( "World" ) ), ReadString( c.Find( "Version" ) ))
                : (null, null);
    }

    // The version of the profile of the solution: the effective one when the resolution is the one of this World and
    // stored version, otherwise the stored one (an action changed the "$configurator": RunAsync resolves it after it).
    string? EffectiveVersion( string? world, string? stored )
    {
        return world != null && stored != null && _profile is { } p && p.World == world && p.Stored == stored ? p.Effective : stored;
    }

    async Task ResolveProfileAsync( IActivityMonitor monitor )
    {
        if( _folder == null )
        {
            _profile = null;
            return;
        }
        var (world, stored) = ReadConfigurator( EditorTree.Parse( GetCentral().Text ) );
        if( world == null || stored == null )
        {
            _profile = null;
            return;
        }
        var references = SolutionReferences();
        var signature = string.Join( ';', references );
        if( _profile is { } p && p.World == world && p.Stored == stored && p.References == signature )
        {
            if( !p.IsLocal ) return;
            // The local profile is still the effective one when CKli didn't rebuild the World since (another build is
            // another version).
            var local = await _catalogs.ReadLocalProfileAsync( monitor, world, _folder ).ConfigureAwait( false );
            if( local != null && local.Version.ToString() == p.Effective ) return;
        }
        var effective = stored;
        var isLocal = false;
        var profile = await _catalogs.ReadChainAsync( monitor, world, stored ).ConfigureAwait( false );
        // The packages of the World are, here, the ones of the stored profile and of its upstream profiles: a reference to
        // a package that they don't produce is ignored (a package of a later profile added by hand is not detected).
        if( profile == null || !profile.Carries( references ) )
        {
            var found = await _catalogs.FindProfileAsync( monitor, world, references, _folder ).ConfigureAwait( false );
            if( found != null )
            {
                effective = found.Version.ToString();
                isLocal = _catalogs.IsLocalProfile( found );
            }
        }
        var newer = isLocal ? null : await FindNewerProfileAsync( monitor, world, effective ).ConfigureAwait( false );
        _profile = (world, stored, signature, effective, isLocal, newer);
    }

    // Whether the profile of the solution is the local profile of its World (see ResolveProfileAsync).
    bool IsLocalProfile( string? world, string? version )
    {
        return _profile is { IsLocal: true } p && p.World == world && p.Effective == version;
    }

    // The PackageReferences of the projects of the solution whose version is a version (not an MSBuild property, not a
    // range), ordered and distinct.
    List<PackageInstance> SolutionReferences()
    {
        var references = new HashSet<PackageInstance>();
        foreach( var file in SolutionProjects() )
        {
            var text = ReadProjectText( file );
            if( text == null ) continue;
            try
            {
                foreach( var (packageId, version) in ProjectFileEditor.GetPackageVersions( text ) )
                {
                    if( version != null && SVersion.TryParse( version, out var v ) ) references.Add( new PackageInstance( packageId, v ) );
                }
            }
            catch( InvalidOperationException )
            {
                // An invalid project: the solution checks say it.
            }
        }
        return references.OrderBy( r => r.PackageId, StringComparer.OrdinalIgnoreCase ).ThenBy( r => r.Version ).ToList();
    }

    // The warning of a solution whose versions are the ones of another profile than the one its "$configurator" names.
    void CheckProfile( EditorTree centralTree, string? effective, List<EditorProblemData> problems )
    {
        var (world, stored) = ReadConfigurator( centralTree );
        if( world == null || stored == null || effective == null ) return;
        if( _profile is { Newer: string newer } p && p.World == world && p.Stored == stored && p.Effective == effective )
        {
            problems.Add( new EditorProblemData( "$configurator", "Info",
                                                 $"A newer profile of the World exists: '{newer}' (the solution uses '{effective}'). Upgrade the profile: the versions of the projects follow.",
                                                 Fix: EditorProblemData.ChangeProfileFix, FixArgument: newer ) );
        }
        if( effective == stored ) return;
        if( IsLocalProfile( world, effective ) )
        {
            problems.Add( new EditorProblemData( "$configurator", "Warning",
                                                 $"No published profile carries the versions of the projects: they are the ones of the local build '{effective}' of the World, not of '{stored}' that \"$configurator\" names. The catalog is the one of this local build (it is never named: the next publication of the World gives a profile to name)." ) );
            return;
        }
        problems.Add( new EditorProblemData( "$configurator", "Warning",
                                             $"The versions of the projects are the ones of the profile '{effective}', not of '{stored}' that \"$configurator\" names: the catalog is the one of '{effective}'. Name it.",
                                             Fix: EditorProblemData.UseProfileFix, FixArgument: effective ) );
    }

    // The value of the "$configurator" of the central configuration.
    static string CatalogSourceValue( string world, string version )
        => System.Text.Json.JsonSerializer.Serialize( new { World = world, Version = version } ).Replace( ",", ", " ).Replace( "{", "{ " ).Replace( "}", " }" );

    // The error of a local profile: it is never named (SetCatalogSourceAsync, ChangeProfileAsync).
    static string LocalProfileError( string version )
        => $"The profile '{version}' is the local profile of the World (its last build on this machine): it is never named in the \"$configurator\".";

    // The version of the current profile of the solution (its "$configurator"), the current profile (null when the solution
    // has none or when it can't be read: a warning) and the new one (null with an error: a local profile is never named).
    async Task<(string? CurrentVersion, ProfileChain? Current, ProfileChain? Target, string? Error)> ReadProfilesAsync( IActivityMonitor monitor, string world, string version )
    {
        Throw.CheckNotNullOrWhiteSpaceArgument( world );
        Throw.CheckNotNullOrWhiteSpaceArgument( version );
        if( _catalogs.IsLocalProfile( world, version ) ) return (null, null, null, LocalProfileError( version ));
        string? currentWorld, currentVersion;
        await _lock.WaitAsync().ConfigureAwait( false );
        try
        {
            CheckOpened();
            (_, currentWorld, currentVersion) = GetCatalog( monitor, EditorTree.Parse( GetCentral().Text ) );
        }
        finally
        {
            _lock.Release();
        }
        ProfileChain? current = null;
        if( currentWorld != null && currentVersion != null )
        {
            current = await _catalogs.ReadChainAsync( monitor, currentWorld, currentVersion ).ConfigureAwait( false );
            if( current == null )
            {
                monitor.Warn( $"The current profile '{currentVersion}' of the solution can't be read: the packages that the new one doesn't produce are not listed." );
            }
        }
        var target = await _catalogs.ReadChainAsync( monitor, world, version ).ConfigureAwait( false );
        return target == null
                ? (currentVersion, current, null, $"The profile '{version}' of '{world}' can't be read (see the logs).")
                : (currentVersion, current, target, null);
    }

    // The projects of the solution: the ones of its .slnx and the ones that a command loaded (an App, a Builder).
    IReadOnlyList<string> SolutionProjects()
    {
        var projects = new List<string>();
        if( FindSolutionFile() is string slnx )
        {
            try
            {
                projects.AddRange( SolutionFiles.GetSlnxProjects( File.ReadAllText( slnx ) ).Select( p => Path.GetFullPath( Path.Combine( _folder!, p ) ) ) );
            }
            catch( InvalidOperationException )
            {
                // An invalid .slnx: the solution checks say it.
            }
        }
        projects.AddRange( _projects.Select( p => p.FilePath ) );
        return projects.Distinct( StringComparer.OrdinalIgnoreCase ).OrderBy( ProjectName, StringComparer.OrdinalIgnoreCase ).ToList();
    }

    // The name of a project: its path relative to the solution folder ('/' separated).
    string ProjectName( string projectFile ) => Path.GetRelativePath( _folder!, projectFile ).Replace( '\\', '/' );

    // The PackageReferences of the projects whose version is not the one of the target profiles (the profile and its
    // upstream profiles: NewVersion), and the ones to a package of the current profiles that the target ones don't produce
    // (NewVersion is null). A version that is not a version (an MSBuild property, a range) is skipped, like a missing or an
    // unreadable project. A package that the target retired is skipped: a reference is never moved to its tombstone (the
    // problems say it, see CheckPackageVersions); with includeRetired, it is a change without NewVersion whose RetiredSince
    // is the version of its tombstone (U5).
    List<EditorProfileChange> PlanVersions( ProfileChain target, ProfileChain? current, string? project, bool includeRetired = false )
    {
        var changes = new List<EditorProfileChange>();
        foreach( var file in SolutionProjects() )
        {
            var name = ProjectName( file );
            if( project != null && !name.Equals( project.Trim(), _comparison ) ) continue;
            var text = ReadProjectText( file );
            if( text == null ) continue;
            IReadOnlyList<(string PackageId, string? Version)> references;
            try
            {
                references = ProjectFileEditor.GetPackageVersions( text );
            }
            catch( InvalidOperationException )
            {
                continue;
            }
            foreach( var (packageId, version) in references )
            {
                if( version == null || !SVersion.TryParse( version, out var v ) ) continue;
                if( target.TryGetRetired( packageId, out var tombstone ) )
                {
                    if( includeRetired ) changes.Add( new EditorProfileChange( name, packageId, version, null, tombstone.Version.ToString() ) );
                    continue;
                }
                if( target.ProducedPackages.TryGetValue( packageId, out var p ) )
                {
                    if( !p.Version.Equals( v ) ) changes.Add( new EditorProfileChange( name, packageId, version, p.Version.ToString() ) );
                }
                else if( current != null && current.ProducedPackages.ContainsKey( packageId ) )
                {
                    changes.Add( new EditorProfileChange( name, packageId, version, null ) );
                }
            }
        }
        return changes;
    }

    // Applies the new versions to the documents of the projects, with an edit of the central configuration: one entry of
    // the undo history. The new texts are computed before any document changes. False when nothing changes.
    bool ApplyVersions( IActivityMonitor monitor, IReadOnlyList<EditorProfileChange> changes, (Document Document, string Text)? central )
    {
        var texts = new List<(Document Document, string Text)>();
        if( central is { } c && c.Text != c.Document.Text ) texts.Add( c );
        foreach( var g in changes.Where( c => c.NewVersion != null ).GroupBy( c => c.Project, StringComparer.OrdinalIgnoreCase ) )
        {
            var d = GetProjectDocument( Path.Combine( _folder!, g.Key ) );
            var text = d.Text;
            foreach( var change in g )
            {
                text = ProjectFileEditor.SetPackageVersion( monitor, text, change.PackageId, change.NewVersion! ) ?? text;
            }
            if( text != d.Text )
            {
                texts.Add( (d, text) );
                monitor.Trace( $"'{g.Key}': {string.Join( ", ", g.Select( c => $"{c.PackageId} {c.Version} → {c.NewVersion}" ) )}." );
            }
        }
        if( texts.Count == 0 ) return false;
        _undo.Add( new UndoEntry( texts.Select( t => (t.Document.Name, (string?)t.Document.Text) ).ToList(), null ) );
        _redo.Clear();
        foreach( var (d, text) in texts ) d.Text = text;
        return true;
    }

    // P2: a project of the solution that references a package of the profile with another version is a warning on its App
    // (an App or a Host project), on its AppContext (its Builder) or on the document, with the fix AlignVersions.
    // A project that references a package that the profile retired (its tombstone, or a package retired before it) is an
    // error at the same place: its build fails, or will fail with the tombstone.
    void CheckPackageVersions( Catalog.Catalog catalog, IReadOnlyList<EditorNodeData> nodes, List<EditorProblemData> problems )
    {
        var profile = catalog.Source.Chain;
        var central = TryParseCentral( GetCentral().Text, out _ );
        foreach( var g in PlanVersions( profile, profile, null ).GroupBy( c => c.Project, StringComparer.OrdinalIgnoreCase ) )
        {
            var versions = string.Join( ", ", g.Select( c => $"{c.PackageId} {c.Version} (profile: {c.NewVersion})" ) );
            problems.Add( new EditorProblemData( ProblemPath( central, nodes, g.Key ), "Warning",
                                                 $"The project '{g.Key}' doesn't reference the versions of the profile '{profile.Version}': {versions}. Align them on the profile.",
                                                 Fix: EditorProblemData.AlignVersionsFix, FixArgument: g.Key ) );
        }
        if( !profile.HasRetired ) return;
        foreach( var file in SolutionProjects() )
        {
            var text = ReadProjectText( file );
            if( text == null ) continue;
            IReadOnlyList<(string PackageId, string? Version)> references;
            try
            {
                references = ProjectFileEditor.GetPackageVersions( text );
            }
            catch( InvalidOperationException )
            {
                continue;
            }
            var name = ProjectName( file );
            foreach( var (packageId, _) in references )
            {
                if( !profile.TryGetRetired( packageId, out var tombstone ) ) continue;
                var description = profile.IsTombstone( packageId ) ? FindPackage( catalog, packageId )?.Description : null;
                problems.Add( new EditorProblemData( ProblemPath( central, nodes, name ), "Error",
                                                     $"The project '{name}' references '{tombstone.PackageId}' that is retired since '{tombstone.Version}' (a tombstone that fails the build){Because( description )}: remove it." ) );
            }
        }
    }

    // The path of the problems of a project: its App (an App or a Host project), its AppContext (its Builder) or the document.
    string ProblemPath( CentralConfiguration? central, IReadOnlyList<EditorNodeData> nodes, string project )
    {
        var file = Path.GetFullPath( Path.Combine( _folder!, project ) );
        var path = "";
        foreach( var c in central?.AppContexts ?? [] )
        {
            if( BuilderFile( c ).Equals( file, StringComparison.OrdinalIgnoreCase ) ) path = AppContextPath( c );
            var app = c.Apps.FirstOrDefault( a => ProjectFile( a.AppProjectFolder ).Equals( file, StringComparison.OrdinalIgnoreCase )
                                                  || ProjectFile( a.HostProjectFolder ).Equals( file, StringComparison.OrdinalIgnoreCase ) );
            if( app != null ) path = DocumentPath( app );
        }
        return nodes.FirstOrDefault( n => n.Path.Equals( path, _comparison ) )?.Path ?? path;
    }
}

/// <summary>
/// What changing the profile of the solution changes (<see cref="ConfiguratorEditorService.GetProfileChangeImpactAsync"/>).
/// </summary>
/// <param name="Error">Why the profile can't be changed (it can't be read), null when it can.</param>
/// <param name="CurrentVersion">The version of the current profile, null when the solution has none or it can't be read.</param>
/// <param name="Changes">The changes, by project.</param>
public sealed record EditorProfileImpact( string? Error, string? CurrentVersion, IReadOnlyList<EditorProfileChange> Changes );

/// <summary>
/// A <c>PackageReference</c> of a project that a change of profile changes, or that the new profile doesn't produce.
/// </summary>
/// <param name="Project">The project (its path relative to the solution folder).</param>
/// <param name="PackageId">The package.</param>
/// <param name="Version">Its current version.</param>
/// <param name="NewVersion">Its version in the new profile, null when the new profile doesn't produce it (a problem: it is not changed).</param>
/// <param name="RetiredSince">The version of the tombstone of the package when the new profile retired it (no NewVersion: the reference stays and fails the build).</param>
/// <param name="RetiredReason">The description of its tombstone (what replaces it), when the catalog of the new profile is opened.</param>
public sealed record EditorProfileChange( string Project, string PackageId, string Version, string? NewVersion, string? RetiredSince = null, string? RetiredReason = null );
