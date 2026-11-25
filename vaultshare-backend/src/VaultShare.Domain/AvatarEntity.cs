namespace VaultShare.Domain;
public sealed class AvatarEntity : Entity
{
    public Guid UserId { get; set; }
    public string ObjectKey { get; set; } = "";
    public string ObjectVersionId { get; set; } = "";
}
