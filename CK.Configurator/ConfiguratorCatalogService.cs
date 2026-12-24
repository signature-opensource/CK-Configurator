using CK.Configurator.Catalog;
using CK.Core;
using CK.Packaging.Abstractions;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using CatalogModel = CK.Configurator.Catalog.Catalog;

namespace CK.Configurator;

/// <summary>
/// The opened catalogs of the configurator, by their source (a World and a profile version): the catalog of a source is
/// opened once (its packages analyzed when needed) and its worker server is started on its first request. The workers
/// are stopped when this service is disposed (with the application). The branches and the profiles of a World are
/// listed by <see cref="GetBranchesAsync"/> and <see cref="GetProfilesAsync"/> (the profiles read are kept in the
/// <see cref="ProfilesFolderName"/> folder of the <see cref="Cache"/>).
/// <para>
/// Its configuration is the <see cref="ConfiguratorConfiguration"/> (the "Configurator" configurable singleton of the
/// App): the root of its cache and the analyzer of its workers.
/// </para>
/// </summary>
[AlsoRegisterType<ConfiguratorConfiguration>]
public sealed class ConfiguratorCatalogService : ISingletonAutoService, IAsyncDisposable
{
    readonly SemaphoreSlim _gate;
    // Written under the gate, read without it (TryGetOpened).
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, OpenedCatalog> _catalogs;
    // The last local profile read of each World (see ReadLocalProfileAsync): a catalog of its version is opened on it.
    readonly System.Collections.Concurrent.ConcurrentDictionary<CatalogWorld, PublishedProfile> _localProfiles = new();
    readonly CatalogCache _cache;
    readonly CatalogSources _sources;
    readonly AnalyzerReference? _analyzer;
    readonly ConfiguratorActivity _activity;

    /// <summary>
    /// Initializes the service with its configuration.
    /// </summary>
    /// <param name="configuration">The "Configurator" configurable singleton of the App.</param>
    public ConfiguratorCatalogService( ConfiguratorConfiguration configuration )
    {
        Throw.CheckNotNullArgument( configuration );
        _gate = new SemaphoreSlim( 1, 1 );
        _activity = new ConfiguratorActivity();
        _catalogs = new System.Collections.Concurrent.ConcurrentDictionary<string, OpenedCatalog>( StringComparer.OrdinalIgnoreCase );
        _cache = new CatalogCache( configuration.CacheRoot ?? CatalogCache.DefaultRoot );
        _sources = CreateSources( _cache );
        if( configuration.AnalyzerProject != null )
        {
            // Relative to the solution of the development (the solution of CK-Configurator).
            var path = Path.IsPathRooted( configuration.AnalyzerProject ) || LocalDevSolution.SolutionFolder.IsEmptyPath
                        ? configuration.AnalyzerProject
                        : Path.Combine( LocalDevSolution.SolutionFolder, configuration.AnalyzerProject );
            _analyzer = AnalyzerReference.FromProject( path );
        }
        else
        {
            _analyzer = GetDefaultAnalyzer();
        }
    }

    /// <summary>
    /// Gets the cache of the analyses (the workers of the sources are in its "sources" folder, the profiles read in its
    /// <see cref="ProfilesFolderName"/> folder): its root is the configured <see cref="ConfiguratorConfiguration.CacheRoot"/>, otherwise
    /// <see cref="CatalogCache.DefaultRoot"/>.
    /// </summary>
    public CatalogCache Cache => _cache;

    /// <summary>
    /// The folder of the <see cref="Cache"/> where the profiles read are kept. A published profile doesn't change (but its
    /// deprecation, read from the index), so a cached one is never read again: its name changes when the published files did.
    /// "profiles.v2" (2026-12-11): the profiles published before CKli 0.69.0 were rewritten with their tombstones and
    /// their retired packages.
    /// </summary>
    public const string ProfilesFolderName = "profiles.v2";

    static CatalogSources CreateSources( CatalogCache cache ) => new CatalogSources( cacheFolder: Path.Combine( cache.Root, ProfilesFolderName ) );

