using CK.Configurator.Catalog;
using CK.Core;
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
/// The local code of the Apps of the opened solution (LA): its analysis per AppContext, as its Builder sees it
/// (<see cref="CatalogWorker.AnalyzeLocalAsync"/>), done by the check of the builders after their builds and kept in the
/// cache of the configurator (one file per AppContext: a local assembly has no version, the shared package cache is not
/// for it). A failed analysis keeps the last one.
/// <para>
/// The catalog of the solution is the one of its source with the local code (<see cref="Combine"/>): a type of the local
/// code is known everywhere, the set of an App says where it applies (only in the App whose local code it is).
/// </para>
/// </summary>
sealed class EditorLocalCode
{
    readonly Lock _lock = new();
    readonly Dictionary<string, LocalCodeAnalysis> _analyses = new( StringComparer.OrdinalIgnoreCase );
    readonly Dictionary<string, DateTime> _failures = new( StringComparer.OrdinalIgnoreCase );
    string? _root;
    int _version;
    (Catalog.Catalog Source, string Key, Catalog.Catalog Combined)? _combined;

    /// <summary>
    /// Gets the folder of the local code of a solution in the cache of the configurator: "local/{name}-{hash}" (the name
    /// of the solution folder and a hash of its path).
    /// </summary>
    /// <param name="cacheRoot">The root of the cache.</param>
    /// <param name="solutionFolder">The folder of the solution.</param>
    /// <returns>The folder.</returns>
    public static string GetRoot( string cacheRoot, string solutionFolder )
    {
        var full = Path.GetFullPath( solutionFolder ).TrimEnd( Path.DirectorySeparatorChar );
        var hash = Convert.ToHexStringLower( SHA256.HashData( Encoding.UTF8.GetBytes( full.ToLowerInvariant() ) ) )[..12];
        return Path.Combine( cacheRoot, "local", $"{Path.GetFileName( full )}-{hash}" );
    }

    /// <summary>
    /// Opens the local code of a solution: the analyses of its AppContexts that the cache has.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="cacheRoot">The root of the cache.</param>
    /// <param name="solutionFolder">The folder of the solution.</param>
    public void Open( IActivityMonitor monitor, string cacheRoot, string solutionFolder )
    {
        var root = GetRoot( cacheRoot, solutionFolder );
        var suffix = $".v{PackageAnalysis.Format}.json";
        var analyses = new Dictionary<string, LocalCodeAnalysis>( StringComparer.OrdinalIgnoreCase );
        if( Directory.Exists( root ) )
        {
            foreach( var f in Directory.EnumerateFiles( root, "*" + suffix ) )
            {
                var name = Path.GetFileName( f )[..^suffix.Length];
                try
                {
                    analyses[name] = CatalogJson.ReadLocal( File.ReadAllBytes( f ) );
                }
                catch( Exception ex )
                {
                    monitor.Warn( $"Unreadable analysis of the local code '{f}': it is ignored (the next check analyzes it again).", ex );
                }
            }
        }
        lock( _lock )
        {
            _root = root;
            _analyses.Clear();
            foreach( var (k, v) in analyses ) _analyses[k] = v;
            _failures.Clear();
            ++_version;
        }
    }

    /// <summary>
    /// Forgets the local code (the solution is closed).
    /// </summary>
    public void Clear()
    {
        lock( _lock )
        {
            _root = null;
            _analyses.Clear();
            _failures.Clear();
            _combined = null;
            ++_version;
        }
    }

    /// <summary>
    /// Finds the analysis of the local code of an AppContext.
    /// </summary>
    /// <param name="appContext">The name of the AppContext.</param>
    /// <returns>The analysis or null.</returns>
    public LocalCodeAnalysis? Find( string appContext )
    {
        lock( _lock ) return _analyses.GetValueOrDefault( appContext );
    }

    /// <summary>
    /// Gets when the last analysis of the local code of an AppContext failed, null when it didn't.
    /// </summary>
    /// <param name="appContext">The name of the AppContext.</param>
    /// <returns>The date of the failure or null.</returns>
    public DateTime? FailureOf( string appContext )
    {
        lock( _lock ) return _failures.TryGetValue( appContext, out var d ) ? d : null;
    }

    /// <summary>
    /// Sets the analysis of an AppContext (the tests: no worker).
    /// </summary>
    /// <param name="appContext">The name of the AppContext.</param>
    /// <param name="analysis">Its analysis.</param>
    internal void Set( string appContext, LocalCodeAnalysis analysis )
    {
        lock( _lock )
        {
            _analyses[appContext] = analysis;
            _failures.Remove( appContext );
            ++_version;
        }
    }

    /// <summary>
    /// Gets the catalog of a source with the local code of the AppContexts (<see cref="Catalog.Catalog.WithLocalCode"/>):
    /// the source itself when none is analyzed.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="source">The catalog of the source.</param>
    /// <param name="appContexts">The AppContexts of the solution (the analyses of the other ones are ignored).</param>
    /// <returns>The catalog.</returns>
    public Catalog.Catalog Combine( IActivityMonitor monitor, Catalog.Catalog source, IEnumerable<string> appContexts )
    {
        lock( _lock )
        {
            var analyses = appContexts.Select( a => _analyses.GetValueOrDefault( a ) ).Where( a => a != null ).Select( a => a! ).ToList();
            if( analyses.Count == 0 ) return source;
            var key = $"{_version}|{string.Join( '|', appContexts )}";
            if( _combined is { } c && c.Source == source && c.Key == key ) return c.Combined;
            var combined = source.WithLocalCode( monitor, analyses );
            _combined = (source, key, combined);
            return combined;
        }
    }

