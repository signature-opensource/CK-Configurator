using System;
using System.Collections.Generic;
using System.Linq;
using System.Security;
using System.Text.RegularExpressions;

namespace CK.Configurator;

/// <summary>
/// Edits the <c>PackageReference</c>s of a project file as text: the other characters (whitespace, comments, the other
/// elements) are kept. A <c>PackageReference</c> in a comment is ignored.
/// </summary>
static class ProjectFileEditor
{
    static readonly Regex _comment = new( "<!--.*?-->", RegexOptions.Singleline | RegexOptions.CultureInvariant );
    static readonly Regex _packageReference = new( """<PackageReference\b(?<attrs>[^>]*?)(?:/>|>.*?</PackageReference\s*>)""",
                                                   RegexOptions.Singleline | RegexOptions.CultureInvariant );
    static readonly Regex _projectReference = new( """<ProjectReference\b(?<attrs>[^>]*?)(?:/>|>.*?</ProjectReference\s*>)""",
                                                   RegexOptions.Singleline | RegexOptions.CultureInvariant );
    static readonly Regex _include = new( """\bInclude\s*=\s*(?:"(?<v>[^"]*)"|'(?<v>[^']*)')""", RegexOptions.CultureInvariant );
    static readonly Regex _itemGroupOpen = new( """<ItemGroup\b[^>]*?(?<!/)>""", RegexOptions.CultureInvariant );
    static readonly Regex _itemGroupClose = new( """</ItemGroup\s*>""", RegexOptions.CultureInvariant );
    static readonly Regex _projectClose = new( """</Project\s*>""", RegexOptions.CultureInvariant );

    /// <summary>
    /// Gets whether the project has a <c>PackageReference</c> to a package (case insensitive).
    /// </summary>
    /// <param name="text">The text of the project file.</param>
    /// <param name="packageId">The package identifier.</param>
    /// <returns>True when the project references the package.</returns>
    public static bool HasPackageReference( string text, string packageId )
    {
        return Find( Mask( text ) ).Any( r => r.Id.Equals( packageId, StringComparison.OrdinalIgnoreCase ) );
    }

    /// <summary>
    /// Gets the identifiers of the <c>PackageReference</c>s of a project.
    /// </summary>
    /// <param name="text">The text of the project file.</param>
    /// <returns>The package identifiers.</returns>
    public static IReadOnlyList<string> GetPackageReferences( string text ) => Find( Mask( text ) ).Select( r => r.Id ).ToList();

    /// <summary>
    /// Gets the <c>Include</c> of the <c>ProjectReference</c>s of a project (as written).
    /// </summary>
    /// <param name="text">The text of the project file.</param>
    /// <returns>The paths.</returns>
    public static IReadOnlyList<string> GetProjectReferences( string text ) => Find( Mask( text ), _projectReference ).Select( r => r.Id ).ToList();

    /// <summary>
    /// Adds a <c>ProjectReference</c> after the last one, with its indentation (a project without one gets a new
    /// <c>ItemGroup</c>). Nothing changes when the project already references it.
    /// </summary>
    /// <param name="text">The text of the project file.</param>
    /// <param name="include">The path of the project (relative to the referencing one).</param>
    /// <returns>The new text.</returns>
    public static string AddProjectReference( string text, string include )
    {
        var masked = Mask( text );
        var references = Find( masked, _projectReference );
        if( references.Any( r => SamePath( r.Id, include ) ) ) return text;
        var element = $"<ProjectReference Include=\"{SecurityElement.Escape( include )}\" />";
        if( references.Count > 0 )
        {
            var last = references[^1];
            return text.Insert( last.Index + last.Length, NewLine( text ) + Indentation( text, last.Index ) + element );
        }
        return AddItemGroup( text, masked, element );
    }

    /// <summary>
    /// Removes the <c>ProjectReference</c> of a project (its lines when it is alone on them), and its <c>ItemGroup</c> when
    /// it becomes empty.
    /// </summary>
    /// <param name="text">The text of the project file.</param>
    /// <param name="include">The path of the project (relative to the referencing one).</param>
    /// <returns>The new text, null when the project doesn't reference it.</returns>
    public static string? RemoveProjectReference( string text, string include )
    {
        var r = Find( Mask( text ), _projectReference ).FirstOrDefault( r => SamePath( r.Id, include ) );
        return r.Id == null ? null : RemoveElement( text, r );
    }

