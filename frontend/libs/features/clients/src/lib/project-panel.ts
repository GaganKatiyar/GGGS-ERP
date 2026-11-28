import { ChangeDetectionStrategy, Component, computed, effect, inject, input, model, output, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ProjectsApi, addDaysIso, isoToday } from '@gggs/shared/delivery';
import { EmployeeSelect } from '@gggs/shared/employee-reference';
import { LookupMultiSelect, LookupSelect, MasterDataApi } from '@gggs/shared/master-data';
import type { ClientItem, LookupValue, OrgUnit, ProjectBillingType, ProjectDetail, ProjectInput, ProjectItem, ProjectStatus, ProjectType } from '@gggs/shared/models';
import { BILLING_MODEL_LABELS, LOOKUP_LISTS } from '@gggs/shared/models';
import { OrgSelect } from '@gggs/shared/org-reference';
import { SidePanel } from '@gggs/shared/ui';
import { message } from './customer-shared';

let nextPanel = 0;

/** The project type the rest of the app works from, read off how the project is priced. */
const TYPE_FOR: Readonly<Partial<Record<ProjectBillingType, ProjectType>>> = {
  FixedPrice: 'FixedPrice',
  TimeAndMaterial: 'TimeAndMaterial',
  Retainer: 'Retainer',
  NonBillable: 'Internal',
  ManagedService: 'ManagedService',
};

const LABELS: Readonly<Record<string, string>> = {
  clientId: 'Customer', name: 'Project name', businessUnitId: 'Division', departmentId: 'Department', startDate: 'Scheduled start',
  endDate: 'Scheduled end', category: 'Category', billingType: 'Pricing type', deliveryManager: 'Delivery manager', offerings: 'Offering',
};

/** Add or edit a customer's project: basics, classification, category and pricing, and who reports on it. */
@Component({
  selector: 'gggs-project-panel',
  imports: [ReactiveFormsModule, SidePanel, LookupSelect, LookupMultiSelect, EmployeeSelect, OrgSelect],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrls: ['./customer-form.css'],
  template: `
    <gggs-side-panel [(visible)]="visible" [wide]="true" [title]="project()?.name ?? 'Add project'" [subtitle]="project() ? project()!.code + ' · ' + (project()!.clientName ?? '') : 'Projects · the code is given when you save'" saveLabel="Save project" [busy]="busy()" [error]="error()" (save)="save()">
      <nav class="cf-steps" aria-label="Form sections">
        @for (step of steps; track step.id) {
          <button type="button" (click)="jump(step.id)">{{ step.label }}</button>
        }
      </nav>
      <div [formGroup]="form" style="display: grid; gap: 0.85rem">
        <section class="cf-card" [id]="sectionId('basics')">
          <div class="cf-card__h"><h3>Basics</h3></div>
          <div class="cf-grid">
            <label class="field cf-span">
              <span class="field__label">Customer <b class="cf-req">*</b></span>
              <select formControlName="clientId">
                <option [ngValue]="null">Select</option>
                @for (customer of customers(); track customer.id) {
                  <option [ngValue]="customer.id">{{ customer.name }}</option>
                }
              </select>
            </label>
            <label class="field cf-span"><span class="field__label">Project name <b class="cf-req">*</b></span><input type="text" formControlName="name" maxlength="200" /></label>
            <div class="field"><span class="field__label">Division <b class="cf-req">*</b></span><gggs-org-select kind="business-units" formControlName="businessUnitId" ariaLabel="Division" placeholder="Select" /></div>
            <div class="field"><span class="field__label">Department <b class="cf-req">*</b></span><gggs-org-select kind="departments" formControlName="departmentId" ariaLabel="Department" placeholder="Select" [where]="inDivision()" /><span class="field__hint">Follows the division.</span></div>
            <label class="field"><span class="field__label">Scheduled start <b class="cf-req">*</b></span><input type="date" formControlName="startDate" /></label>
            <label class="field"><span class="field__label">Scheduled end <b class="cf-req">*</b></span><input type="date" formControlName="endDate" /></label>
            @if (project()) {
              <label class="field">
                <span class="field__label">Status</span>
                <select formControlName="status"><option value="Active">Active</option><option value="OnHold">On hold</option><option value="Completed">Completed</option><option value="Cancelled">Cancelled</option></select>
              </label>
            }
          </div>
        </section>

        <section class="cf-card" [id]="sectionId('class')">
          <div class="cf-card__h"><h3>Classification</h3></div>
          <div class="cf-grid">
            <div class="field"><span class="field__label">Technology stack</span><gggs-lookup-multi-select [list]="lists.techStack" formControlName="techStacks" placeholder="Select technology stack" ariaLabel="Technology stack" /></div>
            <div class="field">
              <span class="field__label">Sub technology stack</span>
              <gggs-lookup-multi-select [list]="lists.subTechStack" [parents]="techStacks()" formControlName="subTechStacks" placeholder="Select sub technology stack" ariaLabel="Sub technology stack" emptyText="Pick a technology stack first, or add sub stacks under it in Lists." />
              <span class="field__hint">Shows the options for the stacks you picked.</span>
            </div>
            <div class="field"><span class="field__label">Offering <b class="cf-req">*</b></span><gggs-lookup-multi-select [list]="lists.projectOffering" formControlName="offerings" placeholder="Select offering" ariaLabel="Offering" /></div>
            <div class="field"><span class="field__label">Project type</span><gggs-lookup-select [list]="lists.projectServiceType" formControlName="serviceType" ariaLabel="Project type" placeholder="Select" /></div>
            <div class="field"><span class="field__label">Product / service alignment</span><gggs-lookup-multi-select [list]="lists.productAlignment" formControlName="alignments" placeholder="Select product or service" ariaLabel="Product or service alignment" /></div>
          </div>
        </section>

        <section class="cf-card" [id]="sectionId('cat')">
          <div class="cf-card__h"><h3>Category &amp; pricing</h3></div>
          <div class="field">
            <span class="field__label">Category <b class="cf-req">*</b></span>
            <div class="cf-pills" role="radiogroup" aria-label="Category">
              @for (category of categories(); track category.code) {
                <label><input type="radio" formControlName="category" [value]="category.code" /><span>{{ category.label }}</span></label>
              }
            </div>
          </div>
          <div class="cf-grid">
            <label class="field">
              <span class="field__label">Pricing type <b class="cf-req">*</b></span>
              <select formControlName="billingType">
                @for (option of pricing; track option.value) {
                  <option [value]="option.value">{{ option.label }}</option>
                }
              </select>
            </label>
          </div>
        </section>

        <section class="cf-card" [id]="sectionId('team')">
          <div class="cf-card__h"><h3>Reporting</h3></div>
          <div class="cf-grid">
            <div class="field"><span class="field__label">Program manager</span><gggs-employee-select formControlName="programManager" ariaLabel="Program manager" /></div>
            <div class="field"><span class="field__label">Delivery manager <b class="cf-req">*</b></span><gggs-employee-select formControlName="deliveryManager" ariaLabel="Delivery manager" /></div>
            <div class="field"><span class="field__label">Onsite delivery manager</span><gggs-employee-select formControlName="onsiteManager" ariaLabel="Onsite delivery manager" /></div>
            <div class="field"><span class="field__label">Project lead</span><gggs-employee-select formControlName="projectLead" ariaLabel="Project lead" /></div>
          </div>
        </section>
      </div>
    </gggs-side-panel>
  `,
})
export class ProjectPanel {
  private readonly api = inject(ProjectsApi);
  private readonly masterData = inject(MasterDataApi);

