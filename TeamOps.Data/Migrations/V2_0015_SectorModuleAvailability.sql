-- Overrides for shared modules; deliberately independent of process/import ownership.
CREATE TABLE SectorModuleAvailability (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    SectorId INTEGER NOT NULL REFERENCES Sectors(Id) ON DELETE RESTRICT,
    ModuleCode TEXT NOT NULL COLLATE NOCASE,
    IsEnabled INTEGER NOT NULL DEFAULT 1 CHECK (IsEnabled IN (0, 1)),
    UpdatedAt TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
    UNIQUE (SectorId, ModuleCode)
);

-- Preserve existing production installations without enabling process-specific importers on new sectors.
INSERT INTO SectorModuleAvailability (SectorId, ModuleCode, IsEnabled)
SELECT DISTINCT SectorId, 'production', 1 FROM SectorCapabilities
WHERE IsActive = 1 AND FeatureCode LIKE 'production.%'
UNION
SELECT DISTINCT SectorId, 'production', 1 FROM Machines WHERE SectorId IS NOT NULL;
