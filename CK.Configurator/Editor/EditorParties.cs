using CK.Setup;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace CK.Configurator;

/// <summary>
/// The parties of the Apps (CK.AppIdentity). The name of an App is its party name, after the segments of its domain
/// relative to the <c>"Domain"</c> (<c>"Customers.$Acme"</c>); its full name is
/// <c>"{Domain}[/{segments}]/{Party}/{Environment}"</c>: the projection of the central configuration writes it when the
/// App doesn't (CK.AppIdentity.Engine). It is a function of the configuration, never a value to write:
/// <list type="bullet">
///   <item>its <c>"AppIdentity:FullName"</c> is derived: written, it is useless (the same) or wrong;</item>
///   <item>its <c>"AppIdentity:PartyName"</c>, <c>"DomainName"</c> and <c>"EnvironmentName"</c> can't be written once
///   the full name is known (the run time refuses them).</item>
/// </list>
/// Two exceptions: without a domain (no <c>"Domain"</c> and no segments) nothing is derived (a written
/// <c>"FullName"</c> gives the domain); a fleet (<c>"InstanceCount"</c>, <c>"Instances"</c> or
/// <c>"MaxInstanceCount"</c>) writes its <c>"FullName"</c> to choose the pattern of its party name
/// (<c>"$Trolley-{Name}"</c> by default). In the view of a deployment, the domain and the environment are the ones of its
/// path ("Paris/Shop/#Staging": "Paris/Shop" and "#Staging"; "#Production" keeps the "Domain").
/// <para>
/// A remote whose party name is the one of an App (its <c>"PartyName"</c>, the party of its <c>"FullName"</c>, or
/// <c>"$"</c> and its key; a fleet by its pattern) is that App, unless it writes another domain (CK.AppIdentity.Engine
/// checks and completes it at build time). Such a remote can't be the App itself, can't write the fleet keys (they are
/// the App's: the build copies them) and can't be in the central <c>"Defaults:App"</c> (every App would have it).
/// </para>
/// <para>
/// A connection between two Apps has two sides: the App that a remote is must have the party that declares this remote in
/// its own <c>"Remotes"</c>, the App or, for a remote of a tenant domain, the party of the tenant (its key, in its domain).
/// The remotes of an Opened tenant template are not concerned: its run-time tenants have free names, no remote can be them.
/// </para>
/// </summary>
static class EditorParties
{
    const StringComparison _comparison = StringComparison.OrdinalIgnoreCase;
    const string _defaultEnvironment = "#Dev";
    static readonly string[] _fleetKeys = ["InstanceCount", "Instances", "MaxInstanceCount"];

    /// <summary>
    /// The parties of the Apps of a view and the problems of their "AppIdentity" names that are written.
    /// </summary>
    /// <param name="Parties">The party of each App.</param>
    /// <param name="Problems">The derived names that are written, the invalid remotes that are Apps.</param>
    /// <param name="Connections">The remotes that are Apps, with their other side.</param>
    public sealed record Result( IReadOnlyList<EditorPartyData> Parties,
                                 IReadOnlyList<EditorProblemData> Problems,
                                 IReadOnlyList<EditorConnectionData> Connections );

