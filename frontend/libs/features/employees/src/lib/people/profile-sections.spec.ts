import { describe, expect, it } from 'vitest';
import type { Employee360Section } from '@gggs/shared/models';
import { foldProfile, tabFor } from './profile-sections';

const section = (key: string, title = key): Employee360Section => ({ key, title, available: true }) as Employee360Section;

describe('Employee 360 profile tab', () => {
  it('folds the six profile sections into one Profile tab where the first of them stood', () => {
    const keys = ['overview', 'employment', 'organization', 'personal', 'family', 'education', 'experience', 'statutory', 'history'];

    expect(foldProfile(keys.map((key) => section(key))).map((item) => item.key)).toEqual(['overview', 'employment', 'profile', 'history']);
  });

  it('leaves a list that already has Profile as it is', () => {
    const list = [section('overview'), section('profile', 'Profile'), section('history')];

    expect(foldProfile(list)).toEqual(list);
  });

  it('opens Profile for a link to one of the former tabs', () => {
    expect(tabFor('statutory')).toBe('profile');
    expect(tabFor('documents')).toBe('documents');
    expect(tabFor(undefined)).toBe('overview');
  });
});
