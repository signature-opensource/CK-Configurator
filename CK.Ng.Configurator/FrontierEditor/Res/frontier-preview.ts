import { FrontierCandidates } from '@local/ck-gen';

/** A command of the preview of a frontier. */
export interface FrontierPreviewCommand {
    /** Its name ("IFooCommand"). */
    readonly name: string;
    /** Its assembly qualified type name, as a frontier names it. */
    readonly typeName: string;
    /** Its full name, as the build lists it ("Namespace.IFooCommand", '.' for the '+' of a nested type). */
    readonly fullName: string;
    readonly assembly: string;
}

/** The commands of an assembly in the preview. */
export interface FrontierPreviewAssembly {
    readonly assembly: string;
    readonly commands: ReadonlyArray<FrontierPreviewCommand>;
}

/** The build's list of the commands of the owner of a frontier (FE4-d). */
export interface FrontierBuild {
    /** When the App was built, undefined when it never was. */
    readonly builtAt?: string;
    /** Whether the configuration of the App changed since its build. */
    readonly changedSince: boolean;
    /** The full names of the commands that the owner can send in the build, undefined when the build doesn't know it. */
    readonly commands?: ReadonlyArray<string>;
}

/** The preview against the build. */
export interface FrontierPreviewBuild {
    readonly builtAt?: string;
    readonly changedSince: boolean;
    /** The count of the commands of the owner in the build, undefined when the build doesn't know the owner. */
    readonly count?: number;
    /** The commands of the preview that the build doesn't list (changed since the build, or dropped by it). */
    readonly notInBuild: ReadonlyArray<string>;
    /** The commands of the build that the preview doesn't name (its closure: brought by another type). */
    readonly notNamed: ReadonlyArray<string>;
}

/** The preview of a frontier: the commands that it lets its owner send (FE4). */
export interface FrontierPreview {
    /** The commands, ordered by assembly and name. */
    readonly commands: ReadonlyArray<FrontierPreviewCommand>;
    /** The commands by assembly (the assemblies ordered). */
    readonly assemblies: ReadonlyArray<FrontierPreviewAssembly>;
    /**
     * The entries that the candidates don't know: an unknown name, a type that is not a command of the App's packages
     * (a Poco type, or outside the set), a name in "ExcludedTypes".
     */
    readonly unknown: ReadonlyArray<string>;
    /** The internal commands that a client application can't send (the build drops them, or refuses a named one). */
    readonly internals: number;
    /** The comparison with the build, when it is given. */
    readonly build?: FrontierPreviewBuild;
}

/** The names that every App knows. */
const allExchangeable = 'allexchangeable';
const none = 'none';

/** An assembly qualified type name compared to another one: no spaces. */
function keyOf( typeName: string ): string {
    return typeName.replace( /\s/g, '' );
}

/** A full name compared to another one: '.' for the '+' of a nested type. */
function fullNameKey( fullName: string ): string {
    return fullName.trim().replace( /\+/g, '.' );
}

/**
 * Computes the preview of a frontier from the candidates of its App (FE4-a, FE4-b): the commands of its roots, as the
 * build expands them. A glob is the commands of the assembly but the private ones, "AllExchangeable" every non-private
 * command, "None" nothing, a named frontier its own preview (a cycle is not expanded twice). An excluded command or glob
 * removes its commands. The Poco closure is not computed (the build does it). For a client application, the internal
 * commands are not counted.
 * @param types The "Types" of the frontier.
 * @param excluded Its "ExcludedTypes".
 * @param candidates The candidates of the App.
 * @param clientApplication Whether the frontier is the one of a client application.
 * @param build The build's list of the commands of its owner, if any.
 */