    /// <summary>
    /// Computes the parties of the Apps of a view.
    /// </summary>
    /// <param name="central">The central configuration (its Apps).</param>
    /// <param name="view">The deployment of the view, null for the central configuration.</param>
    /// <param name="nodes">The properties of the view.</param>
    /// <returns>The parties and the problems.</returns>
    public static Result Compute( CentralConfiguration central, string? view, IReadOnlyList<EditorNodeData> nodes )
    {
        var byPath = new Dictionary<string, EditorNodeData>( StringComparer.OrdinalIgnoreCase );
        foreach( var n in nodes )
        {
            if( n.Origin != EditorTree.RemovedOrigin && n.Kind != EditorAnnotations.AbsentKind && n.Kind != EditorAppSets.ImplicitKind ) byPath[n.Path] = n;
        }
        var (domain, environment) = DomainAndEnvironment( central, view, byPath );
        var parties = new List<EditorPartyData>();
        var problems = new List<EditorProblemData>();
        foreach( var app in central.AllApps )
        {
            var appPath = ConfiguratorEditorService.DocumentPath( app );
            var identity = $"{appPath}:AppIdentity";
            var parts = app.Name.Split( '.' );
            var party = parts[^1];
            var segments = string.Join( '/', parts[..^1] );
            var appDomain = domain != null
                                ? (segments.Length == 0 ? domain : $"{domain}/{segments}")
                                : (segments.Length == 0 ? null : segments);
            var isFleet = _fleetKeys.Any( k => byPath.ContainsKey( $"{appPath}:{k}" ) );
            var writtenFullName = ReadString( byPath, $"{identity}:FullName" );
            // The key of a remote that is the App: its party name (a fleet: its pattern) without its '$'.
            var remoteKey = (PartyOf( writtenFullName ) ?? (isFleet ? $"{party}-{{Name}}" : party))[1..];
            if( appDomain == null )
            {
                parties.Add( new EditorPartyData( appPath, party, null, environment, writtenFullName, false, isFleet, remoteKey ) );
                continue;
            }
            var fullName = $"{appDomain}/{(isFleet ? $"{party}-{{Name}}" : party)}/{environment}";
            if( isFleet && writtenFullName != null )
            {
                parties.Add( new EditorPartyData( appPath, party, appDomain, environment, writtenFullName, false, isFleet, remoteKey ) );
            }
            else
            {
                parties.Add( new EditorPartyData( appPath, party, appDomain, environment, fullName, true, isFleet, remoteKey ) );
                if( !isFleet )
                {
                    Derive( "FullName", fullName, writtenFullName != null && writtenFullName.Equals( fullName, _comparison )
                                                    ? $"\"AppIdentity:FullName\" is derived from the name of the App, the \"Domain\" and the environment: it is useless."
                                                    : $"\"AppIdentity:FullName\" must be \"{fullName}\": it is derived from the name of the App, the \"Domain\" and the environment.",
                            warnWhenSame: true );
                }
            }
            // Once the full name is known, the run time refuses these keys.
            var cantBeWritten = $"can't be written: the full name of the App is \"{fullName}\" (its name, the \"Domain\" and the environment).";
            Derive( "PartyName", party, $"\"AppIdentity:PartyName\" {cantBeWritten}", warnWhenSame: false );
            Derive( "DomainName", appDomain, $"\"AppIdentity:DomainName\" {cantBeWritten}", warnWhenSame: false );
            Derive( "EnvironmentName", environment, $"\"AppIdentity:EnvironmentName\" {cantBeWritten}", warnWhenSame: false );

            // A derived name that is written is a problem (its fix removes it).
            void Derive( string key, string value, string message, bool warnWhenSame )
            {
                var path = $"{identity}:{key}";
                if( !byPath.TryGetValue( path, out var n ) ) return;
                var written = ReadString( byPath, path );
                var same = warnWhenSame && written != null && written.Equals( value, _comparison );
                problems.Add( new EditorProblemData( n.Path, same ? "Warning" : "Error", message, Fix: EditorProblemData.RemoveFix ) );
            }
        }
        // The remotes that are Apps: the ones of each App and of its tenant domains.
        var children = byPath.Values.Where( n => n.Path.Length > n.Name.Length )
                                    .ToLookup( n => n.Path[..^(n.Name.Length + 1)], StringComparer.OrdinalIgnoreCase );
        var remotePaths = parties.ToDictionary( p => p, _ => new List<string>() );
        var connections = new List<EditorConnectionData>();
        foreach( var p in parties )
        {
            var identity = $"{p.AppPath}:AppIdentity";
            CheckRemotes( identity, p.Domain, p, null );
            foreach( var t in Levels( $"{identity}:Tenants" ) )
            {
                // The domain of a tenant is "{the App's domain}/{key}" unless it writes it.
                var tenantDomain = ReadString( byPath, $"{t.Path}:DomainName" )
                                   ?? DomainOf( ReadString( byPath, $"{t.Path}:FullName" ) )
                                   ?? (p.Domain != null ? $"{p.Domain}/{t.Name}" : null);
                CheckRemotes( t.Path, tenantDomain, p, t );
            }
        }
        // A remote of the central "Defaults:App" is in every App, the App itself included.
        foreach( var level in Levels( "Defaults:App:AppIdentity:Tenants" ).Select( t => t.Path ).Prepend( "Defaults:App:AppIdentity" ) )
        {
            foreach( var r in Remotes( level ) )
            {
                if( FindApp( r ) is { } target )
                {
                    problems.Add( new EditorProblemData( r.Path, "Error", $"This remote is the App {target.Party}: write it in the \"Remotes\" of the Apps that use it (\"Defaults:App\" gives it to every App, {target.Party} included)." ) );
                }
            }
        }
        return new Result( parties.Select( p => remotePaths[p].Count > 0 ? p with { RemotePaths = remotePaths[p] } : p ).ToList(), problems, connections );

        // The remotes of a level that are Apps: their App knows them; the App itself and the fleet keys are errors.
        void CheckRemotes( string level, string? levelDomain, EditorPartyData app, EditorNodeData? tenant )
        {
            foreach( var r in Remotes( level ) )
            {
                if( FindApp( r ) is not { } target ) continue;
                if( target == app )
                {
                    problems.Add( new EditorProblemData( r.Path, "Error", $"This remote is the App itself ({app.Party}): an App is not a remote of its own parties." ) );
                    continue;
                }
                remotePaths[target].Add( r.Path );
                CheckReverse( r, target, levelDomain, app, tenant );
                foreach( var k in _fleetKeys )
                {
                    if( byPath.TryGetValue( $"{r.Path}:{k}", out var n ) )
                    {
                        problems.Add( new EditorProblemData( n.Path, "Error", $"This remote is the App {target.Party}: its \"{k}\" is the one of the App (its fleet), it can't be written.", Fix: EditorProblemData.RemoveFix ) );
                    }
                }
            }
        }

        // The other side of a remote that is an App: this App has the party of the level (the App or its tenant domain) in
        // its "Remotes" (the build checks the same rule, CK.AppIdentity.Engine).
        void CheckReverse( EditorNodeData r, EditorPartyData target, string? levelDomain, EditorPartyData app, EditorNodeData? tenant )
        {
            if( tenant != null && byPath.ContainsKey( $"{tenant.Path}:MaxInstanceCount" ) )
            {
                connections.Add( new EditorConnectionData( r.Path, target.AppPath, [] ) );
                return;
            }
            var remotes = $"{target.AppPath}:AppIdentity";
            var reverses = Remotes( remotes ).Where( o => tenant == null
                                                            ? FindApp( o ) == app
                                                            : PartyNameOf( o ).Equals( tenant.Name, _comparison )
                                                              && string.Equals( WrittenDomainOf( o ) ?? target.Domain, levelDomain, _comparison ) )
                                             .Select( o => o.Path )
                                             .ToList();
            if( reverses.Count > 0 )
            {
                connections.Add( new EditorConnectionData( r.Path, target.AppPath, reverses ) );
                return;
            }
            var key = tenant?.Name ?? app.RemoteKey;
            var path = $"{remotes}:Remotes:{key}";
            // An active entry with this key is another party: only the developer can name them.
            var isFree = !Remotes( remotes ).Any( o => o.Name.Equals( key, _comparison ) );
            connections.Add( new EditorConnectionData( r.Path, target.AppPath, [] )
            {
                IsReverseMissing = true,
                MissingPath = isFree ? path : null,
                MissingJson = isFree ? ReverseJson( target, levelDomain, tenant ) : null
            } );
            var domain = tenant != null ? $" (\"DomainName\": \"{levelDomain}\")" : "";
            problems.Add( new EditorProblemData( r.Path,
                                                 "Error",
                                                 $"This remote is the App {target.Party} that doesn't have the remote \"{key}\"{domain}: a connection between two Apps is declared on both sides.",
                                                 Fix: isFree ? EditorProblemData.AddReverseRemoteFix : null,
                                                 FixArgument: isFree ? key : null ) );
        }

        // The entry of the missing side: the domain of a tenant when it is not the one of the App that gets it, and the
        // instances of a tenant template.
        string ReverseJson( EditorPartyData target, string? levelDomain, EditorNodeData? tenant )
        {
            if( tenant == null ) return "{}";
            var keys = new List<string>();
            if( levelDomain != null && !levelDomain.Equals( target.Domain, _comparison ) ) keys.Add( $"\"DomainName\": {JsonSerializer.Serialize( levelDomain )}" );
            foreach( var k in _fleetKeys )
            {
                if( byPath.TryGetValue( $"{tenant.Path}:{k}", out var n ) && n.Value != null ) keys.Add( $"\"{k}\": {n.Value}" );
            }
            return keys.Count == 0 ? "{}" : $"{{ {string.Join( ", ", keys )} }}";
        }

        // The entries of a dictionary of levels or remotes: its "Defaults" and its "$" keys are not entries.
        IEnumerable<EditorNodeData> Levels( string path ) => children[path].Where( n => !n.Name.Equals( "Defaults", _comparison )
                                                                                         && !n.Name.StartsWith( '$' ) );

        // The remotes of a level: the entries of its "Remotes" that are objects or true.
        IEnumerable<EditorNodeData> Remotes( string level ) => Levels( $"{level}:Remotes" ).Where( n => n.Kind == "Object"
                                                                                                         || (n.Kind == "Boolean" && n.Value == "true") );

        // The App that a remote is: its party name is the one of the App, and it doesn't write another domain.
        EditorPartyData? FindApp( EditorNodeData r )
        {
            var partyName = PartyNameOf( r );
            var target = parties.FirstOrDefault( p => p.RemoteKey.Equals( partyName, _comparison ) );
            if( target == null ) return null;
            var written = WrittenDomainOf( r );
            return written == null || written.Equals( target.Domain, _comparison ) ? target : null;
        }

        // The party name of a remote without its '$': its "PartyName", the party of its "FullName" or its key.
        string PartyNameOf( EditorNodeData r )
            => ReadString( byPath, $"{r.Path}:PartyName" ) is string n && !string.IsNullOrWhiteSpace( n )
                ? n.TrimStart( '$' )
                : PartyOf( ReadString( byPath, $"{r.Path}:FullName" ) )?[1..] ?? r.Name;

        // The domain that a remote writes, null when it is in the domain of its level (or of the App it is).
        string? WrittenDomainOf( EditorNodeData r )
            => ReadString( byPath, $"{r.Path}:DomainName" ) ?? DomainOf( ReadString( byPath, $"{r.Path}:FullName" ) );
    }

