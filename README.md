# Instrument Manager

Base consolidada de instrumentos financeiros (renda variável, renda fixa e fundos). Cada fonte grava claims. O valor publicado é derivado por survivorship e pode ser recalculado. O `instrument_id` é um UUID v7 nosso; qualquer código externo resolve pela tabela de aliases.

Na Fase 0 o caminho é Inoa, Landing, Normalizer, Master e Query API, para ações, units, BDRs, FIIs, ETFs e CDB. O desenho completo está em [`docs/spec/`](docs/spec/) (índice em [`docs/README.md`](docs/README.md)).

![Fluxo de dados: das fontes ao consumidor, com a identidade resolvida](docs/diagrams/fluxo-de-dados.png)

O conector entrega o payload bruto. O Landing guarda o lote imutável. O Normalizer mapeia para claims e resolve o instrumento pelos aliases. O Master aplica a survivorship por campo e publica a mudança pela outbox. A Query API lê o modelo consolidado por `instrument_id` ou por alias. Preço, estratégia e prateleira entram depois, como faceta, e o Instrument Manager não chama o sistema de origem.

## Projetos

| Projeto | Papel |
| --- | --- |
| [InstrumentManager.Contracts](src/InstrumentManager.Contracts/README.md) | Eventos e DTOs. É o que um consumidor referencia. |
| [InstrumentManager.Domain](src/InstrumentManager.Domain/README.md) | Modelo canônico, identidade e survivorship, sem I/O. |
| [InstrumentManager.Sources](src/InstrumentManager.Sources/README.md) | Adaptador por transporte e mapeador por formato. |
| [InstrumentManager.Landing](src/InstrumentManager.Landing/README.md) | Payload bruto imutável, para auditoria e replay. |
| [InstrumentManager.Normalizer](src/InstrumentManager.Normalizer/README.md) | Claims canônicos e resolução de identidade. |
| [InstrumentManager.Master](src/InstrumentManager.Master/README.md) | Claims, campo consolidado, histórico e outbox. |
| [InstrumentManager.Query.Api](src/InstrumentManager.Query.Api/README.md) | Consulta por `instrument_id` e por alias. |

Testes: [Domain](tests/InstrumentManager.Domain.Tests/README.md), [Sources](tests/InstrumentManager.Sources.Tests/README.md) e [integração](tests/InstrumentManager.Integration.Tests/README.md).

```text
InstrumentManager.slnx
AGENTS.md
README.md
docs/spec/          desenho
docs/diagrams/      fluxo de dados
samples/            payloads do Inoa e da Nelogica
src/
tests/
```

## Desenvolvimento

```bash
dotnet test InstrumentManager.slnx
```

Features planejadas seguem uma task de `.kiro/specs/<spec>/tasks.md` (`./scripts/task.sh <spec> <ID>`). O contexto para agentes está em `AGENTS.md`.
