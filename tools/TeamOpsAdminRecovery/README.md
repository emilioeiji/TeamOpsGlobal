# Recuperacao do unico administrador

Utilitario local para uma instalacao com exatamente um administrador ativo, mesmo que existam outras contas operacionais. Requer acesso de escrita ao arquivo SQLite existente e a sua pasta. Nao faz parte da tela de login e nao modifica perfis nem permissoes.

Feche TeamOps e OperatorApp. No PowerShell, na raiz do repositorio:

```powershell
dotnet run --project tools/TeamOpsAdminRecovery -- "C:\TeamOps\DB\teamops.db"
```

Use o caminho configurado em `DatabasePath` na instalacao que precisa recuperar. O comando mostra o banco e o login encontrado, pede a nova senha e a confirmacao sem exibir os caracteres digitados. A senha segue a politica do sistema: pelo menos seis caracteres, incluindo maiuscula, minuscula e numero. Ctrl+C cancela antes da alteracao.

A ferramenta cria primeiro um backup SQLite consistente ao lado do banco, com nome exclusivo `teamops.db.before-password-reset-....bak`. Se nao conseguir criar o backup, nao redefine a senha. O backup contem os dados do banco e deve ter as mesmas restricoes de acesso do arquivo original.

A redefinicao usa BCrypt, remove o bloqueio por tentativas, invalida sessoes antigas e registra auditoria. Nenhum hash ou senha e impresso. Nao e necessario apagar ou recriar o banco.

Para somente consultar o login, sem alterar o banco:

```powershell
dotnet run --project tools/TeamOpsAdminRecovery -- "C:\TeamOps\DB\teamops.db" --inspect
```

Nao aceita senhas pela linha de comando, arquivos ou entrada redirecionada. Se houver varios administradores ativos, use outro administrador e a opcao Redefinir Senha do controle de acesso. Contas operacionais existentes sao preservadas.
