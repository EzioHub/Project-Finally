using System.Text.Json;

namespace VaultShare.Application.Identity;

public sealed class IdentityOptions
{
    public string Issuer { get; set; } = "VaultShare";
    public string Audience { get; set; } = "VaultShare.Web";
    public string PublicOrigin { get; set; } = "https://localhost:5173";
    public string RpId { get; set; } = "localhost";
    public string[] AllowedOrigins { get; set; } = ["https://localhost:5173"];
    public string SigningKeyPemPath { get; set; } = "";
    public string PreloginSecret { get; set; } = "";
    public string? InitialAdminEmail { get; set; }
    public bool AllowSameOrigin { get; set; }
    public bool DynamicRpId { get; set; }
    public bool PromoteFirstVerifiedUserToAdmin { get; set; }
}

public sealed record RegisterRequest(string Email, string DisplayName, string SaltAuth, string SaltWrap, string Verifier);
public sealed record EmailRequest(string Email);
public sealed record VerifyEmailRequest(string Email, string Code);
public sealed record LoginRequest(string Email, string Verifier, bool RememberDevice = false);
public sealed record LoginMfaRequest(string MfaToken, string Method, string Code, bool RememberDevice = false);
public sealed record WebAuthnOptionsRequest(string MfaToken);
public sealed record WebAuthnLoginRequest(string MfaToken, JsonElement Assertion, bool RememberDevice = false);
public sealed record StepUpRequest(string Action, string Method, string? Code, JsonElement? Assertion);
public sealed record ActionRequest(string Action);
public sealed record RecoveryStartRequest(string Email, string Mode);
public sealed record TokenRequest(string Token);
public sealed record RecoveryCompleteRequest(string Token, string SaltAuth, string SaltWrap, string Verifier,
    string SealedPrivateKey, string? ChallengeAnswer, string? PublicKey, string? SealedRecoveryKey, int? KeyVersion);
public sealed record KeySetupRequest(string PublicKey, string SealedPrivateKey, string SealedRecoveryKey, int KeyVersion);
public sealed record TotpConfirmRequest(string Code, string? Label);
public sealed record CodeRequest(string Code);
public sealed record WebAuthnRegisterRequest(string? Name, JsonElement Attestation);
public sealed record ProfileRequest(string? DisplayName, string? Locale);
public sealed record IdleLockRequest(int Minutes);
public sealed record ChangePasswordRequest(string CurrentVerifier, string SaltAuth, string SaltWrap, string Verifier,
    string SealedPrivateKey, bool SignOutOthers);
public sealed record RewrappedKeyRequest(Guid VersionId, string Wrapped);
public sealed record RotateKeysRequest(string PublicKey, string SealedPrivateKey, string SealedRecoveryKey,
    int KeyVersion, RewrappedKeyRequest[]? Rewrapped);
public sealed record RecoveryKitRequest(string SealedRecoveryKey);
public sealed record RequestDevice(string UserAgent, string IpAddress);
public sealed record SessionIssue(object Body, string RefreshToken, bool Remember, DateTimeOffset RefreshExpiresAt);
public sealed record RefreshIssue(string AccessToken, string RefreshToken, bool Remember, DateTimeOffset RefreshExpiresAt);
