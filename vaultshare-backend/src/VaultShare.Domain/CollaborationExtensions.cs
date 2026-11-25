namespace VaultShare.Domain;

public partial class LinkEntity
{
    /// <summary>A rekey replaces the encrypted generation without changing the logical version.</summary>
    public int Generation { get; set; }
}
