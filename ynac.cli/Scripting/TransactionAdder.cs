using System.Text.Json;
using System.Text.RegularExpressions;
using ynab.Account;
using ynab.Transaction;
using Budget = ynab.Budget.Budget;
using Transaction = ynab.Transaction.Transaction;

namespace ynac.Scripting;

/// <summary>One transaction to add, as given on the command line or in a JSON file. Unset fields fall back to defaults.</summary>
internal sealed record TransactionInput
{
    public string? Account { get; init; }
    public DateOnly? Date { get; init; }
    public long? AmountMilliunits { get; init; }
    public string? Payee { get; init; }
    public string? Category { get; init; }
    public string? Memo { get; init; }
    public string? Cleared { get; init; }
    public bool? Approved { get; init; }
    public string? ImportId { get; init; }
    public string? FlagColor { get; init; }

    /// <summary>Returns this input with any unset field taken from <paramref name="defaults"/>.</summary>
    public TransactionInput WithDefaults(TransactionInput defaults) => new()
    {
        Account = Account ?? defaults.Account,
        Date = Date ?? defaults.Date,
        AmountMilliunits = AmountMilliunits ?? defaults.AmountMilliunits,
        Payee = Payee ?? defaults.Payee,
        Category = Category ?? defaults.Category,
        Memo = Memo ?? defaults.Memo,
        Cleared = Cleared ?? defaults.Cleared,
        Approved = Approved ?? defaults.Approved,
        ImportId = ImportId ?? defaults.ImportId,
        FlagColor = FlagColor ?? defaults.FlagColor,
    };
}

/// <summary>
/// Duplicate detection for <see cref="TransactionAdder"/>. A transaction is skipped when an existing (or earlier
/// in the same batch) transaction has the same import_id in the same account, or, with <see cref="MemoKey"/>, the
/// same key extracted from its memo (first capture group, else the whole match) for the same payee (or the same
/// account when the payee is new). Existing transactions are looked up <see cref="LookbackDays"/> back from today.
/// </summary>
internal sealed record DedupeOptions(Regex? MemoKey, int LookbackDays = 400);

internal enum TransactionPlanStatus
{
    Add,
    Duplicate,
}

internal sealed record PlannedTransaction(
    Account Account,
    DateOnly Date,
    long AmountMilliunits,
    string? PayeeName,
    bool NewPayee,
    string? CategoryName,
    string? Memo,
    string Cleared,
    TransactionPlanStatus Status,
    string? Reason,
    SaveTransaction Transaction);

internal sealed record TransactionAddPlan(IReadOnlyList<PlannedTransaction> Items)
{
    public IReadOnlyList<PlannedTransaction> ToAdd => Items.Where(item => item.Status == TransactionPlanStatus.Add).ToList();
}

internal sealed record TransactionAddResult(IReadOnlyCollection<string> CreatedIds, IReadOnlyCollection<string> DuplicateImportIds);

