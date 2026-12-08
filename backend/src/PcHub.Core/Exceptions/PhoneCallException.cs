namespace PcHub.Core.Exceptions;

/// <summary>
/// The phone could not be told to answer or decline; the message says why, for the screen.
/// </summary>
public sealed class PhoneCallException(string message) : Exception(message);
