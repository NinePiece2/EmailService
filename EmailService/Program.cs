using EmailService.Models;
using System.Net.Mail;
using System.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using sibAPI = sib_api_v3_sdk.Api;
using sibClient = sib_api_v3_sdk.Client;
using sibModel = sib_api_v3_sdk.Model;
using Newtonsoft.Json.Linq;

namespace EmailService
{
    internal class Program
    {
        private static ILogger logger = NullLogger.Instance;

        static async Task Main(string[] args)
        {
            using var loggerFactory = LoggerFactory.Create(builder =>
                builder.AddSimpleConsole(options =>
                {
                    options.TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z' ";
                    options.SingleLine = true;
                }));
            logger = loggerFactory.CreateLogger<Program>();

            try
            {
                using var cancellation = new CancellationTokenSource();
                ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
                {
                    eventArgs.Cancel = true;
                    cancellation.Cancel();
                };
                Console.CancelKeyPress += cancelHandler;

                using var consumer = new SolaceMessageConsumer(
                    SolaceOptions.FromConfiguration(),
                    ProcessMessage,
                    exception => SendAlertEmail(exception).GetAwaiter().GetResult(),
                    loggerFactory.CreateLogger<SolaceMessageConsumer>());
                try
                {
                    await consumer.StartAsync(cancellation.Token);
                    await Task.Delay(Timeout.Infinite, cancellation.Token);
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                }
                finally
                {
                    Console.CancelKeyPress -= cancelHandler;
                }
            }
            catch (Exception e)
            {
                logger.LogError(e, "Email service stopped unexpectedly.");
                await SendAlertEmail(e);
            }
        }

        private static void ProcessMessage(QueuedEmailMessage message)
        {
            sendMessagesInEmails(
                message.UserName ?? "",
                message.CcEmail ?? "",
                message.BccEmail ?? "",
                message.Title ?? "",
                message.BodyHtml ?? "",
                string.IsNullOrEmpty(message.CreatedName) ? null : message.CreatedName,
                string.IsNullOrEmpty(message.CreatedEmail) ? null : message.CreatedEmail,
                message.IsSecure == true,
                message.IsImportantTag == true,
                message.IdempotencyKey);
        }

        private static void sendMessagesInEmails(string to, string cc, string bcc, string Title, string BodyHtml, string? fromname, string? fromemail, bool IsSecure = false, bool IsImporantTag = false, string? idempotencyKey = null)
        {
            if (!IsSecure)
            {
                sibModel.SendSmtpEmail mail = new sibModel.SendSmtpEmail();
                mail.Subject = Title;
                mail.HtmlContent = BodyHtml;

                if (!String.IsNullOrEmpty(to))
                {
                    List<sibModel.SendSmtpEmailTo> recipients = new List<sibModel.SendSmtpEmailTo>();

                    string[] emails = to.Split(',');

                    foreach (var email in emails)
                    {
                        recipients.Add(new sibModel.SendSmtpEmailTo(email));
                    }
                    mail.To = recipients;
                }

                if (!String.IsNullOrEmpty(cc))
                {
                    List<sibModel.SendSmtpEmailCc> recipients = new List<sibModel.SendSmtpEmailCc>();

                    string[] emails = cc.Split(',');

                    foreach (var email in emails)
                    {
                        recipients.Add(new sibModel.SendSmtpEmailCc(email));
                    }
                    mail.Cc = recipients;
                }

                if (!String.IsNullOrEmpty(bcc))
                {
                    List<sibModel.SendSmtpEmailBcc> recipients = new List<sibModel.SendSmtpEmailBcc>();

                    string[] emails = bcc.Split(',');

                    foreach (var email in emails)
                    {
                        recipients.Add(new sibModel.SendSmtpEmailBcc(email));
                    }
                    mail.Bcc = recipients;
                }

                if (IsImporantTag)
                {
                    JObject Headers = new JObject();
                    Headers.Add("Importance", "High");
                    Headers.Add("X-Priority", "1");
                    mail.Headers = Headers;
                }

                if (fromname != null && fromemail != null)
                {
                    SendEmailBrevo(mail, fromname, fromemail, idempotencyKey);
                }
                else
                {
                    SendEmailBrevo(mail, idempotencyKey: idempotencyKey);
                }
                return;
            }

            MailMessage smtpMail = new MailMessage();
            smtpMail.Body = BodyHtml;
            if (!String.IsNullOrEmpty(to))
                smtpMail.To.Add(to);
            if (!String.IsNullOrEmpty(cc))
                smtpMail.CC.Add(cc);
            if (!String.IsNullOrEmpty(bcc))
                smtpMail.Bcc.Add(bcc);

            smtpMail.Subject = string.IsNullOrWhiteSpace(Title) ? "Test" : Title;
            smtpMail.IsBodyHtml = true;

            if (IsImporantTag)
            {
                smtpMail.Headers.Add("Importance", "High");
                smtpMail.Headers.Add("X-Priority", "1");
            }

            if (fromname != null && fromemail != null)
            {
                SendEmailSmtpClient(smtpMail, fromname, fromemail, idempotencyKey);
            }
            else
            {
                SendEmailSmtpClient(smtpMail, idempotencyKey: idempotencyKey);
            }
        }

