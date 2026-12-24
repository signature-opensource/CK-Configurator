import { Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslatePipe } from '@ngx-translate/core';
import { NzAlertModule } from 'ng-zorro-antd/alert';
import { NzCheckboxModule } from 'ng-zorro-antd/checkbox';
import { NzInputModule } from 'ng-zorro-antd/input';
import { NzTagModule } from 'ng-zorro-antd/tag';
import { AppCommand, AppCommands, AppHandler, AppHandlerSource, AppHandlerSources, GetHandlerSourcesQCommand, HttpCrisEndpoint, MarkdownComponent, OpenHandlerSourceCommand } from '@local/ck-gen';

/** The kinds of the methods that handle a command, in the order of their execution. */
export type CrisStepKind = 'IncomingValidators' | 'Configurators' | 'Restorers' | 'HandlingValidators' | 'Handler' | 'PostHandlers';

/** A step of the handling of a command: its methods. */
export interface CrisStep {
    readonly kind: CrisStepKind;
    readonly handlers: ReadonlyArray<AppHandler>;
}

/** The steps of the handling of a command that have methods, in the order of their execution. */
export function crisStepsOf( c: AppCommand ): ReadonlyArray<CrisStep> {
    const steps: CrisStep[] = [
        { kind: 'IncomingValidators', handlers: c.incomingValidators },
        { kind: 'Configurators', handlers: c.configurators },
        { kind: 'Restorers', handlers: c.restorers },
        { kind: 'HandlingValidators', handlers: c.handlingValidators },
        { kind: 'Handler', handlers: c.handler ? [c.handler] : [] },
        { kind: 'PostHandlers', handlers: c.postHandlers }
    ];
    return steps.filter( s => s.handlers.length > 0 );
}

/** Identifies a handler among the ones of an App. */
function handlerKey( h: { assembly?: string | null, type: string, method: string, parameter?: string | null } ): string {
    return `${h.assembly ?? ''}|${h.type}|${h.method}|${h.parameter ?? ''}`;
}

/** The commands that pass a text filter: on their name, their package, their summary, and the type and method of their handlers. */
export function filterCommands( commands: ReadonlyArray<AppCommand>, filter: string, handledOnly: boolean ): ReadonlyArray<AppCommand> {
    const f = filter.trim().toLowerCase();
    return commands.filter( c => ( !handledOnly || !!c.handler )
                                 && ( !f || [c.name, c.package, c.summary, ...crisStepsOf( c ).flatMap( s => s.handlers.map( h => `${h.type}.${h.method}` ) )]
                                                .some( s => s?.toLowerCase().includes( f ) ) ) );
}

/** A command as the page shows it. */
interface CommandRow {
    readonly command: AppCommand;
    readonly steps: ReadonlyArray<CrisStep>;
}

/**
 * The "Cris Handling" page of an App: its commands as its last build describes them (the configurator never computes
 * them), the methods that handle each one in the order of their execution with a link to their source, its route and who
 * can send it.
 */
@Component( {
    selector: 'ck-cris-handling',
    imports: [FormsModule, TranslatePipe, NzAlertModule, NzCheckboxModule, NzInputModule, NzTagModule, MarkdownComponent],
    templateUrl: './cris-handling.html'
} )
export class CrisHandling {
    readonly #cris = inject( HttpCrisEndpoint );

    /** The path of the App. */
    readonly appPath = input.required<string>();
    /** The deployment of the view, undefined for the central configuration. */
    readonly deployment = input<string>();
    /** The commands of the App, null while they are read. */
    readonly commands = input.required<AppCommands | null>();
    /**
     * The state of the editor: when it changes, the sources that are still missing are asked again (the catalog has been
     * opened, the builders have checked the solution: their workers know more).
     */
    readonly state = input<unknown>();
    /** Emits the path of a property to select (a remote that can send a command). */
    readonly selectPath = output<string>();

    readonly filter = signal( '' );
    /** Whether only the commands that the App handles are shown. */
    readonly handledOnly = signal( true );

