using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;

namespace YaaraFramesGifts.Services;

public sealed class TwilioSmsOptions
{
    public string AccountSid { get; set; } = string.Empty;
    public string AuthToken { get; set; } = string.Empty;
    public string FromNumber { get; set; } = string.Empty;
}

public sealed class SmsDeliveryException(string message) : Exception(message)
{
}

public sealed class TwilioSmsSender(
    HttpClient httpClient,
    IOptions<TwilioSmsOptions> options,
    ILogger<TwilioSmsSender> logger) : ITwilioSmsSender
{
    public bool IsConfigured
        => !string.IsNullOrWhiteSpace(options.Value.AccountSid)
            && !string.IsNullOrWhiteSpace(options.Value.AuthToken)
            && !string.IsNullOrWhiteSpace(options.Value.FromNumber);

    public async Task SendAsync(
        string phoneNumber,
        string message,
        CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!IsConfigured)
        {
            throw new InvalidOperationException(
                "Twilio SMS is not configured. Set Sms:Twilio:AccountSid, AuthToken, and FromNumber.");
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"https://api.twilio.com/2010-04-01/Accounts/{Uri.EscapeDataString(settings.AccountSid)}/Messages.json")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["To"] = phoneNumber,
                ["From"] = settings.FromNumber,
                ["Body"] = message
            })
        };
        var credentials = Convert.ToBase64String(
            Encoding.UTF8.GetBytes($"{settings.AccountSid}:{settings.AuthToken}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);

        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning(
                "Twilio rejected an OTP message with HTTP status {StatusCode}.",
                (int)response.StatusCode);
            throw new SmsDeliveryException("The verification message could not be sent. Please try again later.");
        }
    }
}
