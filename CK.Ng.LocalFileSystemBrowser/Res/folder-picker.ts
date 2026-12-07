import { Component, createEnvironmentInjector, EnvironmentInjector, inject, Injectable, signal } from '@angular/core';
import { TranslateService } from '@ngx-translate/core';
import { NZ_MODAL_DATA, NzModalRef, NzModalService } from 'ng-zorro-antd/modal';
import { FolderMarkPredicate, markedWhenMatched } from './folder-mark';
import { FolderBrowser } from './folder-browser/folder-browser';

/** The options of FolderPicker.pickFolderAsync. */
export interface FolderPickerOptions {
    /** The title of the dialog (by default, "Choose a folder"). */
    readonly title?: string;
    /** The folder that the dialog shows first (by default, or when it doesn't exist, the home folder). */
    readonly folder?: string | null;
    /** The file name patterns that mark a folder ("ckonf.json", "*.slnx"). */
    readonly markerPatterns?: ReadonlyArray<string>;
    /** What decides the mark of a folder (by default, a file matches a marker pattern). */
    readonly isMarked?: FolderMarkPredicate;
    /** Whether a folder can be created. */
    readonly allowCreate?: boolean;
    /** Whether a folder whose name starts with a dot is hidden (a folder with the hidden or system attribute always is). */
    readonly dottedNamesAreHidden?: boolean;
    /** Whether the hidden folders are ignored at first ("Show hidden folders" starts unchecked). */
    readonly ignoreHiddenFolders?: boolean;
}

/** The content of the dialog: a FolderBrowser; a double click on a folder chooses it. */
@Component( {
    selector: 'ck-folder-picker-dialog',
    imports: [FolderBrowser],
    template: `<ck-folder-browser [(folder)]="folder" [markerPatterns]="options.markerPatterns ?? []" [isMarked]="options.isMarked ?? markedWhenMatched"
                                  [allowCreate]="!!options.allowCreate" [dottedNamesAreHidden]="!!options.dottedNamesAreHidden"
                                  [ignoreHiddenFolders]="!!options.ignoreHiddenFolders" (chosen)="ref.close( $event )" />`
} )
class FolderPickerDialog {
    readonly options = inject<FolderPickerOptions>( NZ_MODAL_DATA );
    readonly ref = inject( NzModalRef );
    readonly folder = signal<string | null>( this.options.folder ?? null );
    readonly markedWhenMatched = markedWhenMatched;
}

/**
 * Opens the folder browser (FolderBrowser) of the machine of the backend in a modal. The App must reference
 * CK.LocalFileSystem (the handlers of the commands), and the page must be served to a local caller.
 */
@Injectable( { providedIn: 'root' } )
export class FolderPicker {
    // NzModalModule provides NzModalService on the component that imports it, not at the root: this root service has its own.
    readonly #modal = createEnvironmentInjector( [NzModalService], inject( EnvironmentInjector ) ).get( NzModalService );
    readonly #translate = inject( TranslateService );

    /**
     * Shows the dialog. Resolves with the chosen folder (its full path), or null when the dialog is cancelled.
     * A double click on a folder chooses it; "Select this folder" chooses the current one.
     */
    pickFolderAsync( options: FolderPickerOptions = {} ): Promise<string | null> {
        return new Promise( resolve => {
            const ref: NzModalRef<FolderPickerDialog, string | null> = this.#modal.create( {
                nzTitle: options.title ?? this.#translate.instant( 'CK.LocalFileSystem.Browser.Title' ),
                nzContent: FolderPickerDialog,
                nzData: options,
                nzWidth: 720,
                nzFooter: [
                    { label: this.#translate.instant( 'CK.LocalFileSystem.Browser.Cancel' ), onClick: () => ref.close( null ) },
                    {
                        label: this.#translate.instant( 'CK.LocalFileSystem.Browser.Select' ),
                        type: 'primary',
                        disabled: c => !c?.folder(),
                        onClick: c => ref.close( c?.folder() ?? null )
                    }
                ]
            } );
            ref.afterClose.subscribe( r => resolve( r ?? null ) );
        } );
    }
}
