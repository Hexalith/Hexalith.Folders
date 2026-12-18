namespace Hexalith.Folders.AdapterCore;

/// <summary>Distinguishes time spent waiting for input before any HTTP request has been sent.</summary>
internal sealed class InputTimeoutException : TimeoutException;
