using System.Text;
using TeamOps.AdminRecovery;
using TeamOps.Data.Security;

if (args.Length is < 1 or > 2 || args.Length == 2 && args[1] != "--inspect")
{
    Console.WriteLine("Uso: TeamOpsAdminRecovery <caminho-do-banco> [--inspect]");
    return 1;
}

try
{
    var recovery = new SingleAdministratorRecovery(args[0]);
    var target = recovery.Inspect();
    Console.WriteLine($"Banco: {recovery.DatabasePath}");
    Console.WriteLine($"Unico administrador ativo: {target.Login}");
    if (args.Length == 2) return 0;
    if (Console.IsInputRedirected)
        throw new InvalidOperationException("Execute em um terminal interativo. A senha nao pode ser passada em argumentos ou arquivos.");

    Console.WriteLine("Feche TeamOps e OperatorApp antes de continuar. Ctrl+C cancela.");
    Console.Write("Nova senha: ");
    var password = ReadPassword();
    PasswordPolicy.DemandStrong(password);
    Console.Write("Confirme a nova senha: ");
    if (password != ReadPassword()) throw new InvalidOperationException("As senhas nao coincidem. Nada foi alterado.");
    var backup = recovery.Reset(target, password);
    Console.WriteLine("Senha redefinida e bloqueio de tentativas removido. Entre com a nova senha.");
    Console.WriteLine($"Backup anterior a alteracao: {backup}");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Recuperacao nao concluida: {ex.Message}");
    return 1;
}

static string ReadPassword()
{
    var result = new StringBuilder();
    while (true)
    {
        var key = Console.ReadKey(intercept: true);
        if (key.Key == ConsoleKey.Enter) { Console.WriteLine(); return result.ToString(); }
        if (key.Key == ConsoleKey.Backspace)
        {
            if (result.Length > 0) result.Length--;
        }
        else if (!char.IsControl(key.KeyChar)) result.Append(key.KeyChar);
    }
}
