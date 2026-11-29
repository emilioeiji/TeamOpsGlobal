-- NULL retains the legacy profile matrix; explicit choices are individual grants/denials.
ALTER TABLE Users ADD COLUMN AdminAccessEnabled INTEGER
    CHECK (AdminAccessEnabled IS NULL OR AdminAccessEnabled IN (0, 1));

CREATE TRIGGER TR_Users_AdminAccess_Insert
BEFORE INSERT ON Users WHEN NEW.AdminAccessEnabled = 1
BEGIN
    SELECT CASE WHEN NOT EXISTS (
        SELECT 1 FROM AccessProfiles WHERE Id=NEW.ProfileId AND HierarchyRank >= 3 AND IsActive=1
    ) THEN RAISE(ABORT, 'Administrative access requires GL or above') END;
END;

CREATE TRIGGER TR_Users_AdminAccess_Update
BEFORE UPDATE OF AdminAccessEnabled, ProfileId ON Users WHEN NEW.AdminAccessEnabled = 1
BEGIN
    SELECT CASE WHEN NOT EXISTS (
        SELECT 1 FROM AccessProfiles WHERE Id=NEW.ProfileId AND HierarchyRank >= 3 AND IsActive=1
    ) THEN RAISE(ABORT, 'Administrative access requires GL or above') END;
END;
