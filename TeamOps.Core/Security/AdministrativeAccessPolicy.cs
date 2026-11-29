namespace TeamOps.Core.Security;

public static class AdministrativeAccessPolicy
{
    public static bool IsAdministrativeModule(string module) => module is ModuleCodes.Organization or ModuleCodes.AccessControl;

    // Null preserves the existing profile matrix for accounts without an individual choice.
    public static bool? GetOverride(UserAccessContext context, string module, string action)
    {
        if (!IsAdministrativeModule(module)) return null;
        if (!PermissionActions.All.Contains(action) || context.HierarchyRank < 3) return false;
        if (context.HierarchyRank == 6) return true;
        return context.AdminAccessEnabled;
    }
}
