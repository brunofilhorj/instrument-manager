# Decisões (ADRs)

## Modelo canônico com facetas

Núcleo pequeno e estável; preço, análise e estratégia são facetas com dono e ciclo de vida próprios.

*Descartado:* Usar o modelo do fornecedor ou um registro único gigante.

*Trade-off:* Mais um passo de composição na leitura, resolvido pelo read model.

## Anticorrupção na entrada

Cada fonte vira um plugin e um mapeamento versionado; o núcleo nunca vê o schema do fornecedor.

*Descartado:* Chamar o fornecedor direto dos consumidores.

*Trade-off:* Custo de manter mapeamentos, pago uma vez por fonte.

## ID interno imutável + crosswalk

Todo instrumento tem um ID próprio; ISIN, ticker, FIGI e códigos de fornecedor são aliases.

*Descartado:* Usar o ticker ou o ISIN como chave.

*Trade-off:* Tickers mudam e fontes divergem; o ID interno absorve isso.

## Histórico bitemporal

Cada campo guarda quando valeu no mercado e quando o sistema soube. Permite correções retroativas e auditoria.

*Descartado:* Sobrescrever o registro.

*Trade-off:* Consultas e armazenamento mais complexos.

## Eventos com outbox e CQRS

Mudanças saem por outbox para o Kafka; leitura em modelo materializado separado.

*Descartado:* Consumidores lendo o banco do master.

*Trade-off:* Consistência eventual, por isso a API expõe versão e asOf.

## Preço fora do master

Séries temporais em serviço e armazenamento próprios, com SLA próprio.

*Descartado:* Gravar preço na tabela do instrumento.

*Trade-off:* Mais um serviço, mas evita contenção e escala sozinho.

## Estratégias por referência e evento

Os sistemas de estratégia publicam eventos; o Linker guarda só o vínculo e o status.

*Descartado:* O Instrument Manager consultar os sistemas de estratégia.

*Trade-off:* Evita acoplamento reverso e dependência de disponibilidade.

## Identidade por aliases

Todo instrumento tem um UUID v7 próprio e uma tabela de aliases (tipo, valor, fonte, vigência). Pipeline de resolução em cascata, com conflito indo para a curadoria. Só fonte de cadastro cria instrumento.

*Descartado:* Usar o ISIN ou o ticker como chave, ou deixar cada fonte criar o que não achar.

*Trade-off:* Exige manter a tabela e os tipos de identificador, mas evita duplicatas e instrumentos fantasma.

## Fontes com escopo configurável

Cada fonte tem um perfil no Registry com os alvos que pode afetar e o modo (Active, Shadow, Off). Dados fora do escopo são descartados antes do Master, mas o bruto fica no Landing.

*Descartado:* Fixar no código o que cada fonte alimenta.

*Trade-off:* Fonte nova entra em Shadow sem risco, e ligar um alvo depois vale para o histórico. O custo é manter a configuração com disciplina.

## Preço como observações com seleção por política

Cada fonte grava observações, validadas e rotuladas por base (mercado ou modelo). O preço vigente é escolhido por política, com limiares de divergência e retenção do último preço bom.

*Descartado:* Aplicar a survivorship dos campos cadastrais ao preço.

*Trade-off:* Preço diverge de forma legítima entre fontes, então a regra precisa ser outra.

## Pricing externo como fonte de faceta

O módulo Pricing do time publica o preço de modelo por Kafka e o Instrument Manager só consome, no mesmo padrão dos sistemas de estratégia. Sem motor de curva próprio.

*Descartado:* Construir o cálculo de curva e as séries de indexadores no Instrument Manager.

*Trade-off:* Depende do Pricing publicar um contrato estável, mas evita duplicar um cálculo que já existe.

## Data Lake como consumidor

O lake do negócio lê os eventos do Instrument Manager para relatórios e oportunidades. O Instrument Manager é a fonte de tudo.

*Descartado:* Um lake paralelo, alimentado direto pelas fontes.

*Trade-off:* Evita dados misturados e sem resolução de identidade nos relatórios.

## Prateleira como faceta

A visibilidade na prateleira (isPublic) e a aprovação de publicação ficam em uma faceta Shelf, ligada ao instrumento por referência, e não no cadastro.

*Descartado:* Guardar isPublic no registro consolidado ou esconder o que está fora da prateleira.

*Trade-off:* O cadastro continua completo (posições e estratégias podem usar ativos fora da prateleira) e os consumidores filtram por shelf.

