module Tests

open Xunit
open Samples

[<Fact>]
let ``Compare Equals test`` () =
    
    let equal = Equality.compareEqual 2 2
    Assert.True(equal)
    
[<Fact>]
let ``Compare Different test`` () =
    
    let equal = Equality.compareEqual 2 1
    Assert.False(equal)
    
[<Fact>]
let ``Compare collection`` () =
        
    Assert.Equal(2,Collection.returnCollection.Length)

[<Fact>]
let ``04. when the sample answer is Yes, the expected union case is returned`` () =
    // Arrange
    let expected = Boolean.Yes

    // Act
    let actual = Boolean.answer

    // Assert
    Assert.Equal(expected, actual)

[<Fact>]
let ``05. union case samples with shared labels retain their distinct payloads`` () =
    match UnionCaseModules.Orders.pending with
    | UnionCaseModules.Orders.Status.Pending orderId -> Assert.Equal("order-42", orderId)
    | status -> Assert.Fail($"Expected an order Pending case, got {status}")

    match UnionCaseModules.Shipments.pending with
    | UnionCaseModules.Shipments.Status.Pending shipmentId -> Assert.Equal("parcel-17", shipmentId)
    | status -> Assert.Fail($"Expected a shipment Pending case, got {status}")

    match UnionCaseNamespaces.Examples.pending with
    | UnionCaseNamespaces.Status.Pending identifier -> Assert.Equal(17, identifier)
    | status -> Assert.Fail($"Expected a namespaced Pending case, got {status}")

[<Fact>]
let ``06. union case samples include matching, differing and payload-free shapes`` () =
    match UnionCaseModules.Orders.retryAfter with
    | UnionCaseModules.Orders.Status.RetryAfter seconds -> Assert.Equal(5, seconds)
    | status -> Assert.Fail($"Expected RetryAfter, got {status}")

    match UnionCaseModules.DifferentPayloads.approved with
    | UnionCaseModules.DifferentPayloads.Status.Approved jobId -> Assert.Equal(9, jobId)
    | status -> Assert.Fail($"Expected an integer Approved payload, got {status}")

    match UnionCaseModules.Deliveries.atHome with
    | UnionCaseModules.Deliveries.Destination.AtHome(address, recipient) ->
        Assert.Equal("12 Main St", address)
        Assert.Equal("Sam", recipient)
    | destination -> Assert.Fail($"Expected a multi-field AtHome case, got {destination}")

    match UnionCaseModules.Deliveries.returned with
    | UnionCaseModules.Deliveries.Destination.Returned -> ()
    | destination -> Assert.Fail($"Expected a payload-free Returned case, got {destination}")