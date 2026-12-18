using CK.Core;
using CK.Packaging.Abstractions;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace CK.Configurator.Catalog;

/// <summary>
/// A published profile listed by the index of a World: its version (the branch and the CI build are in it), whether it
/// is deprecated (from the index) and whether it has feeds (a profile published before the profiles carried their feeds
/// has none: a catalog can't be opened on it without feeds given).
/// </summary>
/// <param name="Version">The profile version.</param>
/// <param name="IsDeprecated">Whether the profile is deprecated.</param>
/// <param name="HasFeeds">Whether the profile has its feeds (false when the profile can't be read).</param>
public sealed record CatalogProfileEntry( TimeVersion Version, bool IsDeprecated, bool HasFeeds );

/// <summary>
/// A branch of a World and its latest profile (regular or CI build).
/// </summary>
/// <param name="Name">The branch name: "stable" for the stable line, "alpha" to "zulu", "explo/{name}".</param>
/// <param name="Latest">The latest profile of the branch.</param>
public sealed record CatalogBranch( string Name, CatalogProfileEntry Latest );

/// <summary>
/// Reads the <c>Published</c> folder of a <see cref="CatalogWorld"/>: its index (read each time: it changes with every
/// publication), its profiles (read once and kept: a profile never changes, only its deprecation, which is read from
/// the index), the branches and the profiles of a branch, and the <see cref="CatalogSource"/> of a profile.
/// <para>
/// The profiles of a remote World are kept in memory and, when a cache folder is given, as files
/// (<c>{cache folder}/{CatalogWorld.CachePath}/{profile path}</c>); the ones of a local World are read where they are.
/// </para>
/// </summary>
public sealed class CatalogSources : IDisposable
{
    readonly HttpClient _http;
    readonly bool _ownClient;
    readonly string? _cacheFolder;
    readonly ConcurrentDictionary<string, PublishedProfile> _profiles;

    /// <summary>
    /// Initializes a new reader.
    /// </summary>
    /// <param name="http">The HTTP client for the GitHub Stacks (a new one, disposed with this reader, when null).</param>
    /// <param name="cacheFolder">The folder where the profiles of the remote Worlds are kept (in memory only when null).</param>
    public CatalogSources( HttpClient? http = null, string? cacheFolder = null )
    {
        _ownClient = http == null;
        _http = http ?? new HttpClient();
        _cacheFolder = cacheFolder != null ? Path.GetFullPath( cacheFolder ) : null;
        _profiles = new ConcurrentDictionary<string, PublishedProfile>( StringComparer.OrdinalIgnoreCase );
    }

    /// <summary>
    /// Reads the index of a World.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="world">The World.</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The index or null on error.</returns>
    public Task<PublishedIndex?> ReadIndexAsync( IActivityMonitor monitor, CatalogWorld world, CancellationToken cancel = default )
    {
        return ReadIndexAsync( monitor, world, warn: false, cancel );
    }

    // Reads the index of a World: a failure is a warning instead of an error when warn is true.
    async Task<PublishedIndex?> ReadIndexAsync( IActivityMonitor monitor, CatalogWorld world, bool warn, CancellationToken cancel )
    {
        ArgumentNullException.ThrowIfNull( world );
        var bytes = await ReadAsync( monitor, world, PublishedIndex.IndexFileName, cancel, warn: warn ).ConfigureAwait( false );
        if( bytes == null ) return null;
        try
        {
            return PublishedIndex.Parse( bytes );
        }
        catch( Exception ex )
        {
            Report( monitor, warn, $"Unable to read the index of '{world}'.", ex );
            return null;
        }
    }

