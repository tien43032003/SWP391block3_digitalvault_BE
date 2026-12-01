namespace DigitalVault.BLL.Exceptions;

public abstract class AppException : Exception
{
    public int StatusCode { get; }

    protected AppException(int statusCode, string message) : base(message)
    {
        StatusCode = statusCode;
    }
}

public sealed class BadRequestException : AppException
{
    public BadRequestException(string message) : base(400, message) { }
}

public sealed class UnauthorizedException : AppException
{
    public UnauthorizedException(string message = "Unauthorized access.") : base(401, message) { }
}

public sealed class ForbiddenException : AppException
{
    public ForbiddenException(string message = "You do not have permission to perform this action.") : base(403, message) { }
}

public sealed class NotFoundException : AppException
{
    public NotFoundException(string message) : base(404, message) { }
}

public sealed class ConflictException : AppException
{
    public ConflictException(string message) : base(409, message) { }
}
