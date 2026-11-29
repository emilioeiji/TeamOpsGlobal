# Tela inicial por setor

A tela inicial combina a permissao do perfil, a disponibilidade do modulo e o setor selecionado. Configurar um recurso nao concede permissao ao usuario. A matriz de permissoes atual continua sendo por perfil; esta alteracao nao cria perfis diferentes por setor.

## Configurar um setor novo

1. Cadastre o setor ativo na arvore organizacional existente.
2. Associe os usuarios e operadores aos setores pelos cadastros atuais. Relief continua podendo ter varios setores.
3. Em **Administracao > Base > Recursos por Setor**, cadastre as excecoes desejadas, selecionando setor, recurso e Habilitado.
4. Para Producao, habilite o recurso explicitamente. Cadastre maquinas e demais dados operacionais conforme o modulo existente.
5. Para Sobra de Peca, associe primeiro o processo em **Processos por Setor**. O recurso exige essa capacidade ativa, mesmo se houver uma excecao Habilitado.
6. Volte a tela inicial: atalhos e pendencias serao recalculados. Alterar o setor tambem atualiza o contexto.

| Recursos | Comportamento sem excecao |
| --- | --- |
| Operadores, Relatorios, Presenca, Haidai, Acompanhamento, Tasks, MasterCard, Hikitsugui, PR/CL, Todoke/Yukyu | Disponiveis nos setores autorizados, sujeitos a permissao e identidade operacional |
| Producao | Exige habilitacao por setor; a migracao preserva setores com capacidades de producao ou maquinas existentes |
| Sobra de Peca | Disponivel apenas no setor com a capacidade ativa `sobra-de-peca` |
| Administracao e Controle de acesso | Seguem suas permissoes administrativas, independentemente da habilitacao operacional por setor |

Uma excecao desabilitada oculta o recurso e bloqueia a autorizacao para aquele modulo/setor. Excluir a excecao restaura o comportamento padrao. PR e CL compartilham o modulo `prcl`; cadastro e leitura de Hikitsugui compartilham a disponibilidade, mantendo permissoes de acao distintas.

As capacidades especificas de importacao e previsao continuam separadas da disponibilidade do modulo. Habilitar Producao em IAS, por exemplo, nao associa um importador do DAD ou G-Bareru a IAS. A restricao de um setor ativo por capacidade especifica foi preservada.

## Escopo e navegacao

- A lista de setores da sessao e reavaliada com as autorizacoes atuais. Setores inativos nao entram nas consultas.
- Usuários com dois ou mais setores podem escolher **Todos os meus setores**, tanto por atribuição quanto por árvore organizacional. Com um setor, a tela abre diretamente nele.
- No consolidado, cada modulo usa a intersecao entre setores autorizados e habilitados. Pendencias identificam o setor.
- O monitor de Produção e os relatórios preservam a seleção do dashboard. Os formulários operacionais de Haidai e Sobra de Peça usam um setor por vez. Quando houver mais de um setor aplicável, a tela pede a escolha e mantém a seleção original do dashboard ao fechar.
- PR e Check List registram o documento no setor responsável. As caixas de seleção dos operadores podem incluir outros setores com permissão de criação. A planilha inclui operadores ativos do setor principal ou de vínculos de relief e lista cada código FJ uma vez.
- Cadastros e consultas operacionais integrados usam o contexto selecionado. O cadastro de operadores preserva a selecao de multiplos setores para relief dentro do escopo autorizado e habilitado.
- Os grupos vazios e indicadores nao aplicaveis ficam ocultos. Falhas de consulta aparecem como informacao indisponivel, sem exibir zero como resultado.
- A ciencia das pendencias e local ao contexto atual. Trocar setor reinicia a apresentacao das pendencias. Respostas de selecoes anteriores sao descartadas.

## Banco e manutencao

A migracao incremental **V2_0015_SectorModuleAvailability.sql** cria a tabela `SectorModuleAvailability`, com uma configuracao por setor/modulo. Ela nao recria o banco, nao altera migracoes anteriores e nao reaplica os valores iniciais nas inicializacoes seguintes. As alteracoes administrativas usam a autorizacao por escopo e a auditoria existentes.

Os destinos permitidos e os requisitos de acesso dos atalhos ficam em `DashboardResourceCatalog`. O JavaScript recebe a disponibilidade calculada pelo backend; mensagens manipuladas tambem sao validadas no recebimento. A autorizacao com setor explicito verifica a disponibilidade; consultas consolidadas usam `AuthorizationService.GetModuleContext`.

Adicionar um setor ou habilitar um recurso existente nao exige alterar o dashboard. Criar um modulo inteiramente novo continua exigindo implementar e registrar seu destino na aplicacao.

## Validacao

```powershell
dotnet test TeamOps.Tests/TeamOps.Tests.csproj --no-restore -v minimal
node --test scripts/test-dashboard.cjs
dotnet build TeamOps.sln --no-restore -p:TargetPlatformMoniker=Windows,Version=7.0 -v minimal
```

O parametro de plataforma no ultimo comando evita a descoberta de SDKs no perfil do Windows em ambientes com acesso restrito. Ele nao altera os arquivos do projeto.

Os testes cobrem disponibilidade, escopo, relief, recursos habilitados em varios setores, mensagens com destinos invalidos, migracao incremental, preservacao de configuracoes, limpeza do contexto e respostas atrasadas. Os testes de DOM sao verificacoes automatizadas do contrato JavaScript; nao substituem uma revisao visual no WebView2.
