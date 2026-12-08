using ynac.BudgetSelection;

namespace ynac.BudgetActions;

/// <summary>
/// Budget action that shows all open accounts with their balances, split into
/// on-budget and tracking sections. Rendering lives in <see cref="IAccountsView"/>
/// so the non-interactive --accounts flag renders the same tables.
/// </summary>
internal class ViewAccountsBudgetAction : IBudgetAction
{
    private readonly IAccountsView _accountsView;
    private readonly IAnsiConsoleService _console;

    public ViewAccountsBudgetAction(IAccountsView accountsView, IAnsiConsoleService console)
    {
        _accountsView = accountsView;
        _console = console;
    }

    public string DisplayName => "View accounts";
    public int Order => 6;

    public async Task ExecuteAsync()
    {
        await _accountsView.RenderAsync();

        BudgetActionHelpers.WaitForEnter(_console);
    }
}
