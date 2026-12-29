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

*Revista por "Produto, componente e oferta" (Fase 2.3): guarda-se uma cópia da operação e da oferta. Continua valendo não consultar o sistema de origem.*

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

O lake do negócio lê o que o Instrument Manager publica para ele, em tópicos próprios (ver "Tópicos próprios para o Data Lake"), para relatórios e oportunidades. O Instrument Manager é a fonte de tudo.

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

## Cada host migra o próprio schema

Landing, Normalizer e Master compartilham o PostgreSQL, mas cada um aplica só o diário que lhe cabe. O Normalizer é dono de `schema_migrations` (identidade) e de `normalizer_schema_migrations`. O Master espera essas versões, e a do Landing, antes de aplicar `master_schema_migrations`. A migração pega `pg_advisory_xact_lock` no nome do diário, para duas réplicas do mesmo host não criarem as mesmas tabelas juntas.

*Descartado:* O Master aplicar também identidade e Normalizer para a ordem de subida não importar. Job único de migração no pipeline, fora do processo do host.

Com Landing, Normalizer e Master no `worker`, a ordem de registro dos módulos garante a espera. O desenho continua o mesmo, para um módulo poder sair do processo.

*Trade-off:* Deploy independente deixa de misturar DDL de outro serviço. Em troca, o Master não fica pronto enquanto Landing e Normalizer não tiverem migrado. Migração de identidade entra em expand/contract: o Normalizer publica primeiro.

## Candidate por inbox no PostgreSQL na Fase 0

O Normalizer grava cada `instrument.candidate` numa tabela `candidate_inbox` do PostgreSQL. O Master lê dessa tabela os candidates que ainda não processou. O envelope é o mesmo do tópico `im.instrument.candidate.v1`. É o mesmo padrão que o Normalizer já usa para ler `raw_batches`. Quando o Kafka entrar, só troca o adaptador dos dois lados: o envelope e os hosts não mudam.

O `event_id` do candidate é determinístico, derivado do `batch_id` e do subject. Reprocessar o mesmo lote gera o mesmo id, e a inbox descarta a repetição.

Os itens processados são apagados depois de um prazo configurável. Na Fase 0 o prazo ficava no appsettings (`Master:CandidateInbox:RetentionDays`). Na Fase 1 ele está no Registry, em `RetentionPolicy.CandidateInboxDays`, junto com as outras retenções, com o mesmo padrão de 7 dias no código (`0` guarda tudo); a chave do appsettings deixou de existir. A inbox não é trilha de auditoria: o payload fica no Landing, e o claim aponta para o lote que o originou.

*Descartado:* Fila em memória (o Normalizer e o Master não se falam em processos separados). Kafka local já na Fase 0 (mais um componente para subir e operar só para dev).

*Trade-off:* Os hosts rodam separados com o banco que já existe, e o caminho ponta a ponta deixa de depender do `reproject`. Em troca, o Master consulta a tabela periodicamente (latência de segundos). A entrega é pelo menos uma vez, e a idempotência fica no Master.

## Payload bruto endereçado pelo hash

O objeto do Landing se chama só pelo SHA-256 do conteúdo, no disco e no S3 (`s3://<bucket>/<hash>`). Fonte, lote e horário ficam em `raw_batches`. Quem apaga é o job de retenção, que conhece os lotes.

*Descartado:* Prefixos por fonte, data e hora com lifecycle por fonte no S3. O lifecycle só olha a idade e apagaria o último lote de uma chave ou um lote citado por claim vigente. O mesmo conteúdo também seria gravado mais de uma vez.

*Trade-off:* Repetir o payload não custa armazenamento e a gravação é idempotente. Em troca, listar o bucket não diz de que fonte é o objeto (é preciso consultar `raw_batches`), e não há custo nem regra por fonte no próprio S3.

## Reprocessamento a partir do Landing com a data do lote

O `reproject` relê o payload imutável do Landing, mapeia de novo e reaplica a survivorship. O "hoje" do mapeador é a data em que o lote foi gravado, e nenhum claim nasce fora do payload.

*Descartado:* Reprocessar com a data corrente, ou a partir dos claims já gravados.

