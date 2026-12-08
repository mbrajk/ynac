using System.ComponentModel;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console;
using Spectre.Console.Cli;
using Budget = ynab.Budget.Budget;

namespace ynac.Scripting;

internal sealed class TxAddSettings : WriteScriptSettings
{
    [Description("Account (alias, id, exact name or unique name substring). With --file: the default for rows without one.")]
    [CommandOption("-a|--account <ACCOUNT>")]
    public string? Account { get; init; }

    [Description("Signed amount; negative is an outflow. Pass negatives as --amount=-12.50, or use --outflow/--inflow.")]
    [CommandOption("--amount <AMOUNT>")]
    public string? Amount { get; init; }

    [Description("Outflow amount (positive number), e.g. --outflow 484.")]
    [CommandOption("--outflow <AMOUNT>")]
    public string? Outflow { get; init; }

    [Description("Inflow amount (positive number).")]
    [CommandOption("--inflow <AMOUNT>")]
    public string? Inflow { get; init; }

    [Description("Date (yyyy-MM-dd). Defaults to today.")]
    [CommandOption("-d|--date <DATE>")]
    public string? Date { get; init; }

    [Description("Payee id or exact name; an unknown name creates a new payee.")]
    [CommandOption("-p|--payee <PAYEE>")]
    public string? Payee { get; init; }

    [Description("Category id, exact name or unique name substring (on-budget accounts only).")]
    [CommandOption("-c|--category <CATEGORY>")]
    public string? Category { get; init; }

    [CommandOption("-m|--memo <MEMO>")]
    public string? Memo { get; init; }

    [Description("cleared (default), uncleared or reconciled.")]
    [CommandOption("--cleared <STATUS>")]
    public string? Cleared { get; init; }

    [Description("Leave the transaction unapproved (default: approved).")]
    [CommandOption("--unapproved")]
    [DefaultValue(false)]
    public bool Unapproved { get; init; }

    [Description("Import id; a transaction with the same import id in the account is skipped as a duplicate.")]
    [CommandOption("--import-id <ID>")]
    public string? ImportId { get; init; }

    [Description("JSON file ('-' for stdin): an array of {account, date, amount | outflow | inflow, payee, category, memo, " +
                 "cleared, approved, import_id, flag_color}, or an object with a transactions array. Command-line values are defaults.")]
    [CommandOption("-f|--file <FILE>")]
    public string? File { get; init; }

    [Description("Regex applied to memos to detect duplicates, e.g. \"\\bWeek (\\d+)\\b\": skip a new transaction if one with the " +
                 "same key (first capture group, else whole match) exists for the same payee (or account if the payee is new).")]
    [CommandOption("--dedupe-memo <REGEX>")]
    public string? DedupeMemo { get; init; }

    [Description("How many days back to look for duplicates. Default 400.")]
    [CommandOption("--dedupe-days <DAYS>")]
    [DefaultValue(400)]
    public int DedupeDays { get; init; } = 400;
}

/// <summary><c>ynac tx add</c>: add one transaction, or many from a JSON file, with optional dedupe.</summary>
internal sealed class TxAddCommand : ScriptCommand<TxAddSettings>
{
    protected override void Validate(TxAddSettings settings)
    {
        if (new[] { settings.Amount, settings.Outflow, settings.Inflow }.Count(value => value != null) > 1)
        {
            throw new ScriptException("Give only one of --amount, --outflow, --inflow");
        }
    }

