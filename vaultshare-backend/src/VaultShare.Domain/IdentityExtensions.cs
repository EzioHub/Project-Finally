namespace VaultShare.Domain;

public partial class SessionEntity
{
    public bool MfaSatisfied { get; set; }
}

public partial class FactorEntity
{
    public bool IsBackupEligible { get; set; }
    public bool IsBackedUp { get; set; }
}
