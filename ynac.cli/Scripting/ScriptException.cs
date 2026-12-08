namespace ynac.Scripting;

/// <summary>
/// A user-facing error from a scripted command (bad input, unknown/ambiguous account, ...).
/// The command prints the message to stderr and exits non-zero. Nothing is written to YNAB
/// once one of these is thrown during planning.
/// </summary>
internal sealed class ScriptException(string message) : Exception(message);
