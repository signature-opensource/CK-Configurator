using CK.Core;
using CK.Packaging.Abstractions;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace CK.Configurator.Catalog;

/// <summary>
/// A published profile and the profiles of the upstream Worlds it was aligned on (its <see cref="PublishedProfile.Upstreams"/>,
/// then theirs): the packages of a solution on a World are the ones of its profile and the ones of its upstream profiles
/// (a solution on CK-Logistics uses the CK packages of the CK profile that CK-Logistics recorded).
/// See <see cref="CatalogSources.ResolveChainAsync"/>.
/// <para>
/// The profiles produce different packages: a package produced by two of them is an error (the chain is incoherent).
/// A profile without <see cref="PublishedProfile.Upstreams"/> (it predates them, or its World has no reference) is a
/// chain of one profile.
/// </para>
/// </summary>
public sealed class ProfileChain
{
    readonly Dictionary<string, (PackageInstance Package, PublishedProfile Producer)> _packages;
    readonly IReadOnlyDictionary<string, PackageInstance> _producedPackages;
    ImmutableArray<PublishedFeed> _feeds;

    /// <summary>
    /// Initializes a new chain. Use <see cref="CatalogSources.ResolveChainAsync"/> to resolve the upstream profiles of a
    /// profile.
    /// </summary>
    /// <param name="profile">The profile.</param>
    /// <param name="upstreams">
    /// The upstream profiles, the closest first. A World appears once (and the World of <paramref name="profile"/> doesn't),
    /// a package is produced by one profile only.
    /// </param>
    public ProfileChain( PublishedProfile profile, IEnumerable<PublishedProfile>? upstreams = null )
    {
        ArgumentNullException.ThrowIfNull( profile );
        Profile = profile;
        Upstreams = upstreams?.ToImmutableArray() ?? [];
        _packages = new Dictionary<string, (PackageInstance, PublishedProfile)>( StringComparer.OrdinalIgnoreCase );
        var worlds = new List<PublishedProfile>();
        foreach( var p in Profiles )
        {
            var sameWorld = worlds.FirstOrDefault( w => IsSameWorld( w, p ) );
            if( sameWorld != null )
            {
                throw new ArgumentException( $"The World '{p.World}' of '{p.StackUrl}' is twice in the profiles of '{profile}': '{sameWorld}' and '{p}'.", nameof( upstreams ) );
            }
            worlds.Add( p );
            foreach( var package in p.ProducedPackages.Values )
            {
                if( _packages.TryGetValue( package.PackageId, out var other ) )
                {
                    throw new ArgumentException( $"The package '{package.PackageId}' is produced by '{other.Producer}' ({other.Package.Version}) and by '{p}' ({package.Version}): the profiles of '{profile}' are incoherent.", nameof( upstreams ) );
                }
                _packages.Add( package.PackageId, (package, p) );
            }
        }
        _producedPackages = Upstreams.Length == 0
                                ? profile.ProducedPackages
                                : _packages.ToDictionary( kv => kv.Key, kv => kv.Value.Package, StringComparer.OrdinalIgnoreCase );
    }

    /// <summary>
    /// Gets the profile (the downstream one).
    /// </summary>
    public PublishedProfile Profile { get; }

    /// <summary>
    /// Gets the upstream profiles, the closest first (its <see cref="PublishedProfile.Upstreams"/> in their order, then
    /// theirs). Empty when the profile records no upstream.
    /// </summary>
    public ImmutableArray<PublishedProfile> Upstreams { get; }

    /// <summary>
    /// Gets the <see cref="Profile"/>, then the <see cref="Upstreams"/>.
    /// </summary>
    public IEnumerable<PublishedProfile> Profiles => Upstreams.Prepend( Profile );

    /// <summary>
    /// Gets the version of the <see cref="Profile"/>.
    /// </summary>
    public TimeVersion Version => Profile.Version;

    /// <summary>
    /// Gets the packages produced by the profiles, indexed by their identifier (case insensitive).
    /// </summary>
    public IReadOnlyDictionary<string, PackageInstance> ProducedPackages => _producedPackages;

