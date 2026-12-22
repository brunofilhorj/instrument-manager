import type { DisputedClaim, JsonValue } from './types';

/** Tipo do valor informado, para o override entrar com o mesmo tipo JSON que as fontes gravaram. */
export type ValueKind = 'number' | 'date' | 'boolean' | 'text' | 'json';

export type ParsedValue = { ok: true; value: JsonValue } | { ok: false; error: string };

const IsoDate = /^\d{4}-\d{2}-\d{2}$/;
const MaxExactDigits = 15;
const PrecisionError = `Use até ${MaxExactDigits} dígitos por número: acima disso o navegador arredonda.`;

/** Claims de tipos diferentes, objetos ou nenhum claim pedem JSON explícito. */
export function valueKindOf(claims: readonly DisputedClaim[]): ValueKind {
  const kinds = new Set(claims.map((claim) => kindOf(claim.value)));
  const [kind] = kinds;
  return kinds.size === 1 && kind ? kind : 'json';
}

function kindOf(value: JsonValue): ValueKind {
  if (typeof value === 'number') return 'number';
  if (typeof value === 'boolean') return 'boolean';
  if (typeof value === 'string') return IsoDate.test(value) ? 'date' : 'text';
  return 'json';
}

export function parseValue(kind: ValueKind, raw: string): ParsedValue {
  const text = raw.trim();
  if (!text) return { ok: false, error: 'Informe um valor.' };
  switch (kind) {
    case 'number':
      return parseNumber(text);
    case 'boolean':
      return { ok: true, value: text === 'true' };
    case 'json':
      return parseJson(text);
    default:
      return { ok: true, value: text };
  }
}

// Vírgula ou ponto valem como separador decimal; milhar não é aceito, para 1.000,50 não virar outra taxa.
function parseNumber(text: string): ParsedValue {
  if (!/^-?\d+([.,]\d+)?$/.test(text))
    return { ok: false, error: 'Use só dígitos e um separador decimal, sem separador de milhar.' };
  if (losesPrecision(text)) return { ok: false, error: PrecisionError };
  return { ok: true, value: Number(text.replace(',', '.')) };
}

const losesPrecision = (digits: string) => digits.replace(/\D/g, '').replace(/^0+/, '').length > MaxExactDigits;

/** Mantissas dos números do JSON; dígitos dentro de texto não contam. */
const numbersIn = (json: string) => json.replace(/"(?:\\.|[^"\\])*"/g, '""').match(/\d+(?:\.\d+)?(?:[eE][+-]?\d+)?/g) ?? [];

function parseJson(text: string): ParsedValue {
  try {
    const value = JSON.parse(text) as JsonValue;
    if (numbersIn(text).some((number) => losesPrecision(number.split(/[eE]/)[0] ?? '')))
      return { ok: false, error: PrecisionError };
    return value === null ? { ok: false, error: 'O valor não pode ser nulo.' } : { ok: true, value };
  } catch {
    return { ok: false, error: 'JSON inválido. Texto vai entre aspas.' };
  }
}

/** Faixa dos claims numéricos em disputa, quando o valor informado fica longe dela. */
export interface DisputedRange {
  min: number;
  max: number;
}

/**
 * Aviso de digitação, não regra de domínio (decisão 27): com todos os claims numéricos e positivos, o valor abaixo
 * da metade do menor ou acima do dobro do maior pede confirmação. Ex.: 1000,5 contra 110 e 112.
 */
export function implausibleRange(claims: readonly DisputedClaim[], value: JsonValue): DisputedRange | null {
  const numbers = claims.map((claim) => claim.value);
  if (typeof value !== 'number' || numbers.length === 0 || !numbers.every((item) => typeof item === 'number' && item > 0))
    return null;

  const min = Math.min(...(numbers as number[]));
  const max = Math.max(...(numbers as number[]));
  return value < min / 2 || value > max * 2 ? { min, max } : null;
}

export const formatValue = (value: JsonValue): string =>
  typeof value === 'string' ? value : JSON.stringify(value);
