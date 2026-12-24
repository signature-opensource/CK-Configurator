using CK.Core;
using CK.TypeCache;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace CK.Configurator.Catalog.Worker;

/// <summary>
/// Finds the source of handler methods (<see cref="HandlerSourcesRequest"/>): the file and the line that the attribute
/// of the method captured. Any attribute whose constructor has a <c>[CallerFilePath]</c> and a <c>[CallerLineNumber]</c>
/// parameters is read (the ones of CK.Cris are): nothing here depends on CK.Cris.
/// </summary>
static class HandlerLocator
{
    const BindingFlags _declared = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    public static HandlerSourcesResult Locate( IActivityMonitor monitor, AssemblyCache.Result result, HandlerSourcesRequest request )
    {
        var locator = new SourceLocator( request.LocalAssemblies.ToHashSet( StringComparer.OrdinalIgnoreCase ) );
        var sources = new List<HandlerSource>();
        foreach( var g in request.Handlers.Distinct().GroupBy( h => h.Assembly, StringComparer.OrdinalIgnoreCase ) )
        {
            var assembly = FindAssembly( result, g.Key );
            if( assembly == null )
            {
                monitor.Debug( $"Assembly '{g.Key}' is not in the worker: the sources of its handlers are unknown." );
                continue;
            }
            var names = g.Select( h => h.Type ).ToHashSet( StringComparer.Ordinal );
            var types = new Dictionary<string, Type>( StringComparer.Ordinal );
            foreach( var t in GetTypes( assembly ) )
            {
                // Computing a C# name has a cost: only for the types that have the simple name of a searched one.
                int arity = t.Name.IndexOf( '`' );
                var simpleName = arity < 0 ? t.Name : t.Name[..arity];
                if( !names.Any( n => n.Contains( simpleName, StringComparison.Ordinal ) ) ) continue;
                var name = t.ToCSharpName();
                if( names.Contains( name ) ) types.TryAdd( name, t );
            }
            foreach( var h in g )
            {
                if( types.TryGetValue( h.Type, out var type ) && Find( monitor, locator, type, h ) is HandlerSource s ) sources.Add( s );
            }
        }
        return new HandlerSourcesResult { Sources = sources };
    }

    static Assembly? FindAssembly( AssemblyCache.Result result, string name )
    {
        if( result.AssemblyCache.Assemblies.TryGetValue( name, out var a ) ) return a.Assembly;
        try
        {
            return Assembly.Load( new AssemblyName( name ) );
        }
        catch( Exception ex ) when( ex is System.IO.IOException or BadImageFormatException )
        {
            return null;
        }
    }

    static IEnumerable<Type> GetTypes( Assembly assembly )
    {
        try
        {
            return assembly.GetTypes();
        }
        catch( ReflectionTypeLoadException ex )
        {
            return ex.Types.OfType<Type>();
        }
    }

    static HandlerSource? Find( IActivityMonitor monitor, SourceLocator locator, Type type, HandlerIdentity handler )
    {
        // The method may be declared by a base class, in another assembly: its file is mapped by this one.
        for( Type? t = type; t != null; t = t.BaseType )
        {
            foreach( var m in t.GetMethods( _declared ) )
            {
                if( m.Name != handler.Method || !m.GetParameters().Any( p => p.ParameterType.ToCSharpName() == handler.Parameter ) ) continue;
                if( GetCaller( m ) is not (string file, int line) ) continue;
                var (path, url) = locator.GetSource( monitor, t.Assembly, file );
                return new HandlerSource( handler, line, path, url );
            }
        }
        return null;
    }

    // The file name and the line that an attribute of the method captured.
    static (string File, int Line)? GetCaller( MethodInfo method )
    {
        foreach( var a in method.CustomAttributes )
        {
            string? file = null;
            int line = 0;
            var parameters = a.Constructor.GetParameters();
            for( int i = 0; i < parameters.Length; ++i )
            {
                var value = a.ConstructorArguments[i].Value;
                if( value is string f && parameters[i].IsDefined( typeof( CallerFilePathAttribute ) ) ) file = f;
                else if( value is int l && parameters[i].IsDefined( typeof( CallerLineNumberAttribute ) ) ) line = l;
            }
            if( file != null && line > 0 ) return (file, line);
        }
        return null;
    }
}
