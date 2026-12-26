# Preço e fontes

## Papéis das fontes

| Fonte | Papel | Escopo padrão | Observação |
| --- | --- | --- | --- |
| Inoa | Cadastro, identificadores, termos e classificação | Cadastro de todas as classes: Active | Fonte única de cadastro. O preço do payload não é usado. |
| Nelogica | Market data (candidata a fonte de `pricing`) | Cadastro: Off (Shadow em `Local` e dev) | Entra como fonte de preço quando o transporte e o volume forem confirmados. |
| Pricing externo | Preço de modelo | Tipo `pricing`, base Model (Fase 3.4) | Calcula curva e preço; o Instrument Manager só consome. |
| Base de Preços (Bloomberg, B3, modelo) | Preço opcional | Tipo `pricing`: Shadow | Entra quando houver necessidade. |
| Sistemas da corretora (operações estruturadas, COE, termo, BTC) | Operações e ofertas | Tipos `relatedProducts` e `productOfferings` | Pelo contrato genérico. Nenhum definido ainda. |
| B3, arquivos públicos de empréstimo de ativos | Estatística de BTC do ativo | Sem tipo registrado | Não é operação nem oferta. A B3 veda coleta automatizada; direitos de uso a confirmar. |
| Fonte nova | Qualquer | Começa em Shadow | Ativada por alvo depois de comparar com as demais. |

A tabela descreve papéis, não regras: a esteira decide pelo tipo do dado e pelo perfil da fonte no Registry.

O Data Lake do negócio é consumidor: lê os tópicos `im.datalake.*` (cadastro consolidado, preço vigente e facetas; Fase 5), publicados por um host próprio, para relatórios e oportunidades de produtos. O Instrument Manager é a fonte de tudo, e o lake não escreve de volta.

## Esteira de enriquecimento

Todo enriquecimento entra pelo mesmo caminho, seja qual for o produtor (Fase 2.1, `.kiro/specs/fase-2.1-esteira-enriquecimento`):

1. **Recebido.** O bruto vai para o Landing. O item traz tipo, versão, chave na fonte, operação, referências a instrumentos, data e conteúdo.
2. **Identificado.** O Normalizer resolve as referências pelos aliases. Sem match, o item espera o alias e nunca cria instrumento.
3. **Validado.** Contra o schema do tipo e as regras dele: `Valid`, `Suspect` ou `Invalid`. Esta etapa nunca é dispensada.
4. **Decidido** pela `EnrichmentPolicy` do Registry, por tipo, fonte e classe:

| Política | `Valid` | `Suspect` | `Invalid` |
| --- | --- | --- | --- |
| `Automatic` | Aplica | Recusa | Recusa |
| `ManualOnException` | Aplica | Aprovação | Recusa |
| `Manual` (padrão, sem regra) | Aprovação | Aprovação | Recusa |

O modo da fonte vale antes: `Off` descarta e `Shadow` só registra o que aconteceria. Retirar um dado (`Close`) não pede aprovação, a menos que a política exija.

O destino depende do tipo. `Facet` fica ligado ao instrumento e sai com `include=<tipo>`. `Claims` segue ao Master e concorre na survivorship: é o caminho do campo cadastral vindo de fonte que não é de cadastro. Um tipo novo é um `EnrichmentType` no Registry; código só quando houver regra própria (`IEnrichmentHandler`).

Decidido no `include=` (Fase 2.1, T-13):

- **Quem recebe.** Cada `EnrichmentType` lista as audiências que podem ler (`Audiences`). Quem não está na lista recebe a resposta sem o tipo, sem aviso de que ele existe para aquele instrumento.
- **O que devolve `400`.** Tipo não registrado, tipo com destino `Claims` (o valor já está nos campos do instrumento) e `include=` vazio.
- **Só a visão atual.** `include=` com `asOf` devolve `400`, porque a leitura guarda o conteúdo vigente. O histórico fica nos itens do Enrichment.

## Preço: validação e seleção

Preço é uma série de observações, e fontes diferentes podem divergir de forma legítima (base, horário, metodologia). Por isso não usa a survivorship. Na Fase 2.2 (`.kiro/specs/fase-2.2-pricing`):

1. **Tipo, base e unidade são separados.** Tipo (`Last`, `Close`, `Open`, `High`, `Low`, `Average`, `Bid`, `Ask`, `Reference`), base (`Market`, `Model`, `Indicative`) e unidade (`PerUnit`, `PercentOfPar`). PU, cota e preço teórico são `Reference`.
2. **Validação por foto.** Zero, moeda errada, horário no futuro e dado velho são inválidos. Salto contra o último preço bom, faixa incoerente e compra acima da venda são suspeitos e vão para aprovação.
3. **Seleção por política.** Para cada classe e tipo, uma lista ordenada de fonte e base, com idade máxima. O vigente é o primeiro elegível. Quando o vigente envelhece, a próxima fonte elegível assume, mesmo sem observação nova. Sem elegível, o último fica defasado e depois indisponível. Sem política, nada é selecionado. Cada unidade tem o seu vigente.
4. **Mudança de patamar.** Um salto que a fonte mantém fica numa aprovação só. Aprovado, vira o último preço bom.
5. **Divergência entre fontes.** Observações comparáveis de fontes ativas acima do limiar marcam o vigente como divergente e abrem issue com aviso ao curador. A prioritária continua vigente até a decisão: confirmar, ou usar a outra fonte até uma data. Mercado contra modelo não se compara.
6. **Evento.** A mudança do vigente sai em `price.updated` no `im.price.v1`.

Adiado, sem fase definida: diferença entre mercado e modelo como métrica, fechamento derivado, calendário de pregão, cache, throttle e retenção amostrada do bruto.

## Escopo e ajuste por fonte

| Item | O que controla |
| --- | --- |
| Alvos (Targets) | Tipos de enriquecimento, ou caminhos e classes do cadastro, que a fonte pode afetar. |
| Modo | Active, Shadow ou Off por alvo. Shadow ingere e compara, sem alterar o registro nem o preço vigente. |
| Ajustes por campo | Prioridade, idade máxima, tolerância, confiança mínima e criticidade (`FieldPolicySet`). |
| Tabelas de tradução | Tipos de instrumento, bolsas, status e tipos de preço, versionadas. |
| Limiares e seleção de preço | Variação e idade máximas (`PriceThresholds`); prioridade entre fontes (`PriceSelectionPolicy`). |
| Landing | Retenção e amostragem por fonte. |
| Operação | Desligar uma fonte ou um alvo de imediato, com auditoria. Simular uma política nova sobre o histórico antes de ativar. |

Precedência dos alvos (`ScopeDecider`): vale o alvo mais específico que cobre o claim. Primeiro o prefixo de caminho mais longo (casado por segmento: `issuer` cobre `issuer.cnpj`, não `issuerName`; sem prefixo vale o registro inteiro), depois o alvo que cita a classe sobre o que vale para todas. Empate fica com o modo mais restritivo (Off, depois Shadow). Sem alvo que cubra, Off.

O Normalizer descarta o que está fora do escopo (contado em métrica), mas o dado bruto fica no Landing, então ligar um alvo depois vale também para o histórico. Uma fonte nova começa em Shadow, é comparada com as demais e passa a Active por alvo. Exemplo: a Nelogica tem o cadastro em Off. Se o Inoa vier sem o CNPJ do emissor, liga-se só esse campo em Shadow, compara-se e ativa-se. Desde a Fase 2.1, o claim Active de fonte que não é de cadastro passa pela esteira antes de chegar ao Master.
