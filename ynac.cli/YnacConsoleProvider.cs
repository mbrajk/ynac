using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using ynab;
using ynac.BudgetActions;
using ynac.BudgetSelection;
using ynac.Commands;
using ynac.OSFeatures;
using ynac.CurrencyFormatting;
using ynac.Scripting;

namespace ynac;

public static class YnacConsoleProvider
{
    public static ServiceProvider BuildYnacServices(YnacConsoleSettings settings)
    {
        var services = new ServiceCollection();
        
        services.AddYnabApi(settings.Token);

        // Register currency visibility state initialized from settings
        services.AddSingleton<ICurrencyVisibilityState>(new CurrencyVisibilityState { Hidden = settings.HideAmounts });
        
        services.AddSingleton<ICurrencyFormatterResolver, CurrencyFormatterResolver>();
        services.AddSingleton<MaskedCurrencyFormatter>();
        services.AddSingleton<DefaultCurrencyFormatter>();
        services.AddSingleton<IValueFormatter, ValueFormatter>();

        // other required dependencies
        services.AddSingleton<IYnacConsole, YnacConsole>();
        
        services.AddSingleton<IBudgetBrowserOpener, BudgetBrowserOpener>();
        
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            services.AddSingleton<IBrowserOpener, WindowsBrowserOpener>();
        }
        else if(RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            services.AddSingleton<IBrowserOpener, OSXBrowserOpener>();
        }
        else if(RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            services.AddSingleton<IBrowserOpener, UnsupportedOsBrowserOpener>();
        }
        else
        {
            services.AddSingleton<IBrowserOpener, UnsupportedOsBrowserOpener>();
        }
        
        services.AddSingleton<IBudgetPrompter, BudgetPrompter>();
        services.AddSingleton<IAnsiConsoleService, AnsiConsoleService>();
        services.AddSingleton<IBudgetSelector, BudgetSelector>();
        services.AddSingleton<IBudgetContext, BudgetContext>();
        services.AddSingleton<IAccountsView, AccountsView>();

        // non-interactive (scriptable) commands
        services.AddSingleton<BudgetResolver>();
        services.AddSingleton<BudgetLookup>();
        services.AddSingleton<BalanceReconciler>();
        services.AddSingleton<TransferPlanner>();
        services.AddSingleton<TransactionAdder>();

        services.AddSingleton<IBudgetAction, ToggleHideAmountsBudgetAction>();
        services.AddSingleton<IBudgetAction, ListTransactionsBudgetAction>();
        services.AddSingleton<IBudgetAction, ApproveTransactionsBudgetAction>();
        services.AddSingleton<IBudgetAction, CategorizeTransactionsBudgetAction>();
        services.AddSingleton<IBudgetAction, AddTransactionBudgetAction>();
        services.AddSingleton<IBudgetAction, EditCategoryBudgetedBudgetAction>();
        services.AddSingleton<IBudgetAction, ViewAccountsBudgetAction>();
        services.AddSingleton<IBudgetAction, ViewScheduledTransactionsBudgetAction>();
        services.AddSingleton<IBudgetAction, ExitBudgetAction>();

        return services.BuildServiceProvider();
    }
}