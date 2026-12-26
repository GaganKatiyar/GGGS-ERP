import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { ProjectsApi } from '@gggs/shared/delivery';
import { DocumentsApi, documentContentUrl } from '@gggs/shared/documents';
import type { DocumentCategory, DocumentItem, DocumentTypeItem, ProjectItem } from '@gggs/shared/models';
import { FileUpload, FormDialog } from '@gggs/shared/ui';
import { day, message } from '../billing/billing-shared';

const OFFERED: readonly DocumentCategory[] = ['Project', 'Contract', 'Other'];
const ACCEPT = '.pdf,.png,.jpg,.jpeg,.webp,.doc,.docx,.xls,.xlsx,.txt,.csv';

/**
 * Project Documents (spec §55): the SOW, designs, test plans and sign-offs of every project the user can see,
 * filtered by project and type. Uploads go to the picked project, for those who may add to it.
 */
@Component({
  selector: 'gggs-project-documents-page',
  imports: [FileUpload, FormDialog],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['../billing/billing-3d.css', '../billing/billing-list.css', '../billing/billing-form.css'],
  styles: `
    .d-bar select { max-width: 14rem; }
    .d-no { color: var(--gggs-color-text-muted); font-variant-numeric: tabular-nums; }
    .d-link { border: 0; background: none; padding: 0; font: inherit; color: inherit; cursor: pointer; text-align: start; }
    .d-link:hover { color: var(--gggs-color-primary); text-decoration: underline; }
    .d-acts { display: flex; gap: 0.25rem; justify-content: flex-end; }
    .d-hint { font-size: 0.8125rem; color: var(--gggs-color-text-muted); }
  `,
  template: `
    <div class="s-head">
      <h1>Project Documents</h1>
      <div class="s-pills" role="group" aria-label="At a glance">
        <span class="s-pill"><b>{{ shown().length }}</b> {{ shown().length === 1 ? 'document' : 'documents' }}</span>
        <span class="s-pill s-pill--info"><b>{{ projectCount() }}</b> {{ projectCount() === 1 ? 'project' : 'projects' }}</span>
      </div>
    </div>

    <section class="s-card s-fill">
      <div class="s-bar d-bar">
        <label class="s-search">
          <i class="pi pi-search" aria-hidden="true"></i>
          <input type="search" placeholder="Search document, type or project" aria-label="Search" [value]="search()" (input)="search.set($any($event.target).value)" />
        </label>
        <select aria-label="Project" [value]="project()" (change)="pickProject($any($event.target).value)">
          <option value="">All projects</option>
          @for (option of projects(); track option.id) {
            <option [value]="option.id" [selected]="option.id === project()">{{ option.name }} · {{ option.clientName ?? 'Internal' }}</option>
          }
        </select>
        <select aria-label="Type" [value]="type()" (change)="type.set($any($event.target).value)">
          <option value="">All</option>
          @for (option of typeOptions(); track option.id) {
            <option [value]="option.id" [selected]="option.id === type()">{{ option.name }}</option>
          }
        </select>
        @if (search() || project() || type()) {
          <button type="button" class="btn btn--ghost btn--sm" (click)="clear()">Clear</button>
        }
        @if (canUpload()) {
          <button type="button" class="btn btn--primary btn--sm" (click)="openUpload()"><i class="pi pi-upload" aria-hidden="true"></i> Upload</button>
        } @else {
          <span class="d-hint">{{ project() ? '' : 'Pick a project to upload.' }}</span>
        }
      </div>

      <div class="s-scroll">
        @if (listError(); as e) {
          <p class="s-empty" role="alert">{{ e }}</p>
        } @else if (!loaded()) {
          <p class="s-empty">Loading…</p>
        } @else if (!shown().length) {
          <p class="s-empty">{{ documents().length ? 'No documents match.' : 'No documents yet. Keep the SOW, requirements, designs, test plans and sign-offs here.' }}</p>
        } @else {
          <table class="s-table">
            <thead>
              <tr>
                <th scope="col" class="r" style="width: 3rem">#</th>
                <th scope="col" style="width: 30%">Document</th>
                <th scope="col" class="h-md" style="width: 16%">Type</th>
                <th scope="col" style="width: 26%">Project</th>
                <th scope="col" class="r h-sm" style="width: 6%">Version</th>
                <th scope="col" class="h-lg" style="width: 11%">Updated</th>
                <th scope="col" style="width: 11rem"><span class="sr-only">Actions</span></th>
              </tr>
            </thead>
            <tbody>
              @for (document of shown(); track document.id; let index = $index) {
                <tr>
                  <td class="r d-no">{{ index + 1 }}</td>
                  <td><span class="s-two s-strong" [title]="document.title">{{ document.title }}</span></td>
                  <td class="h-md">{{ document.typeName }}</td>
                  <td>
                    @if (document.ownerId; as ownerId) {
                      <button type="button" class="d-link s-two" [title]="'Show only ' + (document.ownerName ?? 'this project')" (click)="pickProject(ownerId)">{{ document.ownerName ?? 'Project' }}</button>
                    }
                  </td>
                  <td class="r h-sm d-no">v{{ document.currentVersion }}</td>
                  <td class="h-lg">{{ day(document.modifiedDate ?? document.createdDate) }}</td>
                  <td>
                    <div class="d-acts">
                      <a class="btn btn--sm" [href]="contentUrl(document)" download><i class="pi pi-download" aria-hidden="true"></i> Download</a>
                      @if (canUpload() && document.ownerId === project()) {
                        <button type="button" class="btn btn--ghost btn--sm" (click)="openVersion(document)">New version</button>
                      }
                    </div>
                  </td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
      <div class="s-foot">
        <span>{{ shown().length }} of {{ documents().length }}</span>
        <span>Open a project's name to see only its documents.</span>
      </div>
    </section>

    <gggs-form-dialog [(visible)]="uploadOpen" [title]="'Upload to ' + projectName()" saveLabel="Upload" [busy]="busy()" [error]="error()" (save)="upload()">
      <div class="form-grid">
        <label class="field">
          <span class="field__label">Type *</span>
          <select [value]="uploadType()" (change)="onUploadType($any($event.target).value)">
            <option value="">Select</option>
            @for (option of typeOptions(); track option.id) {
              <option [value]="option.id" [selected]="option.id === uploadType()">{{ option.name }}</option>
            }
          </select>
        </label>
        <label class="field">
          <span class="field__label">Title *</span>
          <input type="text" maxlength="200" [value]="title()" (input)="title.set($any($event.target).value)" />
        </label>
        <div class="field form-grid__full">
          <span class="field__label">File * <span class="muted">PDF, image, Office document, text or CSV; up to 10 MB</span></span>
          <gggs-file-upload [accept]="accept" (fileSelected)="file.set($event)" />
        </div>
      </div>
    </gggs-form-dialog>

    <gggs-form-dialog [(visible)]="versionOpen" [title]="'New version of ' + (target()?.title ?? '')" saveLabel="Upload" [busy]="busy()" [error]="error()" (save)="addVersion()">
      <div class="stack">
        <gggs-file-upload [accept]="accept" (fileSelected)="file.set($event)" />
        <label class="field">
          <span class="field__label">What changed</span>
          <input type="text" maxlength="500" [value]="note()" (input)="note.set($any($event.target).value)" />
        </label>
      </div>
    </gggs-form-dialog>
  `,
})
export class ProjectDocumentsPage {
  private readonly documentsApi = inject(DocumentsApi);
  private readonly projectsApi = inject(ProjectsApi);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  protected readonly day = day;
  protected readonly accept = ACCEPT;