    /// <summary>
    /// Reads a profile of a World. A profile is read once: the next calls return the same instance (its
    /// <see cref="PublishedProfile.IsDeprecated"/> may be outdated: the index tells). The file of a profile published
    /// before the <see cref="TimeVersion"/> is found by its legacy name (<see cref="PublishedProfile.GetLegacyProfilePath"/>).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="world">The World.</param>
    /// <param name="version">The profile version.</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The profile or null on error.</returns>
    public async Task<PublishedProfile?> ReadProfileAsync( IActivityMonitor monitor, CatalogWorld world, TimeVersion version, CancellationToken cancel = default )
    {
        ArgumentNullException.ThrowIfNull( world );
        ArgumentNullException.ThrowIfNull( version );
        var key = $"{world}|{version}";
        if( _profiles.TryGetValue( key, out var profile ) ) return profile;
        var path = PublishedProfile.GetProfilePath( version, suffix: ".json" );
        string? cacheFile = null;
        byte[]? bytes = null;
        if( _cacheFolder != null && world.CachePath != null )
        {
            cacheFile = Path.Combine( _cacheFolder, world.CachePath, path );
            if( File.Exists( cacheFile ) ) bytes = await File.ReadAllBytesAsync( cacheFile, cancel ).ConfigureAwait( false );
        }
        bool fromCache = bytes != null;
        if( bytes == null )
        {
            // A profile published before the TimeVersion has a file named after its legacy "Year.DayOfYear.Number"
            // version (its index has been converted, not its files).
            var legacyPath = PublishedProfile.GetLegacyProfilePath( version, suffix: ".json" );
            bytes = await ReadAsync( monitor, world, path, cancel, missingIsError: legacyPath == path ).ConfigureAwait( false );
            if( bytes == null && legacyPath != path )
            {
                bytes = await ReadAsync( monitor, world, legacyPath, cancel ).ConfigureAwait( false );
            }
            if( bytes == null ) return null;
        }
        try
        {
            profile = PublishedProfile.Parse( bytes );
        }
        catch( Exception ex )
        {
            monitor.Error( $"Unable to read the profile '{version}' of '{world}'{(fromCache ? $" (cached in '{cacheFile}')" : "")}.", ex );
            return null;
        }
        if( !profile.Version.Equals( version ) )
        {
            monitor.Error( $"The profile file '{path}' of '{world}' is the profile '{profile.Version}'." );
            return null;
        }
        if( cacheFile != null && !fromCache )
        {
            try
            {
                Directory.CreateDirectory( Path.GetDirectoryName( cacheFile )! );
                await File.WriteAllBytesAsync( cacheFile, bytes, cancel ).ConfigureAwait( false );
            }
            catch( IOException ex )
            {
                // A concurrent read of the same profile: the file is written by the other one.
                monitor.Warn( $"Unable to cache the profile '{version}' of '{world}' in '{cacheFile}'.", ex );
            }
        }
        return _profiles.GetOrAdd( key, profile );
    }

    /// <summary>
    /// Gets the Worlds of the Stack of a World: its default World, then the LTS Worlds that the index of the default World
    /// names (<see cref="PublishedIndex.LTSWorlds"/>, empty when it was written before CKli listed them).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="world">A World of the Stack.</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The Worlds or null when the index of the default World can't be read.</returns>
    public async Task<IReadOnlyList<CatalogWorld>?> GetWorldsAsync( IActivityMonitor monitor, CatalogWorld world, CancellationToken cancel = default )
    {
        ArgumentNullException.ThrowIfNull( world );
        var defaultWorld = world.DefaultWorld;
        var index = await ReadIndexAsync( monitor, defaultWorld, cancel ).ConfigureAwait( false );
        if( index == null ) return null;
        return [defaultWorld, .. index.LTSWorlds.Select( defaultWorld.GetWorld )];
    }