    /// <summary>
    /// Gets the Worlds of the Stack of a World: its default World first, then its LTS Worlds.
    /// See <see cref="CatalogSources.GetWorldsAsync(IActivityMonitor, CatalogWorld, CancellationToken)"/>.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="world">A World of the Stack (see <see cref="CatalogWorld.TryParse(string?, out CatalogWorld?)"/>).</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The Worlds or null on error (errors are logged).</returns>
    public Task<IReadOnlyList<CatalogWorld>?> GetWorldsAsync( IActivityMonitor monitor, string world, CancellationToken cancel = default )
    {
        var w = ParseWorld( monitor, world );
        return w == null
                ? Task.FromResult<IReadOnlyList<CatalogWorld>?>( null )
                : _sources.GetWorldsAsync( monitor, w, cancel );
    }

    /// <summary>
    /// Gets the branches of a World, each with its latest profile.
    /// See <see cref="CatalogSources.GetBranchesAsync(IActivityMonitor, CatalogWorld, bool, CancellationToken)"/>.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="world">The World (see <see cref="CatalogWorld.TryParse(string?, out CatalogWorld?)"/>).</param>
    /// <param name="includeDeprecated">True to consider the deprecated profiles.</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The branches or null on error (errors are logged).</returns>
    public Task<IReadOnlyList<CatalogBranch>?> GetBranchesAsync( IActivityMonitor monitor, string world, bool includeDeprecated, CancellationToken cancel = default )
    {
        var w = ParseWorld( monitor, world );
        return w == null
                ? Task.FromResult<IReadOnlyList<CatalogBranch>?>( null )
                : _sources.GetBranchesAsync( monitor, w, includeDeprecated, cancel );
    }

    /// <summary>
    /// Gets the profiles of a branch of a World, the latest first.
    /// See <see cref="CatalogSources.GetProfilesAsync(IActivityMonitor, CatalogWorld, string, bool, CancellationToken)"/>.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="world">The World (see <see cref="CatalogWorld.TryParse(string?, out CatalogWorld?)"/>).</param>
    /// <param name="branch">The branch ("stable" or empty, "alpha"..."zulu", "explo/{name}").</param>
    /// <param name="includeDeprecated">True to list the deprecated profiles too.</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The profiles or null on error (errors are logged).</returns>
    public Task<IReadOnlyList<CatalogProfileEntry>?> GetProfilesAsync( IActivityMonitor monitor,
                                                                      string world,
                                                                      string branch,
                                                                      bool includeDeprecated,
                                                                      CancellationToken cancel = default )
    {
        var w = ParseWorld( monitor, world );
        return w == null
                ? Task.FromResult<IReadOnlyList<CatalogProfileEntry>?>( null )
                : _sources.GetProfilesAsync( monitor, w, branch ?? "", includeDeprecated, cancel );
    }

    /// <summary>
    /// Reads a profile of a World without opening its catalog (its packages are not analyzed): the one of an opened
    /// catalog is its <see cref="CatalogSource.Profile"/>.
    /// See <see cref="CatalogSources.ReadProfileAsync(IActivityMonitor, CatalogWorld, TimeVersion, CancellationToken)"/>.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="world">The World (see <see cref="CatalogWorld.TryParse(string?, out CatalogWorld?)"/>).</param>
    /// <param name="version">The version of the profile.</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The profile or null on error (errors are logged).</returns>
    public Task<PublishedProfile?> ReadProfileAsync( IActivityMonitor monitor, string world, string version, CancellationToken cancel = default )
    {
        var w = ParseWorld( monitor, world );
        if( w == null ) return Task.FromResult<PublishedProfile?>( null );
        if( !TimeVersion.TryParse( version, out var v ) )
        {
            monitor.Error( $"Invalid profile version '{version}'." );
            return Task.FromResult<PublishedProfile?>( null );
        }
        return _sources.ReadProfileAsync( monitor, w, v, cancel );
    }

