using System.ComponentModel.DataAnnotations;

namespace Dabbler.Tracker.Shared.Projects;

/// <summary>A project's API token, without its text, which only the issuing answer has.</summary>
public record ApiTokenDto(int Id, string Name, DateTime IssuedAtUtc, DateTime? RevokedAtUtc);

public record IssueApiTokenRequest([Required, StringLength(100)] string Name);

/// <summary>A new token's text. The Api keeps only its hash, so it cannot be shown again.</summary>
public record IssuedApiTokenDto(string Token);

/// <summary>The project that the token of the request is for.</summary>
public record TokenProjectDto(int ProjectId, string Name);