    /// <summary>
    /// Analyzes the local code of an AppContext and keeps it (its file in the cache). On failure, the last analysis stays
    /// (<see cref="FailureOf"/> tells it).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="opened">The opened catalog of the solution (its feeds and its analyzer).</param>
    /// <param name="solutionFolder">The folder of the solution.</param>
    /// <param name="appContext">The name of the AppContext.</param>
    /// <param name="appProjects">The project files of its Apps.</param>
    /// <param name="localAssemblies">The assembly names of their local code.</param>
    /// <param name="cancel">The cancellation token.</param>
    /// <returns>True on success, false on error.</returns>
    public async Task<bool> AnalyzeAsync( IActivityMonitor monitor,
                                          ConfiguratorCatalogService.OpenedCatalog opened,
                                          string solutionFolder,
                                          string appContext,
                                          IReadOnlyList<string> appProjects,
                                          IReadOnlyList<string> localAssemblies,
                                          CancellationToken cancel )
    {
        string root;
        LocalCodeAnalysis? previous;
        lock( _lock )
        {
            if( _root == null ) return false;
            root = _root;
            previous = _analyses.GetValueOrDefault( appContext );
        }
        LocalCodeAnalysis? analysis = null;
        using var activity = opened.Activity.Start( "CK.Configurator.Activity.AnalyzeLocalCode", ("appContext", appContext) );
        try
        {
            analysis = await CatalogWorker.AnalyzeLocalAsync( monitor,
                                                              opened.Catalog.Source,
                                                              solutionFolder,
                                                              appProjects,
                                                              localAssemblies,
                                                              Path.Combine( root, appContext ),
                                                              opened.Analyzer,
                                                              previous,
                                                              activity.OnWorkerStep,
                                                              cancel ).ConfigureAwait( false );
            if( analysis != null && analysis != previous )
            {
                var file = Path.Combine( root, $"{appContext}.v{PackageAnalysis.Format}.json" );
                var temp = $"{file}.{Guid.NewGuid():N}.tmp";
                File.WriteAllBytes( temp, CatalogJson.WriteLocal( analysis ) );
                File.Move( temp, file, overwrite: true );
            }
        }
        catch( Exception ex ) when( ex is not OperationCanceledException )
        {
            monitor.Error( $"The analysis of the local code of '{appContext}' failed.", ex );
            analysis = null;
        }
        lock( _lock )
        {
            // The solution has been closed or opened again meanwhile.
            if( _root != root ) return false;
            if( analysis != null )
            {
                if( analysis != previous )
                {
                    _analyses[appContext] = analysis;
                    ++_version;
                }
                if( _failures.Remove( appContext ) ) ++_version;
                return true;
            }
            _failures[appContext] = DateTime.UtcNow;
            ++_version;
            return false;
        }
    }

    /// <summary>
    /// Adds the problems of the local code of the Apps: not analyzed yet (or a local assembly that the analysis doesn't
    /// have), or the last analysis failed.
    /// </summary>
    /// <param name="sets">The sets of the Apps (the central view).</param>
    /// <param name="problems">Collects the problems.</param>
    public void Check( IReadOnlyList<EditorAppSet> sets, List<EditorProblemData> problems )
    {
        foreach( var set in sets )
        {
            if( set.LocalProjects.Count == 0 ) continue;
            var appContext = AppContextOf( set );
            if( appContext == null ) continue;
            var analysis = Find( appContext );
            var failure = FailureOf( appContext );
            var missing = set.LocalProjects.Where( p => analysis == null
                                                        || !analysis.Assemblies.Any( a => a.Analysis.Name.Equals( p, StringComparison.OrdinalIgnoreCase ) ) )
                                           .ToList();
            if( failure != null )
            {
                problems.Add( new EditorProblemData( set.AppPath,
                                                     analysis == null || missing.Count > 0 ? "Warning" : "Info",
                                                     analysis == null
                                                        ? $"The analysis of the local code of the App '{set.AppName}' failed (see the logs): its types are unknown."
                                                        : $"The local code of the App '{set.AppName}' is analyzed as of {analysis.Date.ToLocalTime():g}: its last analysis failed (see the logs)." ) );
            }
            else if( missing.Count > 0 )
            {
                problems.Add( new EditorProblemData( set.AppPath, "Info",
                                                     $"The local code of the App '{set.AppName}' ('{string.Join( "', '", missing )}') is not analyzed yet: its types are unknown until the check by the builders analyzes it." ) );
            }
        }
    }

    /// <summary>
    /// Gets the AppContext of an App: the "AppContexts:{Name}:..." of its path.
    /// </summary>
    /// <param name="set">The set of the App.</param>
    /// <returns>The name of its AppContext, null when the path is not the one of an App.</returns>
    internal static string? AppContextOf( EditorAppSet set )
    {
        var segments = set.AppPath.Split( ':' );
        return segments.Length >= 3 && segments[0].Equals( "AppContexts", StringComparison.OrdinalIgnoreCase ) ? segments[1] : null;
    }
}
