using CK.Configurator.Catalog;
using System;
using System.Collections.Generic;
using System.Threading;

namespace CK.Configurator;

/// <summary>
/// The long activities that the backend runs now (opening a catalog, starting its worker, computing the set of an App,
/// analyzing the local code): a client shows them while it waits (IGetActivitiesQCommand). An activity is started by
/// <see cref="Start"/> and ends when its <see cref="Entry"/> is disposed. Its key and its step are locale keys of the
/// client ("CK.Configurator.Activity.*"), its arguments their parameters.
/// </summary>
public sealed class ConfiguratorActivity
{
    readonly Lock _lock = new();
    readonly List<Entry> _entries = new();

    /// <summary>
    /// A running activity.
    /// </summary>
    public sealed class Entry : IDisposable
    {
        readonly ConfiguratorActivity _owner;
        string? _step;

        internal Entry( ConfiguratorActivity owner, string key, IReadOnlyDictionary<string, string> arguments )
        {
            _owner = owner;
            Key = key;
            Arguments = arguments;
            Started = DateTime.UtcNow;
        }

        /// <summary>
        /// Gets the locale key of the activity.
        /// </summary>
        public string Key { get; }

        /// <summary>
        /// Gets the parameters of the <see cref="Key"/>.
        /// </summary>
        public IReadOnlyDictionary<string, string> Arguments { get; }

        /// <summary>
        /// Gets when the activity started.
        /// </summary>
        public DateTime Started { get; }

        /// <summary>
        /// Gets or sets the locale key of the current step of the activity (null when it has none).
        /// </summary>
        public string? Step
        {
            get => Volatile.Read( ref _step );
            set => Volatile.Write( ref _step, value );
        }

        /// <summary>
        /// Sets the <see cref="Step"/> to a step of a worker ("CK.Configurator.Activity.Step.Building"...): this is the
        /// onStep callback of the <see cref="CatalogWorker"/> methods.
        /// </summary>
        /// <param name="step">The step of the worker.</param>
        public void OnWorkerStep( CatalogWorkerStep step ) => Step = $"CK.Configurator.Activity.Step.{step}";

        /// <summary>
        /// Ends the activity.
        /// </summary>
        public void Dispose()
        {
            lock( _owner._lock ) _owner._entries.Remove( this );
        }
    }

    /// <summary>
    /// Starts an activity.
    /// </summary>
    /// <param name="key">The locale key of the activity ("CK.Configurator.Activity.ComputeSet").</param>
    /// <param name="arguments">The parameters of the key.</param>
    /// <returns>The activity: disposing it ends it.</returns>
    public Entry Start( string key, params (string Name, string Value)[] arguments )
    {
        var args = new Dictionary<string, string>();
        foreach( var (name, value) in arguments ) args[name] = value;
        var e = new Entry( this, key, args );
        lock( _lock ) _entries.Add( e );
        return e;
    }

    /// <summary>
    /// Gets the running activities, the oldest first (an activity can run inside another one: computing the set of an
    /// App starts the worker of the catalog).
    /// </summary>
    public IReadOnlyList<Entry> Current
    {
        get
        {
            lock( _lock ) return _entries.ToArray();
        }
    }
}