    readonly sources = signal<ReadonlyMap<string, AppHandlerSource>>( new Map() );
    /** Whether the source of a handler of the local code is unknown until a check of the builders. */
    readonly localUnavailable = signal( false );
    readonly error = signal<string | undefined>( undefined );
    readonly sourcesLoading = signal( false );
    #request = 0;
    #sourcesOf: AppCommands | null = null;

    readonly handledCount = computed( () => this.commands()?.commands.filter( c => c.handler ).length ?? 0 );

    readonly rows = computed<ReadonlyArray<CommandRow>>( () => filterCommands( this.commands()?.commands ?? [], this.filter(), this.handledOnly() )
                                                                    .map( command => ( { command, steps: crisStepsOf( command ) } ) ) );

    constructor() {
        // The sources follow the commands: read once they are there (starting a worker may take seconds, the page doesn't wait).
        effect( () => {
            const commands = this.commands();
            const app = this.appPath();
            const deployment = this.deployment();
            this.state();
            untracked( () => void this.#readSourcesAsync( commands, app, deployment ) );
        } );
    }

    async #readSourcesAsync( commands: AppCommands | null, app: string, deployment: string | undefined ): Promise<void> {
        const isNew = commands !== this.#sourcesOf;
        // The state changed, not the commands: nothing to do when no source is missing.
        if( !isNew && !this.sourcesLoading() && !this.#hasMissingSource() ) return;
        const request = ++this.#request;
        this.#sourcesOf = commands;
        this.error.set( undefined );
        if( isNew ) {
            this.localUnavailable.set( false );
            this.sources.set( new Map() );
        }
        const read = !!commands?.builtAt && !commands.error && commands.commands.length > 0;
        this.sourcesLoading.set( read );
        if( !read ) return;
        const c = new GetHandlerSourcesQCommand();
        c.appPath = app;
        c.deployment = deployment;
        try {
            const r = await this.#cris.sendOrThrowAsync( c ) as AppHandlerSources;
            if( request !== this.#request ) return;
            this.sources.set( new Map( r.sources.map( s => [handlerKey( s ), s] ) ) );
            this.localUnavailable.set( r.localUnavailable );
        } catch( e ) {
            if( request === this.#request ) this.error.set( String( e ) );
        } finally {
            if( request === this.#request ) this.sourcesLoading.set( false );
        }
    }

    /** Whether a handler that has its assembly (an older build doesn't describe it) has no source. */
    #hasMissingSource(): boolean {
        return ( this.#sourcesOf?.commands ?? [] ).some( c => crisStepsOf( c ).some( s => s.handlers.some( h => h.assembly && !this.sourceOf( h ) ) ) );
    }

    /** The source of a handler, undefined when it is unknown. */
    sourceOf( h: AppHandler ): AppHandlerSource | undefined {
        return this.sources().get( handlerKey( h ) );
    }

    /** Opens the source file of a handler of the local code with the operating system. */
    async openAsync( s: AppHandlerSource ): Promise<void> {
        const c = new OpenHandlerSourceCommand();
        c.appPath = this.appPath();
        c.deployment = this.deployment();
        c.assembly = s.assembly;
        c.type = s.type;
        c.method = s.method;
        c.parameter = s.parameter;
        this.error.set( undefined );
        try {
            await this.#cris.sendOrThrowAsync( c );
        } catch( e ) {
            this.error.set( String( e ) );
        }
    }

    /** The short name of a type (its namespace is in its tooltip). */
    shortName( name: string ): string {
        return name.substring( name.lastIndexOf( '.' ) + 1 );
    }

    handlerText( h: AppHandler ): string {
        return `${this.shortName( h.type )}.${h.method}`;
    }

    /** The full name of a handler, its assembly and, when it is known, its file and its line. */
    handlerTip( h: AppHandler, s?: AppHandlerSource ): string {
        const name = `${h.type}.${h.method}${h.parameter ? `( ${h.parameter} )` : ''}${h.assembly ? `, ${h.assembly}` : ''}`;
        return s?.path ? `${name}\n${s.path}:${s.line}` : s?.url ? `${name}\n${s.url}` : name;
    }

    /** The date of a build, in the culture of the browser. */
    buildDate( iso: string ): string {
        return new Date( iso ).toLocaleString();
    }
}
