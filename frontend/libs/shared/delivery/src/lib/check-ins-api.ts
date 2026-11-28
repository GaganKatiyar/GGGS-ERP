import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import type {
  CheckInAnswersInput,
  CheckInCadence,
  ProjectCheckInItem,
  CheckInPerformance,
  CheckInReviewInput,
  CheckInReviewList,
  CheckInRules,
  CheckInSettingsView,
  MyCheckInsView,
} from '@gggs/shared/models';
import { firstValueFrom } from 'rxjs';

/** Project check-ins: one's own, the review list, resource performance and the settings. */
@Injectable({ providedIn: 'root' })
export class CheckInsApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/v1/projects/check-ins';

  mine(): Promise<MyCheckInsView> {
    return firstValueFrom(this.http.get<MyCheckInsView>('/api/v1/me/check-ins'));
  }

  /** Sends this period's check-in, or changes it while it is not yet reviewed. */
  submit(body: CheckInAnswersInput): Promise<MyCheckInsView> {
    return firstValueFrom(this.http.post<MyCheckInsView>('/api/v1/me/check-ins', body));
  }

  reviewList(days?: number): Promise<CheckInReviewList> {
    return firstValueFrom(this.http.get<CheckInReviewList>(this.base + '/review', { params: days ? { days } : {} }));
  }

  review(id: string, body: CheckInReviewInput): Promise<ProjectCheckInItem> {
    return firstValueFrom(this.http.post<ProjectCheckInItem>(this.base + '/' + id + '/review', body));
  }

  acknowledge(id: string, body: { feedback?: string | null; privateNote?: string | null }): Promise<ProjectCheckInItem> {
    return firstValueFrom(this.http.post<ProjectCheckInItem>(this.base + '/' + id + '/acknowledge', body));
  }

  async remind(body: { projectId: string; employeeId: string; periodStart: string }): Promise<void> {
    await firstValueFrom(this.http.post(this.base + '/remind', body));
  }

  performance(): Promise<CheckInPerformance> {
    return firstValueFrom(this.http.get<CheckInPerformance>(this.base + '/performance'));
  }

  settings(): Promise<CheckInSettingsView> {
    return firstValueFrom(this.http.get<CheckInSettingsView>(this.base + '/settings'));
  }

  saveSettings(rules: CheckInRules): Promise<CheckInSettingsView> {
    return firstValueFrom(this.http.put<CheckInSettingsView>(this.base + '/settings', rules));
  }

  setProjectCadence(projectId: string, cadence: CheckInCadence | null): Promise<CheckInSettingsView> {
    return firstValueFrom(this.http.put<CheckInSettingsView>('/api/v1/projects/' + projectId + '/check-in-cadence', { cadence }));
  }
}
