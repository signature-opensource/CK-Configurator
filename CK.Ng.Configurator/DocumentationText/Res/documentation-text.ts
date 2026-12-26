import { Component, computed, input, linkedSignal } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';

/** An item of a list: its marker (a bullet or its number), its text and its depth. */
interface ListItem {
    readonly marker: string;
    readonly text: string;
    readonly depth: number;
}

/** A paragraph, or a list. */
interface Block {
    readonly text: string;
    readonly items?: ReadonlyArray<ListItem>;
}

/** The items of a list ("- text" or "1. text" lines, indented by 2 spaces for a list in an item), undefined for a paragraph. */
function parseList( block: string ): ListItem[] | undefined {
    const items: ListItem[] = [];
    for( const line of block.split( '\n' ) ) {
        const m = /^( *)(-|\d+\.) (.*)$/.exec( line );
        if( !m ) return undefined;
        items.push( { marker: m[2] === '-' ? '\u2022' : m[2], text: m[3], depth: m[1].length / 2 } );
    }
    return items;
}

/**
 * The documentation of a key: a text whose paragraphs and lists are separated by an empty line (the description of a
 * property in the JSON Schema of a model). Only the first paragraph is shown, the "More" link opens the rest.
 */
@Component( {
    selector: 'ck-documentation-text',
    imports: [TranslatePipe],
    templateUrl: './documentation-text.html'
} )
export class DocumentationText {
    readonly text = input.required<string>();

    readonly #blocks = computed<ReadonlyArray<Block>>( () => this.text().split( /\n{2,}/ )
        .filter( b => b.trim() )
        .map( b => ( { text: b, items: parseList( b ) } ) ) );

    readonly hasMore = computed( () => this.#blocks().length > 1 );
    /** Whether the whole text is shown: closed again when the text changes. */
    readonly isOpen = linkedSignal<string, boolean>( { source: this.text, computation: () => false } );
    readonly blocks = computed( () => this.isOpen() ? this.#blocks() : this.#blocks().slice( 0, 1 ) );
}
