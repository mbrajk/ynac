using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ynac.Scripting;

// JSON shapes printed by the scripted commands with --json. Amounts are in currency units
// (milliunits / 1000, exact decimals), like PR #113's --json-output. Property names are snake_case.

internal sealed record BudgetRef(string Id, string Name);

internal sealed record AccountOutput(
    string Id,
    string Name,
    string Type,
    bool OnBudget,
    bool Closed,
    decimal Balance,
    decimal ClearedBalance,
    decimal UnclearedBalance,
    string? TransferPayeeId,
    DateTimeOffset? LastReconciledAt);

internal sealed record AccountsOutput(BudgetRef Budget, IReadOnlyList<AccountOutput> Accounts);

internal sealed record BalanceRowOutput(
    string Date,
    string AccountId,
    string Account,
    decimal AsOf,
    decimal Target,
    decimal Delta,
    string Action,
    string? TransactionId,
    decimal AdjustmentAmount);

internal sealed record BalanceSetOutput(
    BudgetRef Budget,
    bool Committed,
    IReadOnlyList<BalanceRowOutput> Rows,
    int Creates,
    int Updates,
    IReadOnlyCollection<string>? CreatedIds);

internal sealed record TransferAddOutput(
    BudgetRef Budget,
    bool Committed,
    string Date,
    decimal Amount,
    string FromAccountId,
    string FromAccount,
    string ToAccountId,
    string ToAccount,
    string? Memo,
    string? Category,
    string Cleared,
    string? TransactionId);

internal sealed record TransferMoveOutput(
    BudgetRef Budget,
    bool Committed,
    string Date,
    decimal Amount,
    string TransactionId,
    string CounterpartTransactionId,
    string? CounterpartAccount,
    string FromAccount,
    string ToAccount,
    string? NewPayeeName);

internal sealed record PlannedTransactionOutput(
    string Status,
    string? Reason,
    string AccountId,
    string Account,
    string Date,
    decimal Amount,
    string? Payee,
    bool NewPayee,
    string? Category,
    string? Memo,
    string Cleared,
    string? ImportId);

internal sealed record TransactionAddOutput(
    BudgetRef Budget,
    bool Committed,
    int ToAdd,
    int Duplicates,
    IReadOnlyList<PlannedTransactionOutput> Transactions,
    IReadOnlyCollection<string>? CreatedIds,
    IReadOnlyCollection<string>? DuplicateImportIds);

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never)]
[JsonSerializable(typeof(AccountsOutput))]
[JsonSerializable(typeof(BalanceSetOutput))]
[JsonSerializable(typeof(TransferAddOutput))]
[JsonSerializable(typeof(TransferMoveOutput))]
[JsonSerializable(typeof(TransactionAddOutput))]
internal partial class ScriptJsonContext : JsonSerializerContext
{
    /// <summary>
    /// The context used for output: same settings as <see cref="Default"/> but without escaping non-ASCII
    /// (account names often carry emoji), since the JSON goes to a terminal or pipe, not into HTML.
    /// </summary>
    public static ScriptJsonContext Output { get; } = new(new JsonSerializerOptions
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });
}
