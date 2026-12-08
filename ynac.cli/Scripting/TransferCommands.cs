using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console;
using Spectre.Console.Cli;
using ynab.Transaction;
using Budget = ynab.Budget.Budget;

namespace ynac.Scripting;

internal sealed class TransferAddSettings : WriteScriptSettings
{
    [Description("Account the money leaves (alias, id, exact name or unique name substring).")]
    [CommandArgument(0, "<from>")]
    public string From { get; init; } = string.Empty;

    [Description("Account the money arrives in.")]
    [CommandArgument(1, "<to>")]
    public string To { get; init; } = string.Empty;

    [Description("Positive amount, e.g. 312.50.")]
    [CommandArgument(2, "<amount>")]
    public string Amount { get; init; } = string.Empty;

    [Description("Transaction date (yyyy-MM-dd). Defaults to today.")]
    [CommandOption("-d|--date <DATE>")]
    public string? Date { get; init; }

    [CommandOption("-m|--memo <MEMO>")]
    public string? Memo { get; init; }

    [Description("Category for the transfer when <from> is on-budget and <to> is a tracking account.")]
    [CommandOption("-c|--category <CATEGORY>")]
    public string? Category { get; init; }

    [Description("cleared (default), uncleared or reconciled.")]
    [CommandOption("--cleared <STATUS>")]
    public string? Cleared { get; init; }
}

/// <summary><c>ynac transfer add</c>: record a transfer between two accounts (replaces add_transfer.py).</summary>
internal sealed class TransferAddCommand : ScriptCommand<TransferAddSettings>
{
    protected override async Task<int> RunAsync(IServiceProvider services, Budget budget, TransferAddSettings settings)
    {
        var cleared = (settings.Cleared ?? TransactionClearedStatus.Cleared).Trim().ToLowerInvariant();
        if (cleared is not (TransactionClearedStatus.Cleared or TransactionClearedStatus.Uncleared or TransactionClearedStatus.Reconciled))
        {
            throw new ScriptException("--cleared must be cleared, uncleared or reconciled");
        }

        var planner = services.GetRequiredService<TransferPlanner>();
        var plan = await planner.PlanAdd(budget, settings.From, settings.To, Dates.ParseOrToday(settings.Date),
            Money.ParseToMilliunits(settings.Amount), settings.Memo, settings.Category, cleared);

        string? createdId = null;
        if (settings.Commit)
        {
            var created = await planner.ApplyAdd(budget, plan);
            createdId = created?.Id;
        }

        if (settings.Json)
        {
            WriteJson(new TransferAddOutput(ToRef(budget), settings.Commit, Dates.ToText(plan.Date), Money.ToCurrency(plan.AmountMilliunits),
                plan.From.Id.ToString(), plan.From.Name, plan.To.Id.ToString(), plan.To.Name, plan.Memo, plan.CategoryName,
                cleared, createdId), ScriptJsonContext.Output.TransferAddOutput);
            return 0;
        }

        AnsiConsole.MarkupLine($"Budget: [bold]{Escape(budget.ToString())}[/]");
        AnsiConsole.MarkupLine(
            $"{Dates.ToText(plan.Date)}  {Money.Format(plan.AmountMilliunits)}  " +
            $"{Escape(plan.From.Name)} ({Money.Format(Money.ToMilliunits(plan.From.Balance))})  ->  " +
            $"{Escape(plan.To.Name)} ({Money.Format(Money.ToMilliunits(plan.To.Balance))})" +
            (plan.Memo != null ? $"  memo: {Escape(plan.Memo)}" : string.Empty) +
            (plan.CategoryName != null ? $"  category: {Escape(plan.CategoryName)}" : string.Empty) +
            $"  [grey]{cleared}[/]");

        if (settings.Commit)
        {
            AnsiConsole.MarkupLine($"[green]Added transfer {Escape(createdId)}.[/]");
        }
        else
        {
            WriteDryRunFooter(false);
        }

        return 0;
    }
}

internal sealed class TransferMoveSettings : WriteScriptSettings
{
    [Description("Account the transfer currently goes to/from (alias, id, exact name or unique name substring).")]
    [CommandArgument(0, "<from>")]
    public string From { get; init; } = string.Empty;

    [Description("Account the transfer should go to/from instead.")]
    [CommandArgument(1, "<to>")]
    public string To { get; init; } = string.Empty;

    [Description("The transfer's amount (sign ignored), e.g. 312.50.")]
    [CommandArgument(2, "<amount>")]
    public string Amount { get; init; } = string.Empty;

    [Description("The transfer's date (yyyy-MM-dd). Required.")]
    [CommandOption("-d|--date <DATE>")]
    public string? Date { get; init; }
}

/// <summary>
/// <c>ynac transfer move</c>: re-point a transfer recorded against the wrong account (replaces move_transfer.py).
/// </summary>
internal sealed class TransferMoveCommand : ScriptCommand<TransferMoveSettings>
{
    protected override void Validate(TransferMoveSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.Date))
        {
            throw new ScriptException("--date is required for transfer move");
        }
    }

    protected override async Task<int> RunAsync(IServiceProvider services, Budget budget, TransferMoveSettings settings)
    {
        var planner = services.GetRequiredService<TransferPlanner>();
        var plan = await planner.PlanMove(budget, settings.From, settings.To, Dates.Parse(settings.Date!), Money.ParseToMilliunits(settings.Amount));

        if (settings.Commit)
        {
            await planner.ApplyMove(budget, plan);
        }

        var amount = Money.ToMilliunits(plan.Transfer.Amount);
        if (settings.Json)
        {
            WriteJson(new TransferMoveOutput(ToRef(budget), settings.Commit, Dates.ToText(plan.Transfer.Date), Money.ToCurrency(amount),
                plan.Transfer.Id, plan.CounterpartTransactionId, plan.CounterpartAccountName, plan.From.Name, plan.To.Name,
                $"Transfer : {plan.To.Name}"), ScriptJsonContext.Output.TransferMoveOutput);
            return 0;
        }

        var direction = amount > 0 ? "into" : "out of";
        AnsiConsole.MarkupLine($"Budget: [bold]{Escape(budget.ToString())}[/]");
        AnsiConsole.MarkupLine(
            $"{Dates.ToText(plan.Transfer.Date)}  {Money.Format(Math.Abs(amount))}  {Escape(plan.CounterpartAccountName ?? plan.Transfer.PayeeName)}  " +
            $"->  {direction} {Escape(plan.To.Name)} (was {direction} {Escape(plan.From.Name)})");

        if (settings.Commit)
        {
            AnsiConsole.MarkupLine("[green]Moved.[/]");
        }
        else
        {
            WriteDryRunFooter(false);
        }

        return 0;
    }
}
