import { InstrumentKinds } from './profile';

export interface KindsDraft {
  allKinds: boolean;
  kinds: string[];
}

interface KindsFieldProps {
  value: KindsDraft;
  onChange(changes: Partial<KindsDraft>): void;
}

export function KindsField({ value, onChange }: KindsFieldProps) {
  const toggle = (kind: string) =>
    onChange({ kinds: value.kinds.includes(kind) ? value.kinds.filter((item) => item !== kind) : [...value.kinds, kind] });
  return (
    <div className="kinds">
      <label>
        <input type="checkbox" checked={value.allKinds} onChange={() => onChange({ allKinds: !value.allKinds })} />
        Todas as classes
      </label>
      {!value.allKinds &&
        InstrumentKinds.map((kind) => (
          <label key={kind}>
            <input type="checkbox" checked={value.kinds.includes(kind)} onChange={() => toggle(kind)} />
            {kind}
          </label>
        ))}
    </div>
  );
}

// Lista vazia na API vale para todas as classes; desmarcar tudo não pode virar isso sem querer.
export const lacksKinds = (draft: KindsDraft) => !draft.allKinds && draft.kinds.length === 0;

export const toKinds = (draft: KindsDraft): string[] =>
  draft.allKinds ? [] : InstrumentKinds.filter((kind) => draft.kinds.includes(kind));

export const fromKinds = (kinds: string[]): KindsDraft => ({ allKinds: kinds.length === 0, kinds });