        private static void SendEmailSmtpClient(MailMessage mailMessage, string fromname = "Email Service", string fromemail = "server@romitsagu.com", string? idempotencyKey = null)
        {
            EmailServiceContext entity = new EmailServiceContext();

            mailMessage.From = new MailAddress(fromemail, fromname);
            mailMessage.Sender = new MailAddress(fromemail, fromname);

            SmtpClient client = new SmtpClient();
            client.UseDefaultCredentials = false;
            client.Credentials = new System.Net.NetworkCredential(fromemail, entity.Credentials.Where(c => c.UserName == fromemail).Select(c => c.Password).FirstOrDefault());
            client.Port = 587;
            var smtpHost = AppConfiguration.GetSetting("smtpEmailHost", "SMTP_EMAIL_HOST");
            client.Host = string.IsNullOrWhiteSpace(smtpHost) ? "192.168.15.201" : smtpHost;
            client.DeliveryMethod = SmtpDeliveryMethod.Network;
            client.EnableSsl = true;
            client.Timeout = 10000;

            client.Send(mailMessage);
            if (string.IsNullOrWhiteSpace(idempotencyKey))
            {
                logger.LogInformation("Secure email sent through SMTP without a Brevo idempotency key.");
            }
            else
            {
                logger.LogInformation(
                    "Secure email sent through SMTP; Brevo idempotency key {IdempotencyKey} was not applied.",
                    idempotencyKey);
            }
        }

        private static readonly object BrevoConfigurationLock = new();
        private static readonly AlertEmailDeduplicator AlertEmailCache = new();

        private static void SendEmailBrevo(sibModel.SendSmtpEmail mail, string fromname = "Email Service", string fromemail = "server@romitsagu.com", string? idempotencyKey = null)
        {
            lock (BrevoConfigurationLock)
            {
                var brevoApiKey = AppConfiguration.GetSetting("BrevoAPIKey", "BrevoAPIKey");
                if (string.IsNullOrWhiteSpace(brevoApiKey))
                {
                    throw new InvalidOperationException("Brevo API key is not configured.");
                }

                var configuration = sibClient.Configuration.Default;
                configuration.AddApiKey("api-key", brevoApiKey);
                BrevoIdempotencyHeader.Send(configuration.DefaultHeader, idempotencyKey, () =>
                {
                    sibAPI.TransactionalEmailsApi apiInstance = new sibAPI.TransactionalEmailsApi();

                    mail.Sender = new sibModel.SendSmtpEmailSender(fromname, fromemail);
                    if (fromemail.Contains("@romitsagu.com"))
                    {
                        mail.ReplyTo = new sibModel.SendSmtpEmailReplyTo("noreply@romitsagu.com", "No-Reply");
                    }
                    else
                    {
                        mail.ReplyTo = new sibModel.SendSmtpEmailReplyTo(fromemail, fromname);
                    }

                    sibModel.CreateSmtpEmail result = apiInstance.SendTransacEmail(mail);
                    if (string.IsNullOrWhiteSpace(idempotencyKey))
                    {
                        logger.LogInformation("Email sent through Brevo without an idempotency key.");
                    }
                    else
                    {
                        logger.LogInformation(
                            "Email sent through Brevo with idempotency key {IdempotencyKey}.",
                            idempotencyKey);
                    }
                });
            }
        }

        private static Task SendAlertEmail(Exception ex, string application = "Email Service - Errors")
        {
            #if DEBUG
            Console.WriteLine(ex.ToString());
            #endif
            #if RELEASE
            var body = GetBody(ex, application);
            var cacheKey = body;
            var cachedAt = DateTimeOffset.UtcNow;
            if (AlertEmailCache.ShouldSuppress(cacheKey, cachedAt))
            {
                logger.LogInformation("Duplicate error alert suppressed for {Application}.", application);
                return Task.CompletedTask;
            }

            try
            {
                using var message = new MailMessage();
                message.To.Add("romit@romitsagu.com");
                message.Headers.Add("Importance", "High");
                message.Headers.Add("X-Priority", "1");
                message.Subject = "Exception in " + application;
                message.Body = body;
                message.IsBodyHtml = true;

                SendEmailSmtpClient(message, application);
            }
            catch
            {
                AlertEmailCache.Remove(cacheKey);
                throw;
            }
            #endif
            return Task.CompletedTask;
        }

        private static string GetBody(Exception ex, string application = "Email Service")
        {
            var body = "<b>Application: </b>" + application + " <br><br>";
            body += "<b>Exception:</b> " + ex.Message + " <br><br>";
            body += "<br><br>";
            body += "<b>Stack Trace:</b><br>" +
                (ex.StackTrace?.Replace(Environment.NewLine, "<br>") ?? "") +
                "<br><br>";
            body += "<br><br>";

            if (ex.InnerException != null)
                body += "<b>Inner Exception:</b> " + ex.InnerException.Message + " ";
            return body;
        }
    }

}
