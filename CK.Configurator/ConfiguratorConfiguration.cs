using CK.Configurator.Catalog;
using CK.Core;

namespace CK.Configurator;

/// <summary>
/// The "Configurator" configurable singleton of the App: where the catalogs keep their analyses and how their workers
/// reference the analyzer. The <see cref="ConfiguratorCatalogService"/> receives it configured.
/// <para>
/// It is configured by the root key <c>"Configurator"</c> of the App (the same root key in the App's "ckonf.jsonc" and in
/// the host's configuration):
/// <code>
/// "Configurator": { "CacheRoot": "...", "AnalyzerProject": "CK.Configurator.Catalog.Worker/CK.Configurator.Catalog.Worker.csproj" }
/// </code>
/// </para>
/// </summary>
[ConfigurableSingleton( "Configurator" )]
public sealed class ConfiguratorConfiguration : IConfigurableSingletonAutoService
{
    /// <summary>
    /// Gets the root of the cache of the analyses (the workers of the sources are in its "sources" folder, the profiles
    /// read in its <see cref="ConfiguratorCatalogService.ProfilesFolderName"/> folder). When null, <see cref="CatalogCache.DefaultRoot"/> is used.
    /// </summary>
    public string? CacheRoot { get; init; }

    /// <summary>
    /// Gets the analyzer project: the path of the CK.Configurator.Catalog.Worker project, absolute or relative to the
    /// folder of the development solution. A development build of the configurator (the zero version: there is no worker
    /// package of its version) sets it. When null, the workers reference the CK.Configurator.Catalog.Worker package of
    /// the version of CK.Configurator.Catalog.
    /// </summary>
    public string? AnalyzerProject { get; init; }
}
