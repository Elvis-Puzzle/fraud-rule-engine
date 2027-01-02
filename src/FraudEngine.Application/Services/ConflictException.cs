namespace FraudEngine.Application.Services;

/// <summary>The request was valid, but someone else changed the same data first.</summary>
public sealed class ConflictException(string message) : Exception(message);
