export type Theme = 'system' | 'light' | 'dark';

export const ThemeLabels: Record<Theme, string> = { system: 'Tema do sistema', light: 'Tema claro', dark: 'Tema escuro' };

const StorageKey = 'im.theme';

const isTheme = (value: string | null): value is Theme => value === 'system' || value === 'light' || value === 'dark';

/** O tema gravado neste navegador; sem escolha, o do sistema. */
export function readTheme(): Theme {
  try {
    const stored = localStorage.getItem(StorageKey);
    return isTheme(stored) ? stored : 'system';
  } catch {
    // Armazenamento bloqueado pelo navegador: fica o tema do sistema.
    return 'system';
  }
}

/** Aplica no `<html>`; o CSS lê `data-theme` e, sem ele, o tema do sistema. */
export function applyTheme(theme: Theme) {
  if (theme === 'system') delete document.documentElement.dataset.theme;
  else document.documentElement.dataset.theme = theme;
}

export function saveTheme(theme: Theme) {
  applyTheme(theme);
  try {
    if (theme === 'system') localStorage.removeItem(StorageKey);
    else localStorage.setItem(StorageKey, theme);
  } catch {
    // Sem armazenamento, a escolha vale só até recarregar.
  }
}
