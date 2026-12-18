using Xunit;

namespace EmailService.Tests;

public class BrevoIdempotencyHeaderTests
{
    private const string HeaderName = "Idempotency-Key";

    [Fact]
    public void Send_SetsKeyForRequestAndRemovesItAfterward()
    {
        var headers = new Dictionary<string, string>();

        BrevoIdempotencyHeader.Send(headers, "request-123", () =>
            Assert.Equal("request-123", headers[HeaderName]));

        Assert.False(headers.ContainsKey(HeaderName));
    }

    [Fact]
    public void Send_RestoresExistingHeaderAfterRequestFails()
    {
        var headers = new Dictionary<string, string>
        {
            [HeaderName] = "previous"
        };

        Assert.Throws<InvalidOperationException>(() =>
            BrevoIdempotencyHeader.Send(headers, "request-123", () =>
                throw new InvalidOperationException("request failed")));

        Assert.Equal("previous", headers[HeaderName]);
    }

    [Fact]
    public void Send_WithoutKeyDoesNotSendAnExistingHeader()
    {
        var headers = new Dictionary<string, string>
        {
            [HeaderName] = "previous"
        };

        BrevoIdempotencyHeader.Send(headers, " ", () =>
            Assert.False(headers.ContainsKey(HeaderName)));

        Assert.Equal("previous", headers[HeaderName]);
    }
}
