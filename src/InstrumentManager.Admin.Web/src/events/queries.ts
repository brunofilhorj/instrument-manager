import { useInfiniteQuery } from '@tanstack/react-query';
import { useApi } from '../api/ApiProvider';
import type { EventFilter, EventLogPage } from './types';

const PageSize = '50';

/** Páginas do diário, da mais recente para a mais antiga; a próxima segue o cursor da anterior. */
export function useEvents(filter: EventFilter) {
  const { admin } = useApi();
  return useInfiniteQuery({
    queryKey: ['events', filter],
    initialPageParam: undefined as string | undefined,
    queryFn: ({ pageParam }) =>
      admin.get<EventLogPage>('/events', {
        origin: filter.origin,
        type: filter.type,
        q: filter.q,
        before: pageParam,
        limit: PageSize,
      }),
    getNextPageParam: (page) => page.nextCursor ?? undefined,
  });
}
