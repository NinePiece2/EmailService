using System.Text.Json;
using EmailService.Models;
using Microsoft.Extensions.Logging;
using SolaceSystems.Solclient.Messaging;

namespace EmailService;

internal sealed class SolaceMessageConsumer : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan ConnectionRetryDelay = TimeSpan.FromSeconds(3);

    private readonly SolaceOptions options;
    private readonly Action<QueuedEmailMessage> messageHandler;
    private readonly Action<Exception> errorHandler;
    private readonly ILogger<SolaceMessageConsumer> logger;
    private IContext? context;
    private ISession? session;
    private IFlow? flow;
    private bool factoryInitialized;

    public SolaceMessageConsumer(
        SolaceOptions options,
        Action<QueuedEmailMessage> messageHandler,
        Action<Exception> errorHandler,
        ILogger<SolaceMessageConsumer> logger)
    {
        this.options = options;
        this.messageHandler = messageHandler;
        this.errorHandler = errorHandler;
        this.logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        ValidateOptions();
        cancellationToken.ThrowIfCancellationRequested();

        ContextFactory.Instance.Init(new ContextFactoryProperties
        {
            SolClientLogLevel = SolLogLevel.Warning
        });
        factoryInitialized = true;

        context = ContextFactory.Instance.CreateContext(new ContextProperties(), null);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                ConnectAndBindQueue();
                return;
            }
            catch (Exception exception) when (exception is OperationErrorException or SolaceConnectionException)
            {
                logger.LogWarning(
                    exception,
                    "Solace connection attempt failed. Retrying in {RetryDelay}.",
                    ConnectionRetryDelay);
            }

            await Task.Delay(ConnectionRetryDelay, cancellationToken);
        }
    }

    private void ConnectAndBindQueue()
    {
        context ??= ContextFactory.Instance.CreateContext(new ContextProperties(), null);
        session?.Dispose();
        session = context.CreateSession(new SessionProperties
        {
            Host = options.Host,
            VPNName = options.VPNName,
            UserName = options.Username,
            Password = options.Password,
            ConnectRetries = 0,
            ReconnectRetries = -1,
            SSLValidateCertificate = true,
            SSLTrustStoreDir = options.TrustStoreDirectory
        }, (_, args) => args.Message.Dispose(), OnSessionEvent);

        ReturnCode connectResult;
        try
        {
            connectResult = session.Connect();
        }
        catch
        {
            session.Dispose();
            session = null;
            throw;
        }

        if (connectResult != ReturnCode.SOLCLIENT_OK)
        {
            session.Dispose();
            session = null;
            throw new SolaceConnectionException(connectResult);
        }

        try
        {
            var queue = ContextFactory.Instance.CreateQueue(options.QueueName);
            flow = session.CreateFlow(
                new FlowProperties
                {
                    AckMode = MessageAckMode.ClientAck,
                    WindowSize = 1,
                    RequiredOutcomeFailed = true
                },
                queue,
                null,
                OnMessage,
                OnFlowEvent);
        }
        catch
        {
            session.Dispose();
            session = null;
            throw;
        }

        logger.LogInformation("Connected to Solace and consuming queue {QueueName}.", options.QueueName);
    }

    private void OnMessage(object? sender, MessageEventArgs eventArgs)
    {
        using var message = eventArgs.Message;
        if (sender is not IFlow sourceFlow)
        {
            logger.LogError("Solace delivered a message without its queue flow.");
            return;
        }

        ProcessPayload(
            message.BinaryAttachment,
            message.ADMessageId,
            messageId =>
            {
                var result = sourceFlow.Ack(messageId);
                if (result != ReturnCode.SOLCLIENT_OK)
                {
                    throw new InvalidOperationException($"Solace message acknowledgement failed with return code {result}.");
                }
            },
            messageId =>
            {
                var result = sourceFlow.Settle(messageId, MessageOutcome.Failed);
                if (result != ReturnCode.SOLCLIENT_OK)
                {
                    throw new InvalidOperationException($"Solace message redelivery request failed with return code {result}.");
                }
            });
    }

    internal void ProcessPayload(
        byte[]? payload,
        long messageId,
        Action<long> acknowledge,
        Action<long> requestRedelivery)
    {
        try
        {
            if (payload is null || payload.Length == 0)
            {
                throw new InvalidOperationException("Received an empty Solace email message.");
            }

            var queuedMessage = JsonSerializer.Deserialize<QueuedEmailMessage>(payload, JsonOptions)
                ?? throw new InvalidOperationException("Received an invalid Solace email message.");
            messageHandler(queuedMessage);
            acknowledge(messageId);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to process Solace email message.");
            try
            {
                requestRedelivery(messageId);
            }
            catch (Exception settleException)
            {
                logger.LogError(settleException, "Failed to request Solace message redelivery.");
            }

            try
            {
                errorHandler(exception);
            }
            catch (Exception alertException)
            {
                logger.LogError(alertException, "Failed to send Solace processing alert.");
            }
        }
    }

    private void OnSessionEvent(object? sender, SessionEventArgs e)
        {
            switch (e.Event)
            {
                case SessionEvent.UpNotice:
                    logger.LogInformation("Solace session up.");
                    break;
                case SessionEvent.ConnectFailedError:
                    logger.LogWarning("Solace connect failed: {Info} (code {Code})", e.Info, e.ResponseCode);
                    break;
                case SessionEvent.DownError:
                    logger.LogError("Solace session down: {Info} (code {Code})", e.Info, e.ResponseCode);
                    break;
                case SessionEvent.Reconnecting:
                    logger.LogWarning("Solace reconnecting. {Info}", e.Info);
                    break;
                case SessionEvent.Reconnected:
                    logger.LogInformation("Solace session reconnected.");
                    break;
                default:
                    logger.LogDebug("Solace session event {Event}: {Info}", e.Event, e.Info);
                    break;
            }
        }

    private void OnFlowEvent(object? sender, FlowEventArgs eventArgs) =>
        logger.LogInformation("Solace queue flow event {Event}: {Info}", eventArgs.Event, eventArgs.Info);

    private void ValidateOptions()
    {
        if (string.IsNullOrWhiteSpace(options.Host) ||
            !options.Host.StartsWith("tcps://", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Solace:Host must be configured as a tcps:// URL.");
        }

        if (string.IsNullOrWhiteSpace(options.VPNName) ||
            string.IsNullOrWhiteSpace(options.Username) ||
            string.IsNullOrWhiteSpace(options.QueueName))
        {
            throw new InvalidOperationException("Solace VPNName, Username, and QueueName must be configured.");
        }

        if (string.IsNullOrWhiteSpace(options.TrustStoreDirectory) ||
            !Directory.Exists(options.TrustStoreDirectory))
        {
            throw new InvalidOperationException("Solace:TrustStoreDirectory must point to a directory containing trusted certificates.");
        }
    }

    private sealed class SolaceConnectionException(ReturnCode returnCode)
        : Exception($"Unable to connect to Solace; return code {returnCode}.");

    public void Dispose()
    {
        flow?.Dispose();
        flow = null;
        session?.Dispose();
        session = null;
        context?.Dispose();
        context = null;
        if (factoryInitialized)
        {
            ContextFactory.Instance.Cleanup();
            factoryInitialized = false;
        }
    }
}
