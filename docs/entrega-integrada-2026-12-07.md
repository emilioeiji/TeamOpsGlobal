# TeamOps | Entrega integrada de 7 de dezembro de 2026

## Haidai e exportação

A seleção herdava o setor do painel e restringia o trabalho multissetorial. A troca agora é local aos setores autorizados e verifica edições pendentes. Com edições simultâneas no dia e no mês, resolva ambas antes da troca. A barra foi compactada e o histórico foi reposicionado. A exportação em segundo plano separa líderes escalados dos GLs da linha. Não havia controles próprios de ciclo e cronologia de produção para remover no Haidai desta versão.

Para Relief, F2 ou duplo clique permite escolher o local. A transferência exige confirmação, verifica permissões e versão da origem e atualiza escala e movimentos em transação. Setores restritos aparecem como ocupados. Não foi criado histórico independente de transferências.

## Acompanhamento e Todoke

A lista de testemunhas filtrava apenas líderes. Agora inclui operadores ativos do turno e setor, prioriza líderes e permite localizar por nome ou FJ. A busca de Todoke alterava implicitamente a seleção dos concluídos. O filtro de situação agora é explícito e abre nas pendências. Concluídos permitem consulta. A conferência valida a permissão correspondente.

## Presença

A regra anterior perdia o dia inteiro em saídas parciais e agregava percentuais sem ponderação. O cálculo usa minutos previstos, movimentos, corte pelo horário atual e união de pausas. Yukyu previsto recebe crédito separado do tempo trabalhado. Em exemplo sintético de dois dias líquidos de 11 horas com saída duas horas antes em um deles, o resultado passa de 50% para 20/22 = 90,91%. As 11 horas são do exemplo. Sem horário válido para ocorrência parcial, o crédito pode ficar zerado. Validar escalas sem confirmação, domingos, Shukkin, Yukyu e viradas do Yakin na unidade.

## Produção e gerência

A janela móvel podia repetir dias no relatório e as máquinas compartilhadas podiam inflar a atribuição individual. A consulta gerencial usa um dia por iteração, filtros de linha e operador e denominadores ponderados. O rateio por cobertura entre operadores simultâneos é estimado. Conferir DAD e G-Bareru com registros de Souza e Sakamoto, totais por turno, eventos em períodos longos e desempenho em rede. Não houve aferição de carga na fábrica.

## APL-DH

O novo monitor importa UTF-8 e CP932, preserva campos originais e consolida os lotes por Batch da coluna 7 e processo. O último lote concluído define o horário do grupo completo antes dos filtros. Grupos incompletos ficam em andamento e responsáveis ambíguos requerem revisão. A escala gera alertas de divergência. O relatório gerencial abre a consulta específica, sem somar Bati à produção de máquinas. Bati/h usa o intervalo observado. Metas e tendências de referência ainda precisam de dados da unidade.

A migração 18, incorporada em TeamOps.Data.dll, cria AplDhLots e AplDhImports. A gravação transacional usa setor, Batch, lote e passagem para evitar duplicações. Validar com dh.dat e Excel originais a contagem de Bati, Pads, responsáveis Relief, fotos, Batuake e horários. Os testes usaram amostras sintéticas, inclusive 3.001 lotes. Validar também leitura concorrente no compartilhamento UNC.

## Configuração local

Mescle as chaves de TeamOps.UI/App.config na configuração ativa, preservando os caminhos e valores locais.

- AttendanceBreaksHirukin e AttendanceBreaksYakin começam vazias. Informe intervalos reais HH:mm-HH:mm separados por vírgula. Sem horários configurados não há desconto automático de pausas.
- AplDhDirectory recebe a pasta local ou UNC. AplDhFileName começa com dh.dat. AplDhSectorCode ausente ou vazio usa APL. A produção desse setor fica disponível por padrão, respeitando bloqueios explícitos e permissões do perfil. Ao selecionar APL, o botão Produção abre diretamente o monitor APL-DH.
- AplDhDayStart e AplDhNightStart começam em 08:35 e 20:35.
- AplDhBatuakeEvent e AplDhBatuakeOperatorIndex ficam vazias até confirmar o evento Rack, OvenIn ou OvenOut e o índice do responsável entre 18, 22, 25 e 28. Até lá Batuake fica sem contagem.

## Verificação e atualização da instalação de testes

Compilação Debug da solução com .NET 9 e destino Windows 7.0, zero erros e zero avisos. Passaram 150 testes .NET e 6 testes do painel. A sintaxe dos scripts alterados foi verificada. O Edge com comunicação simulada foi exercitado nas larguras 1280, 1480, 1920 e 3840. Isso não cobre a operação completa no WebView2 da estação.

