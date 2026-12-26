import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { useState } from 'react';
import { Navigate, Outlet, Route, Routes } from 'react-router-dom';
import { ApiProvider } from './api/ApiProvider';
import { ApiError } from './api/http';
import { AuthProvider, useSession } from './auth/AuthProvider';
import { CallbackPage } from './auth/CallbackPage';
import type { AuthGateway } from './auth/gateway';
import { RequireRole, RequireSession } from './auth/guards';
import { LoginPage } from './auth/LoginPage';
import { CallbackPath } from './auth/oidcGateway';
import { hasAnyRole } from './auth/session';
import { IssueDetailPage } from './curation/IssueDetailPage';
import { EventsPage } from './events/EventsPage';
import { IssueQueuePage } from './curation/IssueQueuePage';
import { InstrumentDetailPage } from './instruments/InstrumentDetailPage';
import { InstrumentListPage } from './instruments/InstrumentListPage';
import { AppLayout } from './layout/AppLayout';
import { ApprovalsPage } from './registry/ApprovalsPage';
import { EnrichmentListPage } from './registry/EnrichmentListPage';
import { EnrichmentTypePage } from './registry/EnrichmentTypePage';
import { SourceListPage } from './registry/SourceListPage';
import { SourceProfilePage } from './registry/SourceProfilePage';
import { Approvals, Curation, Enrichments, Events, Instruments, Sections, Sources } from './sections';

export function App({ gateway }: { gateway: AuthGateway }) {
  const [queries] = useState(createQueryClient);
  return (
    <QueryClientProvider client={queries}>
      <AuthProvider gateway={gateway}>
        <ApiProvider>
          <Routes>
            <Route path="/login" element={<LoginPage />} />
            <Route path={CallbackPath} element={<CallbackPage />} />
            <Route element={<RequireSession />}>
              <Route element={<AppLayout />}>
                <Route index element={<Home />} />
                <Route path={Curation.path} element={<RequireRole roles={Curation.roles}><Outlet /></RequireRole>}>
                  <Route index element={<IssueQueuePage />} />
                  <Route path=":issueId" element={<IssueDetailPage />} />
                </Route>
                <Route path={Sources.path} element={<RequireRole roles={Sources.roles}><Outlet /></RequireRole>}>
                  <Route index element={<SourceListPage />} />
                  <Route path=":sourceId" element={<SourceProfilePage />} />
                </Route>
                <Route path={Enrichments.path} element={<RequireRole roles={Enrichments.roles}><Outlet /></RequireRole>}>
                  <Route index element={<EnrichmentListPage />} />
                  <Route path=":type" element={<EnrichmentTypePage />} />
                </Route>
                <Route path={Instruments.path} element={<RequireRole roles={Instruments.roles}><Outlet /></RequireRole>}>
                  <Route index element={<InstrumentListPage />} />
                  <Route path=":instrumentId" element={<InstrumentDetailPage />} />
                </Route>
                <Route path={Approvals.path} element={<RequireRole roles={Approvals.roles}><ApprovalsPage /></RequireRole>} />
                <Route path={Events.path} element={<RequireRole roles={Events.roles}><EventsPage /></RequireRole>} />
                <Route path="*" element={<p>Página não encontrada.</p>} />
              </Route>
            </Route>
          </Routes>
        </ApiProvider>
      </AuthProvider>
    </QueryClientProvider>
  );
}

/** Leva à primeira área que o papel alcança. */
function Home() {
  const session = useSession();
  const section = Sections.find(({ roles }) => hasAnyRole(session, roles));
  return section ? <Navigate to={section.path} replace /> : <p>Nenhuma área disponível para o seu papel.</p>;
}

function createQueryClient() {
  return new QueryClient({
    defaultOptions: {
      queries: {
        // Erro 4xx não melhora repetindo.
        retry: (failures, error) => !(error instanceof ApiError && error.status < 500) && failures < 2,
      },
    },
  });
}