    /// <summary>
    /// Reads a profile of a World and its upstream profiles (see <see cref="CatalogSources.ResolveChainAsync"/>) without
    /// opening its catalog: the <see cref="CatalogSource.Chain"/> of its opened catalog, otherwise the local profile of
    /// the World when it has this version (see <see cref="ReadLocalProfileAsync"/>), otherwise the published one.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="world">The World (see <see cref="CatalogWorld.TryParse(string?, out CatalogWorld?)"/>).</param>
    /// <param name="version">The version of the profile.</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The chain or null on error (errors are logged).</returns>
    public async Task<ProfileChain?> ReadChainAsync( IActivityMonitor monitor, string world, string version, CancellationToken cancel = default )
    {
        if( TryGetOpened( world, version ) is { } opened ) return opened.Catalog.Source.Chain;
        var w = ParseWorld( monitor, world );
        if( w == null ) return null;
        if( !TimeVersion.TryParse( version, out var v ) )
        {
            monitor.Error( $"Invalid profile version '{version}'." );
            return null;
        }
        var profile = TryGetLocalProfile( w, v ) ?? await _sources.ReadProfileAsync( monitor, w, v, cancel ).ConfigureAwait( false );
        return profile != null ? await _sources.ResolveChainAsync( monitor, profile, cancel ).ConfigureAwait( false ) : null;
    }

    /// <summary>
    /// Finds the profile of a World that carries the versions of a solution: a published one, or the local profile of
    /// the World when the solution is in a clone of its Stack and nothing published carries them (see
    /// <see cref="ReadLocalProfileAsync"/> and <see cref="IsLocalProfile(PublishedProfile)"/>).
    /// See <see cref="CatalogSources.FindProfileAsync"/>.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="world">The World (see <see cref="CatalogWorld.TryParse(string?, out CatalogWorld?)"/>).</param>
    /// <param name="references">The package references of the solution.</param>
    /// <param name="folder">The solution folder: its local profile is the last candidate. Null for the published profiles only.</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The profile or null when none carries them (or on error: logged).</returns>
    public async Task<PublishedProfile?> FindProfileAsync( IActivityMonitor monitor,
                                                           string world,
                                                           IReadOnlyCollection<PackageInstance> references,
                                                           string? folder = null,
                                                           CancellationToken cancel = default )
    {
        var w = ParseWorld( monitor, world );
        if( w == null ) return null;
        var local = folder != null ? await ReadLocalProfileAsync( monitor, w, folder, cancel ).ConfigureAwait( false ) : null;
        return await _sources.FindProfileAsync( monitor, w, references, local, cancel ).ConfigureAwait( false );
    }

    /// <summary>
    /// Reads the local profile of a World for a solution folder (see <see cref="CatalogSources.ReadLocalProfileAsync"/>):
    /// it becomes the local profile of the World, the one that <see cref="OpenAsync"/> opens for its version.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="world">The World (see <see cref="CatalogWorld.TryParse(string?, out CatalogWorld?)"/>).</param>
    /// <param name="folder">The solution folder.</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The local profile or null (none, or on error: logged).</returns>
    public async Task<PublishedProfile?> ReadLocalProfileAsync( IActivityMonitor monitor, string world, string folder, CancellationToken cancel = default )
    {
        var w = ParseWorld( monitor, world );
        return w != null ? await ReadLocalProfileAsync( monitor, w, folder, cancel ).ConfigureAwait( false ) : null;
    }

    async Task<PublishedProfile?> ReadLocalProfileAsync( IActivityMonitor monitor, CatalogWorld world, string folder, CancellationToken cancel )
    {
        var local = await CatalogSources.ReadLocalProfileAsync( monitor, world, folder, cancel ).ConfigureAwait( false );
        if( local != null ) _localProfiles[world] = local;
        return local;
    }

    /// <summary>
    /// Gets whether a profile is the local profile of its World that was read last (see <see cref="ReadLocalProfileAsync"/>).
    /// </summary>
    /// <param name="profile">The profile.</param>
    /// <returns>True for a local profile.</returns>
    public bool IsLocalProfile( PublishedProfile profile ) => _localProfiles.Values.Any( p => ReferenceEquals( p, profile ) );

    /// <summary>
    /// Gets whether a version is the one of the local profile of a World that was read last (see <see cref="ReadLocalProfileAsync"/>).
    /// </summary>
    /// <param name="world">The World.</param>
    /// <param name="version">The version.</param>
    /// <returns>True for the version of the local profile of the World.</returns>
    public bool IsLocalProfile( string world, string version )
    {
        return CatalogWorld.TryParse( world, out var w ) && TimeVersion.TryParse( version, out var v ) && TryGetLocalProfile( w, v ) != null;
    }

