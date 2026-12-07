using CK.Configurator.Catalog;
using System;
using System.Collections.Generic;
using System.Linq;
using CatalogModel = CK.Configurator.Catalog.Catalog;

namespace CK.Configurator;

/// <summary>
/// The requirements of a configurable type (its non optional <c>[Requires&lt;T&gt;]</c>), as the engine of CK.AppIdentity
/// reads them: a party component (a feature of the catalog) or a party component abstraction (an interface that some
/// features implement, <see cref="TypeAnalysis.Abstractions"/>). A requirement that the catalog doesn't know is ignored.
/// </summary>
static class EditorRequirements
{
    /// <summary>
    /// Gets the requirements of a type.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <param name="catalog">The catalog.</param>
    /// <returns>Its requirements that the catalog knows.</returns>
    public static IEnumerable<EditorRequirement> Of( TypeAnalysis type, CatalogModel catalog )
    {
        foreach( var r in type.Relations )
        {
            if( r.Kind != "Requires" || r.IsOptional ) continue;
            if( catalog.FindType( r.Target )?.Type is { Configurable: not null } target )
            {
                yield return new EditorRequirement( r.Target, target, [] );
                continue;
            }
            var implementations = catalog.Packages.SelectMany( p => p.Assemblies ).SelectMany( a => a.Types )
                                         .Where( t => t.Configurable != null && t.Abstractions.Contains( r.Target, StringComparer.Ordinal ) )
                                         .DistinctBy( t => t.FullName )
                                         .ToList();
            if( implementations.Count > 0 ) yield return new EditorRequirement( r.Target, null, implementations );
        }
    }
}

/// <summary>
/// A requirement of a configurable type (<see cref="EditorRequirements"/>).
/// </summary>
/// <param name="Target">The full name of the required type.</param>
/// <param name="Type">The required configurable type, null for an abstraction.</param>
/// <param name="Implementations">The configurable types that implement the abstraction (empty for a configurable type).</param>
sealed record EditorRequirement( string Target, TypeAnalysis? Type, IReadOnlyList<TypeAnalysis> Implementations )
{
    /// <summary>
    /// Gets the name of the requirement as it is shown: the configuration name of the type ("TypeScript"), or the name
    /// of the abstraction and the names of its implementations ("IWebAppBuild (NgApp)").
    /// </summary>
    public string DisplayName => Type != null
                                    ? Type.Configurable!.Name
                                    : $"{Target.Substring( Target.LastIndexOf( '.' ) + 1 )} ({string.Join( ", ", Implementations.Select( i => i.Configurable!.Name ).Distinct().Order( StringComparer.Ordinal ) )})";
}
