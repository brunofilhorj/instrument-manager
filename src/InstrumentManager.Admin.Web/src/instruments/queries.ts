import { useInfiniteQuery, useQuery } from '@tanstack/react-query';
import { useApi } from '../api/ApiProvider';
import type { Instrument, InstrumentFilter, InstrumentPage, Provenance } from './types';

const PageSize = '50';

export function useInstruments(filter: InstrumentFilter) {
  const { query } = useApi();
  return useInfiniteQuery({
    queryKey: ['instruments', 'list', filter],
    initialPageParam: undefined as string | undefined,
    queryFn: ({ pageParam }) =>
      query.get<InstrumentPage>('/instruments', { ...filter, cursor: pageParam, limit: PageSize }),
    getNextPageParam: (page) => page.nextCursor ?? undefined,
  });
}

/** O consolidado, com todos os enriquecimentos que o usuário pode ler. */
export function useInstrument(instrumentId: string) {
  const { query } = useApi();
  return useQuery({
    queryKey: ['instruments', 'detail', instrumentId],
    queryFn: () => query.get<Instrument>(`/instruments/${encodeURIComponent(instrumentId)}`, { include: '*' }),
  });
}

/** Papel, identificadores, histórico e claims, direto do Master. */
export function useProvenance(instrumentId: string) {
  const { master } = useApi();
  return useQuery({
    queryKey: ['instruments', 'provenance', instrumentId],
    queryFn: () => master.get<Provenance>(`/instruments/${encodeURIComponent(instrumentId)}/provenance`),
  });
}
