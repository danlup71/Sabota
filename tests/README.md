# Tests

The unit and end-to-end suites are separate so the unit suite can run without launching nested build, test, or F# Interactive processes.

Run the unit suite:

```powershell
dotnet test tests\Unit\Unit.fsproj
```

Run process-level integration scenarios separately:

```powershell
dotnet test tests\E2E\E2E.fsproj
```

The E2E project keeps the source-file and test numbering. It includes `_003` category execution (`27`), runtime selector cases (`24`, `28`–`30`, `32`, `35`–`37`), and custom-recovery cases that invoke real builds (`41`–`46`); `_010` includes process/build boundary cases (`01`, `02`, `04`, `05`). Scenario bodies stay in their numbered source modules as callable, unannotated functions; the E2E project exposes them as xUnit facts so Unit does not discover or execute them. Injected-runner and pure classification/diagnostic cases stay in Unit.