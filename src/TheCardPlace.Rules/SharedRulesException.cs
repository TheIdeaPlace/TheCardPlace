namespace TheCardPlace.Rules;

/// <summary>
/// The shared rules could not do what was asked. Once a game is under way, a move may be half
/// made: drop the table and <see cref="SharedRules.Load"/> the last save.
/// </summary>
public sealed class SharedRulesException(string call, string message, string? scriptStack, Exception inner)
    : Exception($"{call}: {message}", inner)
{
    /// <summary>Where in the rules it happened, for the log.</summary>
    public string? ScriptStack { get; } = scriptStack;
}
