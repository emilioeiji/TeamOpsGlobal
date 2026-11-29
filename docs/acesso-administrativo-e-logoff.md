# Acesso administrativo individual e logoff

## Liberar acesso administrativo

Entre como Diretor e abra **Acesso > Editar usuario**. Para perfis **GL, SV e Manager**, a opcao **Acesso administrativo** permite habilitar ou desabilitar a administracao individualmente, mantendo o cargo e os setores atuais. Ela tambem esta disponivel ao cadastrar um usuario.

- GL e superiores podem receber a liberacao. Operador e KL nao podem recebe-la, inclusive por mensagens manipuladas ou alteracao direta que viole as restricoes do banco.
- Somente Diretor concede ou revoga a opcao. Administradores delegados visualizam o estado sem poder modifica-lo.
- A opcao habilita os modulos Administracao e Controle de acesso. As permissoes dos demais modulos continuam na matriz de perfis.
- GL permanece limitado aos setores atribuidos; SV e Manager respeitam a arvore autorizada. O cadastro de usuarios verifica tambem os setores do usuario-alvo, impedindo que uma referencia organizacional ampla exponha usuarios de outros setores.
- Continua proibido administrar usuarios de hierarquia igual ou superior. Assim, um GL administrador pode administrar OP/KL de seu escopo; um SV pode administrar tambem GL de seu escopo.
- Catalogos globais, arvore organizacional e matriz global de permissoes permanecem restritos ao Diretor.
- A alteracao invalida a sessao antiga do usuario e registra a escolha na auditoria. Para reduzir um usuario com acesso administrativo para OP/KL, desmarque a opcao junto com a mudanca de perfil.

A migracao incremental **V2_0016_IndividualAdministrativeAccess.sql** adiciona a escolha individual em `Users.AdminAccessEnabled`. Contas antigas sem uma escolha explicita preservam a matriz de perfil existente: a migracao nao retira o acesso de administradores atuais. Ao salvar a opcao, a escolha individual habilitada/desabilitada passa a prevalecer sobre a matriz para os dois modulos administrativos. O Diretor mantem o acesso global.

## Sair da sessao

O botao **Sair**, no cabecalho da tela inicial, encerra a sessao local e volta para uma nova tela de login. Em japones, o botao aparece como **ログアウト**.

O fluxo para o temporizador de validacao, limpa usuario e setor da memoria, fecha formularios associados e descarta mensagens atrasadas do dashboard anterior. A saida explicita registra `UserLoggedOff` na auditoria quando o banco esta disponivel; falhas de armazenamento nao impedem a saida. Nao altera a senha nem encerra sessoes de outras estacoes.

Sessoes encerradas por alteracao de senha ou acesso tambem voltam ao login. Fechar a janela principal pelo X continua encerrando o programa.

## Validacao automatizada

```powershell
dotnet build TeamOps.sln --no-restore -p:TargetPlatformMoniker=Windows,Version=7.0 -v minimal
dotnet test TeamOps.Tests/TeamOps.Tests.csproj --no-build --no-restore -v minimal
node --test scripts/test-dashboard.cjs scripts/test-individual-admin-ui.cjs
```

Os testes de interface verificam o contrato JavaScript com um DOM simulado; a aparencia e a navegacao no Windows ainda devem ser conferidas no WebView2.
