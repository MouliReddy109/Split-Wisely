namespace Finloop.Domain.Exceptions;

public abstract class AppException : Exception
{
    public int StatusCode { get; }
    public string ErrorCode { get; }

    protected AppException(string message, int statusCode, string errorCode) : base(message)
    {
        StatusCode = statusCode;
        ErrorCode = errorCode;
    }
}

public class NotFoundException : AppException
{
    public NotFoundException(string message) : base(message, 404, "NOT_FOUND") { }
}

public class ForbiddenException : AppException
{
    public ForbiddenException(string message = "You do not have permission to perform this action.")
        : base(message, 403, "FORBIDDEN") { }







}

public class UnauthorizedAppException : AppException
{
    public UnauthorizedAppException(string message = "Invalid credentials or expired session.")
        : base(message, 401, "UNAUTHORIZED") { }
}

public class ConflictException : AppException
{
    public ConflictException(string message) : base(message, 409, "CONFLICT") { }
}

public class BusinessRuleException : AppException
{






    public BusinessRuleException(string message, string code = "BUSINESS_RULE_VIOLATION")
        : base(message, 422, code) { }
}