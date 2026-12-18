namespace EmailService;

internal static class BrevoIdempotencyHeader
{
    private const string HeaderName = "Idempotency-Key";

    public static void Send(
        IDictionary<string, string> defaultHeaders,
        string? idempotencyKey,
        Action send)
    {
        ArgumentNullException.ThrowIfNull(defaultHeaders);
        ArgumentNullException.ThrowIfNull(send);

        var hadExistingHeader = defaultHeaders.TryGetValue(HeaderName, out var existingHeader);
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            defaultHeaders.Remove(HeaderName);
        }
        else
        {
            defaultHeaders[HeaderName] = idempotencyKey;
        }

        try
        {
            send();
        }
        finally
        {
            if (hadExistingHeader)
            {
                defaultHeaders[HeaderName] = existingHeader!;
            }
            else
            {
                defaultHeaders.Remove(HeaderName);
            }
        }
    }
}
