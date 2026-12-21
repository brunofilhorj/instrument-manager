# Survivorship

## Visão geral

A survivorship roda por instrumento e por campo, sempre sobre os claims. É uma função pura e determinística: a mesma entrada dá a mesma saída. Por isso dá para reprocessar tudo a partir do Landing e recalcular em lote quando uma política mudar.

## Política por campo

| Atributo | Significado |
| --- | --- |
| `Criticality` | Critical, Normal ou Low. Campos críticos nunca mudam sozinhos quando o novo valor diverge do atual. |
| `SourceOrder` | Lista ordenada de fontes para o caminho. Vem do Source Registry. |
| `MaxAge` | Idade máxima de um claim. Um claim mais velho só vale se não houver nenhum mais novo. |
| `MinConfidence` | Claims abaixo desse valor são ignorados. |
| `Tolerance` | Diferença aceita entre valores numéricos (ex.: 0,0001 em uma taxa) para contarem como iguais. |
| `Strategy` | PriorityThenFreshness (padrão), LatestWins, Consensus ou ManualOnly. |
| `Mutability` | Mutable ou ImmutableAfterIssue. Nos termos contratuais de renda fixa (taxa, indexador, vencimento, valor nominal), qualquer mudança após a emissão vai direto para Held. |

## Algoritmo, para cada campo

1. **Elegibilidade.** Descarta claims com confiança abaixo do mínimo, revogados ou com ValidFrom depois da data de referência.
2. **Frescor.** Mantém os claims dentro do MaxAge. Se nenhum estiver, preserva o valor atual e marca Stale.
3. **Normalização.** Unifica formatos (texto sem espaços extras, datas em UTC, decimais com escala fixa) e agrupa claims de mesmo valor, considerando a Tolerance.
4. **Concordância.** Se todos os claims elegíveis concordam, o resultado é Corroborated e a confiança sobe.
5. **Override.** Se existe um claim da fonte curadoria dentro da validade, ele vence (Manual).
6. **Divergência em campo Normal ou Low.** Vence a fonte de maior prioridade em SourceOrder; em empate, o claim mais recente. Resultado Overruled, com os perdedores registrados.
7. **Divergência ou falha de validação em campo Critical.** O valor atual permanece e a mudança fica em hold (Held), por grupo de campos, com conflito aberto para a curadoria. Se o instrumento é novo e não há valor atual, ele fica em revisão (Pending) e não é publicado. O hold dispara por divergência entre fontes ou por regra de validação (dígito verificador de ISIN e CNPJ, lote fora do padrão, vencimento no passado). Campos ultracríticos (ISIN, CNPJ, tipo) podem exigir aprovação em qualquer mudança.
8. **Gravação.** Se o valor mudou, fecha o ResolvedField anterior, grava o novo (ValidFrom e RecordedAt) e emite `instrument.updated` pelo outbox. Se não mudou, não grava nada.

## Resultados possíveis

| Outcome | Quando | Efeito |
| --- | --- | --- |
| Corroborated | Fontes concordam | Valor aplicado; confiança maior |
| Resolved | Um único claim elegível | Valor aplicado |
| Overruled | Divergência em campo Normal ou Low | Vence a fonte prioritária; perdedores registrados |
| Pending | Divergência em campo Critical, sem valor atual | Instrumento em revisão e não publicado; conflito aberto |
| Held | Divergência ou validação falha em campo Critical, com valor atual | Mantém o valor atual, segura a mudança e abre conflito |
| Stale | Nenhum claim dentro do MaxAge | Mantém o valor e alerta de frescor |
| Manual | Override de curadoria válido | Vence tudo até expirar |

## Campos críticos sugeridos

| Classe | Campos Critical |
| --- | --- |
| Renda fixa | `type`, `indexer`, `rate`, `spread`, `maturity`, `issuerId` |
| Renda variável | `identifiers.ISIN`, `identifiers.TICKER`, `shareClass`, `lotSize`, `expiry`, `strike` |
| Fundos | `cnpj`, `category`, `quotaConversion`, `settlement`, `fees`, `benchmark` |

Todo o resto começa como Normal ou Low. A lista vira configuração no Registry e é revista com a curadoria.

Campos que só fazem sentido juntos formam um grupo: indexer, rate e spread; expiry e strike; lotSize e tickSize. O hold vale para o grupo inteiro, para nunca publicar uma combinação incoerente. Só o campo que diverge ou falha na validação emite `dq.conflict-detected` e abre issue; os que ficam retidos por causa do grupo são liberados junto com ele. A Query API mostra o valor atual com um marcador de mudança pendente e há SLA de curadoria com escalonamento.

## Interface C#

```
public sealed record FieldPolicy(
    string Path, Criticality Criticality, IReadOnlyList<string> SourceOrder,
    TimeSpan? MaxAge, double MinConfidence, Tolerance? Tolerance, SurvivorshipStrategy Strategy);

public sealed record ResolveInput(
    string InstrumentId, string Path, IReadOnlyList<ClaimRecord> Claims,
    ResolvedField? Current, FieldPolicy Policy, DateTimeOffset AsOf);

public sealed record ResolutionResult(
    ResolutionOutcome Outcome, ResolvedField? Next,
    IReadOnlyList<string> WinningClaimIds, IReadOnlyList<string> LosingClaimIds,
    ConflictInfo? Conflict);

public interface ISurvivorshipPolicy { FieldPolicy For(string path, InstrumentKind kind); }
public interface ISurvivorshipEngine { ResolutionResult Resolve(ResolveInput input); }
```

O engine mora em `InstrumentManager.Domain`, sem I/O. O Master carrega claims e política, chama o engine e persiste o resultado em uma transação com o outbox.

## Casos de teste

| Cenário | Esperado |
| --- | --- |
| Mesmo vencimento vindo de duas fontes | Corroborated |
| Nome comercial difere entre duas fontes | Overruled; vence a fonte de maior prioridade |
| CDB novo: fonte A traz 110% do CDI e a B traz 112%, sem valor atual | Pending; instrumento não publicado até a curadoria |
| Mesmo CDB, já com 110% aplicado, e a B traz 112% | Held em 110% e conflito aberto |
| Fonte única troca o ISIN por um valor com dígito verificador inválido | Held no grupo de identificadores; valor atual preservado |
| Fonte traz lote e tick novos para uma ação | Held se a validação falhar; senão aplicado como grupo, nunca só um dos dois |
| Claim da fonte prioritária passou do MaxAge e a segunda fonte está fresca | Vence a segunda fonte; frescor da primeira alertado |
| Todos os claims passaram do MaxAge | Stale; valor atual preservado |
| Taxa 10,5000 e 10,50001 com tolerância de 0,0001 | Corroborated |
| Override manual com validade | Manual até expirar; depois volta ao cálculo normal |
| Mesmos claims reprocessados | Nenhum novo ResolvedField e nenhum evento |
| Claim com ValidFrom no passado (correção retroativa) | Novo ResolvedField com ValidFrom passado e RecordedAt atual; consulta asOf distingue as duas visões |
| Fonte rebaixada no Registry | Recálculo em lote; só os campos que mudaram emitem evento |
