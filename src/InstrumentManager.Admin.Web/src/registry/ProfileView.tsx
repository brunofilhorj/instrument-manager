import { describeAliasTypes, describeKinds, describePaths, describePendingTtl, describeSla } from './profile';
import type { SourceProfile } from './types';

export function ProfileView({ profile }: { profile: SourceProfile }) {
  return (
    <>
      <dl className="facts">
        <div>
          <dt>Cria instrumentos</dt>
          <dd>{profile.canCreateInstruments ? 'Sim' : 'Não'}</dd>
        </div>
        <div>
          <dt>Aliases que acrescenta</dt>
          <dd>{describeAliasTypes(profile)}</dd>
        </div>
        <div>
          <dt>SLA de frescor</dt>
          <dd>{describeSla(profile.freshnessSla)}</dd>
        </div>
        <div>
          <dt>Espera pelo instrumento</dt>
          <dd>{describePendingTtl(profile)}</dd>
        </div>
      </dl>
      {profile.targets.length === 0 ? (
        <p>Sem alvos: tudo o que a fonte envia é descartado.</p>
      ) : (
        <div className="table-scroll">
          <table>
            <thead>
              <tr>
                <th>Classes</th>
                <th>Caminhos ou tipos</th>
                <th>Modo</th>
              </tr>
            </thead>
            <tbody>
              {profile.targets.map((target, index) => (
                <tr key={index}>
                  <td>{describeKinds(target)}</td>
                  <td>{describePaths(target)}</td>
                  <td><span className={`badge mode-${target.mode}`}>{target.mode}</span></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </>
  );
}
