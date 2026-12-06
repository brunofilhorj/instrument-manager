# Fluxo e roadmap

## Caminho de um dado, da fonte ao consumidor

1. O Connector busca ou recebe o dado da fonte e publica `raw.received`.
2. O Raw Landing grava o payload bruto com hash e fonte.
3. O Normalizer aplica o mapeamento, resolve a identidade no crosswalk e emite `instrument.candidate`.
4. O Data Quality valida e detecta conflito entre fontes. Casos de risco vão para curadoria.
5. O Master aplica a survivorship por campo, grava a nova versão e emite `instrument.updated` pelo outbox.
6. Pricing, Enrichers e Strategy Linker reagem ao evento e atualizam suas facetas, cada um no seu ritmo.
7. A Query API atualiza o read model e a Distribution publica a mudança aos consumidores.

## Exemplo: opção estruturada

Um desenho de opções estruturadas é aberto no sistema de estratégias e publica `strategy.opened` com as pernas. O Strategy Linker vincula cada opção e o subjacente à estratégia. Quem consultar qualquer um desses instrumentos recebe `strategies: [{id, papel, status}]` na visão enriquecida. Quando a estratégia fecha, o vínculo muda para encerrado e o evento chega aos assinantes.

## Roadmap sugerido

## Fase 0 — esqueleto

Ações, units, BDRs, FIIs, ETFs e CDB. Conector do Inoa, Landing, Normalizer, Master com decisão por campo, Query API e escopo configurável por fonte.

## Fase 1 — confiança e distribuição

Quality e curadoria, retenção de mudanças, Registry e Admin com modo Shadow, eventos e snapshots, e o Data Lake do negócio como consumidor.

## Fase 2 — preço, derivativos e fontes externas

Pricing & Market Data com a Nelogica, seleção e divergência de preço, opções e futuros, eventos corporativos, Strategy Linker e faceta de prateleira.

## Fase 3 — enriquecimento externo e renda fixa ampliada

Pricing externo via Kafka (preço de modelo), debêntures, títulos públicos e fundos completos, enriquecedores de análise e Streaming Gateway opcional.