## Segurar a mudança em vez de publicar valor duvidoso

Em conflito crítico, o valor atual permanece, a mudança fica em hold por grupo de campos e a curadoria decide. Instrumento novo com conflito crítico fica em revisão e não é publicado.

*Descartado:* Aplicar o valor da fonte de maior prioridade como provisório.

*Trade-off:* Um dado desatualizado e conhecido é menos nocivo que um dado incoerente. O custo é depender do SLA de curadoria.

## Claims por fonte, registro consolidado derivado

Cada fonte grava claims (campo, valor, fonte, quando observou). O registro consolidado é a projeção da survivorship sobre os claims e pode ser recalculado.

*Descartado:* Gravar só o valor final por campo.

*Trade-off:* Mais armazenamento, mas toda decisão fica explicável e reprocessável.

## Uso interno, aberto a parceiros por desenho

Toda chamada carrega uma audiência (internal ou partner:id) e passa por políticas de autorização por faceta e por universo de instrumentos, desde o primeiro dia.

*Descartado:* Acrescentar segurança de parceiros depois.

*Trade-off:* Um pouco mais de trabalho inicial, mas evita reescrever APIs e o gateway.

## Entrada por contrato de transporte

Toda fonte, inclusive os sistemas de estratégia, implementa o mesmo contrato; broker, REST, arquivo e banco são adaptadores intercambiáveis.

*Descartado:* Fixar um transporte (ex.: só Kafka).

*Trade-off:* Contrato mínimo comum; recursos específicos de cada transporte ficam no adaptador.

## Streaming ao navegador por gateway

Pacote opcional em ASP.NET Core + SignalR assina os tópicos e entrega por WebSocket, com autorização por faceta. O navegador nunca fala com o Kafka.

*Descartado:* Expor Kafka (ou REST Proxy) direto ao front-end.

*Trade-off:* Mais um componente para operar, mas só quem precisa de push no browser o adota.

## Survivorship configurável por campo

Prioridade, frescor e confiança definidos no Source Registry, com override auditado.

*Descartado:* “Última fonte a escrever vence”.

*Trade-off:* Exige curadoria inicial, mas dá resultado explicável.

## Candidate por inbox no PostgreSQL na Fase 0

O Normalizer grava cada `instrument.candidate` numa tabela `candidate_inbox` do PostgreSQL. O Master lê dessa tabela os candidates que ainda não processou. O envelope é o mesmo do tópico `im.instrument.candidate.v1`. É o mesmo padrão que o Normalizer já usa para ler `raw_batches`. Quando o Kafka entrar, só troca o adaptador dos dois lados: o envelope e os hosts não mudam.

O `event_id` do candidate é determinístico, derivado do `batch_id` e do subject. Reprocessar o mesmo lote gera o mesmo id, e a inbox descarta a repetição.

Os itens processados são apagados depois de um prazo configurável (`Master:CandidateInbox:RetentionDays`). Na Fase 0 o prazo fica no appsettings, com padrão seguro no código. Na Fase 1 ele passa para o Registry, junto com as outras retenções. A inbox não é trilha de auditoria: o payload fica no Landing, e o claim aponta para o lote que o originou.

*Descartado:* Fila em memória (o Normalizer e o Master não se falam em processos separados). Kafka local já na Fase 0 (mais um componente para subir e operar só para dev).

*Trade-off:* Os hosts rodam separados com o banco que já existe, e o caminho ponta a ponta deixa de depender do `reproject`. Em troca, o Master consulta a tabela periodicamente (latência de segundos). A entrega é pelo menos uma vez, e a idempotência fica no Master.

## Reprocessamento a partir do Landing com a data do lote

O `reproject` relê o payload imutável do Landing, mapeia de novo e reaplica a survivorship. O "hoje" do mapeador é a data em que o lote foi gravado, e nenhum claim nasce fora do payload.

*Descartado:* Reprocessar com a data corrente, ou a partir dos claims já gravados.

*Trade-off:* Regras que dependem da data (emissão no futuro) dão o mesmo resultado no replay e o comando é idempotente. Mapear um campo novo exige reprocessar os lotes antigos.

## Score de match binário na Fase 0

A cascata de identidade só faz match exato. O candidate sai com score 1 quando resolveu o instrumento e 0 quando ficou pendente.

*Descartado:* Score fracionário por similaridade já na Fase 0.

*Trade-off:* Sem match aproximado não há falso positivo, mas um identificador com erro de digitação vira pendência ou instrumento novo em vez de sugestão para a curadoria.
