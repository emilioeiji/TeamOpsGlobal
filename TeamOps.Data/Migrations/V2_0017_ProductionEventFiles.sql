CREATE TABLE ProductionEventFiles (
    Path TEXT COLLATE NOCASE NOT NULL,
    SectorId INTEGER NOT NULL REFERENCES Sectors(Id) ON DELETE CASCADE,
    Hash TEXT NOT NULL,
    PRIMARY KEY (SectorId, Path)
);

CREATE TRIGGER TR_MachineEvents_InvalidateFileAfterDelete AFTER DELETE ON MachineEvents
BEGIN
    DELETE FROM ProductionEventFiles WHERE SectorId = OLD.SectorId;
END;
