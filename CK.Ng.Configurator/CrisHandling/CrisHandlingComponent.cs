using CK.Core;
using CK.TS.Angular;
using CK.TypeScript;
using CK.IO.Configurator;

namespace CK.Ng.Configurator;

/// <summary>
/// The "Cris Handling" page of an App (<c>ck-cris-handling</c>, CH1-CH7): its commands as its last build describes them
/// (<see cref="IGetAppCommandsQCommand"/>, read by the editor page), each with the methods that handle it in the order of
/// their execution, linked to their source (<see cref="IGetHandlerSourcesQCommand"/>). The editor page shows it for the
/// virtual node that it adds below each App that has Cris.
/// </summary>
[NgComponent]
[Package<NgConfiguratorPackage>]
[RegisterTypeScriptType<IGetHandlerSourcesQCommand>]
[RegisterTypeScriptType<IOpenHandlerSourceCommand>]
public sealed class CrisHandlingComponent : NgComponent
{
}