    /// <summary>
    /// Gets the branches of a World, each with its latest profile (its regular and CI builds together), the stable line
    /// first, then by name. A branch whose profiles are all deprecated is listed only when <paramref name="includeDeprecated"/>
    /// is true.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="world">The World.</param>
    /// <param name="includeDeprecated">True to consider the deprecated profiles.</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The branches or null when the index can't be read (a profile that can't be read has no feeds).</returns>
    public async Task<IReadOnlyList<CatalogBranch>?> GetBranchesAsync( IActivityMonitor monitor,
                                                                      CatalogWorld world,
                                                                      bool includeDeprecated = false,
                                                                      CancellationToken cancel = default )
    {
        var index = await ReadIndexAsync( monitor, world, cancel ).ConfigureAwait( false );
        if( index == null ) return null;
        var latest = new Dictionary<string, (TimeVersion V, bool D)>( StringComparer.Ordinal );
        Collect( index.Alive, false );
        if( includeDeprecated ) Collect( index.Deprecated, true );
        var result = new List<CatalogBranch>( latest.Count );
        foreach( var (branchName, (version, isDeprecated)) in latest.OrderBy( kv => kv.Key.Length == 0 ? 0 : 1 )
                                                                    .ThenBy( kv => kv.Key, StringComparer.Ordinal ) )
        {
            var entry = await GetEntryAsync( monitor, world, version, isDeprecated, cancel ).ConfigureAwait( false );
            result.Add( new CatalogBranch( ToBranchName( branchName ), entry ) );
        }
        return result;

        void Collect( IReadOnlyDictionary<string, System.Collections.Immutable.ImmutableArray<TimeVersion>> groups, bool deprecated )
        {
            foreach( var versions in groups.Values )
            {
                if( versions.Length == 0 ) continue;
                var v = versions[0];
                if( !latest.TryGetValue( v.BranchName, out var current ) || current.V < v )
                {
                    latest[v.BranchName] = (v, deprecated);
                }
            }
        }
    }

    /// <summary>
    /// Gets the profiles of a branch of a World (its regular and CI builds together), the latest first.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="world">The World.</param>
    /// <param name="branch">The branch: "stable" (or the empty string) for the stable line, "alpha" to "zulu", "explo/{name}".</param>
    /// <param name="includeDeprecated">True to list the deprecated profiles too.</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>
    /// The profiles (empty for an unknown branch) or null when the index can't be read (a profile that can't be read has
    /// no feeds).
    /// </returns>
    public async Task<IReadOnlyList<CatalogProfileEntry>?> GetProfilesAsync( IActivityMonitor monitor,
                                                                            CatalogWorld world,
                                                                            string branch,
                                                                            bool includeDeprecated = false,
                                                                            CancellationToken cancel = default )
    {
        ArgumentNullException.ThrowIfNull( branch );
        var index = await ReadIndexAsync( monitor, world, cancel ).ConfigureAwait( false );
        if( index == null ) return null;
        var branchName = ToVersionBranchName( branch );
        var versions = new List<(TimeVersion V, bool D)>();
        foreach( var isCI in new[] { false, true } )
        {
            var group = PublishedIndex.GetGroupName( branchName, isCI );
            versions.AddRange( index.GetAlive( group ).Select( v => (v, false) ) );
            if( includeDeprecated ) versions.AddRange( index.GetDeprecated( group ).Select( v => (v, true) ) );
        }
        versions.Sort( ( a, b ) => b.V.CompareTo( a.V ) );
        var result = new List<CatalogProfileEntry>( versions.Count );
        foreach( var (v, d) in versions )
        {
            result.Add( await GetEntryAsync( monitor, world, v, d, cancel ).ConfigureAwait( false ) );
        }
        return result;
    }

