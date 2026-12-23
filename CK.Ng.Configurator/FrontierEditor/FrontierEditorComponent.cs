using CK.Core;
using CK.TS.Angular;
using CK.TypeScript;

namespace CK.Ng.Configurator;

/// <summary>
/// The editor of a Cris frontier (<c>ck-frontier-editor</c>, FE1): the entries of its <c>"Types"</c> and of its
/// <c>"ExcludedTypes"</c> as rows (a name, a type, the glob of an assembly), "Add..." fed by the catalog (FE3: the named
/// frontiers of the App, the assemblies and the commands of its set), and "Edit as JSON". What the entries are, their
/// problems and the previews come from the CKonf plugins of the profile (KW7). The model form shows it for every
/// property whose model is <c>CK.Cris.CrisFrontierConfiguration</c>: a remote's channel, a client application, the named
/// frontiers of an App.
/// </summary>
[NgComponent]
[Package<NgConfiguratorPackage>]
public sealed class FrontierEditorComponent : NgComponent
{
}
