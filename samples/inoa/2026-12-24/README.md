# Inoa, certificação, 24/12/2026

Dados de **teste e certificação**: servem para formato e anomalias, não para valores.

Cada arquivo é uma lista de instrumentos, sem o envelope da consulta à API (`docs/spec/07-fonte-inoa.md`, decisão 11). Foram retirados `author`, `lastEditor`, dados bancários e `bookkeeperAccountCode`.

| Arquivo | Registros | Conteúdo | O que exercita |
| --- | --- | --- | --- |
| `debts.json` | 18, de 620 | 2 NTN-B, 1 LFT, CDB, LF, LCA, LCD, CRI, CRA, 2 debêntures, 5 linhas de uma debênture na B3 e 2 do ETF IDKAETF11. Não há LCI | Classe por `type`; mesmo `selicCode` em vencimentos diferentes; taxa e contagem de dias |
| `equities-petr4.json` | 6 | Seis linhas de PETR4, todas `Active` e com o mesmo ISIN | Linha vigente; ticker repetido em `securityID` diferentes |
| `forwards.json` | 4 | Termo de MDNE3, RAIZ98, POMM3 e POMM4 | CFI de ação (`E`) em derivativo; vencimento 2999-12-31; emissão 9999-12-31 com `hasIssueDate` verdadeiro (MDNE3T) |
| `options-petr4.json` | 4 | Duas calls e duas puts de PETR4 | Ativo-objeto em linhas diferentes do mesmo ISIN; strike diferente do código |
| `futures.json` | 9 | IND (2), WIN, BGI, BIT, ISP, CNY, ZAR e CAD | Ativo-objeto que é índice, indicador ou outro futuro |
| `funds.json` | 4, de 8 | Classes de FIF, FIP, FII e FIDC | Símbolo igual ao CNPJ; emissão 1753-01-01; sem ticker nem ISIN |

Só `debts.json` tem spec (`.kiro/specs/fase-2.4-renda-fixa`). Os demais ficam guardados para as próximas.