    /// <summary>
    /// Finds the profile of a World that carries the versions of a solution: the latest profile that produces every
    /// referenced package of the World in its referenced version (see <see cref="PublishedProfile.Carries"/>).
    /// <para>
    /// The candidates are the ones of the index (see <see cref="PublishedIndex.GetCandidates"/>: the groups that the
    /// versions name, the alive profiles first, the latest first), then the local profile when one is given (see
    /// <see cref="ReadLocalProfileAsync"/>): a published profile is shareable and reproducible, the local one carries
    /// what nothing published carries yet (the versions between two publications). The packages of the World are the
    /// ones that these candidates produce; the other references (the third-party packages) are ignored.
    /// </para>
    /// <para>
    /// When the index can't be read (an error is logged), the local profile is the only candidate.
    /// </para>
    /// <para>
    /// A candidate that records upstream profiles (see <see cref="ResolveChainAsync"/>) must also carry the versions of
    /// the references to their packages (see <see cref="ProfileChain.Carries"/>).
    /// </para>
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="world">The World.</param>
    /// <param name="references">The package references of the solution.</param>
    /// <param name="localProfile">The local profile of the World, the last candidate.</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>
    /// The profile, or null when no profile carries the versions, when no reference is a package of the World, or when
    /// the index can't be read and there is no local profile (an error is logged).
    /// </returns>
    public async Task<PublishedProfile?> FindProfileAsync( IActivityMonitor monitor,
                                                           CatalogWorld world,
                                                           IReadOnlyCollection<PackageInstance> references,
                                                           PublishedProfile? localProfile = null,
                                                           CancellationToken cancel = default )
    {
        ArgumentNullException.ThrowIfNull( world );
        ArgumentNullException.ThrowIfNull( references );
        var index = await ReadIndexAsync( monitor, world, cancel ).ConfigureAwait( false );
        var candidates = new List<PublishedProfile>();
        var worldPackages = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        foreach( var v in index?.GetCandidates( references ) ?? [] )
        {
            // A profile that can't be read (logged) is not a candidate.
            var profile = await ReadProfileAsync( monitor, world, v, cancel ).ConfigureAwait( false );
            if( profile == null ) continue;
            candidates.Add( profile );
            worldPackages.UnionWith( profile.ProducedPackages.Keys );
        }
        if( localProfile != null )
        {
            candidates.Add( localProfile );
            worldPackages.UnionWith( localProfile.ProducedPackages.Keys );
        }
        if( !references.Any( r => worldPackages.Contains( r.PackageId ) ) ) return null;
        foreach( var p in candidates.Where( p => p.Carries( references, worldPackages ) ) )
        {
            if( p.Upstreams.Length == 0 ) return p;
            // A chain that can't be resolved (logged) is not a candidate.
            var chain = await ResolveChainAsync( monitor, p, cancel ).ConfigureAwait( false );
            if( chain != null && chain.Carries( references ) ) return p;
        }
        return null;
    }

    /// <summary>
    /// Gets the local profile file of a World for a folder (a solution): the profile of the World as it was last built
    /// on this machine (see <see cref="StackLayout.GetLocalProfilePath"/>), when the folder is in a clone of the Stack
    /// of the World. The Stack repository found from the folder (see <see cref="StackLayout.FindStackRepositoryFolder"/>)
    /// must be the one of the World: the same folder for a local World, the same "origin" URL (see
    /// <see cref="StackLayout.TryReadStackUrl"/>) for a GitHub one.
    /// </summary>
    /// <param name="world">The World.</param>
    /// <param name="folder">The folder (a solution folder).</param>
    /// <returns>The path of the local profile file (that may not exist), or null when the folder is not in a clone of the Stack of the World.</returns>
    public static string? GetLocalProfilePath( CatalogWorld world, string folder )
    {
        ArgumentNullException.ThrowIfNull( world );
        ArgumentException.ThrowIfNullOrWhiteSpace( folder );
        var stackRepository = StackLayout.FindStackRepositoryFolder( Path.GetFullPath( folder ) );
        if( stackRepository == null ) return null;
        bool isTheStack = world.IsLocal
                            ? Path.GetFullPath( world.Stack ).TrimEnd( Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar )
                                  .Equals( stackRepository, StringComparison.OrdinalIgnoreCase )
                            : StackLayout.TryReadStackUrl( stackRepository, out var url )
                              && CatalogWorld.TryParse( url.ToString(), out var origin )
                              && origin.Stack.Equals( world.Stack, StringComparison.OrdinalIgnoreCase );
        return isTheStack ? StackLayout.GetLocalProfilePath( stackRepository, world.LTSName ) : null;
    }