*Trade-off:* Regras que dependem da data (emissão no futuro) dão o mesmo resultado no replay e o comando é idempotente. Mapear um campo novo exige reprocessar os lotes antigos.

## Score de match binário na Fase 0

A cascata de identidade só faz match exato. O candidate sai com score 1 quando resolveu o instrumento e 0 quando ficou pendente.

*Descartado:* Score fracionário por similaridade já na Fase 0.

*Trade-off:* Sem match aproximado não há falso positivo, mas um identificador com erro de digitação vira pendência ou instrumento novo em vez de sugestão para a curadoria.

## Kafka na Fase 1, com `raw.*` ainda no PostgreSQL

Na Fase 1 a outbox publica no Kafka, o `instrument.candidate` ganha adaptador Kafka e `dq.*` e `admin` trafegam por tópico. `raw.received` e `raw.stored` continuam nas tabelas do PostgreSQL até o Connectors.Host entrar. A `candidate_inbox` fica como transporte alternativo.

*Descartado:* Manter a Fase 1 sem Kafka (eventos e snapshot só no PostgreSQL e em arquivo), ou levar o Kafka só para os tópicos de saída.

*Trade-off:* Consumidores (Lake, Distribution, Quality) recebem eventos de verdade e o contrato é exercitado de ponta a ponta. Em troca, o ambiente local passa a subir um broker e um registry de schemas.

## Contratos em Avro

Os eventos públicos e o candidate têm schema Avro no Schema Registry, com compatibilidade backward verificada em teste a partir das versões guardadas no repositório. Os records de `Contracts` continuam a referência em C#; valores de campo (`JsonElement`) viajam como string com o JSON.

O registry é o Confluent Schema Registry, com o formato no fio do Confluent, nos ambientes da AWS e no compose local.

*Descartado:* JSON Schema (menor mudança, mas pior para o Lake e o Kafka Connect) e Protobuf. Para o registry, o AWS Glue Schema Registry, que não roda localmente e usa outro formato no fio.

*Trade-off:* Formato compacto e padrão para lakes, com resolução de schema entre versões, e o mesmo registry em todos os ambientes. O custo é manter os `.avsc`, o serializador e o próprio registry.

## Data Lake por tópico e por snapshot

*Revista por "Tópicos próprios para o Data Lake" quanto aos tópicos e ao host.*

O Lake consome tópicos para quase tempo real, e o host DataLake grava um snapshot diário em Parquet no S3 para carga inicial e reconciliação.

*Descartado:* Só tópicos (carga inicial e reconciliação ficariam a cargo do Lake) ou só arquivos (sem quase tempo real).

*Trade-off:* Dois caminhos para manter, mas cada um atende um uso. O snapshot sai do mesmo estado do tópico, então os dois concordam.

*Quando:* a integração com o Lake (snapshot em S3 e contrato com o time do Lake) fica para a Fase 5, a última.

## Quality é dono da issue, não da detecção

O conflito de campo continua detectado pelo Master, que roda a survivorship, e o de identidade pelo Normalizer. Os dois publicam `dq.conflict-detected`. O Quality cria a issue, controla o SLA e publica `dq.resolved`, que o Master (campo) ou o Normalizer (identidade) aplicam.

*Descartado:* O Quality reexecutar a survivorship sobre o `instrument.candidate` para detectar conflitos.

*Trade-off:* Uma só implementação da regra de decisão. O Quality fica mais simples, mas depende dos eventos dos dois produtores.

## Fases 2 e 3 como enriquecimento

*Revista por "Fases em entregas independentes" quanto à ordem: derivativos e eventos corporativos deixam de ser a última fase.*

*Complementada por "Esteira única de enriquecimento": a Fase 2 foi dividida em 2.1, 2.2 e 2.3, e os claims de fonte que não é de cadastro também passam pela esteira.*

O Instrument Manager é o cadastro geral de ativos. Enriquecer é acrescentar o que vem de fora por dois caminhos: claims, quando o dado descreve o instrumento e concorre com o Inoa (ex.: CNPJ vindo da Nelogica), e faceta, quando tem dono, ciclo de vida ou série própria (preço, pricing, produtos relacionados, análises). As fases 2 e 3 entregam a plataforma de faceta e os enriquecedores; derivativos e eventos corporativos, que são cadastro, vão para a última fase.