  readonly visible = model(false);
  /** The project to edit; null to add one. */
  readonly project = input<ProjectItem | null>(null);
  /** Customers that can take a new project. */
  readonly customers = input<readonly ClientItem[]>([]);
  readonly saved = output<ProjectDetail>();

  protected readonly lists = LOOKUP_LISTS;
  protected readonly uid = nextPanel++;
  protected readonly steps = [
    { id: 'basics', label: 'Basics' },
    { id: 'class', label: 'Classification' },
    { id: 'cat', label: 'Category & pricing' },
    { id: 'team', label: 'Reporting' },
  ];
  protected readonly pricing = (Object.keys(BILLING_MODEL_LABELS) as ProjectBillingType[]).map((value) => ({ value, label: BILLING_MODEL_LABELS[value] }));

  protected readonly form = new FormGroup({
    clientId: new FormControl<string | null>(null, Validators.required),
    name: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(200)] }),
    businessUnitId: new FormControl<string | null>(null, Validators.required),
    departmentId: new FormControl<string | null>(null, Validators.required),
    startDate: new FormControl('', { nonNullable: true, validators: Validators.required }),
    endDate: new FormControl('', { nonNullable: true, validators: Validators.required }),
    status: new FormControl<ProjectStatus>('Active', { nonNullable: true }),
    techStacks: new FormControl<readonly string[]>([], { nonNullable: true }),
    subTechStacks: new FormControl<readonly string[]>([], { nonNullable: true }),
    offerings: new FormControl<readonly string[]>([], { nonNullable: true, validators: Validators.required }),
    serviceType: new FormControl<string | null>(null),
    alignments: new FormControl<readonly string[]>([], { nonNullable: true }),
    category: new FormControl<string | null>(null, Validators.required),
    billingType: new FormControl<ProjectBillingType>('TimeAndMaterial', { nonNullable: true }),
    programManager: new FormControl<string | null>(null),
    deliveryManager: new FormControl<string | null>(null, Validators.required),
    onsiteManager: new FormControl<string | null>(null),
    projectLead: new FormControl<string | null>(null),
  });

  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly categories = signal<readonly LookupValue[]>([]);
  protected readonly techStacks = toSignal(this.form.controls.techStacks.valueChanges, { initialValue: [] as readonly string[] });
  private readonly division = toSignal(this.form.controls.businessUnitId.valueChanges, { initialValue: null });
  protected readonly inDivision = computed(() => {
    const division = this.division();
    return division ? (row: OrgUnit) => !row['businessUnitId'] || row['businessUnitId'] === division : null;
  });

  constructor() {
    void this.masterData.values(LOOKUP_LISTS.projectCategory).then((rows) => this.categories.set(rows), () => undefined);
    effect(() => {
      if (this.visible()) {
        this.open(this.project());
      }
    });
  }

  protected sectionId(id: string): string {
    return `pj-${this.uid}-${id}`;
  }

  protected jump(id: string): void {
    document.getElementById(this.sectionId(id))?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  private open(project: ProjectItem | null): void {
    this.error.set(null);
    this.form.reset({
      clientId: project?.clientId ?? null,
      name: project?.name ?? '',
      businessUnitId: project?.businessUnitId ?? null,
      departmentId: project?.departmentId ?? null,
      startDate: project?.startDate ?? isoToday(),
      endDate: project?.endDate ?? addDaysIso(isoToday(), 90),
      status: project?.status ?? 'Active',
      techStacks: project?.techStackCodes ?? [],
      subTechStacks: project?.subTechStackCodes ?? [],
      offerings: project?.offeringCodes ?? [],
      serviceType: project?.serviceTypeCode ?? null,
      alignments: project?.alignmentCodes ?? [],
      category: project?.category ?? null,
      billingType: project?.billingType ?? 'TimeAndMaterial',
      programManager: project?.programManagerEmployeeId ?? null,
      deliveryManager: project?.deliveryManagerEmployeeId ?? null,
      onsiteManager: project?.onsiteManagerEmployeeId ?? null,
      projectLead: project?.projectLeadEmployeeId ?? null,
    });
  }

  protected async save(): Promise<void> {
    this.form.markAllAsTouched();
    const value = this.form.getRawValue();
    const missing = Object.entries(this.form.controls)
      .filter(([, control]) => control.invalid)
      .map(([key]) => LABELS[key] ?? key);
    if (value.offerings.length === 0 && !missing.includes('Offering')) {
      missing.push('Offering');
    }

    if (missing.length) {
      this.error.set(`Fill in: ${missing.join(', ')}.`);
      return;
    }

    if (value.endDate < value.startDate) {
      this.error.set('The end date is before the start date.');
      return;
    }

    const existing = this.project();
    const customer = this.customers().find((row) => row.id === value.clientId);
    const body: ProjectInput = {
      code: existing?.code ?? '',
      name: value.name.trim(),
      type: existing?.type ?? TYPE_FOR[value.billingType] ?? 'Implementation',
      category: value.category,
      clientId: value.clientId,
      contractId: existing?.contractId ?? null,
      businessUnitId: value.businessUnitId,
      departmentId: value.departmentId,
      projectManagerEmployeeId: existing?.projectManagerEmployeeId ?? null,
      deliveryManagerEmployeeId: value.deliveryManager,
      accountManagerEmployeeId: existing?.accountManagerEmployeeId ?? null,
      startDate: value.startDate,
      endDate: value.endDate,
      plannedEndDate: existing?.plannedEndDate ?? null,
      priority: existing?.priority ?? 'Medium',
      billingType: value.billingType,
      currency: existing?.currency ?? customer?.currency ?? 'INR',
      budget: existing?.budget ?? null,
      revenueTarget: existing?.revenueTarget ?? null,
      costBudget: existing?.costBudget ?? null,
      description: existing?.description ?? null,
      locationId: existing?.locationId ?? null,
      workModeCode: existing?.workModeCode ?? null,
      confidentiality: existing?.confidentiality ?? 'Internal',
      methodology: existing?.methodology ?? 'Agile',
      classification: {
        techStackCodes: value.techStacks,
        subTechStackCodes: value.subTechStacks,
        offeringCodes: value.offerings,
        serviceTypeCode: value.serviceType,
        alignmentCodes: value.alignments,
        programManagerEmployeeId: value.programManager,
        onsiteManagerEmployeeId: value.onsiteManager,
        projectLeadEmployeeId: value.projectLead,
      },
    };

    this.busy.set(true);
    this.error.set(null);
    try {
      let detail = await this.api.save(existing?.id ?? null, body);
      if (existing && value.status !== existing.status) {
        detail = await this.api.setStatus(existing.id, value.status, null);
      }

      this.visible.set(false);
      this.saved.emit(detail);
    } catch (error) {
      this.error.set(message(error, 'The project could not be saved.'));
    } finally {
      this.busy.set(false);
    }
  }
}