    // The local profile of a World when it has this version.
    PublishedProfile? TryGetLocalProfile( CatalogWorld world, TimeVersion version )
    {
        return _localProfiles.TryGetValue( world, out var local ) && local.Version.Equals( version ) ? local : null;
    }

    static CatalogWorld? ParseWorld( IActivityMonitor monitor, string? world )
    {
        if( CatalogWorld.TryParse( world, out var w ) ) return w;
        monitor.Error( $"Invalid World '{world}': a GitHub Stack URL (optionally followed by '/tree/main/@{{LTS}}') or an existing local folder is expected." );
        return null;
    }

    /// <summary>
    /// Gets how the workers reference the analyzer: the configured <see cref="ConfiguratorConfiguration.AnalyzerProject"/>
    /// (see <see cref="AnalyzerReference.FromProject(string)"/>), otherwise the CK.Configurator.Catalog.Worker package of
    /// the version of CK.Configurator.Catalog. Null for a development build (the zero version) that doesn't configure
    /// its analyzer project.
    /// </summary>
    public AnalyzerReference? Analyzer => _analyzer;

    static AnalyzerReference? GetDefaultAnalyzer()
    {
        // The informational version is "Version/Sha/Date": the version of the package.
        var info = typeof( CatalogCache ).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var version = info?.Split( '/' )[0];
        // A development build has the zero version ("0.0.0-0"): the versions of the configurator's own line start with it
        // ("0.0.0-0.uc.2") and are real versions.
        return string.IsNullOrEmpty( version ) || version == "0.0.0-0"
                ? null
                : AnalyzerReference.FromPackage( version );
    }

    /// <summary>
    /// An opened catalog.
    /// </summary>
    public sealed class OpenedCatalog
    {
        readonly ConfiguratorCatalogService _service;
        readonly string _workerFolder;
        readonly AnalyzerReference _analyzer;
        CatalogWorkerServer? _server;

        internal OpenedCatalog( ConfiguratorCatalogService service, CatalogModel catalog, string workerFolder, AnalyzerReference analyzer )
        {
            _service = service;
            Catalog = catalog;
            _workerFolder = workerFolder;
            _analyzer = analyzer;
        }

        /// <summary>
        /// Gets the catalog.
        /// </summary>
        public CatalogModel Catalog { get; }

        /// <summary>
        /// Gets whether this catalog has a worker (a catalog registered by the tests has none).
        /// </summary>
        internal bool HasWorker => _workerFolder.Length > 0;

        /// <summary>
        /// Gets what computes the sets of a catalog registered by the tests (a worker that fails), null otherwise.
        /// </summary>
        internal Func<AppSetRequest, (AppSetResult? Result, string? Error)>? ComputeSet { get; init; }

        // A catalog registered by the tests: the models of its CKonf plugins and their analysis (no worker).
        internal IReadOnlyList<string>? PluginModels { get; init; }

        internal Func<AnalyzeRequest, AnalyzeResult?>? Analyze { get; init; }

        internal Func<HandlerSourcesRequest, HandlerSourcesResult?>? HandlerSources { get; init; }

        /// <summary>
        /// Gets the activities of the backend (<see cref="ConfiguratorCatalogService.Activity"/>).
        /// </summary>
        public ConfiguratorActivity Activity => _service._activity;

        /// <summary>
        /// Gets how the workers of this catalog reference the analyzer (the worker of its source, the workers of the
        /// local code of the solutions).
        /// </summary>
        public AnalyzerReference Analyzer => _analyzer;