    /// <summary>
    /// Changes the path of a <c>ProjectReference</c>: only the value of its <c>Include</c> changes (its other attributes and
    /// its metadata are kept).
    /// </summary>
    /// <param name="text">The text of the project file.</param>
    /// <param name="include">The current path (relative to the referencing project).</param>
    /// <param name="newInclude">The new path.</param>
    /// <returns>The new text, null when the project doesn't reference it.</returns>
    public static string? ReplaceProjectReference( string text, string include, string newInclude )
    {
        foreach( Match m in _projectReference.Matches( Mask( text ) ) )
        {
            var attrs = m.Groups["attrs"];
            var i = _include.Match( attrs.Value );
            if( !i.Success || !SamePath( i.Groups["v"].Value.Trim(), include ) ) continue;
            var v = i.Groups["v"];
            return text.Remove( attrs.Index + v.Index, v.Length ).Insert( attrs.Index + v.Index, SecurityElement.Escape( newInclude ) );
        }
        return null;
    }

    static bool SamePath( string a, string b ) => a.Replace( '/', '\\' ).Equals( b.Replace( '/', '\\' ),StringComparison.OrdinalIgnoreCase );

    /// <summary>
    /// Adds a <c>PackageReference</c> after the last one, with its indentation. A project without one gets a new
    /// <c>ItemGroup</c> before its <c>&lt;/Project&gt;</c>.
    /// </summary>
    /// <param name="text">The text of the project file.</param>
    /// <param name="packageId">The package identifier.</param>
    /// <param name="version">The version.</param>
    /// <returns>The new text.</returns>
    public static string AddPackageReference( string text, string packageId, string version )
    {
        var masked = Mask( text );
        var nl = NewLine( text );
        var element = $"<PackageReference Include=\"{SecurityElement.Escape( packageId )}\" Version=\"{SecurityElement.Escape( version )}\" />";
        var references = Find( masked );
        if( references.Count > 0 )
        {
            var last = references[^1];
            var end = last.Index + last.Length;
            return text.Insert( end, nl + Indentation( text, last.Index ) + element );
        }
        return AddItemGroup( text, masked, element );
    }

    // Adds a new ItemGroup with an element before the </Project>.
    static string AddItemGroup( string text, string masked, string element )
    {
        var nl = NewLine( text );
        var close = _projectClose.Matches( masked ).LastOrDefault()
                    ?? throw new InvalidOperationException( "The project file has no </Project>." );
        var unit = IndentationUnit( text, masked );
        var group = $"{unit}<ItemGroup>{nl}{unit}{unit}{element}{nl}{unit}</ItemGroup>{nl}";
        int lineStart = LineStart( text, close.Index );
        if( text.AsSpan( lineStart, close.Index - lineStart ).IsWhiteSpace() )
        {
            // A blank line separates the group from a previous element.
            int previousLine = lineStart > 0 ? LineStart( text, lineStart - 1 ) : 0;
            var previous = text.AsSpan( previousLine, lineStart - previousLine ).Trim();
            if( previous.Length > 0 && !previous.StartsWith( "<Project", StringComparison.Ordinal ) ) group = nl + group;
            return text.Insert( lineStart, group );
        }
        return text.Insert( close.Index, nl + group );
    }

    /// <summary>
    /// Removes the <c>PackageReference</c> of a package (its lines when it is alone on them), and its <c>ItemGroup</c>
    /// when it becomes empty.
    /// </summary>
    /// <param name="text">The text of the project file.</param>
    /// <param name="packageId">The package identifier.</param>
    /// <returns>The new text, null when the project doesn't reference the package.</returns>
    public static string? RemovePackageReference( string text, string packageId )
    {
        var r = Find( Mask( text ) ).FirstOrDefault( r => r.Id.Equals( packageId, StringComparison.OrdinalIgnoreCase ) );
        return r.Id == null ? null : RemoveElement( text, r );
    }

