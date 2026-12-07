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
/// </summary>
static class EditorParties
{
    const StringComparison _comparison = StringComparison.OrdinalIgnoreCase;
    const string _defaultEnvironment = "#Dev";
    static readonly string[] _fleetKeys = ["InstanceCount", "Instances", "MaxInstanceCount"];

    /// <summary>
    /// The parties of the Apps of a view, the derived values of their "AppIdentity" and the problems of the ones written.
    /// </summary>
    /// <param name="Parties">The party of each App.</param>
    /// <param name="Derived">The values of the keys that are derived (shown, never edited).</param>
    /// <param name="Problems">The derived keys that are written.</param>
    public sealed record Result( IReadOnlyList<EditorPartyData> Parties,
                                 IReadOnlyList<EditorDerivedValueData> Derived,
                                 IReadOnlyList<EditorProblemData> Problems );

    /// <summary>
    /// Computes the parties of the Apps of a view.
    /// </summary>
    /// <param name="central">The central configuration (its Apps).</param>
    /// <param name="view">The deployment of the view, null for the central configuration.</param>
    /// <param name="nodes">The properties of the view.</param>
    /// <returns>The parties, the derived values and the problems.</returns>
    public static Result Compute( CentralConfiguration central, string? view, IReadOnlyList<EditorNodeData> nodes )
    {
        var byPath = new Dictionary<string, EditorNodeData>( StringComparer.OrdinalIgnoreCase );
        foreach( var n in nodes )
        {
            if( n.Origin != EditorTree.RemovedOrigin && n.Kind != EditorAnnotations.AbsentKind ) byPath[n.Path] = n;
        }
        var (domain, environment) = DomainAndEnvironment( central, view, byPath );
        var parties = new List<EditorPartyData>();
        var derived = new List<EditorDerivedValueData>();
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
            if( appDomain == null )
            {
                parties.Add( new EditorPartyData( appPath, party, writtenFullName, false ) );
                continue;
            }
            var fullName = $"{appDomain}/{(isFleet ? $"{party}-{{Name}}" : party)}/{environment}";
            if( isFleet && writtenFullName != null )
            {
                parties.Add( new EditorPartyData( appPath, party, writtenFullName, false ) );
            }
            else
            {
                parties.Add( new EditorPartyData( appPath, party, fullName, true ) );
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

            void Derive( string key, string value, string message, bool warnWhenSame )
            {
                var path = $"{identity}:{key}";
                derived.Add( new EditorDerivedValueData( path, JsonSerializer.Serialize( value ) ) );
                if( !byPath.TryGetValue( path, out var n ) ) return;
                var written = ReadString( byPath, path );
                var same = warnWhenSame && written != null && written.Equals( value, _comparison );
                problems.Add( new EditorProblemData( n.Path, same ? "Warning" : "Error", message, Fix: EditorProblemData.RemoveFix ) );
            }
        }
        return new Result( parties, derived, problems );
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
/// <param name="FullName">Its full name, null when it has no domain and doesn't write it.</param>
/// <param name="IsDerived">Whether the full name is derived (otherwise, it is written: no domain, a fleet).</param>
public sealed record EditorPartyData( string AppPath, string Party, string? FullName, bool IsDerived );

/// <summary>
/// A key whose value is derived from the configuration (<see cref="EditorParties"/>): it is shown, never edited.
/// </summary>
/// <param name="Path">The path of the key.</param>
/// <param name="Value">The JSON text of its value.</param>
public sealed record EditorDerivedValueData( string Path, string Value );