        /// <summary>
        /// Gets the worker server of the catalog (started on the first call, restarted if it has exited).
        /// </summary>
        /// <param name="monitor">The monitor to use.</param>
        /// <param name="cancel">Optional cancellation token.</param>
        /// <returns>The server or null on error.</returns>
        public async Task<CatalogWorkerServer?> GetServerAsync( IActivityMonitor monitor, CancellationToken cancel = default )
        {
            // A catalog registered by the tests has no worker.
            if( _workerFolder.Length == 0 ) return null;
            await _service._gate.WaitAsync( cancel ).ConfigureAwait( false );
            try
            {
                if( _server != null && !_server.IsRunning )
                {
                    await _server.DisposeAsync().ConfigureAwait( false );
                    _server = null;
                }
                if( _server == null )
                {
                    using var activity = _service._activity.Start( "CK.Configurator.Activity.StartWorker" );
                    _server = await CatalogWorker.StartServerAsync( monitor, Catalog.Source, _workerFolder, _analyzer, activity.OnWorkerStep, cancel )
                                                 .ConfigureAwait( false );
                }
                return _server;
            }
            finally
            {
                _service._gate.Release();
            }
        }

        internal ValueTask DisposeAsync() => _server?.DisposeAsync() ?? ValueTask.CompletedTask;
    }

    /// <summary>
    /// Gets the long activities that run now (the client shows them while it waits).
    /// </summary>
    public ConfiguratorActivity Activity => _activity;

    /// <summary>
    /// Registers a catalog as opened, without a worker (the tests: the sets of the Apps are not computed).
    /// </summary>
    /// <param name="world">The World.</param>
    /// <param name="version">The version of the profile.</param>
    /// <param name="catalog">The catalog.</param>
    /// <returns>The opened catalog.</returns>
    internal OpenedCatalog AddOpened( string world,
                                      string version,
                                      CatalogModel catalog,
                                      Func<AppSetRequest, (AppSetResult? Result, string? Error)>? computeSet = null,
                                      IReadOnlyList<string>? pluginModels = null,
                                      Func<AnalyzeRequest, AnalyzeResult?>? analyze = null,
                                      Func<HandlerSourcesRequest, HandlerSourcesResult?>? handlerSources = null )
    {
        var opened = new OpenedCatalog( this, catalog, "", _analyzer! ) { ComputeSet = computeSet, PluginModels = pluginModels, Analyze = analyze, HandlerSources = handlerSources };
        _catalogs[$"{CatalogWorld.Parse( world )}|{TimeVersion.Parse( version )}"] = opened;
        return opened;
    }

    /// <summary>
    /// Gets the catalog of a source when it is already opened (it is never opened here: this doesn't wait).
    /// </summary>
    /// <param name="world">The World.</param>
    /// <param name="version">The version of the profile.</param>
    /// <returns>The opened catalog or null.</returns>
    public OpenedCatalog? TryGetOpened( string world, string version )
    {
        if( !CatalogWorld.TryParse( world, out var w ) || !TimeVersion.TryParse( version, out var v ) ) return null;
        return _catalogs.TryGetValue( $"{w}|{v}", out var opened ) ? opened : null;
    }

    /// <summary>
    /// Opens (or gets) the catalog of a source.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="world">The World (see <see cref="CatalogWorld.TryParse(string?, out CatalogWorld?)"/>).</param>
    /// <param name="version">The version of the profile.</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The opened catalog or null on error (errors are logged).</returns>
    /// <exception cref="CatalogProfileTooOldException">The packages of the profile are too old for the configurator.</exception>
    public async Task<OpenedCatalog?> OpenAsync( IActivityMonitor monitor, string world, string version, CancellationToken cancel = default )
    {
        var w = ParseWorld( monitor, world );
        if( w == null ) return null;
        if( !TimeVersion.TryParse( version, out var v ) )
        {
            monitor.Error( $"Invalid profile version '{version}'." );
            return null;
        }
        var key = $"{w}|{v}";
        await _gate.WaitAsync( cancel ).ConfigureAwait( false );
        try
        {
            if( _catalogs.TryGetValue( key, out var opened ) ) return opened;
            using var activity = _activity.Start( "CK.Configurator.Activity.OpenCatalog", ("version", v.ToString()) );
            activity.Step = "CK.Configurator.Activity.Step.Resolving";
            // The local profile of the World when it has this version (a regular profile: it has its feeds, the local
            // one first), otherwise a published one.
            CatalogSource? source;
            if( TryGetLocalProfile( w, v ) is { } local )
            {
                var chain = await _sources.ResolveChainAsync( monitor, local, cancel ).ConfigureAwait( false );
                if( chain == null ) return null;
                if( chain.Profiles.FirstOrDefault( p => p.Feeds.Length == 0 ) is { } noFeeds )
                {
                    monitor.Error( noFeeds == local ? $"The local profile '{v}' of '{w}' has no feeds." : $"The profile '{noFeeds}' (an upstream of the local profile '{v}' of '{w}') has no feeds." );
                    return null;
                }
                source = new CatalogSource( chain );
            }
            else
            {
                source = await _sources.ResolveAsync( monitor, w, v, cancel: cancel ).ConfigureAwait( false );
                if( source == null ) return null;
            }
            var workerFolder = Path.Combine( _cache.Root, "sources", source.Profile.World.FullName, source.Profile.Version.ToString() );
            var analyzer = await AnalyzeAsync( monitor, source, workerFolder, activity, cancel ).ConfigureAwait( false );
            if( analyzer == null ) return null;
            activity.Step = "CK.Configurator.Activity.Step.LoadingCatalog";
            var catalog = CatalogModel.Load( monitor, source, _cache );
            if( catalog == null ) return null;
            opened = new OpenedCatalog( this, catalog, workerFolder, analyzer );
            _catalogs[key] = opened;
            return opened;
        }
        finally
        {
            _gate.Release();
        }
    }

