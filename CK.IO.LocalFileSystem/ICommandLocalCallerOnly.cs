using CK.Core;
using CK.Cris;

namespace CK.IO.LocalFileSystem;

/// <summary>
/// A command that only a caller on the machine of the backend can send: an HTTP request from a loopback address to a
/// loopback host name, or a request of the in-process endpoint (the page of a desktop window). Its incoming validator
/// (in CK.LocalFileSystem) refuses any other caller.
/// <para>
/// Such a command is endpoint only: it is executed where it is received, never relayed nor moved to the background.
/// </para>
/// </summary>
[CKTypeDefiner]
public partial interface ICommandLocalCallerOnly : ICommandEndpointOnly
{
}
