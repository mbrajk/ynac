using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console;
using Spectre.Console.Cli;
using Budget = ynab.Budget.Budget;

namespace ynac.Scripting;

internal sealed class AccountsSettings : ScriptSettings
{
    [Description("Include closed accounts.")]
    [CommandOption("--closed")]
    [DefaultValue(false)]
    public bool IncludeClosed { get; init; }
}

/// <summary><c>ynac accounts</c>: list account balances (read-only).</summary>
internal sealed class AccountsCommand : ScriptCommand<AccountsSettings>
{
    protected override async Task<int> RunAsync(IServiceProvider services, Budget budget, AccountsSettings settings)
    {
        var lookup = services.GetRequiredService<BudgetLookup>();
        var accounts = (await lookup.GetAccounts(budget))
            .Where(account => settings.IncludeClosed || !account.Closed)
            .OrderByDescending(account => account.OnBudget)
            .ThenBy(account => account.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (settings.Json)
        {
            WriteJson(new AccountsOutput(ToRef(budget), accounts.Select(account => new AccountOutput(
                account.Id.ToString(),
                account.Name,
                account.Type,
                account.OnBudget,
                account.Closed,
                Money.ToCurrency(Money.ToMilliunits(account.Balance)),
                Money.ToCurrency(Money.ToMilliunits(account.ClearedBalance)),
                Money.ToCurrency(Money.ToMilliunits(account.UnclearedBalance)),
                account.TransferPayeeId?.ToString(),
                account.LastReconciledAt)).ToList()), ScriptJsonContext.Output.AccountsOutput);
            return 0;
        }

        var table = new Table().Border(TableBorder.Rounded).Title(Escape(budget.ToString()));
        table.AddColumn("Account");
        table.AddColumn("Type");
        table.AddColumn("On budget");
        table.AddColumn(new TableColumn("Balance").RightAligned());
        table.AddColumn(new TableColumn("Cleared").RightAligned());
        foreach (var account in accounts)
        {
            table.AddRow(
                Escape(account.Name) + (account.Closed ? " [grey](closed)[/]" : string.Empty),
                Escape(account.Type),
                account.OnBudget ? "yes" : "no",
                Money.Format(Money.ToMilliunits(account.Balance)),
                Money.Format(Money.ToMilliunits(account.ClearedBalance)));
        }

        AnsiConsole.Write(table);
        AnsiConsole.MarkupLine("[grey]Use --json for account ids and transfer payee ids.[/]");
        return 0;
    }
}
