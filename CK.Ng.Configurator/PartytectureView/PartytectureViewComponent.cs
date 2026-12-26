using CK.Core;
using CK.IO.Configurator;
using CK.TS.Angular;
using CK.TypeScript;

namespace CK.Ng.Configurator;

/// <summary>
/// The "Partytecture" (<c>ck-partytecture-view</c>): the drawing of the architecture of the System in the view of the editor
/// (<see cref="IGetPartytectureQCommand"/>), where the connections are edited. The parties are the main nodes, their clients the small ones, the
/// Cris frontiers are at the ends of the connections. The layout is computed, never stored.
/// </summary>
[NgComponent]
[Package<NgConfiguratorPackage>]
[RegisterTypeScriptType<IGetPartytectureQCommand>]
public sealed class PartytectureViewComponent : NgComponent
{
}
