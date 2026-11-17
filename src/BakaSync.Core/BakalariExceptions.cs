namespace BakaSync.Core;

public class BakalariException : Exception
{
    public BakalariException(string message) : base(message)
    {
    }

    public BakalariException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>Credentials, access token or refresh token were rejected.</summary>
public sealed class BakalariAuthenticationException : BakalariException
{
    public BakalariAuthenticationException(string message) : base(message)
    {
    }

    public BakalariAuthenticationException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>A non-authentication HTTP/API error.</summary>
public sealed class BakalariApiException : BakalariException
{
    public BakalariApiException(string message, int? statusCode = null, bool isTransient = false)
        : base(message)
    {
        StatusCode = statusCode;
        IsTransient = isTransient;
    }

    public int? StatusCode { get; }

    public bool IsTransient { get; }
}

/// <summary>Transport-level failure (DNS, TLS, timeout, offline).</summary>
public sealed class BakalariNetworkException : BakalariException
{
    public BakalariNetworkException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>The server returned a payload that could not be interpreted.</summary>
public sealed class BakalariProtocolException : BakalariException
{
    public BakalariProtocolException(string message) : base(message)
    {
    }

    public BakalariProtocolException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