    // The party of a full name ("$Front"), null when it has none.
    static string? PartyOf( string? fullName ) => fullName?.Split( '/' ).FirstOrDefault( p => p.StartsWith( '$' ) );

    // The domain of a full name, written with or without its environment (null when there is no "$Party" part).
    static string? DomainOf( string? fullName )
    {
        if( fullName == null ) return null;
        var parts = fullName.Split( '/' );
        int iParty = Array.FindIndex( parts, p => p.StartsWith( '$' ) );
        return iParty > 0 ? string.Join( '/', parts, 0, iParty ) : null;
    }

    // The domain and the environment of the view: a deployment's path gives its environment, and its domain when it has
    // one ("Paris/Shop/#Staging"); the central configuration has its "Domain" and its "Environment" ("#Dev" by default).
    static (string? Domain, string Environment) DomainAndEnvironment( CentralConfiguration central,
                                                                      string? view,
                                                                      Dictionary<string, EditorNodeData> byPath )
    {
        if( view != null )
        {
            int i = view.LastIndexOf( '/' );
            return i < 0 ? (central.Domain, view) : (view[..i], view[(i + 1)..]);
        }
        return (central.Domain, ReadString( byPath, "Environment" ) ?? _defaultEnvironment);
    }

    // The value of a string property, null when it is absent or not a string.
    static string? ReadString( Dictionary<string, EditorNodeData> byPath, string path )
    {
        if( !byPath.TryGetValue( path, out var n ) || n.Kind != "String" || n.Value == null ) return null;
        try
        {
            return JsonSerializer.Deserialize<string>( n.Value );
        }
        catch( JsonException )
        {
            return null;
        }
    }
}

