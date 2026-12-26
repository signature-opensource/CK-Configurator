using CK.Core;
using CK.TS.Angular;

namespace CK.Ng.Configurator;

/// <summary>
/// The documentation of a key (<c>ck-documentation-text</c>): its first paragraph, and a "More" link that opens the other
/// ones and the lists. The model form shows it under each property, the catalog page in the table of the keys.
/// </summary>
[NgComponent]
[Package<NgConfiguratorPackage>]
public sealed class DocumentationTextComponent : NgComponent
{
}