    // Removes an element (its lines when it is alone on them), and its ItemGroup when it becomes empty.
    static string RemoveElement( string text, (string Id, int Index, int Length) r )
    {
        var masked = Mask( text );
        // The ItemGroup that contains it.
        var open = _itemGroupOpen.Matches( masked[..r.Index] ).LastOrDefault();
        var close = _itemGroupClose.Match( masked, r.Index + r.Length );
        text = RemoveSpan( text, r.Index, r.Index + r.Length, out int removedBefore, out int removedLength );
        if( open != null && close.Success )
        {
            int closeIndex = close.Index - removedLength;
            int innerStart = open.Index + open.Length;
            if( innerStart <= removedBefore && text.AsSpan( innerStart, closeIndex - innerStart ).IsWhiteSpace() )
            {
                int lineStart = LineStart( text, open.Index );
                text = RemoveSpan( text, open.Index, closeIndex + close.Length, out _, out _ );
                // The blank line before the group goes with it when a blank line or a closing tag follows it.
                if( lineStart > 0 )
                {
                    int previous = LineStart( text, lineStart - 1 );
                    if( IsBlankLineAt( text, previous )
                        && (IsBlankLineAt( text, lineStart ) || text.AsSpan( lineStart ).TrimStart().StartsWith( "</", StringComparison.Ordinal )) )
                    {
                        text = text.Remove( previous, lineStart - previous );
                    }
                }
            }
        }
        return text;
    }

    // The PackageReferences (or the elements of another regex) of a masked text: their Include and their span.
    static List<(string Id, int Index, int Length)> Find( string masked, Regex? element = null )
    {
        var result = new List<(string, int, int)>();
        foreach( Match m in (element ?? _packageReference).Matches( masked ) )
        {
            var include = _include.Match( m.Groups["attrs"].Value );
            if( include.Success ) result.Add( (include.Groups["v"].Value.Trim(), m.Index, m.Length) );
        }
        return result;
    }

    // The text with its comments replaced by spaces (the indices are kept).
    static string Mask( string text ) => _comment.Replace( text, m => new string( ' ', m.Length ) );

    static string NewLine( string text )
    {
        int i = text.IndexOf( '\n' );
        return i < 0 ? Environment.NewLine : (i > 0 && text[i - 1] == '\r' ? "\r\n" : "\n");
    }

    static int LineStart( string text, int index )
    {
        int i = text.LastIndexOf( '\n', Math.Max( 0, index - 1 ) );
        return index == 0 ? 0 : i + 1;
    }

    // The index after the line ending of the line of an index (or the end of the text).
    static int LineEnd( string text, int index )
    {
        int i = text.IndexOf( '\n', index );
        return i < 0 ? text.Length : i + 1;
    }

    static bool IsBlankLineAt( string text, int lineStart )
    {
        if( lineStart >= text.Length ) return false;
        return text.AsSpan( lineStart, LineEnd( text, lineStart ) - lineStart ).IsWhiteSpace();
    }

    // The whitespace that precedes an element on its line ("" when something else precedes it).
    static string Indentation( string text, int index )
    {
        int start = LineStart( text, index );
        var before = text.AsSpan( start, index - start );
        return before.IsWhiteSpace() ? before.ToString() : "";
    }

    // The indentation of the first child of the <Project> element (two spaces by default).
    static string IndentationUnit( string text, string masked )
    {
        int project = masked.IndexOf( "<Project", StringComparison.Ordinal );
        if( project >= 0 )
        {
            int i = LineEnd( text, project );
            while( i < text.Length )
            {
                int end = LineEnd( text, i );
                var line = text.AsSpan( i, end - i );
                if( !line.IsWhiteSpace() )
                {
                    var indent = line[..(line.Length - line.TrimStart().Length)].ToString();
                    return indent.Length > 0 ? indent : "  ";
                }
                i = end;
            }
        }
        return "  ";
    }

    // Removes [start, end[: with the whole lines when only whitespace surrounds it on them.
    static string RemoveSpan( string text, int start, int end, out int newStart, out int length )
    {
        int lineStart = LineStart( text, start );
        int lineEnd = LineEnd( text, end );
        int contentEnd = lineEnd;
        while( contentEnd > end && (text[contentEnd - 1] == '\n' || text[contentEnd - 1] == '\r') ) --contentEnd;
        if( text.AsSpan( lineStart, start - lineStart ).IsWhiteSpace() && text.AsSpan( end, contentEnd - end ).IsWhiteSpace() )
        {
            start = lineStart;
            end = lineEnd;
        }
        newStart = start;
        length = end - start;
        return text.Remove( start, length );
    }
}
