using System.ComponentModel.DataAnnotations;

namespace Dabbler.Tracker.Domain.Signing;

/// <summary>
/// Configuration for <see cref="SignatureService"/>. The active
/// signing key is persisted as PKCS#8 binary at
/// <see cref="KeyDirectory"/>/<see cref="KeyFileName"/>; any number of
/// retired keys can be listed in <see cref="PreviousKeyFiles"/> and are
/// published alongside the active key so a verifier can resolve signatures
/// by <c>keyId</c> after a rotation.
///
/// Rotation is operator-driven and runs at process restart: drop a new
/// key file into <see cref="KeyDirectory"/>,
/// move the prior active filename into <see cref="PreviousKeyFiles"/>,
/// point <see cref="KeyFileName"/> at the new file, and restart.
/// </summary>
public sealed class SigningOptions
{
    public const string SectionName = "Signing";

    /// <summary>
    /// Directory holding the persisted PKCS#8 private key(s). Relative
    /// paths resolve against the process's current directory. The directory is
    /// created on first use; generated key files are ignored by
    /// .gitignore.
    /// </summary>
    [Required]
    public string KeyDirectory { get; set; } = "keys";

    /// <summary>
    /// File name of the active PKCS#8-encoded ECDSA P-256 private key
    /// under <see cref="KeyDirectory"/>. This is the key new submissions
    /// are signed with.
    /// </summary>
    [Required]
    public string KeyFileName { get; set; } = "signing-key.pkcs8.bin";

    /// <summary>
    /// Optional file names of previously active keys under
    /// <see cref="KeyDirectory"/>. Each is loaded and indexed by
    /// <c>keyId</c> so <see cref="SignatureService.Verify"/> can
    /// validate signatures produced before the most recent rotation.
    /// Empty where there is only one key.
    /// </summary>
    public IList<string> PreviousKeyFiles { get; set; } = new List<string>();
}
