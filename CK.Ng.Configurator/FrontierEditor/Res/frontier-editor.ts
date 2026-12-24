import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, effect, input, output, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslatePipe } from '@ngx-translate/core';
import { NzAutocompleteModule } from 'ng-zorro-antd/auto-complete';
import { NzButtonModule } from 'ng-zorro-antd/button';
import { NzInputModule } from 'ng-zorro-antd/input';
import { NzTagModule } from 'ng-zorro-antd/tag';
import { NzTooltipModule } from 'ng-zorro-antd/tooltip';
import { EditorProblem, EditorReportPreview, EditorSectionReport, FrontierBuild, FrontierCandidates, FrontierCommand, FrontierValue, MarkdownComponent } from '@local/ck-gen';

/** The two lists of a frontier. */
export type FrontierList = 'Types' | 'ExcludedTypes';

/**
 * What an entry is: a name ("AllExchangeable", "None", a named frontier), the glob of an assembly, a type, or an
 * invalid entry (the plugins refuse it).
 */
export type FrontierEntryKind = 'Name' | 'Assembly' | 'Type' | 'Invalid';

/** An entry of a frontier and what the CKonf plugins of the profile say of it (the catalog, without them). */
export interface FrontierEntry {
    readonly entry: string;
    readonly kind: FrontierEntryKind;
    /** What the entry is: the kind and the exposure of a type, the count of the types of a glob, a name. */
    readonly detail?: string;
    /** Whether the plugins don't know it: an unknown name or type is an error of the build. */
    readonly unknown: boolean;
    /** Whether the plugins refuse it (an [Internal] command named in the "Types" of a client application...). */
    readonly refused: boolean;
    /** The problem of the plugins on the entry (its fix removes it), if any. */
    readonly message?: string;
}

/** An option of "Add...". */
export interface FrontierOption {
    readonly entry: string;
    readonly label: string;
    readonly detail?: string;
    /** The first sentence of the summary of the command. */
    readonly summary?: string;
}

/**
 * Whether an entry brings a command to the owner of the frontier: "Included", "Excluded" (by the "ExcludedTypes"),
 * "Internal" or "Private" (its exposure: the owner can't send it), or "Dropped" (the plugins compiled the frontier and
 * the command is not in it).
 */
export type FrontierCommandState = 'Included' | 'Excluded' | 'Internal' | 'Private' | 'Dropped';

/** A command of an assembly, under the row of its glob. */
export interface FrontierAssemblyCommand {
    readonly typeName: string;
    readonly name: string;
    readonly summary?: string;
    /** Undefined in the "ExcludedTypes": they are all excluded. */
    readonly state?: FrontierCommandState;
}

/** The options of "Add...", by group. */
export interface FrontierOptionGroup {
    readonly group: 'Names' | 'Assemblies' | 'Commands';
    readonly options: ReadonlyArray<FrontierOption>;
}

/** The commands of the preview against the build's list (FE4-d). */
export interface FrontierBuildComparison {
    readonly builtAt?: string;
    readonly changedSince: boolean;
    /** The count of the commands of the owner in the build, undefined when the build doesn't know the owner. */
    readonly count?: number;
    /** The commands of the preview that the build doesn't list (changed since the build, or dropped by it). */
    readonly notInBuild: ReadonlyArray<string>;
    /** The commands of the build that the preview doesn't list (changed since the build). */
    readonly notNamed: ReadonlyArray<string>;
}

/** The items of a preview group of the report, by assembly for the commands. */
export interface FrontierPreviewGroup {
    readonly group: string;
    readonly count: number;
    /** The items, by assembly for the group "Commands" (a single unnamed part otherwise). */
    readonly parts: ReadonlyArray<{ readonly assembly?: string, readonly items: ReadonlyArray<EditorReportPreview> }>;
}

/** The preview group of the commands of a frontier (CK.Cris.CKonf's CrisFrontierAnalyzer). */
export const commandsPreview = 'Commands';

/** A Poco type of a frontier. */
export interface FrontierType {
    readonly name: string;
    /** Its kind: "Command", "Event", "PrimaryPoco", "List"... */
    readonly kind: string;
    /** Whether the protocol of a client application brings it: it is there whatever the frontier is. */
    readonly protocol: boolean;
}

