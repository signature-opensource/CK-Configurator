import { Component, DestroyRef, effect, inject, input, signal } from '@angular/core';
import { TranslateService } from '@ngx-translate/core';
import { NzSpinModule } from 'ng-zorro-antd/spin';
import { ConfiguratorActivity, GetActivitiesQCommand, HttpCrisEndpoint } from '@local/ck-gen';

/** The delay before the first query: a quick command shows nothing. */
const showDelayMs = 500;
/** The polling of the activities while the indicator is active. */
const pollingMs = 1000;

/**
 * A spinner with the long activities of the backend (opening a catalog, starting its worker, computing the set of an
 * App...) and their elapsed seconds. While {@link active} is true, the activities are queried (after half a second,
 * then every second): the spinner is shown while the backend runs some.
 */
@Component( {
    selector: 'ck-activity-indicator',
    imports: [
        NzSpinModule
    ],
    templateUrl: './activity-indicator.html'
} )
export class ActivityIndicator {
    // <PreDependencyInjection revert />
    readonly #cris = inject( HttpCrisEndpoint );
    readonly #translate = inject( TranslateService );
    // <PostDependencyInjection />

    /** Whether the client waits for the backend. */
    readonly active = input( false );

    /** The texts of the running activities, the oldest first (empty: nothing is shown). */
    readonly lines = signal<ReadonlyArray<string>>( [] );

    #timer: ReturnType<typeof setTimeout> | undefined;
    // A deactivation stops the query in flight: its result is ignored.
    #generation = 0;

    constructor() {
        effect( () => {
            const active = this.active();
            const generation = ++this.#generation;
            clearTimeout( this.#timer );
            this.lines.set( [] );
            if( active ) this.#timer = setTimeout( () => void this.#pollAsync( generation ), showDelayMs );
        } );
        inject( DestroyRef ).onDestroy( () => {
            ++this.#generation;
            clearTimeout( this.#timer );
        } );
    }

    async #pollAsync( generation: number ): Promise<void> {
        try {
            const activities = await this.#cris.sendOrThrowAsync( new GetActivitiesQCommand() ) ?? [];
            if( generation !== this.#generation ) return;
            this.lines.set( activities.map( a => this.#text( a ) ) );
        } catch {
            // The next query may succeed: the indicator is only informative.
            if( generation !== this.#generation ) return;
        }
        this.#timer = setTimeout( () => void this.#pollAsync( generation ), pollingMs );
    }

    #text( a: ConfiguratorActivity ): string {
        let text = this.#translate.instant( a.key, Object.fromEntries( a.arguments ) );
        if( a.step ) text += ` - ${this.#translate.instant( a.step )}`;
        return `${text} (${a.seconds} s)`;
    }
}