*Descartado:* Uma Fase 2 que misturasse expansão do cadastro (derivativos, eventos corporativos) com enriquecimento.

*Trade-off:* O valor para quem consulta (ativo com preço e produtos relacionados numa chamada) chega antes. Os derivativos esperam, e um desdobramento sem evento corporativo depende da curadoria de preço.

## Esteira única de enriquecimento

Todo enriquecimento entra por um contrato só e passa por identificação, validação e política de aprovação (`Automatic`, `ManualOnException` ou `Manual`), configurada por tipo, fonte e classe. Sem regra, `Manual`. A validação nunca é dispensada. A fila de aprovação é a da Quality.

*Descartado:* Um caminho por produtor ou por tipo de dado (desenho anterior da Fase 2, com mapeadores, tópicos e hosts próprios para Nelogica, Inoa e B3).

*Trade-off:* Fonte nova é configuração, e o risco fica controlado por aprovação. O custo é uma camada genérica a mais e o trabalho da curadoria nos tipos em `Manual`.

## Pricing e RelatedProducts como bibliotecas do host Enrichment

Os dois começam como bibliotecas com tabelas próprias, carregadas por um host só.

*Descartado:* Um host por tipo desde já.

*Trade-off:* Menos para operar enquanto não há fonte real nem volume. Preço e produto dividem recursos até a separação, que a fronteira no código permite.

## Preço simples primeiro

A Fase 2.2 entrega validação, seleção, defasagem e alerta de divergência entre fontes, com a prioritária vigente até o curador decidir. Mudança de patamar é resolvida pela aprovação do salto. Fechamento derivado e calendário ficam adiados. Substitui as decisões de usar o Inoa como segunda fonte de preço em Shadow e de ter uma ocorrência própria para mudança de patamar.

*Descartado:* O controle completo de preço antes de existir uma fonte real; segurar o último preço bom durante a divergência, que deixaria o preço parado por causa de uma fonte secundária ruim.

*Trade-off:* Entrega mais cedo. Durante uma divergência, o consumidor recebe o preço da prioritária com a marca de divergente e decide se o usa.

## Produto, componente e oferta

O produto relacionado é separado em definição (o que é, no Registry), produto (a operação), componente (a ligação com o instrumento) e oferta (condições comerciais). O sistema de origem é o dono; guardamos uma cópia, sem dado de cliente.

*Descartado:* Um registro único com atributos em JSON e só referência e resumo; um modelo por tipo de produto.

*Trade-off:* Responde o que existe sobre o ativo e o que está à venda. Em troca, guardamos mais dado alheio e dependemos da origem para mantê-lo atual.

## Versão única antes da produção

Até o congelamento da base (marco do roadmap, antes da Fase 5), contratos Avro e schema do banco têm só a primeira versão, alterada no lugar. Mudança que quebra o ambiente local exige zerar os volumes do compose. O checksum da migração no diário impede o host de subir sobre um banco criado por outra versão. Suspende, nesse período, a compatibilidade entre versões do ADR "Contratos em Avro" e o expand/contract do ADR "Cada host migra o próprio schema".

*Descartado:* Versionar desde já, que acumula versões sem ninguém para usá-las. Limpar o banco automaticamente quando diverge, que apagaria dado sem perguntar.

*Trade-off:* Menos arquivos e código sem tratamento de formato antigo. Em troca, a curadoria e a configuração locais se perdem a cada limpeza, e o congelamento precisa acontecer antes do primeiro dado real.

## Listagem resumida no PostgreSQL

A listagem de instrumentos devolve um resumo com link para o registro completo e usa filtros exatos no PostgreSQL. Os campos do resumo são colunas de `instrument_read`, gravadas pelo Master junto com o resto da projeção. O OpenSearch continua como opção para busca por texto com relevância, tolerância a erro de digitação ou contagem por filtro em grande volume.

*Descartado:* OpenSearch desde já, que traz cluster, indexador e consistência eventual sem caso de uso que peça relevância. Listar o registro completo, que lê todos os campos de cada item. Um hash por item, porque `version` já indica mudança publicada.

*Trade-off:* Nenhuma infraestrutura nova e resumo consistente com o registro. Em troca, campo novo no resumo ou no filtro exige coluna e projeção. A busca por trecho (`q`) entrou depois, para a Admin.Web, sem índice nem relevância.

