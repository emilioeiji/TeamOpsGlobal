namespace TeamOps.Core.Security
{
    public sealed class UserSession
    {
        public UserSession(UserAccessContext access, IReadOnlyList<SectorAccessOption> sectors, int? previousSectorId = null)
        {
            Access = access;
            Sectors = sectors;
            SelectedSectorId = previousSectorId ?? (sectors.Count == 1 ? sectors[0].Id : null);
        }

        public UserAccessContext Access { get; }
        public IReadOnlyList<SectorAccessOption> Sectors { get; }
        public bool CanUseAggregateScope => Sectors.Count > 1;
        public int? SelectedSectorId { get; private set; }

        public void SelectSector(int? sectorId)
        {
            if (!sectorId.HasValue)
            {
                if (!CanUseAggregateScope)
                    throw new UnauthorizedAccessException("A seleção de todos exige mais de um setor autorizado.");
                SelectedSectorId = null;
                return;
            }

            if (!Access.AuthorizedSectorIds.Contains(sectorId.Value))
                throw new UnauthorizedAccessException("Setor fora do escopo autorizado.");

            SelectedSectorId = sectorId.Value;
        }
    }
}
