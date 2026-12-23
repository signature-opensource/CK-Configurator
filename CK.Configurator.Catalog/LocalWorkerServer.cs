using CK.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CK.Configurator.Catalog;

/// <summary>
/// The worker of the local code of an AppContext running as a server (see <see cref="CatalogWorker.StartLocalServerAsync"/>):
/// it has the local assemblies of the AppContext as its Builder has them, analyzes them (<see cref="AnalyzeAsync"/>) and
/// hosts the CKonf plugins of the profile with them (<see cref="Server"/>, <see cref="AnalyzeRequest.LocalAssemblies"/>).
/// </summary>
public sealed class LocalWorkerServer : IAsyncDisposable
{
    readonly IReadOnlyDictionary<string, Guid?> _mvids;
    PluginsResult? _plugins;

    internal LocalWorkerServer( CatalogWorkerServer server,
                                string folder,
                                string stamp,
                                IReadOnlyDictionary<string, Guid?> mvids,
                                bool hasPluginPackages )
    {
        Server = server;
        Folder = folder;
        Stamp = stamp;
        _mvids = mvids;
        HasPluginPackages = hasPluginPackages;
        Identity = $"{stamp}|{string.Join( '|', mvids.OrderBy( kv => kv.Key, StringComparer.OrdinalIgnoreCase ).Select( kv => $"{kv.Key}:{kv.Value}" ) )}";
    }

    /// <summary>
    /// Gets the server: the CKonf plugins analyze the sections of the Apps of the AppContext with their local code.
    /// </summary>
    public CatalogWorkerServer Server { get; }

    /// <summary>
    /// Gets the folder of the worker project.
    /// </summary>
    public string Folder { get; }

    internal string Stamp { get; }

    /// <summary>
    /// Gets whether the worker references the packages of the CKonf plugins of the profile.
    /// </summary>
    public bool HasPluginPackages { get; }

    /// <summary>
    /// Gets a key of what the worker runs (its generated project and the MVIDs of its local assemblies): the results of
    /// its analyses change with it.
    /// </summary>
    public string Identity { get; }

    /// <summary>
    /// Gets whether the worker process is running.
    /// </summary>
    public bool IsRunning => Server.IsRunning;

    /// <summary>
    /// Gets the plugins of the worker (asked once): their models are empty when it has none.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The plugins, null when the worker failed.</returns>
    public async Task<PluginsResult?> GetPluginsAsync( IActivityMonitor monitor, CancellationToken cancel = default )
    {
        if( _plugins != null ) return _plugins;
        var r = await Server.GetPluginsAsync( monitor, cancel ).ConfigureAwait( false );
        if( r != null ) _plugins = r;
        return r;
    }

    /// <summary>
    /// Analyzes the local assemblies of the worker (<see cref="LocalRequest"/>). When they are the ones of
    /// <paramref name="previous"/> (their MVIDs), the previous analysis is returned.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="previous">The previous analysis, if any.</param>
    /// <param name="onStep">Optional callback of the steps (<see cref="CatalogWorkerStep.Analyzing"/> when the assemblies changed).</param>
    /// <param name="cancel">Optional cancellation token.</param>
    /// <returns>The analysis or null on error.</returns>
    public async Task<LocalCodeAnalysis?> AnalyzeAsync( IActivityMonitor monitor,
                                                        LocalCodeAnalysis? previous = null,
                                                        Action<CatalogWorkerStep>? onStep = null,
                                                        CancellationToken cancel = default )
    {
        if( previous != null
            && previous.Assemblies.Count == _mvids.Count
            && _mvids.All( m => previous.Assemblies.Any( a => a.Analysis.Name.Equals( m.Key, StringComparison.OrdinalIgnoreCase ) && a.Mvid == m.Value ) ) )
        {
            monitor.Info( "The local assemblies didn't change: their analysis is the previous one." );
            return previous;
        }
        onStep?.Invoke( CatalogWorkerStep.Analyzing );
        var analysis = await Server.AnalyzeLocalAsync( monitor, _mvids.Keys.ToList(), Path.Combine( Folder, "local.json" ), cancel ).ConfigureAwait( false );
        if( analysis == null ) monitor.Error( "The worker of the local code failed." );
        return analysis;
    }

    // Whether the worker runs the generated project of this stamp and the local assemblies of the outputs of the
    // projects that it references (the check's build of the Builder): the first one found in their Debug outputs.
    internal bool IsUpToDate( string stamp, IReadOnlyList<string> projects, IReadOnlyList<string> localAssemblies )
    {
        if( !IsRunning || stamp != Stamp ) return false;
        var names = localAssemblies.ToHashSet( StringComparer.OrdinalIgnoreCase );
        if( !names.SetEquals( _mvids.Keys ) ) return false;
        var outputs = projects.Select( p => Path.Combine( Path.GetDirectoryName( Path.GetFullPath( p ) )!, "bin", "Debug", "net10.0" ) ).ToList();
        foreach( var (name, mvid) in _mvids )
        {
            var file = outputs.Select( o => Path.Combine( o, name + ".dll" ) ).FirstOrDefault( File.Exists );
            if( file == null || mvid == null || CatalogWorker.ReadMvid( file ) != mvid ) return false;
        }
        return true;
    }

    /// <summary>
    /// Stops the worker (it releases its assemblies).
    /// </summary>
    /// <returns>The awaitable.</returns>
    public ValueTask DisposeAsync() => Server.DisposeAsync();
}
