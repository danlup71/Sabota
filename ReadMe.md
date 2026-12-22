# Sabota
Mutation testing for F#.

## Project Status

Sabota 0.6.0 is functional and has been validated against real-world F# projects.

The path to 1.0.0 is primarily focused on refactoring, improving maintainability, and stabilization. Development will continue as time permits.

Suggestions welcome.

### What's New in 0.5.0

- Significant performance improvements.
- Mutation execution time greatly reduced on large projects.
- Improved handling of custom mutations.
- Reduced duplicate mutation candidates.
- Prototype parallel category execution.

Sabota now executes mutations using a more efficient category-based execution strategy, resulting in substantially faster runs on large codebases.

### Features
- AST-based discovery
- Source-text mutation
- Workspace isolation
- HTML reporting
- Configurable mutation categories
- Custom F# discriminated-union mutations

## Installation

### From NuGet
```powershell
dotnet tool install --global Sabota
```

### From Source
```powershell
dotnet publish src/Sabota/Sabota.fsproj -c Release
```

## Usage

### Initialize a config file
```powershell
sabota init
```
Creates a `sabota.json` in the current directory with all mutation categories enabled, a 60-second `timeout`, and prototype parallelization enabled (`cores`: `2`). Parallel mode builds categories first, then runs their tests concurrently up to the configured `cores`; set `parallelization` to `false` for serial execution. Older configs default to `parallelization: true` and `cores: 2`; `timeout` applies independently to each build or test process.

To discover custom mutations while initializing, provide F# source paths:

```powershell
# Discover union cases in selected files
sabota init -f src/Domain.fs

# Recursively discover union cases in a directory
sabota init -d src/Domain

# Scan the solution root when no file or directory target is specified
sabota init -s .
```

For each case in a discovered discriminated union with `n` cases, initialization generates at most `n - 1` directed case-to-case mutations, and only between cases with identical payload types. If a case label is shared by multiple discovered union types, init qualifies it with its namespace, module, and type so mutations target the intended union; use the matching qualified case in source where labels collide. Generated entries are disabled by default so you can review and enable the suggestions. If `sabota.json` already exists, an init command with parameters replaces its entire `customMutations` array while preserving the other config settings. Running `sabota init` without parameters does not rewrite an existing config.

### Run mutation testing
```powershell
sabota
```
Reads settings from `sabota.json` in the current directory. Override any setting via CLI:

| Flag | Description |
|---|---|
| `-t <project>` | Path to the unit test project (`.fsproj`) |
| `-s <root>` | Path to the solution root directory |
| `-f <files>` | Comma-separated F# source files to mutate |
| `-d <dirs>` | Comma-separated directories to scan |
| `-c <cats>` | Comma-separated mutation categories to enable |
| `-config <path>` | Path to a custom config file |

CLI arguments always take precedence over config file settings.

### Custom mutations

Custom mutations let you replace one F# union case with another. Add entries to the `customMutations` array in `sabota.json`; only entries with `enabled` set to `true` are applied. `original` identifies the case to match, `replacement` is the case to substitute, `description` names the mutation in results, and `survivorInterpretation` explains what surviving the mutation means.

```json
{
  "customMutations": [
    {
      "enabled": true,
      "original": "Yes",
      "replacement": "No",
      "description": "YesToNo",
      "survivorInterpretation": "The tests did not detect that a successful Yes became a No."
    }
  ]
}
```

Custom cases are discovered from the parsed F# syntax tree, so text in comments and string literals is not treated as a match. When replacing payload-compatible cases, Sabota changes only the case constructor and preserves its payload and surrounding syntax. For other argument-bearing custom mutations, the whole case application (for example, `Some 42`) is replaced.

### Help & Version
```powershell
sabota --help
sabota --version
```

### Examples
```powershell
# Mutate specific files
sabota -f src/Module1.fs,src/Module2.fs

# Mutate a subdirectory
sabota -d src/Core

# Filter to specific categories
sabota -c Boolean,Arithmetic

# Use a custom config file from any directory
sabota -config D:\projects\MyApp\sabota.json
```

### Example Report
HTML report allows browsing and filtering results.
![alt text](sc1.jpg)

## Known Limitations
- F# projects only
- Not all mutation categories are implemented yet
- Equivalent mutants are not yet detected

## Antivirus
The self-contained single-file executable may occasionally trigger antivirus warnings because it is unsigned.
Build from source instead:
```powershell
dotnet publish src/Sabota/Sabota.fsproj -c Release
```
The full source code used to produce these binaries is available in this repository.

### Roadmap
- Improved reporting and filtering
- Additional mutation categories
- Performance optimizations where needed

## About
Sabota — friendly neighborhood code vandalism for F#.

Mutation testing works by introducing small changes into your code and verifying that your tests detect the behavioural change. A high code coverage percentage does not necessarily mean your tests are effective. Sabota helps identify assertions that are missing, weak, or too implementation-focused.

Run it against a project you think is well tested. The first surviving mutant is often more interesting than dozens of passing tests.

Suggestions, bug reports, and feedback are welcome.