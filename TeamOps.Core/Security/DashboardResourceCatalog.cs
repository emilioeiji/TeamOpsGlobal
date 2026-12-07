namespace TeamOps.Core.Security;

// Only application-owned routes are accepted. Sector configuration never supplies executable destinations.
public sealed record DashboardResource(string ButtonId, string Key, string Route, string Module,
    string Action, string TitlePt, string TitleJp, bool RequiresOperationalIdentity = true);

public static class DashboardResourceCatalog
{
    public static IReadOnlyList<DashboardResource> All { get; } =
    [
        new("btnOperadores", "operators", "open:operadores", ModuleCodes.Operators, PermissionActions.View, "Operadores", "作業者", false),
        new("btnRelatorios", "reports", "open:relatorios", ModuleCodes.Reports, PermissionActions.View, "Relatorios", "レポート"),
        new("btnPresenca", "presence", "open:presence", ModuleCodes.Presence, PermissionActions.View, "Presenca", "出勤"),
        new("btnHaidai", "haidai", "open:haidai", ModuleCodes.Haidai, PermissionActions.View, "Haidai", "配置"),
        new("btnFollowUp", "followup", "open:followup", ModuleCodes.FollowUp, PermissionActions.View, "Acompanhamento", "フォロー"),
        new("btnTasks", "tasks", "open:tasks", ModuleCodes.Tasks, PermissionActions.View, "Tasks", "タスク"),
        new("btnMasterCard", "mastercard", "open:mastercard", ModuleCodes.MasterCard, PermissionActions.View, "MasterCard", "MasterCard"),
        new("btnProduction", "production", "open:production", ModuleCodes.Production, PermissionActions.View, "Producao", "生産"),
        new("btnAplDh", "aplDh", "open:apldh", ModuleCodes.Production, PermissionActions.View, "Produção APL-DH", "生産 APL-DH"),
        new("btnHikitsugui", "hikitsuguiCreate", "open:hikitsugui", ModuleCodes.Hikitsugui, PermissionActions.Create, "Hikitsugui", "引継ぎ"),
        new("btnHikitsuguiLeaderRead", "hikitsuguiRead", "open:hikitsugui_read", ModuleCodes.Hikitsugui, PermissionActions.View, "Leitura Hikitsugui", "引継ぎ閲覧"),
        new("btnSobraDePeca", "sobraDePeca", "open:sobradepeca", ModuleCodes.SobraDePeca, PermissionActions.View, "Sobra de Peca", "製品残り"),
        new("btnPR", "prcl", "open:pr", ModuleCodes.PrCl, PermissionActions.Create, "PR", "PR"),
        new("btnCL", "prcl", "open:cl", ModuleCodes.PrCl, PermissionActions.Create, "CL", "CL"),
        new("btnYukyu", "paidleave", "open:yukyu", ModuleCodes.PaidLeave, PermissionActions.View, "Todoke / Yukyu", "届出・有休"),
        new("btnAdmin", "organizationAdmin", "open:admin", ModuleCodes.Organization, PermissionActions.Administer, "Administracao", "管理", false),
        new("btnAccessControl", "accessControl", "open:accesscontrol", ModuleCodes.AccessControl, PermissionActions.Administer, "Controle de acesso", "アクセス管理", false)
    ];

    public static bool IsGlobal(string module) => module is ModuleCodes.Organization or ModuleCodes.AccessControl or ModuleCodes.Dashboard;
    public static bool IsCommon(string module) => module != ModuleCodes.Production && module != ModuleCodes.SobraDePeca;
    public static IReadOnlyList<DashboardResource> ConfigurableModules { get; } = All
        .Where(item => !IsGlobal(item.Module)).DistinctBy(item => item.Module).ToArray();
}
