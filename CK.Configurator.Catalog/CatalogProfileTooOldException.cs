using System;

namespace CK.Configurator.Catalog;

/// <summary>
/// Raised by <see cref="CatalogWorker.AnalyzeAsync"/> when the packages of a profile are too old for the analyzer: they
/// predate the contracts that it uses (a type or a member is missing). The analyzer of the configurator reads the
/// profiles of its time and the later ones; an older profile is analyzed only by its own worker (a published profile
/// that has one).
/// </summary>
public sealed class CatalogProfileTooOldException : Exception
{
    /// <summary>
    /// Initializes a new exception.
    /// </summary>
    /// <param name="profile">The profile.</param>
    public CatalogProfileTooOldException( string profile )
        : base( $"The profile '{profile}' is too old for this configurator: its packages predate what the configurator uses to read them. Choose a more recent profile." )
    {
        Profile = profile;
    }

    /// <summary>
    /// Gets the profile.
    /// </summary>
    public string Profile { get; }
}
