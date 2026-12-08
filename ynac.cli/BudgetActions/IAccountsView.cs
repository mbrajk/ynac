namespace ynac.BudgetActions;

/// <summary>
/// Renders the open accounts for the selected budget. Shared by the interactive
/// "View accounts" action and the non-interactive --accounts flag, so both paths
/// produce identical output.
/// </summary>
internal interface IAccountsView
{
    /// <summary>
    /// Renders the on-budget and tracking account tables.
    /// Returns false when the budget has no open accounts.
    /// </summary>
    Task<bool> RenderAsync();
}
