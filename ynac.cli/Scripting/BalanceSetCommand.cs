using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console;
using Spectre.Console.Cli;
using Budget = ynab.Budget.Budget;

namespace ynac.Scripting;

internal sealed class BalanceSetSettings : WriteScriptSettings
{
    [Description("Account alias, id, exact name or unique name substring.")]
    [CommandArgument(0, "[account]")]
    public string? Account { get; init; }

    [Description("The balance the account should have at the end of --date, e.g. 311642.87 (use --amount=-1234.56 for a negative balance).")]
    [CommandArgument(1, "[amount]")]
    public string? Amount { get; init; }

    [Description("Alternative to the amount argument; accepts negative values as --amount=-1234.56.")]
    [CommandOption("--amount <AMOUNT>")]
    public string? AmountOption { get; init; }

    [Description("The day the balance is as of (yyyy-MM-dd). Defaults to today. With --file, applies to a flat {account: amount} file.")]
    [CommandOption("-d|--date <DATE>")]
    public string? Date { get; init; }

    [Description("JSON file ('-' for stdin): {\"yyyy-MM-dd\": {\"account\": amount, ...}, ...} or a flat {\"account\": amount}.")]
    [CommandOption("-f|--file <FILE>")]
    public string? File { get; init; }
}

/// <summary>
/// <c>ynac balance set</c>: reconcile account balances as of a date with Manual Balance Adjustments
/// (replaces update_balances.py).
/// </summary>
internal sealed class BalanceSetCommand : ScriptCommand<BalanceSetSettings>
{
    protected override void Validate(BalanceSetSettings settings)
    {
        var amount = settings.Amount ?? settings.AmountOption;
        if (settings.File != null && (settings.Account != null || amount != null))
        {
            throw new ScriptException("Give either --file or <account> <amount>, not both");
        }

        if (settings.File == null && (settings.Account == null || amount == null))
        {
            throw new ScriptException("Usage: ynac balance set <account> <amount> [--date yyyy-MM-dd] | ynac balance set --file balances.json");
        }

        if (settings.Amount != null && settings.AmountOption != null)
        {
            throw new ScriptException("Give the amount either as an argument or with --amount, not both");
        }
    }

    protected override async Task<int> RunAsync(IServiceProvider services, Budget budget, BalanceSetSettings settings)
    {
        var date = Dates.ParseOrToday(settings.Date);
        var targets = settings.File != null
            ? BalanceReconciler.ParseBalancesJson(ReadInput(settings.File), date)
            : [new BalanceTarget(date, settings.Account!, Money.ParseToMilliunits((settings.Amount ?? settings.AmountOption)!))];

        var reconciler = services.GetRequiredService<BalanceReconciler>();
        var plan = await reconciler.Plan(budget, targets);

        BalanceApplyResult? result = null;
        if (settings.Commit && plan.HasChanges)
        {
            result = await reconciler.Apply(budget, plan);
        }

        if (settings.Json)
        {
            WriteJson(new BalanceSetOutput(
                ToRef(budget),
                settings.Commit && plan.HasChanges,
                plan.Rows.Select(row => new BalanceRowOutput(
                    Dates.ToText(row.Date),
                    row.Account.Id.ToString(),
                    row.Account.Name,
                    Money.ToCurrency(row.AsOfMilliunits),
                    Money.ToCurrency(row.TargetMilliunits),
                    Money.ToCurrency(row.DeltaMilliunits),
                    row.Action.ToString().ToLowerInvariant(),
                    row.ExistingTransactionId,
                    Money.ToCurrency(row.AdjustmentMilliunits))).ToList(),
                plan.Creates.Count,
                plan.Updates.Count,
                result?.CreatedIds), ScriptJsonContext.Output.BalanceSetOutput);
            return 0;
        }

        AnsiConsole.MarkupLine($"Budget: [bold]{Escape(budget.ToString())}[/]");
        var table = new Table().Border(TableBorder.Rounded);
        table.AddColumn("Date");
        table.AddColumn("Account");
        table.AddColumn(new TableColumn("As of date").RightAligned());
        table.AddColumn(new TableColumn("New").RightAligned());
        table.AddColumn(new TableColumn("Delta").RightAligned());
        table.AddColumn("Change");
        foreach (var row in plan.Rows)
        {
            var change = row.Action switch
            {
                BalanceRowAction.Create => $"add adjustment {Money.FormatSigned(row.AdjustmentMilliunits)}",
                BalanceRowAction.Update => $"resize day's adjustment to {Money.Format(row.AdjustmentMilliunits)} (reconciled)",
                _ => "[grey]no change[/]",
            };
            table.AddRow(
                Dates.ToText(row.Date),
                Escape(row.Account.Name),
                Money.Format(row.AsOfMilliunits),
                Money.Format(row.TargetMilliunits),
                Money.FormatSigned(row.DeltaMilliunits),
                change);
        }

        AnsiConsole.Write(table);
        AnsiConsole.MarkupLine($"{plan.Creates.Count} new adjustment(s), {plan.Updates.Count} existing one(s) resized or marked reconciled");

        if (result != null)
        {
            AnsiConsole.MarkupLine($"[green]Updated {result.UpdatedCount}, created {result.CreatedIds.Count} transaction(s).[/]");
        }
        else if (plan.HasChanges)
        {
            WriteDryRunFooter(settings.Commit);
        }

        return 0;
    }
}
