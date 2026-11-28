import type { ConfirmationService } from 'primeng/api';

/** What the delete confirmation names, so the admin sees exactly which booking goes. */
export interface DeletableBooking {
  readonly reference: string;
  readonly customerName: string;
  readonly projectTitle: string;
}

/** The app's confirmation dialog for deleting a booking; resolves true only when the admin confirms. */
export function confirmBookingDelete(confirmation: ConfirmationService, booking: DeletableBooking): Promise<boolean> {
  return new Promise((resolve) => {
    confirmation.confirm({
      header: 'Delete booking?',
      message: `${booking.reference} · ${booking.customerName} · ${booking.projectTitle || 'no project title'} will be deleted with its files. This cannot be undone.`,
      icon: 'pi pi-exclamation-triangle',
      acceptLabel: 'Delete booking',
      rejectLabel: 'Keep it',
      acceptButtonProps: { severity: 'danger' },
      rejectButtonProps: { severity: 'secondary', outlined: true },
      defaultFocus: 'reject',
      closeOnEscape: true,
      accept: () => resolve(true),
      reject: () => resolve(false),
    });
  });
}
