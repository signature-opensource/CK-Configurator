import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslatePipe } from '@ngx-translate/core';
import { NzAutocompleteModule } from 'ng-zorro-antd/auto-complete';
import { NzButtonModule } from 'ng-zorro-antd/button';
import { NzInputModule } from 'ng-zorro-antd/input';
import { NzTagModule } from 'ng-zorro-antd/tag';
import { NzTooltipModule } from 'ng-zorro-antd/tooltip';
import { FrontierCandidates, FrontierValue } from '@local/ck-gen';
import { FrontierBuild, FrontierPreview, previewFrontier } from './frontier-preview';

/** The two lists of a frontier. */
export type FrontierList = 'Types' | 'ExcludedTypes';

/** What an entry is: a name ("AllExchangeable", "None", a named frontier), the glob of an assembly or a type. */
export type FrontierEntryKind = 'Name' | 'Assembly' | 'Type';

/** An entry of a frontier and what the catalog says of it. */
export interface FrontierEntry {
    readonly entry: string;
    readonly kind: FrontierEntryKind;
    /** The command that a type names, the counts of the commands of an assembly, the meaning of a name. */
    readonly detail?: string;
    /** Whether the candidates don't know it: an unknown name is an error of the build, an unknown type may be a Poco. */
    readonly unknown: boolean;
    /** An [Internal] command named in the "Types" of the frontier of a client application: an error of the build. */
    readonly refused: boolean;
}

/** An option of "Add...". */
export interface FrontierOption {
    readonly entry: string;
    readonly label: string;
    readonly detail?: string;
}

/** The options of "Add...", by group. */
export interface FrontierOptionGroup {
    readonly group: 'Names' | 'Assemblies' | 'Commands';
    readonly options: ReadonlyArray<FrontierOption>;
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

/**
 * The editor of a Cris frontier (FE1): its "Types" and its "ExcludedTypes" as rows, "Add..." fed by the candidates of
 * the App (FE3), "Edit as JSON" as a fallback. A frontier is always an object, written whole: every edit emits its new
 * JSON (null when nothing is left: the key is removed).
 * <p>
 * The frontier of a client application only offers the public commands: a client application reaches "/.cris", that
 * receives the public commands only. An [Internal] command named in its "Types" is an error (the build refuses it).
 * </p>
 * <p>
 * Under the rows, the preview (FE4): the commands that the effective frontier lets its owner send, computed from the
 * candidates at each edit, and its differences with the build's list of the owner when it is given.
 * </p>
 */
@Component( {
    selector: 'ck-frontier-editor',
    imports: [
        FormsModule,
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
    /** The candidates of the App (undefined while they load, or outside an App). */
    readonly candidates = input<FrontierCandidates | undefined>();
    readonly disabled = input( false );
    /** Whether the frontier is the one of a client application (its owner is a client feature): public commands only. */
    readonly clientApplication = input( false );
    /**
     * The build's list of the commands of the owner of the frontier (FE4-d): undefined when it is not known (a named
     * frontier, or the commands of the App are not read).
     */
    readonly build = input<FrontierBuild | undefined>();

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

    /** What the candidates say of each command, by its entry (its assembly qualified name, spaces removed). */
    readonly #commands = computed( () => {
        const m = new Map<string, { name: string, exposure: string }>();
        for( const c of this.candidates()?.commands ?? [] ) m.set( keyOf( c.typeName ), { name: c.name, exposure: c.exposure } );
        return m;
    } );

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

    /**
     * The preview of the effective frontier (FE4-c): the written one, the inherited one when nothing is written here.
     * Undefined while the candidates load, or for a value that is not an object.
     */
    readonly preview = computed<FrontierPreview | undefined>( () => {
        const c = this.candidates();
        const v = this.value();
        if( !c || v.invalid !== undefined ) return undefined;
        const f = !v.written && v.inherited ? v.inherited : v;
        return previewFrontier( f.types, f.excluded, c, this.clientApplication(), this.build() );
    } );

    /** The rows of a list. */
    entries( list: FrontierList ): ReadonlyArray<FrontierEntry> {
        const v = this.value();
        return (list === 'Types' ? v.types : v.excluded).map( e => this.#describe( e, list ) );
    }

    /** The rows of the inherited frontier of a list. */
    inheritedEntries( list: FrontierList ): ReadonlyArray<FrontierEntry> {
        const i = this.value().inherited;
        return i ? (list === 'Types' ? i.types : i.excluded).map( e => this.#describe( e, list ) ) : [];
    }

    static kindOf( entry: string ): FrontierEntryKind {
        const comma = entry.indexOf( ',' );
        if( comma < 0 ) return 'Name';
        return entry.substring( 0, comma ).trim() === '*' ? 'Assembly' : 'Type';
    }

    #describe( entry: string, list: FrontierList ): FrontierEntry {
        const kind = FrontierEditor.kindOf( entry );
        const known = this.candidates() !== undefined;
        switch( kind ) {
            case 'Name': {
                const name = this.#names().find( n => n.toLowerCase() === entry.trim().toLowerCase() );
                return { entry, kind, detail: name && builtInNames.includes( name ) ? name : undefined, unknown: known && !name, refused: false };
            }
            case 'Assembly': {
                const assembly = entry.substring( entry.indexOf( ',' ) + 1 ).trim();
                const a = this.#assemblies().get( assembly );
                return { entry, kind, detail: a ? countsText( a ) : undefined, unknown: false, refused: false };
            }
            default: {
                const c = this.#commands().get( keyOf( entry ) );
                // Excluding an internal command is harmless: only a named one is refused.
                const refused = this.clientApplication() && list === 'Types' && c?.exposure === 'Internal';
                return { entry, kind, detail: c?.name, unknown: false, refused };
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
                                                             .map( c => ( { entry: c.typeName, label: c.name } ) )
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
}