    /// <summary>
    /// Reads the local profile of a World for a folder (see <see cref="GetLocalProfilePath"/>): CKli writes it after
    /// each successful build, so it is read each time, never kept.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="world">The World.</param>
    /// <param name="folder">The folder (a solution folder).</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>
    /// The local profile, or null when the folder is not in a clone of the Stack of the World, when the World has not
    /// been built on this machine, or when the file can't be read (a warning is logged).
    /// </returns>
    public static async Task<PublishedProfile?> ReadLocalProfileAsync( IActivityMonitor monitor, CatalogWorld world, string folder, CancellationToken cancel = default )
    {
        var path = GetLocalProfilePath( world, folder );
        if( path == null || !File.Exists( path ) ) return null;
        try
        {
            return PublishedProfile.Parse( await File.ReadAllBytesAsync( path, cancel ).ConfigureAwait( false ) );
        }
        catch( Exception ex ) when( ex is not OperationCanceledException )
        {
            monitor.Warn( $"Unable to read the local profile '{path}'.", ex );
            return null;
        }
    }

    /// <summary>
    /// Gets the source of a profile of a World: the profile, its upstream profiles (see <see cref="ResolveChainAsync"/>)
    /// and their feeds (or the given ones).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="world">The World.</param>
    /// <param name="version">The profile version.</param>
    /// <param name="feeds">The feeds to use instead of the ones of the profile (a profile that predates them has none).</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The source or null on error.</returns>
    public async Task<CatalogSource?> ResolveAsync( IActivityMonitor monitor,
                                                    CatalogWorld world,
                                                    TimeVersion version,
                                                    IReadOnlyList<PublishedFeed>? feeds = null,
                                                    CancellationToken cancel = default )
    {
        var profile = await ReadProfileAsync( monitor, world, version, cancel ).ConfigureAwait( false );
        if( profile == null ) return null;
        var chain = await ResolveChainAsync( monitor, profile, cancel ).ConfigureAwait( false );
        if( chain == null ) return null;
        if( feeds == null && chain.Profiles.FirstOrDefault( p => p.Feeds.Length == 0 ) is { } noFeeds )
        {
            monitor.Error( $"The profile '{noFeeds}'{(noFeeds == profile ? $" of '{world}'" : $" (an upstream of '{profile}')")} has no feeds (it predates them): the feeds must be given." );
            return null;
        }
        return new CatalogSource( chain, feeds );
    }

    /// <summary>
    /// Resolves the upstream profiles of a profile (see <see cref="PublishedProfile.Upstreams"/>): the profiles of the
    /// upstream Worlds it was aligned on, then theirs, the closest first.
    /// <list type="bullet">
    ///   <item>
    ///   An upstream World is read from the <see cref="UpstreamProfile.StackUrl"/> (a GitHub Stack, or a local folder for a
    ///   <c>file:</c> URL) and its <see cref="UpstreamProfile.World"/>.
    ///   </item>
    ///   <item>
    ///   The recorded version is used: a profile that a fix deprecated since is replaced by the alive profile that
    ///   superseded it (an info). When the index of the upstream World can't be read (offline), the recorded version is
    ///   used (a warning).
    ///   </item>
    ///   <item>
    ///   A World that is reached at two versions (two upstream Worlds aligned on different profiles of a third one) or a
    ///   package that two profiles produce is an error: no winner is picked.
    ///   </item>
    /// </list>
    /// A profile without upstreams (it predates them or its World has no reference) is a chain of one profile: nothing is
    /// inferred.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="profile">The profile.</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The chain or null on error.</returns>
    public async Task<ProfileChain?> ResolveChainAsync( IActivityMonitor monitor, PublishedProfile profile, CancellationToken cancel = default )
    {
        ArgumentNullException.ThrowIfNull( profile );
        if( profile.Upstreams.Length == 0 ) return new ProfileChain( profile );
        var upstreams = new List<PublishedProfile>();
        var indexes = new Dictionary<CatalogWorld, PublishedIndex?>();
        var downstreams = new Queue<PublishedProfile>();
        downstreams.Enqueue( profile );
        while( downstreams.TryDequeue( out var downstream ) )
        {
            foreach( var u in downstream.Upstreams )
            {
                var upstream = await ReadUpstreamAsync( monitor, downstream, u, indexes, cancel ).ConfigureAwait( false );
                if( upstream == null ) return null;
                var known = upstreams.Prepend( profile ).FirstOrDefault( p => ProfileChain.IsSameWorld( p, upstream ) );
                if( known != null )
                {
                    if( known.Version.Equals( upstream.Version ) ) continue;
                    monitor.Error( $"'{downstream}' is aligned on '{upstream}' but the profiles of '{profile}' already have '{known}': a World can't be there at two versions." );
                    return null;
                }
                upstreams.Add( upstream );
                downstreams.Enqueue( upstream );
            }
        }
        try
        {
            return new ProfileChain( profile, upstreams );
        }
        catch( ArgumentException ex )
        {
            monitor.Error( ex.Message );
            return null;
        }
    }

