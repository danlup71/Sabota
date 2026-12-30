# Readability and Responsibility Guidelines

When changing code in this repository, optimize for a human reader trying to understand what the program does. Apply these guidelines across the codebase, not only to configuration code.

- Keep meaningful workflow steps explicit and in their natural order. For example, config loading should make it clear that the file is deserialized first and the resulting values are then validated.
- Treat filesystem operations and decisions as behavior, not incidental implementation detail. Make it apparent where a file is checked, read, created, updated, or written; do not hide those steps behind vague or generic helpers that make the flow harder to follow.
- Keep responsibility boundaries that clarify intent. The caller should provide the values and decisions it owns; the component responsible for a representation (such as `ConfigDto` for config JSON formatting) should produce that representation. Keep the handoff visible.
- Prefer clear, direct code over extra layers introduced only to achieve technical separation. A short operation can remain where it makes the surrounding workflow easiest to understand; moving it elsewhere is useful only when the resulting boundary improves clarity or reuse.
- Use names and data types that explain the meaning of values at boundaries. Prefer a named record such as `MutationDefinition` over an unlabelled tuple when the fields have domain meaning.
- Keep orchestration readable at the call site. When work has distinct meaningful stages, compose them explicitly so the sequence and data flow are apparent rather than hiding them in a broad initializer.
- Keep validation behavior intentional and fail clearly for invalid required values. Do not silently substitute defaults for invalid input when the expected behavior is to stop with an actionable diagnostic.
- Tests should protect user-visible behavior and meaningful requirements, not force an implementation shape or preserve redundant helper-only scenarios. Keep tests aligned with the intended design and project test conventions.

The goal is not to isolate every technical concern or make every function tiny. Choose boundaries by whether they help a person understand the purpose, decisions, and effects of the code.

## Unit and end-to-end tests

Read `tests/README.md` before changing the test setup or deciding where a scenario belongs. Keep the unit and process-level suites separate:

- Unit tests must not launch nested builds, test runs, or F# Interactive processes. Put scenarios that cross those process/build boundaries in `tests/E2E`.
- For filesystem-dependent unit behavior, inject the `Sabota.Types.IO.IO` abstraction and use `IoMock.Create()` and its in-memory file system. Seed files and directories through `IoMock` helpers; do not depend on the developer's real filesystem.
- Reuse `Stub.fs`, `TestApp.fs`, `Mock.fs`, and `IoMock.fs` for scenario data, test actions/assertions, and controlled dependencies. Prefer the existing `TestApp.Assert_...` helpers when they make the expected behavior clearer; use a direct xUnit assertion when that is more readable.
- Keep Arrange / Act / Assert stages recognizable. F# pipelines are welcome when each operation expresses a meaningful setup step, action, or assertion rather than hiding the scenario.
- Test at the narrowest useful seam: pure functions directly, application behavior through the relevant helper or injected boundary, and process/build behavior in E2E. Assert requirements and observable results, not incidental implementation structure.
- Preserve the numbered scenario naming and the existing test-project compile order conventions. Run `dotnet test tests\Unit\Unit.fsproj` for unit-test changes; run `dotnet test tests\E2E\E2E.fsproj` when changing process-level scenarios.