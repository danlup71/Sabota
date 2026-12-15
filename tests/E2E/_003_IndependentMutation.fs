module Tests.E2E._003_IndependentMutation

open Xunit

[<Fact>]
let ``24. equality candidates guard whole comparisons and preserve original behavior for other selectors`` () =
    global.Tests._003_IndependentMutation.``24. equality candidates guard whole comparisons and preserve original behavior for other selectors`` ()

[<Fact>]
let ``27. categories build in isolated batches and select their own runtime indices`` () =
    global.Tests._003_IndependentMutation.``27. categories build in isolated batches and select their own runtime indices`` ()

[<Fact>]
let ``28. RelationalBoundary selectors change only their comparison and preserve report metadata`` () =
    global.Tests._003_IndependentMutation.``28. RelationalBoundary selectors change only their comparison and preserve report metadata`` ()

[<Fact>]
let ``29. RelationalReversal selectors choose one same-site alternative and preserve report metadata`` () =
    global.Tests._003_IndependentMutation.``29. RelationalReversal selectors choose one same-site alternative and preserve report metadata`` ()

[<Fact>]
let ``30. nested Arithmetic selectors change only their selected operator`` () =
    global.Tests._003_IndependentMutation.``30. nested Arithmetic selectors change only their selected operator`` ()

[<Fact>]
let ``32. nested Conditional selectors change only their selected operator and preserve short-circuiting`` () =
    global.Tests._003_IndependentMutation.``32. nested Conditional selectors change only their selected operator and preserve short-circuiting`` ()

[<Fact>]
let ``35. nested Option selectors change only their selected Some construction`` () =
    global.Tests._003_IndependentMutation.``35. nested Option selectors change only their selected Some construction`` ()

[<Fact>]
let ``36. nested ReturnListValue selectors change only their selected list expression`` () =
    global.Tests._003_IndependentMutation.``36. nested ReturnListValue selectors change only their selected list expression`` ()

[<Fact>]
let ``37. nested ControlFlow selectors change only their selected conditions`` () =
    global.Tests._003_IndependentMutation.``37. nested ControlFlow selectors change only their selected conditions`` ()

[<Fact>]
let ``41. custom batch removes an attributable compiler failure and retries from original sources`` () =
    global.Tests._003_IndependentMutation.``41. custom batch removes an attributable compiler failure and retries from original sources`` ()

[<Fact>]
let ``42. custom recovery attributes compiler errors on generated match-pattern guards`` () =
    global.Tests._003_IndependentMutation.``42. custom recovery attributes compiler errors on generated match-pattern guards`` ()

[<Fact>]
let ``43. custom alternatives sharing a source range compile in one batch`` () =
    global.Tests._003_IndependentMutation.``43. custom alternatives sharing a source range compile in one batch`` ()

[<Fact>]
let ``44. custom alternatives in a match pattern compile as guarded patterns`` () =
    global.Tests._003_IndependentMutation.``44. custom alternatives in a match pattern compile as guarded patterns`` ()

[<Fact>]
let ``45. custom payload patterns preserve bindings in selected match alternatives`` () =
    global.Tests._003_IndependentMutation.``45. custom payload patterns preserve bindings in selected match alternatives`` ()

[<Fact>]
let ``46. custom pattern recovery reports replacement cases shadowed by earlier match clauses`` () =
    global.Tests._003_IndependentMutation.``46. custom pattern recovery reports replacement cases shadowed by earlier match clauses`` ()