    /// <summary>
    /// Gets the feeds of the profiles: the ones of the <see cref="Profile"/>, then the ones of the upstream profiles
    /// whose url is not already there. An upstream feed that has the name of a feed already there (with another url)
    /// is renamed "{StackName}-{Name}" (its credentials, when it needs some, are then looked up by this name).
    /// </summary>
    public ImmutableArray<PublishedFeed> Feeds
    {
        get
        {
            if( _feeds.IsDefault )
            {
                var feeds = ImmutableArray.CreateBuilder<PublishedFeed>();
                foreach( var p in Profiles )
                {
                    foreach( var f in p.Feeds )
                    {
                        if( feeds.Any( x => x.Url.Equals( f.Url, StringComparison.OrdinalIgnoreCase ) ) ) continue;
                        feeds.Add( feeds.Any( x => x.Name.Equals( f.Name, StringComparison.OrdinalIgnoreCase ) )
                                    ? new PublishedFeed( $"{p.World.StackName}-{f.Name}", f.Url, f.PushQualityFilter, f.SecretKey, f.PublicReadUserName, f.PublicReadPassword )
                                    : f );
                    }
                }
                _feeds = feeds.DrainToImmutable();
            }
            return _feeds;
        }
    }

    /// <summary>
    /// Gets the profile that produces a package.
    /// </summary>
    /// <param name="packageId">The package identifier.</param>
    /// <returns>The profile or null when no profile of the chain produces it.</returns>
    public PublishedProfile? GetProducer( string packageId ) => _packages.TryGetValue( packageId, out var p ) ? p.Producer : null;

    /// <summary>
    /// Gets whether a package is produced by an upstream profile (not by the <see cref="Profile"/>).
    /// </summary>
    /// <param name="packageId">The package identifier.</param>
    /// <returns>True for a package of an upstream World.</returns>
    public bool IsUpstreamPackage( string packageId ) => GetProducer( packageId ) is { } p && p != Profile;

    /// <summary>
    /// Gets whether a produced package is a tombstone of the profile that produces it (see <see cref="PublishedProfile.IsTombstone"/>).
    /// </summary>
    /// <param name="packageId">The package identifier.</param>
    /// <returns>True if the package is produced as a tombstone.</returns>
    public bool IsTombstone( string packageId ) => GetProducer( packageId )?.IsTombstone( packageId ) is true;

    /// <summary>
    /// Gets whether a profile of the chain retired packages (see <see cref="PublishedProfile.Retired"/>).
    /// </summary>
    public bool HasRetired => Profiles.Any( p => p.Retired.Length > 0 );

    /// <summary>
    /// Gets the tombstone of a retired package: the profile that produces the package says it (a tombstone), otherwise
    /// the first profile that retired it (see <see cref="PublishedProfile.TryGetRetired"/>).
    /// </summary>
    /// <param name="packageId">The package identifier.</param>
    /// <param name="tombstone">The tombstone (the package in its tombstone version).</param>
    /// <returns>True if the package is retired.</returns>
    public bool TryGetRetired( string packageId, [NotNullWhen( true )] out PackageInstance? tombstone )
    {
        if( GetProducer( packageId ) is { } producer ) return producer.TryGetRetired( packageId, out tombstone );
        foreach( var p in Profiles )
        {
            if( p.TryGetRetired( packageId, out tombstone ) ) return true;
        }
        tombstone = null;
        return false;
    }

    /// <summary>
    /// Gets whether the profiles carry the versions of a set of package references: every reference to a package of
    /// the chain is produced in its referenced version (see <see cref="PublishedProfile.Carries"/>). The other references
    /// are ignored.
    /// </summary>
    /// <param name="references">The package references.</param>
    /// <returns>True when the profiles carry the versions.</returns>
    public bool Carries( IEnumerable<PackageInstance> references )
    {
        ArgumentNullException.ThrowIfNull( references );
        foreach( var r in references )
        {
            if( _producedPackages.TryGetValue( r.PackageId, out var p ) && !p.Version.Equals( r.Version ) ) return false;
        }
        return true;
    }

    /// <summary>
    /// Gets the description of the chain: "CK-Logistics/v2026.12.20 on CK/v2026.12.18".
    /// </summary>
    /// <returns>A readable string.</returns>
    public override string ToString() => Upstreams.Length == 0
                                            ? Profile.ToString()
                                            : $"{Profile} on {Upstreams.Select( p => p.ToString() ).Concatenate()}";

    internal static bool IsSameWorld( PublishedProfile p, PublishedProfile other ) => new UpstreamProfile( p ).IsSameWorld( new UpstreamProfile( other ) );
}