/// <summary>
/// The party of an App in a view (<see cref="EditorParties"/>).
/// </summary>
/// <param name="AppPath">The path of the App ("AppContexts:Front:App").</param>
/// <param name="Party">Its party name ("$Front").</param>
/// <param name="Domain">Its domain: the "Domain" of the view and the segments of its name; null without a domain.</param>
/// <param name="Environment">The environment of the view ("#Dev", "#Production").</param>
/// <param name="FullName">Its full name, null when it has no domain and doesn't write it.</param>
/// <param name="IsDerived">Whether the full name is derived (otherwise, it is written: no domain, a fleet).</param>
/// <param name="IsFleet">Whether the App is a fleet: its written full name chooses the pattern of its party name.</param>
/// <param name="RemoteKey">
/// The key of a remote that is the App in a <c>"Remotes"</c>: its party name without its '$' ("Front"; a fleet:
/// "Trolley-{Name}").
/// </param>
public sealed record EditorPartyData( string AppPath,
                                      string Party,
                                      string? Domain,
                                      string Environment,
                                      string? FullName,
                                      bool IsDerived,
                                      bool IsFleet,
                                      string RemoteKey )
{
    /// <summary>
    /// Gets the paths of the remotes of the view that are this App (the ones of the other Apps and of their tenant domains).
    /// </summary>
    public IReadOnlyList<string> RemotePaths { get; init; } = [];
}

/// <summary>
/// A remote of a view that is an App of the solution, seen from the party that declares it (<see cref="EditorParties"/>).
/// </summary>
/// <param name="Path">The path of the remote, in the "Remotes" of an App or of one of its tenant domains.</param>
/// <param name="AppPath">The path of the App that the remote is.</param>
/// <param name="ReversePaths">
/// The paths of the other side: the remotes of this App that are the party that declares the remote. Empty when the side is
/// missing (a problem on the <paramref name="Path"/>), or for a remote of an Opened tenant template (it has none).
/// </param>
public sealed record EditorConnectionData( string Path, string AppPath, IReadOnlyList<string> ReversePaths )
{
    // Whether the App that the remote is should have the other side.
    internal bool IsReverseMissing { get; init; }

    // The entry that adds the missing side; null when it is not missing or when another party has its key.
    internal string? MissingPath { get; init; }
    internal string? MissingJson { get; init; }
}