    protected override async Task<int> RunAsync(IServiceProvider services, Budget budget, TxAddSettings settings)
    {
        long? amount = settings.Amount != null ? Money.ParseToMilliunits(settings.Amount)
            : settings.Outflow != null ? -Math.Abs(Money.ParseToMilliunits(settings.Outflow))
            : settings.Inflow != null ? Math.Abs(Money.ParseToMilliunits(settings.Inflow))
            : null;

        var defaults = new TransactionInput
        {
            Account = settings.Account,
            Date = Dates.ParseOrToday(settings.Date),
            AmountMilliunits = amount,
            Payee = settings.Payee,
            Category = settings.Category,
            Memo = settings.Memo,
            Cleared = settings.Cleared,
            Approved = settings.Unapproved ? false : null,
            ImportId = settings.File == null ? settings.ImportId : null,
        };

        var inputs = settings.File != null
            ? TransactionAdder.ParseTransactionsJson(ReadInput(settings.File)).Select(input => input.WithDefaults(defaults)).ToList()
            : [defaults];

        Regex? memoKey = null;
        if (!string.IsNullOrWhiteSpace(settings.DedupeMemo))
        {
            try
            {
                memoKey = new Regex(settings.DedupeMemo, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            }
            catch (ArgumentException ex)
            {
                throw new ScriptException($"--dedupe-memo is not a valid regex: {ex.Message}");
            }
        }

        var adder = services.GetRequiredService<TransactionAdder>();
        var plan = await adder.Plan(budget, inputs, new DedupeOptions(memoKey, settings.DedupeDays));
        var toAdd = plan.ToAdd;

        TransactionAddResult? result = null;
        if (settings.Commit && toAdd.Count > 0)
        {
            result = await adder.Apply(budget, plan);
        }

        if (settings.Json)
        {
            WriteJson(new TransactionAddOutput(
                ToRef(budget),
                result != null,
                toAdd.Count,
                plan.Items.Count - toAdd.Count,
                plan.Items.Select(item => new PlannedTransactionOutput(
                    item.Status == TransactionPlanStatus.Add ? "add" : "duplicate",
                    item.Reason,
                    item.Account.Id.ToString(),
                    item.Account.Name,
                    Dates.ToText(item.Date),
                    Money.ToCurrency(item.AmountMilliunits),
                    item.PayeeName,
                    item.NewPayee,
                    item.CategoryName,
                    item.Memo,
                    item.Cleared,
                    item.Transaction.ImportId)).ToList(),
                result?.CreatedIds,
                result?.DuplicateImportIds), ScriptJsonContext.Output.TransactionAddOutput);
            return 0;
        }

        AnsiConsole.MarkupLine($"Budget: [bold]{Escape(budget.ToString())}[/]");
        var table = new Table().Border(TableBorder.Rounded);
        table.AddColumn("");
        table.AddColumn("Date");
        table.AddColumn("Account");
        table.AddColumn(new TableColumn("Amount").RightAligned());
        table.AddColumn("Payee");
        table.AddColumn("Category");
        table.AddColumn("Memo");
        foreach (var item in plan.Items)
        {
            var add = item.Status == TransactionPlanStatus.Add;
            table.AddRow(
                add ? "[green]add[/]" : "[grey]skip[/]",
                Dates.ToText(item.Date),
                Escape(item.Account.Name),
                Money.Format(item.AmountMilliunits),
                Escape(item.PayeeName) + (item.NewPayee ? " [yellow](new)[/]" : string.Empty),
                Escape(item.CategoryName),
                add ? Escape(item.Memo) : $"[grey]{Escape(item.Reason)}[/]");
        }

        AnsiConsole.Write(table);
        AnsiConsole.MarkupLine($"{toAdd.Count} to add, {plan.Items.Count - toAdd.Count} skipped as duplicates");

        if (result != null)
        {
            AnsiConsole.MarkupLine($"[green]Added {result.CreatedIds.Count} transaction(s).[/]");
            if (result.DuplicateImportIds.Count > 0)
            {
                AnsiConsole.MarkupLine($"[yellow]YNAB rejected duplicate import ids: {Escape(string.Join(", ", result.DuplicateImportIds))}[/]");
            }
        }
        else if (toAdd.Count == 0)
        {
            AnsiConsole.MarkupLine("Nothing new to add.");
        }
        else
        {
            WriteDryRunFooter(settings.Commit);
        }

        return 0;
    }
}
