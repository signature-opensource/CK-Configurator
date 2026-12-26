using CK.Core;
using CK.TS.Angular;

namespace CK.Ng.Configurator;

/// <summary>
/// The editor of a duration (<c>ck-timespan-editor</c>): its days, hours, minutes and seconds in four fields. The value is
/// the text of a <see cref="System.TimeSpan"/> (<c>"1.00:00:00"</c>). The model form shows it for every duration, a property
/// or an entry of a dictionary.
/// </summary>
[NgComponent]
[Package<NgConfiguratorPackage>]
public sealed class TimeSpanEditorComponent : NgComponent
{
}
