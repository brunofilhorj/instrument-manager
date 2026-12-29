# Documentação do Instrument Manager

Detalhamento técnico do desenho, gerado a partir da página interativa de arquitetura. Onde o texto diz "aba X", leia o arquivo correspondente abaixo.

| Arquivo | Conteúdo |
| --- | --- |
| `spec/01-servicos.md` | Camadas, serviços, dados próprios, eventos, tecnologia e riscos |
| `spec/02-modelo.md` | Modelo de dados: núcleo, extensões por classe, facetas |
| `spec/03-identidade.md` | `instrument_id`, `Instrument_Aliases` e pipeline de resolução |
| `spec/04-survivorship.md` | Regras de decisão por campo, resultados, casos de teste |
| `spec/05-contrato-net.md` | Contratos C# das fontes e dos mapeadores |
| `spec/06-fonte-nelogica.md` | Mapa de campos e mapeador da Nelogica (market data) |
| `spec/07-fonte-inoa.md` | Avaliação por classe, mapa de campos, achados e CDB (Inoa) |
| `spec/08-preco-e-fontes.md` | Papéis das fontes, faceta externa, preço e escopo por fonte |
| `spec/09-eventos.md` | Convenções, catálogo de eventos e contratos |
| `spec/10-infra-e-configuracao.md` | AWS, Landing e configuração por Registry |
| `spec/11-solucao-e-acesso.md` | As três aplicações, projetos da solução e acesso de parceiros |
| `spec/12-fluxo-e-roadmap.md` | Fluxo de dados e fases |
| `spec/13-decisoes-adrs.md` | Decisões de arquitetura |
| `spec/14-checklist.md` | Checklist de revisão |
| `spec/15-banco-de-dados.md` | Tabelas do PostgreSQL: o que guardam, quem grava e lê, relações e limpeza |
| `diagrams/` | Mermaid (`.mmd`), o diagrama de fluxo de dados (`.html` e `.png`) e os do banco de dados (`banco-de-dados/`, `.mmd` e `.svg`) |
| `hld/` | Coloque aqui o HLD exportado |

Os arquivos `.mmd` podem ser colados no draw.io (Arrange, Insert, Advanced, Mermaid) ou em qualquer ferramenta que aceite Mermaid.
