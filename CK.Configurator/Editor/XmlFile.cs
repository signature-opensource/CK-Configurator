using CK.Core;
using CK.Transform.Core;
using CK.Xml.Transform;
using System;
using System.Linq;

namespace CK.Configurator;

/// <summary>
/// Parses and edits the XML files (the project files, the <c>.slnx</c>) of the configurator with the XML language of
/// CK.Transform.
/// </summary>
static class XmlFile
{
    /// <summary>
    /// Parses a XML file whose root element has a name.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="rootName">The name of the root element.</param>
    /// <returns>The source code.</returns>
    public static SourceCode Parse( string text, string rootName )
    {
        var r = new XmlAnalyzer().Parse( text );
        if( !r.Success ) throw new InvalidOperationException( $"Invalid <{rootName}> file: {r.FirstError?.ErrorMessage}" );
        Root( r.SourceCode, rootName );
        return r.SourceCode;
    }

    /// <summary>
    /// Gets the root element of a parsed file.
    /// </summary>
    /// <param name="code">The code.</param>
    /// <param name="rootName">The name of the root element.</param>
    /// <returns>The root element.</returns>
    public static XmlElementSpan Root( SourceCode code, string rootName )
    {
        var root = code.GetXmlRootElement();
        if( root == null || !root.HasName( rootName, StringComparison.OrdinalIgnoreCase ) )
        {
            throw new InvalidOperationException( $"The file has no <{rootName}> root element." );
        }
        return root;
    }

    /// <summary>
    /// Edits a code and returns its new text. On error (the edit returns false or logs an error), throws an
    /// <see cref="InvalidOperationException"/> with the first error.
    /// </summary>
    /// <param name="monitor">The monitor to use: the edit logs its errors in it.</param>
    /// <param name="code">The code to edit.</param>
    /// <param name="edit">The edit (false on error).</param>
    /// <returns>The new text.</returns>
    public static string Edit( IActivityMonitor monitor, SourceCode code, Func<SourceCodeEditor, bool> edit )
    {
        using( monitor.CollectEntries( out var errors, LogLevelFilter.Error ) )
        {
            bool success;
            using( var editor = new SourceCodeEditor( code ) )
            {
                success = edit( editor ) && errors.Count == 0;
            }
            if( !success ) throw new InvalidOperationException( $"Unable to edit the XML file: {errors.FirstOrDefault()?.Text}" );
        }
        return code.ToString();
    }

    /// <summary>
    /// Gets whether an element has no content at all: no element, no text, no comment (only white spaces).
    /// </summary>
    /// <param name="element">The element.</param>
    /// <returns>True when the element is empty.</returns>
    public static bool IsEmpty( XmlElementSpan element )
    {
        if( element.IsEmptyElementTag ) return true;
        if( element.ContentStart != element.ContentEnd ) return false;
        var tokens = element.Code.Tokens;
        return tokens[element.StartTagCloseIndex].TrailingTrivias.All( t => t.IsWhitespace )
               && tokens[element.EndTagIndex].LeadingTrivias.All( t => t.IsWhitespace );
    }
}
