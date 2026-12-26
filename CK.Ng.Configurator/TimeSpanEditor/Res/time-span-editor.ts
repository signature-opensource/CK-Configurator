import { Component, computed, input, linkedSignal, output } from '@angular/core';
import { TranslatePipe } from '@ngx-translate/core';
import { NzInputModule } from 'ng-zorro-antd/input';
import { checkedTicks, formatTimeSpan, parseTimeSpan, timeSpanParts, timeSpanUnits } from '@local/ck-gen';

/** The ticks of the text of a field: a positive number with its decimals ("0.5" or "0,5"), 0 when empty, undefined when invalid. */
function fieldTicks( text: string, unit: bigint ): bigint | undefined {
    const m = /^(\d{0,20})(?:[.,](\d{0,7}))?$/.exec( text.trim() );
    if( !m || ( !m[1] && !m[2] && text.trim() ) ) return undefined;
    return BigInt( m[1] || 0 ) * unit + BigInt( ( m[2] ?? '' ).padEnd( 7, '0' ) ) * unit / 10_000_000n;
}

/**
 * The editor of a duration: four fields, the days, the hours, the minutes and the seconds. What overflows is carried (90
 * minutes are 1 h 30 min). It emits the whole value, once, when the focus leaves the four fields (or on Enter), and only
 * when the duration changed. The fields of an absent value show in grey the one that applies.
 */
@Component( {
    selector: 'ck-timespan-editor',
    imports: [NzInputModule, TranslatePipe],
    templateUrl: './time-span-editor.html'
} )
export class TimeSpanEditor {
    /** The path of the value: what is being typed is dropped when it changes. */
    readonly path = input.required<string>();
    /** The written value, undefined when it is absent. */
    readonly value = input<unknown>();
    /** The JSON text of the value that applies when it is absent (from a "Defaults", or the default of the model). */
    readonly effective = input<string | undefined>();
    readonly disabled = input( false );
    /** The text of the duration to write. An empty text, only from the text input of an invalid value, removes it. */
    readonly write = output<string>();

    readonly units = timeSpanUnits;

    readonly text = computed( () => String( this.value() ?? '' ) );

    readonly #written = computed( () => {
        const v = this.value();
        return typeof v === 'string' ? parseTimeSpan( v ) : undefined;
    } );

    /** Whether the written value is edited as a text: the fields can't show it. */
    readonly isText = computed( () => this.value() !== undefined && this.#written() === undefined );

    readonly #effective = computed( () => {
        try {
            const v: unknown = JSON.parse( this.effective() ?? 'null' );
            return typeof v === 'string' ? parseTimeSpan( v ) : undefined;
        } catch { return undefined; }
    } );

    // What is being typed, undefined when nothing is: the written value is shown.
    readonly #draft = linkedSignal<unknown, ReadonlyArray<string> | undefined>( { source: () => [this.path(), this.value()], computation: () => undefined } );

    /** The texts of the four fields. */
    readonly fields = computed<ReadonlyArray<string>>( () => {
        const w = this.#written();
        return this.#draft() ?? ( w === undefined ? ['', '', '', ''] : timeSpanParts( w ) );
    } );

    /** The parts of the value that applies, when the value is absent. */
    readonly placeholders = computed<ReadonlyArray<string>>( () => {
        const e = this.#written() === undefined ? this.#effective() : undefined;
        return e === undefined ? ['0', '0', '0', '0'] : timeSpanParts( e );
    } );

    isInvalid( i: number ): boolean {
        return fieldTicks( this.fields()[i], this.units[i].ticks ) === undefined;
    }

    edit( i: number, event: Event ): void {
        this.#set( i, ( event.target as HTMLInputElement ).value );
    }

    /** The up and down arrows: one more, one less (never below 0). */
    step( i: number, delta: number, event: Event ): void {
        event.preventDefault();
        const n = Number( ( this.fields()[i].trim() || this.placeholders()[i] ).replace( ',', '.' ) );
        if( Number.isNaN( n ) ) return;
        this.#set( i, String( Math.max( 0, Number( ( n + delta ).toFixed( 7 ) ) ) ) );
    }

    #set( i: number, text: string ): void {
        this.#draft.set( this.fields().map( ( f, x ) => x === i ? text : f ) );
    }

    /** Leaving one field for another one of the editor writes nothing. */
    onFocusOut( event: FocusEvent ): void {
        if( !( event.currentTarget as HTMLElement ).contains( event.relatedTarget as Node | null ) ) this.commit();
    }

    commit(): void {
        const draft = this.#draft();
        if( !draft ) return;
        // The four fields emptied: nothing is written, the value is shown again (it is removed by the "..." menu).
        if( draft.every( f => !f.trim() ) ) {
            this.#draft.set( undefined );
            return;
        }
        // An empty field is the one of the value that applies when the value is absent, 0 otherwise.
        const w = this.#written();
        const parts = draft.map( ( f, i ) => fieldTicks( f.trim() || ( w === undefined ? this.placeholders()[i] : '' ), this.units[i].ticks ) );
        // An invalid field stays, in red.
        if( parts.includes( undefined ) ) return;
        const ticks = checkedTicks( ( parts as bigint[] ).reduce( ( a, b ) => a + b ) );
        if( ticks === undefined ) return;
        if( ticks === ( w ?? this.#effective() ) ) this.#draft.set( undefined );
        else this.write.emit( formatTimeSpan( ticks ) );
    }

    writeText( text: string ): void {
        if( text !== this.text() ) this.write.emit( text );
    }
}
