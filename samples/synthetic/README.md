# Fixtures sintéticos

Fonte (`partner-demo`) e tipo (`analystNote`) inventados, para exercitar a esteira de enriquecimento. Nenhum dado vem de fornecedor.

| Arquivo | Conteúdo |
| --- | --- |
| `analyst-note.type.json` | Tipo de enriquecimento, no formato do Registry (`EnrichmentType`) |
| `partner-demo.profile.json` | Perfil da fonte (`SourceProfile`), que só libera esse tipo |
| `analyst-note.policy-automatic.json` | Política (`EnrichmentPolicy`) que dispensa a aprovação |
| `note-*.json` | Itens no formato canônico (`enrichment.v1+json`). O `note-invalid` não segue o schema do tipo. |

O roteiro está no [README da raiz](../../README.md), e o `EnrichmentExitCriteriaTests` usa os mesmos arquivos.
