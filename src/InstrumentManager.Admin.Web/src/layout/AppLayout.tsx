import { NavLink, Outlet } from 'react-router-dom';
import { useAuth, useSession } from '../auth/AuthProvider';
import { hasAnyRole } from '../auth/session';
import { NotificationCenter } from '../notifications/NotificationCenter';
import { Sections } from '../sections';
import { ThemeSelect } from './ThemeSelect';

export function AppLayout() {
  const { signOut } = useAuth();
  const session = useSession();
  return (
    <>
      <header className="app-header">
        <div className="app-header-inner">
          <span className="brand">Instrument Manager</span>
          <nav aria-label="Principal">
            {Sections.filter((section) => hasAnyRole(session, section.roles)).map((section) => (
              <NavLink key={section.path} to={section.path}>{section.label}</NavLink>
            ))}
          </nav>
          <NotificationCenter />
          <ThemeSelect />
          <span className="user" title={session.roles.join(', ')}>{session.displayName}</span>
          <button type="button" onClick={() => void signOut()}>Sair</button>
        </div>
      </header>
      <main className="content">
        <Outlet />
      </main>
    </>
  );
}
