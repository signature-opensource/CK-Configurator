using CK.Core;
using CK.TS.Angular;

namespace CK.Ng.Configurator;

/// <summary>
/// A spinner with the long activities of the backend (IGetActivitiesQCommand: opening a catalog, starting its worker,
/// computing the set of an App...) and their elapsed seconds, shown while its <c>active</c> input is true and the backend
/// runs activities. The editor page shows it while a command runs, the catalog page while a catalog is opened.
/// </summary>
[NgComponent]
[Package<NgConfiguratorPackage>]
public sealed class ActivityIndicatorComponent : NgComponent
{
}
