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

## Scripting (non-interactive commands)

For scripts, agents and scheduled tasks, `ynac` has subcommands that never prompt:

| Command | What it does |
|---|---|
| `ynac accounts` | List account balances (read-only) |
| `ynac balance set` | Set account balances as of a date with reconciled Manual Balance Adjustments |
| `ynac transfer add` | Record a transfer between two accounts |
| `ynac transfer move` | Re-point an existing transfer from one account to another |
| `ynac tx add` | Add one transaction, or many from a JSON file, with optional duplicate detection |

Run `ynac <command> --help` for every option. Common rules:

- **Write commands are dry runs by default.** They print exactly what would change; add `--commit` (or `--yes`/`-y`) to write.
- **Exit codes:** `0` on success (dry runs included), `1` on any error (message on stderr). Unknown options are errors.
- **`--json`** prints snake_case JSON to stdout instead of tables. Amounts are in currency units (e.g. `-484.5`), not milliunits.
- **Token:** `--api-token` (this run only, not persisted) → env `YnabApi__Token` → `config.ini`. Never prompts.
- **Budget:** `-b|--budget <id | name | last-used>` → `DefaultBudget` under `[Ynac]` in `config.ini` (or env `Ynac__DefaultBudget`) → YNAB's last-used budget. Names match exactly, then by unique substring.
- **Accounts** resolve by alias, id, exact name (case-insensitive), then unique name substring; ambiguous matches are errors.
  Aliases come from a JSON file `{"401k-vu": "<account id or name>", ...}` given with `--aliases <file>` or `AccountAliases` under `[Ynac]` (env `Ynac__AccountAliases`).
- **Dates** are `yyyy-MM-dd`, default today. **Negative amounts** as an argument work (`ynac balance set Loan -1234.56`); as an option use `--amount=-12.50`, or `--outflow`/`--inflow` on `tx add`.
- A first argument matching a command name (`accounts`, `balance`, `transfer`, `tx`) selects the command; anything else is still the interactive view's budget filter.

### `ynac balance set`

```bash
ynac balance set <account> <amount> [--date yyyy-MM-dd] [--commit]
ynac balance set --file balances.json [--date yyyy-MM-dd] [--commit]   # --file=- reads stdin (write it with '=': a bare '-' after --file is rejected)

ynac balance set "401k - VU" 311642.87 --date 2026-11-30 --budget 23andme
```

`balances.json` is either `{"2026-10-31": {"401k-vu": 305000, "hsa-vu": 41000.12}, "2026-11-30": {...}}` (dates applied oldest first)
or a flat `{"401k-vu": 311642.87}` dated by `--date`. For each account and day:

- The as-of balance is the live balance minus every transaction dated after that day (YNAB's per-account history doesn't reach back to the
  account's start, so balances are never summed from the beginning). Earlier days in the same run count toward later ones.
- The difference is booked as a **reconciled** transaction with the budget's internal *Manual Balance Adjustment* payee (by id; YNAB rejects that
  name as `payee_name`). On-budget accounts use category *Inflow: Ready to Assign*; tracking accounts get no category.
- **At most one adjustment per account per day**: re-running resizes the day's existing adjustment instead of adding another.

### `ynac transfer add` / `ynac transfer move`

```bash
ynac transfer add <from> <to> <amount> [--date yyyy-MM-dd] [--memo text] [--category name] [--cleared status] [--commit]
ynac transfer add "SI Checking" Wealthfront 500 --date 2026-12-01 --memo "monthly"

ynac transfer move <from> <to> <amount> --date yyyy-MM-dd [--commit]
ynac transfer move "HSA - VU" "IRA Roth - Mike" 312.50 --date 2026-11-15
```

`transfer add` writes one transaction on `<from>` (amount must be positive; it leaves `<from>`) whose payee is `<to>`'s transfer payee, so YNAB
creates both sides; cleared and approved by default. `transfer move` finds the single transfer in `<from>` on that date with that amount (sign
ignored) and changes its other side's payee to `<to>`'s transfer payee, so the money now moves between the other account and `<to>`.

### `ynac tx add`

```bash
ynac tx add --account <account> (--amount=<signed> | --outflow <n> | --inflow <n>) [--date] [--payee] [--category] [--memo]
            [--cleared cleared|uncleared|reconciled] [--unapproved] [--import-id id] [--commit]
ynac tx add --file txs.json [defaults as above] [--dedupe-memo <regex>] [--dedupe-days 400] [--commit]

ynac tx add --account Cash --outflow 484 --payee Maggie --category Baby --memo "Maggie Payment sheet - Week 14" --date 2026-12-11
```

- Payee: id or exact name; an unknown name creates a new payee (shown as *new* in the plan). Category: id, exact name or unique substring;
  only on-budget accounts take a category. Defaults: cleared, approved, today.
- `txs.json` is an array (or `{"transactions": [...]}`) of objects with `account`, `date`, `amount` (signed) or `outflow`/`inflow`, `payee`,
  `category`, `memo`, `cleared`, `approved`, `import_id`, `flag_color`. Command-line options are defaults for missing fields, so a caller can
  pass `--account Cash --payee Maggie --category Baby` once.
- **Dedupe** (the batch is safe to re-run): a row is skipped when its `import_id` already exists in the account, or when `--dedupe-memo` is
  given and an existing transaction for the same payee (or account, for a new payee) within `--dedupe-days` has the same memo key — the
  regex's first capture group, else the whole match. E.g. `--dedupe-memo "\bWeek (\d+)\b"` skips weeks already recorded. Repeats within the
  batch are skipped too. Existing transactions are never changed or deleted.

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
