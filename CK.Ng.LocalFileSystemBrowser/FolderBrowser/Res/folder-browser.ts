import { Component, computed, inject, input, linkedSignal, model, OnInit, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { FontAwesomeModule } from '@fortawesome/angular-fontawesome';
import { faArrowUp, faCircleCheck, faFolder, faFolderPlus, faHouse } from '@fortawesome/free-solid-svg-icons';
import { TranslatePipe } from '@ngx-translate/core';
import { NzButtonModule } from 'ng-zorro-antd/button';
import { NzCheckboxModule } from 'ng-zorro-antd/checkbox';
import { NzInputModule } from 'ng-zorro-antd/input';
import { NzSelectModule } from 'ng-zorro-antd/select';
import { NzTooltipModule } from 'ng-zorro-antd/tooltip';
import { CreateFolderCommand, CrisError, FolderListing, GetFoldersQCommand, HttpCrisEndpoint, LocalFolder } from '@local/ck-gen';
import { FolderMarkPredicate, markedWhenMatched } from '../folder-mark';

/**
 * The browser of the folders of the machine of the backend: the current folder (a path that can be typed), its parent,
 * the home folder and the roots, its subfolders (a click enters one), the marks of the folders whose files match the
 * marker patterns, the hidden folders (dimmed; "Show hidden folders" starts unchecked when ignoreHiddenFolders is true)
 * and, when allowCreate is true, the creation of a folder in the current one.
 */
@Component( {
    selector: 'ck-folder-browser',
    imports: [FormsModule, FontAwesomeModule, TranslatePipe, NzButtonModule, NzCheckboxModule, NzInputModule, NzSelectModule, NzTooltipModule],
    templateUrl: './folder-browser.html'
} )
export class FolderBrowser implements OnInit {
    readonly #cris = inject( HttpCrisEndpoint );

    /** The current folder: null, empty or a folder that can't be listed starts at the home folder; it is the full path of the listed folder once it is listed. */
    readonly folder = model<string | null>( null );
    /** The file name patterns that mark a folder ("ckonf.jsonc", "*.slnx"). */
    readonly markerPatterns = input<ReadonlyArray<string>>( [] );
    /** What decides the mark of a folder (by default, a file matches a marker pattern). */
    readonly isMarked = input<FolderMarkPredicate>( markedWhenMatched );
    /** Whether a folder can be created in the current one. */
    readonly allowCreate = input( false );
    /** Whether a folder whose name starts with a dot is hidden (a folder with the hidden or system attribute always is). */
    readonly dottedNamesAreHidden = input( false );
    /** Whether the hidden folders are ignored at first: the initial state of "Show hidden folders" (unchecked when true). */
    readonly ignoreHiddenFolders = input( false );
    /** A double click on a folder: it is chosen. */
    readonly chosen = output<string>();

    readonly listing = signal<FolderListing | null>( null );
    readonly loading = signal( false );
    readonly error = signal<string | null>( null );
    /** The text of the path box. */
    readonly pathText = signal( '' );
    /** The name of the folder to create (null when the input is hidden). */
    readonly newName = signal<string | null>( null );
    /** "Show hidden folders". */
    readonly showHidden = linkedSignal( () => !this.ignoreHiddenFolders() );

    readonly currentIsMarked = computed( () => {
        const l = this.listing();
        return !!l && this.isMarked()( { path: l.folder, name: l.folder, matches: l.matches } );
    } );

    readonly icons = { up: faArrowUp, home: faHouse, folder: faFolder, mark: faCircleCheck, create: faFolderPlus };

    async ngOnInit(): Promise<void> {
        const initial = this.folder();
        await this.navigateAsync( initial );
        // A folder that can't be listed (it doesn't exist anymore): the home folder.
        if( !this.listing() && initial ) await this.navigateAsync( null );
    }

    /** Whether a folder of the listing is marked. */
    marked( f: LocalFolder ): boolean {
        return this.isMarked()( f );
    }

    /** Lists a folder (null or empty for the home folder): on success, it becomes the current folder. */
    async navigateAsync( folder: string | null | undefined ): Promise<void> {
        const c = new GetFoldersQCommand();
        c.folder = folder?.trim() || undefined;
        c.markerPatterns.push( ...this.markerPatterns() );
        c.dottedNamesAreHidden = this.dottedNamesAreHidden();
        c.ignoreHiddenFolders = !this.showHidden();
        this.loading.set( true );
        this.error.set( null );
        try {
            const l = await this.#cris.sendOrThrowAsync( c ) as FolderListing;
            this.listing.set( l );
            this.folder.set( l.folder );
            this.pathText.set( l.folder );
            this.newName.set( null );
        } catch( e ) {
            this.error.set( errorText( e ) );
            // The path box keeps what was typed; the listing stays the one of the current folder.
        } finally {
            this.loading.set( false );
        }
    }

    /** Shows or hides the hidden folders: the current folder is listed again. */
    async showHiddenAsync( show: boolean ): Promise<void> {
        this.showHidden.set( show );
        await this.navigateAsync( this.listing()?.folder ?? this.folder() );
    }

    /** Creates a folder in the current one and enters it. */
    async createAsync(): Promise<void> {
        const l = this.listing();
        const name = this.newName()?.trim();
        if( !l || !name ) return;
        const c = new CreateFolderCommand();
        c.parent = l.folder;
        c.name = name;
        this.loading.set( true );
        this.error.set( null );
        try {
            const created = await this.#cris.sendOrThrowAsync( c ) as string;
            await this.navigateAsync( created );
        } catch( e ) {
            this.error.set( errorText( e ) );
        } finally {
            this.loading.set( false );
        }
    }
}

function errorText( e: unknown ): string {
    return e instanceof CrisError && e.errors.length > 0 ? e.errors.join( ' ' ) : String( e );
}