  protected readonly documents = signal<readonly DocumentItem[]>([]);
  protected readonly projects = signal<readonly ProjectItem[]>([]);
  protected readonly types = signal<readonly DocumentTypeItem[]>([]);
  protected readonly loaded = signal(false);
  protected readonly listError = signal<string | null>(null);
  protected readonly search = signal('');
  protected readonly project = signal(this.route.snapshot.queryParamMap.get('project') ?? '');
  protected readonly type = signal('');
  /** Whether the picked project takes new documents from this user. */
  protected readonly canUpload = signal(false);

  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly uploadOpen = signal(false);
  protected readonly versionOpen = signal(false);
  protected readonly uploadType = signal('');
  protected readonly title = signal('');
  protected readonly note = signal('');
  protected readonly file = signal<File | null>(null);
  protected readonly target = signal<DocumentItem | null>(null);

  protected readonly typeOptions = computed(() => this.types().filter((option) => OFFERED.includes(option.category)));
  protected readonly projectName = computed(() => this.projects().find((option) => option.id === this.project())?.name ?? 'the project');
  protected readonly shown = computed(() => {
    const term = this.search().trim().toLowerCase();
    return this.documents().filter(
      (document) =>
        (!this.project() || document.ownerId === this.project()) &&
        (!this.type() || document.documentTypeId === this.type()) &&
        (!term || `${document.title} ${document.typeName} ${document.ownerName ?? ''}`.toLowerCase().includes(term)),
    );
  });
  protected readonly projectCount = computed(() => new Set(this.shown().map((document) => document.ownerId)).size);