/// <summary>
/// Adds transactions (replaces maggie/add_payments.py's YNAB side), with optional duplicate detection so the same
/// input can be re-run safely. Never changes or deletes existing transactions.
/// </summary>
internal class TransactionAdder(
    BudgetLookup lookup,
    ITransactionQueryService transactionQueryService,
    ITransactionCommandService transactionCommandService)
{
    private static readonly string[] ClearedValues =
        [TransactionClearedStatus.Cleared, TransactionClearedStatus.Uncleared, TransactionClearedStatus.Reconciled];

    public async Task<TransactionAddPlan> Plan(Budget budget, IReadOnlyCollection<TransactionInput> inputs, DedupeOptions dedupe)
    {
        if (inputs.Count == 0)
        {
            throw new ScriptException("No transactions given");
        }

        // resolve and validate everything first: one bad row means nothing is written
        var resolved = new List<(TransactionInput Input, Account Account, Guid? PayeeId, string? PayeeName, bool NewPayee, Guid? CategoryId, string? CategoryName, string Cleared)>();
        var row = 0;
        foreach (var input in inputs)
        {
            row++;
            string Where() => inputs.Count > 1 ? $"Transaction {row}: " : string.Empty;

            if (string.IsNullOrWhiteSpace(input.Account)) throw new ScriptException($"{Where()}account is required");
            if (input.AmountMilliunits is null) throw new ScriptException($"{Where()}amount is required");
            if (input.Date is null) throw new ScriptException($"{Where()}date is required");
            TransferPlanner.ValidateMemo(input.Memo);

            var cleared = (input.Cleared ?? TransactionClearedStatus.Cleared).Trim().ToLowerInvariant();
            if (!ClearedValues.Contains(cleared))
            {
                throw new ScriptException($"{Where()}cleared must be one of {string.Join(", ", ClearedValues)}");
            }

            var account = await lookup.ResolveAccount(budget, input.Account);

            Guid? payeeId = null;
            string? payeeName = null;
            var newPayee = false;
            if (!string.IsNullOrWhiteSpace(input.Payee))
            {
                var payee = await lookup.FindPayee(budget, input.Payee);
                if (payee != null)
                {
                    payeeId = payee.Id;
                    payeeName = payee.Name;
                }
                else
                {
                    if (input.Payee.Trim().StartsWith(BudgetLookup.ManualBalanceAdjustmentPayeeName, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new ScriptException($"{Where()}use 'ynac balance set' for balance adjustments");
                    }

                    payeeName = input.Payee.Trim();
                    newPayee = true;
                }
            }

            Guid? categoryId = null;
            string? categoryName = null;
            if (!string.IsNullOrWhiteSpace(input.Category))
            {
                if (!account.OnBudget)
                {
                    throw new ScriptException($"{Where()}{account.Name} is a tracking account; tracking transactions have no category");
                }

                var category = await lookup.ResolveCategory(budget, input.Category);
                categoryId = category.Id;
                categoryName = category.Name;
            }

            resolved.Add((input, account, payeeId, payeeName, newPayee, categoryId, categoryName, cleared));
        }

        var needsHistory = dedupe.MemoKey != null || resolved.Any(item => !string.IsNullOrWhiteSpace(item.Input.ImportId));
        var since = Dates.Today().AddDays(-Math.Max(0, dedupe.LookbackDays));
        var history = new Dictionary<string, IReadOnlyCollection<Transaction>>();

        async Task<IReadOnlyCollection<Transaction>> AccountHistory(Guid accountId)
        {
            var key = "a:" + accountId;
            if (!history.TryGetValue(key, out var transactions))
            {
                transactions = await transactionQueryService.GetAccountTransactions(budget, accountId, since);
                history[key] = transactions;
            }
            return transactions;
        }

        async Task<IReadOnlyCollection<Transaction>> PayeeHistory(Guid payeeId)
        {
            var key = "p:" + payeeId;
            if (!history.TryGetValue(key, out var transactions))
            {
                transactions = await transactionQueryService.GetPayeeTransactions(budget, payeeId, since);
                history[key] = transactions;
            }
            return transactions;
        }

        var seenImportIds = new HashSet<string>(StringComparer.Ordinal);
        var seenMemoKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<PlannedTransaction>();

        foreach (var (input, account, payeeId, payeeName, newPayee, categoryId, categoryName, cleared) in resolved)
        {
            string? reason = null;
            var importId = string.IsNullOrWhiteSpace(input.ImportId) ? null : input.ImportId.Trim();
            var memoKey = ExtractKey(dedupe.MemoKey, input.Memo);
            var scope = payeeId != null ? "p:" + payeeId : "a:" + account.Id;

            if (needsHistory)
            {
                if (importId != null)
                {
                    var batchKey = account.Id + "|" + importId;
                    if (seenImportIds.Contains(batchKey))
                    {
                        reason = $"import_id {importId} repeats earlier in this batch";
                    }
                    else if ((await AccountHistory(account.Id)).Any(t => t.ImportId == importId))
                    {
                        reason = $"import_id {importId} already exists in {account.Name}";
                    }
                    seenImportIds.Add(batchKey);
                }

                if (reason == null && memoKey != null)
                {
                    var batchKey = scope + "|" + memoKey;
                    if (seenMemoKeys.Contains(batchKey))
                    {
                        reason = $"memo key '{memoKey}' repeats earlier in this batch";
                    }
                    else
                    {
                        var existing = payeeId != null ? await PayeeHistory(payeeId.Value) : await AccountHistory(account.Id);
                        var match = existing.FirstOrDefault(t => string.Equals(ExtractKey(dedupe.MemoKey, t.Memo), memoKey, StringComparison.OrdinalIgnoreCase));
                        if (match != null)
                        {
                            reason = $"memo key '{memoKey}' already on {Dates.ToText(match.Date)} {Money.Format(Money.ToMilliunits(match.Amount))}";
                        }
                    }
                    seenMemoKeys.Add(batchKey);
                }
            }

            var memo = string.IsNullOrWhiteSpace(input.Memo) ? null : input.Memo;
            var transaction = new SaveTransaction
            {
                AccountId = account.Id,
                Date = input.Date!.Value,
                Amount = input.AmountMilliunits!.Value,
                PayeeId = payeeId,
                PayeeName = payeeId == null ? payeeName : null,
                CategoryId = categoryId,
                Memo = memo,
                Cleared = cleared,
                Approved = input.Approved ?? true,
                ImportId = importId,
                FlagColor = string.IsNullOrWhiteSpace(input.FlagColor) ? null : input.FlagColor.Trim().ToLowerInvariant(),
            };

            items.Add(new PlannedTransaction(account, input.Date!.Value, input.AmountMilliunits!.Value, payeeName, newPayee,
                categoryName, memo, cleared, reason == null ? TransactionPlanStatus.Add : TransactionPlanStatus.Duplicate, reason, transaction));
        }

        return new TransactionAddPlan(items);
    }

    public async Task<TransactionAddResult> Apply(Budget budget, TransactionAddPlan plan)
    {
        var toAdd = plan.ToAdd.Select(item => item.Transaction).ToList();
        if (toAdd.Count == 0)
        {
            return new TransactionAddResult(Array.Empty<string>(), Array.Empty<string>());
        }

        var response = await transactionCommandService.CreateTransactions(budget, toAdd);
        return new TransactionAddResult(response.TransactionIds, response.DuplicateImportIds ?? Array.Empty<string>());
    }

    internal static string? ExtractKey(Regex? pattern, string? memo)
    {
        if (pattern == null || string.IsNullOrEmpty(memo))
        {
            return null;
        }

        var match = pattern.Match(memo);
        if (!match.Success)
        {
            return null;
        }

        return match.Groups.Count > 1 && match.Groups[1].Success ? match.Groups[1].Value : match.Value;
    }

    /// <summary>
    /// Parses a transactions file: a JSON array of objects, or {"transactions": [...]}. Each object may carry
    /// account, date, amount (signed; negative = outflow) or outflow/inflow (positive numbers), payee, category,
    /// memo, cleared, approved, import_id and flag_color. Missing fields fall back to the command-line defaults.
    /// </summary>
    public static IReadOnlyList<TransactionInput> ParseTransactionsJson(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new ScriptException($"Transactions file is not valid JSON: {ex.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("transactions", out var wrapped))
            {
                root = wrapped;
            }

            if (root.ValueKind != JsonValueKind.Array)
            {
                throw new ScriptException("Transactions file must be a JSON array or {\"transactions\": [...]}");
            }

            var inputs = new List<TransactionInput>();
            var index = 0;
            foreach (var element in root.EnumerateArray())
            {
                index++;
                if (element.ValueKind != JsonValueKind.Object)
                {
                    throw new ScriptException($"Transaction {index} must be a JSON object");
                }

                long? amount = null;
                if (TryGetAmount(element, "amount", index, out var signed)) amount = signed;
                if (TryGetAmount(element, "outflow", index, out var outflow)) amount = SetOnce(amount, -Math.Abs(outflow), index);
                if (TryGetAmount(element, "inflow", index, out var inflow)) amount = SetOnce(amount, Math.Abs(inflow), index);

                var dateText = GetString(element, "date");
                inputs.Add(new TransactionInput
                {
                    Account = GetString(element, "account") ?? GetString(element, "account_id"),
                    Date = dateText == null ? null : Dates.Parse(dateText),
                    AmountMilliunits = amount,
                    Payee = GetString(element, "payee") ?? GetString(element, "payee_id") ?? GetString(element, "payee_name"),
                    Category = GetString(element, "category") ?? GetString(element, "category_id"),
                    Memo = GetString(element, "memo"),
                    Cleared = GetString(element, "cleared"),
                    Approved = element.TryGetProperty("approved", out var approved) && approved.ValueKind is JsonValueKind.True or JsonValueKind.False
                        ? approved.GetBoolean()
                        : null,
                    ImportId = GetString(element, "import_id"),
                    FlagColor = GetString(element, "flag_color"),
                });
            }

            return inputs;
        }
    }

    private static long SetOnce(long? existing, long value, int index) =>
        existing.HasValue ? throw new ScriptException($"Transaction {index}: give only one of amount, outflow, inflow") : value;

    private static bool TryGetAmount(JsonElement element, string name, int index, out long milliunits)
    {
        milliunits = 0;
        if (!element.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return false;
        }

        var text = value.ValueKind switch
        {
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.String => value.GetString(),
            _ => null,
        };

        if (!Money.TryParseToMilliunits(text, out milliunits))
        {
            throw new ScriptException($"Transaction {index}: {name} '{value.GetRawText()}' is not a valid amount");
        }

        return true;
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