    // The profile of an upstream World: the recorded version, or the alive profile that superseded it when a fix
    // deprecated it.
    async Task<PublishedProfile?> ReadUpstreamAsync( IActivityMonitor monitor,
                                                     PublishedProfile downstream,
                                                     UpstreamProfile upstream,
                                                     Dictionary<CatalogWorld, PublishedIndex?> indexes,
                                                     CancellationToken cancel )
    {
        if( !TryGetWorld( upstream, out var world ) )
        {
            monitor.Error( $"The upstream profile '{upstream}' of '{downstream}' is in '{upstream.StackUrl}': only a GitHub Stack or an existing local folder can be read." );
            return null;
        }
        if( !indexes.TryGetValue( world, out var index ) )
        {
            index = await ReadIndexAsync( monitor, world, warn: true, cancel ).ConfigureAwait( false );
            indexes.Add( world, index );
        }
        var version = upstream.Version;
        if( index == null )
        {
            monitor.Warn( $"The index of '{world}' can't be read: the upstream profile '{upstream}' of '{downstream}' is used as recorded (a fix may have deprecated it since)." );
        }
        else if( index.GetDeprecated( PublishedIndex.GetGroupName( version ) ).Contains( version ) )
        {
            var superseding = await FindSupersedingAsync( monitor, world, index, version, cancel ).ConfigureAwait( false );
            if( superseding == null )
            {
                monitor.Error( $"The upstream profile '{upstream}' of '{downstream}' is deprecated and no alive profile of '{world}' supersedes it." );
                return null;
            }
            monitor.Info( $"The upstream profile '{upstream}' of '{downstream}' is deprecated: '{superseding}' supersedes it." );
            return superseding;
        }
        var profile = await ReadProfileAsync( monitor, world, version, cancel ).ConfigureAwait( false );
        if( profile == null ) return null;
        if( !profile.World.Equals( upstream.World ) )
        {
            monitor.Error( $"The profile '{version}' of '{world}' is a profile of '{profile.World}', not of '{upstream.World}' (the upstream of '{downstream}')." );
            return null;
        }
        return profile;
    }

    // A fix deprecates the profiles that carry a fixed package and publishes, for each of them, a profile with the same
    // date and branch, a greater clash number and the same packages, the fixed ones in a greater version of the same
    // Major.Minor. The first alive profile that matches supersedes it (a successor deprecated by a later fix is itself
    // superseded: its successor matches the origin too).
    async Task<PublishedProfile?> FindSupersedingAsync( IActivityMonitor monitor, CatalogWorld world, PublishedIndex index, TimeVersion version, CancellationToken cancel )
    {
        var origin = await ReadProfileAsync( monitor, world, version, cancel ).ConfigureAwait( false );
        if( origin == null ) return null;
        foreach( var v in index.GetAlive( PublishedIndex.GetGroupName( version ) )
                               .Where( v => v.Date == version.Date && v.ClashNumber > version.ClashNumber )
                               .OrderBy( v => v.ClashNumber ) )
        {
            var candidate = await ReadProfileAsync( monitor, world, v, cancel ).ConfigureAwait( false );
            if( candidate != null && IsSuccessor( origin, candidate ) ) return candidate;
        }
        return null;

        static bool IsSuccessor( PublishedProfile origin, PublishedProfile candidate )
        {
            if( candidate.ProducedPackages.Count != origin.ProducedPackages.Count ) return false;
            foreach( var (id, o) in origin.ProducedPackages )
            {
                if( !candidate.ProducedPackages.TryGetValue( id, out var c )
                    || c.Version < o.Version
                    || c.Version.Major != o.Version.Major
                    || c.Version.Minor != o.Version.Minor )
                {
                    return false;
                }
            }
            return true;
        }
    }

