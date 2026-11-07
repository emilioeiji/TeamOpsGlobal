-- Cadastro de operadores separado da administracao da arvore organizacional.
-- GL e perfis superiores podem consultar, cadastrar e editar operadores dentro
-- do proprio escopo setorial. Exclusao permanece restrita a MA e Diretor.
INSERT OR REPLACE INTO ModulePermissions (ProfileId, ModuleCode, ActionCode, IsAllowed)
SELECT Id, 'operators', action.ActionCode, 1
FROM AccessProfiles
CROSS JOIN (
    SELECT 'view' AS ActionCode
    UNION ALL SELECT 'create'
    UNION ALL SELECT 'edit'
) action
WHERE HierarchyRank >= 3;

INSERT OR REPLACE INTO ModulePermissions (ProfileId, ModuleCode, ActionCode, IsAllowed)
SELECT Id, 'operators', action.ActionCode, 1
FROM AccessProfiles
CROSS JOIN (
    SELECT 'delete' AS ActionCode
    UNION ALL SELECT 'administer'
) action
WHERE HierarchyRank >= 5;
