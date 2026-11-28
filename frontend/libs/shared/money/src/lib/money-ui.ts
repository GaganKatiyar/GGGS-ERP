import { DatePipe, DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, Pipe, type PipeTransform, computed, effect, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import type { EmployeeSalaryView, EnrollmentItem, LoanItem, PayslipDocument, PayslipItem, PayslipLine, PayslipTaxDetails, TotalRewards } from '@gggs/shared/models';
import { humanize } from '@gggs/shared/models';
import { EmptyState, KpiCard, StatusBadge } from '@gggs/shared/ui';
import { BenefitsApi, CompensationApi, LoansApi, PayrollApi } from './money-apis';

const formatters = new Map<string, Intl.NumberFormat>();

/** Formats money the Indian way (lakh grouping), in the given currency, whole units unless asked otherwise. */
export function formatMoney(value: number | null | undefined, currency = 'INR', digits = 0): string {
  if (value === null || value === undefined) {
    return '—';
  }

  const key = `${currency}:${digits}`;
  let formatter = formatters.get(key);
  if (!formatter) {
    formatter = new Intl.NumberFormat('en-IN', { style: 'currency', currency, minimumFractionDigits: digits, maximumFractionDigits: digits });
    formatters.set(key, formatter);
  }

  return formatter.format(value);
}

@Pipe({ name: 'gggsMoney' })
export class MoneyPipe implements PipeTransform {
  transform(value: number | null | undefined, currency = 'INR', digits = 0): string {
    return formatMoney(value, currency, digits);
  }
}

const message = (error: unknown, fallback: string) => (error instanceof Error && error.message ? error.message : fallback);

const slipAmounts = new Intl.NumberFormat('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

/** An amount as the printed payslip shows it: lakh grouping, two decimals, no currency sign; blank for nothing. */
export function slipAmount(value: number | null | undefined, blankZero = false): string {
  return value === null || value === undefined || (blankZero && value === 0) ? '' : slipAmounts.format(value);
}

/** Earnings and deductions side by side, one row per line of the longer list. */
export function pairLines(
  earnings: readonly PayslipLine[],
  deductions: readonly PayslipLine[],
): readonly { readonly earning?: PayslipLine; readonly deduction?: PayslipLine }[] {
  return Array.from({ length: Math.max(earnings.length, deductions.length) }, (_, index) => ({ earning: earnings[index], deduction: deductions[index] }));
}

/**
 * A published payslip, laid out to read and to print (spec §21) in the classic salary-slip format:
 * employer and month at the top, the employee's facts, earnings beside deductions, net pay in
 * words, and - when the month had a tax projection - the TDS working with tax paid month by month.
 * It is a sheet of paper, so it stays white in dark mode, and printing puts only the sheet on paper.
 */
@Component({
  selector: 'gggs-payslip-document',
  imports: [DatePipe, DecimalPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (document(); as d) {
      <div class="ps-scroll">
        <article class="ps" [attr.aria-label]="'Salary slip for ' + d.periodLabel">
          <header class="ps__head">
            <h2 class="ps__employer">{{ d.employerName }}</h2>
            @if (d.employerAddress) {
              <p class="ps__address">{{ d.employerAddress }}</p>
            }
            <p class="ps__month">Salary Slip for the month of {{ d.period | date: 'MMM/y' }}</p>
          </header>

          <div class="ps__facts">
            <dl>
              <dt>Employee code</dt><dd>{{ d.employee.code }}</dd>
              <dt>Pay days</dt><dd>{{ d.paidDays | number: '1.0-1' }}</dd>
              <dt>Designation</dt><dd>{{ d.employee.designation ?? '—' }}</dd>
              <dt>Department</dt><dd>{{ d.employee.department ?? '—' }}</dd>
              <dt>PAN</dt><dd>{{ d.employee.pan ?? '—' }}</dd>
              <dt>UAN</dt><dd>{{ d.employee.uan ?? '—' }}</dd>
            </dl>
            <dl>
              <dt>Employee name</dt><dd>{{ d.employee.name }}</dd>
              <dt>DOJ</dt><dd>{{ d.employee.joiningDate ? (d.employee.joiningDate | date: 'dd/MM/y') : '—' }}</dd>
              <dt>Bank</dt><dd>{{ d.employee.bankName ?? '—' }}</dd>
              <dt>A/c No</dt><dd>{{ d.employee.bankAccount ?? '—' }}</dd>
              @if (d.employee.bankAccount) {
                <dt>Mode of pay</dt><dd>Bank transfer</dd>
              }
              <dt>LOP days</dt><dd>{{ d.lopDays | number: '1.0-1' }}</dd>
            </dl>
          </div>

          <table class="ps__pay">
            <colgroup><col class="ps__col-name" /><col /><col class="ps__col-name" /><col /></colgroup>
            <thead>
              <tr><th scope="col">Earnings</th><th scope="col">Amount</th><th scope="col">Deductions</th><th scope="col">Amount</th></tr>
            </thead>
            <tbody>
              @for (row of rows(); track $index) {
                <tr>
                  <td>{{ row.earning?.name }}@if (row.earning?.note) {<span class="ps__note"> ({{ row.earning?.note }})</span>}</td>
                  <td class="ps__num">{{ amount(row.earning?.amount) }}</td>
                  <td>{{ row.deduction?.name }}</td>
                  <td class="ps__num">{{ amount(row.deduction?.amount) }}</td>
                </tr>
              }
              <tr class="ps__filler" aria-hidden="true"><td></td><td></td><td></td><td></td></tr>
            </tbody>
            <tfoot>
              <tr>
                <th scope="row">Total</th>
                <td class="ps__num">{{ amount(totalEarnings()) }}</td>
                <th scope="row">Total</th>
                <td class="ps__num">{{ amount(d.totalDeductions) }}</td>
              </tr>
            </tfoot>
          </table>
          <div class="ps__net">
            <p><span class="ps__net-label">Net Pay</span>{{ amount(d.net) }}</p>
            <p><span class="ps__net-label">In Words</span>{{ d.netInWords }}</p>
            @if (d.employerContributions.length) {
              <p class="ps__note">
                Paid by the employer on top:
                @for (line of d.employerContributions; track line.code; let last = $last) {
                  {{ line.name }} {{ amount(line.amount) }}{{ last ? '' : ' · ' }}
                }
              </p>
            }
          </div>

          @if (taxDetails(); as t) {
            <section class="ps__tds" aria-label="TDS details">
              <div class="ps__band">
                <span>{{ t.regime }} Tax Regime Opted</span>
                <span>TDS Details</span>
                <span>PAN : {{ d.employee.pan ?? '—' }}</span>
              </div>
              <div class="ps__tds-grid">
                <div>
                  <table class="ps__grid">
                    <thead><tr><th scope="col">Description</th><th scope="col">Gross</th><th scope="col">Exempt</th><th scope="col">Taxable</th></tr></thead>
                    <tbody>
                      @for (head of t.heads; track head.name) {
                        <tr>
                          <td>{{ head.name }}</td>
                          <td class="ps__num">{{ amount(head.gross, true) }}</td>
                          <td class="ps__num">{{ amount(head.exempt, true) }}</td>
                          <td class="ps__num">{{ amount(head.taxable, true) }}</td>
                        </tr>
                      }
                    </tbody>
                  </table>
                  <table class="ps__grid ps__gap">
                    <thead><tr><th scope="col" colspan="2">Deduction Under Chapter VI-A</th></tr></thead>
                    <tbody>
                      @for (claim of t.sections; track claim.section) {
                        <tr><td>Section {{ claim.section }}</td><td class="ps__num">{{ amount(claim.allowed) }}</td></tr>
                      } @empty {
                        @if (!t.chapterVIA) {
                          <tr><td class="ps__note" colspan="2">None</td></tr>
                        }
                      }
                      @if (t.sections.length > 1 || (!t.sections.length && t.chapterVIA)) {
                        <tr><th scope="row">Total</th><td class="ps__num">{{ amount(t.chapterVIA) }}</td></tr>
                      }
                    </tbody>
                  </table>
                </div>
                <div>
                  <table class="ps__grid">
                    <thead><tr><th scope="col" colspan="2">Income Tax Deduction</th></tr></thead>
                    <tbody>
                      <tr><td>Gross Salary</td><td class="ps__num">{{ amount(t.grossSalary, true) }}</td></tr>
                      <tr><td>Profession Tax</td><td class="ps__num">{{ amount(t.professionalTax, true) }}</td></tr>
                      <tr><td>Other Ded. &amp; Standard Ded.</td><td class="ps__num">{{ amount(t.standardDeduction, true) }}</td></tr>
                      <tr><td>Income from Other Source</td><td class="ps__num">{{ amount(t.otherIncome, true) }}</td></tr>
                      <tr><td>Total VI-A deduction</td><td class="ps__num">{{ amount(t.chapterVIA, true) }}</td></tr>
                      <tr><td>Taxable Income</td><td class="ps__num">{{ amount(t.taxableIncome) }}</td></tr>
                      @if (t.rebate) {
                        <tr><td>Rebate u/s 87A</td><td class="ps__num">{{ amount(t.rebate) }}</td></tr>
                      }
                      <tr><td>Total Tax</td><td class="ps__num">{{ amount(t.totalTax) }}</td></tr>
                      <tr><td>Surcharge + Education Cess</td><td class="ps__num">{{ amount(t.surchargeAndCess, true) }}</td></tr>
                      <tr><td>Tax Deducted (Prev. Emplr + Other)</td><td class="ps__num">{{ amount(t.previousEmployerTds, true) }}</td></tr>
                      <tr><td>Tax Deducted Till Date</td><td class="ps__num">{{ amount(t.deductedTillDate) }}</td></tr>
                      <tr><td>Tax to be Deducted</td><td class="ps__num">{{ amount(t.toBeDeducted) }}</td></tr>
                      <tr><td>Monthly Projected Tax</td><td class="ps__num">{{ amount(t.monthlyProjected) }}</td></tr>
                    </tbody>
                  </table>
                  <table class="ps__grid ps__gap ps__months">
                    <thead><tr><th scope="col" colspan="6">Tax Paid Details</th></tr></thead>
                    <tbody>
                      @for (half of halves(); track $index) {
                        <tr>
                          @for (month of half; track month.period) {
                            <th scope="col">{{ month.label }}</th>
                          }
                        </tr>
                        <tr>
                          @for (month of half; track month.period) {
                            <td>{{ amount(month.tds) }}</td>
                          }
                        </tr>
                      }
                    </tbody>
                  </table>
                </div>
              </div>
            </section>
          }

          <p class="ps__foot">This is a computer generated payslip and does not require signature.</p>
        </article>
      </div>
    }
  `,
  styleUrl: './money-ui.css',
})
export class PayslipDocumentView {
  readonly document = input<PayslipDocument | null>(null);
  readonly taxDetails = input<PayslipTaxDetails | null | undefined>(null);

  protected readonly amount = slipAmount;

  protected readonly rows = computed(() => {
    const d = this.document();
    return d ? pairLines([...d.earnings, ...d.reimbursements], d.deductions) : [];
  });

  /** Earnings plus reimbursements: everything paid, which less deductions is the net. */
  protected readonly totalEarnings = computed(() => {
    const d = this.document();
    return d ? d.gross + d.reimbursements.reduce((sum, line) => sum + line.amount, 0) : 0;
  });

  /** April to September, then October to March, as the tax-paid grid prints them. */
  protected readonly halves = computed(() => {
    const months = this.taxDetails()?.months ?? [];
    return [months.slice(0, 6), months.slice(6, 12)];
  });
}

/** Employee 360 payroll tab: the salary in force, laid out, its history, gratuity earned, and payslips. */
@Component({
  selector: 'gggs-employee-payroll',
  imports: [DatePipe, DecimalPipe, RouterLink, MoneyPipe, KpiCard, EmptyState],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (salary(); as s) {
      @if (s.current; as current) {
        <div class="stack">
          <div class="money-kpis">
            <gggs-kpi-card label="Annual CTC" [value]="current.annualCtc | gggsMoney: current.currency" [hint]="current.structureName" />
            <gggs-kpi-card label="Monthly gross" [value]="s.breakdown?.monthlyGross ?? 0 | gggsMoney" />
            <gggs-kpi-card label="Take-home (estimate)" [value]="s.breakdown?.monthlyTakeHome ?? 0 | gggsMoney" />
            @if (s.gratuity; as gratuity) {
              <gggs-kpi-card label="Gratuity earned" [value]="gratuity.amount | gggsMoney" [hint]="(gratuity.yearsOfService | number: '1.0-1') + ' yrs' + (gratuity.eligible ? '' : ' · from 5 yrs')" />
            }
          </div>
          <table class="table money-table">
            <thead><tr><th scope="col">Component</th><th scope="col" class="money-num">Monthly</th><th scope="col" class="money-num">Annual</th></tr></thead>
            <tbody>
              @for (line of s.breakdown?.lines ?? []; track line.code) {
                <tr [class.muted]="line.kind !== 'Earning'"><td>{{ line.name }}</td><td class="money-num">{{ line.monthly | gggsMoney }}</td><td class="money-num">{{ line.annual | gggsMoney }}</td></tr>
              }
            </tbody>
          </table>
          <h3 class="money-heading">Salary history</h3>
          @for (row of s.history; track row.id) {
            <div class="money-row">
              <strong>{{ row.annualCtc | gggsMoney: row.currency }}</strong>
              <span>{{ humanize(row.reason) }}{{ row.changePercent !== undefined ? ' · ' + (row.changePercent > 0 ? '+' : '') + row.changePercent + '%' : '' }}</span>
              <span class="muted">{{ row.effectiveFrom | date: 'd MMM y' }} – {{ row.effectiveTo ? (row.effectiveTo | date: 'd MMM y') : 'now' }}</span>
              <span class="muted">{{ row.structureName }} · {{ row.source }}</span>
            </div>
          }
          <h3 class="money-heading">Payslips</h3>
          @for (payslip of payslips(); track payslip.id) {
            <a class="money-row" [routerLink]="['/payroll/payslips', payslip.id]">
              <strong>{{ payslip.periodLabel }}</strong>
              <span>Net {{ payslip.net | gggsMoney: payslip.currency }}</span>
              <span class="muted">Gross {{ payslip.gross | gggsMoney: payslip.currency }}</span>
              <span class="muted">Paid {{ payslip.payDate | date: 'd MMM y' }}</span>
            </a>
          } @empty {
            <p class="muted">No payslips yet.</p>
          }
        </div>
      } @else {
        <gggs-empty-state icon="pi pi-wallet" title="No salary assigned" description="Assign a salary in Finance & Accounts > Salaries before the first payroll." />
      }
    }
    @if (error()) {
      <p class="alert alert--danger" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i><span>{{ error() }}</span></p>
    }
  `,
  styleUrl: './money-ui.css',
})
export class EmployeePayroll {
  private readonly api = inject(PayrollApi);

  readonly employeeId = input.required<string>();

  protected readonly humanize = humanize;
  protected readonly salary = signal<EmployeeSalaryView | null>(null);
  protected readonly payslips = signal<readonly PayslipItem[]>([]);
  protected readonly error = signal<string | null>(null);

  constructor() {
    effect(() => {
      const id = this.employeeId();
      Promise.all([this.api.salary(id), this.api.employeePayslips(id)]).then(
        ([salary, payslips]) => {
          this.salary.set(salary);
          this.payslips.set(payslips);
        },
        (error: unknown) => this.error.set(message(error, 'Payroll could not be loaded.')),
      );
    });
  }
}

/** Total rewards (spec §23): salary, band position, variable pay, benefits and equity - for Employee 360 and for oneself. */
@Component({
  selector: 'gggs-total-rewards',
  imports: [DatePipe, DecimalPipe, MoneyPipe, KpiCard, StatusBadge],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (rewards(); as r) {
      <div class="stack">
        <div class="money-kpis">
          <gggs-kpi-card label="Total annual rewards" [value]="r.totalAnnualRewards | gggsMoney: r.currency" icon="pi pi-gift" />
          <gggs-kpi-card label="Annual CTC" [value]="r.annualCtc | gggsMoney: r.currency" />
          <gggs-kpi-card label="Variable pay (12 months)" [value]="r.variablePayLast12Months | gggsMoney: r.currency" />
          <gggs-kpi-card label="Benefits paid by employer" [value]="r.benefitsEmployerAnnual | gggsMoney: r.currency" hint="a year" />
          @if (r.grants.length) {
            <gggs-kpi-card label="Vested equity value" [value]="r.equityVestedValue | gggsMoney: r.currency" />
          }
        </div>

        @if (r.band; as band) {
          <section class="stack">
            <h3 class="money-heading">Band position{{ band.levelName ? ' · ' + band.levelName : '' }}</h3>
            <div class="band" [attr.aria-label]="'Compa-ratio ' + band.compaRatio">
              <div class="band__track">
                <span class="band__marker" [style.left.%]="clamp(band.penetration)"></span>
                <span class="band__mid"></span>
              </div>
              <div class="band__labels muted">
                <span>{{ band.minimum | gggsMoney: r.currency }}</span>
                <span>{{ band.midpoint | gggsMoney: r.currency }}</span>
                <span>{{ band.maximum | gggsMoney: r.currency }}</span>
              </div>
            </div>
            <p>Compa-ratio <strong>{{ band.compaRatio | number: '1.2-2' }}</strong> · {{ band.position === 'Within' ? 'within the band' : band.position === 'Below' ? 'below the band minimum' : 'above the band maximum' }}</p>
          </section>
        }

        @if (r.salaryLines.length) {
          <table class="table money-table">
            <thead><tr><th scope="col">Salary component</th><th scope="col" class="money-num">Monthly</th><th scope="col" class="money-num">Annual</th></tr></thead>
            <tbody>
              @for (line of r.salaryLines; track line.code) {
                <tr><td>{{ line.name }}</td><td class="money-num">{{ line.monthly | gggsMoney: r.currency }}</td><td class="money-num">{{ line.annual | gggsMoney: r.currency }}</td></tr>
              }
            </tbody>
          </table>
        }

        @if (r.revisions.length) {
          <h3 class="money-heading">Revisions</h3>
          @for (revision of r.revisions; track revision.id) {
            <div class="money-row">
              <strong>{{ revision.proposedCtc | gggsMoney: revision.currency }}</strong>
              <span>{{ humanize(revision.type) }} · {{ revision.increasePercent > 0 ? '+' : '' }}{{ revision.increasePercent }}%</span>
              <span class="muted">from {{ revision.effectiveDate | date: 'd MMM y' }}</span>
              <span class="muted">{{ revision.newDesignation ?? '' }}</span>
            </div>
          }
        }

        @if (r.awards.length) {
          <h3 class="money-heading">Variable pay</h3>
          @for (award of r.awards; track award.id) {
            <div class="money-row">
              <strong>{{ award.amount | gggsMoney: award.currency }}</strong>
              <span>{{ humanize(award.type) }}</span>
              <span class="muted">{{ award.payoutMonth | date: 'MMM y' }} · {{ award.reason }}</span>
              <gggs-status-badge [status]="award.status" />
            </div>
          }
        }

        @if (r.benefits.length) {
          <h3 class="money-heading">Benefits this month</h3>
          @for (charge of r.benefits; track charge.enrollmentId) {
            <div class="money-row">
              <strong>{{ charge.planName }}</strong>
              <span>Employer {{ charge.employerAmount | gggsMoney: r.currency }}</span>
              <span class="muted">You {{ charge.employeeAmount | gggsMoney: r.currency }}</span>
              <span></span>
            </div>
          }
        }

        @if (r.grants.length) {
          <h3 class="money-heading">Equity</h3>
          @for (grant of r.grants; track grant.id) {
            <div class="money-row">
              <strong>{{ grant.planName }}</strong>
              <span>{{ grant.vestedUnits | number: '1.0-2' }} of {{ grant.units | number: '1.0-2' }} vested</span>
              <span class="muted">granted {{ grant.grantDate | date: 'MMM y' }}{{ grant.nextVestingDate ? ' · next ' + (grant.nextVestingDate | date: 'd MMM y') : '' }}</span>
              <gggs-status-badge [status]="grant.status" />
            </div>
          }
        }
      </div>
    }
  `,
  styleUrl: './money-ui.css',
})
export class TotalRewardsView {
  readonly rewards = input<TotalRewards | null>(null);

  protected readonly humanize = humanize;

  protected clamp(value: number): number {
    return Math.max(0, Math.min(100, value));
  }
}

/** Employee 360 compensation tab. */
@Component({
  selector: 'gggs-employee-compensation',
  imports: [TotalRewardsView],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <gggs-total-rewards [rewards]="rewards()" />
    @if (error()) {
      <p class="alert alert--danger" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i><span>{{ error() }}</span></p>
    }
  `,
})
export class EmployeeCompensation {
  private readonly api = inject(CompensationApi);

  readonly employeeId = input.required<string>();

  protected readonly rewards = signal<TotalRewards | null>(null);
  protected readonly error = signal<string | null>(null);

  constructor() {
    effect(() => {
      this.api.rewards(this.employeeId()).then(
        (rewards) => this.rewards.set(rewards),
        (error: unknown) => this.error.set(message(error, 'Compensation could not be loaded.')),
      );
    });
  }
}

/** Employee 360 benefits tab: plans, cover and the monthly cost of each. */
@Component({
  selector: 'gggs-employee-benefits',
  imports: [DatePipe, MoneyPipe, StatusBadge, EmptyState],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="stack">
      @for (enrollment of enrollments(); track enrollment.id) {
        <div class="money-row">
          <strong>{{ enrollment.planName }}</strong>
          <span>You {{ enrollment.employeeMonthly | gggsMoney }} · employer {{ enrollment.employerMonthly | gggsMoney }} a month</span>
          <span class="muted">{{ enrollment.effectiveFrom | date: 'd MMM y' }}{{ enrollment.effectiveTo ? ' – ' + (enrollment.effectiveTo | date: 'd MMM y') : '' }}{{ enrollment.dependents.length ? ' · ' + enrollment.dependents.length + ' dependent(s)' : '' }}</span>
          <gggs-status-badge [status]="enrollment.status" />
        </div>
      } @empty {
        <gggs-empty-state icon="pi pi-heart" title="Not enrolled in any plan" />
      }
      @if (error()) {
        <p class="alert alert--danger" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i><span>{{ error() }}</span></p>
      }
    </div>
  `,
  styleUrl: './money-ui.css',
})
export class EmployeeBenefits {
  private readonly api = inject(BenefitsApi);

  readonly employeeId = input.required<string>();

  protected readonly enrollments = signal<readonly EnrollmentItem[]>([]);
  protected readonly error = signal<string | null>(null);

  constructor() {
    effect(() => {
      this.api.forEmployee(this.employeeId()).then(
        (enrollments) => this.enrollments.set(enrollments),
        (error: unknown) => this.error.set(message(error, 'Benefits could not be loaded.')),
      );
    });
  }
}

/** Employee 360 loans tab: every loan and advance, what is still owed and the next deduction. */
@Component({
  selector: 'gggs-employee-loans',
  imports: [RouterLink, MoneyPipe, StatusBadge, EmptyState],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="stack">
      @for (loan of loans(); track loan.id) {
        <a class="money-row" [routerLink]="['/loans', loan.id]">
          <strong>{{ loan.typeName }} <span class="muted">{{ loan.number }}</span></strong>
          <span>{{ loan.principal | gggsMoney }} · {{ loan.emi | gggsMoney }} × {{ loan.tenureMonths }}</span>
          <span class="muted">{{ loan.status === 'Active' ? (loan.outstanding | gggsMoney) + ' outstanding' + (loan.settlementId ? ' · recovered at exit' : '') : '' }}</span>
          <gggs-status-badge [status]="loan.status" />
        </a>
      } @empty {
        <gggs-empty-state icon="pi pi-money-bill" title="No loans or advances" />
      }
      @if (error()) {
        <p class="alert alert--danger" role="alert"><i class="pi pi-exclamation-circle" aria-hidden="true"></i><span>{{ error() }}</span></p>
      }
    </div>
  `,
  styleUrl: './money-ui.css',
})
export class EmployeeLoans {
  private readonly api = inject(LoansApi);

  readonly employeeId = input.required<string>();

  protected readonly loans = signal<readonly LoanItem[]>([]);
  protected readonly error = signal<string | null>(null);

  constructor() {
    effect(() => {
      this.api.list({ employeeId: this.employeeId() }).then(
        (loans) => this.loans.set(loans),
        (error: unknown) => this.error.set(message(error, 'Loans could not be loaded.')),
      );
    });
  }
}
