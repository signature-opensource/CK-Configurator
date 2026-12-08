namespace CK.Configurator.Catalog;

/// <summary>
/// The steps of a worker that take time (see the onStep callbacks of <see cref="CatalogWorker"/>): the configurator
/// tells the user what it waits for.
/// </summary>
public enum CatalogWorkerStep
{
    /// <summary>
    /// The worker project is built (a restore and a build: seconds, more when its packages are downloaded).
    /// </summary>
    Building,

    /// <summary>
    /// The worker server loads its packages (the first launch after a build is the slow one: an antivirus scans its
    /// new assemblies).
    /// </summary>
    Loading,

    /// <summary>
    /// The worker analyzes packages or local assemblies.
    /// </summary>
    Analyzing
}
