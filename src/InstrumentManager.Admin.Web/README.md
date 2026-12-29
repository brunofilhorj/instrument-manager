# InstrumentManager.Admin.Web

Interface de operação, em React e TypeScript (Vite). O desenho está na decisão 22 do [design da Fase 1](../../.kiro/specs/fase-1-confianca/design.md). Tem a consulta de instrumentos, a fila de curadoria, o detalhe com a decisão da issue, o perfil de cada fonte com o relatório Shadow, os tipos de enriquecimento com a política de cada um, as aprovações pendentes do Registry e a central de notificações.

## Quando usar

Para resolver conflitos de campo e de identidade, aprovar enriquecimentos, ver os avisos do SLA e mudar o modo de uma fonte com quatro olhos. As notificações servem a qualquer usuário interno; o resto depende do papel:

| Área | Papéis |
| --- | --- |
| Curadoria | `curator` |
| Fontes | `reader`, `admin` e `approver` leem; só `admin` propõe. O relatório Shadow não aparece para `reader`. |
| Enriquecimentos | `reader`, `admin` e `approver` leem; só `admin` propõe. |
| Instrumentos | Todos. Claims Shadow não aparecem para `reader`, as issues só para `curator` e o atalho para os eventos só para `admin`. |
| Aprovações | `approver` revisa; `admin` acompanha. Quem propôs não revisa. |
| Eventos | `admin`. Diário da Admin.Api (`GET /events`): trilha do Registry, lotes normalizados com o que o escopo barrou, conflitos, decisões e mudanças de instrumento. |

## Quando não usar

Nenhuma regra mora aqui. A tela esconde o que o papel não alcança, mas quem autoriza e valida é a API. Política de campo se edita pela Admin.Api.

## Desenvolvimento

Precisa do Node 24. O `npm run dev` abre em `http://localhost:5195` e encaminha `/api` para a `api`, em `localhost:5181`, a porta dela no compose e no `dotnet run`. No compose, pare antes o serviço `web`, que usa a mesma porta.

```bash
npm ci
npm run dev
npm test
npm run build
```

O `npm run build` inclui o typecheck.

## Estrutura

- `src/sections.ts`: itens do menu e papéis de cada área. Área nova entra aqui e em `App.tsx`, com `RequireRole`.
- `src/auth`: sessão, papéis e os dois provedores (`localGateway`, `oidcGateway`). `useSession().subject` é o nome que as APIs gravam como autor, revisor ou responsável.
- `src/api`: `useApi()` devolve um cliente por API (`quality`, `admin`, `query`, `master`), já com o Bearer. Falha vira `ApiError`, com o `code` do `ProblemDetails`; `401` volta ao login.
- `src/instruments`, `src/curation`, `src/registry`, `src/events` e `src/notifications`: as telas. Em `src/events/describe.ts` fica o resumo em português de cada tipo de evento; tipo novo sem resumo aparece só com o nome.
- `src/test`: `renderApp` monta a aplicação com um papel, e `stubApi` responde por rota.

Ao informar um valor numérico, a tela pede confirmação quando ele fica abaixo da metade do menor ou acima do dobro do maior claim em disputa. É só um aviso de digitação, não uma regra.

A lista de instrumentos tem uma linha por instrumento negociável, não por papel, porque boa parte da renda fixa não tem Security. No detalhe, o papel leva aos outros instrumentos dele (ENBR3 e ENBR3F). A lista, a situação e os enriquecimentos vêm da Query API; os campos com a origem, o histórico e os identificadores, do Master.

Na fila, categoria, criticidade e situação são filtradas pela API. A etapa de SLA é filtrada na tela, sobre a resposta.

O item de enriquecimento em aprovação mostra só os campos que mudam em relação ao que está em vigor. Ele é aprovado ou recusado (a recusa pede motivo), no detalhe ou em lote na fila, até 100 por vez. Se a fonte manda outro conteúdo com a tela aberta, os botões somem até o curador confirmar que conferiu o novo. Se a troca acontece entre a leitura e o clique, a API responde `409` (`issue.item-replaced`), e a tela recarrega o item com o mesmo aviso.

A fonte nova nasce sem criar instrumento, sem SLA de frescor e com os padrões de alias e de espera pelo instrumento; esses campos se mudam pela Admin.Api. No tipo de enriquecimento, mudar o schema gera a versão seguinte dele, e a anterior continua aceita se a caixa ficar marcada.

Nas aprovações entram todos os tipos do Registry, inclusive o que foi proposto pela API. O perfil de fonte, o tipo de enriquecimento e a política dele aparecem formatados, ao lado do vigente; os outros, e o que foi gravado em outra grafia, aparecem em JSON. A proposta edita alvos, modo e a vigência opcional ("Passa a valer em"), e cada versão substitui o perfil inteiro.

O visual segue o [diagrama de fluxo de dados](../../docs/diagrams/fluxo-de-dados.html): mesma paleta, painéis e caixas, com tema claro e escuro. O seletor do cabeçalho grava a escolha no `localStorage` (`im.theme`); sem escolha, vale o tema do sistema. As cores ficam em variáveis no início de `src/styles.css`. As fontes IBM Plex vão na imagem, porque a CSP só aceita recursos da própria origem.

A cobertura do relatório Shadow vem do Quality, que só conhece os caminhos com evento de divergência. Os campos que a fonte não trouxe estão na métrica `master.shadow.coverage`.

## Configuração da imagem

A imagem é o target `web` do `Dockerfile` da raiz.

A tela lê `/config.json` ao abrir, então a mesma imagem serve a todos os ambientes. O nginx monta esse arquivo e encaminha as APIs pela mesma origem, sem CORS.

| Variável | Uso |
| --- | --- |
| `AUTH_MODE` | `local` (emissor local, só no compose) ou `oidc`. Sem padrão: a imagem não sobe sem ela. |
| `API_URL` | Endereço interno da `api`. Os prefixos `/api/quality`, `/api/admin`, `/api/query` e `/api/master` vão todos para ela; ficam separados para um módulo poder ganhar endereço próprio. |
| `OIDC_AUTHORITY` | Issuer do user pool, igual ao `Authentication:Authority` das APIs |
| `OIDC_CLIENT_ID` | App client da Admin.Web |
| `OIDC_SCOPE` | Padrão `openid` |
| `OIDC_LOGOUT_ENDPOINT` | `https://<domínio do user pool>/logout`. Sem ela, sair só esquece a sessão no navegador. |

## O que o Cognito precisa ter

O user pool ainda não existe, então o login por OIDC só foi exercitado com um provedor simulado. Ao criá-lo:

- App client público (sem segredo), com authorization code e PKCE. Callback em `https://<host>/auth/callback` e logout em `https://<host>/`.
- Grupos `reader`, `curator`, `approver` e `admin`.
- Claim `audience` com valor `internal` no access token. O Cognito não a emite sozinho: exige um gatilho de pre token generation que personalize o access token. Sem ela as APIs respondem `403`.
- `Authentication:Audience` das APIs igual ao id desse app client, porque o access token traz `client_id` no lugar de `aud`. A opção aceita um valor só: enquanto for assim, um app client de serviço (client credentials) com outro id é recusado pela mesma API.
