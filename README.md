## You Need A Console

![Console Example](https://raw.githubusercontent.com/mbrajk/ynac/main/res/ynac-output.png "console example")

### Purpose

A multi-platform console application that uses Spectre Console to create a visually appealing CLI that connects to the YNAB API and displays basic budget information. Verified to work on Windows, Mac and Linux.


| :warning: | Construction ahead |
|---------------|--------------------|

This project is still a work in progress and although it has a full release, this is just a personal project. Therefore it may have rough edges and incomplete features.
Feel free to suggest features, provide feedback, or report bugs on the [issue tracker](https://github.com/mbrajk/ynac/issues).

## Running from Binaries
### Requirements
- Windows/MacOS/Linux (tested to work on Sequoia on Apple Silicon and on Ubuntu)
- YNAB account w/ a Developer Personal Access Token.
  - Instructions: [https://api.ynab.com/](https://api.ynab.com/)
- Binaries are self-contained executables and do not require installing the dotnet runtime
  - Eventually a framework-dependent binary will be provided to save space for users that already have the runtime

### Usage
- Download the latest stable release [executable](https://github.com/mbrajk/ynac/releases)
- Open a Terminal
- Navigate to the folder where you downloaded or saved the `ynac` executable
- Run `./ynac.exe` (Windows) or `./ynac` (MacOS/Linux) 
- You will be prompted for your YNAB API token. It will be persisted to `config.ini` for following runs so you do not need to input it every time
- You will be presented with the budget selection options
  - Alternatively you can provide your budget name as the first argument to ynac (e.g. `ynac mybudget`)
  - This works like a search so you can provide a partial name
  - If only one budget is found it will be opened immediately
- Using the exe from any location
  - Place the executable somewhere on your existing path or
  - Add the folder containing the `ynac` binary to your path

![Budget Selection](https://raw.githubusercontent.com/mbrajk/ynac/main/res/ynac-budget-select.png "budget selection")

### Command-Line Options

There are a few command line options to customize `ynac`:

#### Available Options

- **`-o, --open`** - Open the budget in your web browser
  - Example: `ynac mybudget --open`
  - Opens the selected budget directly in YNAB's web interface
  - Note: Cannot be used with `--last-used` flag due to limitations of YNAB's API

- **`-g, --show-goals`** - Show goal progress indicators
  - Example: `ynac mybudget --show-goals`
  - Displays visual progress bars for categories with goals
  - Note: This is a work in progress feature - some goals may not display accurately

- **`-a, --accounts`** - Print account balances and exit
  - Example: `ynac mybudget --accounts`
  - Renders the same On Budget / Tracking tables as the interactive **View accounts** action, then exits without
    showing the action menu. Combine with a budget filter or `-u` to run it non-interactively (scripts, cron, CI).
- **`-u, --last-used`** - Open your last used budget automatically
  - Example: `ynac --last-used`
  - Skips the budget selection and opens the last budget you accessed
  - Note: Cannot be used with `--open` flag due to limitations of YNAB's API

- **`-h, --hide-amounts`** - Masks all monetary/numerical values
  - Example: `ynac mybudget --hide-amounts`
  - Useful for sharing screenshots or when privacy is a concern

- **`--api-token`** - Provide your API token via command line
  - Example: `ynac --api-token=YOUR_TOKEN_HERE`
  - Token will be saved to `config.ini` for future use

#### Category Filtering

You can filter to specific categories by providing a search term as the second argument. This will show only categories containing the filter text in their name.

**Example:**
```bash
ynac mybudget groceries
```

### Interactive Actions

After the budget is displayed, `ynac` prompts for an action. The following actions are available:

- **List transactions** - shows transactions from the last 7, 30 or 90 days with cleared and approved status
- **Approve transactions** - lists all unapproved transactions and approves the ones you select
- **Categorize transactions** - lists all uncategorized transactions and lets you assign a category to each
- **Add transaction** - creates a new transaction (account, payee, category, amount, date, memo, cleared status)
- **Edit budgeted amount** - changes how much is assigned to a category for the current month
- **View accounts** - balances for all open accounts, split into on-budget and tracking sections
- **View scheduled transactions** - upcoming scheduled transactions ordered by next occurrence
- **Hide/Show amounts** - toggles masking of all monetary values for the current session
- **Exit**

Actions that change data always ask for confirmation before anything is written to YNAB, and the budget view refreshes automatically afterwards. If amounts are hidden (`--hide-amounts`), actions that write data offer to temporarily reveal amounts so you can see what you are changing.

## Development
:warning: The following instructions are only needed if you would like to develop or debug the application or otherwise prefer to run it through .NET

### Requirements
- [Microsoft Dotnet](https://dotnet.microsoft.com/en-us/)
- YNAB account w/ a Developer Personal Access Token.
  - Instructions: [https://api.ynab.com/](https://api.ynab.com/)

### Usage
- Create a YNAB Developer Personal Access Token ( instructions above )
- Copy the token you created. You cannot access it again and must generate a new one if you do not save it.
- Install the [dotnet 10 SDK](https://dotnet.microsoft.com/en-us/download)
- Download the git repo
- Navigate to the download folder
- Paste the Personal Access Token from YNAB into the `config.ini` file in the `Token` field under `YnabApi`
  - This is the `config.ini` generated **next to the built executable**, not one you create in the source tree.
    The repo does not track a `config.ini` and it is gitignored - never commit one.
- Type `dotnet run` on the command line in the root folder or run in VS/VSCode/Rider/etc.
- You will be presented with the budget selection options
- Select a budget and it will be displayed on the console 🥳

### Developer Features

#### Skip Config File Creation
When developing or testing, you may want to prevent the automatic creation of `config.ini`. This is useful when testing with environment variables.

Use the `--debug-skip-config` flag:
```bash
dotnet run --project ynac.cli -- --debug-skip-config
```

This flag will prevent `config.ini` from being created automatically.

You can still provide config values through environment variables (e.g., `YnabApi__Token`) or command line options (e.g., `--api-token`).

### Token precedence

The token is resolved in this order, first match wins:

1. `--api-token` on the command line
2. The `YnabApi__Token` environment variable
3. `Token` under `[YnabApi]` in `config.ini`
4. Interactive prompt

The environment variable beats `config.ini` because `BudgetCommand` registers `AddEnvironmentVariables()` after
`AddIniFile()`, and the last configuration provider wins. Setting `YnabApi__Token` as a persistent user environment
variable is the recommended setup - the token then works in every shell and is never written to disk by ynac.
Note that `--api-token` *does* persist the token to `config.ini`, so prefer the environment variable if you would
rather it not be stored in a file.

### Spectre.Console
- [Spectre.Console](https://spectreconsole.net/)
  - The library driving the console styling

### Potential Improvements
- Surface remaining API wrapper features in the UI (payee rename, scheduled transaction create/edit/delete, transaction import)
- Migrate to a fully interactive terminal UI (see [TUI_PLAN.md](./TUI_PLAN.md))
- Further improvements detailed on the [issue tracker](https://github.com/mbrajk/ynac/issues)

For AI tooling, refer to the current AI instructions: [AI_INSTRUCTIONS.md](./AI_INSTRUCTIONS.md).
