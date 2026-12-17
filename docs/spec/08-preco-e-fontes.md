# Preço e fontes

## Papéis das fontes

| Fonte | Papel | Escopo padrão | Observação |
| --- | --- | --- | --- |
| Inoa | Cadastro, identificadores, termos, classificação e prateleira | Cadastro de todas as classes: Active. Preço de fechamento: Shadow | Fonte única de cadastro. O `lastClosingPrice` entra como observação Shadow para validar e comparar (Fase 2); nunca vira preço vigente. |
| Nelogica | Market data | Preço: Active. Cadastro: Off | O mapeador de cadastro existe e pode ser ligado por campo. |
| Pricing externo | Preço de modelo (PU) e enriquecimento | Preço com base Model: Active | Publica por Kafka. Calcula curva e preço; o Instrument Manager só consome. |
| Base de Preços (Bloomberg, B3, modelo) | Preço opcional | Preço: Shadow | Entra quando houver necessidade. |
| Sistemas da corretora (operações estruturadas, termo) | Produtos relacionados | Faceta `relatedProducts`: Active | Related Products Linker, pelo contrato genérico. |
| B3, arquivos públicos de empréstimo de ativos | Produto relacionado `SecuritiesLending` (BTC) | Faceta `relatedProducts`: Active | Arquivo baixado à mão; a B3 veda coleta automatizada. Direitos de uso a confirmar. |
| Fonte nova | Qualquer | Começa em Shadow | Ativada por alvo depois de comparar com as demais. |

O Data Lake do negócio é consumidor: lê os tópicos `im.*` (cadastro consolidado, preço vigente e facetas) para relatórios e oportunidades de produtos. O Instrument Manager é a fonte de tudo, e o lake não escreve de volta.

## Fonte de faceta externa

O Pricing externo, os sistemas de produtos relacionados e futuros provedores (ratings, pesquisa, risco) seguem o mesmo padrão. Eles publicam por qualquer transporte, o Instrument Manager resolve o instrumento pelo identificador (referência pendente se ele ainda não existe) e atualiza a faceta. Uma faceta nova é registrada no Registry (nome, versão do schema, dono e escopo de autorização) e fica disponível em `include=faceta`. O Related Products Linker e o Pricing são as primeiras instâncias do padrão (Fase 2).

```
public interface IFacetMapper
{
    string Facet { get; }
    string Format { get; }
    IAsyncEnumerable<FacetUpdate> MapAsync(RawEnvelope raw, CancellationToken ct);
}

public sealed record FacetUpdate(
    string Facet, IdentifierRef Instrument, JsonElement Payload,
    DateTimeOffset ObservedAt, string? RunId);
```

## Preço: seleção e divergência

Para dados cadastrais, a survivorship já trata conflito (Held, Pending e curadoria). Para preço, o desenho era só a Nelogica e não tinha tratamento. Preço é uma série de observações, e fontes diferentes podem divergir de forma legítima (base de mercado ou de modelo, horário, metodologia). Por isso o tratamento é outro:

1. **Validação por observação.** Valor zero ou sentinela, moeda errada, horário no futuro, defasagem acima do máximo e variação contra o último preço acima de um limiar marcam a observação como `Suspect`. Ela fica guardada e nunca vira o preço vigente. Exemplo: o WIN a 5 pontos no payload do Inoa.
2. **Seleção por política.** Para cada classe e tipo de preço, uma lista ordenada de fonte e base, com idade máxima. O preço vigente é o primeiro elegível e não suspeito. A resposta traz fonte, base, AsOf e um marcador de defasagem.
3. **Divergência entre fontes.** Observações elegíveis do mesmo instrumento, tipo e data são comparadas. Acima do limiar leve, alerta e marca o preço. Acima do limiar duro, mantém o último preço bom (`HoldLastGood`) e abre ocorrência na Quality. Um preço mantido vira defasado ao passar da idade máxima e depois indisponível, nunca fica para sempre.
4. **Mercado contra modelo.** A diferença entre preço de mercado e de modelo não é erro. Vira métrica com limiar próprio, útil para risco.
5. **Mudança de patamar.** Um valor absurdo isolado (10,00 → 1000,00) só fica suspeito. Se a fonte prioritária mantém o novo patamar de forma consistente, abre ocorrência para a curadoria aceitar o patamar ou manter o preço atual.
6. **Fechamento derivado.** Enquanto a fonte de mercado só manda o último preço, o Close do dia é o último Last válido no corte de cada dia de pregão, marcado como derivado.
7. **Eventos.** A mudança do preço vigente sai em `price.updated` no `im.price.v1` e o fechamento em `price.eod`. `price.suspect-detected`, `price.divergence-detected` e `price.level-change-detected` vão para o `im.dq.v1`, porque o consumidor é a Quality e o `im.price.v1` tem volume alto (Fase 2).

## Escopo e ajuste por fonte

| Item | O que controla |
| --- | --- |
| Alvos (Targets) | Facetas, caminhos e classes de ativo que a fonte pode afetar. Ex.: a Nelogica só a faceta de preço. |
| Modo | Active, Shadow ou Off por alvo. Shadow ingere e compara, sem alterar o registro nem o preço vigente. |
| Ajustes por campo ou tipo de preço | Prioridade, idade máxima, tolerância, confiança mínima e criticidade. |
| Tabelas de tradução | Tipos de instrumento, bolsas, status e tipos de preço, versionadas. |
| Limiares de preço | Variação máxima e divergência leve e dura, por classe de ativo. |
| Landing | Retenção e amostragem por fonte. |
| Operação | Desligar uma fonte ou um alvo de imediato, com auditoria. Simular uma política nova sobre o histórico antes de ativar. |

Precedência dos alvos (`ScopeDecider`): vale o alvo mais específico que cobre o claim. Primeiro o prefixo de caminho mais longo (casado por segmento: `issuer` cobre `issuer.cnpj`, não `issuerName`; sem prefixo vale o registro inteiro), depois o alvo que cita a classe sobre o que vale para todas. Empate fica com o modo mais restritivo (Off, depois Shadow). Sem alvo que cubra, Off.

O Normalizer descarta o que está fora do escopo (contado em métrica), mas o dado bruto fica no Landing, então ligar um alvo depois vale também para o histórico. Uma fonte nova começa em Shadow, é comparada com as demais e passa a Active por alvo. Exemplo: a Nelogica tem o cadastro em Off. Se o Inoa vier sem o CNPJ do emissor, liga-se só esse campo em Shadow, compara-se e ativa-se.
