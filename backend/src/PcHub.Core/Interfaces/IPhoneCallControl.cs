namespace PcHub.Core.Interfaces;

/// <summary>
/// Answers or declines the call ringing on the phone, through the same Bluetooth link
/// that carries its notifications (ANCS actions, as a smartwatch does).
/// </summary>
public interface IPhoneCallControl
{
    /// <summary>
    /// Sends the phone the call's positive (answer) or negative (decline) action. An
    /// answered call takes place on the phone itself; the Pi plays no call audio.
    /// </summary>
    /// <param name="callId">The ringing call's notification id.</param>
    /// <param name="answer">True to answer, false to decline.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>False when that call isn't ringing (any more).</returns>
    /// <exception cref="Exceptions.PhoneCallException">The phone could not be told.</exception>
    Task<bool> RespondAsync(uint callId, bool answer, CancellationToken cancellationToken);
}
