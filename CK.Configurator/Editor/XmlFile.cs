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
        var monitor = new ActivityMonitor();
        using( monitor.CollectEntries( out var errors, LogLevelFilter.Error ) )
        {
            var r = new XmlAnalyzer().TryParse( monitor, text );
            if( r == null ) throw new InvalidOperationException( $"Invalid <{rootName}> file: {errors.FirstOrDefault()?.Text}" );
            Root( r.SourceCode, rootName );
            return r.SourceCode;
        }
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
    /// Edits a code and returns its new text.
    /// </summary>
    /// <param name="code">The code to edit.</param>
    /// <param name="edit">
    /// The edit (false on error): it receives the monitor of this edit, whose first error is the message of the exception.
    /// </param>
    /// <returns>The new text.</returns>
    public static string Edit( SourceCode code, Func<IActivityMonitor, SourceCodeEditor, bool> edit )
    {
        var monitor = new ActivityMonitor();
        using( monitor.CollectEntries( out var errors, LogLevelFilter.Error ) )
        {
            bool success;
            using( var editor = new SourceCodeEditor( code ) )
            {
                success = edit( monitor, editor ) && errors.Count == 0;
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
