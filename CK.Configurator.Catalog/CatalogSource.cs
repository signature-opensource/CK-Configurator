using CK.Core;
using CK.Packaging.Abstractions;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CK.Configurator.Catalog;

/// <summary>
/// The source of a catalog: a published profile (one version of each package of a World) with the profiles of its
/// upstream Worlds (see <see cref="ProfileChain"/>), and the NuGet feeds from which their packages are restored: the
/// feeds of the profiles (<see cref="ProfileChain.Feeds"/>) unless others are given (a profile written before the
/// profiles carried their feeds has none). See <see cref="CatalogSources"/> to obtain the source of a profile of a
/// <see cref="CatalogWorld"/>.
/// </summary>
public sealed class CatalogSource
{
    /// <summary>
    /// Initializes a new source on a profile without its upstream profiles.
    /// </summary>
    /// <param name="profile">The published profile.</param>
    /// <param name="feeds">The feeds to use instead of the ones of the profile.</param>
    public CatalogSource( PublishedProfile profile, IReadOnlyList<PublishedFeed>? feeds = null )
        : this( new ProfileChain( profile ), feeds )
    {
    }

    /// <summary>
    /// Initializes a new source.
    /// </summary>
    /// <param name="chain">The published profile and its upstream profiles.</param>
    /// <param name="feeds">The feeds to use instead of the ones of the profiles.</param>
    public CatalogSource( ProfileChain chain, IReadOnlyList<PublishedFeed>? feeds = null )
    {
        ArgumentNullException.ThrowIfNull( chain );
        Chain = chain;
        if( feeds == null && chain.Profiles.FirstOrDefault( p => p.Feeds.Length == 0 ) is { } noFeeds )
        {
            throw new ArgumentException( $"The profile '{noFeeds}' has no feeds (it predates them): the feeds must be given.", nameof( feeds ) );
        }
        Feeds = feeds ?? (IReadOnlyList<PublishedFeed>)chain.Feeds;
        if( Feeds.Count == 0 )
        {
            throw new ArgumentException( $"No feeds are given for '{chain}'.", nameof( feeds ) );
        }
    }

    /// <summary>
    /// Gets the published profile and its upstream profiles.
    /// </summary>
    public ProfileChain Chain { get; }

    /// <summary>
    /// Gets the published profile (the <see cref="ProfileChain.Profile"/> of the <see cref="Chain"/>).
    /// </summary>
    public PublishedProfile Profile => Chain.Profile;

    /// <summary>
    /// Gets the feeds (a URL or a local folder each). Their secrets, when they need some, are never here: NuGet finds
    /// them where it always does (the user's NuGet configuration, the environment). The public read credentials (not
    /// secrets) are written in the nuget.config of the worker.
    /// </summary>
    public IReadOnlyList<PublishedFeed> Feeds { get; }

    /// <summary>
    /// Gets the packages of the profiles of the <see cref="Chain"/> that the catalog considers (see
    /// <see cref="IsCatalogPackage(string)"/>), ordered by identifier: a solution can use any package of an upstream
    /// World, not only the ones that the World of the profile consumes.
    /// </summary>
    public IEnumerable<PackageInstance> CatalogPackages => Chain.ProducedPackages.Values
                                                                .Where( p => IsCatalogPackage( p.PackageId ) )
                                                                .OrderBy( p => p.PackageId, StringComparer.OrdinalIgnoreCase );

    /// <summary>
    /// Gets the CK.Configurator.Catalog.Worker package of the <see cref="Chain"/> (the analyzer built with the packages it
    /// analyzes: the one of the CK profile for a downstream World), or null when no profile produces it (another World
    /// that records no upstream).
    /// </summary>
    public PackageInstance? Worker => Chain.ProducedPackages.GetValueOrDefault( "CK.Configurator.Catalog.Worker" );

    /// <summary>
    /// Gets whether a produced package is considered by the catalog. Excluded: the test packages ("CK.Testing.*",
    /// "*.Tests"), "CK.AppBuilder" (its build files make the referencing project run the App builder after its build)
    /// and "CK.Configurator.Catalog.Worker" (the analyzer itself: the worker project already references it).
    /// </summary>
    /// <param name="packageId">The package identifier.</param>
    /// <returns>True when the package is considered.</returns>
    public static bool IsCatalogPackage( string packageId )
    {
        return !packageId.StartsWith( "CK.Testing.", StringComparison.OrdinalIgnoreCase )
               && !packageId.EndsWith( ".Tests", StringComparison.OrdinalIgnoreCase )
               && !packageId.Equals( "CK.AppBuilder", StringComparison.OrdinalIgnoreCase )
               && !packageId.Equals( "CK.Configurator.Catalog.Worker", StringComparison.OrdinalIgnoreCase );
    }
}