/** The names that every App knows. */
const builtInNames: ReadonlyArray<string> = ['AllExchangeable', 'None'];

/** The most options of a group that "Add..." shows (typing filters them). */
const maxOptions = 40;

/** The counts of the commands of an assembly. */
function countsText( a: { readonly publics: number, readonly internals: number } ): string {
    return a.internals > 0 ? `${a.publics} public, ${a.internals} internal` : `${a.publics} public`;
}

/** An entry compared to another one: its spaces removed. */
function keyOf( typeName: string ): string {
    return typeName.replace( /\s/g, '' );
}

/** A full name compared to another one: '.' for the '+' of a nested type. */
function fullNameKey( fullName: string ): string {
    return fullName.trim().replace( /\+/g, '.' );
}

/** The short name of a type entry: "Namespace.Outer+IFoo, Assembly" is "IFoo". */
export function shortNameOf( entry: string ): string {
    const comma = entry.indexOf( ',' );
    const fullName = fullNameKey( comma < 0 ? entry : entry.substring( 0, comma ) );
    return fullName.substring( fullName.lastIndexOf( '.' ) + 1 );
}

/**
 * The first sentence of a summary (Markdown), as a plain text on one line.
 * @param summary The summary.
 */
export function firstSentenceOf( summary: string | null | undefined ): string | undefined {
    const paragraph = summary?.trim().split( /\r?\n\s*\r?\n/ )[0].replace( /\s+/g, ' ' ).replace( /[`*]/g, '' );
    if( !paragraph ) return undefined;
    // The end of a sentence: "e.g. this" or "(OAuth...) that" is not one.
    const end = /[.!?] (?=[A-Z("'])/.exec( paragraph );
    return end ? paragraph.substring( 0, end.index + 1 ) : paragraph;
}

/** The list of a path of the frontier ("...:Types"), if it is one. */
function listOf( path: string ): FrontierList | undefined {
    const p = path.toLowerCase();
    return p.endsWith( ':types' ) ? 'Types' : p.endsWith( ':excludedtypes' ) ? 'ExcludedTypes' : undefined;
}

/**
 * The full name and the assembly of a command of the preview "Commands": its detail is
 * "Namespace.IFooCommand, Assembly (Exposure)".
 * @param item The item of the preview.
 */
export function previewCommandOf( item: EditorReportPreview ): { readonly fullName: string, readonly assembly: string } | undefined {
    const d = item.detail;
    if( !d ) return undefined;
    const comma = d.indexOf( ',' );
    if( comma < 0 ) return undefined;
    const rest = d.substring( comma + 1 );
    const paren = rest.lastIndexOf( '(' );
    return { fullName: fullNameKey( d.substring( 0, comma ) ), assembly: (paren < 0 ? rest : rest.substring( 0, paren )).trim() };
}

/**
 * The preview groups of a report (FE4): in the order of the report, the commands by assembly.
 * @param report The report of the CKonf plugins on the frontier.
 */
export function previewGroups( report: EditorSectionReport | undefined ): ReadonlyArray<FrontierPreviewGroup> {
    const byGroup = new Map<string, EditorReportPreview[]>();
    for( const p of report?.previews ?? [] ) {
        const g = byGroup.get( p.group );
        if( g ) g.push( p );
        else byGroup.set( p.group, [p] );
    }
    return [...byGroup].map( ( [group, items] ) => {
        if( group !== commandsPreview ) return { group, count: items.length, parts: [{ items }] };
        const parts: { assembly?: string, items: EditorReportPreview[] }[] = [];
        for( const i of items ) {
            const assembly = previewCommandOf( i )?.assembly;
            const last = parts[parts.length - 1];
            if( last && last.assembly === assembly ) last.items.push( i );
            else parts.push( { assembly, items: [i] } );
        }
        return { group, count: items.length, parts };
    } );
}

/**
 * The types of a frontier that match a filter: every word of the filter is in the name, the kind or the "protocol" tag
 * of the type (the case is ignored).
 * @param types The types of the frontier (GetFrontierTypesQCommand).
 * @param filter The text of the filter box.
 */
export function frontierTypes( types: ReadonlyArray<EditorReportPreview>, filter = '' ): ReadonlyArray<FrontierType> {
    const words = filter.toLowerCase().split( /\s+/ ).filter( w => w !== '' );
    return types.filter( p => {
                    const text = `${p.text} ${p.detail ?? ''}`.toLowerCase();
                    return words.every( w => text.includes( w ) );
                } )
                .map( p => {
                    const detail = p.detail ?? '';
                    const protocol = detail.endsWith( ' (protocol)' );
                    return { name: p.text, kind: protocol ? detail.slice( 0, -' (protocol)'.length ) : detail, protocol };
                } );
}

/**
 * Compares the preview "Commands" of a report with the build's list of the owner of the frontier (FE4-d).
 * @param report The report of the CKonf plugins on the frontier (undefined: no comparison).
 * @param build The build's list.
 */
export function compareWithBuild( report: EditorSectionReport | undefined, build: FrontierBuild | undefined ): FrontierBuildComparison | undefined {
    if( !report || !build ) return undefined;
    if( !build.builtAt || !build.commands ) {
        return { builtAt: build.builtAt, changedSince: build.changedSince, notInBuild: [], notNamed: [] };
    }
    const previewed = report.previews.filter( p => p.group === commandsPreview )
                                     .map( p => previewCommandOf( p )?.fullName )
                                     .filter( ( n ): n is string => !!n );
    const built = new Set( build.commands.map( fullNameKey ) );
    const named = new Set( previewed );
    return {
        builtAt: build.builtAt,
        changedSince: build.changedSince,
        count: built.size,
        notInBuild: previewed.filter( n => !built.has( n ) ),
        notNamed: [...built].filter( n => !named.has( n ) ).sort()
    };
}

/**
 * The editor of a Cris frontier (FE1): its "Types" and its "ExcludedTypes" as rows, "Add..." fed by the candidates of
 * the App (FE3), "Edit as JSON" as a fallback. A frontier is always an object, written whole: every edit emits its new
 * JSON (null when nothing is left: the key is removed).
 * <p>
 * What the entries are, their problems and the previews come from the CKonf plugins of the profile (KW7): the worker of
 * the catalog compiles the frontier as the build does (the report, and the problems of the layer "Plugin"). The fixes
 * of the plugins on its lists ("RemoveEntry", "AddEntry") are applied here. Without the plugins (the catalog is not
 * opened, a profile without them, an inherited frontier), the rows say what the candidates know.
 * </p>
 * <p>
 * A type is shown by its short name and the first sentence of its summary, an assembly unfolds to its commands: they come
 * from the candidates (the catalog and the local code), with or without the plugins.
 * </p>
 * <p>
 * The frontier of a client application only offers the public commands in "Add...": a client application reaches
 * "/.cris", that receives the public commands only.
 * </p>
 */
@Component( {
    selector: 'ck-frontier-editor',
    imports: [
        FormsModule,
        MarkdownComponent,
        NgTemplateOutlet,
        TranslatePipe,
        NzAutocompleteModule,
        NzButtonModule,
        NzInputModule,
        NzTagModule,
        NzTooltipModule
    ],
    templateUrl: './frontier-editor.html'
} )
export class FrontierEditor {
    /** The frontier. */
    readonly value = input.required<FrontierValue>();
    /** The candidates of the App (undefined while they load, or outside an App): "Add...". */
    readonly candidates = input<FrontierCandidates | undefined>();
    readonly disabled = input( false );
    /** Whether the frontier is the one of a client application (its owner is a client feature): public commands only. */
    readonly clientApplication = input( false );
    /**
     * The build's list of the commands of the owner of the frontier (FE4-d): undefined when it is not known (a named
     * frontier, or the commands of the App are not read).
     */
    readonly build = input<FrontierBuild | undefined>();
    /** What the CKonf plugins of the profile report on the frontier: its entries and its previews. */
    readonly report = input<EditorSectionReport | undefined>();
    /** The problems of the CKonf plugins on the frontier and its lists. */
    readonly problems = input<ReadonlyArray<EditorProblem>>( [] );

    /** Reads all the Poco types of the frontier at a path: called when "All types" is opened, and by the edits while it is. */
    readonly loadTypes = input<( path: string ) => Promise<ReadonlyArray<EditorReportPreview>>>( () => Promise.resolve( [] ) );

    /** The new JSON text of the frontier, or null to remove it. */
    readonly write = output<string | null>();

    /** Whether the JSON editor is shown ("Edit as JSON", and always for a value that is not an object). */
    readonly #asJson = signal( false );
    readonly asJson = computed( () => this.#asJson() || this.value().invalid !== undefined );

    /** The text typed in "Add..." of each list. */
    readonly typed = signal<{ readonly [list: string]: string }>( {} );

    /** The JSON text of the frontier for its JSON editor. */
    readonly jsonText = computed( () => {
        const v = this.value();
        if( v.invalid !== undefined ) return v.invalid;
        if( !v.written ) return '';
        return FrontierEditor.toJson( v.types, v.excluded ) ?? '';
    } );

    /** The preview groups of the report (FE4). */
    readonly previews = computed( () => previewGroups( this.report() ) );

    /** Whether "All types" is opened: its long list is read and rendered only then. */
    readonly typesOpened = signal( false );
    /** The filter of "All types". */
    readonly typesFilter = signal( '' );
    /** The types read for a path: undefined until the first answer, 'Failed' when the last read failed. */
    readonly #loadedTypes = signal<{ readonly path: string, readonly types: ReadonlyArray<EditorReportPreview> | 'Failed' } | undefined>( undefined );
    #typesQuery = 0;
    /** The types that "All types" shows: undefined while they are read, 'Failed' when they can't be. */
    readonly types = computed<ReadonlyArray<FrontierType> | 'Failed' | undefined>( () => {
        const l = this.#loadedTypes();
        if( !l || l.path !== this.report()?.path ) return undefined;
        return l.types === 'Failed' ? l.types : frontierTypes( l.types, this.typesFilter() );
    } );

    constructor() {
        // Every edit brings a new report: the list is read again while it is opened (the previous one stays meanwhile).
        effect( () => {
            const r = this.report();
            if( this.typesOpened() && r && r.typeCount > 0 ) untracked( () => void this.#loadTypesAsync( r.path ) );
        } );
    }

    async #loadTypesAsync( path: string ): Promise<void> {
        const query = ++this.#typesQuery;
        let types: ReadonlyArray<EditorReportPreview> | 'Failed';
        try {
            types = await this.loadTypes()( path );
        } catch {
            types = 'Failed';
        }
        if( query === this.#typesQuery ) this.#loadedTypes.set( { path, types } );
    }

    /** The preview against the build's list of the owner (FE4-d). */
    readonly buildComparison = computed( () => compareWithBuild( this.report(), this.build() ) );

    /** The entries of the report, by their path (lower case). */
    readonly #reportEntries = computed( () => {
        const m = new Map<string, { kind: string, detail?: string | null, state: string }>();
        for( const e of this.report()?.entries ?? [] ) m.set( e.path.toLowerCase(), e );
        return m;
    } );

    /** The problem of the plugins on an entry of a list (its fix "RemoveEntry" names the entry): the problem of its row. */
    #entryProblem( list: FrontierList, entry: string ): EditorProblem | undefined {
        return this.problems().find( p => p.fix === 'RemoveEntry' && p.fixArgument === entry && listOf( p.path ) === list );
    }

    /** The problems of the plugins that no row shows. */
    readonly otherProblems = computed<ReadonlyArray<EditorProblem>>( () => {
        const v = this.value();
        return this.problems().filter( p => {
            if( p.fix !== 'RemoveEntry' || !p.fixArgument ) return true;
            const list = listOf( p.path );
            return list === undefined || !(list === 'Types' ? v.types : v.excluded).includes( p.fixArgument );
        } );
    } );

    /** What the candidates say of each command, by its entry (its assembly qualified name, spaces removed). */
    readonly #commands = computed( () => {
        const m = new Map<string, FrontierCommand>();
        for( const c of this.candidates()?.commands ?? [] ) m.set( keyOf( c.typeName ), c );
        return m;
    } );

    /** The full names of the commands that the plugins found in the frontier, undefined without the plugins. */
    readonly #compiled = computed( () => {
        const r = this.report();
        if( !r ) return undefined;
        return new Set( r.previews.filter( p => p.group === commandsPreview ).map( p => previewCommandOf( p )?.fullName ) );
    } );

    /** The unfolded rows, by list and entry. */
    readonly #unfolded = signal<ReadonlySet<string>>( new Set() );

    isUnfolded( list: FrontierList, entry: string ): boolean {
        return this.#unfolded().has( `${list}|${entry}` );
    }

    /** Folds or unfolds a row: the full name and the summary of a type, the commands of an assembly. */
    toggle( list: FrontierList, entry: string ): void {
        const key = `${list}|${entry}`;
        const u = new Set( this.#unfolded() );
        if( !u.delete( key ) ) u.add( key );
        this.#unfolded.set( u );
    }

    /** The short name of a type entry. */
    shortName( entry: string ): string {
        return shortNameOf( entry );
    }

    /** The summary of the command of an entry (Markdown), undefined when the candidates don't know it. */
    summary( entry: string ): string | undefined {
        return this.#commands().get( keyOf( entry ) )?.summary ?? undefined;
    }

    /** The first sentence of the summary of the command of an entry. */
    shortSummary( entry: string ): string | undefined {
        return firstSentenceOf( this.summary( entry ) );
    }

    /**
     * The commands of the assembly of a "*, Assembly" entry, ordered by name, with whether the owner of the frontier gets
     * them.
     * @param list The list of the entry.
     * @param entry The entry.
     */
    assemblyCommands( list: FrontierList, entry: string ): ReadonlyArray<FrontierAssemblyCommand> {
        const assembly = entry.substring( entry.indexOf( ',' ) + 1 ).trim().toLowerCase();
        const excluded = new Set( this.value().excluded.map( e => keyOf( e ).toLowerCase() ) );
        const allExcluded = excluded.has( `*,${assembly}` );
        // An entry that the plugins didn't analyze (the local code, before the check) says nothing of its commands.
        const i = this.value().types.indexOf( entry );
        const r = this.report();
        const compiled = r && this.#reportEntries().has( `${r.path}:Types:${i}`.toLowerCase() ) ? this.#compiled() : undefined;
        const stateOf = ( c: FrontierCommand ): FrontierCommandState => {
            if( !this.#offered( c.exposure ) ) return c.exposure === 'Private' ? 'Private' : 'Internal';
            if( allExcluded || excluded.has( keyOf( c.typeName ).toLowerCase() ) ) return 'Excluded';
            return compiled && !compiled.has( fullNameKey( c.typeName.substring( 0, c.typeName.indexOf( ',' ) ) ) ) ? 'Dropped' : 'Included';
        };
        return (this.candidates()?.commands ?? []).filter( c => c.assembly.toLowerCase() === assembly )
                                                  .map( c => ( {
                                                      typeName: c.typeName,
                                                      name: shortNameOf( c.typeName ),
                                                      summary: firstSentenceOf( c.summary ),
                                                      state: list === 'Types' ? stateOf( c ) : undefined
                                                  } ) );
    }

    /**
     * The counts of the commands of each assembly, by exposure: the private ones are never in a frontier, the internal
     * ones never in the frontier of a client application.
     */
    readonly #assemblies = computed( () => {
        const m = new Map<string, { publics: number, internals: number }>();
        for( const c of this.candidates()?.commands ?? [] ) {
            if( !this.#offered( c.exposure ) ) continue;
            const a = m.get( c.assembly ) ?? { publics: 0, internals: 0 };
            if( c.exposure === 'Public' ) a.publics++; else a.internals++;
            m.set( c.assembly, a );
        }
        return m;
    } );

    /** Whether a command of this exposure can be in this frontier. */
    #offered( exposure: string ): boolean {
        return this.clientApplication() ? exposure === 'Public' : exposure !== 'Private';
    }

    readonly #names = computed( () => [...builtInNames, ...(this.candidates()?.namedFrontiers ?? []).map( f => f.name )] );

    /** The rows of a list. */
    entries( list: FrontierList ): ReadonlyArray<FrontierEntry> {
        const v = this.value();
        const r = this.report();
        return (list === 'Types' ? v.types : v.excluded).map( ( e, i ) => {
            const reported = r ? this.#reportEntries().get( `${r.path}:${list}:${i}`.toLowerCase() ) : undefined;
            return reported ? this.#fromReport( e, list, reported ) : this.#describe( e );
        } );
    }

    /** The rows of the inherited frontier of a list (the plugins analyze the written frontiers). */
    inheritedEntries( list: FrontierList ): ReadonlyArray<FrontierEntry> {
        const i = this.value().inherited;
        return i ? (list === 'Types' ? i.types : i.excluded).map( e => this.#describe( e ) ) : [];
    }

    static kindOf( entry: string ): FrontierEntryKind {
        const comma = entry.indexOf( ',' );
        if( comma < 0 ) return 'Name';
        return entry.substring( 0, comma ).trim() === '*' ? 'Assembly' : 'Type';
    }

    #fromReport( entry: string, list: FrontierList, e: { kind: string, detail?: string | null, state: string } ): FrontierEntry {
        const kind: FrontierEntryKind = e.kind === 'Glob' ? 'Assembly' : e.kind === 'Name' || e.kind === 'Type' ? e.kind : 'Invalid';
        return {
            entry,
            kind,
            detail: e.detail ?? undefined,
            unknown: e.state === 'Unknown',
            refused: e.state === 'Refused',
            message: this.#entryProblem( list, entry )?.message
        };
    }

    // Without the plugins: what the candidates know (the errors are the plugins').
    #describe( entry: string ): FrontierEntry {
        const kind = FrontierEditor.kindOf( entry );
        switch( kind ) {
            case 'Name': {
                const name = this.#names().find( n => n.toLowerCase() === entry.trim().toLowerCase() );
                return { entry, kind, detail: name && builtInNames.includes( name ) ? name : undefined, unknown: false, refused: false };
            }
            case 'Assembly': {
                const assembly = entry.substring( entry.indexOf( ',' ) + 1 ).trim();
                const a = this.#assemblies().get( assembly );
                return { entry, kind, detail: a ? countsText( a ) : undefined, unknown: false, refused: false };
            }
            default: {
                const c = this.#commands().get( keyOf( entry ) );
                return { entry, kind, detail: c ? `${c.name} (${c.exposure})` : undefined, unknown: false, refused: false };
            }
        }
    }

    /** The options of "Add..." for a list, filtered by what is typed and without the entries already there. */
    options( list: FrontierList ): ReadonlyArray<FrontierOptionGroup> {
        const v = this.value();
        const present = new Set( [...v.types, ...v.excluded].map( e => keyOf( e ).toLowerCase() ) );
        const filter = (this.typed()[list] ?? '').trim().toLowerCase();
        const matches = ( o: FrontierOption ) => !present.has( keyOf( o.entry ).toLowerCase() )
                                                 && (filter === '' || o.entry.toLowerCase().includes( filter ) || o.label.toLowerCase().includes( filter ));
        const groups: FrontierOptionGroup[] = [];
        // A name excludes nothing: "ExcludedTypes" has types and assemblies only.
        if( list === 'Types' ) {
            const names = this.#names().map( n => ( { entry: n, label: n } ) ).filter( matches );
            if( names.length > 0 ) groups.push( { group: 'Names', options: names } );
        }
        const assemblies = [...this.#assemblies()].sort( ( a, b ) => a[0].localeCompare( b[0] ) )
                                                  .map( ( [name, counts] ) => ( { entry: `*, ${name}`, label: name, detail: countsText( counts ) } ) )
                                                  .filter( matches );
        if( assemblies.length > 0 ) groups.push( { group: 'Assemblies', options: assemblies.slice( 0, maxOptions ) } );
        const commands = (this.candidates()?.commands ?? []).filter( c => this.#offered( c.exposure ) )
                                                             .map( c => ( { entry: c.typeName, label: c.name, summary: firstSentenceOf( c.summary ) } ) )
                                                             .filter( matches );
        if( commands.length > 0 ) groups.push( { group: 'Commands', options: commands.slice( 0, maxOptions ) } );
        return groups;
    }

    setTyped( list: FrontierList, text: string ): void {
        this.typed.set( { ...this.typed(), [list]: text } );
    }

    /** The entry just added: Enter on an option of "Add..." selects it and validates the text, it is added once. */
    #justAdded?: string;

    /** Adds an entry (a chosen option or what is typed) to a list. */
    add( list: FrontierList, text: string ): void {
        const entry = FrontierEditor.normalize( text );
        // The autocomplete writes the option in the input after its selection: it is cleared after.
        setTimeout( () => this.setTyped( list, '' ) );
        if( !entry || entry === this.#justAdded ) return;
        this.#justAdded = entry;
        setTimeout( () => this.#justAdded = undefined, 300 );
        this.#addEntry( list, entry );
    }

    #addEntry( list: FrontierList, entry: string ): void {
        const v = this.#base();
        const target = list === 'Types' ? v.types : v.excluded;
        if( target.some( e => keyOf( e ).toLowerCase() === keyOf( entry ).toLowerCase() ) ) return;
        this.#emit( list === 'Types' ? [...v.types, entry] : v.types, list === 'ExcludedTypes' ? [...v.excluded, entry] : v.excluded );
    }

    /** Removes an entry from a list. */
    remove( list: FrontierList, entry: string ): void {
        const v = this.value();
        this.#emit( list === 'Types' ? v.types.filter( e => e !== entry ) : v.types,
                    list === 'ExcludedTypes' ? v.excluded.filter( e => e !== entry ) : v.excluded );
    }

    /** Whether a fix of the plugins applies here: an entry added to or removed from one of the lists. */
    canFix( fix: string | null | undefined, path: string | null | undefined, argument: string | null | undefined ): boolean {
        return !this.disabled() && !!argument && !!path && listOf( path ) !== undefined && (fix === 'AddEntry' || fix === 'RemoveEntry');
    }

    /**
     * Applies a fix of the plugins on a list of the frontier: "AddEntry" adds its argument, "RemoveEntry" removes it.
     * @param fix The fix.
     * @param path The path of the list.
     * @param argument The entry.
     */
    applyFix( fix: string | null | undefined, path: string | null | undefined, argument: string | null | undefined ): void {
        const list = path ? listOf( path ) : undefined;
        if( !list || !argument ) return;
        if( fix === 'AddEntry' ) this.#addEntry( list, argument );
        else if( fix === 'RemoveEntry' ) this.remove( list, argument );
    }

    /** Writes the inherited frontier here, to change it. */
    writeHere(): void {
        const i = this.value().inherited;
        if( i ) this.#emit( i.types, i.excluded );
    }

    // The frontier an addition starts from: the written one, or the inherited one when nothing is written here (adding
    // an entry to an inherited frontier writes it here with the new entry).
    #base(): { types: ReadonlyArray<string>, excluded: ReadonlyArray<string> } {
        const v = this.value();
        return !v.written && v.inherited ? v.inherited : v;
    }

    #emit( types: ReadonlyArray<string>, excluded: ReadonlyArray<string> ): void {
        this.write.emit( FrontierEditor.toJson( types, excluded ) );
    }

    /** The JSON of a frontier (its "ExcludedTypes" only when it has some), null when it has no entry. */
    static toJson( types: ReadonlyArray<string>, excluded: ReadonlyArray<string> ): string | null {
        if( types.length === 0 && excluded.length === 0 ) return null;
        const o: { Types: ReadonlyArray<string>, ExcludedTypes?: ReadonlyArray<string> } = { Types: types };
        if( excluded.length > 0 ) o.ExcludedTypes = excluded;
        return JSON.stringify( o );
    }

    /** An entry as it is written: trimmed, "Type, Assembly" with one space after the comma. */
    static normalize( text: string ): string {
        const t = text.trim();
        const comma = t.indexOf( ',' );
        return comma < 0 ? t : `${t.substring( 0, comma ).trim()}, ${t.substring( comma + 1 ).trim()}`;
    }

    showJson( show: boolean ): void {
        this.#asJson.set( show );
    }

    /** Applies the JSON editor: an empty text removes the frontier. */
    applyJson( text: string ): void {
        const t = text.trim();
        this.write.emit( t === '' ? null : t );
        if( t !== '' ) this.#asJson.set( false );
    }

    tagColor( e: FrontierEntry ): string {
        return e.unknown || e.refused ? 'red' : e.kind === 'Name' ? 'purple' : e.kind === 'Assembly' ? 'blue' : 'default';
    }

    /** The class of the message of a problem, by its severity. */
    severityClass( p: EditorProblem ): string {
        return p.severity === 'Error' ? 'ck-frontier-editor-error' : p.severity === 'Warning' ? 'ck-frontier-editor-warning' : 'ck-explanation';
    }
}