1. Feche os clientes. Faça cópia da instalação, configuração e banco com todos os clientes desconectados. Use uma cópia isolada do banco e confira os caminhos antes de abrir.
2. Sobre uma instalação equivalente da mesma versão base, copie os arquivos abaixo preservando subpastas. Mantenha dependências instaladas, configuração e dados. Mescle as chaves acima.
3. Abra um cliente, confira a migração 18 e os dados anteriores. Teste perfis autorizados e restritos, troca de setor, exportação, presença e reimportação. Só depois libere outros clientes. Para reverter, feche todos e restaure a cópia completa da instalação e do banco de testes.

### Arquivos para substituição ou inclusão

- ui/production-monitor/index.html
- TeamOps.UI.exe
- TeamOps.UI.dll
- TeamOps.UI.deps.json
- TeamOps.UI.runtimeconfig.json
- TeamOps.Core.dll
- TeamOps.Data.dll
- Sql/paidleave/select_all_by_shift.sql
- ui/apl-dh/app.js
- ui/apl-dh/index.html
- ui/apl-dh/style.css
- ui/dashboard/index.html
- ui/follow-up/app.js
- ui/follow-up/index.html
- ui/haidai/app.js
- ui/haidai/index.html
- ui/haidai/style.css
- ui/operator-manager-report/app.js
- ui/paidleave/app.js
- ui/paidleave/index.html
- ui/presence-report/app.js
- ui/production-management-report/app.js
- ui/production-management-report/index.html

## Fontes e testes desta entrega

- TeamOps.Core/Common/AttendanceMinutes.cs
- TeamOps.Core/Security/DashboardResourceCatalog.cs
- TeamOps.Data/Db/DbInitializer.cs
- TeamOps.Data/Forms/Models/ProductionMonitorDtos.cs
- TeamOps.Data/Migrations/V2_0018_AplDh.sql
- TeamOps.Data/Security/DashboardAccessService.cs
- TeamOps.Data/Services/AplDhParser.cs
- TeamOps.Data/Services/AplDhService.cs
- TeamOps.Data/Services/AttendanceSchedule.cs
- TeamOps.Data/Services/HaidaiHtmlRenderer.cs
- TeamOps.Data/Services/HaidaiModuleService.cs
- TeamOps.Data/Services/ProductionAnalyticsService.cs
- TeamOps.Data/Sql/paidleave/select_all_by_shift.sql
- TeamOps.Data/TeamOps.Data.csproj
- TeamOps.Tests/AplDhTests.cs
- TeamOps.Tests/CleanInstallationTests.cs
- TeamOps.Tests/DashboardSectorAccessTests.cs
- TeamOps.Tests/PaidLeaveAuthorizationTests.cs
- TeamOps.Tests/ProductionManagementComparisonTests.cs
- TeamOps.Tests/ReliefAndAttendanceTests.cs
- TeamOps.Tests/SchemaV2Tests.cs
- TeamOps.Tests/TeamOps.Tests.csproj
- TeamOps.UI/App.config
- TeamOps.UI/Forms/AplDhForm.cs
- TeamOps.UI/Forms/FormDashboardHtml.cs
- TeamOps.UI/Forms/FormPaidLeaveTracking.cs
- TeamOps.UI/Forms/HTMLFormFollowUp.cs
- TeamOps.UI/Forms/HTMLFormHaidai.cs
- TeamOps.UI/Forms/HTMLFormPresenceReport.cs
- TeamOps.UI/Forms/HTMLFormProductionManagementReport.cs
- TeamOps.UI/Services/OperatorManagerReportService.cs
- TeamOps.UI/Services/ProductionManagementReportService.cs
- TeamOps.UI/TeamOps.UI.csproj
- TeamOps.UI/ui/apl-dh/app.js
- TeamOps.UI/ui/apl-dh/index.html
- TeamOps.UI/ui/apl-dh/style.css
- TeamOps.UI/ui/dashboard/index.html
- TeamOps.UI/ui/follow-up/app.js
- TeamOps.UI/ui/follow-up/index.html
- TeamOps.UI/ui/haidai/app.js
- TeamOps.UI/ui/haidai/index.html
- TeamOps.UI/ui/haidai/style.css
- TeamOps.UI/ui/operator-manager-report/app.js
- TeamOps.UI/ui/paidleave/app.js
- TeamOps.UI/ui/paidleave/index.html
- TeamOps.UI/ui/presence-report/app.js
- TeamOps.UI/ui/production-management-report/app.js
- TeamOps.UI/ui/production-management-report/index.html
