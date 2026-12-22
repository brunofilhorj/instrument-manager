import { useState } from 'react';
import { readTheme, saveTheme, ThemeLabels, type Theme } from './theme';

/** Claro, escuro ou o do sistema, guardado neste navegador. */
export function ThemeSelect() {
  const [theme, setTheme] = useState(readTheme);
  return (
    <select
      aria-label="Tema"
      value={theme}
      onChange={(event) => {
        const next = event.target.value as Theme;
        saveTheme(next);
        setTheme(next);
      }}
    >
      {Object.entries(ThemeLabels).map(([value, label]) => (
        <option key={value} value={value}>{label}</option>
      ))}
    </select>
  );
}
