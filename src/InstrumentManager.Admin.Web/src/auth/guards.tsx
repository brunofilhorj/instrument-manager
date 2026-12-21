import type { ReactNode } from 'react';
import { Navigate, Outlet, useLocation } from 'react-router-dom';
import { useAuth, useSession } from './AuthProvider';
import { hasAnyRole, type Role } from './session';

export function RequireSession() {
  const { session, leftOnPurpose } = useAuth();
  const location = useLocation();
  if (session) return <Outlet />;
  const returnTo = leftOnPurpose ? '/' : location.pathname + location.search;
  return <Navigate to="/login" replace state={{ returnTo }} />;
}

/** Poupa o usuário de um 403. Quem autoriza é a API. */
export function RequireRole({ roles, children }: { roles: readonly Role[]; children: ReactNode }) {
  const session = useSession();
  if (hasAnyRole(session, roles)) return children;
  return (
    <section className="card" role="alert">
      <h1>Sem acesso</h1>
      <p>Esta tela exige o papel {roles.join(' ou ')}.</p>
    </section>
  );
}