    // The World of an upstream profile: its Stack (a GitHub URL, or a local folder for a "file:" URL) and its LTS name.
    static bool TryGetWorld( UpstreamProfile upstream, [NotNullWhen( true )] out CatalogWorld? world )
    {
        var url = upstream.StackUrl;
        if( !CatalogWorld.TryParse( url.IsFile ? url.LocalPath : url.AbsoluteUri, out world ) ) return false;
        world = world.GetWorld( upstream.World.LTSName );
        return true;
    }

    /// <summary>
    /// Gets the branch name of a profile version as the commands name it: "stable" for the stable line.
    /// </summary>
    /// <param name="version">The profile version.</param>
    /// <returns>The branch name.</returns>
    public static string GetBranchName( TimeVersion version ) => ToBranchName( version.BranchName );

    /// <summary>
    /// Gets the name of a branch from the <see cref="TimeVersion.BranchName"/> of its profiles: "stable" for the stable line
    /// (the empty branch name), the branch name otherwise.
    /// </summary>
    /// <param name="versionBranchName">The branch name of a version.</param>
    /// <returns>The branch name.</returns>
    public static string ToBranchName( string versionBranchName ) => versionBranchName.Length == 0 ? "stable" : versionBranchName;

    static string ToVersionBranchName( string branch ) => branch.Equals( "stable", StringComparison.OrdinalIgnoreCase ) ? "" : branch;

    // A profile that can't be read (the error is logged) is listed: it can't be opened, as a profile without feeds.
    async Task<CatalogProfileEntry> GetEntryAsync( IActivityMonitor monitor, CatalogWorld world, TimeVersion version, bool isDeprecated, CancellationToken cancel )
    {
        var profile = await ReadProfileAsync( monitor, world, version, cancel ).ConfigureAwait( false );
        return new CatalogProfileEntry( version, isDeprecated, profile != null && profile.Feeds.Length > 0 );
    }

    // Reads a file of the Published folder of a World ('/' separated path). A missing file returns null, logged only when
    // missingIsError is true. A failure is an error, a warning when warn is true.
    async Task<byte[]?> ReadAsync( IActivityMonitor monitor, CatalogWorld world, string path, CancellationToken cancel, bool missingIsError = true, bool warn = false )
    {
        var location = world.GetLocation( path );
        try
        {
            if( world.IsLocal )
            {
                if( !File.Exists( location ) )
                {
                    if( missingIsError ) Report( monitor, warn, $"Missing file '{location}'." );
                    return null;
                }
                return await File.ReadAllBytesAsync( location, cancel ).ConfigureAwait( false );
            }
            using var response = await _http.GetAsync( location, cancel ).ConfigureAwait( false );
            if( !response.IsSuccessStatusCode )
            {
                if( response.StatusCode == System.Net.HttpStatusCode.NotFound && !missingIsError ) return null;
                Report( monitor, warn, $"GET '{location}': {(int)response.StatusCode} {response.ReasonPhrase}." );
                return null;
            }
            return await response.Content.ReadAsByteArrayAsync( cancel ).ConfigureAwait( false );
        }
        catch( Exception ex ) when( ex is not OperationCanceledException )
        {
            Report( monitor, warn, $"Unable to read '{location}'.", ex );
            return null;
        }
    }

    static void Report( IActivityMonitor monitor, bool warn, string text, Exception? ex = null )
    {
        if( warn ) monitor.Warn( text, ex );
        else monitor.Error( text, ex );
    }

    /// <summary>
    /// Disposes the HTTP client when this reader created it.
    /// </summary>
    public void Dispose()
    {
        if( _ownClient ) _http.Dispose();
    }
}
