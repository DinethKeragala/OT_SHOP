namespace IdentityService.Application;

/// <summary>Login or refresh failed. The message never says which part was wrong.</summary>
public sealed class AuthenticationFailedException(string message) : Exception(message);

/// <summary>The request clashes with existing data, for example an email that is already registered.</summary>
public sealed class ConflictException(string message) : Exception(message);

/// <summary>The request is invalid. <see cref="Errors"/> is keyed by request field, like model validation errors.</summary>
public sealed class RequestValidationException(IDictionary<string, string[]> errors)
    : Exception("One or more validation errors occurred.")
{
    public IDictionary<string, string[]> Errors { get; } = errors;

    public RequestValidationException(string field, string error) : this(new Dictionary<string, string[]> { [field] = [error] }) { }
}