    // The analyzer of a profile: the worker package of the profile itself when it has one (it is built with the packages
    // it analyzes), unless the analyzer is a project (a development build: the analyzer being developed is used) or the
    // worker is known to write another format of the analyses. The Analyzer (the worker of this version) otherwise, or
    // when the worker of the profile fails.
    async Task<AnalyzerReference?> AnalyzeAsync( IActivityMonitor monitor,
                                                 CatalogSource source,
                                                 string workerFolder,
                                                 ConfiguratorActivity.Entry activity,
                                                 CancellationToken cancel )
    {
        var fallback = Analyzer;
        var worker = source.Worker;
        if( worker != null && fallback?.ProjectPath == null )
        {
            var workerVersion = worker.Version.ToString();
            if( _cache.IsIncompatibleWorker( workerVersion ) )
            {
                monitor.Info( $"The worker of the profile ({workerVersion}) writes another format of the analyses: it is not used." );
            }
            else
            {
                var profileAnalyzer = AnalyzerReference.FromPackage( workerVersion );
                bool analyzed;
                try
                {
                    analyzed = await CatalogWorker.AnalyzeAsync( monitor, source, _cache, workerFolder, profileAnalyzer, activity.OnWorkerStep, cancel ).ConfigureAwait( false );
                }
                catch( CatalogProfileTooOldException ex )
                {
                    // The worker of the profile is built with its packages: never expected, the worker of the configurator
                    // has its chance.
                    monitor.Warn( ex.Message );
                    analyzed = false;
                }
                if( analyzed ) return profileAnalyzer;
                if( source.CatalogPackages.Any( p => _cache.HasOtherFormat( p.PackageId, p.Version.ToString() ) ) )
                {
                    _cache.SetIncompatibleWorker( workerVersion );
                    monitor.Warn( $"The worker of the profile ({workerVersion}) writes another format of the analyses: the worker of the configurator is used." );
                }
                else
                {
                    monitor.Warn( $"The worker of the profile ({workerVersion}) failed: the worker of the configurator is used." );
                }
            }
        }
        if( fallback == null )
        {
            monitor.Error( "The analyzer of the workers is unknown (a development build): \"Configurator\": { \"AnalyzerProject\": \"...\" } must configure it (ConfiguratorConfiguration.AnalyzerProject)." );
            return null;
        }
        return await CatalogWorker.AnalyzeAsync( monitor, source, _cache, workerFolder, fallback, activity.OnWorkerStep, cancel ).ConfigureAwait( false )
                ? fallback
                : null;
    }

    /// <summary>
    /// Stops the workers of the opened catalogs.
    /// </summary>
    /// <returns>The awaitable.</returns>
    public async ValueTask DisposeAsync()
    {
        foreach( var c in _catalogs.Values ) await c.DisposeAsync().ConfigureAwait( false );
        _catalogs.Clear();
        _sources.Dispose();
    }
}
