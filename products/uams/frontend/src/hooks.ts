import { useQuery } from '@tanstack/react-query';
import { api, buildQuery } from './api';
import type { LookupItem } from './types';

export function useLookup(kind: 'subsystems' | 'groups' | 'roles' | 'users' | 'activities', params: Record<string, unknown> = {}, enabled = true) {
  return useQuery({
    queryKey: ['lookup', kind, params],
    queryFn: () => api<{ items: LookupItem[] }>(`/api/v1/lookups/${kind}${buildQuery(params)}`),
    enabled,
    staleTime: 30_000,
  });
}
