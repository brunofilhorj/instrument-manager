const DateTimeFormat = new Intl.DateTimeFormat('pt-BR', { dateStyle: 'short', timeStyle: 'short' });

export const formatDateTime = (instant: string) => DateTimeFormat.format(new Date(instant));

/** Data de calendário, sem passar por `Date`: o fuso do navegador mudaria o dia. */
export function formatDate(date: string): string {
  const [year, month, day] = date.split('-');
  return `${day}/${month}/${year}`;
}