## Proveniência lida no Master

A tela de instrumento da Admin.Web mostra de onde veio cada valor. O Master, dono dos claims, expõe essa leitura (`GET /instruments/{id}/provenance`), e a Query API continua com a lista e o consolidado.

*Descartado:* A Admin.Api ler as tabelas do Master, porque um host não lê o banco de outro. Copiar os claims para o modelo de leitura, que duplicaria a maior tabela a cada projeção.

*Trade-off:* Nenhuma tabela nova e a origem sempre de acordo com o que o Master usa. O endpoint é do módulo Master, mas roda na aplicação `api`, então o processamento não tem porta com autenticação.

## Fases em entregas independentes

A Fase 3 vira seis entregas curtas, derivativos e eventos corporativos passam a ser a Fase 4, independente da 3, e o Data Lake fica por último, como Fase 5. O congelamento da base sai da Fase 3 e vira um marco próprio, antes do Data Lake. O termo negociado em bolsa é instrumento; a operação estruturada de termo é produto.

*Descartado:* Uma Fase 3 única, em que fundos esperariam o formato do Pricing externo. Manter o congelamento no fim da Fase 3, que faria os derivativos pagarem o custo de compatibilidade sem haver consumidor.

*Trade-off:* Cada entrega anda quando tem amostra ou fonte. Em troca, há mais specs para manter, e entregas paralelas podem se cruzar no mapeador do Inoa.

## Tópicos próprios para o Data Lake

Um host próprio lê os tópicos internos, consolida e publica em `im.datalake.*`, um tópico por escopo, com o dado restrito em tópico separado. O acesso é dado por tópico.

*Descartado:* O Lake ler os tópicos internos, que o prenderia aos contratos entre os hosts e daria acesso a mais do que ele precisa. Um tópico por classe, tipo ou campanha, que cria contrato novo a cada pedido.

*Trade-off:* Os tópicos internos mudam sem afetar o Lake, e cada escopo é liberado em separado. Em troca, há um host a mais para operar e dado repetido no Kafka.

## Acesso restrito por tipo de enriquecimento

Um tipo de enriquecimento pode ser lido só por quem tem um perfil de leitura que o libere. O perfil é separado do papel: o papel diz o que a pessoa pode fazer, e o perfil, quais dados restritos ela vê. Os perfis são criados no Admin e ligados a grupos do Cognito/AD. Informação sensível sobre um instrumento ou produto entra como tipo próprio. Desenho em `11-solucao-e-acesso.md`, na Fase 3.6.

*Descartado:* Restrição por campo dentro de um tipo, que exigiria filtrar conteúdo em cada saída. Usar os quatro papéis atuais, que obrigaria a dar poder de curadoria ou aprovação a quem só precisa ver um dado. Um nível único de "restrito", que não separa gerencial de escritório.

*Trade-off:* A regra é uma só e fica no Registry. Em troca, a informação sensível precisa ser separada na origem, e há mais grupos para manter no AD.

## Três aplicações

Os módulos são implantados em três aplicações: `worker` (Landing, Normalizer, Master e Enrichment), `api` (Query API, Admin.Api, Quality e a proveniência do Master) e `web` (Admin.Web). Antes, cada módulo era um host, oito no total. Os projetos, as tabelas, os eventos e as outboxes não mudam. O repositório continua um só, com um `Dockerfile` de um target por aplicação e deploy separado de cada uma. O passo a passo para separar um módulo está em `11-solucao-e-acesso.md`.

*Descartado:* Uma aplicação por módulo, que multiplica pipeline, segredo, conexão com o banco e aprovação sem que o volume peça. Uma aplicação só, em que uma carga pesada de ingestão disputaria CPU e memória com a consulta, e todo deploy do processamento derrubaria a API. Fundir os projetos, que apagaria as fronteiras e encareceria a separação futura.

*Trade-off:* Menos para operar e aprovar. Em troca, os módulos da mesma aplicação escalam, são publicados e falham juntos: memória esgotada no Enrichment para também a ingestão. As rotas administrativas ficam no endereço da consulta, protegidas pelos papéis. A configuração comum é uma só por aplicação.
