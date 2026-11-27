namespace YaaraFramesGifts.Services;

public interface ITwilioSmsSender
{
    bool IsConfigured { get; }

    Task SendAsync(string phoneNumber, string message, CancellationToken cancellationToken);
}
