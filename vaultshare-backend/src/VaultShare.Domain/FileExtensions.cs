namespace VaultShare.Domain;

public partial class UserEntity
{
    // Temporary re-encryption generations are bounded separately from permanent ownership quota.
    public long RekeyStagingBytes { get; set; }
}
