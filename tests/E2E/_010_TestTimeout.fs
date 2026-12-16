module Tests.E2E._010_TestTimeout

open Xunit

[<Fact>]
let ``01. when a test process exceeds its timeout, execution is stopped`` () =
    global.Tests._010_TestTimeout.``01. when a test process exceeds its timeout, execution is stopped`` ()

[<Fact>]
let ``02. when a mutation test process starts, its runtime index is passed in the environment`` () =
    global.Tests._010_TestTimeout.``02. when a mutation test process starts, its runtime index is passed in the environment`` ()

[<Fact>]
let ``04. when a build process exceeds its timeout, the mutation reports a build timeout`` () =
    global.Tests._010_TestTimeout.``04. when a build process exceeds its timeout, the mutation reports a build timeout`` ()

[<Fact>]
let ``05. when a rewritten mutation project fails to build, the batch build returns a failure`` () =
    global.Tests._010_TestTimeout.``05. when a rewritten mutation project fails to build, the batch build returns a failure`` ()