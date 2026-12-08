using System;
using System.Collections.Generic;
using System.Linq;

namespace CK.Configurator.Catalog;

/// <summary>
/// The analysis of the local code of the Apps of an AppContext: the assemblies of the projects of the solution that its
/// App projects are (and reference), analyzed as the engine sees them (see <see cref="CatalogWorker.AnalyzeLocalAsync"/>).
/// <para>
/// A local assembly has no version: its analysis is the one of its last build (its <see cref="LocalAssembly.Mvid"/>).
/// In a catalog, each assembly is a pseudo package (<see cref="ToPackages"/>, <see cref="PackageAnalysis.IsLocal"/>).
/// </para>
/// </summary>
public sealed class LocalCodeAnalysis
{
    /// <summary>
    /// Gets when the assemblies have been analyzed (UTC).
    /// </summary>
    public required DateTime Date { get; init; }

    /// <summary>
    /// Gets the analyzed assemblies.
    /// </summary>
    public IReadOnlyList<LocalAssembly> Assemblies { get => field ?? []; init; }

    /// <summary>
    /// Gets the pseudo packages of the assemblies: one per assembly, its identifier is the assembly name and its version
    /// is <see cref="PackageAnalysis.LocalVersion"/>.
    /// </summary>
    /// <returns>The pseudo packages.</returns>
    public IEnumerable<PackageAnalysis> ToPackages() => Assemblies.Select( a => new PackageAnalysis
    {
        PackageId = a.Analysis.Name,
        Version = PackageAnalysis.LocalVersion,
        Assemblies = [a.Analysis]
    } );
}

/// <summary>
/// An assembly of a <see cref="LocalCodeAnalysis"/>.
/// </summary>
/// <param name="Mvid">The module version identifier of the analyzed assembly: a new build changes it.</param>
/// <param name="Analysis">Its analysis.</param>
public sealed record LocalAssembly( Guid Mvid, AssemblyAnalysis Analysis );