  constructor() {
    void this.load();
    if (this.project()) {
      void this.checkUpload(this.project());
    }
  }

  protected pickProject(id: string): void {
    this.project.set(id);
    this.canUpload.set(false);
    if (id) {
      void this.checkUpload(id);
    }
    void this.router.navigate([], { relativeTo: this.route, queryParams: { project: id || null }, replaceUrl: true });
  }

  protected clear(): void {
    this.search.set('');
    this.type.set('');
    this.pickProject('');
  }

  protected contentUrl(document: DocumentItem): string {
    return documentContentUrl(document.id, document.currentVersion);
  }

  protected openUpload(): void {
    this.uploadType.set(this.type());
    this.title.set('');
    this.file.set(null);
    this.error.set(null);
    this.uploadOpen.set(true);
  }

  protected onUploadType(id: string): void {
    this.uploadType.set(id);
    const chosen = this.types().find((option) => option.id === id);
    if (chosen && !this.title()) {
      this.title.set(chosen.name);
    }
  }

  protected openVersion(document: DocumentItem): void {
    this.target.set(document);
    this.file.set(null);
    this.note.set('');
    this.error.set(null);
    this.versionOpen.set(true);
  }

  protected async upload(): Promise<void> {
    const file = this.file();
    if (!this.project() || !this.uploadType() || !this.title().trim() || !file) {
      this.error.set('Choose a type, give it a title and pick a file.');
      return;
    }

    await this.run(async () => {
      await this.documentsApi.upload({ ownerType: 'Project', ownerId: this.project(), documentTypeId: this.uploadType(), title: this.title().trim(), file });
      this.uploadOpen.set(false);
    });
  }

  protected async addVersion(): Promise<void> {
    const file = this.file();
    const target = this.target();
    if (!file || !target) {
      this.error.set('Pick the new file.');
      return;
    }

    await this.run(async () => {
      await this.documentsApi.addVersion(target.id, file, this.note().trim() || null);
      this.versionOpen.set(false);
    });
  }

  private async run(action: () => Promise<void>): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await action();
      await this.load();
    } catch (error) {
      this.error.set(message(error, 'That did not work. Try again.'));
    } finally {
      this.busy.set(false);
    }
  }

  private async checkUpload(projectId: string): Promise<void> {
    try {
      const detail = await this.projectsApi.get(projectId);
      if (this.project() === projectId) {
        this.canUpload.set(detail.can.manage || detail.can.manageTasks);
      }
    } catch {
      this.canUpload.set(false);
    }
  }

  private async load(): Promise<void> {
    this.listError.set(null);
    try {
      const [documents, projects, types] = await Promise.all([
        this.documentsApi.list({ ownerType: 'Project', pageSize: 200 }),
        this.projects().length ? Promise.resolve(null) : this.projectsApi.list({ pageSize: 200, includeClosed: true }),
        this.types().length ? Promise.resolve(null) : this.documentsApi.types(),
      ]);
      this.documents.set(documents.items);
      if (projects) {
        this.projects.set([...projects.items].sort((first, second) => first.name.localeCompare(second.name)));
      }
      if (types) {
        this.types.set(types);
      }
    } catch (error) {
      this.listError.set(message(error, 'Documents could not be loaded.'));
    } finally {
      this.loaded.set(true);
    }
  }
}
