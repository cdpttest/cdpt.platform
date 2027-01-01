namespace CDPT.Authoring.Application.Abstractions;

public sealed record AuthoringUser(string Username, string Role);

public interface IAuthoringAuthService
{
    void Initialize();
    Task<AuthoringUser?> ValidateCredentialsAsync(string username, string password, CancellationToken cancellationToken);
}