export function previewFrontier( types: ReadonlyArray<string>,
                                 excluded: ReadonlyArray<string>,
                                 candidates: FrontierCandidates,
                                 clientApplication: boolean,
                                 build?: FrontierBuild ): FrontierPreview {
    const byKey = new Map<string, FrontierCandidates['commands'][number]>();
    for( const c of candidates.commands ) byKey.set( keyOf( c.typeName ), c );
    const named = new Map<string, FrontierCandidates['namedFrontiers'][number]>();
    for( const f of candidates.namedFrontiers ) named.set( f.name.toLowerCase(), f );
    const unknown: string[] = [];
    const notPrivate = candidates.commands.filter( c => c.exposure !== 'Private' );

    // The keys of the commands of a frontier; "visiting" holds the named frontiers being expanded.
    function expand( types: ReadonlyArray<string>, excluded: ReadonlyArray<string>, visiting: Set<string> ): Set<string> {
        const r = new Set<string>();
        for( const e of types ) {
            for( const k of roots( e, visiting, true ) ) r.add( k );
        }
        for( const e of excluded ) {
            for( const k of roots( e, visiting, false ) ) r.delete( k );
        }
        return r;
    }

    function roots( entry: string, visiting: Set<string>, inTypes: boolean ): ReadonlyArray<string> {
        const comma = entry.indexOf( ',' );
        if( comma < 0 ) {
            const name = entry.trim().toLowerCase();
            if( !inTypes ) {
                unknown.push( entry );
                return [];
            }
            if( name === allExchangeable ) return notPrivate.map( c => keyOf( c.typeName ) );
            if( name === none ) return [];
            const f = named.get( name );
            if( !f ) {
                unknown.push( entry );
                return [];
            }
            if( visiting.has( name ) ) return [];
            visiting.add( name );
            const r = [...expand( f.types, f.excludedTypes, visiting )];
            visiting.delete( name );
            return r;
        }
        if( entry.substring( 0, comma ).trim() === '*' ) {
            const assembly = entry.substring( comma + 1 ).trim();
            return notPrivate.filter( c => c.assembly === assembly ).map( c => keyOf( c.typeName ) );
        }
        const k = keyOf( entry );
        if( !byKey.has( k ) ) {
            unknown.push( entry );
            return [];
        }
        return [k];
    }

    const keys = expand( types, excluded, new Set<string>() );
    let internals = 0;
    const commands: FrontierPreviewCommand[] = [];
    for( const k of keys ) {
        const c = byKey.get( k )!;
        if( clientApplication && c.exposure !== 'Public' ) {
            internals++;
            continue;
        }
        const comma = c.typeName.indexOf( ',' );
        commands.push( { name: c.name, typeName: c.typeName, fullName: fullNameKey( c.typeName.substring( 0, comma ) ), assembly: c.assembly } );
    }
    commands.sort( ( a, b ) => a.assembly.localeCompare( b.assembly ) || a.name.localeCompare( b.name ) || a.fullName.localeCompare( b.fullName ) );
    const assemblies: { assembly: string, commands: FrontierPreviewCommand[] }[] = [];
    for( const c of commands ) {
        const last = assemblies[assemblies.length - 1];
        if( last?.assembly === c.assembly ) last.commands.push( c );
        else assemblies.push( { assembly: c.assembly, commands: [c] } );
    }
    return { commands, assemblies, unknown: [...new Set( unknown )], internals, build: build && compare( commands, build ) };
}

function compare( commands: ReadonlyArray<FrontierPreviewCommand>, build: FrontierBuild ): FrontierPreviewBuild {
    if( !build.builtAt || !build.commands ) {
        return { builtAt: build.builtAt, changedSince: build.changedSince, notInBuild: [], notNamed: [] };
    }
    const built = new Set( build.commands.map( fullNameKey ) );
    const previewed = new Set( commands.map( c => c.fullName ) );
    return {
        builtAt: build.builtAt,
        changedSince: build.changedSince,
        count: built.size,
        notInBuild: commands.map( c => c.fullName ).filter( n => !built.has( n ) ),
        notNamed: [...built].filter( n => !previewed.has( n ) ).sort()
    };
}
