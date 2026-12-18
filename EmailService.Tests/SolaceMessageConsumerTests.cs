using System.Text;
using EmailService.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace EmailService.Tests;

public class SolaceMessageConsumerTests
{
    [Fact]
    public void ProcessPayload_DeserializesApiMessageAndAcknowledgesAfterHandling()
    {
        var events = new List<string>();
        QueuedEmailMessage? processedMessage = null;
        using var consumer = CreateConsumer(message =>
        {
            processedMessage = message;
            events.Add("process");
        });

        consumer.ProcessPayload(
            Encoding.UTF8.GetBytes(
                """{"userName":"to@example.com","title":"Notice","ccEmail":"cc@example.com","idempotencyKey":"email-123"}"""),
            42,
            messageId =>
            {
                Assert.Equal(42, messageId);
                events.Add("ack");
            },
            _ => events.Add("redelivery"));

        Assert.NotNull(processedMessage);
        Assert.Equal("to@example.com", processedMessage.UserName);
        Assert.Equal("cc@example.com", processedMessage.CcEmail);
        Assert.Equal("email-123", processedMessage.IdempotencyKey);
        Assert.Equal(["process", "ack"], events);
    }

    [Fact]
    public void ProcessPayload_WhenEmailHandlingFailsRequestsRedeliveryWithoutAcknowledging()
    {
        var processingException = new InvalidOperationException("Brevo unavailable");
        var errors = new List<Exception>();
        var redeliveredMessageIds = new List<long>();
        var acknowledged = false;
        using var consumer = CreateConsumer(
            _ => throw processingException,
            errors.Add);

        consumer.ProcessPayload(
            Encoding.UTF8.GetBytes("""{"userName":"to@example.com"}"""),
            17,
            _ => acknowledged = true,
            redeliveredMessageIds.Add);

        Assert.False(acknowledged);
        Assert.Equal([17], redeliveredMessageIds);
        Assert.Same(processingException, Assert.Single(errors));
    }

    [Fact]
    public void ProcessPayload_WhenPayloadIsInvalidRequestsRedelivery()
    {
        var processed = false;
        var errors = new List<Exception>();
        var redeliveredMessageIds = new List<long>();
        using var consumer = CreateConsumer(
            _ => processed = true,
            errors.Add);

        consumer.ProcessPayload(
            Encoding.UTF8.GetBytes("{"),
            23,
            _ => Assert.Fail("Invalid payload must not be acknowledged."),
            redeliveredMessageIds.Add);

        Assert.False(processed);
        Assert.Equal([23], redeliveredMessageIds);
        Assert.IsType<System.Text.Json.JsonException>(Assert.Single(errors));
    }

    [Fact]
    public void ProcessPayload_WhenAcknowledgementFailsRequestsRedelivery()
    {
        var errors = new List<Exception>();
        var redeliveredMessageIds = new List<long>();
        using var consumer = CreateConsumer(_ => { }, errors.Add);

        consumer.ProcessPayload(
            Encoding.UTF8.GetBytes("""{"userName":"to@example.com"}"""),
            31,
            _ => throw new InvalidOperationException("Ack failed"),
            redeliveredMessageIds.Add);

        Assert.Equal([31], redeliveredMessageIds);
        Assert.Contains("Ack failed", Assert.Single(errors).Message);
    }

    private static SolaceMessageConsumer CreateConsumer(
        Action<QueuedEmailMessage> messageHandler,
        Action<Exception>? errorHandler = null) =>
        new(
            new SolaceOptions(),
            messageHandler,
            errorHandler ?? (_ => { }),
            NullLogger<SolaceMessageConsumer>.Instance);
}
