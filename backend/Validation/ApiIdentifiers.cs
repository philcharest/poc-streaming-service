using System.Diagnostics.CodeAnalysis;

namespace Backend.Validation;

public static class ApiIdentifiers
{
    public const int MaximumLength = 128;

    public static bool IsValid([NotNullWhen(true)] string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.Length <= MaximumLength
        && value.All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.');
}
